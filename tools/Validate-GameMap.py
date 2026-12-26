"""Validate the local PartyQuest static map without loading Unity or game files."""
import argparse
from collections import Counter
import math
from pathlib import Path
import struct

ROOT = Path(__file__).resolve().parents[1]
DEFAULT = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
NAMES = ("walls", "floors", "ceilings", "stairs", "windows", "doors", "furniture")


def validate(path):
    with path.open("rb") as stream:
        def read(size):
            data = stream.read(size)
            if len(data) != size:
                raise ValueError("Unexpected end of map")
            return data

        def unpack(fmt):
            spec = struct.Struct("<" + fmt)
            return spec.unpack(read(spec.size))

        if read(4) != b"PQM2":
            raise ValueError("Unsupported map format")
        count, = unpack("I")
        if not 0 < count <= 10000:
            raise ValueError("Invalid object count")
        categories = Counter()
        for _ in range(count):
            length, = unpack("H")
            name = read(length).decode("utf8")
            category, has_normals, *values = unpack("BB4f3fII")
            vertices, indices = values[-2:]
            if category >= len(NAMES) or has_normals > 1 or not 0 < vertices <= 5000000:
                raise ValueError(f"Invalid mesh header: {name}")
            if not 0 < indices <= 15000000 or indices % 3:
                raise ValueError(f"Invalid triangles: {name}")
            for row in struct.iter_unpack("<8f", read(vertices * 32)):
                if not all(math.isfinite(v) for v in row) or any(abs(v) > 100 for v in row[:3]):
                    raise ValueError(f"Invalid vertex: {name}")
            for (index,) in struct.iter_unpack("<I", read(indices * 4)):
                if index >= vertices:
                    raise ValueError(f"Invalid index: {name}")
            categories[NAMES[category]] += 1
        if stream.read(1) or not all(categories[k] for k in ("walls", "floors", "stairs")):
            raise ValueError("Incomplete map or trailing data")
        return categories


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("path", nargs="?", type=Path, default=DEFAULT)
    args = parser.parse_args()
    print(dict(validate(args.path)))
