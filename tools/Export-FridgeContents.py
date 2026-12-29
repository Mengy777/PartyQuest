"""Place locally installed food prefabs on the refrigerator shelves."""
import importlib
import json
import struct
from pathlib import Path

from MapDependencies import ROOT, activate
activate()
import numpy as np
import UnityPy
from MapMaterials import SceneMaterials

world = importlib.import_module("Export-ClosetDoors").world_matrix
dining = importlib.import_module("Polish-DiningRoom")
fmt = importlib.import_module("Trim-GroundFoliage")
original = importlib.import_module("Export-GameMap")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"


def append(data_path, path):
    data = path.read_bytes()
    entries = list(fmt.records(data))
    kept = [(a, b) for a, b, n, *_ in entries if not n.startswith("FridgeFood_")]
    scene = path.parent / "SceneV3"
    saved = json.loads((scene / "materials.json").read_text(encoding="utf8"))
    materials = SceneMaterials(scene)
    materials.materials, materials.lightmaps = saved["materials"], saved["lightmaps"]
    bundle = data_path / "StreamingAssets/Base/InteractiveItems/base_interactiveitems"
    env = UnityPy.load(str(bundle))
    shapes = {}
    for name in ("eggs", "soda", "chicken", "chickennuggets", "pizzabox"):
        key = f"assets/assetpackages/base/interactiveitems/{name}.prefab"
        ptr = env.container.get(key)
        if ptr is None or ptr.type.name != "GameObject":
            raise ValueError("Missing food prefab " + name)
        root = ptr.deref().read()
        root_parts = {p.type.name: p for p in original.parts(root)}
        inverse = np.linalg.inv(world(root_parts["Transform"].read()))
        verts, normals, uv, uv2, submeshes, total = [], [], [], [], [], 0

        def visit(go):
            nonlocal total
            if not go.m_IsActive:
                return
            parts = {p.type.name: p for p in original.parts(go)}
            if all(k in parts for k in ("Transform", "MeshFilter", "MeshRenderer")):
                if parts["MeshRenderer"].read().m_Enabled:
                    v, n, u, u2, subs = dining.static_mesh(go, materials)
                    v, n = dining.transform_points(v, n, inverse)
                    verts.append(v); normals.append(n); uv.append(u); uv2.append(u2)
                    submeshes.extend((m, np.asarray(t, int) + total) for m, t in subs)
                    total += len(v)
            if "Transform" in parts:
                for child in parts["Transform"].read().m_Children:
                    visit(child.deref().read().m_GameObject.deref().read())
        visit(root)
        if not verts:
            raise ValueError("Empty food prefab " + name)
        shapes[name] = (np.vstack(verts), np.vstack(normals), np.vstack(uv), np.vstack(uv2), submeshes)

    # Shelf heights are sampled from the source refrigerator's horizontal surfaces.
    placements = [
        ("eggs", (2.38, .635, -.24), (.32, .12, .23)),
        ("soda", (2.75, .635, -.23), (.09, .24, .09)),
        ("soda", (2.89, .635, -.22), (.09, .24, .09)),
        ("chicken", (2.40, .995, -.24), (.32, .17, .27)),
        ("chickennuggets", (2.76, .995, -.24), (.22, .13, .21)),
        ("pizzabox", (2.58, 1.355, -.24), (.62, .08, .39)),
        ("eggs", (2.40, 1.725, -.24), (.32, .12, .23)),
        ("soda", (2.72, 1.725, -.24), (.09, .24, .09)),
        ("soda", (2.86, 1.725, -.24), (.09, .24, .09)),
    ]
    output = bytearray(data[:8])
    for a, b in kept:
        output.extend(data[a:b])
    for i, (name, position, dimensions) in enumerate(placements):
        v, n, uv, uv2, subs = shapes[name]
        size = v.max(0) - v.min(0)
        scale = min(np.asarray(dimensions) / np.maximum(size, 1e-5))
        v = (v - np.array([(v[:, 0].min() + v[:, 0].max()) / 2, v[:, 1].min(),
                           (v[:, 2].min() + v[:, 2].max()) / 2])) * scale + position
        output.extend(dining.mesh_record(f"FridgeFood_{name}_{i}", 6, position, v, n, uv, uv2, subs))
    struct.pack_into("<I", output, 4, len(kept) + len(placements))
    temp = path.with_suffix(".food.tmp")
    temp.write_bytes(output)
    materials.save()
    temp.replace(path)
    print("Restored", len(placements), "refrigerator food items")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True)
    args = parser.parse_args()
    append(args.data, MAP)
