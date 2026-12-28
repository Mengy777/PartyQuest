"""Rank rendered camera candidates against the corresponding local reference."""
import argparse
import json
from pathlib import Path

import cv2
import numpy as np


def features(image, sift, clahe):
    return sift.detectAndCompute(clahe.apply(cv2.cvtColor(image, cv2.COLOR_BGR2GRAY)), None)


def score(ka, da, kb, db, matcher):
    if da is None or db is None or len(db) < 2:
        return 0., 0, 0
    pairs = matcher.knnMatch(da, k=2)
    matches = [a for pair in pairs if len(pair) == 2 for a, b in [pair]
               if a.distance < .77 * b.distance]
    if len(matches) < 8:
        return 0., len(matches), 0
    a = np.float32([ka[m.queryIdx].pt for m in matches])
    b = np.float32([kb[m.trainIdx].pt for m in matches])
    masks = []
    try:
        _, mask = cv2.findHomography(a, b, cv2.RANSAC, 3, maxIters=300, confidence=.99)
        if mask is not None:
            masks.append(mask.ravel().astype(bool))
        if len(matches) >= 12:
            _, mask = cv2.findFundamentalMat(a, b, cv2.FM_RANSAC, 2, .99, 300)
            if mask is not None:
                masks.append(mask.ravel().astype(bool))
    except cv2.error:
        pass
    best = 0.
    count = 0
    for mask in masks:
        n = int(mask.sum())
        if not n:
            continue
        cells = len(set((int(x//128), int(y//96)) for x, y in b[mask]))
        value = n * min(1., cells / 5.) ** .5
        if value > best:
            best, count = value, n
    return float(best), len(matches), count


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--poses", type=Path, default=Path(".cache/reference-review/search-poses.json"))
    parser.add_argument("--images", type=Path, default=Path(".cache/reference-review/search"))
    parser.add_argument("--refs", type=Path, default=Path("References/Map/2026-12-28"))
    args = parser.parse_args()
    cv2.setNumThreads(2)
    cv2.setRNGSeed(42)
    sift = cv2.SIFT_create(nfeatures=1400, contrastThreshold=.025)
    clahe = cv2.createCLAHE(2., (8, 8))
    candidates = json.loads(args.poses.read_text(encoding="utf8"))["views"]
    output, report = [], []
    out = args.images.parent / "ranked"
    out.mkdir(exist_ok=True)
    for index in range(1, 40):
        ref = cv2.imread(str(args.refs / f"{index:02}.png"))
        if ref is None:
            raise FileNotFoundError(index)
        ref = cv2.resize(ref, (512, 288), interpolation=cv2.INTER_AREA)
        kb, db = features(ref, sift, clahe)
        if db is None:
            raise ValueError(f"No reference features {index}")
        matcher = cv2.FlannBasedMatcher(dict(algorithm=1, trees=4), dict(checks=48))
        matcher.add([db])
        matcher.train()
        ranked = []
        for view in candidates:
            if view["id"] != index:
                continue
            path = args.images / f"{index:02}" / f'{view["candidate"]:02}.jpg'
            if not path.exists():
                raise FileNotFoundError(path)
            im = cv2.imread(str(path))
            ka, da = features(im, sift, clahe)
            value, matches, inliers = score(ka, da, kb, db, matcher)
            ranked.append((value, matches, inliers, view, im))
        ranked.sort(key=lambda row: row[0], reverse=True)
        best = ranked[0]
        output.append({k: v for k, v in best[3].items() if k != "candidate"})
        report.append(dict(id=index, candidate=best[3]["candidate"], score=round(best[0], 1),
                           matches=best[1], inliers=best[2]))
        rows = []
        for value, matches, inliers, view, im in ranked[:3]:
            line = np.concatenate((ref, im), axis=1)
            cv2.putText(line, f'{index:02} ref | candidate {view["candidate"]:02} score {value:.1f}',
                        (8, 20), cv2.FONT_HERSHEY_SIMPLEX, .48, (255,255,255), 1, cv2.LINE_AA)
            rows.append(line)
        cv2.imwrite(str(out / f"{index:02}.jpg"), np.concatenate(rows, axis=0))
        print(index, report[-1], flush=True)
    (out.parent / "ranked-views.json").write_text(json.dumps(dict(views=output), indent=2), encoding="utf8")
    (out.parent / "rank-report.json").write_text(json.dumps(report, indent=2), encoding="utf8")


if __name__ == "__main__":
    main()
