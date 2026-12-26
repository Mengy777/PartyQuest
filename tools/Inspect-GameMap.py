"""Inspect static architectural objects in a locally installed Unity game.

Reads the installation without modifying it. Writes only to .cache/map-inspection.
No audio, animation, character, or script data is exported.
"""
from __future__ import annotations

import argparse
import json
import os
from pathlib import Path
import re
import sys

ROOT = Path(__file__).resolve().parents[1]
from MapDependencies import activate
activate()
os.environ.setdefault("PYTHONDONTWRITEBYTECODE", "1")
import UnityPy

# Restrict inspection output to ordinary architectural and furniture names.
SAFE_NAME = re.compile(
    r"^(?:[a-z0-9 ._-]*[ _.-])?"
    r"(?:wall|walls|floor|ceiling|roof|window|windows|door|doors|stairs|staircase|"
    r"sofa|couch|table|chair|counter|cabinet|shelf|bookshelf|fridge)"
    r"(?:[ _.-][a-z0-9 ._-]*)?$", re.IGNORECASE
)
UNSAFE_NAME = re.compile(r"sex|nude|naked|adult|fetish|erotic|body|bikini|underwear", re.IGNORECASE)


def components(game_object):
    for entry in game_object.m_Component:
        pointer = getattr(entry, "component", entry)
        try:
            obj = pointer.deref()
            if obj:
                yield obj
        except (KeyError, ValueError, AttributeError):
            continue


def inspect(data: Path, level: str) -> list[dict]:
    files = [data / level]
    files += sorted(data.glob("sharedassets*.assets"))
    files += [p for p in (data / "resources.assets", data / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    rows = []
    for obj in env.objects:
        if obj.type.name != "GameObject":
            continue
        if Path(obj.assets_file.name).name != level:
            continue
        try:
            go = obj.read()
            name = go.m_Name or ""
            if not SAFE_NAME.fullmatch(name) or UNSAFE_NAME.search(name):
                continue
            parts = list(components(go))
            kinds = [p.type.name for p in parts]
            if "SkinnedMeshRenderer" in kinds or "MeshFilter" not in kinds or "MeshRenderer" not in kinds:
                continue
            mesh_filter = next(p for p in parts if p.type.name == "MeshFilter").read()
            mesh = mesh_filter.m_Mesh.deref()
            if not mesh:
                continue
            rows.append({"name": name, "object_id": obj.path_id,
                         "mesh_file": Path(mesh.assets_file.name).name,
                         "mesh_id": mesh.path_id, "mesh_name": mesh.peek_name()})
        except (KeyError, ValueError, AttributeError, TypeError):
            continue
    return sorted(rows, key=lambda row: (row["name"].lower(), row["object_id"]))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", required=True, type=Path)
    parser.add_argument("--level", default="level4", choices=[f"level{i}" for i in range(6)])
    args = parser.parse_args()
    data = args.data.resolve()
    if not (data / args.level).is_file():
        raise SystemExit("Unity level file not found.")
    rows = inspect(data, args.level)
    output = ROOT / ".cache" / "map-inspection"
    output.mkdir(parents=True, exist_ok=True)
    (output / (args.level + ".json")).write_text(json.dumps(rows, indent=2, ensure_ascii=False), encoding="utf-8")
    print(f"{args.level}: {len(rows)} matching static objects; report in {output}")


if __name__ == "__main__":
    main()