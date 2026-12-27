"""Bake a low-cost outdoor light field from the local scene's fixed lamps."""
import argparse
import importlib
import json
import math
from pathlib import Path
import re

from MapDependencies import ROOT, activate
activate()
import numpy as np
from PIL import Image
import UnityPy

original = importlib.import_module("Export-GameMap")
LAMP = re.compile(
    r"^(?:GardenLight(?:Outside[0-9]+)?(?: \([0-9]+\))?|Front Lamp (?:Left|Right)|"
    r"Ceiling Area Light Baked(?: \([0-9]+\))?|Ceiling light Right|"
    r"HotTubLight_Mixed(?: \([0-9]+\))?|Flamingo [AB] Point Light|Escape Hatch Point Light)$", re.I)
HEIGHTS = (0.15, 1.5, 3.5)
X_MIN, X_MAX, Z_MIN, Z_MAX = -20.0, 20.0, -25.0, 15.0


def active(transform):
    parent = transform.m_Father
    if not parent or not parent.m_PathID:
        return True
    t = parent.deref().read()
    return bool(t.m_GameObject.deref().read().m_IsActive) and active(t)


def collect(level):
    env = UnityPy.load(str(level))
    lights = {}
    for obj in env.objects:
        if obj.type.name != "Light":
            continue
        light = obj.read()
        go = light.m_GameObject.deref().read()
        name = go.m_Name or ""
        if not LAMP.fullmatch(name) or not go.m_IsActive or not light.m_Enabled or light.m_Type != 2:
            continue
        parts = {p.type.name: p for p in original.parts(go)}
        transform = parts["Transform"].read()
        if not active(transform):
            continue
        pos = original.position((0, 0, 0), original.chain(transform))
        if not (X_MIN <= pos[0] <= X_MAX and Z_MIN <= pos[2] <= Z_MAX and -1 <= pos[1] <= 6):
            continue
        color = light.m_Color
        rgb = tuple(max(0.0, min(1.0, float(getattr(color, c)))) for c in "rgb")
        intensity = min(1000.0, max(0.0, float(light.m_Intensity)))
        radius = min(15.0, max(0.5, float(light.m_Range)))
        key = tuple(round(v, 2) for v in pos)
        if key not in lights or intensity > lights[key]["intensity"]:
            lights[key] = dict(name=name, position=pos, color=rgb, intensity=intensity, radius=radius)
    return list(lights.values())


def bake(lights, output, size=512):
    if not lights:
        raise ValueError("No matching outdoor lamps found")
    output.mkdir(parents=True, exist_ok=True)
    xs = np.linspace(X_MIN, X_MAX, size, dtype=np.float32)[None, :]
    zs = np.linspace(Z_MIN, Z_MAX, size, dtype=np.float32)[:, None]
    for label, height in zip(("Low", "Middle", "High"), HEIGHTS):
        field = np.zeros((size, size, 3), dtype=np.float32)
        for light in lights:
            x, y, z = light["position"]
            d2 = (xs - x) ** 2 + (zs - z) ** 2 + (height - y) ** 2
            ratio = np.clip((np.sqrt(d2) / light["radius"] - 0.65) / 0.35, 0, 1)
            fade = 1 - ratio * ratio * (3 - 2 * ratio)
            energy = light["intensity"] * fade / (d2 + 0.65)
            field += energy[..., None] * np.asarray(light["color"], dtype=np.float32)
        # Store a bounded irradiance field in linear RGB. PNG rows run top to bottom.
        encoded = np.rint((1 - np.exp(-field / 12.0)) * 255).astype(np.uint8)
        Image.fromarray(encoded[::-1]).save(output / ("OutdoorLight" + label + ".png"))


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--data", type=Path, required=True)
    parser.add_argument("--output", type=Path, default=ROOT / "Assets/LocalGame/Resources/PartyQuestMap")
    args = parser.parse_args()
    lights = collect(args.data.resolve() / "level4")
    bake(lights, args.output.resolve())
    print("Baked outdoor lamps:", len(lights), "to", args.output, flush=True)


if __name__ == "__main__":
    main()
