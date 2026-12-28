"""Correct the garage vent and fence intrusion using the exterior wall plane."""
import importlib
import re
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np

fmt = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
WALL_X = -9.006
OUTSIDE_X = WALL_X - 0.006


def clip_fence(vertices, subs):
    """Clip triangles to the exterior side of the garage wall, preserving UVs."""
    extra = []
    result = []
    for material, triangles in subs:
        kept = []
        for tri in triangles:
            polygon = list(map(int, tri))
            clipped = []
            for a, b in zip(polygon, polygon[1:] + polygon[:1]):
                va, vb = vertices[a], vertices[b]
                ina, inb = va[0] <= OUTSIDE_X, vb[0] <= OUTSIDE_X
                if ina:
                    clipped.append(a)
                if ina != inb:
                    t = (OUTSIDE_X - va[0]) / (vb[0] - va[0])
                    extra.append(va + t * (vb - va))
                    clipped.append(len(vertices) + len(extra) - 1)
            for j in range(1, len(clipped) - 1):
                kept.append((clipped[0], clipped[j], clipped[j + 1]))
        if kept:
            result.append((material, np.asarray(kept, dtype="<u4")))
    if extra:
        vertices = np.vstack((vertices, extra)).astype("<f4")
    return vertices, result


def correct(path):
    data = path.read_bytes()
    output = bytearray(b"PQM3\0\0\0\0")
    count = vents = fences = 0
    for start, end, name, header, offset, nv, sub in fmt.records(data):
        p = fmt.points(data, offset, nv)
        if not nv:
            output.extend(data[start:end])
            count += 1
            continue
        lo, hi = p[:, :3].min(0), p[:, :3].max(0)
        if name.lower() == "ventcover" and -8.1 < lo[0] < -7.8 and 2.1 < lo[2] < 2.3:
            delta = OUTSIDE_X - hi[0]
            record = bytearray(data[start:end])
            local_header = header - start
            x, y, z = struct.unpack_from("<3f", record, local_header + 2)
            struct.pack_into("<3f", record, local_header + 2, x + delta, y, z)
            local_p = fmt.points(record, offset - start, nv)
            local_p[:, 0] += delta
            output.extend(record)
            vents += 1
        elif (re.fullmatch(r"FenceDark_Backyard_Tile(?: \([0-9]+\))?", name, re.I)
              and 4.97 < lo[2] < 5.02 and 5.1 < hi[2] < 5.15
              and lo[0] < OUTSIDE_X and OUTSIDE_X + 0.00001 < hi[0] < -8.0):
            vertices, subs = clip_fence(p.copy(), list(zip(
                [s[0] for s in sub], fmt.faces(data, sub))))
            if not subs:
                continue
            h = list(struct.unpack_from("<BB3fhIH", data, header))
            h[-2], h[-1] = len(vertices), len(subs)
            output.extend(data[start:header])
            output.extend(struct.pack("<BB3fhIH", *h))
            output.extend(vertices.astype("<f4").tobytes())
            for material, tri in subs:
                output.extend(struct.pack("<II", material, tri.size))
                output.extend(tri.tobytes())
            fences += 1
        else:
            output.extend(data[start:end])
        count += 1
    if vents not in (0, 1):
        raise ValueError("Unexpected number of garage vents")
    struct.pack_into("<I", output, 4, count)
    temp = path.with_suffix(".garage.tmp")
    temp.write_bytes(output)
    temp.replace(path)
    print(f"Garage correction: {vents} vent, {fences} fence sections")
    return vents, fences


if __name__ == "__main__":
    correct(MAP)
