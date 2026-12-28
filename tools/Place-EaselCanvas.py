"""Place the source canvas on the easel and recover its painting from the supplied view."""
import importlib
import json
import struct
from pathlib import Path

from MapDependencies import ROOT, activate
activate()
import cv2
import numpy as np

fmt = importlib.import_module("Trim-GroundFoliage")
MAP = ROOT / "Assets/LocalGame/Resources/PartyQuestMap/house.bytes"
REFERENCE = ROOT / "References/Map/2026-12-28/22.png"


def basis(x, y):
    x, y = np.asarray(x, float), np.asarray(y, float)
    x /= np.linalg.norm(x)
    y -= x * (x @ y)
    y /= np.linalg.norm(y)
    return np.column_stack((x, y, np.cross(x, y)))


def record(name, pivot, vertices, subs):
    encoded = name.encode("utf8")
    result = bytearray(struct.pack("<H", len(encoded)) + encoded)
    result += struct.pack("<BB3fhIH", 6, 1, *pivot, -1, len(vertices), len(subs))
    result += np.asarray(vertices, dtype="<f4").tobytes()
    for material, indices in subs:
        indices = np.asarray(indices, dtype="<u4").reshape(-1)
        result += struct.pack("<II", material, len(indices)) + indices.tobytes()
    return result


def painting_vertices(target_origin, target_basis):
    xy = [(-.55, .01), (.645, .01), (.645, .775), (-.55, .775)]
    normal = np.array([0, 0, 1]) @ target_basis.T
    vertices = []
    for (x, y), uv in zip(xy, [(1, 0), (0, 0), (0, 1), (1, 1)]):
        position = (np.array([x, y, .36]) @ target_basis.T) / 1.1 + target_origin
        vertices.append([*position, *normal, *uv, 0, 0])
    return vertices


def place(path):
    data = path.read_bytes()
    entries = list(fmt.records(data))
    target_origin = np.array([.988, 4.179, -3.311]) / 1.1
    target_basis = basis((.936, 0, .353), (.09, .967, -.238))
    existing = next((e for e in entries if e[2] == "EaselCanvasPainting"), None)
    if existing:
        updated = bytearray(data)
        fmt.points(updated, existing[4], existing[5])[:] = painting_vertices(target_origin, target_basis)
        _, position, size = existing[6][0]
        if size != 6:
            raise ValueError("Unexpected easel painting mesh")
        struct.pack_into("<6I", updated, position, 0, 1, 2, 0, 2, 3)
        temporary = path.with_suffix(".easel.tmp")
        temporary.write_bytes(updated)
        temporary.replace(path)
        return
    source = next(e for e in entries if e[2] == "LP_Canvas_A" and
                  abs(struct.unpack_from("<f", data, e[3] + 2)[0] + .47617) < .01)
    _, _, _, header, offset, count, subs = source
    source_origin = np.array(struct.unpack_from("<3f", data, header + 2))
    source_basis = basis((-1, 0, 0), (0, .995, -.098))
    points = fmt.points(data, offset, count).copy()
    local = (points[:, :3] - source_origin) @ source_basis
    points[:, :3] = ((points[:, :3] * 1.1 - source_origin) @ source_basis @ target_basis.T) / 1.1 + target_origin
    points[:, 3:6] = points[:, 3:6] @ source_basis @ target_basis.T
    source_faces = [(mat, np.frombuffer(data, dtype="<u4", count=size, offset=pos))
                    for mat, pos, size in subs]
    frame = record("EaselCanvasFrame", target_origin, points, source_faces)

    scene = path.parent / "SceneV3"
    manifest = scene / "materials.json"
    materials = json.loads(manifest.read_text(encoding="utf8"))
    material = dict(materials["materials"][subs[0][0]])
    texture_name = "EaselPaintingFromReference22"
    texture_path = scene / "Textures" / (texture_name + ".png")
    image = cv2.imread(str(REFERENCE))
    if image is None or image.shape[:2] != (1079, 1919):
        raise ValueError("Reference 22 must be the supplied 1919 × 1079 image.")
    corners = np.float32([[52, 562], [669, 457], [734, 691], [208, 969]])
    target = np.float32([[0, 0], [767, 0], [767, 511], [0, 511]])
    painting = cv2.warpPerspective(image, cv2.getPerspectiveTransform(corners, target), (768, 512))
    cv2.imwrite(str(texture_path), painting)
    resource = "PartyQuestMap/SceneV3/Textures/" + texture_name
    material.update(base=resource, baseST=[1, 1, 0, 0], baseWrap=1, tint=[1, 1, 1, 1],
                    normal="", mask="", normalScale=0, metallic=0, smoothness=.2,
                    emissionMap=resource, emissionST=[1, 1, 0, 0],
                    emission=[140, 140, 140, 1], emissionWrap=1,
                    transparent=False, cutoff=0, water=False)
    index = len(materials["materials"])
    materials["materials"].append(material)
    overlay = record("EaselCanvasPainting", target_origin, painting_vertices(target_origin, target_basis),
                     [(index, [0, 1, 2, 0, 2, 3])])
    output = bytearray(data)
    struct.pack_into("<I", output, 4, len(entries) + 2)
    output.extend(frame)
    output.extend(overlay)
    temporary = path.with_suffix(".easel.tmp")
    temporary.write_bytes(output)
    manifest.write_text(json.dumps(materials, separators=(",", ":")), encoding="utf8")
    temporary.replace(path)
    print("Placed easel canvas and its reference painting")


if __name__ == "__main__":
    place(MAP)
