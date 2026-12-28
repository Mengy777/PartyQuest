"""Place the entry lamp on its console, clear of the stair landing."""
import importlib
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np

fmt = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"


def align(path):
    data = bytearray(path.read_bytes())
    entries = list(fmt.records(data))
    lamp = next(e for e in entries if e[2] == "DonutLamp_prefab")
    points = fmt.points(data, lamp[4], lamp[5])
    center = (points[:, :3].min(0) + points[:, :3].max(0)) * .5
    shift = np.array([2.24, center[1] + 1.37 - points[:, 1].min(), 4.76]) - center
    points[:, :3] += shift
    pivot = np.array(struct.unpack_from("<3f", data, lamp[3] + 2)) + shift
    struct.pack_into("<3f", data, lamp[3] + 2, *pivot)
    temporary = path.with_suffix(".lamp.tmp")
    temporary.write_bytes(data)
    temporary.replace(path)
    print("Placed entry lamp on console")


if __name__ == "__main__":
    align(MAP)
