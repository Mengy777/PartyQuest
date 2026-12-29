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
from CharacterMeshRepair import skin_surface, fit_garment, close_small_holes, refine_garment

world = importlib.import_module("Export-ClosetDoors").world_matrix
original = importlib.import_module("Export-GameMap")
transform_points = importlib.import_module("Polish-DiningRoom").transform_points
OUTPUT = ROOT / "Assets/LocalGame/Resources/PartyQuestCharacters"
NAMES = ("amy", "arin", "ashley", "brittney", "dan", "derek",
         "frank", "katherine", "lety", "leah", "madison", "patrick",
         "playerfemale", "playermale", "rachael", "stephanie", "vickie")
REPAIRED = ("amy", "arin", "ashley", "brittney", "katherine", "lety", "leah",
            "playerfemale", "rachael", "stephanie", "vickie", "lizkatz", "dojacat")
FOLLOWUP = ("amy", "arin", "ashley", "brittney", "dojacat", "leah", "lety", "lizkatz",
            "rachael", "stephanie", "vickie")
UNSAFE = re.compile(r"nude|naked|sex|fetish|erotic|underwear|bikini|intimate|blood|"
                    r"genital|vagina|penis|explicit|topless|bottomless|lingerie", re.I)


class CharacterMaterials(SceneMaterials):
    def __init__(self, directory, env):
        super().__init__(directory, "PartyQuestCharacters")
        self.env = env
        self.finished = set()
        self.skin_fallbacks = {}
        self.fallback_skin_indices = set()
        self.face_references = {}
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
        if ("eyes" in name or (self.current_character in REPAIRED and "eye" in name)) and "_Iris_Texture" in tex:
            iris = tex["_Iris_Texture"]
            if iris.m_Texture and iris.m_Texture.m_PathID:
                result["iris"] = self.texture(iris.m_Texture, "b")[0]
                floats = dict(mat.m_SavedProperties.m_Floats)
                colors = dict(mat.m_SavedProperties.m_Colors)
                result["irisRadius"] = float(floats.get("_IrisUVRadius", 0.15))
                result["irisInner"] = color(colors.get("_Iris_Color_Inner"), [1, 1, 1, 1])
                result["irisOuter"] = color(colors.get("_Iris_Color_Outer"), [1, 1, 1, 1])
                if self.current_character in REPAIRED:
                    result["tint"] = [1, 1, 1, 1]
                    result["cutoff"] = 0
                    result["transparent"] = False
                normal = tex.get("_Sclera_Normal")
                if normal and normal.m_Texture and normal.m_Texture.m_PathID:
                    result["normal"], result["normalWrap"] = self.texture(normal.m_Texture, "n")
        if not result["base"] and "skin" in name:
            self.fallback_skin_indices.add(index)
            male = self.current_character in {"arin", "dan", "derek", "frank", "patrick", "playermale"}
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

    def project_fallback_face(self, index, vertices, uv, triangles, head_level, frame):
        # Transfer the reference face texture onto the target's own head UVs.
        # This avoids placing a second set of features at the reference UVs.
        if index not in self.fallback_skin_indices:
            return
        result = self.materials[index]
        path = self.directory / "Textures" / (result["base"].split("/")[-1] + ".png")
        image = Image.open(path).convert("RGBA")
        width, height = image.size
        tri = np.asarray(triangles, int).reshape(-1, 3)
        centers = vertices[tri].mean(1)
        face = tri[(centers[:, 1] > head_level + .015) & (np.abs(centers[:, 0]) < .235)]
        if not len(face):
            raise ValueError("No face UVs for " + self.current_character)
        reference_name = "frank" if self.current_character == "arin" else "amy"
        if reference_name not in self.face_references:
            self.face_references[reference_name] = make_face_reference(self.env, reference_name)
        ref_vertices, ref_uv, ref_tree, ref_frame = self.face_references[reference_name]
        target_center, target_basis, target_width = frame
        ref_center, ref_basis, ref_width = ref_frame
        projected = ((vertices - target_center) @ target_basis) * (ref_width / target_width)
        projected = projected @ ref_basis.T + ref_center
        distances, nearest = ref_tree.query(projected, k=4)
        neighbors = ref_uv[nearest]
        weights = 1 / np.maximum(distances, 1e-5) ** 2
        weights *= np.max(np.abs(neighbors - neighbors[:, :1]), axis=2) < .12
        source_uv = np.sum(neighbors * weights[:, :, None], axis=1) / weights.sum(1)[:, None]
        pixels = np.asarray(image)
        neck = np.flatnonzero((ref_vertices[:, 1] > ref_center[1] - .18) &
                              (ref_vertices[:, 1] < ref_center[1] - .10) &
                              (np.abs(ref_vertices[:, 0]) < .10))
        if not len(neck):
            raise ValueError("No reference neck UVs")
        coords = ref_uv[neck] % 1
        samples = pixels[np.minimum(((1 - coords[:, 1]) * height).astype(int), height - 1),
                         np.minimum((coords[:, 0] * width).astype(int), width - 1), :3]
        tone = tuple(np.median(samples, axis=0).astype('uint8')) + (255,)
        points = np.column_stack((uv[:, 0] * width, (1 - uv[:, 1]) * height))
        # The reference atlas can contain marks in different UV regions.
        # Keep the body uniform and transfer facial detail only to the head.
        image = Image.new("RGBA", image.size, tone)
        pixels_out = np.array(image)
        original_pixels = pixels
        for triangle in face:
            dst = points[triangle]
            src = source_uv[triangle]
            if np.max(np.ptp(src, axis=0)) > .18:
                continue
            lo = np.maximum(np.floor(dst.min(0)).astype(int), 0)
            hi = np.minimum(np.ceil(dst.max(0)).astype(int), [width - 1, height - 1])
            if np.any(hi < lo):
                continue
            a, b, c = dst
            ab, ac = b - a, c - a
            det = ab[0] * ac[1] - ab[1] * ac[0]
            if abs(det) < 1e-6:
                continue
            yy, xx = np.mgrid[lo[1]:hi[1]+1, lo[0]:hi[0]+1]
            dx, dy = xx - a[0], yy - a[1]
            w1 = (dx * ac[1] - dy * ac[0]) / det
            w2 = (ab[0] * dy - ab[1] * dx) / det
            inside = (w1 >= 0) & (w2 >= 0) & (w1 + w2 <= 1)
            if not inside.any():
                continue
            mapped = src[0] + w1[inside, None] * (src[1] - src[0]) + w2[inside, None] * (src[2] - src[0])
            sx = np.clip(mapped[:, 0] * width, 0, width - 1).astype(int)
            sy = np.clip((1 - mapped[:, 1]) * height, 0, height - 1).astype(int)
            pixels_out[yy[inside], xx[inside]] = original_pixels[sy, sx]
        image = Image.fromarray(pixels_out, "RGBA")
        filename = "projected_face_" + self.current_character + "_" + str(index)
        image.save(self.directory / "Textures" / (filename + ".png"), compress_level=2)
        result["base"] = self.resource_prefix + "/Textures/" + filename
        result["baseST"] = [1, 1, 0, 0]
        result["normal"] = ""
        result["normalScale"] = 0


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


def face_frame(nodes, space, head_position):
    eyes = []
    for go, p in nodes:
        if "MeshRenderer" not in p or "MeshFilter" not in p or "eye" not in go.m_Name.lower():
            continue
        renderer = p["MeshRenderer"].read()
        if not renderer.m_Enabled or re.search(r"lod[1-9]|shadow", go.m_Name, re.I):
            continue
        mesh = MeshHandler(p["MeshFilter"].read().m_Mesh.deref().read()); mesh.process()
        vertices = np.asarray(mesh.m_Vertices, float)[:, :3]
        matrix = space @ world(p["Transform"].read())
        vertices = vertices @ matrix[:3, :3].T + matrix[:3, 3]
        eyes.append((vertices.min(0) + vertices.max(0)) * .5)
    if len(eyes) != 2:
        raise ValueError(f"Expected two eyes for face alignment, got {len(eyes)}")
    left, right = sorted(eyes, key=lambda v: v[0])
    center = (left + right) * .5
    across = right - left
    width = np.linalg.norm(across)
    across /= width
    up = center - head_position
    up -= across * np.dot(up, across)
    up /= np.linalg.norm(up)
    forward = np.cross(across, up)
    return center, np.column_stack((across, up, forward)), width


def make_face_reference(env, name="amy"):
    root = root_for(env, f"assets/assetpackages/base/characters/{name}.prefab", name)
    space = np.linalg.inv(world(components(root)["Transform"].read()))
    nodes = list(walk(root))
    body = next(p["SkinnedMeshRenderer"].read() for g, p in nodes
                if "SkinnedMeshRenderer" in p and g.m_Name.endswith("_LOD0"))
    v, _, uv, _, _, names, subs = read_skin(body, space)
    head = next(i for i, name in enumerate(names) if name.casefold() == "head")
    head_position = (space @ world(body.m_Bones[head].deref().read()))[:3, 3]
    skin_triangles = [np.asarray(sub, int).reshape(-1, 3) for j, sub in enumerate(subs)
                      if len(sub) and "skin" in body.m_Materials[j].deref().read().m_Name.casefold()]
    used = np.unique(np.concatenate(skin_triangles).reshape(-1))
    used = used[(v[used, 1] > 1.4) & (np.abs(v[used, 0]) < .23)]
    return v[used], uv[used], cKDTree(v[used]), face_frame(nodes, space, head_position)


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
    frame = (face_frame(body_nodes, space, bone_matrices[head][:3, 3])
             if name in {"arin", "stephanie"} else None)
    surface = None
    if name in FOLLOWUP:
        bv, bn, _, _, _, _, body_subs = read_skin(br, space)
        skin_tris = [np.asarray(sub, int).reshape(-1, 3) for j, sub in enumerate(body_subs)
                     if len(sub) and "skin" in br.m_Materials[j].deref().read().m_Name.casefold()]
        surface = skin_surface(bv, bn, np.concatenate(skin_tris))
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
    if name == "stephanie" and any(g.m_Name == "Dress_LOD0" for _, root in outfit for g, _ in walk(root)):
        kinds.add("dress")
    if name == "katherine" and name in REPAIRED:
        key = next(k for k in clothes_env.container if k.endswith("/katherine_glasses.prefab"))
        outfit.append(("glasses", root_for(clothes_env, key, "katherine_glasses")))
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
        if name in FOLLOWUP or (name in REPAIRED and not (name in {"leah", "vickie", "brittney"} and kind == "bottom")) or kind == "hair":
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
    cloth = np.concatenate(cloth_faces) if cloth_faces else None
    cloth_tree = cKDTree(cloth.mean(1)) if cloth is not None else None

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
                (t >= (-.015 if name in REPAIRED else -.045)) &
                (t <= (.055 if name in REPAIRED else .12))).any(1)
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

    def add_skin(go, p, matrix, mode, garment_kind=None):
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
                if name in REPAIRED and len(tri):
                    j = len(keep_subs)
                    mat = materials.material(r.m_Materials[min(j, len(r.m_Materials)-1)])
                    if frame is not None and mat in materials.fallback_skin_indices:
                        materials.project_fallback_face(mat, v, uv, tri, head_level, frame)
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
                if name in REPAIRED and name not in FOLLOWUP:
                    # Preserve the visible waist, limbs and seams. Only omit the
                    # small central area fully concealed by the normal outfit.
                    limbs &= ~((y > .83) & (y < 1.04) & (x < .075))
                    if cloth_tree is not None:
                        candidates = np.flatnonzero(limbs & (y > .12) & (y < .88) & (x < .30))
                        for start in range(0, len(candidates), 2048):
                            batch = candidates[start:start + 2048]
                            limbs[batch[covered(tri[batch], v, n)]] = False
                elif name not in FOLLOWUP:
                    candidates = np.flatnonzero(limbs & (y > .03) & (y < 1.48) & (x < .30))
                    for start in range(0, len(candidates), 2048):
                        batch = candidates[start:start + 2048]
                        limbs[batch[covered(tri[batch], v, n)]] = False
                keep_subs.append(tri[limbs])
                head_subs.append(tri[head_mask] if name not in ("playermale", "playerfemale")
                                 else np.empty((0, 3), dtype=int))
            groups = [("Skin", False, keep_subs), ("Head", True, head_subs)]
        else:
            groups = [(go.m_Name, mode in ("hair", "head", "glasses"), subs)]
            if mode == "glasses":
                for pointer in r.m_Materials:
                    index = materials.material(pointer)
                    result = materials.materials[index]
                    is_lens = pointer.deref().read().m_Name.casefold().endswith("_glass")
                    result["cutoff"] = 0
                    result["transparent"] = is_lens
                    result["tint"] = [.72, .79, .82, .06] if is_lens else [1, 1, 1, 1]
        for label, is_head, group in groups:
            selected = []
            for j, sub in enumerate(group):
                if len(sub):
                    selected.append((materials.material(r.m_Materials[min(j, len(r.m_Materials)-1)]),
                                     np.asarray(sub, int).reshape(-1, 3)))
            if not selected:
                continue
            if name in FOLLOWUP and mode == "clothes" and garment_kind in {"shirt", "top", "top1", "bottom", "dress"}:
                v = fit_garment(v, surface)
                if name != "stephanie":
                    v, n, uv, ids, weights, selected = close_small_holes(v, n, uv, ids, weights, selected)
                v = refine_garment(v, n, surface, selected)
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
                add_skin(go, p, np.eye(4), "hair" if kind == "hair" else "glasses" if kind == "glasses" else "clothes", kind)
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
                if kind in ("hair", "glasses"):
                    v += bone_matrices[head][:3, 3]
                ids = np.full((len(v), 4), head)
                weights = np.zeros((len(v), 4)); weights[:, 0] = 1
                subs = [(materials.material(r.m_Materials[min(i, len(r.m_Materials)-1)]),
                         np.asarray(s, int).reshape(-1, 3)) for i, s in enumerate(h.get_triangles()) if s]
                if kind == "glasses" and "glass_loD0".casefold() in go.m_Name.casefold():
                    for index, _ in subs:
                        materials.materials[index]["transparent"] = True
                        materials.materials[index]["tint"] = [.72, .79, .82, .22]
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

    magic = b"PQC3" if name in FOLLOWUP else b"PQC2" if name in REPAIRED else b"PQC1"
    out = bytearray(magic + struct.pack("<H", len(bone_ts)))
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


def export_repairs(base, output, reference, followup=False):
    """Stage only repaired rigs, preserving existing material indices."""
    import json
    output.mkdir(parents=True, exist_ok=True)
    if (output / "materials.json").exists():
        raise ValueError("Use an empty staging directory")
    streaming = base.parent
    paths = [base / "Characters/base_characters", base / "Clothing/base_clothing",
             streaming / "Liz Katz/Characters/lizkatz_characters",
             streaming / "Liz Katz/Clothing/lizkatz_clothing",
             streaming / "Doja Cat/Characters/dojacat_characters",
             streaming / "Doja Cat/Clothing/dojacat_clothing"]
    chars = UnityPy.load(*(str(p) for p in paths))
    materials = CharacterMaterials(output, chars)
    materials.materials = json.loads((reference / "materials.json").read_text(encoding="utf8"))["materials"]
    first_new = len(materials.materials)
    names = FOLLOWUP if followup else REPAIRED
    for name in names:
        if name in ("lizkatz", "dojacat"):
            display, garments = {
                "lizkatz": ("Liz Katz", (("top", "ch_lizkatz_casualtop"), ("bottom", "ch_lizkatz_casualbottom"),
                                          ("shoes", "ch_lizkatz_casualshoes"), ("hair", "lizkatz_hair"))),
                "dojacat": ("Doja Cat", (("dress", "ch_amala_top"), ("shoes", "dojacat_shoes"),
                                          ("hair", "dojacat_hair")))
            }[name]
            root = root_for(chars, "", display)
            outfit = []
            for kind, stem in garments:
                key = next(k for k in chars.container if k.endswith("/" + stem + ".prefab"))
                outfit.append((kind, root_for(chars, key, stem)))
            write_character(name, root, chars, materials, output, outfit)
        else:
            root = root_for(chars, f"assets/assetpackages/base/characters/{name}.prefab", name)
            write_character(name, root, chars, materials, output)
    materials.save()
    (output / "roster.txt").write_text((reference / "roster.txt").read_text(encoding="utf8"), encoding="utf8")
    importlib.import_module("Fix-CharacterMaterials").fix(output, reference, first_new)
    (output / "repair-material-start.txt").write_text(str(first_new), encoding="ascii")
    (output / "repair-names.txt").write_text("\n".join(names), encoding="ascii")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--base", type=Path, required=True)
    parser.add_argument("--output", type=Path, default=OUTPUT)
    parser.add_argument("--repair-from", type=Path, help="Stage only repaired characters using this existing library")
    parser.add_argument("--followup", action="store_true", help="Stage only the latest reported character defects")
    args = parser.parse_args()
    if args.repair_from:
        export_repairs(args.base, args.output, args.repair_from, args.followup)
    else:
        export(args.base, args.output)
