"""Preserve alpha on source surface decals in the exported scene."""
import importlib
import json
import struct

from MapDependencies import ROOT

fmt = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"


def apply(path):
    data = bytearray(path.read_bytes())
    manifest = path.parent / "SceneV3/materials.json"
    content = json.loads(manifest.read_text(encoding="utf8"))
    materials = content["materials"]
    remap = {}
    count = 0
    for _, _, name, _, _, _, subs in fmt.records(data):
        if not name.lower().startswith(("crevicedecal", "edgedecal")):
            continue
        for index, offset, _ in subs:
            if index not in remap:
                material = materials[index]
                if material.get("transparent") and material.get("cutoff", 0) > 0:
                    remap[index] = index
                else:
                    copy = dict(material)
                    copy.update(transparent=True, cutoff=0.02)
                    remap[index] = len(materials)
                    materials.append(copy)
            struct.pack_into("<I", data, offset - 8, remap[index])
            count += 1
    temporary = path.with_suffix(".decals.tmp")
    temporary.write_bytes(data)
    manifest.write_text(json.dumps(content, separators=(",", ":")), encoding="utf8")
    temporary.replace(path)
    print("Preserved alpha for", count, "decal surfaces")


if __name__ == "__main__":
    apply(MAP)
