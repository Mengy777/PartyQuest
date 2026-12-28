"""Fit Unity reference cameras to local screenshots using rendered depth and SIFT."""
import argparse
import json
import math
from pathlib import Path

import cv2
import numpy as np
from scipy.optimize import least_squares

W, H = 640, 360
FLIP = np.array([1., 1., -1.])


def vector(v):
    return np.array([v[k] for k in "xyz"], dtype=float)


def unit(v):
    return v / np.linalg.norm(v)


def basis(view):
    eye = vector(view["eye"])
    forward = unit(vector(view["target"]) - eye)
    right = unit(np.cross([0, 1, 0], forward))
    up = np.cross(forward, right)
    a = math.radians(view.get("roll", 0))
    return eye, forward, right * math.cos(a) + up * math.sin(a), up * math.cos(a) - right * math.sin(a)


def camera(fov):
    f = H / (2 * math.tan(math.radians(fov) / 2))
    return np.array([[f, 0, W / 2], [0, f, H / 2], [0, 0, 1]], dtype=float)


def vecdict(v):
    return dict(zip("xyz", map(float, v)))


def from_pose(view, rvec, tvec, fov):
    rotation = cv2.Rodrigues(rvec)[0]
    eye = (-rotation.T @ tvec.reshape(3)) * FLIP
    forward = unit(rotation[2] * FLIP)
    right = unit(rotation[0] * FLIP)
    base_right = unit(np.cross([0, 1, 0], forward))
    base_up = np.cross(forward, base_right)
    roll = math.degrees(math.atan2(right @ base_up, right @ base_right))
    return dict(view, eye=vecdict(eye), target=vecdict(eye + forward),
                roll=roll, fov=float(fov))


def fit(view, rendered, reference, depth, sift):
    gray_a = cv2.cvtColor(rendered, cv2.COLOR_BGR2GRAY)
    gray_b = cv2.cvtColor(reference, cv2.COLOR_BGR2GRAY)
    clahe = cv2.createCLAHE(clipLimit=2.0, tileGridSize=(8, 8))
    ka, da = sift.detectAndCompute(clahe.apply(gray_a), None)
    kb, db = sift.detectAndCompute(clahe.apply(gray_b), None)
    if da is None or db is None:
        return view, {"accepted": False, "reason": "no features"}
    matcher = cv2.BFMatcher(cv2.NORM_L2)
    matches = [a for pair in matcher.knnMatch(da, db, k=2) if len(pair) == 2
               for a, b in [pair] if a.distance < .76 * b.distance]
    reverse = {m.queryIdx: m.trainIdx for m in matcher.match(db, da)}
    matches = [m for m in matches if reverse.get(m.trainIdx) == m.queryIdx]
    eye, forward, right, up = basis(view)
    K = camera(view["fov"])
    xyz, uv = [], []
    for m in matches:
        x, y = ka[m.queryIdx].pt
        ix, iy = int(round(x)), int(round(y))
        if not (2 <= ix < W-2 and 2 <= iy < H-2):
            continue
        patch = depth[iy-1:iy+2, ix-1:ix+2]
        z = float(depth[iy, ix])
        if not np.isfinite(z) or not .1 < z < 50 or np.ptp(patch) > max(.08, .035*z):
            continue
        world = eye + forward*z + right*((x-K[0, 2])/K[0, 0]*z) - up*((y-K[1, 2])/K[1, 1]*z)
        xyz.append(world * FLIP)
        uv.append(kb[m.trainIdx].pt)
    if len(xyz) < 12:
        return view, {"accepted": False, "matches": len(xyz), "reason": "few matches"}
    xyz, uv = np.asarray(xyz), np.asarray(uv)
    cv2.setRNGSeed(42)
    ok, rv, tv, inliers = cv2.solvePnPRansac(xyz, uv, K, None, iterationsCount=2500,
        reprojectionError=4.0, confidence=.999, flags=cv2.SOLVEPNP_EPNP)
    if not ok or inliers is None or len(inliers) < 12:
        return view, {"accepted": False, "matches": len(xyz), "reason": "no robust pose"}
    ix = inliers.ravel()
    initial = np.r_[rv.ravel(), tv.ravel(), math.log(K[0, 0])]
    def residual(params, indices):
        f = math.exp(params[6])
        k = np.array([[f, 0, W/2], [0, f, H/2], [0, 0, 1.]])
        projected = cv2.projectPoints(xyz[indices], params[:3], params[3:6], k, None)[0][:, 0, :]
        return (projected - uv[indices]).ravel()
    low, high = initial.copy(), initial.copy()
    low[:6], high[:6] = -np.inf, np.inf
    low[6], high[6] = math.log(camera(95)[0, 0]), math.log(camera(45)[0, 0])
    initial[6] = np.clip(initial[6], low[6]+1e-6, high[6]-1e-6)
    result = least_squares(residual, initial, args=(ix,), bounds=(low, high),
                           loss="soft_l1", f_scale=2, max_nfev=100)
    params = result.x
    errors = np.linalg.norm(residual(params, np.arange(len(xyz))).reshape(-1, 2), axis=1)
    good = np.flatnonzero(errors < 4)
    fov = math.degrees(2 * math.atan(H / (2*math.exp(params[6]))))
    candidate = from_pose(view, params[:3], params[3:6], fov)
    new_eye, new_forward, _, _ = basis(candidate)
    distance = float(np.linalg.norm(new_eye - eye))
    angle = math.degrees(math.acos(float(np.clip(new_forward @ forward, -1, 1))))
    cells = len(set((int(uv[i, 0]//160), int(uv[i, 1]//90)) for i in good))
    accepted = len(good) >= 18 and cells >= 4 and distance < 3 and angle < 65
    stats = dict(accepted=bool(accepted), matches=len(xyz), inliers=len(good),
                 cells=cells, move=round(distance, 3), angle=round(angle, 2),
                 median_error=round(float(np.median(errors[good])), 2) if len(good) else None)
    return (candidate if accepted else view), stats


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--poses", type=Path, default=Path("tools/reference-views.json"))
    parser.add_argument("--render", type=Path, default=Path(".cache/reference-review/unity"))
    parser.add_argument("--references", type=Path, default=Path("References/Map/2026-12-28"))
    parser.add_argument("--output", type=Path, default=Path(".cache/reference-review/fitted-views.json"))
    args = parser.parse_args()
    cv2.setNumThreads(2)
    sift = cv2.SIFT_create(nfeatures=3500, contrastThreshold=.025)
    data = json.loads(args.poses.read_text(encoding="utf-8-sig"))
    report = []
    pairs = args.render.parent / "pairs"
    pairs.mkdir(parents=True, exist_ok=True)
    for i, view in enumerate(data["views"]):
        stem = f'{view["id"]:02}'
        rendered = cv2.imread(str(args.render / (stem + ".png")))
        reference = cv2.imread(str(args.references / (stem + ".png")))
        if rendered is None or reference is None:
            raise FileNotFoundError(stem)
        rendered = cv2.resize(rendered, (W, H), interpolation=cv2.INTER_AREA)
        reference = cv2.resize(reference, (W, H), interpolation=cv2.INTER_AREA)
        depth = np.fromfile(args.render / (stem + ".depth"), dtype="<f4").reshape(H, W)
        fitted, stats = fit(view, rendered, reference, depth, sift)
        data["views"][i] = fitted
        report.append(dict(id=view["id"], **stats))
        pair = np.concatenate((reference, rendered), axis=1)
        cv2.putText(pair, f"{stem}  Reference | Unity", (12, 24), cv2.FONT_HERSHEY_SIMPLEX,
                    .6, (255, 255, 255), 2, cv2.LINE_AA)
        cv2.imwrite(str(pairs / (stem + ".png")), pair)
        print(stem, stats, flush=True)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(data, indent=2), encoding="utf8")
    (args.output.parent / "fit-report.json").write_text(json.dumps(report, indent=2), encoding="utf8")


if __name__ == "__main__":
    main()
