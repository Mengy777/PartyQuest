"""Keep skin opaque when source color alpha contains packed material data."""
import argparse
import json
from pathlib import Path
import struct
from MapDependencies import ROOT


def fix(directory, reference_directory=None, mutable_from=0):
    manifest = directory / "materials.json"
    data = json.loads(manifest.read_text(encoding="utf8"))
    used = set()
    skin_indices = {}
    for name in (directory / "roster.txt").read_text(encoding="utf8").splitlines():
        source = directory / (name + ".bytes")
        if not source.exists() and reference_directory is not None:
            source = reference_directory / (name + ".bytes")
        b = source.read_bytes()
        at = 4

        def read(fmt):
            nonlocal at
            result = struct.unpack_from("<" + fmt, b, at)
            at += struct.calcsize("<" + fmt)
            return result

        def string():
            nonlocal at
            size, = read("H")
            result = b[at:at + size].decode("utf8")
            at += size
            return result

        bones, = read("H")
        for _ in range(bones):
            string()
            read("i10f")
        parts, = read("H")
        for _ in range(parts):
            label = string()
            head, vertices = read("BI")
            at += vertices * 56
            submeshes, = read("H")
            for _ in range(submeshes):
                material, count = read("II")
                # Opaque clothing and skin use alpha for packed material data.
                # Hair and lashes retain their separately exported cutout masks.
                if label == "Skin" or not head:
                    used.add(material)
                if label == "Skin":
                    skin_indices.setdefault(name, []).append(material)
                at += count * 4
    for index in used:
        if index < mutable_from:
            continue
        data["materials"][index]["cutoff"] = 0
        data["materials"][index]["transparent"] = False
    materials = data["materials"]
    def reference(character):
        candidates = [materials[i] for i in skin_indices[character]
                      if materials[i].get("base") and materials[i].get("normal")]
        if not candidates:
            raise ValueError(f"No textured skin reference for {character}")
        return candidates[0]
    female, male = reference("amy"), reference("frank")
    for character, indices in skin_indices.items():
        for index in indices:
            if index < mutable_from:
                continue
            material = materials[index]
            if material.get("base") != female["base"]:
                continue
            source = male if character in {"dan", "derek", "frank", "patrick", "playermale"} else female
            if source is male:
                for key in ("base", "baseWrap", "baseST"):
                    material[key] = source[key]
            if not material.get("normal"):
                for key in ("normal", "normalWrap", "normalST", "normalScale"):
                    material[key] = source[key]
    manifest.write_text(json.dumps(data, separators=(",", ":")), encoding="utf8")
    print("Opaque skin and clothing materials:", len(used))


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("directory", type=Path, nargs="?", default=ROOT / "Assets/LocalGame/Resources/PartyQuestCharacters")
    fix(p.parse_args().directory)
