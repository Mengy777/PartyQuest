"""Export the selected static environment, its materials and baked lighting.

Reads a local Unity installation. Writes licensed scene data under Assets/LocalGame,
which is excluded from Git. No audio, scripts, characters or animations are exported.
"""
from __future__ import annotations

import argparse
import importlib
import math
from pathlib import Path
import re
import struct
import sys

from MapDependencies import ROOT, activate
activate()
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler

CATEGORIES = {
    "wall": (0, (0.78, 0.72, 0.61, 1.0)),
    "floor": (1, (0.49, 0.32, 0.19, 1.0)),
    "ceiling": (2, (0.88, 0.85, 0.77, 1.0)),
    "stairs": (3, (0.43, 0.29, 0.18, 1.0)),
    "window": (4, (0.42, 0.61, 0.68, 1.0)),
    "door": (5, (0.40, 0.28, 0.18, 1.0)),
    "furniture": (6, (0.41, 0.49, 0.44, 1.0)),
}
EXCLUDE = re.compile(r"sex|nude|naked|adult|fetish|erotic|body|bikini|underwear|player|character|camera|phone|illumination|hooks", re.I)


def category(name):
    if EXCLUDE.search(name): return None
    n = name.lower()
    if re.search(r"_lod[1-9](?:\D|$)", n) or "_shadow" in n: return None
    if re.fullmatch(r"walls(?:_[0-9]+|_garage)", n): return "wall"
    if re.fullmatch(r"floor(?:[0-9]+|[ _][a-z0-9_ .-]+)?", n): return "floor"
    if re.fullmatch(r"ceiling(?:[0-9]+|[ _][a-z0-9_ .-]+)?", n): return "ceiling"
    if re.fullmatch(r"stairs(?:[ _][0-9]+)?", n): return "stairs"
    if re.fullmatch(r"(?:window|window_narrow|window_small|window_wide)(?:[ _](?:glass|[0-9]+))?", n): return "window"
    if re.fullmatch(r"(?:door|door_slide|frontdoor_door|garage_door|lp_kitchen_[a-h]_door(?:_[lr])?|cabinet_doors)(?: [0-9]+)?", n): return "door"
    if re.fullmatch(r"(?:alu_chair|couch_lg2|porch_table|cabinet|fridge_prefab|sofa|table|chair|counter|shelf|bookshelf)(?:[ _][0-9]+)?", n): return "furniture"
    if re.fullmatch(r"(?:desk(?: drawer)?|tv(?:_hanging|_masterbedroomfallback)?|bed|plant(?:_[a-z0-9]+)*|carpet(?:_[a-z0-9]+)*|lp_lamp_[a-z][0-9]+(?:_shade|_prefab)?|lp_kitchen_[a-h]_(?:prefab|drawer))", n): return "furniture"
    if re.fullmatch(
        r"(?:armchair|chairleather_lod0|dresser|deskglass|sofabig(?:leather)?|sofasmall|"
        r"bathroomsink(?:_doorstatic)?|kitchensetcombined|shelf[ab]|"
        r"curtain(?:[12]|_lod0|_holder[1-5])|blinds_(?:narrow|wide)_lod0|"
        r"lamp(?:ceiling(?:_colored|_birch)?|floor_bulb|desk|table(?:_bulb)?|fluor(?:small)?|wall(?:_noshadow)?)|"
        r"plant[ab]_lod0|plant5|vase[a-f]_lod0|book[a-h]|booksset[ab])"
        r"(?: [0-9]+| \([0-9]+\))?", n): return "furniture"
    return None
def tup(v, axes):
    return tuple(float(getattr(v, a)) for a in axes)


def rotate(q, v):
    x, y, z, w = q
    vx, vy, vz = v
    tx, ty, tz = 2*(y*vz-z*vy), 2*(z*vx-x*vz), 2*(x*vy-y*vx)
    return (vx+w*tx+y*tz-z*ty, vy+w*ty+z*tx-x*tz, vz+w*tz+x*ty-y*tx)


def chain(transform):
    result = []
    visited = set()
    while transform is not None:
        result.append((tup(transform.m_LocalPosition, "xyz"),
                       tup(transform.m_LocalRotation, "xyzw"),
                       tup(transform.m_LocalScale, "xyz")))
        parent = transform.m_Father
        if not parent or not parent.m_PathID:
            break
        key = (parent.m_FileID, parent.m_PathID, id(parent.assetsfile))
        if key in visited or len(result) > 100:
            raise ValueError("Transform cycle")
        visited.add(key)
        transform = parent.deref().read()
    return result


def position(v, transforms):
    for p, q, s in transforms:
        v = rotate(q, (v[0]*s[0], v[1]*s[1], v[2]*s[2]))
        v = (v[0]+p[0], v[1]+p[1], v[2]+p[2])
    return v


def normal(v, transforms):
    for _, q, s in transforms:
        v = rotate(q, tuple(v[i] / s[i] if abs(s[i]) > 1e-8 else 0 for i in range(3)))
    length = math.sqrt(sum(x*x for x in v))
    return tuple(x/length for x in v) if length > 1e-8 else (0.0, 1.0, 0.0)


def parts(go):
    for entry in go.m_Component:
        try:
            yield getattr(entry, "component", entry).deref()
        except (ValueError, KeyError, FileNotFoundError):
            continue


def export(data, output):
    import shutil
    import tempfile
    from MapScene import export_scene
    from SyncLocalScene import sync_scene
    stage_root = ROOT / ".cache" / "map-export"
    stage_root.mkdir(parents=True, exist_ok=True)
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(dir=stage_root) as temporary:
        stage = Path(temporary)
        export_scene(data, stage / "house.bytes", stage / "SceneV3", sys.modules[__name__])
        bedside = importlib.import_module("Export-BedsideTables")
        bedside.append(data, stage / "house.bytes")
        importlib.import_module("Export-StaticSkins").append(data, stage / "house.bytes")
        importlib.import_module("Export-ClosetDoors").append(data, stage / "house.bytes")
        importlib.import_module("Export-InteriorDoors").append(data, stage / "house.bytes")
        importlib.import_module("Place-EaselCanvas").place(stage / "house.bytes")
        importlib.import_module("Align-SceneDisplays").align(stage / "house.bytes")
        dining = importlib.import_module("Polish-DiningRoom")
        dining.append(data, stage / "house.bytes")
        importlib.import_module("Export-OpenableDoors").append(data, stage / "house.bytes")
        importlib.import_module("Export-OpenableDrawers").append(data, stage / "house.bytes")
        importlib.import_module("Export-FridgeContents").append(data, stage / "house.bytes")
        foliage = importlib.import_module("Trim-GroundFoliage")
        foliage.trim(stage / "house.bytes")
        importlib.import_module("Fix-DecalMaterials").apply(stage / "house.bytes")
        sync_scene(stage / "SceneV3", output.parent / "SceneV3")
        temporary_map = output.with_suffix(".tmp")
        shutil.copyfile(stage / "house.bytes", temporary_map)
        temporary_map.replace(output)
        # Outdoor light fields use only fixed lamps from the same local scene.
        lighting = importlib.import_module("Export-OutdoorLighting")
        lighting.bake(lighting.collect(data / "level4"), output.parent)
        importlib.import_module("Export-LocalLighting").export(data / "level4", output.parent / "LocalLights.json")
        backing = importlib.import_module("Export-InteriorBacking")
        backing.bake(output, output.parent / "InteriorBacking.bytes")
        contact = importlib.import_module("Export-FloorContact")
        contact.bake(output, output.parent)

def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--output", type=Path, default=ROOT / "Assets" / "LocalGame" / "Resources" / "PartyQuestMap" / "house.bytes")
    args = parser.parse_args()
    data = args.data.resolve()
    if not (data / "level4").is_file():
        raise SystemExit("Missing level4 in the supplied game data folder.")
    export(data, args.output.resolve())


if __name__ == "__main__":
    main()
