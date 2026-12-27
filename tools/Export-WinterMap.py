"""Export local Christmas decoration splines and star meshes for PartyQuest."""
import argparse
import hashlib
import importlib
import math
from pathlib import Path
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from MapMaterials import SceneMaterials

original = importlib.import_module("Export-GameMap")


def xyz(value):
    return np.array([value[k] for k in "xyz"], dtype=float)


def unit(value):
    length = np.linalg.norm(value)
    return value / length if length > 1e-8 else value


def rotation(degrees):
    x, y, z = np.radians(degrees)
    cx, cy, cz = np.cos([x, y, z])
    sx, sy, sz = np.sin([x, y, z])
    return (np.array([[cy, 0, sy], [0, 1, 0], [-sy, 0, cy]]) @
            np.array([[1, 0, 0], [0, cx, -sx], [0, sx, cx]]) @
            np.array([[cz, -sz, 0], [sz, cz, 0], [0, 0, 1]]))


def write_mesh(stream, name, vertices, normals, uv, indices, material):
    name = name.encode("utf8")
    vertices = np.asarray(vertices, dtype="<f4")
    normals = np.asarray(normals, dtype="<f4")
    uv = np.asarray(uv, dtype="<f4")
    indices = np.asarray(indices, dtype="<u4").reshape(-1)
    if not len(vertices) or not len(indices):
        return 0
    if not all(np.isfinite(a).all() for a in (vertices, normals, uv)):
        raise ValueError("Non-finite winter geometry")
    stream.write(struct.pack("<H", len(name)) + name)
    stream.write(struct.pack("<BB3fhIH", 7, 1, 0, 0, 0, -1, len(vertices), 1))
    rows = np.zeros((len(vertices), 10), dtype="<f4")
    rows[:, :3], rows[:, 3:6], rows[:, 6:8] = vertices, normals, uv
    stream.write(rows.tobytes())
    stream.write(struct.pack("<II", material, len(indices)))
    stream.write(indices.tobytes())
    return 1


def spline_mesh(stream, name, tree, renderer, materials):
    samples = tree["_samples"]
    if len(samples) < 2:
        return 0
    points = np.array([xyz(s["position"]) for s in samples])
    ups = np.array([xyz(s["normal"]) for s in samples])
    forwards = np.array([xyz(s["direction"]) for s in samples])
    distances = np.r_[0, np.cumsum(np.linalg.norm(np.diff(points, axis=0), axis=1))]
    length = distances[-1]
    if length < 0.01:
        return 0

    def frame(distance):
        i = min(max(int(np.searchsorted(distances, distance, side="right")) - 1, 0), len(points) - 2)
        t = np.clip((distance - distances[i]) / max(distances[i+1] - distances[i], 1e-8), 0, 1)
        pos = points[i] * (1-t) + points[i+1] * t
        up = unit(ups[i] * (1-t) + ups[i+1] * t)
        forward = unit(forwards[i] * (1-t) + forwards[i+1] * t)
        right = unit(np.cross(up, forward))
        up = unit(np.cross(forward, right))
        return pos, np.column_stack((right, up, forward))

    count = 0
    for channel in tree["channels"]:
        if not channel["meshes"]:
            continue
        template = channel["meshes"][0]
        material_index = int(channel.get("_targetMaterialID", 0))
        pointers = renderer.m_Materials
        material = materials.material(pointers[min(material_index, len(pointers)-1)] if pointers else None)
        # Alpha-tested foliage and lamp cards use the alpha channel of the source atlas.
        if material and channel["name"] in ("Shrubs", "Lamps"):
            materials.materials[material]["cutoff"] = max(materials.materials[material]["cutoff"], 0.35)
        rng = np.random.default_rng(int.from_bytes(hashlib.sha256(
            (name + channel["name"]).encode()).digest()[:8], "little"))
        if int(channel["_type"]) == 0:
            # The cable is extruded along the saved spline.
            verts, norms, uvs, tris = [], [], [], []
            for j, p in enumerate(points):
                _, basis = frame(distances[j])
                for side in range(6):
                    angle = side * math.tau / 6
                    n = basis[:, 0] * math.cos(angle) + basis[:, 1] * math.sin(angle)
                    verts.append((p + n * 0.009) * 1.1)
                    norms.append(n)
                    uvs.append((side / 6, distances[j]))
                    if j:
                        a, b = (j-1)*6+side, (j-1)*6+(side+1)%6
                        tris.extend((a, b, a+6, b, b+6, a+6))
            count += write_mesh(stream, name + " Cable", verts, norms, uvs, tris, material)
            continue

        tv = np.array([xyz(v) for v in template["vertices"]])
        tn = np.array([xyz(v) for v in template["normals"]])
        tuv = np.array([[v["x"], v["y"]] for v in template["uv"]])
        ti = np.array(template["triangles"], dtype=int)
        mesh_rotation = rotation(xyz(template["_rotation"]))
        mesh_scale = xyz(template["_scale"])
        minimum, maximum = xyz(channel["_minScale"]), xyz(channel["_maxScale"])
        rmin, rmax = xyz(channel["_minRotation"]), xyz(channel["_maxRotation"])
        repetitions = int(channel["_count"])
        if not 0 < repetitions <= 5000:
            continue
        verts, norms, uvs, tris = [], [], [], []
        for j in range(repetitions):
            d = length * (j + 0.5) / repetitions
            pos, basis = frame(d)
            scale = mesh_scale.copy()
            if channel["_randomScale"]:
                random_scale = rng.random() if channel.get("_uniformRandomScale") else rng.random(3)
                scale *= minimum + (maximum-minimum) * random_scale
            if channel["name"] == "Lamps":
                # The source lamp is an atlas card. In the port it represents a
                # small string light, so keep its full card at bulb scale.
                scale *= 0.18
            angles = np.zeros(3)
            if channel["_randomRotation"]:
                angles = np.minimum(rmin, rmax) + np.abs(rmax-rmin) * rng.random(3)
            matrix = basis @ rotation(angles) @ mesh_rotation
            v = (tv * scale) @ matrix.T + pos
            n = (tn / np.maximum(np.abs(scale), 1e-6)) @ matrix.T
            n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-8)
            start = len(verts)
            verts.extend(v * 1.1)
            norms.extend(n)
            uvs.extend(tuv)
            tris.extend(ti + start)
        count += write_mesh(stream, name + " " + channel["name"], verts, norms, uvs, tris, material)
    return count


def export(base, output):
    bundle = base / "Objects/christmas_objects"
    files = [bundle, base / "Textures/christmas_textures"]
    builtin = base.parents[1] / "Resources/unity default resources"
    if builtin.is_file():
        files.append(builtin)
    env = UnityPy.load(*(str(path) for path in files))
    scene = output / "SceneWinter"
    materials = SceneMaterials(scene, "PartyQuestMap/SceneWinter")
    output.mkdir(parents=True, exist_ok=True)
    count = 0
    with (output / "winter.tmp").open("wb") as stream:
        stream.write(b"PQM3" + struct.pack("<I", 0))
        for obj in env.objects:
            if obj.type.name != "GameObject":
                continue
            go = obj.read()
            name = go.m_Name or ""
            spline = name.startswith(("Garland_", "Ornament_", "Ornaments_", "ChristmasLights_"))
            star = name.startswith(("Starlight_prefab", "Starlight_Red_prefab", "GoldStar_Decal"))
            if not spline and not star:
                continue
            parts = {p.type.name: p for p in original.parts(go)}
            if "MeshRenderer" not in parts or "Transform" not in parts:
                continue
            renderer = parts["MeshRenderer"].read()
            if spline:
                for part in original.parts(go):
                    if part.type.name == "MonoBehaviour":
                        tree = part.read_typetree()
                        if "channels" in tree and "_samples" in tree:
                            count += spline_mesh(stream, name, tree, renderer, materials)
            elif "MeshFilter" in parts:
                pointer = parts["MeshFilter"].read().m_Mesh
                if not pointer or not pointer.m_PathID:
                    continue
                handler = MeshHandler(pointer.deref().read())
                handler.process()
                chain = original.chain(parts["Transform"].read())
                vertices = [np.array(original.position(tuple(v[:3]), chain)) * 1.1 for v in handler.m_Vertices]
                normals = [original.normal(tuple(v[:3]), chain) for v in handler.m_Normals]
                if len(normals) != len(vertices):
                    continue
                uv = handler.m_UV0
                if not uv or len(uv) != len(vertices):
                    continue
                for i, tris in enumerate(handler.get_triangles()):
                    pointer = renderer.m_Materials[min(i, len(renderer.m_Materials)-1)]
                    count += write_mesh(stream, name, vertices, normals, [v[:2] for v in uv],
                                        tris, materials.material(pointer))
        stream.seek(4)
        stream.write(struct.pack("<I", count))
    if not count:
        raise ValueError("No winter decorations exported")
    materials.save()
    (output / "winter.tmp").replace(output / "winter.bytes")
    print("Winter decoration meshes", count, "materials", len(materials.materials))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True, help="StreamingAssets/Christmas")
    parser.add_argument("--output", type=Path, default=ROOT / "Assets/LocalGame/Resources/PartyQuestMap")
    args = parser.parse_args()
    export(args.data.resolve(), args.output.resolve())
