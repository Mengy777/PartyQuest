"""Add selected local scene meshes to an existing PartyQuest map.

The normal full export already includes these meshes. This utility updates an
older map without repeating the full texture export.
"""
import argparse
from collections import Counter
import importlib
import json
import math
from pathlib import Path
import shutil
import struct

from MapDependencies import ROOT, activate
activate()
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from MapMaterials import SceneMaterials

original = importlib.import_module("Export-GameMap")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
GROUPS = {
    "household-details": (6, Counter({"Scissors": 2, "Brush": 1, "Base": 3, "Wire": 1})),
    "birch-art": (6, Counter({"BirchPic": 2})),
    "wall-art": (6, Counter({"OwlPic": 1, "NeonText": 1, "PRE_DEC_Painting_01": 1,
                              "PRE_DEC_Painting_13": 1, "LP_NeonSign_LOD0": 1, "Screen": 2})),
    "laundry-art": (6, Counter({"D_Body": 1, "D_Door": 1, "LP_Canvas_A": 2, "LP_Canvas_B": 1})),
    "hot-tub": (7, Counter(["mHEP_HotTub", "mHEP_HotTub_Water"])),
    "gazebo-cushions": (6, Counter(["Pillow2", "Pillow2 (1)", "Pillow2 (2)", "Pillow2 (3)"])),
    "candles": (6, Counter({"CandleBig_LOD0": 3, "CandleSmall_LOD0": 4,
                            "Candle_Holder_Glass": 1, "Candle_Holder_Glass (1)": 1,
                            "Candle_Holder_Glass (2)": 1, "Candle_Holder_Glass (6)": 1,
                            "Candle_Holder_Tall": 1, "Candle_Holder_Tall (1)": 1})),
    "landscape-frames": (6, Counter({"Picture02_mid": 2, "Picture01_small": 1,
                                     "Picture02_big 1": 1, "Picture02_big": 1,
                                     "Picture01_mid": 2, "Picture02_small 1": 1,
                                     "Picture02_mid 1": 1, "Picture01_big": 1,
                                     "Picture01_mid 1": 1, "Picture02_small": 1,
                                     "Picture01_small 1": 1})),
    "photo-frames": (6, Counter({"PhotoFrameA": 2, "PhotoFrameB": 1, "PhotoFrameC": 3,
                                 "PhotoFrameD": 1, "PhotoFrameE": 1, "PhotoFrameE (1)": 1,
                                 "Picture_big": 1, "PictureSetC": 1})),
}


def existing_names(path):
    with path.open("rb") as stream:
        def unpack(fmt):
            spec = struct.Struct("<" + fmt)
            return spec.unpack(stream.read(spec.size))
        if stream.read(4) != b"PQM3":
            raise ValueError("Expected PQM3 map")
        count, = unpack("I")
        names = Counter()
        for _ in range(count):
            size, = unpack("H")
            names[stream.read(size).decode("utf8")] += 1
            _, _, _, _, _, _, vertices, subs = unpack("BB3fhIH")
            stream.seek(vertices * 40, 1)
            for _ in range(subs):
                _, indices = unpack("II")
                stream.seek(indices * 4, 1)
        return count, names


def append(data, path, group):
    category, requested = GROUPS[group]
    count, names = existing_names(path)
    if all(names[n] >= amount for n, amount in requested.items()):
        return
    if any(names[n] for n in requested):
        raise ValueError("Incomplete scene addition: " + group)
    scene = path.parent / "SceneV3"
    manifest = scene / "materials.json"
    saved = json.loads(manifest.read_text(encoding="utf8"))
    materials = SceneMaterials(scene)
    materials.materials = saved["materials"]
    materials.lightmaps = saved["lightmaps"]
    files = [data / "level4", *sorted(data.glob("sharedassets*.assets"))]
    files += [p for p in (data / "resources.assets", data / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    records = []
    for obj in env.objects:
        if obj.type.name != "GameObject" or obj.assets_file.name != "level4":
            continue
        go = obj.read()
        source_name = go.m_Name
        if source_name not in requested or not go.m_IsActive:
            continue
        parts = {p.type.name: p for p in original.parts(go)}
        if not all(k in parts for k in ("Transform", "MeshRenderer", "MeshFilter")):
            continue
        transform = parts["Transform"].read()
        renderer = parts["MeshRenderer"].read()
        if group == "household-details":
            from MapScene import ordinary_detail
            if not ordinary_detail(source_name, transform):
                continue
        if source_name == "Screen":
            from MapScene import under_object
            if not any(under_object(transform, parent) for parent in ("tv", "lp_tvscreen_prefab")):
                continue
        parent = transform.m_Father
        enabled = bool(renderer.m_Enabled)
        while parent and parent.m_PathID:
            ancestor = parent.deref().read()
            enabled = enabled and bool(ancestor.m_GameObject.deref().read().m_IsActive)
            parent = ancestor.m_Father
        if not enabled:
            continue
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
            else:
                transforms = []
        subs = [sub for sub in subs if sub]
        used = sorted({i for sub in subs for tri in sub for i in tri})
        remap = {old: new for new, old in enumerate(used)}
        has_normal = len(handler.m_Normals or []) == len(handler.m_Vertices)
        has_uv = len(handler.m_UV0 or []) == len(handler.m_Vertices)
        has_uv2 = len(handler.m_UV1 or []) == len(handler.m_Vertices)
        light = int(getattr(renderer, "m_LightmapIndex", 65535))
        if not has_uv2 or not 0 <= light < len(materials.lightmaps) or not materials.lightmaps[light]["color"]:
            light = -1
        st = getattr(renderer, "m_LightmapTilingOffset", None)
        mirrored = sum(1 for _, _, scale in transforms for x in scale if x < 0) % 2
        points = []
        for i in used:
            pos = original.position(tuple(handler.m_Vertices[i][:3]), transforms)
            normal = original.normal(tuple(handler.m_Normals[i][:3]), transforms) if has_normal else (0, 0, 0)
            uv = tuple(handler.m_UV0[i][:2]) if has_uv else (0, 0)
            uv2 = tuple(handler.m_UV1[i][:2]) if has_uv2 else (0, 0)
            if light >= 0 and not number and st:
                uv2 = (uv2[0] * st.x + st.z, uv2[1] * st.y + st.w)
            row = (*pos, *normal, *uv, *uv2)
            if not all(math.isfinite(v) for v in row):
                raise ValueError("Invalid scene vertex")
            points.append(row)
        indices = []
        for si, sub in enumerate(subs):
            ptrs = renderer.m_Materials
            material = materials.material(ptrs[min(si, len(ptrs) - 1)]) if ptrs else 0
            indices.append((material, [remap[i] for tri in sub for i in (reversed(tri) if mirrored else tri)]))
        pivot = original.position((0, 0, 0), original.chain(transform))
        records.append((source_name, pivot, has_normal, light, points, indices))
    actual = Counter(r[0] for r in records)
    if actual != requested:
        raise ValueError(f"Incomplete source scene addition {group}. Expected {requested}, found {actual}")
    temporary = path.with_suffix(".scene-additions.tmp")
    try:
        shutil.copyfile(path, temporary)
        with temporary.open("r+b") as stream:
            stream.seek(4)
            stream.write(struct.pack("<I", count + len(records)))
            stream.seek(0, 2)
            for name, pivot, normals, light, points, subs in records:
                encoded = name.encode("utf8")
                stream.write(struct.pack("<H", len(encoded)) + encoded)
                stream.write(struct.pack("<BB3fhIH", category, int(normals), *pivot, light, len(points), len(subs)))
                for point in points:
                    stream.write(struct.pack("<10f", *point))
                for material, indices in subs:
                    stream.write(struct.pack("<II", material, len(indices)))
                    stream.write(struct.pack("<" + "I" * len(indices), *indices))
        materials.save()
        temporary.replace(path)
    finally:
        if temporary.exists():
            temporary.unlink()
    print("Added local scene group", group, flush=True)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", required=True, type=Path)
    parser.add_argument("--map", type=Path, default=MAP)
    parser.add_argument("--group", required=True, choices=GROUPS)
    args = parser.parse_args()
    append(args.data.resolve(), args.map.resolve(), args.group)
