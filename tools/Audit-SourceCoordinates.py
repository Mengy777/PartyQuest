"""Check exported static-batch bounds against the source scene in world space."""
import argparse
import importlib
from collections import defaultdict, OrderedDict
from pathlib import Path
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

original = importlib.import_module("Export-GameMap")
scene = importlib.import_module("MapScene")
fmt = importlib.import_module("Trim-GroundFoliage")


def audit(data_path, map_path):
    data = map_path.read_bytes()
    records = defaultdict(list)
    for _, _, name, header, offset, count, _ in fmt.records(data):
        p = fmt.points(data, offset, count)[:, :3]
        if not count:
            continue
        pivot = np.array(struct.unpack_from("<3f", data, header + 2))
        records[name].append((pivot, p.min(0), p.max(0)))
    files = [data_path / "level4", *sorted(data_path.glob("sharedassets*.assets"))]
    files += [p for p in (data_path / "resources.assets", data_path / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    meshes = OrderedDict()
    checked = 0
    active_cache = {}

    def active(transform):
        parent = transform.m_Father
        if not parent or not parent.m_PathID:
            return True
        key = (id(parent.assetsfile), parent.m_FileID, parent.m_PathID)
        if key not in active_cache:
            t = parent.deref().read()
            go = t.m_GameObject.deref().read()
            excluded = __import__("re").search(r"player|character|(?:^|[_ ])npc(?:$|[_ ])|^dressed(?: |$)", go.m_Name or "", __import__("re").I)
            active_cache[key] = bool(go.m_IsActive) and not excluded and active(t)
        return active_cache[key]
    issues = []
    missing = []
    unavailable = []
    unmatched = []
    for obj in env.objects:
        if obj.type.name != "GameObject" or obj.assets_file.name != "level4":
            continue
        go = obj.read()
        name = go.m_Name or ""
        if not go.m_IsActive or scene.classify(name, original) is None or fmt.GRASS.fullmatch(name):
            continue
        parts = {p.type.name: p for p in original.parts(go)}
        if not all(k in parts for k in ("Transform", "MeshFilter", "MeshRenderer")):
            continue
        renderer = parts["MeshRenderer"].read()
        batch = getattr(renderer, "m_StaticBatchInfo", None)
        root = getattr(renderer, "m_StaticBatchRoot", None)
        count = getattr(batch, "subMeshCount", 0) if batch else 0
        transform = parts["Transform"].read()
        if not renderer.m_Enabled or not active(transform):
            continue
        pivot = np.array(original.position((0, 0, 0), original.chain(parts["Transform"].read())))
        try:
            mesh = parts["MeshFilter"].read().m_Mesh.deref()
        except (ValueError, KeyError, FileNotFoundError):
            unavailable.append(name)
            continue
        key = (mesh.assets_file.name, mesh.path_id)
        if key not in meshes:
            handler = MeshHandler(mesh.read())
            handler.process()
            meshes[key] = (np.asarray(handler.m_Vertices, dtype=float)[:, :3], handler.get_triangles())
        meshes.move_to_end(key)
        if len(meshes) > 16:
            meshes.popitem(last=False)
        vertices, subs = meshes[key]
        first = getattr(batch, "firstSubMesh", 0) if count else 0
        selected = [np.asarray(s, dtype=int).reshape(-1) for s in (subs[first:first + count] if count else subs) if s]
        if not selected:
            continue
        v = vertices[np.unique(np.concatenate(selected))]
        if not count or (root and root.m_PathID):
            chain = original.chain(root.deref().read() if count and root and root.m_PathID else transform)
            origin = np.array(original.position((0, 0, 0), chain))
            linear = np.column_stack([np.array(original.position(axis, chain)) - origin for axis in np.eye(3)])
            v = v @ linear.T + origin
        center = (v.min(0) + v.max(0)) * .5
        if not (-35 <= center[0] <= 35 and -5 <= center[1] <= 14 and -35 <= center[2] <= 35):
            continue
        if name not in records:
            missing.append(name)
            continue
        candidates = records[name]
        match = min(candidates, key=lambda item: np.linalg.norm(item[0] - pivot))
        if np.linalg.norm(match[0] - pivot) > .02:
            unmatched.append((name, float(np.linalg.norm(match[0] - pivot))))
            continue
        error = max(float(np.max(np.abs(v.min(0) - match[1]))),
                    float(np.max(np.abs(v.max(0) - match[2]))))
        checked += 1
        if error > .01:
            issues.append((error, name))
    print(f"Source mesh bounds checked {checked}, unmatched {len(unmatched)}, bounds over 1 cm {len(issues)}, missing {len(missing)}, unavailable {len(unavailable)}")
    for name in missing[:30]:
        print("  missing", name)
    for name in unavailable[:30]:
        print("  source mesh unavailable", name)
    for name, error in unmatched[:30]:
        print(f"  unmatched {error:.4f} m  {name}")
    for error, name in sorted(issues, reverse=True)[:30]:
        print(f"  {error:.4f} m  {name}")
    return checked, unmatched, issues + [(float("inf"), name) for name in missing]


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--map", type=Path, default=ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes")
    args = parser.parse_args()
    checked, unmatched, issues = audit(args.data.resolve(), args.map)
    if not checked or issues:
        raise SystemExit(1)
