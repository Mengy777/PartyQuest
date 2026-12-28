"""Export closet door meshes in their closed bind-pose geometry."""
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
fmt = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
PREFIXES = ("ClosetsDoor01_mesh", "ClosetsDoor02_mesh", "ClosetsDoor03_mesh")
# Source skin anchors precede the centers of the corresponding wall openings.
# Offsets were measured from horizontal intersections with the exported walls.
OPENING_OFFSETS = (
    (-.70, .32, 0), (.66, .32, 0), (.004, .32, -.07),
    (.011, .32, -.22), (.40, .03, 0), (0, .32, 0),
    (0, .03, 0), (.76, .32, 0), (.071, .32, -.071),
)


def world_matrix(transform):
    chain = original.chain(transform)
    matrix = np.eye(4)
    matrix[:3, 3] = original.position((0, 0, 0), chain)
    for i, axis in enumerate(np.eye(3)):
        matrix[:3, i] = np.array(original.position(axis, chain)) - matrix[:3, 3]
    return matrix


def append(data_path, path):
    data = path.read_bytes()
    entries = list(fmt.records(data))
    # Replace previously exported doors when rerunning this step.
    kept = [(start, end) for start, end, name, *_ in entries
            if not name.startswith("ClosedClosetDoor_")]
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
        if not (go.m_Name or "").startswith(PREFIXES) or not go.m_IsActive:
            continue
        parts = {p.type.name: p for p in original.parts(go)}
        if "SkinnedMeshRenderer" not in parts:
            continue
        renderer = parts["SkinnedMeshRenderer"].read()
        if not renderer.m_Enabled:
            continue
        mesh = renderer.m_Mesh.deref().read()
        handler = MeshHandler(mesh)
        handler.process()
        raw = np.asarray(handler.m_Vertices, float)[:, :3]
        raw_normals = np.asarray(handler.m_Normals, float)[:, :3]
        # The largest bone owns the stationary frame. Its bind transform maps
        # the entire closed mesh into the doorway without the live open pose.
        indices = np.asarray(handler.m_BoneIndices, int).reshape(-1)
        anchor = int(np.bincount(indices).argmax())
        bind = mesh.m_BindPose[anchor]
        bind = np.array([[getattr(bind, f"e{i}{j}") for j in range(4)] for i in range(4)])
        transform = world_matrix(renderer.m_Bones[anchor].deref().read()) @ bind
        vertices = (np.c_[raw, np.ones(len(raw))] @ transform.T)[:, :3]
        normals = raw_normals @ np.linalg.inv(transform[:3, :3])
        vertices += OPENING_OFFSETS[len(records)]
        normals /= np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-8)
        uv = np.asarray(handler.m_UV0)[:, :2]
        uv2 = np.asarray(handler.m_UV1)[:, :2] if handler.m_UV1 else np.zeros_like(uv)
        points = np.column_stack((vertices, normals, uv, uv2)).astype("<f4")
        subs = [s for s in handler.get_triangles() if s]
        encoded = ("ClosedClosetDoor_" + str(len(records) + 1)).encode()
        pivot = (vertices.min(0) + vertices.max(0)) / 2
        record = bytearray(struct.pack("<H", len(encoded)) + encoded)
        record += struct.pack("<BB3fhIH", 6, 1, *pivot, -1, len(points), len(subs))
        record += points.tobytes()
        for i, sub in enumerate(subs):
            material = materials.material(renderer.m_Materials[min(i, len(renderer.m_Materials) - 1)])
            triangles = np.asarray(sub, dtype="<u4").reshape(-1)
            record += struct.pack("<II", material, len(triangles)) + triangles.tobytes()
        records.append(record)
    if len(records) != 9:
        raise ValueError(f"Expected nine source closet doors, got {len(records)}")
    output = bytearray(data[:8])
    for start, end in kept:
        output.extend(data[start:end])
    struct.pack_into("<I", output, 4, len(kept) + len(records))
    for item in records:
        output.extend(item)
    temporary = path.with_suffix(".closets.tmp")
    temporary.write_bytes(output)
    materials.save()
    temporary.replace(path)
    print("Added nine closed closet doors")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", required=True, type=type(MAP))
    append(parser.parse_args().data.resolve(), MAP)
