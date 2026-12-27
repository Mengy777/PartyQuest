"""Probe structural meshes in the local exported map without modifying game files."""
import argparse
from collections import Counter
import csv
from pathlib import Path
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np

MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
# axis, start, direction, first projected range, second projected range
PROBES = {
    "upstairs-window": (2, -3.0, -1, (5.5, 9.0), (3.5, 6.5)),
    "kitchen-window": (2, -3.4, -1, (0.0, 4.0), (0.3, 3.25)),
    "living-exterior": (0, 7.0, 1, (-4.2, 4.5), (0.3, 6.5)),
    "garage-exterior": (0, -7.0, -1, (-1.7, 5.8), (0.1, 3.0)),
    "backyard-house": (2, -7.0, 1, (-8.5, 9.2), (0.3, 6.5)),
    "front-entry": (2, 4.0, 1, (0.25, 1.6), (0.35, 2.75)),
    "patio-entry": (2, -3.8, -1, (-1.1, 1.3), (0.35, 2.75)),
}


def meshes(path):
    with path.open("rb") as stream:
        def unpack(fmt):
            spec = struct.Struct("<" + fmt)
            return spec.unpack(stream.read(spec.size))

        if stream.read(4) != b"PQM3":
            raise ValueError("Expected PQM3 map")
        count, = unpack("I")
        for _ in range(count):
            length, = unpack("H")
            name = stream.read(length).decode("utf8")
            category, _, _, _, _, _, vertices, submeshes = unpack("BB3fhIH")
            keep = category in (0, 1, 2, 3, 4, 5) or name.lower() == "house_exterior_lod0"
            if keep:
                points = np.frombuffer(stream.read(vertices * 40), dtype="<f4").reshape(-1, 10)[:, :3].copy()
            else:
                stream.seek(vertices * 40, 1)
            indices = []
            for _ in range(submeshes):
                _, size = unpack("II")
                if keep:
                    indices.append(np.frombuffer(stream.read(size * 4), dtype="<u4").reshape(-1, 3))
                else:
                    stream.seek(size * 4, 1)
            if keep:
                yield name, category, points, np.concatenate(indices)


def probe(path, name, spacing, shell_only=False):
    axis, start, direction, a_range, b_range = PROBES[name]
    a, b = [i for i in range(3) if i != axis]
    samples = [(float(x), float(y)) for x in np.arange(a_range[0], a_range[1] + spacing / 2, spacing)
               for y in np.arange(b_range[0], b_range[1] + spacing / 2, spacing)]
    nearest = [(float("inf"), "", -1, 0) for _ in samples]
    for mesh_name, category, points, indices in meshes(path):
        if shell_only and mesh_name.lower() != "house_exterior_lod0":
            continue
        triangles = points[indices]
        low, high = triangles.min(axis=1), triangles.max(axis=1)
        if high[:, a].max() < a_range[0] or low[:, a].min() > a_range[1] or \
                high[:, b].max() < b_range[0] or low[:, b].min() > b_range[1]:
            continue
        p, q, r = triangles[:, 0], triangles[:, 1], triangles[:, 2]
        det = (q[:, a] - p[:, a]) * (r[:, b] - p[:, b]) - (q[:, b] - p[:, b]) * (r[:, a] - p[:, a])
        valid = np.abs(det) > 1e-7
        for i, (x, y) in enumerate(samples):
            mask = valid & (low[:, a] <= x) & (high[:, a] >= x) & (low[:, b] <= y) & (high[:, b] >= y)
            ids = np.flatnonzero(mask)
            if not len(ids):
                continue
            pp, qq, rr, dd = p[ids], q[ids], r[ids], det[ids]
            u = ((x - pp[:, a]) * (rr[:, b] - pp[:, b]) - (y - pp[:, b]) * (rr[:, a] - pp[:, a])) / dd
            v = ((qq[:, a] - pp[:, a]) * (y - pp[:, b]) - (qq[:, b] - pp[:, b]) * (x - pp[:, a])) / dd
            d = (pp[:, axis] + u * (qq[:, axis] - pp[:, axis]) + v * (rr[:, axis] - pp[:, axis]) - start) * direction
            ok = (u >= -1e-5) & (v >= -1e-5) & (u + v <= 1.00001) & (d >= 0) & (d <= 8)
            if np.any(ok):
                j = int(np.argmin(np.where(ok, d, np.inf)))
                if d[j] < nearest[i][0]:
                    nearest[i] = (float(d[j]), mesh_name, category, int(np.sign(dd[j])))
    return [(x, y, round(d, 3) if d != float("inf") else "", n, c, s)
            for (x, y), (d, n, c, s) in zip(samples, nearest)]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--map", type=Path, default=MAP)
    parser.add_argument("--probe", choices=PROBES, action="append")
    parser.add_argument("--spacing", type=float, default=0.25)
    parser.add_argument("--shell-only", action="store_true")
    args = parser.parse_args()
    if not 0.05 <= args.spacing <= 1:
        parser.error("spacing must be between 0.05 and 1 metre")
    out = ROOT / ".cache/coverage/envelopes"
    out.mkdir(parents=True, exist_ok=True)
    for name in args.probe or PROBES:
        rows = probe(args.map, name, args.spacing, args.shell_only)
        suffix = "-shell" if args.shell_only else ""
        with (out / (name + suffix + ".csv")).open("w", newline="", encoding="utf8") as stream:
            writer = csv.writer(stream)
            writer.writerow(("a", "b", "distance", "mesh", "category", "projected_winding"))
            writer.writerows(rows)
        print(name, len(rows), Counter(row[3] or "no surface" for row in rows).most_common(12), flush=True)


if __name__ == "__main__":
    main()
