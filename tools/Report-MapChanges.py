"""Compare two local PQM3 exports and write a Markdown report.

Objects are matched by name and nearest position. Repeated names can make a
match ambiguous. The report describes data changes, not visual equivalence.
"""
import argparse
from collections import defaultdict
import hashlib
import importlib
import json
from pathlib import Path
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np
from scipy.optimize import linear_sum_assignment

format_tools = importlib.import_module("Trim-GroundFoliage")


def inventory(path):
    data = path.read_bytes()
    view = memoryview(data)
    result = defaultdict(list)
    for start, end, name, header, vertex, nv, subs in format_tools.records(data):
        if any(word in name.lower() for word in ("sex", "nude", "naked", "adult", "weapon", "gun", "knife", "body")):
            continue
        category, _, x, y, z, _, _, _ = struct.unpack_from("<BB3fhIH", data, header)
        p = format_tools.points(data, vertex, nv)
        center = (p[:, :3].min(0) + p[:, :3].max(0)) * 0.5
        geometry = hashlib.blake2b(digest_size=16)
        geometry.update(p[:, :3].tobytes())
        topology = hashlib.blake2b(digest_size=16)
        surface = hashlib.blake2b(digest_size=16)
        surface.update(p[:, 3:].tobytes())
        for _, pos, size in subs:
            geometry.update(view[pos:pos + size * 4])
            topology.update(view[pos:pos + size * 4])
        result[name].append(dict(category=category, center=center, pivot=np.array((x, y, z)),
                                 vertices=nv, points=p[:, :3].copy(), topology=topology.digest(),
                                 geometry=geometry.digest(), surface=surface.digest()))
    return result


def compare(before, after):
    changes = []
    for name in sorted(before.keys() | after.keys(), key=str.casefold):
        a, b = before.get(name, []), after.get(name, [])
        if a and b:
            cost = np.array([[np.linalg.norm(x["center"] - y["center"]) +
                              0.1 * np.linalg.norm(x["pivot"] - y["pivot"]) for y in b] for x in a])
            rows, columns = linear_sum_assignment(cost)
            pairs = list(zip(rows, columns))
        else:
            pairs = []
        used_a, used_b = {i for i, _ in pairs}, {j for _, j in pairs}
        for i, j in pairs:
            old, new = a[i], b[j]
            if old["geometry"] == new["geometry"] and old["surface"] == new["surface"]:
                continue
            movement = new["center"] - old["center"]
            if (np.linalg.norm(movement) > 0.001 and old["vertices"] == new["vertices"]
                    and old["topology"] == new["topology"]
                    and np.allclose(old["points"] + movement, new["points"], atol=0.00003, rtol=0)):
                kind = "Перемещён"
            elif name.lower().startswith(("f_grass_", "grassbigdetail", "spurgegrass",
                                          "chamomileflowers", "blindnessflowers", "fernsminidetail")):
                kind = "Обрезана растительность"
            elif old["geometry"] != new["geometry"]:
                kind = "Изменение сетки"
            else:
                kind = "Изменение нормалей или UV"
            changes.append((name, kind, old["center"], new["center"]))
        for i, old in enumerate(a):
            if i not in used_a:
                changes.append((name, "Удалён", old["center"], None))
        for j, new in enumerate(b):
            if j not in used_b:
                changes.append((name, "Добавлен", None, new["center"]))
    return changes


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--before", type=Path, required=True)
    parser.add_argument("--after", type=Path, default=ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes")
    parser.add_argument("--output", type=Path, default=ROOT / ".cache/coverage/map-changes.md")
    parser.add_argument("--placement-report", type=Path, help="Optional placement audit JSON")
    args = parser.parse_args()
    changes = compare(inventory(args.before), inventory(args.after))
    def coords(point):
        return "—" if point is None else " / ".join(f"{v:.3f}" for v in point)
    lines = ["# Изменения экспортированной карты", "", f"Записей об изменениях — {len(changes)}.", "",
             f"До — `{args.before}`. После — `{args.after}`.", "",
             "Сравниваются сетки, нормали и UV двух локальных экспортов. Повторяющиеся имена "
             "сопоставляются по близости центров. Изменение сетки не всегда заметно на экране. "
             "Материалы и освещение проверяются отдельно.", "",
             "| № | Объект | Изменение | Было X/Y/Z, м | Стало X/Y/Z, м |",
             "|---:|---|---|---|---|"]
    for i, (name, kind, old, new) in enumerate(changes, 1):
        lines.append(f"| {i} | {name.replace('|', '/')} | {kind} | {coords(old)} | {coords(new)} |")
    if args.placement_report:
        rows = json.loads(args.placement_report.read_text(encoding="utf8"))
        flagged = [r for r in rows if r["runtimeSupport"]["gap"] is None or r["runtimeSupport"]["gap"] > 0.065]
        lines.extend(["", "## Предметы для визуальной проверки", "",
                      f"Из {len(rows)} проверенных предметов отмечено {len(flagged)}. "
                      "Это диагностические отметки, возможны ложные срабатывания.", "",
                      "| № | Предмет | Центр X/Y/Z, м | Зазор, м | Поверхность |",
                      "|---:|---|---|---:|---|"])
        for row in flagged:
            support = row["runtimeSupport"]
            gap = "—" if support["gap"] is None else f'{support["gap"]:.3f}'
            lines.append(f'| {row["index"]} | {row["name"]} | {coords(row["sourceCenter"])} | '
                         f'{gap} | {support["surface"] or "—"} |')
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text("\n".join(lines) + "\n", encoding="utf8")
    print(len(changes), "changes:", args.output)


if __name__ == "__main__":
    main()
