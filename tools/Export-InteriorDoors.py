"""Export the source interior doors closed against their stationary frames."""
import importlib
import json
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from MapMaterials import SceneMaterials

original = importlib.import_module("Export-GameMap")
closets = importlib.import_module("Export-ClosetDoors")
fmt = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"


def append(data_path, path):
    data = path.read_bytes()
    entries = list(fmt.records(data))
    if any(name.startswith("ClosedInteriorDoor_") for _, _, name, *_ in entries):
        return
    scene = path.parent / "SceneV3"
    manifest = scene / "materials.json"
    saved = json.loads(manifest.read_text(encoding="utf8"))
    materials = SceneMaterials(scene)
    materials.materials, materials.lightmaps = saved["materials"], saved["lightmaps"]
    files = [data_path / "level4", *sorted(data_path.glob("sharedassets*.assets"))]
    files += [p for p in (data_path / "resources.assets", data_path / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    records = []
    for obj in env.objects:
        if obj.type.name != "GameObject" or obj.assets_file.name != "level4":
            continue
        go = obj.read()
        if go.m_Name not in ("Door_wide_mesh", "Door_narrow_mesh") or not go.m_IsActive:
            continue
        parts = {p.type.name: p for p in original.parts(go)}
        renderer = parts["SkinnedMeshRenderer"].read()
        if not renderer.m_Enabled:
            continue
        mesh = renderer.m_Mesh.deref().read()
        handler = MeshHandler(mesh)
        handler.process()
        raw = np.asarray(handler.m_Vertices, float)[:, :3]
        raw_normals = np.asarray(handler.m_Normals, float)[:, :3]
        # Bone 1 is the stationary door frame. The other bones contain the
        # current animated leaf and handle, which may be open in the scene.
        frame = renderer.m_Bones[1].deref().read()
        if frame.m_GameObject.deref().read().m_Name not in ("Door_wide", "Door_narrow"):
            raise ValueError("Unexpected interior door frame")
        bind = mesh.m_BindPose[1]
        bind = np.array([[getattr(bind, f"e{i}{j}") for j in range(4)] for i in range(4)])
        transform = closets.world_matrix(frame) @ bind
        vertices = (np.c_[raw, np.ones(len(raw))] @ transform.T)[:, :3]
        normals = raw_normals @ np.linalg.inv(transform[:3, :3])
        normals /= np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-8)
        vertices[:, 1] += .32 if vertices[:, 1].mean() > 3 else .03
        uv = np.asarray(handler.m_UV0)[:, :2]
        uv2 = np.asarray(handler.m_UV1)[:, :2] if handler.m_UV1 else np.zeros_like(uv)
        points = np.column_stack((vertices, normals, uv, uv2)).astype("<f4")
        subs = [s for s in handler.get_triangles() if s]
        name = f"ClosedInteriorDoor_{len(records) + 1}".encode()
        pivot = (vertices.min(0) + vertices.max(0)) / 2
        record = bytearray(struct.pack("<H", len(name)) + name)
        record += struct.pack("<BB3fhIH", 5, 1, *pivot, -1, len(points), len(subs))
        record += points.tobytes()
        for i, sub in enumerate(subs):
            material = materials.material(renderer.m_Materials[min(i, len(renderer.m_Materials) - 1)])
            triangles = np.asarray(sub, dtype="<u4").reshape(-1)
            record += struct.pack("<II", material, len(triangles)) + triangles.tobytes()
        records.append(record)
    if len(records) != 9:
        raise ValueError(f"Expected nine interior doors, got {len(records)}")
    output = bytearray(data)
    struct.pack_into("<I", output, 4, len(entries) + len(records))
    for record in records:
        output.extend(record)
    temporary = path.with_suffix(".doors.tmp")
    temporary.write_bytes(output)
    materials.save()
    temporary.replace(path)
    print("Added nine closed interior doors")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", required=True, type=type(MAP))
    append(parser.parse_args().data.resolve(), MAP)
