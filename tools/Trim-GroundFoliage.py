"""Remove grass and flowers growing through the exported hard surfaces.

Uses the projected source triangles rather than moving entire terrain patches.
The local map is rewritten atomically. No original game files are modified.
"""
import argparse
import re
import struct
from pathlib import Path

from MapDependencies import ROOT, activate
activate()
import numpy as np
from PIL import Image, ImageDraw
from scipy.ndimage import maximum_filter

MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
GRASS = re.compile(r"^(?:f_grass_(?:plain|buttercup|daisy)_lod0|grassbigdetail01|"
                   r"spurgegrasssdetail0[12]|chamomileflowersdetail02|blindnessflowersdetail01|"
                   r"fernsminidetail01)(?: \([0-9]+\))?$", re.I)
SURFACE = re.compile(r"^(?:wooddeck|lp_gazebo|mhep_hottub(?:_water)?|"
                     r"pathway_spline_(?:gazebo__path|hottub_path)_prefab|"
                     r"house_exterior_lod0)$", re.I)
X0, X1, Z0, Z1, SIZE = -18, 18, -24, 10, 1536


def records(data):
    pos = 8
    if data[:4] != b"PQM3":
        raise ValueError("Expected PQM3 map")
    count, = struct.unpack_from("<I", data, 4)
    for _ in range(count):
        start = pos
        length, = struct.unpack_from("<H", data, pos)
        pos += 2
        name = data[pos:pos + length].decode("utf8")
        pos += length
        header = pos
        category, normals, x, y, z, light, nv, ns = struct.unpack_from("<BB3fhIH", data, pos)
        pos += struct.calcsize("<BB3fhIH")
        vertices = pos
        pos += nv * 40
        subs = []
        for _ in range(ns):
            material, size = struct.unpack_from("<II", data, pos)
            pos += 8
            subs.append((material, pos, size))
            pos += size * 4
        yield start, pos, name, header, vertices, nv, subs
    if pos != len(data):
        raise ValueError("Unexpected data after map records")


def points(data, offset, nv):
    return np.frombuffer(data, dtype="<f4", count=nv * 10, offset=offset).reshape(-1, 10)


def faces(data, subs):
    return [np.frombuffer(data, dtype="<u4", count=size, offset=pos).reshape(-1, 3)
            for _, pos, size in subs]


def pixel(x, z):
    return ((x - X0) * (SIZE - 1) / (X1 - X0),
            (Z1 - z) * (SIZE - 1) / (Z1 - Z0))


def surface_mask(data, entries):
    image = Image.new("L", (SIZE, SIZE))
    draw = ImageDraw.Draw(image)
    for _, _, name, _, vertex, nv, subs in entries:
        if not SURFACE.fullmatch(name):
            continue
        p = points(data, vertex, nv)[:, :3]
        f = p[np.concatenate(faces(data, subs))]
        # Only the deck of the gazebo and ground-level exterior belong in this mask.
        if name.lower() == "lp_gazebo":
            f = f[f[:, :, 1].max(1) <= 0.48]
        elif name.lower() == "house_exterior_lod0":
            f = f[(f[:, :, 1].max(1) <= 0.32) & (f[:, :, 1].min(1) >= -0.2)]
        a, b = f[:, 1] - f[:, 0], f[:, 2] - f[:, 0]
        f = f[np.abs(a[:, 0] * b[:, 2] - a[:, 2] * b[:, 0]) > 1e-7]
        for tri in f:
            draw.polygon([pixel(float(v[0]), float(v[2])) for v in tri], fill=255)
    # The space under the open hot-tub steps is also kept clear of grass.
    draw.polygon([pixel(x, z) for x, z in ((1.25, -13.9), (2.35, -13.9),
                                           (2.35, -15.42), (1.25, -15.42))], fill=255)
    # Use the actual lower-storey floor and wall triangles. Project wall
    # edges as well, so blades cannot pass through the thickness of a wall.
    for _, _, name, _, vertex, nv, subs in entries:
        floor = re.fullmatch(r"floor(?:[0-9]+|_garage)", name, re.I)
        wall = re.fullmatch(r"walls(?:_[0-9]+|_garage)", name, re.I)
        if not floor and not wall:
            continue
        p = points(data, vertex, nv)[:, :3]
        f = p[np.concatenate(faces(data, subs))]
        if floor:
            f = f[(f[:, :, 1].min(1) >= -0.2) & (f[:, :, 1].max(1) <= 0.5)]
        else:
            f = f[(f[:, :, 1].min(1) <= 0.5) & (f[:, :, 1].max(1) >= 0)]
        for tri in f:
            xy = [pixel(float(v[0]), float(v[2])) for v in tri]
            if floor:
                draw.polygon(xy, fill=255)
            else:
                draw.line(xy + [xy[0]], fill=255, width=3)
    # A narrow margin prevents blades at the edges from entering paving.
    return maximum_filter(np.asarray(image), size=5)


def in_surface(mask, x, z):
    px, py = pixel(x, z)
    ix, iy = int(round(px)), int(round(py))
    return 0 <= ix < SIZE and 0 <= iy < SIZE and mask[iy, ix] != 0


def remove_faces(p, triangles, mask):
    # Meshes often duplicate vertices at UV seams. Join those positions as well.
    parent = list(range(len(p)))
    def find(i):
        while parent[i] != i:
            parent[i] = parent[parent[i]]
            i = parent[i]
        return i
    def join(a, b):
        a, b = find(int(a)), find(int(b))
        if a != b:
            parent[b] = a
    positions = {}
    for i, v in enumerate(np.round(p[:, :3], 5)):
        key = tuple(v)
        if key in positions:
            join(i, positions[key])
        else:
            positions[key] = i
    for sub in triangles:
        for a, b, c in sub:
            join(a, b)
            join(a, c)
    groups = {}
    for i in range(len(p)):
        groups.setdefault(find(i), []).append(i)
    removed = set()
    large = set()
    for root, ids in groups.items():
        v = p[ids, :3]
        if np.ptp(v[:, 0]) > 0.4 or np.ptp(v[:, 2]) > 0.4:
            large.add(root)
            continue
        base = v[v[:, 1] <= v[:, 1].min() + 0.035].mean(0)
        if in_surface(mask, base[0], base[2]):
            removed.add(root)
    result = []
    for sub in triangles:
        keep = []
        for tri in sub:
            root = find(int(tri[0]))
            if root in removed:
                continue
            if root in large:
                center = p[tri, :3].mean(0)
                if in_surface(mask, center[0], center[2]):
                    continue
            keep.append(tri)
        result.append(np.asarray(keep, dtype="<u4").reshape(-1, 3))
    return result


def trim(path):
    data = path.read_bytes()
    entries = list(records(data))
    mask = surface_mask(data, entries)
    output = bytearray(b"PQM3\0\0\0\0")
    count = changed = removed = 0
    for start, end, name, header, vertex, nv, subs in entries:
        if not GRASS.fullmatch(name):
            output.extend(data[start:end])
            count += 1
            continue
        p = points(data, vertex, nv)
        original = faces(data, subs)
        clipped = remove_faces(p, original, mask)
        difference = sum(len(a) - len(b) for a, b in zip(original, clipped))
        if not difference:
            output.extend(data[start:end])
            count += 1
            continue
        changed += 1
        removed += difference
        kept = [(sub[0], tri) for sub, tri in zip(subs, clipped) if len(tri)]
        if not kept:
            continue
        used = np.unique(np.concatenate([tri.ravel() for _, tri in kept]))
        remap = np.zeros(nv, dtype="<u4")
        remap[used] = np.arange(len(used), dtype="<u4")
        output.extend(data[start:header])
        h = list(struct.unpack_from("<BB3fhIH", data, header))
        h[-2], h[-1] = len(used), len(kept)
        output.extend(struct.pack("<BB3fhIH", *h))
        output.extend(p[used].astype("<f4").tobytes())
        for material, tri in kept:
            output.extend(struct.pack("<II", material, tri.size))
            output.extend(remap[tri].astype("<u4").tobytes())
        count += 1
    struct.pack_into("<I", output, 4, count)
    temporary = path.with_suffix(".foliage.tmp")
    temporary.write_bytes(output)
    temporary.replace(path)
    print("Ground foliage trimmed from", changed, "patches,", removed, "triangles.", flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--map", type=Path, default=MAP)
    trim(parser.parse_args().map)
