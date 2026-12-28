"""Align upper-floor furniture and its supported objects with the exported floor.

The source has several unbatched furniture meshes below the batched upper floor.
Move the furniture and objects resting on it together. The original game is untouched.
"""
import argparse
import importlib
import re
import struct
from pathlib import Path

from MapDependencies import ROOT, activate
activate()
import numpy as np

audit = importlib.import_module("Audit-ObjectPlacement")
format_tools = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
SEEDS = {"planta_lod0", "desk", "ashleysbed_mdl", "washer",
         "bedsidetable_left", "bedsidetable_right"}
PROP = re.compile(r"^(?:lp_)?(?:deskglass|lamp|bulb|shade|book|notebook|pencil|calculator|"
                  r"keyboard|remote|vase|plant|cup|plate|soap|towel|candle|"
                  r"photoframe|pillow|computer|monitor|laptop)[a-z0-9 _().-]*$", re.I)
FLOOR_HEIGHT = 3.473


def include_light_parts(path, shifts, objects):
    # Bulbs can sit inside a shade without touching its mesh. Their shared
    # transform pivot identifies the lamp assembly more reliably than a ray.
    names = {o["index"]: o["name"] for o in objects}
    data = path.read_bytes()
    pivots = {}
    for index, (_, _, name, header, _, _, _) in enumerate(format_tools.records(data)):
        pivots[index] = np.array(struct.unpack_from("<3f", data, header + 2))
    lamps = [i for i in shifts if re.search(r"lamp", names.get(i, ""), re.I)]
    for index, name in names.items():
        if index in shifts or not re.match(r"^(?:bulbs?|shade|lampshade)(?:$|[ _()0-9])", name, re.I):
            continue
        for lamp in lamps:
            if np.linalg.norm(pivots[index] - pivots[lamp]) < 0.015:
                shifts[index] = shifts[lamp]
                break


def align(path, dry_run=False):
    objects = audit.prepare(audit.read_map(path), False)
    seeds = [o for o in objects if o["category"] == 6 and o["name"].lower() in SEEDS
             and 3.10 <= o["lo"][1] <= 3.31]
    if not seeds and all(any(o["name"].lower() == n and 3.42 <= o["lo"][1] <= 3.52
                             for o in objects) for n in SEEDS):
        return {}
    if len(seeds) != len(SEEDS) or {o["name"].lower() for o in seeds} != SEEDS:
        raise ValueError("Unexpected upper-floor furniture layout")
    shifts = {o["index"]: FLOOR_HEIGHT - float(o["lo"][1]) for o in seeds}
    by_index = {o["index"]: o for o in objects}
    candidates = [o for o in objects if o["category"] == 6 and PROP.fullmatch(o["name"])
                  and 3.10 <= o["lo"][1] <= 6.5 and o["index"] not in shifts]
    # Follow support relationships through stacked objects as well as lamps and frames.
    while True:
        additions = {}
        for obj in candidates:
            if obj["index"] in shifts:
                continue
            result = audit.support(obj, [by_index[i] for i in shifts])
            if not result or result["gap"] is None:
                continue
            parent = result.get("surfaceIndex")
            minimum_samples = 1 if obj["name"].lower() == "deskglass" else 2
            if parent in shifts and -0.04 <= result["gap"] <= 0.08 and result["closeSamples"] >= minimum_samples:
                additions[obj["index"]] = shifts[parent]
        if not additions:
            break
        shifts.update(additions)
    include_light_parts(path, shifts, objects)
    for obj in objects:
        if obj["index"] in shifts:
            print(obj["index"], obj["name"], "raise", round(shifts[obj["index"]], 4), flush=True)
    if dry_run:
        return shifts
    data = bytearray(path.read_bytes())
    for index, (_, _, name, header, vertex, nv, _) in enumerate(format_tools.records(data)):
        if index not in shifts:
            continue
        delta = shifts[index]
        x, y, z = struct.unpack_from("<3f", data, header + 2)
        struct.pack_into("<3f", data, header + 2, x, y + delta, z)
        p = format_tools.points(data, vertex, nv)
        p[:, 1] += delta
    temporary = path.with_suffix(".alignment.tmp")
    temporary.write_bytes(data)
    temporary.replace(path)
    return shifts


def clear_bed_wall(path, dry_run=False):
    objects = audit.prepare(audit.read_map(path), False)
    beds = [o for o in objects if o["name"].lower() == "ashleysbed_mdl" and o["category"] == 6]
    if len(beds) != 1:
        raise ValueError("Expected one upper-floor bed")
    bed = beds[0]
    # The bedroom side of the tiled partition ends at x=4.38.
    distance = 4.39 - float(bed["lo"][0])
    if distance <= 0.01:
        return {}
    if distance > 0.5:
        raise ValueError("Unexpected bedroom wall clearance")
    selected = {bed["index"]: distance}
    by_index = {o["index"]: o for o in objects}
    candidates = [o for o in objects if o["category"] == 6 and PROP.fullmatch(o["name"])
                  and 3.10 <= o["lo"][1] <= 6.5]
    while True:
        additions = {}
        for obj in candidates:
            if obj["index"] in selected:
                continue
            result = audit.support(obj, [by_index[i] for i in selected])
            if result and result["gap"] is not None and -0.04 <= result["gap"] <= 0.08 and result["closeSamples"] >= 2:
                additions[obj["index"]] = distance
        if not additions:
            break
        selected.update(additions)
    include_light_parts(path, selected, objects)
    for index in selected:
        print(index, by_index[index]["name"], "move away from wall", round(distance, 4), flush=True)
    if dry_run:
        return selected
    data = bytearray(path.read_bytes())
    for index, (_, _, _, header, vertex, nv, _) in enumerate(format_tools.records(data)):
        if index not in selected:
            continue
        x, y, z = struct.unpack_from("<3f", data, header + 2)
        struct.pack_into("<3f", data, header + 2, x + distance, y, z)
        format_tools.points(data, vertex, nv)[:, 0] += distance
    temporary = path.with_suffix(".wall-clearance.tmp")
    temporary.write_bytes(data)
    temporary.replace(path)
    return selected


def settle_bed_desk_props(path, dry_run=False):
    # Loose stationery sits above the integrated desk. Move the group together
    # so the spacing of stacked items is preserved.
    objects = audit.prepare(audit.read_map(path), False)
    bed = next(o for o in objects if o["name"].lower() == "ashleysbed_mdl" and o["category"] == 6)
    candidates = []
    for obj in objects:
        if obj["category"] != 6 or not re.match(
                r"^(?:pencil|notebook|ruler|calculator|cup|book)", obj["name"], re.I):
            continue
        center = (obj["lo"] + obj["hi"]) * 0.5
        if not (bed["lo"][0] <= center[0] <= bed["hi"][0]
                and bed["lo"][2] <= center[2] <= bed["hi"][2]
                and 3.7 <= center[1] <= 5.3):
            continue
        result = audit.support(obj, [bed])
        if result and result["gap"] is not None and 0.075 <= result["gap"] <= 0.115 \
                and result["nearSamples"] >= 2:
            candidates.append((obj, result["gap"]))
    if not candidates:
        return {}
    anchors = [gap for _, gap in candidates if gap <= 0.09]
    if len(anchors) < 3:
        raise ValueError("Cannot establish the desk prop group offset")
    offset = float(np.median(anchors))
    selected = {obj["index"]: -offset for obj, _ in candidates}
    for obj, gap in candidates:
        print(obj["index"], obj["name"], "settle on desk", round(offset, 4), "gap", gap, flush=True)
    if dry_run:
        return selected
    data = bytearray(path.read_bytes())
    for index, (_, _, _, header, vertex, nv, _) in enumerate(format_tools.records(data)):
        if index not in selected:
            continue
        x, y, z = struct.unpack_from("<3f", data, header + 2)
        struct.pack_into("<3f", data, header + 2, x, y - offset, z)
        format_tools.points(data, vertex, nv)[:, 1] -= offset
    temporary = path.with_suffix(".desk-props.tmp")
    temporary.write_bytes(data)
    temporary.replace(path)
    return selected


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--map", type=Path, default=MAP)
    parser.add_argument("--dry-run", action="store_true")
    args = parser.parse_args()
    print("Aligned upper-floor objects:", len(align(args.map, args.dry_run)), flush=True)
    print("Bedroom wall clearance:", len(clear_bed_wall(args.map, args.dry_run)), flush=True)
    print("Settled desk props:", len(settle_bed_desk_props(args.map, args.dry_run)), flush=True)
