"""Restore the dining-room furniture, cabinet and floor from the local source scene."""
import importlib
import json
import math
import struct
from pathlib import Path

from MapDependencies import ROOT, activate
activate()
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from MapMaterials import SceneMaterials
from MapScene import under_object

original = importlib.import_module("Export-GameMap")
format_tools = importlib.import_module("Trim-GroundFoliage")
world_matrix = importlib.import_module("Export-ClosetDoors").world_matrix
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
PREFIX = ("DiningCabinetDoor_", "DiningDeskDrawer_", "DiningBottle_", "DiningFrankChair")


def mesh_record(name, category, pivot, vertices, normals, uv, uv2, submeshes):
    points = np.column_stack((vertices, normals, uv, uv2)).astype("<f4")
    encoded = name.encode("utf8")
    out = bytearray(struct.pack("<H", len(encoded)) + encoded)
    out += struct.pack("<BB3fhIH", category, 1, *pivot, -1, len(points), len(submeshes))
    out += points.tobytes()
    for material, triangles in submeshes:
        indices = np.asarray(triangles, dtype="<u4").reshape(-1)
        out += struct.pack("<II", material, len(indices)) + indices.tobytes()
    return out


def unpack_mesh(mesh):
    h = MeshHandler(mesh)
    h.process()
    v = np.asarray(h.m_Vertices, dtype=float)[:, :3]
    n = np.asarray(h.m_Normals, dtype=float)[:, :3]
    uv = np.asarray(h.m_UV0, dtype=float)[:, :2] if h.m_UV0 else np.zeros((len(v), 2))
    uv2 = np.asarray(h.m_UV1, dtype=float)[:, :2] if h.m_UV1 else np.zeros_like(uv)
    return h, v, n, uv, uv2, h.get_triangles()


def transform_points(v, n, matrix):
    v = (np.c_[v, np.ones(len(v))] @ matrix.T)[:, :3]
    n = n @ np.linalg.inv(matrix[:3, :3])
    n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-8)
    return v, n


def rotate_about(v, n, pivot, angle):
    c, s = math.cos(angle), math.sin(angle)
    rotation = np.array(((c, 0, s), (0, 1, 0), (-s, 0, c)))
    return (v - pivot) @ rotation.T + pivot, n @ rotation.T


def static_mesh(go, materials):
    parts = {p.type.name: p for p in original.parts(go)}
    if not all(k in parts for k in ("Transform", "MeshFilter", "MeshRenderer")):
        raise ValueError("Missing static mesh")
    transform = parts["Transform"].read()
    renderer = parts["MeshRenderer"].read()
    h, v, n, uv, uv2, subs = unpack_mesh(parts["MeshFilter"].read().m_Mesh.deref().read())
    batch = getattr(renderer, "m_StaticBatchInfo", None)
    count = getattr(batch, "subMeshCount", 0) if batch else 0
    first = getattr(batch, "firstSubMesh", 0) if batch else 0
    chain = original.chain(transform)
    if count:
        subs = subs[first:first + count]
        root = getattr(renderer, "m_StaticBatchRoot", None)
        if root and root.m_PathID:
            chain = original.chain(root.deref().read())
        else:
            chain = []
    matrix = np.eye(4)
    matrix[:3, 3] = original.position((0, 0, 0), chain)
    for i, axis in enumerate(np.eye(3)):
        matrix[:3, i] = np.array(original.position(axis, chain)) - matrix[:3, 3]
    v, n = transform_points(v, n, matrix)
    result = []
    for i, sub in enumerate(subs):
        if sub:
            result.append((materials.material(renderer.m_Materials[min(i, len(renderer.m_Materials)-1)]), sub))
    return v, n, uv, uv2, result


def skin_mesh(go):
    parts = {p.type.name: p for p in original.parts(go)}
    renderer = parts["SkinnedMeshRenderer"].read()
    mesh = renderer.m_Mesh.deref().read()
    h, raw, normals, uv, uv2, subs = unpack_mesh(mesh)
    ids = np.asarray(h.m_BoneIndices, dtype=int).reshape(-1)
    if len(ids) != len(raw):
        raise ValueError("Expected rigid skin weights")
    v, n = np.zeros_like(raw), np.zeros_like(normals)
    pivots = []
    for i, bone in enumerate(renderer.m_Bones):
        t = bone.deref().read()
        matrix = world_matrix(t)
        pivots.append(matrix[:3, 3].copy())
        bind = mesh.m_BindPose[i]
        bind = np.array([[getattr(bind, f"e{a}{b}") for b in range(4)] for a in range(4)])
        mask = ids == i
        if mask.any():
            v[mask], n[mask] = transform_points(raw[mask], normals[mask], matrix @ bind)
    return renderer, v, n, uv, uv2, subs, ids, pivots


def append(data_path, path):
    data = path.read_bytes()
    entries = list(format_tools.records(data))
    if any(n.startswith(PREFIX) for _, _, n, *_ in entries):
        raise ValueError("Dining-room repair already present. Start with the unmodified map.")
    scene = path.parent / "SceneV3"
    manifest = scene / "materials.json"
    saved = json.loads(manifest.read_text(encoding="utf8"))
    materials = SceneMaterials(scene)
    materials.materials, materials.lightmaps = saved["materials"], saved["lightmaps"]
    files = [data_path / "level4", *sorted(data_path.glob("sharedassets*.assets"))]
    files += [p for p in (data_path / "resources.assets", data_path / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    source = []
    for obj in env.objects:
        if obj.type.name == "GameObject" and obj.assets_file.name == "level4":
            go = obj.read()
            if go.m_IsActive and go.m_Name in {
                "DoorsUp_mesh", "DoorsDown_mesh", "Glass_L", "Glass_R", "FrankChair",
                "Drawer_L_mesh001", "Drawer_L_mesh", "Liquor_Rum", "Liquor_Rum_Liquid",
                "Liquor_Cabernet", "Liquor_EmptyVodkaBottle", "JackDaniels_mesh",
                "JackDaniels_mesh_inside"
            }:
                parts = {p.type.name: p for p in original.parts(go)}
                if "Transform" in parts:
                    t = parts["Transform"].read()
                    if under_object(t, "diningroom"):
                        source.append((go, t))
    by_name = {go.m_Name: go for go, _ in source}
    for name in ("DoorsUp_mesh", "DoorsDown_mesh", "Glass_L", "Glass_R", "FrankChair",
                 "Drawer_L_mesh001", "Drawer_L_mesh"):
        if name not in by_name:
            raise ValueError("Missing source: " + name)
    result = []
    for level in ("Up", "Down"):
        renderer, v, n, uv, uv2, subs, ids, pivots = skin_mesh(by_name["Doors" + level + "_mesh"])
        for bone, side in enumerate(("L", "R")):
            pivot = pivots[bone]
            mask = ids == bone
            angle = 0.0
            if level == "Up":
                horizontal = v[mask] - pivot
                far = horizontal[np.linalg.norm(horizontal[:, [0, 2]], axis=1) >
                                 np.linalg.norm(horizontal[:, [0, 2]], axis=1).max() * .8].mean(0)
                target = math.pi if side == "L" else 0.0
                angle = target - math.atan2(far[0], far[2])
                angle = (angle + math.pi) % (2 * math.pi) - math.pi
            rv, rn = rotate_about(v, n, pivot, angle)
            chosen = []
            for si, sub in enumerate(subs):
                tris = np.asarray(sub, dtype=int).reshape(-1, 3)
                if len(tris) and np.any(ids[tris] != ids[tris[:, :1]]):
                    raise ValueError("Door triangle crosses bones")
                tris = tris[ids[tris[:, 0]] == bone] if len(tris) else tris
                if len(tris):
                    chosen.append((materials.material(renderer.m_Materials[min(si, len(renderer.m_Materials)-1)]), tris))
            used = np.unique(np.concatenate([tri.reshape(-1) for _, tri in chosen]))
            remap = np.zeros(len(v), dtype=int)
            remap[used] = np.arange(len(used))
            out_v, out_n, out_uv, out_uv2 = rv[used], rn[used], uv[used], uv2[used]
            chosen = [(mat, remap[tri]) for mat, tri in chosen]
            if level == "Up":
                gv, gn, gu, gu2, gs = static_mesh(by_name["Glass_" + side], materials)
                gv, gn = rotate_about(gv, gn, pivot, angle)
                offset = len(out_v)
                out_v = np.vstack((out_v, gv)); out_n = np.vstack((out_n, gn))
                out_uv = np.vstack((out_uv, gu)); out_uv2 = np.vstack((out_uv2, gu2))
                chosen += [(mat, np.asarray(tri, dtype=int) + offset) for mat, tri in gs]
            result.append(mesh_record("DiningCabinetDoor_" + level + "_" + side, 5, pivot,
                                      out_v, out_n, out_uv, out_uv2, chosen))
            print("Door", level, side, out_v.min(0).round(3), out_v.max(0).round(3), flush=True)

    for side, source_name in (("L", "Drawer_L_mesh001"), ("R", "Drawer_L_mesh")):
        renderer, v, n, uv, uv2, subs, ids, pivots = skin_mesh(by_name[source_name])
        chosen = [(materials.material(renderer.m_Materials[min(i, len(renderer.m_Materials)-1)]), sub)
                  for i, sub in enumerate(subs) if sub]
        result.append(mesh_record("DiningDeskDrawer_" + side, 5, pivots[1], v, n, uv, uv2, chosen))
        print("Drawer", side, v.min(0).round(3), v.max(0).round(3), flush=True)

    for name in ("FrankChair", "Liquor_Rum", "Liquor_Rum_Liquid", "Liquor_Cabernet",
                 "Liquor_EmptyVodkaBottle", "JackDaniels_mesh", "JackDaniels_mesh_inside"):
        if name not in by_name:
            raise ValueError("Missing source: " + name)
        v, n, uv, uv2, subs = static_mesh(by_name[name], materials)
        if name == "FrankChair":
            label = "DiningFrankChair"
        else:
            label = "DiningBottle_" + name
        result.append(mesh_record(label, 6, (v.min(0) + v.max(0)) / 2, v, n, uv, uv2, subs))
        print(label, v.min(0).round(3), v.max(0).round(3), flush=True)

    output = bytearray(data)
    for record in result:
        output.extend(record)
    struct.pack_into("<I", output, 4, len(entries) + len(result))
    temporary = path.with_suffix(".dining.tmp")
    temporary.write_bytes(output)
    materials.save()
    temporary.replace(path)
    print("Dining-room repairs added", len(result), "objects", flush=True)


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True)
    append(parser.parse_args().data.resolve(), MAP)
