"""Validate the locally exported Winter meshes and material references."""
import json
import math
from pathlib import Path
import struct

ROOT = Path(__file__).resolve().parents[1] / "Assets/LocalGame/Resources/PartyQuestMap"


def validate(root=ROOT):
    scene = root / "SceneWinter"
    materials = json.loads((scene / "materials.json").read_text(encoding="utf8"))["materials"]
    names = []
    with (root / "winter.bytes").open("rb") as stream:
        def read(size):
            value = stream.read(size)
            if len(value) != size:
                raise ValueError("Truncated Winter scene")
            return value

        def unpack(fmt):
            spec = struct.Struct("<" + fmt)
            return spec.unpack(read(spec.size))

        if read(4) != b"PQM3":
            raise ValueError("Invalid Winter scene format")
        count, = unpack("I")
        if not 0 < count <= 20000:
            raise ValueError("Invalid Winter mesh count")
        for _ in range(count):
            size, = unpack("H")
            name = read(size).decode("utf8")
            names.append(name)
            category, normals, x, y, z, light, vertices, subs = unpack("BB3fhIH")
            if (category, normals, light, subs) != (7, 1, -1, 1) or not 0 < vertices <= 5000000:
                raise ValueError("Invalid Winter mesh: " + name)
            for row in struct.iter_unpack("<10f", read(vertices * 40)):
                if not all(math.isfinite(v) for v in row):
                    raise ValueError("Invalid Winter vertex: " + name)
            material, indices = unpack("II")
            if material >= len(materials) or not 0 < indices <= 15000000 or indices % 3:
                raise ValueError("Invalid Winter triangles: " + name)
            for index, in struct.iter_unpack("<I", read(indices * 4)):
                if index >= vertices:
                    raise ValueError("Invalid Winter index: " + name)
        if stream.read(1):
            raise ValueError("Trailing Winter scene data")
    for prefix in ("Garland_Kitchen", "Garland_Gazebo", "ChristmasLights_House", "GoldStar_Decal"):
        if not any(name.startswith(prefix) for name in names):
            raise ValueError("Missing Winter decoration: " + prefix)
    for material in materials:
        for key in ("base", "normal", "mask", "emissionMap"):
            resource = material.get(key, "")
            prefix = "PartyQuestMap/SceneWinter/"
            if resource and (not resource.startswith(prefix) or
                             not (scene / (resource[len(prefix):] + ".png")).is_file()):
                raise ValueError("Missing Winter texture: " + resource)
    return count


if __name__ == "__main__":
    print("Validated Winter meshes:", validate())
