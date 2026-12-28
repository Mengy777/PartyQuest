"""Bake nearby wall colors and light into a small volume for shell seams."""
import argparse
from functools import lru_cache
import json
from pathlib import Path
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np
from PIL import Image
from scipy.spatial import cKDTree

MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
MINIMUM = np.array([-10.5, -0.25, -7.5], dtype=np.float32)
MAXIMUM = np.array([10.5, 7.25, 7.5], dtype=np.float32)
SIZE = (85, 31, 61)


def wall_parts(path):
    with path.open("rb") as stream:
        def unpack(fmt):
            spec = struct.Struct("<" + fmt)
            return spec.unpack(stream.read(spec.size))
        if stream.read(4) != b"PQM3":
            raise ValueError("Expected PQM3 map")
        count, = unpack("I")
        for _ in range(count):
            size, = unpack("H")
            name = stream.read(size).decode("utf8")
            category, _, _, _, _, light, vertices, subs = unpack("BB3fhIH")
            keep = category == 0 and name.lower().startswith(("walls", "walltiles"))
            if keep:
                points = np.frombuffer(stream.read(vertices * 40), "<f4").reshape(-1, 10)
            else:
                stream.seek(vertices * 40, 1)
            for _ in range(subs):
                material, size = unpack("II")
                if keep:
                    indices = np.frombuffer(stream.read(size * 4), "<u4").reshape(-1, 3)
                    yield points, indices, material, light
                else:
                    stream.seek(size * 4, 1)


def bake(path, output):
    root = path.parent
    scene = root / "SceneV3"
    data = json.loads((scene / "materials.json").read_text(encoding="utf8"))

    def resource(name, extension):
        return root / (name.removeprefix("PartyQuestMap/") + extension)

    @lru_cache(maxsize=4)
    def image(name):
        with Image.open(resource(name, ".png")) as img:
            return np.asarray(img.convert("RGBA"))

    @lru_cache(maxsize=8)
    def lightmap(index):
        name = data["lightmaps"][index]["color"]
        file = resource(name, ".bytes")
        with file.open("rb") as stream:
            width, height = struct.unpack("<II", stream.read(8))
        return np.memmap(file, dtype="<f2", mode="r", offset=8, shape=(height, width, 4))

    def sample(pixels, uv, clamp):
        coords = np.clip(uv, 0, 1 - 1e-7) if clamp else uv % 1
        x = np.minimum((coords[:, 0] * pixels.shape[1]).astype(int), pixels.shape[1] - 1)
        y = np.minimum((coords[:, 1] * pixels.shape[0]).astype(int), pixels.shape[0] - 1)
        return pixels[y, x].astype(np.float32)

    positions, colors, normals = [], [], []
    for points, indices, material, light in wall_parts(path):
        triangles = points[indices]
        samples = []
        for tri in triangles:
            edge = max(np.linalg.norm(tri[a, :3] - tri[b, :3]) for a, b in ((0, 1), (1, 2), (2, 0)))
            steps = max(1, min(120, int(np.ceil(edge / 0.22))))
            u, v = np.meshgrid(np.arange(steps + 1), np.arange(steps + 1))
            ok = u + v <= steps
            u, v = u[ok, None] / steps, v[ok, None] / steps
            samples.append(tri[0] * (1 - u - v) + tri[1] * u + tri[2] * v)
        if not samples:
            continue
        samples = np.concatenate(samples)
        mat = data["materials"][material]
        uv = samples[:, 6:8] * mat["baseST"][:2] + mat["baseST"][2:]
        if mat["base"]:
            base = sample(image(mat["base"])[::-1], uv, mat["baseWrap"] == 1)[:, :3] / 255
            base = np.where(base <= 0.04045, base / 12.92, ((base + 0.055) / 1.055) ** 2.4)
        else:
            base = np.ones((len(samples), 3), dtype=np.float32)
        base *= np.asarray(mat["tint"][:3])
        if light >= 0:
            lighting = sample(lightmap(light), samples[:, 8:10], True)[:, :3] / np.pi
            direction = data["lightmaps"][light]["direction"]
            if direction:
                # PNG rows are top-down, while lightmap UVs start at the bottom.
                d = sample(image(direction)[::-1], samples[:, 8:10], True) / 255
                normal = samples[:, 3:6]
                normal = normal / np.maximum(np.linalg.norm(normal, axis=1, keepdims=True), 1e-5)
                lighting *= ((normal * (d[:, :3] - 0.5)).sum(axis=1, keepdims=True) + 0.5) / np.maximum(d[:, 3:4], 0.0001)
        else:
            lighting = np.broadcast_to([0.75, 0.69, 0.61], base.shape).copy()
        lighting = np.maximum(lighting, [0.06, 0.065, 0.075])
        peak = lighting.max(axis=1, keepdims=True)
        lighting /= 1 + np.maximum(peak - 2.0, 0) / 2.0
        luminance = (lighting * [0.2126, 0.7152, 0.0722]).sum(axis=1, keepdims=True)
        lighting = np.maximum(0.06, luminance * 0.22 + lighting * 0.78)
        colors.append(np.clip(base * lighting * 0.24 * 0.48, 0, 4).astype(np.float32))
        positions.append(samples[:, :3])
        normals.append(samples[:, 3:6])
    if not positions:
        raise ValueError("No wall surfaces found")
    positions, colors, normals = np.concatenate(positions), np.concatenate(colors), np.concatenate(normals)
    nx, ny, nz = SIZE
    x, y, z = np.meshgrid(np.linspace(MINIMUM[0], MAXIMUM[0], nx),
                          np.linspace(MINIMUM[1], MAXIMUM[1], ny),
                          np.linspace(MINIMUM[2], MAXIMUM[2], nz), indexing="ij")
    query = np.stack((x, y, z), axis=-1).reshape(-1, 3)
    # Separate wall directions keep adjacent rooms from bleeding into one another.
    facing = np.argmax(np.stack((normals[:, 0], -normals[:, 0], normals[:, 2], -normals[:, 2]), axis=1), axis=1)
    slices = []
    for direction in range(4):
        selected = np.flatnonzero((facing == direction) & (np.abs(normals[:, 1]) < 0.7))
        if not len(selected):
            raise ValueError("Missing wall orientation")
        _, nearest = cKDTree(positions[selected]).query(query)
        field = colors[selected[nearest]].reshape(nx, ny, nz, 3).transpose(2, 1, 0, 3)
        rgba = np.full((nz, ny, nx, 4), 255, dtype=np.uint8)
        # Square-root encoding preserves precision in the dark interior.
        rgba[..., :3] = np.rint(np.sqrt(np.clip(field / 4, 0, 1)) * 255).astype(np.uint8)
        slices.append(rgba)
    # Unity's 3D texture layout has X as its fastest-changing coordinate.
    rgba = np.concatenate(slices, axis=0)
    with output.open("wb") as stream:
        stream.write(struct.pack("<III", nx, ny, nz * 4))
        stream.write(rgba.tobytes())
    print("Interior backing:", len(positions), "wall samples,", (nx, ny, nz * 4), "to", output, flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--map", type=Path, default=MAP)
    args = parser.parse_args()
    bake(args.map, args.map.parent / "InteriorBacking.bytes")
