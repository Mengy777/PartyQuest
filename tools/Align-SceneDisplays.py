"""Align the bedroom television image and restore the source display material."""
import importlib
import json
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np

fmt = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"


def align(path):
    data = bytearray(path.read_bytes())
    entries = list(fmt.records(data))
    named = {}
    for entry in entries:
        named.setdefault(entry[2], []).append(entry)
    frame = named["TV_Hanging"][0]
    image = named["TV_masterbedroomfallback"][0]
    frame_points = fmt.points(data, frame[4], frame[5])[:, :3]
    image_points = fmt.points(data, image[4], image[5])
    center = (frame_points.min(0) + frame_points.max(0)) * .5
    old = (image_points[:, :3].min(0) + image_points[:, :3].max(0)) * .5
    desired = center.copy()
    desired[0] = frame_points[:, 0].min() - .002
    shift = desired - old
    image_points[:, :3] += shift
    pivot = np.array(struct.unpack_from("<3f", data, image[3] + 2)) + shift
    struct.pack_into("<3f", data, image[3] + 2, *pivot)
    for item in named.get("OwlPic", []):
        struct.pack_into("<h", data, item[3] + 14, -1)

    manifest = path.parent / "SceneV3/materials.json"
    content = json.loads(manifest.read_text(encoding="utf8"))
    materials = content["materials"]
    ui = next(m for m in materials if m.get("emissionMap", "").endswith("_426"))
    for item in named.get("Screen", []):
        for index, _, _ in item[6]:
            screen = materials[index]
            screen.update(emissionMap=ui["emissionMap"], emission=ui["emission"],
                          emissionST=ui["emissionST"], emissionWrap=ui["emissionWrap"])
    temporary = path.with_suffix(".displays.tmp")
    temporary.write_bytes(data)
    manifest.write_text(json.dumps(content, separators=(",", ":")), encoding="utf8")
    temporary.replace(path)
    print("Aligned bedroom television and restored display artwork")


if __name__ == "__main__":
    align(MAP)
