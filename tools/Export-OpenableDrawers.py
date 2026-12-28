"""Restore the moving panels of source drawers and grouped appliance doors."""
import importlib
import json
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np
import UnityPy
from MapMaterials import SceneMaterials
from MapScene import under_object

original = importlib.import_module("Export-GameMap")
closets = importlib.import_module("Export-ClosetDoors")
dining = importlib.import_module("Polish-DiningRoom")
fmt = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"


def split_box(points, triangles, inverse, center, half):
    """Clip triangles against the source interaction box, preserving UVs."""
    inside, outside = [], []
    def distance(v, axis, sign):
        p = inverse @ np.r_[v[:3], 1]
        return half[axis] - sign * (p[axis] - center[axis])
    for tri in triangles:
        polygon = [points[i].astype(float) for i in tri]
        for axis in range(3):
            for sign in (-1, 1):
                if not polygon: break
                keep, discard = [], []
                prev = polygon[-1]
                dp = distance(prev, axis, sign)
                for cur in polygon:
                    dc = distance(cur, axis, sign)
                    if (dp >= 0) != (dc >= 0):
                        cross = prev + (cur - prev) * (dp / (dp - dc))
                        keep.append(cross); discard.append(cross)
                    (keep if dc >= 0 else discard).append(cur)
                    prev, dp = cur, dc
                if len(discard) >= 3: outside.append(discard)
                polygon = keep
        if len(polygon) >= 3: inside.append(polygon)
    return inside, outside


def append(data_path, path):
    data = path.read_bytes()
    entries = list(fmt.records(data))
    if any(n.startswith("OpenableBedside_") for _, _, n, *_ in entries):
        return
    scene = path.parent / "SceneV3"
    saved = json.loads((scene / "materials.json").read_text(encoding="utf8"))
    materials = SceneMaterials(scene)
    materials.materials, materials.lightmaps = saved["materials"], saved["lightmaps"]
    files = [data_path / "level4", *sorted(data_path.glob("sharedassets*.assets"))]
    files += [p for p in (data_path / "resources.assets", data_path / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    boxes, studies, microwave = [], [], None
    for obj in env.objects:
        if obj.type.name != "GameObject" or obj.assets_file.name != "level4": continue
        go = obj.read()
        if not go.m_IsActive: continue
        if go.m_Name not in ("BedsideTable_door", "DoorRotation", "Drawer_L_mesh", "Drawer_L_mesh001"): continue
        parts = {p.type.name: p for p in original.parts(go)}
        t = parts["Transform"].read()
        if go.m_Name == "BedsideTable_door":
            box = parts["BoxCollider"].read()
            xyz = lambda p: np.array([p.x, p.y, p.z], float)
            boxes.append((closets.world_matrix(t), xyz(box.m_Center), xyz(box.m_Size) / 2))
        elif go.m_Name == "DoorRotation" and under_object(t, "microwaveoven"):
            microwave = closets.world_matrix(t)[:3, 3]
        elif go.m_Name.startswith("Drawer_") and under_object(t, "study"):
            studies.append(go)
    if len(boxes) != 2 or len(studies) != 2 or microwave is None:
        raise ValueError("Source drawer or appliance hierarchy changed")

    output = bytearray(data[:8])
    extra = []
    for start, end, name, header, offset, nv, subs in entries:
        if name in ("BedsideTable_Left", "BedsideTable_Right"):
            points = fmt.points(data, offset, nv).copy()
            center = (points[:, :3].min(0) + points[:, :3].max(0)) / 2
            matrix, box_center, half = min(boxes, key=lambda b: np.linalg.norm(b[0][:3, 3] - center))
            half = half + np.array([0.012, 0.012, 0.035])
            inverse = np.linalg.inv(matrix)
            bodies, panels = [], []
            for (mat, _, _), triangles in zip(subs, fmt.faces(data, subs)):
                inside, outside = split_box(points, triangles, inverse, box_center, half)
                for dest, polygons in ((panels, inside), (bodies, outside)):
                    verts, tris = [], []
                    for poly in polygons:
                        base = len(verts); verts.extend(poly)
                        for j in range(1, len(poly)-1): tris.append((base, base+j, base+j+1))
                    if tris: dest.append((mat, np.array(verts), np.array(tris)))
            def assemble(groups, label, category, pivot):
                verts, faces, total = [], [], 0
                for mat, v, tri in groups:
                    verts.append(v); faces.append((mat, tri + total)); total += len(v)
                p = np.vstack(verts)
                return dining.mesh_record(label, category, pivot, p[:, :3], p[:, 3:6],
                    p[:, 6:8], p[:, 8:10], faces)
            if not panels or not bodies: raise ValueError("Bedside panel clipping failed")
            output.extend(assemble(bodies, name, 6, center))
            extra.append(assemble(panels, "OpenableBedside_" + name.split("_")[-1], 5, matrix[:3, 3]))
        elif name in ("DoorExternal", "DoorInside", "Mechanism", "Glass", "microwave_BloodyWindow"):
            points = fmt.points(data, offset, nv)[:, :3]
            center = (points.min(0) + points.max(0)) / 2
            if np.linalg.norm(center - microwave) < 0.8:
                label = ("MicrowavePanel_" + name).encode()
                record = bytearray(data[header:end])
                struct.pack_into("<3f", record, 2, *microwave)
                output.extend(struct.pack("<H", len(label)) + label + record)
            else: output.extend(data[start:end])
        else:
            output.extend(data[start:end])
    for i, go in enumerate(studies):
        renderer, v, n, uv, uv2, subs, ids, pivots = dining.skin_mesh(go)
        chosen = [(materials.material(renderer.m_Materials[min(j, len(renderer.m_Materials)-1)]), sub)
                  for j, sub in enumerate(subs) if sub]
        extra.append(dining.mesh_record(f"OpenableStudyDrawer_{i}", 5, pivots[1], v, n, uv, uv2, chosen))
    for record in extra: output.extend(record)
    struct.pack_into("<I", output, 4, len(entries) + len(extra))
    temp = path.with_suffix(".drawers.tmp")
    temp.write_bytes(output)
    materials.save()
    temp.replace(path)
    print("Restored bedside panels, study drawers and microwave door")


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", required=True, type=type(MAP))
    append(parser.parse_args().data.resolve(), MAP)
