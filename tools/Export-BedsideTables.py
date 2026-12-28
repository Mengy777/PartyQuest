"""Recover the two missing bedside table silhouettes from local shadow meshes.

The source tables have shadow-only renderers. The visible reconstruction uses
their geometry and the nearby bed's wood material, with simple atlas UVs.
"""
import argparse
import importlib
import struct
from pathlib import Path

from MapDependencies import ROOT, activate
activate()
import UnityPy
import numpy as np
from UnityPy.helpers.MeshHelper import MeshHandler

original = importlib.import_module("Export-GameMap")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
PROXIES = {"BedsideTable_ShadowCasterLeft": "BedsideTable_Left",
           "BedsideTable_ShadowCasterRight": "BedsideTable_Right"}


def bed_material(path):
    with path.open("rb") as stream:
        def unpack(fmt):
            spec = struct.Struct("<" + fmt)
            return spec.unpack(stream.read(spec.size))
        if stream.read(4) != b"PQM3":
            raise ValueError("Expected PQM3 map")
        count, = unpack("I")
        bed = None
        existing = set()
        for _ in range(count):
            size, = unpack("H")
            name = stream.read(size).decode("utf8")
            existing.add(name)
            _, _, _, _, _, _, vertices, subs = unpack("BB3fhIH")
            stream.seek(vertices * 40, 1)
            for _ in range(subs):
                material, indices = unpack("II")
                if name == "Bed" and bed is None:
                    bed = material
                stream.seek(indices * 4, 1)
        if bed is None:
            raise ValueError("The source bed material is missing")
        return count, bed, existing


def append(data, path):
    count, material, names = bed_material(path)
    if any(n in names for n in PROXIES.values()):
        if all(n in names for n in PROXIES.values()):
            return
        raise ValueError("Incomplete bedside table reconstruction")
    files = [data / "level4", *sorted(data.glob("sharedassets*.assets"))]
    files += [p for p in (data / "resources.assets", data / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    records = []
    for obj in env.objects:
        if obj.type.name != "GameObject" or obj.assets_file.name != "level4":
            continue
        go = obj.read()
        if go.m_Name not in PROXIES:
            continue
        parts = {p.type.name: p for p in original.parts(go)}
        renderer = parts["MeshRenderer"].read()
        transform = parts["Transform"].read()
        handler = MeshHandler(parts["MeshFilter"].read().m_Mesh.deref().read())
        handler.process()
        subs = handler.get_triangles()
        batch = getattr(renderer, "m_StaticBatchInfo", None)
        number = getattr(batch, "subMeshCount", 0) if batch else 0
        first = getattr(batch, "firstSubMesh", 0) if batch else 0
        transforms = original.chain(transform)
        if number:
            subs = subs[first:first + number]
            root = getattr(renderer, "m_StaticBatchRoot", None)
            if root and root.m_PathID:
                transforms = original.chain(root.deref().read())
            elif len(transforms) >= 2 and abs(transforms[-2][2][0] - 1.1) < 0.001:
                transforms = transforms[-2:]
            else:
                transforms = []
        mirrored = sum(1 for _, _, scale in transforms for x in scale if x < 0) % 2
        triangles = [tri for sub in subs for tri in sub]
        points = np.array([original.position(tuple(v[:3]), transforms) for v in handler.m_Vertices])
        low, high = points.min(axis=0), points.max(axis=0)
        extent = np.maximum(high - low, 1e-6)
        vertices = []
        for tri in triangles:
            indices = tuple(reversed(tri)) if mirrored else tri
            p = points[list(indices)]
            normal = np.cross(p[1] - p[0], p[2] - p[0])
            normal /= max(float(np.linalg.norm(normal)), 1e-8)
            axis = int(np.argmax(np.abs(normal)))
            u_axis, v_axis = ((2, 1), (0, 2), (0, 1))[axis]
            for point in p:
                # Sample the unadorned light wood region of the bed atlas.
                u = 0.91 + 0.07 * (point[u_axis] - low[u_axis]) / extent[u_axis]
                v = 0.78 + 0.18 * (point[v_axis] - low[v_axis]) / extent[v_axis]
                vertices.append((*point, *normal, u, v, 0, 0))
        records.append((PROXIES[go.m_Name], vertices))
    if len(records) != len(PROXIES):
        raise ValueError("Both bedside table meshes are required")
    temp = path.with_suffix(".bedside.tmp")
    try:
        import shutil
        shutil.copyfile(path, temp)
        with temp.open("r+b") as stream:
            stream.seek(4)
            stream.write(struct.pack("<I", count + len(records)))
            stream.seek(0, 2)
            for name, vertices in records:
                encoded = name.encode("utf8")
                stream.write(struct.pack("<H", len(encoded)) + encoded)
                stream.write(struct.pack("<BB3fhIH", 6, 1, 0, 0, 0, -1, len(vertices), 1))
                for vertex in vertices:
                    stream.write(struct.pack("<10f", *vertex))
                stream.write(struct.pack("<II", material, len(vertices)))
                stream.write(np.arange(len(vertices), dtype="<u4").tobytes())
        temp.replace(path)
    finally:
        if temp.exists():
            temp.unlink()
    print("Recovered bedside tables:", len(records), flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--map", type=Path, default=MAP)
    args = parser.parse_args()
    append(args.data.resolve(), args.map.resolve())
