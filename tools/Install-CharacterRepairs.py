"""Install a staged character repair without modifying other character rigs."""
import argparse
import hashlib
import json
from pathlib import Path
import shutil
import struct

from MapDependencies import ROOT

NAMES = ("amy", "arin", "ashley", "brittney", "katherine", "lety", "leah",
         "playerfemale", "rachael", "stephanie", "vickie", "lizkatz", "dojacat")


def digest(path):
    return hashlib.sha256(path.read_bytes()).digest()


def install(stage, destination, backup):
    old = json.loads((destination / "materials.json").read_text(encoding="utf8"))
    new = json.loads((stage / "materials.json").read_text(encoding="utf8"))
    start = int((stage / "repair-material-start.txt").read_text(encoding="ascii"))
    if start != len(old["materials"]) or new["materials"][:start] != old["materials"]:
        raise ValueError("The destination material library changed since staging.")
    if (stage / "roster.txt").read_text(encoding="utf8") != (destination / "roster.txt").read_text(encoding="utf8"):
        raise ValueError("Roster changed since staging.")
    names_file = stage / "repair-names.txt"
    names = tuple(names_file.read_text(encoding="ascii").splitlines()) if names_file.exists() else NAMES
    if not names or len(set(names)) != len(names) or not set(names).issubset(NAMES):
        raise ValueError("Invalid repair selection")
    for name in names:
        data = (stage / (name + ".bytes")).read_bytes()
        if len(data) < 6 or data[:4] not in (b"PQC2", b"PQC3") or not struct.unpack_from("<H", data, 4)[0]:
            raise ValueError("Invalid repaired rig: " + name)
    textures = list((stage / "Textures").glob("*.png"))
    for texture in textures:
        existing = destination / "Textures" / texture.name
        if existing.exists() and digest(existing) != digest(texture):
            raise ValueError("Texture collision: " + texture.name)
    if backup.exists():
        raise ValueError("Choose a new backup directory.")
    backup.mkdir(parents=True)
    for filename in ["materials.json"] + [name + ".bytes" for name in names]:
        shutil.copy2(destination / filename, backup / filename)
    for texture in textures:
        target = destination / "Textures" / texture.name
        if not target.exists():
            shutil.copy2(texture, target)
    for name in names:
        shutil.copy2(stage / (name + ".bytes"), destination / (name + ".bytes"))
    shutil.copy2(stage / "materials.json", destination / "materials.json")
    print("Installed", len(names), "repaired rigs; backup:", backup)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("stage", type=Path)
    parser.add_argument("--destination", type=Path, default=ROOT / "Assets/LocalGame/Resources/PartyQuestCharacters")
    parser.add_argument("--backup", type=Path, required=True)
    args = parser.parse_args()
    install(args.stage, args.destination, args.backup)
