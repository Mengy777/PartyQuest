"""Export only named static house architecture and ordinary furniture.

Reads a local Unity installation. Writes licensed geometry under Assets/LocalGame,
which is excluded from Git. No audio, scripts, characters or animations are exported.
"""
from __future__ import annotations

import argparse
import math
from pathlib import Path
import re
import struct
import sys

from MapDependencies import ROOT, activate
activate()
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

CATEGORIES = {
    "wall": (0, (0.78, 0.72, 0.61, 1.0)),
    "floor": (1, (0.49, 0.32, 0.19, 1.0)),
    "ceiling": (2, (0.88, 0.85, 0.77, 1.0)),
    "stairs": (3, (0.43, 0.29, 0.18, 1.0)),
    "window": (4, (0.42, 0.61, 0.68, 1.0)),
    "door": (5, (0.40, 0.28, 0.18, 1.0)),
    "furniture": (6, (0.41, 0.49, 0.44, 1.0)),
}
EXCLUDE = re.compile(r"sex|nude|naked|adult|fetish|erotic|body|bikini|underwear|player|character|camera|phone|illumination|hooks", re.I)


def category(name):
    if EXCLUDE.search(name): return None
    n = name.lower()
    if re.search(r"_lod[1-9](?:\D|$)", n) or "_shadow" in n: return None
    if re.fullmatch(r"walls(?:_[0-9]+|_garage)", n): return "wall"
    if re.fullmatch(r"floor(?:[0-9]+|[ _][a-z0-9_ .-]+)?", n): return "floor"
    if re.fullmatch(r"ceiling(?:[0-9]+|[ _][a-z0-9_ .-]+)?", n): return "ceiling"
    if re.fullmatch(r"stairs(?:[ _][0-9]+)?", n): return "stairs"
    if re.fullmatch(r"(?:window|window_narrow|window_small|window_wide)(?:[ _](?:glass|[0-9]+))?", n): return "window"
    if re.fullmatch(r"(?:door|door_slide|frontdoor_door|garage_door|lp_kitchen_[a-h]_door(?:_[lr])?|cabinet_doors)(?: [0-9]+)?", n): return "door"
    if re.fullmatch(r"(?:alu_chair|couch_lg2|porch_table|cabinet|fridge_prefab|sofa|table|chair|counter|shelf|bookshelf)(?:[ _][0-9]+)?", n): return "furniture"
    if re.fullmatch(r"(?:desk(?: drawer)?|tv(?:_hanging|_masterbedroomfallback)?|bed|plant(?:_[a-z0-9]+)*|carpet(?:_[a-z0-9]+)*|lp_lamp_[a-z][0-9]+(?:_shade|_prefab)?|lp_kitchen_[a-h]_(?:prefab|drawer))", n): return "furniture"
    if re.fullmatch(
        r"(?:armchair|chairleather_lod0|dresser|deskglass|sofabig(?:leather)?|sofasmall|"
        r"bathroomsink(?:_doorstatic)?|kitchensetcombined|shelf[ab]|"
        r"curtain(?:[12]|_lod0|_holder[1-5])|blinds_(?:narrow|wide)_lod0|"
        r"lamp(?:ceiling(?:_colored|_birch)?|floor_bulb|desk|table(?:_bulb)?|fluor(?:small)?|wall(?:_noshadow)?)|"
        r"plant[ab]_lod0|plant5|vase[a-f]_lod0|book[a-h]|booksset[ab])"
        r"(?: [0-9]+| \([0-9]+\))?", n): return "furniture"
    return None
def tup(v, axes):
    return tuple(float(getattr(v, a)) for a in axes)


def rotate(q, v):
    x, y, z, w = q
    vx, vy, vz = v
    tx, ty, tz = 2*(y*vz-z*vy), 2*(z*vx-x*vz), 2*(x*vy-y*vx)
    return (vx+w*tx+y*tz-z*ty, vy+w*ty+z*tx-x*tz, vz+w*tz+x*ty-y*tx)


def chain(transform):
    result = []
    visited = set()
    while transform is not None:
        result.append((tup(transform.m_LocalPosition, "xyz"),
                       tup(transform.m_LocalRotation, "xyzw"),
                       tup(transform.m_LocalScale, "xyz")))
        parent = transform.m_Father
        if not parent or not parent.m_PathID:
            break
        key = (parent.m_FileID, parent.m_PathID, id(parent.assetsfile))
        if key in visited or len(result) > 100:
            raise ValueError("Transform cycle")
        visited.add(key)
        transform = parent.deref().read()
    return result


def position(v, transforms):
    for p, q, s in transforms:
        v = rotate(q, (v[0]*s[0], v[1]*s[1], v[2]*s[2]))
        v = (v[0]+p[0], v[1]+p[1], v[2]+p[2])
    return v


def normal(v, transforms):
    for _, q, s in transforms:
        v = rotate(q, tuple(v[i] / s[i] if abs(s[i]) > 1e-8 else 0 for i in range(3)))
    length = math.sqrt(sum(x*x for x in v))
    return tuple(x/length for x in v) if length > 1e-8 else (0.0, 1.0, 0.0)


def parts(go):
    for entry in go.m_Component:
        try:
            yield getattr(entry, "component", entry).deref()
        except (ValueError, KeyError, FileNotFoundError):
            continue


def export(data, output):
    files = [data / "level4", *sorted(data.glob("sharedassets*.assets"))]
    files += [p for p in (data / "resources.assets", data / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    chunks = []
    skipped = []
    for obj in env.objects:
        if obj.type.name != "GameObject" or obj.assets_file.name != "level4":
            continue
        go = obj.read()
        name = go.m_Name or ""
        cat = category(name)
        if not cat or not go.m_IsActive:
            continue
        try:
            components = {p.type.name: p for p in parts(go)}
            if not all(k in components for k in ("Transform", "MeshFilter", "MeshRenderer")):
                continue
            if "SkinnedMeshRenderer" in components:
                continue
            transform = components["Transform"].read()
            renderer = components["MeshRenderer"].read()
            if not renderer.m_Enabled:
                continue
            mesh_ptr = components["MeshFilter"].read().m_Mesh
            mesh_obj = mesh_ptr.deref()
            if mesh_obj.assets_file.name not in ("level4", "sharedassets4.assets"):
                continue
            mesh = mesh_obj.read()
            handler = MeshHandler(mesh)
            handler.process()
            submeshes = handler.get_triangles()
            batch = getattr(renderer, "m_StaticBatchInfo", None)
            count = getattr(batch, "subMeshCount", 0) if batch else 0
            first = getattr(batch, "firstSubMesh", 0) if batch else 0
            if count:
                if first + count > len(submeshes): raise ValueError("Invalid static batch range")
                triangles = [t for sub in submeshes[first:first+count] for t in sub]
            else:
                if "Combined Mesh" in mesh.m_Name and len(submeshes) > 1:
                    raise ValueError("Unbounded combined mesh")
                triangles = [t for sub in submeshes for t in sub]
            if not triangles: continue
            object_transforms = chain(transform)
            transforms = object_transforms
            if count:
                # Static-batched vertices are already in the batch's scene space.
                # This level has a shared two-transform scene root with a 1.1 scale.
                # Applying each renderer's transform again displaces its geometry.
                batch_root = getattr(renderer, "m_StaticBatchRoot", None)
                if batch_root and batch_root.m_PathID:
                    transforms = chain(batch_root.deref().read())
                else:
                    transforms = object_transforms[-2:]
            mirrored = sum(1 for _,_,s in transforms for x in s if x < 0) % 2 == 1
            # Compact vertices so combined batches cannot leak unrelated geometry.
            used = sorted({i for tri in triangles for i in tri})
            remap = {old: new for new, old in enumerate(used)}
            verts = [position(handler.m_Vertices[i], transforms) for i in used]
            if not all(math.isfinite(x) and abs(x) < 10000 for v in verts for x in v):
                raise ValueError("Invalid vertex coordinates")
            # The level also contains distant staging objects. Keep the house area.
            center = tuple((min(v[i] for v in verts) + max(v[i] for v in verts)) * 0.5 for i in range(3))
            if not (-12 <= center[0] <= 12 and -1 <= center[1] <= 8 and -10 <= center[2] <= 10):
                continue
            normals = handler.m_Normals
            uv = handler.m_UV0
            has_normals = bool(normals) and len(normals) == len(handler.m_Vertices)
            has_uv = bool(uv) and len(uv) == len(handler.m_Vertices)
            rows = []
            for i, v in zip(used, verts):
                n = normal(normals[i], transforms) if has_normals else (0., 0., 0.)
                t = tuple(uv[i][:2]) if has_uv else (0., 0.)
                rows.append((*v, *n, *t))
            indices = []
            for tri in triangles:
                order = (tri[2], tri[1], tri[0]) if mirrored else tri
                indices.extend(remap[i] for i in order)
            chunks.append((name, cat, rows, indices, has_normals, position((0., 0., 0.), object_transforms)))
        except (ValueError, KeyError, AttributeError, FileNotFoundError, IndexError) as exc:
            skipped.append((name, type(exc).__name__))

    if not any(c[1] == "wall" for c in chunks) or not any(c[1] == "floor" for c in chunks):
        raise RuntimeError("No usable walls or floors found; output was not written.")
    output.parent.mkdir(parents=True, exist_ok=True)
    temp = output.with_suffix(".tmp")
    with temp.open("wb") as f:
        f.write(b"PQM2")
        f.write(struct.pack("<I", len(chunks)))
        for name, cat, rows, indices, has_normals, pivot in chunks:
            encoded = name.encode("utf8")
            code, color = CATEGORIES[cat]
            f.write(struct.pack("<H", len(encoded)))
            f.write(encoded)
            f.write(struct.pack("<BB4f3fII", code, int(has_normals), *color, *pivot, len(rows), len(indices)))
            for row in rows: f.write(struct.pack("<8f", *row))
            for i in indices: f.write(struct.pack("<I", i))
    temp.replace(output)
    from collections import Counter
    print("Exported", len(chunks), "static objects", dict(Counter(c[1] for c in chunks)))
    print("Skipped", len(skipped), "objects", skipped[:8])
    print("Output", output, output.stat().st_size, "bytes")
    for cat in ("wall", "floor", "stairs"):
        points = [row[:3] for _, c, rows, _, _, _ in chunks if c == cat for row in rows]
        if points:
            print(cat, "bounds", tuple(round(min(v[i] for v in points),2) for i in range(3)),
                  tuple(round(max(v[i] for v in points),2) for i in range(3)))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True)
    args = parser.parse_args()
    data = args.data.resolve()
    if not (data / "level4").is_file():
        raise SystemExit("Missing level4 in the supplied game data folder.")
    export(data, ROOT / "Assets" / "LocalGame" / "Resources" / "PartyQuestMap" / "house.bytes")


if __name__ == "__main__":
    main()
