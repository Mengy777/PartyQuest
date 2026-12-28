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
    names = Counter()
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
            names[name.casefold()] += 1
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
                if name == "mHEP_HotTub_Water" and not materials[material].get("water"):
                    raise ValueError("Hot tub water material is missing")
                referenced.add(material)
                if name.lower().startswith("f_grass_") and not materials[material].get("base"):
                    raise ValueError("Missing grass texture: " + name)
                for index, in struct.iter_unpack("<I", read(indices * 4)):
                    if index >= vertices:
                        raise ValueError("Invalid index: " + name)
            counts[NAMES[category]] += 1
        if stream.read(1) or not all(counts[k] for k in ("walls", "floors", "stairs")):
            raise ValueError("Incomplete scene or trailing data")
    required = ("frontdoor_door", "doorframea", "doorframeb",
                "bedsidetable_left", "bedsidetable_right",
                "mhep_hottub", "mhep_hottub_water",
                "house_exterior_lod0", "wooddeck", "lp_path", "f_grass_plain_lod0",
                "lp_gazebo", "gazebo rug", "lp_path_lining_", "coffeetable", "drawera",
                "bodyexternal", "cabinetdoor_topnarrow_l_lp", "cabinetdoor_topnarrow_r_lp",
                "kitcken_accessory_1", "kitcken_accessory_2", "block_lp")
    missing = [name for name in required if not any(n.startswith(name) for n in names)]
    if missing:
        raise ValueError("Missing house or yard objects: " + ", ".join(missing))
    lining = sum(v for k, v in names.items() if k.startswith("lp_path_lining_"))
    if lining < 100:
        raise ValueError("Incomplete garden path edging: " + str(lining))
    expected_details = {
        "pillow2": 4, "candlebig_lod0": 3, "candlesmall_lod0": 4,
        "picture01_": 6, "picture02_": 6, "photoframe": 9,
        "diningcabinetdoor_": 4, "diningdeskdrawer_": 2, "diningbottle_": 6,
        "diningfrankchair": 1, "sourcedoorframe_": 18, "openabledoor_": 25,
    }
    for prefix, minimum in expected_details.items():
        actual = sum(value for name, value in names.items() if name.startswith(prefix))
        if actual < minimum:
            raise ValueError(f"Missing scene details: {prefix} ({actual}/{minimum})")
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
    for height in ("Low", "Middle", "High"):
        path = scene.parent / ("OutdoorLight" + height + ".png")
        with path.open("rb") as image:
            header = image.read(24)
        if header[:8] != b"\x89PNG\r\n\x1a\n" or struct.unpack(">II", header[16:24]) != (512, 512):
            raise ValueError("Invalid outdoor lighting field: " + str(path))
    backing = scene.parent / "InteriorBacking.bytes"
    with backing.open("rb") as stream:
        dimensions = struct.unpack("<III", stream.read(12))
    if dimensions != (85, 31, 244) or backing.stat().st_size != 12 + 85 * 31 * 244 * 4:
        raise ValueError("Invalid interior backing volume")
    for floor in ("Lower", "Upper"):
        contact = scene.parent / ("FloorContact" + floor + ".png")
        with contact.open("rb") as image:
            header = image.read(24)
        if header[:8] != b"\x89PNG\r\n\x1a\n" or struct.unpack(">II", header[16:24]) != (1024, 768):
            raise ValueError("Invalid floor contact map: " + str(contact))
    return {"objects": dict(counts), "keyObjects": {n: sum(v for k, v in names.items() if k.startswith(n)) for n in required},
            "materials": len(referenced),
            "bakedLightmaps": sum(bool(x["color"]) for x in lights)}


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("path", nargs="?", type=Path, default=DEFAULT)
    args = parser.parse_args()
    print(validate(args.path))
