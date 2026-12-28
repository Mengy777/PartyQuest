"""Publish individual Unity captures and side-by-side comparisons locally."""
import argparse
from pathlib import Path
import shutil

from MapDependencies import ROOT, activate

activate()
from PIL import Image, ImageDraw, ImageFont


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--captures", type=Path, default=ROOT / ".cache/reference-review/final-published4")
    parser.add_argument("--references", type=Path, default=ROOT / "References/Map/2026-12-28")
    args = parser.parse_args()
    output = args.references / "Unity"
    comparisons = args.references / "Compare"
    output.mkdir(parents=True, exist_ok=True)
    comparisons.mkdir(parents=True, exist_ok=True)
    font = ImageFont.truetype("arial.ttf", 20)
    rows = ["# Сверка кадров Unity", "",
            "Слева исходный снимок, справа кадр Unity. Ракурсы восстановлены приблизительно.", "",
            "| Кадр | Исходный снимок | Unity | Сравнение |",
            "| --- | --- | --- | --- |"]
    for number in range(1, 40):
        name = f"{number:02}"
        source = args.references / (name + ".png")
        capture = args.captures / (name + ".png")
        with Image.open(source) as ref, Image.open(capture) as unity:
            if unity.size != (1280, 720):
                raise ValueError(f"Unexpected Unity image size for {name}: {unity.size}")
            canvas = Image.new("RGB", (1920, 578), "#20242a")
            canvas.paste(ref.convert("RGB").resize((960, 540), Image.Resampling.LANCZOS), (0, 38))
            canvas.paste(unity.convert("RGB").resize((960, 540), Image.Resampling.LANCZOS), (960, 38))
            draw = ImageDraw.Draw(canvas)
            draw.text((14, 7), f"{name}  Исходный снимок", font=font, fill="white")
            draw.text((974, 7), f"{name}  Unity", font=font, fill="white")
            canvas.save(comparisons / (name + ".jpg"), quality=93, subsampling=0)
        shutil.copyfile(capture, output / (name + ".png"))
        rows.append(f"| {name} | [Открыть](../{name}.png) | [Открыть]({name}.png) | "
                    f"[Открыть](../Compare/{name}.jpg) |")
    (output / "index.md").write_text("\n".join(rows) + "\n", encoding="utf-8")
    print(f"Published 39 captures and comparisons to {args.references}")


if __name__ == "__main__":
    main()
