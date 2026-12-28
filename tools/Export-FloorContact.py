"""Bake soft floor contact shading from the exported furniture geometry."""
import argparse
from pathlib import Path
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import gaussian_filter

MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
WIDTH, HEIGHT = 1024, 768
X_MIN, X_MAX, Z_MIN, Z_MAX = -10, 10, -7, 6


def bake(path, output):
    masks = [[Image.new("L", (WIDTH, HEIGHT)) for _ in range(3)] for _ in range(2)]
    draws = [[ImageDraw.Draw(mask) for mask in floor] for floor in masks]
    count = 0
    with path.open("rb") as stream:
        def unpack(fmt):
            spec = struct.Struct("<" + fmt)
            return spec.unpack(stream.read(spec.size))

        if stream.read(4) != b"PQM3":
            raise ValueError("Expected PQM3 map")
        total, = unpack("I")
        for _ in range(total):
            length, = unpack("H")
            name = stream.read(length).decode("utf8")
            category, _, _, _, _, _, vertices, submeshes = unpack("BB3fhIH")
            if category == 6 and not name.lower().startswith(("crevicedecal", "edgedecal")):
                points = np.frombuffer(stream.read(vertices * 40), dtype="<f4").reshape(-1, 10)[:, :3]
            else:
                stream.seek(vertices * 40, 1)
                points = None
            triangles = []
            for _ in range(submeshes):
                _, size = unpack("II")
                if points is None:
                    stream.seek(size * 4, 1)
                else:
                    triangles.append(np.frombuffer(stream.read(size * 4), dtype="<u4").reshape(-1, 3))
            if points is None:
                continue
            low, high = points.min(axis=0), points.max(axis=0)
            if name.startswith("BedsideTable_"):
                low[1] = 3.157
            if high[0] < X_MIN or low[0] > X_MAX or high[2] < Z_MIN or low[2] > Z_MAX:
                continue
            center = (low + high) * 0.5
            garage = center[0] < -1.53 and center[2] > -1.65
            levels = (0.05 if garage else 0.22, 3.157)
            faces = points[np.concatenate(triangles)]
            for floor, level in enumerate(levels):
                if not level - 0.16 <= low[1] <= level + 0.12 or high[1] < level + 0.15:
                    continue
                count += 1
                heights = faces[:, :, 1].mean(axis=1) - level
                bins = np.where(heights < 0.35, 0, np.where(heights < 0.9, 1, 2))
                valid = (heights >= -0.10) & (heights <= 0.18)
                px = (faces[:, :, 0] - X_MIN) * (WIDTH - 1) / (X_MAX - X_MIN)
                py = (Z_MAX - faces[:, :, 2]) * (HEIGHT - 1) / (Z_MAX - Z_MIN)
                for index in np.flatnonzero(valid):
                    polygon = list(zip(px[index].tolist(), py[index].tolist()))
                    draws[floor][int(bins[index])].polygon(polygon, fill=255)
    output.mkdir(parents=True, exist_ok=True)
    for name, floor in zip(("Lower", "Upper"), masks):
        field = np.zeros((HEIGHT, WIDTH), dtype=np.float32)
        for mask, sigma, strength in zip(floor, (1.7, 4.5, 9.0), (0.9, 0.6, 0.35)):
            blur = gaussian_filter(np.asarray(mask, dtype=np.float32) / 255, sigma=sigma)
            field = np.maximum(field, blur * strength)
        Image.fromarray(np.rint(np.clip(field, 0, 1) * 255).astype(np.uint8)).save(
            output / ("FloorContact" + name + ".png"))
    print("Floor contact baked from", count, "furniture surfaces", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--map", type=Path, default=MAP)
    args = parser.parse_args()
    bake(args.map, args.map.parent)
