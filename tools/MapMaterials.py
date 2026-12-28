"""Export the materials and baked illumination used by the selected static scene."""
from __future__ import annotations

from pathlib import Path
import json
import re
import struct

import numpy as np
from PIL import Image


def vector(value, default):
    if value is None:
        return default
    return [float(getattr(value, axis)) for axis in "xyzw"[:len(default)]]


def color(value, default):
    if value is None:
        return default
    return [float(getattr(value, axis)) for axis in "rgba"]


def identity(obj):
    return (obj.assets_file.name, obj.path_id)


def identifier(obj):
    return re.sub(r"[^a-zA-Z0-9_]", "_", obj.assets_file.name) + "_" + str(obj.path_id)


class SceneMaterials:
    def __init__(self, directory: Path, resource_prefix="PartyQuestMap/SceneV3"):
        self.directory = directory
        self.resource_prefix = resource_prefix
        (directory / "Textures").mkdir(parents=True, exist_ok=True)
        (directory / "Lightmaps").mkdir(parents=True, exist_ok=True)
        self.materials = [{
            "tint": [1, 1, 1, 1], "base": "", "normal": "", "mask": "",
            "baseST": [1, 1, 0, 0], "normalST": [1, 1, 0, 0],
            "maskST": [1, 1, 0, 0], "metallic": 0, "smoothness": 0.5,
            "normalScale": 0, "cutoff": 0, "transparent": False,
            "maskRemapMin": [0, 0, 0, 0], "maskRemapMax": [1, 1, 1, 1],
            "emission": [0, 0, 0, 1], "emissionMap": "", "emissionST": [1, 1, 0, 0], "emissionWrap": 0,
            "baseWrap": 0, "normalWrap": 0, "maskWrap": 0
        }]
        self.indices = {}
        self.textures = {}
        self.lightmaps = []

    def texture(self, pointer, kind):
        if not pointer or not pointer.m_PathID:
            return "", 0
        obj = pointer.deref()
        # Video players and mirrors can refer to runtime render targets.
        # Those targets have no readable source pixels in the scene assets.
        if obj.type.name != "Texture2D":
            return "", 0
        key = (*identity(obj), kind)
        if key in self.textures:
            return self.textures[key]
        texture = obj.read()
        image = texture.image.convert("RGBA")
        if kind == "n":
            pixels = np.asarray(image, dtype=np.float32) / 255.0
            # Unity's DXT5 normal maps store X in alpha and Y in green.
            x = pixels[..., 0] * pixels[..., 3] if int(texture.m_TextureFormat) == 12 else pixels[..., 0]
            y = pixels[..., 1]
            nx, ny = x * 2 - 1, y * 2 - 1
            z = np.sqrt(np.maximum(0, 1 - nx * nx - ny * ny))
            rgb = np.stack((x, y, z * 0.5 + 0.5), axis=-1)
            image = Image.fromarray(np.uint8(np.clip(rgb * 255 + 0.5, 0, 255)), "RGB")
        name = kind + "_" + identifier(obj)
        image.save(self.directory / "Textures" / (name + ".png"), compress_level=2)
        settings = getattr(texture, "m_TextureSettings", None)
        wrap = int(getattr(settings, "m_WrapU", getattr(settings, "m_WrapMode", 0))) if settings else 0
        result = (self.resource_prefix + "/Textures/" + name, wrap)
        self.textures[key] = result
        return result

    def material(self, pointer):
        if not pointer or not pointer.m_PathID:
            return 0
        obj = pointer.deref()
        key = identity(obj)
        if key in self.indices:
            return self.indices[key]
        mat = obj.read()
        props = mat.m_SavedProperties
        tex = dict(props.m_TexEnvs)
        cols = dict(props.m_Colors)
        floats = dict(props.m_Floats)
        result = {
            "tint": color(cols.get("_BaseColor") or cols.get("_Color"), [1, 1, 1, 1]),
            "metallic": float(floats.get("_Metallic", 0)),
            "smoothness": float(floats.get("_Smoothness", floats.get("_Glossiness", 0.5))),
            "normalScale": float(floats.get("_NormalScale", floats.get("_BumpScale", 1))),
            "cutoff": float(floats.get("_AlphaCutoff", floats.get("_Cutoff", 0.5)))
                if floats.get("_AlphaCutoffEnable", 0) else 0,
            "transparent": bool(floats.get("_SurfaceType", 0) > 0.5),
            "emission": color(cols.get("_EmissiveColor"), [0, 0, 0, 1])
        }
        result["water"] = mat.m_Name == "HotTubWaterHDRP"
        result["waterColor"] = color(cols.get("_WaterColor"), [0, 0.7, 0.7, 1])
        # HDRP remaps the packed mask's metallic, occlusion and smoothness channels.
        result["maskRemapMin"] = [float(floats.get("_MetallicRemapMin", 0)),
                                   float(floats.get("_AORemapMin", 0)), 0,
                                   float(floats.get("_SmoothnessRemapMin", 0))]
        result["maskRemapMax"] = [float(floats.get("_MetallicRemapMax", 1)),
                                   float(floats.get("_AORemapMax", 1)), 1,
                                   float(floats.get("_SmoothnessRemapMax", 1))]
        for kind, names, prefix in (
            ("base", ("_BaseColorMap", "_MainTex", "_BaseMap", "_Albedo_RGB_Alpha_A"), "b"),
            ("normal", ("_WaveNormals",) if result["water"] else ("_NormalMap", "_BumpMap", "_Normal"), "n"),
            ("mask", ("_MaskMap",), "m")
        ):
            env = next((tex[n] for n in names if n in tex and tex[n].m_Texture
                        and tex[n].m_Texture.m_PathID), None)
            result[kind], result[kind + "Wrap"] = self.texture(env.m_Texture, prefix) if env else ("", 0)
            scale = vector(env.m_Scale, [1, 1]) if env else [1, 1]
            offset = vector(env.m_Offset, [0, 0]) if env else [0, 0]
            result[kind + "ST"] = scale + offset
        emission_env = tex.get("_EmissiveColorMap") or tex.get("_EmissiveMap")
        has_emission = any(v > 0.001 for v in result["emission"][:3])
        if has_emission and emission_env and emission_env.m_Texture and emission_env.m_Texture.m_PathID:
            result["emissionMap"], result["emissionWrap"] = self.texture(emission_env.m_Texture, "e")
            result["emissionST"] = vector(emission_env.m_Scale, [1, 1]) + vector(emission_env.m_Offset, [0, 0])
        else:
            result.update(emissionMap="", emissionWrap=0, emissionST=[1, 1, 0, 0])
        index = len(self.materials)
        self.materials.append(result)
        self.indices[key] = index
        return index

    def export_lightmaps(self, settings, used):
        import imagecodecs
        for index, entry in enumerate(settings.m_Lightmaps):
            if index not in used:
                self.lightmaps.append({"color": "", "direction": ""})
                continue
            obj = entry.m_Lightmap.deref()
            texture = obj.read()
            if int(texture.m_TextureFormat) != 24:
                raise ValueError("Expected BC6H baked lightmap, got " + str(texture.m_TextureFormat))
            width, height = texture.m_Width, texture.m_Height
            rgb = imagecodecs.bcn_decode(texture.get_image_data(), 6, shape=(height, width, 3))
            rgba = np.ones((height, width, 4), dtype="<f2")
            rgba[..., :3] = rgb
            name = "l_" + str(index)
            with (self.directory / "Lightmaps" / (name + ".bytes")).open("wb") as f:
                f.write(struct.pack("<II", width, height))
                f.write(rgba.tobytes())
            direction = ""
            ptr = getattr(entry, "m_DirLightmap", None)
            if ptr and ptr.m_PathID:
                tx = ptr.deref().read()
                dname = "d_" + str(index)
                tx.image.save(self.directory / "Textures" / (dname + ".png"), compress_level=2)
                direction = self.resource_prefix + "/Textures/" + dname
            self.lightmaps.append({"color": self.resource_prefix + "/Lightmaps/" + name, "direction": direction})
            print("Baked lightmap", index, width, height, flush=True)

    def save(self):
        (self.directory / "materials.json").write_text(
            json.dumps({"materials": self.materials, "lightmaps": self.lightmaps}, separators=(",", ":")),
            encoding="utf-8")
