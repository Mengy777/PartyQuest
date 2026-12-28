"""Separate the source door leaves from their stationary frames."""
import importlib
import json
import math
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from MapMaterials import SceneMaterials

original = importlib.import_module("Export-GameMap")
closets = importlib.import_module("Export-ClosetDoors")
dining = importlib.import_module("Polish-DiningRoom")
fmt = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
PREFIXES = ("ClosedInteriorDoor_", "ClosedClosetDoor_", "SourceDoorFrame_", "OpenableDoor_",
            "SourceKitchenDoor_", "SourceKitchenPanel_")


def append(data_path, path):
    data = path.read_bytes()
    entries = list(fmt.records(data))
    kept = [(a, b) for a, b, name, *_ in entries if not name.startswith(PREFIXES)]
    scene = path.parent / "SceneV3"
    saved = json.loads((scene / "materials.json").read_text(encoding="utf8"))
    materials = SceneMaterials(scene)
    materials.materials, materials.lightmaps = saved["materials"], saved["lightmaps"]
    files = [data_path / "level4", *sorted(data_path.glob("sharedassets*.assets"))]
    files += [p for p in (data_path / "resources.assets", data_path / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    records = []
    doors = leaves = 0

    def add_groups(renderer, mesh, anchor, is_closet):
        nonlocal doors, leaves
        h = MeshHandler(mesh)
        h.process()
        raw = np.asarray(h.m_Vertices, float)[:, :3]
        normals = np.asarray(h.m_Normals, float)[:, :3]
        ids = np.asarray(h.m_BoneIndices, int).reshape(-1)
        if len(ids) != len(raw):
            raise ValueError("Expected rigid door skin")
        uv = np.asarray(h.m_UV0, float)[:, :2]
        uv2 = np.asarray(h.m_UV1, float)[:, :2] if h.m_UV1 else np.zeros_like(uv)

        def bind(i):
            b = mesh.m_BindPose[i]
            return np.array([[getattr(b, f"e{a}{c}") for c in range(4)] for a in range(4)])

        frame = closets.world_matrix(renderer.m_Bones[anchor].deref().read()) @ bind(anchor)
        v, n = dining.transform_points(raw, normals, frame)
        subs = h.get_triangles()
        groups = [[anchor]] if is_closet else [[anchor]]
        if is_closet:
            groups += [[i] for i in range(len(renderer.m_Bones)) if i != anchor]
        else:
            groups += [[i for i in range(len(renderer.m_Bones)) if i != anchor]]
        for gi, bones in enumerate(groups):
            chosen = []
            for si, sub in enumerate(subs):
                tri = np.asarray(sub, int).reshape(-1, 3)
                if len(tri) and np.any(ids[tri] != ids[tri[:, :1]]):
                    raise ValueError("Door triangle crosses bones")
                tri = tri[np.isin(ids[tri[:, 0]], bones)]
                if len(tri):
                    mat = materials.material(renderer.m_Materials[min(si, len(renderer.m_Materials)-1)])
                    chosen.append((mat, tri))
            if not chosen:
                continue
            used = np.unique(np.concatenate([tri.reshape(-1) for _, tri in chosen]))
            remap = np.zeros(len(v), int)
            remap[used] = np.arange(len(used))
            chosen = [(mat, remap[tri]) for mat, tri in chosen]
            pivot = (v[used].min(0) + v[used].max(0)) / 2
            if gi == 0:
                label = f"SourceDoorFrame_{doors}"
            else:
                hinge = bones[-1]
                pivot = (frame @ np.linalg.inv(bind(hinge)))[:3, 3]
                # Use the source's animated swing direction when it is available.
                live = closets.world_matrix(renderer.m_Bones[hinge].deref().read()) @ bind(hinge)
                center = v[used].mean(0)
                local = np.linalg.inv(frame) @ np.r_[center, 1]
                live_center = (live @ local)[:3]
                live_pivot = live[:3, 3]
                a = math.atan2(center[0]-pivot[0], center[2]-pivot[2])
                b = math.atan2(live_center[0]-live_pivot[0], live_center[2]-live_pivot[2])
                angle = (b-a+math.pi) % (2*math.pi)-math.pi
                direction = "Pos" if (angle > 0 if abs(angle) > 0.15 else gi % 2 == 1) else "Neg"
                label = f"OpenableDoor_{leaves}_{direction}"
                leaves += 1
            records.append(dining.mesh_record(label, 5, pivot, v[used], n[used], uv[used], uv2[used], chosen))
        doors += 1

    for obj in env.objects:
        if obj.type.name != "GameObject" or obj.assets_file.name != "level4":
            continue
        go = obj.read()
        if not go.m_IsActive:
            continue
        is_closet = go.m_Name.startswith(closets.PREFIXES)
        if go.m_Name in ("Door_wide_mesh", "Door_narrow_mesh") or is_closet:
            parts = {p.type.name:p for p in original.parts(go)}
            if "SkinnedMeshRenderer" not in parts:
                continue
            renderer = parts["SkinnedMeshRenderer"].read()
            if not renderer.m_Enabled:
                continue
            mesh = renderer.m_Mesh.deref().read()
            h = MeshHandler(mesh); h.process()
            anchor = int(np.bincount(np.asarray(h.m_BoneIndices, int).reshape(-1)).argmax()) if is_closet else 1
            add_groups(renderer, mesh, anchor, is_closet)
    if doors != 18 or leaves < 25:
        raise ValueError(f"Unexpected source doors {doors}, leaves {leaves}")
    output = bytearray(data[:8])
    for a, b in kept:
        output.extend(data[a:b])
    for record in records:
        output.extend(record)
    struct.pack_into("<I", output, 4, len(kept) + len(records))
    temp = path.with_suffix(".openables.tmp")
    temp.write_bytes(output)
    materials.save()
    temp.replace(path)
    print(f"Restored {doors} door frames and {leaves} hinged leaves")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", required=True, type=type(MAP))
    append(parser.parse_args().data.resolve(), MAP)
