"""Restore non-character scene meshes that use skinning in the source scene."""
import importlib
import json
import re
from pathlib import Path
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from MapMaterials import SceneMaterials

original = importlib.import_module("Export-GameMap")
world_matrix = importlib.import_module("Export-ClosetDoors").world_matrix
fmt = importlib.import_module("Trim-GroundFoliage")
record = importlib.import_module("Polish-DiningRoom").mesh_record
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
NAMES = {"Switch_mesh": 6, "Tree_Trunk": 7, "Safe_mesh": 6,
         "Lizard_Prefab": 7, "BedsideTable_mesh": 6}


def pose(transform, renderer):
    mesh = renderer.m_Mesh.deref().read()
    handler = MeshHandler(mesh)
    handler.process()
    v = np.asarray(handler.m_Vertices, dtype=float)[:, :3]
    n = np.asarray(handler.m_Normals, dtype=float)[:, :3]
    uv = np.asarray(handler.m_UV0, dtype=float)[:, :2] if handler.m_UV0 else np.zeros((len(v), 2))
    uv2 = np.asarray(handler.m_UV1, dtype=float)[:, :2] if handler.m_UV1 else np.zeros_like(uv)
    if not renderer.m_Bones:
        matrices = [world_matrix(transform)]
        ids = np.zeros((len(v), 1), dtype=int)
        weights = np.ones((len(v), 1))
    else:
        matrices = []
        for i, bone in enumerate(renderer.m_Bones):
            bind = mesh.m_BindPose[i]
            bind = np.array([[getattr(bind, f"e{a}{b}") for b in range(4)] for a in range(4)])
            matrices.append(world_matrix(bone.deref().read()) @ bind)
        ids = np.asarray(handler.m_BoneIndices, dtype=int).reshape(len(v), -1)
        weights = (np.asarray(handler.m_BoneWeights, dtype=float).reshape(ids.shape)
                   if handler.m_BoneWeights else np.ones(ids.shape))
        if ids.max() >= len(matrices) or not np.allclose(weights.sum(1), 1, atol=.01):
            raise ValueError("Invalid source skin weights")
    out, normals = np.zeros_like(v), np.zeros_like(n)
    for i, matrix in enumerate(matrices):
        inverse = np.linalg.inv(matrix[:3, :3])
        for slot in range(ids.shape[1]):
            mask = ids[:, slot] == i
            if not mask.any():
                continue
            weight = weights[mask, slot, None]
            out[mask] += ((np.c_[v[mask], np.ones(mask.sum())] @ matrix.T)[:, :3]) * weight
            normals[mask] += (n[mask] @ inverse) * weight
    normals /= np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-8)
    return out, normals, uv, uv2, handler.get_triangles()


def append(data_path, path, parts_only=False):
    data = path.read_bytes()
    entries = list(fmt.records(data))
    if not parts_only and any(name.startswith("SourceSkin_") for _, _, name, *_ in entries):
        raise ValueError("Source skins already present")
    scene = path.parent / "SceneV3"
    saved = json.loads((scene / "materials.json").read_text(encoding="utf8"))
    materials = SceneMaterials(scene)
    materials.materials, materials.lightmaps = saved["materials"], saved["lightmaps"]
    files = [data_path / "level4", *sorted(data_path.glob("sharedassets*.assets"))]
    files += [p for p in (data_path / "resources.assets", data_path / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    items, tables = [], []
    excluded = ("character", "player", "dressed")
    for obj in env.objects:
        if obj.type.name != "GameObject" or obj.assets_file.name != "level4":
            continue
        go = obj.read()
        name = go.m_Name or ""
        if parts_only or name not in NAMES or not go.m_IsActive:
            continue
        parts = {p.type.name: p for p in original.parts(go)}
        if "Transform" not in parts or "SkinnedMeshRenderer" not in parts:
            continue
        t = parts["Transform"].read()
        parent, enabled = t.m_Father, True
        while parent and parent.m_PathID:
            ancestor = parent.deref().read()
            ag = ancestor.m_GameObject.deref().read()
            if not ag.m_IsActive or any(x in (ag.m_Name or "").lower() for x in excluded):
                enabled = False
                break
            parent = ancestor.m_Father
        renderer = parts["SkinnedMeshRenderer"].read()
        if not enabled or not renderer.m_Enabled:
            continue
        v, n, uv, uv2, subs = pose(t, renderer)
        chosen = [(materials.material(renderer.m_Materials[min(i, len(renderer.m_Materials)-1)]), sub)
                  for i, sub in enumerate(subs) if sub]
        center = (v.min(0) + v.max(0)) / 2
        item = (name, center, v, n, uv, uv2, chosen)
        if name == "BedsideTable_mesh":
            tables.append(item)
        else:
            items.append(item)
    from collections import Counter
    counts = Counter(x[0] for x in items)
    print("Source skin counts", dict(counts), "tables", len(tables), flush=True)
    if not parts_only and (len(tables) != 2 or counts["Switch_mesh"] < 15):
        raise ValueError("Unexpected source furniture or switch count")
    kept = [(a, b) for a, b, name, *_ in entries if parts_only or not name.startswith("BedsideTable_")]
    result = []
    for i, (name, center, v, n, uv, uv2, subs) in enumerate(sorted(tables, key=lambda x: x[1][2])):
        label = "BedsideTable_" + ("Left" if i == 0 else "Right")
        result.append(record(label, 6, center, v, n, uv, uv2, subs))
    for i, (name, center, v, n, uv, uv2, subs) in enumerate(items):
        result.append(record(f"SourceSkin_{name}_{i:02}", NAMES[name], center, v, n, uv, uv2, subs))
    # Generic source names need their parent to identify the scene part.
    dining = importlib.import_module("Polish-DiningRoom")
    scene_tools = importlib.import_module("MapScene")
    extra = {"mg_solocup_lod0": 6, "boxbig": 6, "pocket_bottle": 6, "pingpongball": 6,
             "headphones": 6, "plug": 6, "nail1": 6, "nail2": 6, "lp_safe_base": 6,
             "pm_partylightslider_base": 6, "concrete2": 7, "holefencegrass": 7, "pole": 7}
    existing = {}
    for _, _, name, header, *_ in entries:
        existing.setdefault(name.lower(), []).append(np.array(struct.unpack_from("<3f", data, header + 2)))
    parents = {
        "base": ("swivellamp_prefab", "lp_lamp_f2", "lp_lamp_c3", "wallsign_mdl"),
        "wire": ("swivellamp_prefab",),
        "plane001": ("lp_tarp_prefab",),
        "brush": ("interior",),
    }
    for obj in env.objects:
        if obj.type.name != "GameObject" or obj.assets_file.name != "level4":
            continue
        go = obj.read()
        name = go.m_Name or ""
        key = re.sub(r" \([0-9]+\)$", "", name.lower())
        if parts_only and key in parents:
            continue
        if not go.m_IsActive or (key not in parents and key not in extra):
            continue
        parts = {p.type.name: p for p in original.parts(go)}
        if not all(k in parts for k in ("Transform", "MeshFilter", "MeshRenderer")):
            continue
        transform = parts["Transform"].read()
        if not parts["MeshRenderer"].read().m_Enabled:
            continue
        if key in parents and not any(scene_tools.under_object(transform, parent) for parent in parents[key]):
            continue
        pivot = np.array(original.position((0, 0, 0), original.chain(transform)))
        if key in extra and any(np.linalg.norm(p - pivot) < .02 for p in existing.get(key, [])):
            continue
        current, enabled = transform.m_Father, True
        while current and current.m_PathID:
            t = current.deref().read()
            g = t.m_GameObject.deref().read()
            if not g.m_IsActive or any(x in (g.m_Name or "").lower() for x in excluded):
                enabled = False
                break
            current = t.m_Father
        if not enabled:
            continue
        v, n, uv, uv2, submeshes = dining.static_mesh(go, materials)
        used = np.unique(np.concatenate([np.asarray(tri, dtype=int).reshape(-1) for _, tri in submeshes]))
        remap = np.zeros(len(v), dtype=int)
        remap[used] = np.arange(len(used))
        submeshes = [(mat, remap[np.asarray(tri, dtype=int)]) for mat, tri in submeshes]
        center = (v[used].min(0) + v[used].max(0)) / 2
        label = name if key in extra else f"SourceSkin_Part_{name}_{len(result):02}"
        result.append(record(label, extra.get(key, 6), pivot if key in extra else center,
                             v[used], n[used], uv[used], uv2[used], submeshes))
    output = bytearray(data[:8])
    for a, b in kept:
        output.extend(data[a:b])
    for item in result:
        output.extend(item)
    struct.pack_into("<I", output, 4, len(kept) + len(result))
    temporary = path.with_suffix(".skins.tmp")
    temporary.write_bytes(output)
    materials.save()
    temporary.replace(path)
    print("Restored source skins", len(result), flush=True)


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--parts-only", action="store_true")
    args = parser.parse_args()
    append(args.data.resolve(), MAP, args.parts_only)
