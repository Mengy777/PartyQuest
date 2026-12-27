"""Validate the generated local scene and report its contents."""
import argparse
from collections import Counter
import json
import math
from pathlib import Path
import struct

ROOT = Path(__file__).resolve().parents[1]
DEFAULT = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
NAMES = ("walls", "floors", "ceilings", "stairs", "windows", "doors", "furniture", "scenery")


def validate(path):
    scene = path.parent / "SceneV3"
    meta = json.loads((scene / "materials.json").read_text(encoding="utf8"))
    materials, lights = meta["materials"], meta["lightmaps"]
    counts = Counter()
    referenced = set()
    with path.open("rb") as stream:
        def read(n):
            data = stream.read(n)
            if len(data) != n:
                raise ValueError("Unexpected end of scene")
            return data

        def unpack(fmt):
            spec = struct.Struct("<" + fmt)
            return spec.unpack(read(spec.size))

        if read(4) != b"PQM3":
            raise ValueError("Expected PQM3 scene")
        count, = unpack("I")
        if not 0 < count <= 20000:
            raise ValueError("Invalid object count")
        for _ in range(count):
            length, = unpack("H")
            name = read(length).decode("utf8")
            category, normals, x, y, z, light, vertices, subs = unpack("BB3fhIH")
            if category >= len(NAMES) or normals > 1 or not -1 <= light < len(lights):
                raise ValueError("Invalid header: " + name)
            if not 0 < vertices <= 5000000 or not 0 < subs <= 256:
                raise ValueError("Invalid mesh dimensions: " + name)
            for row in struct.iter_unpack("<10f", read(vertices * 40)):
                if not all(math.isfinite(v) for v in row):
                    raise ValueError("Invalid vertex: " + name)
            for _ in range(subs):
                material, indices = unpack("II")
                if material >= len(materials) or not 0 < indices <= 15000000 or indices % 3:
                    raise ValueError("Invalid submesh: " + name)
                referenced.add(material)
                for index, in struct.iter_unpack("<I", read(indices * 4)):
                    if index >= vertices:
                        raise ValueError("Invalid index: " + name)
            counts[NAMES[category]] += 1
        if stream.read(1) or not all(counts[k] for k in ("walls", "floors", "stairs")):
            raise ValueError("Incomplete scene or trailing data")
    prefix = "PartyQuestMap/SceneV3/"
    for i in referenced:
        for key in ("base", "normal", "mask", "emissionMap"):
            resource = materials[i][key]
            if resource and (not resource.startswith(prefix) or not
                             (scene / (resource[len(prefix):] + ".png")).is_file()):
                raise ValueError("Missing texture: " + resource)
    for entry in lights:
        for key, ext in (("color", ".bytes"), ("direction", ".png")):
            resource = entry[key]
            if resource and (not resource.startswith(prefix) or not
                             (scene / (resource[len(prefix):] + ext)).is_file()):
                raise ValueError("Missing lightmap: " + resource)
    return {"objects": dict(counts), "materials": len(referenced),
            "bakedLightmaps": sum(bool(x["color"]) for x in lights)}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("path", nargs="?", type=Path, default=DEFAULT)
    args = parser.parse_args()
    print(validate(args.path))
