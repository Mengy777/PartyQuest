"""Render a local, approximate perspective preview of the exported static scene."""
from pathlib import Path
import argparse
import json
import math
import struct
import sys

from MapDependencies import ROOT, activate
activate()
import numpy as np
from PIL import Image

SCENE = ROOT / "Assets/LocalGame/Resources/PartyQuestMap"


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--eye", nargs=3, type=float, default=(5.0, 1.65, 1.0))
    parser.add_argument("--target", nargs=3, type=float, default=(7.5, 1.35, 2.5))
    parser.add_argument("--output", type=Path, default=ROOT / ".cache/previews/partyquest-room.png")
    args = parser.parse_args()
    folder = SCENE / "SceneV3"
    meta = json.loads((folder / "materials.json").read_text(encoding="utf8"))
    mats = meta["materials"]
    textures = {}
    lights = {}

    def texture(name):
        if not name:
            return None
        if name not in textures:
            path = folder / (name.removeprefix("PartyQuestMap/SceneV3/") + ".png")
            textures[name] = np.asarray(Image.open(path).convert("RGBA"), dtype=np.uint8)
        return textures[name]

    def sample(image, uv, st=(1, 1, 0, 0), clamp=False):
        if image is None:
            return np.ones((*uv.shape[:-1], 4), dtype=np.float32)
        q = uv * np.asarray(st[:2]) + np.asarray(st[2:])
        q = np.clip(q, 0, 1 - 1e-7) if clamp else q % 1
        x = np.minimum((q[..., 0] * image.shape[1]).astype(int), image.shape[1] - 1)
        y = np.minimum(((1 - q[..., 1]) * image.shape[0]).astype(int), image.shape[0] - 1)
        return image[y, x].astype(np.float32) / 255.0

    def baked(index, uv, normal):
        entry = meta["lightmaps"][index]
        if index not in lights:
            path = folder / (entry["color"].removeprefix("PartyQuestMap/SceneV3/") + ".bytes")
            with path.open("rb") as stream:
                w, h = struct.unpack("<II", stream.read(8))
            lights[index] = np.memmap(path, mode="r", dtype="<f2", offset=8, shape=(h, w, 4))
        image = lights[index]
        q = np.clip(uv, 0, 1 - 1e-7)
        x = np.minimum((q[..., 0] * image.shape[1]).astype(int), image.shape[1] - 1)
        y = np.minimum((q[..., 1] * image.shape[0]).astype(int), image.shape[0] - 1)
        rgb = image[y, x, :3].astype(np.float32)
        direction = texture(entry["direction"])
        if direction is not None:
            d = sample(direction, uv, clamp=True)
            factor = (np.sum(normal * (d[..., :3] - .5), axis=-1) + .5) / np.maximum(d[..., 3], .0001)
            rgb *= np.maximum(factor, 0)[..., None]
        return rgb

    width, height = 1000, 650
    color = np.zeros((height, width, 3), dtype=np.float32)
    color[:] = (.09, .12, .15)
    depth = np.full((height, width), np.inf, dtype=np.float32)
    ids = np.full((height, width), -1, dtype=np.int32)
    eye = np.asarray(args.eye, dtype=np.float32)
    forward = np.asarray(args.target, dtype=np.float32) - eye
    forward /= np.linalg.norm(forward)
    right = np.cross((0, 1, 0), forward)
    right /= np.linalg.norm(right)
    up = np.cross(forward, right)
    basis = np.stack((right, up, forward), axis=1)
    focal = height / (2 * math.tan(math.radians(70) / 2))
    lightdir = np.array((-.3, .85, -.4), dtype=np.float32)
    lightdir /= np.linalg.norm(lightdir)

    def read_scene():
        with (SCENE / "house.bytes").open("rb") as stream:
            def read(n):
                return stream.read(n)
            def unpack(fmt):
                return struct.unpack("<" + fmt, read(struct.calcsize("<" + fmt)))
            if read(4) != b"PQM3":
                raise ValueError("Expected PQM3")
            count, = unpack("I")
            for _ in range(count):
                size, = unpack("H")
                read(size)
                cat, has_n, x, y, z, light, nverts, nsubs = unpack("BB3fhIH")
                verts = np.frombuffer(read(nverts * 40), dtype="<f4").reshape(-1, 10)
                subs = []
                for _ in range(nsubs):
                    mat, count = unpack("II")
                    tris = np.frombuffer(read(count * 4), dtype="<u4").reshape(-1, 3)
                    subs.append((mat, tris))
                yield verts, subs, light

    opaque, transparent = [], []
    for verts, subs, light in read_scene():
        camera = (verts[:, :3] - eye) @ basis
        if camera[:, 2].max() < .07 or camera[:, 2].min() > 25:
            continue
        z = np.maximum(camera[:, 2], .0001)
        screen = np.stack((width/2 + focal*camera[:, 0]/z,
                           height/2 - focal*camera[:, 1]/z), axis=1)
        for mat, tris in subs:
            points = screen[tris]
            zz = camera[tris, 2]
            keep = ((zz > .07).all(axis=1) &
                    (points[:, :, 0].max(axis=1) >= 0) &
                    (points[:, :, 0].min(axis=1) < width) &
                    (points[:, :, 1].max(axis=1) >= 0) &
                    (points[:, :, 1].min(axis=1) < height))
            queue = transparent if mats[mat]["transparent"] else opaque
            for tri in tris[keep]:
                queue.append((verts[tri], screen[tri], camera[tri, 2], mat, light))
            # Clip triangles crossing the near plane before projecting them.
            crossing = (zz.min(axis=1) <= .07) & (zz.max(axis=1) > .07)
            for tri in tris[crossing]:
                poly = [(verts[i], camera[i]) for i in tri]
                clipped = []
                for j in range(len(poly)):
                    va, ca = poly[j - 1]
                    vb, cb = poly[j]
                    ina, inb = ca[2] >= .07, cb[2] >= .07
                    if ina != inb:
                        t = (.07 - ca[2]) / (cb[2] - ca[2])
                        clipped.append((va + t * (vb - va), ca + t * (cb - ca)))
                    if inb:
                        clipped.append((vb, cb))
                for j in range(1, len(clipped) - 1):
                    vertices = np.stack([clipped[k][0] for k in (0, j, j + 1)])
                    cam = np.stack([clipped[k][1] for k in (0, j, j + 1)])
                    proj = np.stack((width / 2 + focal * cam[:, 0] / cam[:, 2],
                                     height / 2 - focal * cam[:, 1] / cam[:, 2]), axis=1)
                    if (proj[:, 0].max() >= 0 and proj[:, 0].min() < width and
                        proj[:, 1].max() >= 0 and proj[:, 1].min() < height):
                        queue.append((vertices, proj, cam[:, 2], mat, light))
    opaque.sort(key=lambda item: float(item[2].mean()))
    transparent.sort(key=lambda item: float(item[2].mean()), reverse=True)

    def draw(item, blend):
        v, p, zz, index, light = item
        x0 = max(0, int(math.floor(p[:, 0].min())))
        x1 = min(width-1, int(math.ceil(p[:, 0].max())))
        y0 = max(0, int(math.floor(p[:, 1].min())))
        y1 = min(height-1, int(math.ceil(p[:, 1].max())))
        if x1 < x0 or y1 < y0:
            return
        a, b, c = p
        den = (b[1]-c[1])*(a[0]-c[0]) + (c[0]-b[0])*(a[1]-c[1])
        if abs(den) < 1e-7:
            return
        yy, xx = np.mgrid[y0:y1+1, x0:x1+1]
        w0 = ((b[1]-c[1])*(xx+.5-c[0]) + (c[0]-b[0])*(yy+.5-c[1])) / den
        w1 = ((c[1]-a[1])*(xx+.5-c[0]) + (a[0]-c[0])*(yy+.5-c[1])) / den
        w2 = 1-w0-w1
        inv = w0/zz[0] + w1/zz[1] + w2/zz[2]
        dist = 1/np.maximum(inv, 1e-9)
        valid = (w0 >= 0) & (w1 >= 0) & (w2 >= 0) & (dist < depth[y0:y1+1, x0:x1+1])
        if not valid.any():
            return
        py, px = np.nonzero(valid)
        weights = np.stack((w0[valid]/zz[0], w1[valid]/zz[1], w2[valid]/zz[2]), axis=1)
        weights /= weights.sum(axis=1, keepdims=True)
        attrs = weights @ v
        uv, uv2 = attrs[:, 6:8], attrs[:, 8:10]
        n = attrs[:, 3:6]
        n /= np.maximum(np.linalg.norm(n, axis=1, keepdims=True), 1e-8)
        mat = mats[index]
        base = sample(texture(mat["base"]), uv, mat["baseST"])
        base[:, :3] = np.power(np.maximum(base[:, :3], 0), 2.2)
        base *= np.asarray(mat["tint"])
        if light >= 0:
            lighting = baked(light, uv2, n) / math.pi
        else:
            d = np.abs(n @ lightdir)
            lighting = np.array((.48, .51, .56)) + d[:, None]*np.array((.35, .32, .27))
        rgb = base[:, :3] * np.maximum(lighting, 0)
        emission = np.asarray(mat["emission"][:3], dtype=np.float32)
        if emission.max() > 0:
            e = emission * np.power(sample(texture(mat["emissionMap"]), uv, mat["emissionST"])[:, :3], 2.2)
            rgb += 1 - np.exp(-np.maximum(e, 0) * .01)
        alpha = np.clip(base[:, 3], 0, 1)
        good = alpha >= (mat["cutoff"] if mat["cutoff"] > 0 else .01)
        py, px, rgb, alpha = py[good]+y0, px[good]+x0, rgb[good], alpha[good]
        if blend:
            color[py, px] = rgb*alpha[:, None] + color[py, px]*(1-alpha[:, None])
        else:
            color[py, px] = rgb
            depth[py, px] = dist[valid][good]
            ids[py, px] = index

    for item in opaque:
        draw(item, False)
    for item in transparent:
        draw(item, True)
    unique, counts = np.unique(ids[ids >= 0], return_counts=True)
    print("Visible material indices:", sorted(zip(counts.tolist(), unique.tolist()), reverse=True)[:20], flush=True)
    args.output.parent.mkdir(parents=True, exist_ok=True)
    pixels = np.uint8(np.clip(np.power(np.maximum(color, 0), 1/2.2)*255, 0, 255))
    Image.fromarray(pixels, "RGB").save(args.output)
    print(args.output, flush=True)


if __name__ == "__main__":
    main()
