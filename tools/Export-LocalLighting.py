"""Export the local scene's fixed light positions for moving objects on Quest."""
import argparse
import json
import re
from pathlib import Path
from MapDependencies import ROOT, activate
activate()
import UnityPy
import importlib

original = importlib.import_module("Export-GameMap")
FIXTURE = re.compile(r"^(?:ceiling(?: area)? light(?: baked| right)?|(?:point|spot) light|"
                     r"lamp(?:point| light)|(?:garden|front)\s*lamp(?:outside)?|"
                     r"gardenlight(?:outside[0-9]+)?|front lamp (?:left|right)|"
                     r"hottublight_mixed|flamingo [ab] point light)(?: \([0-9]+\))?$", re.I)
EXCLUDE = re.compile(r"player|character|npc|effect|particle|trigger|camera", re.I)


def export(level, output):
    env = UnityPy.load(str(level))
    lights = {}
    for obj in env.objects:
        if obj.type.name != "Light":
            continue
        light = obj.read()
        go = light.m_GameObject.deref().read()
        if not go.m_IsActive or not light.m_Enabled or not FIXTURE.fullmatch(go.m_Name or ""):
            continue
        if light.m_Type not in (0, 2, 3):
            continue
        parts = {p.type.name: p for p in original.parts(go)}
        if "Transform" not in parts:
            continue
        t = parts["Transform"].read()
        parent, active = t.m_Father, True
        while parent and parent.m_PathID:
            pt = parent.deref().read()
            pg = pt.m_GameObject.deref().read()
            if not pg.m_IsActive or EXCLUDE.search(pg.m_Name or ""):
                active = False
                break
            parent = pt.m_Father
        if not active:
            continue
        pos = original.position((0, 0, 0), original.chain(t))
        if not (-20 < pos[0] < 20 and -1 < pos[1] < 8 and -25 < pos[2] < 15):
            continue
        color = [max(0, min(1, float(getattr(light.m_Color, c)))) for c in "rgb"]
        intensity = max(0, float(light.m_Intensity))
        radius = min(12, max(0.5, float(light.m_Range)))
        if intensity <= 0:
            continue
        key = tuple(round(v, 2) for v in pos)
        entry = dict(position=list(pos), color=color, intensity=intensity, radius=radius)
        if key not in lights or intensity > lights[key]["intensity"]:
            lights[key] = entry
    if not lights:
        raise ValueError("No source lights found")
    output.parent.mkdir(parents=True, exist_ok=True)
    output.write_text(json.dumps({"lights": list(lights.values())}, separators=(",", ":")), encoding="utf8")
    print("Local lights:", len(lights), "intensity range:", min(l["intensity"] for l in lights.values()),
          max(l["intensity"] for l in lights.values()), flush=True)


if __name__ == "__main__":
    p = argparse.ArgumentParser()
    p.add_argument("--data", type=Path, required=True)
    p.add_argument("--output", type=Path, default=ROOT / "Assets/LocalGame/Resources/PartyQuestMap/LocalLights.json")
    a = p.parse_args()
    export(a.data / "level4", a.output)
