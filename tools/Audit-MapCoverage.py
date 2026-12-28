"""Report active, unexported ordinary environment meshes for local review."""
from collections import Counter, defaultdict
import argparse
import json
from pathlib import Path
import re

from MapDependencies import ROOT, activate
activate()
import UnityPy
import MapScene
import importlib

original = importlib.import_module("Export-GameMap")
# Only ordinary room fixtures and household objects are considered.
SAFE = re.compile(
    r"^(?:lp_|sm_)?(?:kitchen|bathroom|livingroom|bedroom|laundry|garage|dining|study|"
    r"wall|floor|ceiling|roof|stair|railing|trim|window|doorframe|"
    r"fridge|refrigerator|freezer|dishwasher|microwave|oven|stove|toaster|"
    r"coffee|kettle|sink|faucet|counter|island|cabinet|cupboard|drawer|"
    r"sofa|couch|armchair|chair|table|desk|shelf|bookshelf|dresser|bed|"
    r"lamp|light|switch|outlet|curtain|blind|rug|carpet|plant|vase|"
    r"computer|keyboard|monitor|television|tv|books?|clock|speaker|"
    r"fence|path|deck|porch|gazebo|hottub|barbecue|grill|fireplace|"
    r"trash|washer|dryer|towel|soap|plate|cup|bottle|fruit|cereal|pencil|pen|"
    r"mirror|faucet|tap|shower|sink|handrail|banister|railing|baseboard|molding|"
    r"trim|pillar|column|beam|doorhandle|doorknob|windowframe|switch|radiator|"
    r"drain|vent|sconce|lightfixture|lampshade|lampstand|tile|wainscot|"
    r"pillow|candle|photoframe|picture)"
    r"[a-z0-9 _().-]*$", re.I)


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True)
    args = parser.parse_args()
    data = args.data.resolve()
    files = [data / "level4", *sorted(data.glob("sharedassets*.assets"))]
    files += [p for p in (data / "resources.assets", data / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    active_cache = {}
    def active(transform):
        ptr = transform.m_Father
        if not ptr or not ptr.m_PathID:
            return True
        key = (id(ptr.assetsfile), ptr.m_FileID, ptr.m_PathID)
        if key not in active_cache:
            parent = ptr.deref().read()
            go = parent.m_GameObject.deref().read()
            active_cache[key] = bool(go.m_IsActive) and active(parent)
        return active_cache[key]

    included = Counter()
    omitted = defaultdict(list)
    for obj in env.objects:
        if obj.type.name != "GameObject" or obj.assets_file.name != "level4":
            continue
        try:
            go = obj.read()
            name = go.m_Name or ""
            if not go.m_IsActive or original.EXCLUDE.search(name) or not SAFE.fullmatch(name):
                continue
            # Lower-detail meshes and helper surfaces are not missing visible objects.
            if re.search(r"lod[1-9]|shadow|helper|blocker|reflection|trigger|backup|light leak|lampp?oint", name, re.I):
                continue
            parts = {p.type.name: p for p in original.parts(go)}
            if "SkinnedMeshRenderer" in parts or not all(k in parts for k in ("Transform", "MeshFilter", "MeshRenderer")):
                continue
            transform = parts["Transform"].read()
            if not active(transform) or not parts["MeshRenderer"].read().m_Enabled:
                continue
            if MapScene.classify(name, original) is not None:
                included[name] += 1
                continue
            pos = original.position((0, 0, 0), original.chain(transform))
            omitted[name].append([round(x, 2) for x in pos])
        except (KeyError, ValueError, AttributeError, TypeError, FileNotFoundError):
            continue
    report = {"included": dict(included), "omitted": dict(omitted)}
    out = ROOT / ".cache" / "coverage"
    out.mkdir(parents=True, exist_ok=True)
    (out / "ordinary-objects.json").write_text(json.dumps(report, indent=2), encoding="utf8")
    print("Included ordinary objects:", sum(included.values()), flush=True)
    print("Omitted ordinary objects:", sum(map(len, omitted.values())), flush=True)
    grouped = Counter()
    for name, rows in omitted.items():
        grouped[re.sub(r" \([0-9]+\)$", "", name).lower()] += len(rows)
    for name, count in grouped.most_common(100):
        print(count, name, flush=True)


if __name__ == "__main__":
    main()
