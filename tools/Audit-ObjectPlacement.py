"""Audit support of small household objects in the exported map.

Reports both source positions and the adjustments used by ImportedHouse.
The report is diagnostic and does not move objects or change game files.
"""
import argparse
import json
import re
import struct
from pathlib import Path

from MapDependencies import ROOT, activate
activate()
import numpy as np

MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
TARGET = re.compile(
    r"^(?:cup[a-f]?(?:_lod0)?|plate[a-f]_lod0|vase[a-f]_lod0|soap_lod0|"
    r"apple_prefab|pear_prefab|banana_prefab|canned0[1-5]food|coffee01container|"
    r"cereal[12]|container01salt|cracker01box|pastries01box|peanutbutter|jelly|"
    r"book[a-h]|booksset[ab]|notebook[a-c]|notebookstack_(?:small|big)|calculator|"
    r"pencil[a-z]|pen|ruler|keyboard|remote|fruitbowl)(?:$|[ (])", re.I)
EXCLUDED = re.compile(r"sex|nude|naked|adult|weapon|knife|gun|body", re.I)


def read_map(path):
    objects = []
    with path.open("rb") as stream:
        def unpack(fmt):
            spec = struct.Struct("<" + fmt)
            return spec.unpack(stream.read(spec.size))
        if stream.read(4) != b"PQM3":
            raise ValueError("Expected PQM3 map")
        count, = unpack("I")
        for index in range(count):
            size, = unpack("H")
            name = stream.read(size).decode("utf8")
            category, _, _, _, _, _, vertices, subs = unpack("BB3fhIH")
            keep = category in (1, 3, 6) and not EXCLUDED.search(name)
            if keep:
                points = np.frombuffer(stream.read(vertices * 40), "<f4").reshape(-1, 10)[:, :3].copy()
            else:
                stream.seek(vertices * 40, 1)
            faces = []
            for _ in range(subs):
                _, length = unpack("II")
                if keep:
                    faces.append(np.frombuffer(stream.read(length * 4), "<u4").reshape(-1, 3))
                else:
                    stream.seek(length * 4, 1)
            if keep:
                objects.append(dict(index=index, name=name, category=category, points=points,
                                    faces=np.concatenate(faces)))
    return objects


def current_offset(name, center):
    x, y, z = center
    n = name.lower()
    if 1.45 <= x <= 2.8 and 1.8 <= y <= 2.8 and -4.5 <= z <= -3.7 and \
            n.startswith(("plate", "canned05food", "bottle01condiment")):
        return np.array((0, 0.22, -0.42), dtype=np.float32)
    if 2.2 <= x <= 2.45 and 1.19 <= y <= 1.3 and -4.4 <= z <= -4.1 and \
            n.startswith(("pear_prefab", "banana_prefab")):
        return np.array((0.15, 0.12, -0.45), dtype=np.float32)
    return np.zeros(3, dtype=np.float32)


def prepare(objects, adjusted):
    result = []
    for obj in objects:
        points = obj["points"]
        offset = current_offset(obj["name"], (points.min(0) + points.max(0)) * 0.5) if adjusted else np.zeros(3)
        points = points + offset
        triangles = points[obj["faces"]]
        lo, hi = points.min(0), points.max(0)
        result.append(dict(obj, points=points, triangles=triangles, lo=lo, hi=hi, offset=offset,
                           tri_lo=triangles.min(1), tri_hi=triangles.max(1)))
    return result


def support(obj, objects):
    lo, hi = obj["lo"], obj["hi"]
    points = obj["points"]
    bottom = points[points[:, 1] <= lo[1] + 0.025][:, (0, 2)]
    bottom = np.unique(np.round(bottom, 3), axis=0)
    if not len(bottom):
        return None
    bottom = bottom[np.linspace(0, len(bottom) - 1, min(12, len(bottom))).astype(int)]
    samples = np.vstack((bottom, ((lo + hi) * 0.5)[[0, 2]]))
    best = np.full(len(samples), -np.inf)
    sources = [None] * len(samples)
    source_indices = [None] * len(samples)
    for other in objects:
        if other["index"] == obj["index"]:
            continue
        a, b = other["lo"], other["hi"]
        if a[1] > lo[1] + 0.04 or b[1] < lo[1] - 1.5 or \
                b[0] < samples[:, 0].min() or a[0] > samples[:, 0].max() or \
                b[2] < samples[:, 1].min() or a[2] > samples[:, 1].max():
            continue
        tlo, thi = other["tri_lo"], other["tri_hi"]
        relevant = (tlo[:, 1] <= lo[1] + 0.04) & (thi[:, 1] >= lo[1] - 1.5)
        for k, (x, z) in enumerate(samples):
            ids = np.flatnonzero(relevant & (tlo[:, 0] <= x) & (thi[:, 0] >= x) &
                                 (tlo[:, 2] <= z) & (thi[:, 2] >= z))
            if not len(ids):
                continue
            tri = other["triangles"][ids]
            a, b, c = tri[:, 0], tri[:, 1] - tri[:, 0], tri[:, 2] - tri[:, 0]
            det = b[:, 0] * c[:, 2] - b[:, 2] * c[:, 0]
            valid = np.abs(det) > 1e-8
            if not np.any(valid):
                continue
            a, b, c, det = a[valid], b[valid], c[valid], det[valid]
            u = ((x - a[:, 0]) * c[:, 2] - (z - a[:, 2]) * c[:, 0]) / det
            v = (b[:, 0] * (z - a[:, 2]) - b[:, 2] * (x - a[:, 0])) / det
            y = a[:, 1] + u * b[:, 1] + v * c[:, 1]
            hits = (u >= -1e-5) & (v >= -1e-5) & (u + v <= 1.00001) & (y <= lo[1] + 0.04)
            if np.any(hits) and float(y[hits].max()) > best[k]:
                best[k] = y[hits].max()
                sources[k] = other["name"]
                source_indices[k] = other["index"]
    valid = np.isfinite(best)
    if not np.any(valid):
        return {"gap": None, "supportedSamples": 0, "samples": len(samples), "surface": None}
    gaps = lo[1] - best[valid]
    k = int(np.argmax(best))
    return {"gap": round(float(gaps.min()), 3), "supportedSamples": int(np.sum(gaps <= 0.045)),
            "closeSamples": int(np.sum(gaps <= 0.08)), "nearSamples": int(np.sum(gaps <= 0.12)), "samples": len(samples),
            "surface": sources[k], "surfaceIndex": source_indices[k]}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--map", type=Path, default=MAP)
    args = parser.parse_args()
    raw = read_map(args.map)
    source, current = prepare(raw, False), prepare(raw, True)
    rows = []
    for a, b in zip(source, current):
        if a["category"] != 6 or not TARGET.match(a["name"]) or (a["hi"] - a["lo"]).max() > 1.4:
            continue
        rows.append({"index": a["index"], "name": a["name"],
                     "sourceCenter": np.round((a["lo"] + a["hi"]) * 0.5, 3).tolist(),
                     "runtimeOffset": np.round(b["offset"], 3).tolist(),
                     "sourceSupport": support(a, source), "runtimeSupport": support(b, current)})
    out = ROOT / ".cache/coverage/object-placement.json"
    out.parent.mkdir(parents=True, exist_ok=True)
    out.write_text(json.dumps(rows, indent=2), encoding="utf8")
    suspect = [r for r in rows if r["runtimeSupport"]["gap"] is None or r["runtimeSupport"]["gap"] > 0.065]
    suspect_indices = {r["index"] for r in suspect}
    lines = [
        "# Проверка расстановки небольших предметов", "",
        f"Проверено предметов — {len(rows)}. Требуют визуальной проверки — {len(suspect)}.", "",
        "Зазор измеряется вертикальными лучами до ближайшей экспортированной поверхности. "
        "Отсутствие попадания или зазор более 6,5 см отмечается для проверки. "
        "Предметы на полках, внутри шкафов и на наклонных поверхностях могут давать ложные срабатывания.", "",
        "| № | Предмет | Исходный центр X/Y/Z, м | Поправка X/Y/Z, м | Зазор, м | Поверхность | Проверка |",
        "|---:|---|---|---|---:|---|---|",
    ]
    for row in rows:
        support_result = row["runtimeSupport"]
        center = " / ".join(f"{v:.3f}" for v in row["sourceCenter"])
        offset = " / ".join(f"{v:.3f}" for v in row["runtimeOffset"])
        gap = "—" if support_result["gap"] is None else f'{support_result["gap"]:.3f}'
        surface = support_result["surface"] or "—"
        status = "Визуально" if row["index"] in suspect_indices else "Опора найдена"
        lines.append(f'| {row["index"]} | {row["name"]} | {center} | {offset} | {gap} | {surface} | {status} |')
    out.with_suffix(".md").write_text("\n".join(lines) + "\n", encoding="utf8")
    print("Audited", len(rows), "small objects;", len(suspect), "need visual review. Report:", out)
    for row in suspect:
        print(row["index"], row["name"], row["sourceCenter"], "source", row["sourceSupport"]["gap"],
              "runtime", row["runtimeSupport"]["gap"], row["runtimeSupport"]["surface"])


if __name__ == "__main__":
    main()
