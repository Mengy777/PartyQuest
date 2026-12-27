"""Publish generated local scene files while preserving Unity import metadata."""
from pathlib import Path
import filecmp
import shutil


def sync_scene(source: Path, destination: Path, same_source=False):
    destination.mkdir(parents=True, exist_ok=True)
    files = sorted(p for p in source.rglob("*") if p.is_file())
    # Update the manifest after its referenced textures and lightmaps.
    files.sort(key=lambda p: p.name == "materials.json")
    for src in files:
        target = destination / src.relative_to(source)
        target.parent.mkdir(parents=True, exist_ok=True)
        if same_source and src.name != "materials.json" and target.is_file() and src.stat().st_size == target.stat().st_size:
            continue
        if target.is_file() and filecmp.cmp(src, target, shallow=False):
            continue
        temporary = target.with_name(target.name + ".tmp")
        shutil.copyfile(src, temporary)
        temporary.replace(target)


if __name__ == "__main__":
    import argparse
    parser = argparse.ArgumentParser()
    parser.add_argument("source", type=Path)
    parser.add_argument("destination", type=Path)
    parser.add_argument("--same-source", action="store_true", help="Reuse equal-size files from the same source and encoder.")
    args = parser.parse_args()
    sync_scene(args.source / "SceneV3", args.destination / "SceneV3", args.same_source)
    shutil.copyfile(args.source / "house.bytes", args.destination / "house.bytes.tmp")
    (args.destination / "house.bytes.tmp").replace(args.destination / "house.bytes")