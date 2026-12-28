"""Set the laundry appliances and blue bath mat on the upper floor."""
import importlib
import math
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np

fmt = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
FLOOR = 3.473


def align(path):
    data = bytearray(path.read_bytes())
    entries = list(fmt.records(data))
    selected = {}
    for _, _, name, header, offset, nv, _ in entries:
        if name.lower() not in {"d_body", "d_door", "carpetround_blue"}:
            continue
        p = fmt.points(data, offset, nv)
        selected[name.lower()] = (header, offset, nv, p[:, :3].min(0), p[:, :3].max(0))
    if set(selected) != {"d_body", "d_door", "carpetround_blue"}:
        raise ValueError("Expected dryer and blue bath mat")
    dryer_shift = FLOOR - float(selected["d_body"][3][1])
    shifts = {"d_body": dryer_shift, "d_door": dryer_shift,
              "carpetround_blue": FLOOR + 0.01 - float(selected["carpetround_blue"][3][1])}
    for name, (header, offset, nv, lo, hi) in selected.items():
        p = fmt.points(data, offset, nv)
        x, y, z = struct.unpack_from("<3f", data, header + 2)
        shift = shifts[name]
        if abs(shift) > 0.002:
            p[:, 1] += shift
            y += shift
        if name == "d_door" and hi[2] - lo[2] > 0.15:
            # Close the hinged door against the front of the dryer.
            pivot = np.array([x, y, z], dtype=np.float32)
            horizontal = p[:, [0, 2]] - pivot[[0, 2]]
            far = horizontal[np.argmax(np.linalg.norm(horizontal, axis=1))]
            angle = math.atan2(float(far[1]), float(far[0]))
            if not 0.3 < abs(angle) < 1.3:
                raise ValueError("Unexpected dryer door orientation")
            c, s = math.cos(angle), math.sin(angle)
            rotation = np.array([[c, 0, s], [0, 1, 0], [-s, 0, c]], dtype=np.float32)
            p[:, :3] = (p[:, :3] - pivot) @ rotation.T + pivot
            p[:, 3:6] = p[:, 3:6] @ rotation.T
        struct.pack_into("<3f", data, header + 2, x, y, z)
    temporary = path.with_suffix(".laundry.tmp")
    temporary.write_bytes(data)
    temporary.replace(path)
    print("Aligned dryer, dryer door and blue bath mat")


if __name__ == "__main__":
    align(MAP)
