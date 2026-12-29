"""Bake locally installed, clothed character prefabs into animated Unity rigs.

Only the normal clothing and visible skin regions are included. Output stays
under the ignored LocalGame directory.
"""
import argparse
from collections import defaultdict
from pathlib import Path
import re
import struct

from MapDependencies import ROOT, activate
activate()
import numpy as np
from scipy.spatial.transform import Rotation
from scipy.spatial import cKDTree
import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from MapMaterials import SceneMaterials, vector, color
from PIL import Image
import importlib

world = importlib.import_module("Export-ClosetDoors").world_matrix
original = importlib.import_module("Export-GameMap")
transform_points = importlib.import_module("Polish-DiningRoom").transform_points
OUTPUT = ROOT / "Assets/LocalGame/Resources/PartyQuestCharacters"
NAMES = ("amy", "arin", "ashley", "brittney", "dan", "derek",
         "frank", "katherine", "lety", "leah", "madison", "patrick",
         "playerfemale", "playermale", "rachael", "stephanie", "vickie")
UNSAFE = re.compile(r"nude|naked|sex|fetish|erotic|underwear|bikini|intimate|blood|"
                    r"genital|vagina|penis|explicit|topless|bottomless|lingerie", re.I)


class CharacterMaterials(SceneMaterials):
    def __init__(self, directory, env):
        super().__init__(directory, "PartyQuestCharacters")
        self.env = env
        self.finished = set()
        self.skin_fallbacks = {}
        self.current_character = ""

    def skin_fallback(self, female):
        if female not in self.skin_fallbacks:
            name = "M_AmySkin" if female else "M_FrankSkin"
            for obj in self.env.objects:
                if obj.type.name != "Material":
                    continue
                mat = obj.read()
                if mat.m_Name.casefold() != name.casefold():
                    continue
                tex = dict(mat.m_SavedProperties.m_TexEnvs)
                env = next((tex[k] for k in ("_BaseColorMap", "_MainTex", "_BaseMap", "_Albedo")
                            if k in tex and tex[k].m_Texture and tex[k].m_Texture.m_PathID), None)
                if env:
                    base, wrap = self.texture(env.m_Texture, "b")
                    fallback = {"base": base, "baseWrap": wrap,
                                "baseST": vector(env.m_Scale, [1, 1]) + vector(env.m_Offset, [0, 0])}
                    normal = next((tex[k] for k in ("_BumpMap", "_NormalMap")
                                   if k in tex and tex[k].m_Texture and tex[k].m_Texture.m_PathID), None)
                    if normal:
                        fallback["normal"], fallback["normalWrap"] = self.texture(normal.m_Texture, "n")
                        fallback["normalST"] = vector(normal.m_Scale, [1, 1]) + vector(normal.m_Offset, [0, 0])
                    self.skin_fallbacks[female] = fallback
                    break
            self.skin_fallbacks.setdefault(female, {})
        return self.skin_fallbacks[female]

    def material(self, pointer):
        index = super().material(pointer)
        if not index or index in self.finished:
            return index
        self.finished.add(index)
        mat = pointer.deref().read()
        result = self.materials[index]
        tex = dict(mat.m_SavedProperties.m_TexEnvs)
        if not result["base"]:
            env = next((tex[k] for k in ("_Albedo", "_Diffuse", "_Sclera_Texture", "_Iris_Texture")
                        if k in tex and tex[k].m_Texture and tex[k].m_Texture.m_PathID), None)
            if env:
                result["base"], result["baseWrap"] = self.texture(env.m_Texture, "b")
                result["baseST"] = vector(env.m_Scale, [1, 1]) + vector(env.m_Offset, [0, 0])
        name = mat.m_Name.casefold()
        result["hair"] = name.endswith("hair") or name.endswith("lashes")
        # Preserve the separate eye layers used by the source material.
        if "eyes" in name and "_Iris_Texture" in tex:
            iris = tex["_Iris_Texture"]
            if iris.m_Texture and iris.m_Texture.m_PathID:
                result["iris"] = self.texture(iris.m_Texture, "b")[0]
                floats = dict(mat.m_SavedProperties.m_Floats)
                colors = dict(mat.m_SavedProperties.m_Colors)
                result["irisRadius"] = float(floats.get("_IrisUVRadius", 0.15))
                result["irisInner"] = color(colors.get("_Iris_Color_Inner"), [1, 1, 1, 1])
                result["irisOuter"] = color(colors.get("_Iris_Color_Outer"), [1, 1, 1, 1])
                normal = tex.get("_Sclera_Normal")
                if normal and normal.m_Texture and normal.m_Texture.m_PathID:
                    result["normal"], result["normalWrap"] = self.texture(normal.m_Texture, "n")
        if not result["base"] and "skin" in name:
            male = self.current_character in {"dan", "derek", "frank", "patrick", "playermale"}
            has_normal = bool(result.get("normal"))
            for key, value in self.skin_fallback(not male).items():
                if key.startswith("base") or not has_normal:
                    result[key] = value
            if "dojacat" in name:
                result["tint"] = [0.76, 0.68, 0.57, 1]
        if "skin" in name:
            detail = tex.get("_Micro_Normal")
            if detail and detail.m_Texture and detail.m_Texture.m_PathID:
                result["detailNormal"] = self.texture(detail.m_Texture, "n")[0]
        # Hair and lashes use a separate opacity texture in the source materials.
        alpha = next((tex[k] for k in ("_Alpha", "_AlphaMap", "_OpacityMap")
                      if k in tex and tex[k].m_Texture and tex[k].m_Texture.m_PathID), None)
        if alpha and ("hair" in name or "lash" in name):
            mask = alpha.m_Texture.deref().read().image.convert("RGBA")
            channel = mask.getchannel("A")
            if channel.getextrema() == (255, 255):
                channel = mask.convert("L")
            if result["base"]:
                base = Image.open(self.directory / "Textures" / (result["base"].split("/")[-1] + ".png")).convert("RGBA")
                channel = channel.resize(base.size)
            else:
                base = Image.new("RGBA", channel.size, (255, 255, 255, 255))
            base.putalpha(channel)
            filename = "cutout_" + str(index)
            base.save(self.directory / "Textures" / (filename + ".png"), compress_level=2)
            result["base"] = self.resource_prefix + "/Textures/" + filename
            result["cutoff"], result["transparent"] = 0.4, False
        return index


def components(go):
    return {p.type.name: p for p in original.parts(go)}


def walk(go, active=True):
    active = active and go.m_IsActive
    if not active:
        return
    parts = components(go)
    yield go, parts
    if "Transform" in parts:
        for child in parts["Transform"].read().m_Children:
            yield from walk(child.deref().read().m_GameObject.deref().read(), active)


def root_for(env, key, name):
    pointer = env.container.get(key)
    if pointer and pointer.type.name == "GameObject" and pointer.m_PathID:
        return pointer.deref().read()
    # Some prefab container entries point at stripped behaviour components.
    candidates = [o.read() for o in env.objects if o.type.name == "GameObject"
                  and o.read().m_Name.casefold() == name.casefold()]
    for go in candidates:
        if any("SkinnedMeshRenderer" in p for _, p in walk(go)):
            return go
    raise ValueError("Missing prefab root " + name)


def decompose(matrix):
    basis = matrix[:3, :3]
    scale = np.linalg.norm(basis, axis=0)
    if np.any(scale < 1e-8):
        raise ValueError("Singular rig transform")
    rot = basis / scale
    if np.linalg.det(rot) < 0:
        scale[0] *= -1
        rot[:, 0] *= -1
    q = Rotation.from_matrix(rot).as_quat()
    return matrix[:3, 3], q, scale


def read_skin(renderer, space):
    mesh = renderer.m_Mesh.deref().read()
    h = MeshHandler(mesh)
    h.process()
    v = np.asarray(h.m_Vertices, float)[:, :3]
    n = np.asarray(h.m_Normals, float)[:, :3]
    uv = np.asarray(h.m_UV0, float)[:, :2] if h.m_UV0 else np.zeros((len(v), 2))
    ids = np.asarray(h.m_BoneIndices, int).reshape(len(v), -1)
    weights = (np.asarray(h.m_BoneWeights, float).reshape(ids.shape)
               if h.m_BoneWeights else np.ones(ids.shape))
    if not renderer.m_Bones or ids.max() >= len(renderer.m_Bones):
        raise ValueError("Invalid skin")
    out, normals = np.zeros_like(v), np.zeros_like(n)
    names = []
    for i, bone in enumerate(renderer.m_Bones):
        t = bone.deref().read()
        names.append(t.m_GameObject.deref().read().m_Name)
        b = mesh.m_BindPose[i]
        bind = np.array([[getattr(b, f"e{a}{c}") for c in range(4)] for a in range(4)])
        matrix = space @ world(t) @ bind
        for slot in range(ids.shape[1]):
            mask = ids[:, slot] == i
            if not mask.any():
                continue
            vv, nn = transform_points(v[mask], n[mask], matrix)
            w = weights[mask, slot, None]
            out[mask] += vv * w
            normals[mask] += nn * w
    normals /= np.maximum(np.linalg.norm(normals, axis=1, keepdims=True), 1e-8)
    return out, normals, uv, ids, weights, names, h.get_triangles()


def write_string(out, value):
    value = value.encode("utf8")
    out.extend(struct.pack("<H", len(value)))
    out.extend(value)


def write_character(name, body_root, clothes_env, materials, output, outfit_override=None):
    materials.current_character = name
    root_t = components(body_root)["Transform"].read()
    space = np.linalg.inv(world(root_t))
    body_nodes = list(walk(body_root))
    body = [(g, p) for g, p in body_nodes if "SkinnedMeshRenderer" in p and
            (g.m_Name.endswith("_LOD0") or g.m_Name == "PlayerMale_Body" or
             g.m_Name == "PlayerFemale_Body")]
    if len(body) != 1:
        raise ValueError(f"{name}: expected one body LOD0, got {len(body)}")
    br = body[0][1]["SkinnedMeshRenderer"].read()
    bone_ptrs = list(br.m_Bones)
    bone_ts = [p.deref().read() for p in bone_ptrs]
    bone_names = [t.m_GameObject.deref().read().m_Name for t in bone_ts]
    bone_matrices = [space @ world(t) for t in bone_ts]
    bone_keys = {(p.m_FileID, p.m_PathID): i for i, p in enumerate(bone_ptrs)}
    bones_by_name = {n.casefold(): i for i, n in enumerate(bone_names)}
    parents = []
    for t in bone_ts:
        parent = t.m_Father
        index = -1
        while parent and parent.m_PathID:
            key = (parent.m_FileID, parent.m_PathID)
            if key in bone_keys:
                index = bone_keys[key]
                break
            parent = parent.deref().read().m_Father
        parents.append(index)
    head = next((i for i, n in enumerate(bone_names) if n.lower() == "head"), 0)
    head_level = max(1.25, float(bone_matrices[head][1, 3]) - .10)
    arm_bones = set()
    for i, bone_name in enumerate(bone_names):
        j = i
        while j >= 0:
            if bone_names[j].casefold() in ("lshldrbend", "rshldrbend", "lshldr", "rshldr", "leftarm", "rightarm"):
                arm_bones.add(i)
                break
            j = parents[j]
    # Choose the normal outfit from the source package.
    outfit = [] if outfit_override is None else list(outfit_override)
    if outfit_override is None:
        for kind in ("shirt", "top", "top1", "bottom", "shoes", "hair"):
            if kind == "top1" and any(k == "top" for k, _ in outfit):
                continue
            key = next((k for k in clothes_env.container
                        if k.endswith(f"/{name}_{kind}.prefab") and not UNSAFE.search(k)), None)
            if key:
                outfit.append((kind, root_for(clothes_env, key, name + "_" + kind)))
    kinds = {kind for kind, _ in outfit}
    if name == "stephanie" and not kinds.intersection({"bottom", "dress"}):
        key = next(k for k in clothes_env.container if k.endswith("/leah_bottom.prefab"))
        outfit.append(("bottom", root_for(clothes_env, key, "leah_bottom")))
        kinds.add("bottom")
    if not kinds.intersection({"shirt", "top", "top1", "dress"}) or not kinds.intersection({"bottom", "dress"}):
        raise ValueError(f"{name}: complete ordinary outfit unavailable: {kinds}")
    parts = []
    # Locate the fitted garments in the same rest space as the body. Remove
    # only skin triangles covered by clothing, preserving exposed shoulders,
    # hands and midriff on characters whose source poses differ.
    cloth_faces = []
    for kind, root in outfit:
        if kind == "hair":
            continue
        for go, p in walk(root):
            if "SkinnedMeshRenderer" not in p or not (go.m_Name.endswith("_LOD0") or
                    ("LOD" not in go.m_Name and "Shadow" not in go.m_Name)) or UNSAFE.search(go.m_Name):
                continue
            renderer = p["SkinnedMeshRenderer"].read()
            if not renderer.m_Enabled:
                continue
            cv, _, _, _, _, _, cs = read_skin(renderer, np.eye(4))
            cloth_faces.extend(cv[np.asarray(s, int).reshape(-1, 3)] for s in cs if len(s))
    cloth = np.concatenate(cloth_faces)
    cloth_tree = cKDTree(cloth.mean(1))

    def covered_points(centers, directions):
        directions = directions.copy()
        directions /= np.maximum(np.linalg.norm(directions, axis=1, keepdims=True), 1e-8)
        _, nearby = cloth_tree.query(centers, k=min(24, len(cloth)))
        c = cloth[nearby]
        e1, e2 = c[:, :, 1] - c[:, :, 0], c[:, :, 2] - c[:, :, 0]
        d = directions[:, None, :]
        h = np.cross(d, e2)
        det = np.einsum('nki,nki->nk', e1, h)
        inv = np.divide(1., det, out=np.zeros_like(det), where=np.abs(det) > 1e-9)
        s = centers[:, None, :] - c[:, :, 0]
        u = inv * np.einsum('nki,nki->nk', s, h)
        q = np.cross(s, e1)
        v = inv * np.einsum('nki,nki->nk', np.broadcast_to(d, q.shape), q)
        t = inv * np.einsum('nki,nki->nk', e2, q)
        return ((np.abs(det) > 1e-9) & (u >= 0) & (v >= 0) & (u + v <= 1) &
                (t >= -.045) & (t <= .12)).any(1)
    def covered(tri, vertices, normals):
        # A whole triangle must be covered. Testing just its center can remove
        # visible skin at hems, knees and seams.
        result = covered_points(vertices[tri].mean(1), normals[tri].mean(1))
        for corner in range(3):
            if not result.any():
                break
            result &= covered_points(vertices[tri[:, corner]], normals[tri[:, corner]])
        return result

    def mapped_bone(pointer):
        visited = set()
        while pointer and pointer.m_PathID:
            key = (pointer.m_FileID, pointer.m_PathID)
            if key in visited:
                break
            visited.add(key)
            t = pointer.deref().read()
            nm = t.m_GameObject.deref().read().m_Name.casefold()
            if nm in bones_by_name:
                return bones_by_name[nm]
            pointer = t.m_Father
        return head

    def add_skin(go, p, matrix, mode):
        r = p["SkinnedMeshRenderer"].read()
        if not r.m_Enabled:
            return
        v, n, uv, ids, weights, names, subs = read_skin(r, matrix)
        # Garment-only helper bones must follow their nearest shared ancestor.
        # Mapping them to the root tears clothing away when the avatar moves.
        remap = np.array([mapped_bone(ptr) for ptr in r.m_Bones])
        ids = remap[ids]
        if mode == "hair":
            # Hair prefabs are authored in head-local coordinates.
            v += bone_matrices[head][:3, 3]
            ids = np.full((len(v), 4), head)
            weights = np.zeros((len(v), 4)); weights[:, 0] = 1
        if mode == "body":
            # Exclude the body beneath the outfit. Keep the head, arms and
            # lower legs, with a small overlap at garment seams.
            keep_subs = []
            head_subs = []
            for sub in subs:
                tri = np.asarray(sub, int).reshape(-1, 3)
                c = v[tri].mean(1)
                x, y = np.abs(c[:, 0]), c[:, 1]
                head_mask = (y > head_level) & (x < .235)
                # Preserve the entire lower body, including feet and knees.
                # Clothing hems vary per outfit and cannot define a leg cutoff.
                if name in ("playermale", "playerfemale"):
                    head_mask = np.zeros_like(head_mask)
                    head_region = (y > 1.58) & (x < .14)
                else:
                    head_region = head_mask
                limbs = ~head_region
                # Remove only fully covered torso triangles. Never cut legs or
                # feet based on a garment's bounds or a single ray.
                candidates = np.flatnonzero(limbs & (y > .03) & (y < 1.48) & (x < .30))
                for start in range(0, len(candidates), 2048):
                    batch = candidates[start:start + 2048]
                    limbs[batch[covered(tri[batch], v, n)]] = False
                keep_subs.append(tri[limbs])
                head_subs.append(tri[head_mask] if name not in ("playermale", "playerfemale")
                                 else np.empty((0, 3), dtype=int))
            groups = [("Skin", False, keep_subs), ("Head", True, head_subs)]
        else:
            groups = [(go.m_Name, mode in ("hair", "head"), subs)]
        for label, is_head, group in groups:
            selected = []
            for j, sub in enumerate(group):
                if len(sub):
                    selected.append((materials.material(r.m_Materials[min(j, len(r.m_Materials)-1)]),
                                     np.asarray(sub, int).reshape(-1, 3)))
            if not selected:
                continue
            used = np.unique(np.concatenate([t.reshape(-1) for _, t in selected]))
            local = np.zeros(len(v), int)
            local[used] = np.arange(len(used))
            parts.append((label, is_head, v[used], n[used], uv[used], ids[used], weights[used],
                          [(m, local[t]) for m, t in selected]))

    add_skin(*body[0], space, "body")
    if name in ("playermale", "playerfemale"):
        head_node = next(((g, p) for g, p in body_nodes if g.m_Name.endswith("_HeadMirror")
                          and "SkinnedMeshRenderer" in p), None)
        if head_node is None:
            raise ValueError(name + ": missing player head")
        add_skin(*head_node, space, "head")
    for kind, root in outfit:
        for go, p in walk(root):
            if not (go.m_Name.endswith("_LOD0") or
                    ("LOD" not in go.m_Name and "Shadow" not in go.m_Name)):
                continue
            if UNSAFE.search(go.m_Name):
                continue
            if "SkinnedMeshRenderer" in p:
                add_skin(go, p, np.eye(4), "hair" if kind == "hair" else "clothes")
            elif "MeshRenderer" in p and "MeshFilter" in p:
                r = p["MeshRenderer"].read()
                if not r.m_Enabled:
                    continue
                mesh = p["MeshFilter"].read().m_Mesh.deref().read()
                h = MeshHandler(mesh); h.process()
                v = np.asarray(h.m_Vertices, float)[:, :3]
                n = np.asarray(h.m_Normals, float)[:, :3]
                uv = np.asarray(h.m_UV0, float)[:, :2] if h.m_UV0 else np.zeros((len(v), 2))
                v, n = transform_points(v, n, world(p["Transform"].read()))
                if kind == "hair":
                    v += bone_matrices[head][:3, 3]
                ids = np.full((len(v), 4), head)
                weights = np.zeros((len(v), 4)); weights[:, 0] = 1
                subs = [(materials.material(r.m_Materials[min(i, len(r.m_Materials)-1)]),
                         np.asarray(s, int).reshape(-1, 3)) for i, s in enumerate(h.get_triangles()) if s]
                parts.append((go.m_Name, True, v, n, uv, ids, weights, subs))
    # The eye renderers are rigidly attached to the head.
    for go, p in body_nodes:
        if "MeshRenderer" not in p or "MeshFilter" not in p or "eye" not in go.m_Name.lower():
            continue
        r = p["MeshRenderer"].read()
        if not r.m_Enabled or re.search(r"lod[1-9]|shadow", go.m_Name, re.I):
            continue
        h = MeshHandler(p["MeshFilter"].read().m_Mesh.deref().read()); h.process()
        v = np.asarray(h.m_Vertices, float)[:, :3]
        n = np.asarray(h.m_Normals, float)[:, :3]
        uv = np.asarray(h.m_UV0, float)[:, :2] if h.m_UV0 else np.zeros((len(v), 2))
        v, n = transform_points(v, n, space @ world(p["Transform"].read()))
        ids = np.full((len(v), 4), head)
        weights = np.zeros((len(v), 4)); weights[:, 0] = 1
        subs = [(materials.material(r.m_Materials[min(i, len(r.m_Materials)-1)]),
                 np.asarray(s, int).reshape(-1, 3)) for i, s in enumerate(h.get_triangles()) if s]
        parts.append((go.m_Name, True, v, n, uv, ids, weights, subs))

    out = bytearray(b"PQC1" + struct.pack("<H", len(bone_ts)))
    for i, nm in enumerate(bone_names):
        parent = parents[i]
        local = np.linalg.inv(bone_matrices[parent]) @ bone_matrices[i] if parent >= 0 else bone_matrices[i]
        pos, rot, scale = decompose(local)
        write_string(out, nm)
        out.extend(struct.pack("<i10f", parent, *pos, *rot, *scale))
    out.extend(struct.pack("<H", len(parts)))
    for label, is_head, v, n, uv, ids, weights, subs in parts:
        write_string(out, label)
        out.extend(struct.pack("<BI", int(is_head), len(v)))
        if ids.shape[1] > 4:
            raise ValueError("Too many skin weights")
        packed_ids = np.zeros((len(v), 4), dtype="<u2")
        packed_w = np.zeros((len(v), 4), dtype="<f4")
        packed_ids[:, :ids.shape[1]] = ids
        packed_w[:, :weights.shape[1]] = weights
        packed_w /= np.maximum(packed_w.sum(1, keepdims=True), 1e-8)
        for a, b, c, d, e in zip(v, n, uv, packed_ids, packed_w):
            out.extend(struct.pack("<8f4H4f", *a, *b, *c, *d, *e))
        out.extend(struct.pack("<H", len(subs)))
        for mat, tri in subs:
            indices = np.asarray(tri, dtype="<u4").reshape(-1)
            out.extend(struct.pack("<II", mat, len(indices)))
            out.extend(indices.tobytes())
    (output / (name + ".bytes")).write_bytes(out)
    print(name, len(parts), "parts", len(out) // 1024, "KiB", flush=True)


def export(base, output):
    output.mkdir(parents=True, exist_ok=True)
    streaming = base.parent
    paths = [base / "Characters/base_characters", base / "Clothing/base_clothing"]
    extras = [
        ("lizkatz", "Liz Katz", "Liz Katz/Characters/lizkatz_characters",
         "Liz Katz/Clothing/lizkatz_clothing",
         (("top", "ch_lizkatz_casualtop"), ("bottom", "ch_lizkatz_casualbottom"),
          ("shoes", "ch_lizkatz_casualshoes"), ("hair", "lizkatz_hair"))),
        ("dojacat", "Doja Cat", "Doja Cat/Characters/dojacat_characters",
         "Doja Cat/Clothing/dojacat_clothing",
         (("dress", "ch_amala_top"), ("shoes", "dojacat_shoes"), ("hair", "dojacat_hair"))),
    ]
    extras = [e for e in extras if (streaming / e[2]).is_file() and (streaming / e[3]).is_file()]
    paths += [streaming / p for e in extras for p in (e[2], e[3])]
    chars = UnityPy.load(*(str(p) for p in paths))
    clothes = chars
    materials = CharacterMaterials(output, chars)
    for name in NAMES:
        root = root_for(chars, f"assets/assetpackages/base/characters/{name}.prefab", name)
        write_character(name, root, clothes, materials, output)
    roster = list(NAMES)
    for name, display, _, _, garments in extras:
        root = root_for(chars, "", display)
        outfit = []
        for kind, stem in garments:
            key = next(k for k in chars.container if k.endswith("/" + stem + ".prefab"))
            outfit.append((kind, root_for(chars, key, stem)))
        write_character(name, root, clothes, materials, output, outfit)
        roster.append(name)
    materials.save()
    (output / "roster.txt").write_text("\n".join(roster), encoding="utf8")
    importlib.import_module("Fix-CharacterMaterials").fix(output)


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base", type=Path, required=True)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    args = parser.parse_args()
    export(args.base, args.output)
