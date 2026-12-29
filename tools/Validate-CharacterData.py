"""Validate locally exported character meshes without requiring Unity."""
import argparse
import math
from pathlib import Path
import struct
from MapDependencies import ROOT, activate
activate()
import numpy as np


def validate(directory):
    names = (directory / "roster.txt").read_text(encoding="utf8").splitlines()
    materials = __import__("json").loads((directory / "materials.json").read_text(encoding="utf8"))["materials"]
    for name in names:
        data = (directory / (name + ".bytes")).read_bytes()
        offset = 4
        if data[:4] not in (b"PQC1", b"PQC2", b"PQC3"):
            raise ValueError(name + ": invalid header")

        def unpack(fmt):
            nonlocal offset
            result = struct.unpack_from("<" + fmt, data, offset)
            offset += struct.calcsize("<" + fmt)
            return result

        def string():
            nonlocal offset
            size, = unpack("H")
            text = data[offset:offset + size].decode("utf8")
            offset += size
            return text

        bones, = unpack("H")
        for i in range(bones):
            string()
            parent, *pose = unpack("i10f")
            if parent >= i or parent < -1 or not all(math.isfinite(v) for v in pose):
                raise ValueError(name + ": invalid bone hierarchy")
        parts, = unpack("H")
        legs = False
        for _ in range(parts):
            part = string()
            head, count = unpack("BI")
            if head > 1 or count == 0:
                raise ValueError(name + ": invalid part " + part)
            # 8 floats, 4 bone indices, 4 weights.
            dtype = np.dtype([("v", "<f4", (8,)), ("bone", "<u2", (4,)), ("w", "<f4", (4,))])
            rows = np.frombuffer(data, dtype=dtype, count=count, offset=offset)
            offset += count * dtype.itemsize
            if not np.isfinite(rows["v"]).all() or not np.isfinite(rows["w"]).all():
                raise ValueError(name + ": nonfinite geometry")
            if rows["bone"].max() >= bones or np.any(abs(rows["w"].sum(1) - 1) > 0.02):
                raise ValueError(name + ": invalid skin weights")
            if part == "Skin":
                v = rows["v"]
                legs = bool(np.any((v[:, 1] < .6) & (v[:, 0] < -.025)) and
                            np.any((v[:, 1] < .6) & (v[:, 0] > .025)))
            subs, = unpack("H")
            for _ in range(subs):
                mat, size = unpack("II")
                if mat >= len(materials) or size % 3 or size == 0:
                    raise ValueError(name + ": invalid submesh")
                indices = np.frombuffer(data, dtype="<u4", count=size, offset=offset)
                offset += size * 4
                if indices.max() >= count:
                    raise ValueError(name + ": invalid triangle index")
        if not legs or offset != len(data):
            raise ValueError(name + ": incomplete lower body or trailing data")
    print("Validated character rigs:", len(names))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("directory", type=Path, nargs="?", default=ROOT / "Assets/LocalGame/Resources/PartyQuestCharacters")
    validate(parser.parse_args().directory)
