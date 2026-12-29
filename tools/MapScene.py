"""Write static scene geometry with original submeshes and lightmap UVs."""
from __future__ import annotations

from collections import Counter, OrderedDict
from pathlib import Path
import math
import re
import struct

import UnityPy
from UnityPy.helpers.MeshHelper import MeshHandler
from MapMaterials import SceneMaterials

# Ordinary architectural pieces, furniture and landscaping only.
EXTRA = (
    (0, r"lp_gazebo"),
    (7, r"mhep_hottub(?:_water)?"),
    (0, r"(?:bathroom|bedroom|livingroom|kitchen|exterior|interior|walltiles)(?:walls|_hole?y|_solid)?|walltiles_(?:holey|solid)|(?:fence(?:dark)?_backyard_tile|behindbackyardfence|fence_hatchhole|fencemovable)(?:[ _]?[0-9]+)?"),
    (1, r"(?:bathroom|bedroom|livingroom|kitchen)floor|ground|groundescapehatch|terrain_close|cb_environment_floor"),
    (2, r"roof"),
    (4, r"window_broken_[0-9]+"),
    (5, r"(?:doorframe[a-z_0-9]*|interiordoorframe|doorexternal|doorinside|doorslide(?:_glass)?_[lr]|entrydoor|frontdoor_post|frontdoorwayconnector|outdoorsliderconnector|sm_door_(?:bottom|top)|cabinetdoor_(?:topnarrow)_[lr]_lp)"),
    (6, r"(?:porch_stool|garage(?:box(?:[abc]|cap[ab]|empty[ab]|filled_lod0|small[ab]|smallemptyb|smallfilled_lod0)?|shelfa_lod0|table_mdl|connector|threshold|cabinets)|toilet(?:_closed)?|toiletpaper|toilettable|bathtub(?:_long)?|doormat|kitchenborder|shelf1_a|clock(?:_glass|_lod0)|wallclock_modern_0001|lamp3_on|lightbulb|airvent(?: (?:downstairs|upstairs)guestbathroom)?|lp_kitchen_[a-h]_mdl|tableset_(?:wooddish|water|vase|coffe|paperbag|candle))"),
    (7, r"lp_path_lining_[1-4]"),
    (7, r"(?:background_(?:house_[ab]|bush_6x)|tree_(?:billboard|background)|treesmall_static|tree_groundplane|grass|grassbigdetail01|bush_nut_02|plant_(?:bush(?:_b)?|hedgebush|treebush)|bushes|lamp_street_high)"),
    (1, r"gazebo rug|wooddeck|lp_path|pathway_spline_(?:gazebo__path|hottub_path)_prefab"),
    (6, r"coffeetable|drawer(?:_?[abc])?|lamppoint|lampwall_noshadow|trashbag"),
    (6, r"pillow2"),
    (6, r"candle(?:small_lod0|big_lod0|_holder_(?:glass|tall))"),
    (6, r"picture0[12]_(?:small|mid|big)"),
    (6, r"photoframe[a-e]|picture_big|picturesetc"),
    (6, r"carpetround_(?:blue|orange)|computer|fireplace|tvstand_mdl"),
    (7, r"f_grass_(?:plain|buttercup|daisy)_lod0|spurgegrasssdetail0[12]|chamomileflowersdetail02|blindnessflowersdetail01|lp_(?:path_lining|rocks_[123]_prefab|gardenlight)|tree_trunk_in_yard|terrain_distance(?:_[0-9]+)?|lantern(?:_glass)?"),
    (7, r"fernsminidetail01|mhep_firepit01(?:_lid)?"),
    (7, r"house_exterior_lod0"),
    (4, r"leaf(?:01|02)?(?:_glass)?|jalousie(?:big_[abc](?:_gray)?|double|small)"),
    (1, r"lp_garagethreshold|airvent (?:artroom|diningroom|kitchen|laundryroom|livingroom|masterbathroom|masterbedroom|spareroom|study|downstairsguestbathroom|upstairsguestbathroom)"),
    (6, r"ashleysbed_mdl|diningcupboard|cookerhood|cookerstove|washer|trashcan|ac_cooler|acunit|electric_meter|electricmeter_glass|ventcover|lp_garagecabinets|lp_winerack|lp_easel|lp_paintstool|pouf(?:big|small)|soderhamn_pillows[1-6]|roundstand_lod0|whiteboard(?:stuffed)?|guitarmount|guitaracoustic_lod0|towelhanger0[12]|wallclock_modern_0001|hand_(?:hour|minute|second)|outlet|bulb|bulbs|shade|head[1-6]|spot[1-6]|cestialamp|donutlamp_prefab|horseshoelamp|lampoint"),
    (6, r"plate[a-f]_lod0|cup[a-f]_lod0|cup|pot|cuttingboard(?:_stand)?|apple_prefab|pear_prefab|banana_prefab|fruitbowl|canned0[1-5]food|cereal0?1box|cereal[12]|coffee01container|container01salt|bottle0[1-3]condiment|cracker01box|pastries01box|peanutbutter|jelly|sack01container|banningsoda01box|soap_lod0|shampoo_lod0|toothbrush_lod0|toothpaste_lod0|towel|pencilcase(?:_filled)?|pencil[a-z]|pen|ruler|notebook[a-c]|notebookstack_(?:small|big)|calculator|keyboard|laptopclosed_lod0|printer|remote"),
    (6, r"(?:box(?:small[a-c]|big[a-c]|mid[a-c]|002)?|folded clothes|clothesbasket|hanger|clothesrail(?:02_short|_short|_long)|stickers|magnet[a-d]|marker[a-c]|dvd(?:set|_[d-f])|hallwaydresser|officechair|outsidearmchair|lawnchair[1-4]|garbagebin|mailbox|pingpongballstorage|peluches_cheeta_lod0|sneakers|blouse|hamburger_prefab|lp_pizza|lp_cactus_lod0|lp_flamingo_[ab]_lod0|mp3dock|balsam_lod0|credit card)"),
    (6, r"(?:props_preBathroom_(?:mascara|eye_liner|face_powder|brush|make-up|cup[12]_glass|base)|shp_pre_(?:bug_spray_1024|ointment_1024|bandages_1024))"),
    (6, r"(?:pm_party(?:lights_nail|light_plug|lights_cable|light_slider_base)|pm_spareroomlights(?:_bed)?|pm_treelights_original_prefab|buglamp(?:cable)?|lp_dirt_prefab|battery_prefab|lp_safe_door|escapehatch_prefab|escapehatch_lights|gazebo lights_backup)"),
    (6, r"(?:crevicedecal_mdl|edgedecal_lp)"),
    (6, r"(?:mg_solocup_lod0|boxbig|pocket_bottle|pingpongball|headphones|plug|nail[12]|lp_safe_base|pm_partylightslider_base)"),
    (7, r"(?:concrete2|holefencegrass|pole)"),
    (6, r"lp_canvas_[ab]"),
    (6, r"owlpic|birchpic|neontext|pre_dec_painting_(?:01|13)|lp_neonsign_lod0"),
    (6, r"kitcken_accessory_[12]|knife(?:[12])?_lp"),
)


def classify(name, original):
    # LampPoint meshes are small lighting helpers, not visible fixtures.
    if re.fullmatch(r"lampp?oint(?: \([0-9]+\))?", name, re.I):
        return None
    if original.EXCLUDE.search(name) or re.search(r"lod[1-9]|helper|blocker|reflection|collider|trigger|light leak", name, re.I):
        return None
    if "shadow" in name.lower() and not re.fullmatch(r"lampwall_noshadow(?: \([0-9]+\))?", name, re.I):
        return None
    n = re.sub(r" \([0-9]+\)$", "", name.lower())
    n = re.sub(r" [0-9]+$", "", n)
    cat = original.category(name) or original.category(n)
    if cat:
        return original.CATEGORIES[cat][0]
    for code, pattern in EXTRA:
        if re.fullmatch(pattern, n, re.I):
            return code
    return None


def under_object(transform, parent_name):
    visited = set()
    while transform is not None:
        go = transform.m_GameObject.deref().read()
        if (go.m_Name or "").lower() == parent_name:
            return True
        parent = transform.m_Father
        if not parent or not parent.m_PathID:
            return False
        key = (id(parent.assetsfile), parent.m_FileID, parent.m_PathID)
        if key in visited:
            return False
        visited.add(key)
        transform = parent.deref().read()
    return False


def ordinary_detail(name, transform):
    # Generic names are safe only inside their source fixture hierarchy.
    n = name.casefold()
    if n in {"base", "wire"}:
        return any(under_object(transform, parent) for parent in ("swivellamp_prefab", "lamp meshes"))
    if n in {"scissors", "brush"}:
        return under_object(transform, "interior")
    if n == "headphones":
        return under_object(transform, "masterbedroom")
    return False


def microwave_part(name, transform):
    # Generic part names are only included under the microwave hierarchy.
    if name.lower() not in {"bodyexternal", "glass", "mechanism", "hinges",
                             "topbutton", "bottombutton", "turntable"}:
        return False
    return under_object(transform, "microwaveoven")


def export_scene(data: Path, output: Path, scene_dir: Path, original):
    files = [data / "level4", *sorted(data.glob("sharedassets*.assets"))]
    files += [p for p in (data / "resources.assets", data / "globalgamemanagers.assets") if p.exists()]
    env = UnityPy.load(*(str(p) for p in files))
    settings = next(o.read() for o in env.objects
                    if o.type.name == "LightmapSettings" and o.assets_file.name == "level4")
    materials = SceneMaterials(scene_dir)
    used_lights = set()
    cache = OrderedDict()
    active_cache = {}
    counts = Counter()
    skipped = Counter()

    def active(transform):
        ptr = transform.m_Father
        if not ptr or not ptr.m_PathID:
            return True
        key = (id(ptr.assetsfile), ptr.m_FileID, ptr.m_PathID)
        if key not in active_cache:
            parent = ptr.deref().read()
            go = parent.m_GameObject.deref().read()
            excluded = re.search(r"player|character|(?:^|[_ ])npc(?:$|[_ ])|^dressed(?: |$)", go.m_Name or "", re.I)
            active_cache[key] = bool(go.m_IsActive) and not excluded and active(parent)
        return active_cache[key]

    def mesh_data(obj):
        key = (obj.assets_file.name, obj.path_id)
        if key in cache:
            cache.move_to_end(key)
            return cache[key]
        handler = MeshHandler(obj.read())
        handler.process()
        value = (handler, handler.get_triangles())
        cache[key] = value
        if len(cache) > 12:
            cache.popitem(last=False)
        return value

    output.parent.mkdir(parents=True, exist_ok=True)
    temp = output.with_suffix(".tmp")
    with temp.open("wb") as f:
        f.write(b"PQM3")
        f.write(struct.pack("<I", 0))
        for obj in env.objects:
            if obj.type.name != "GameObject" or obj.assets_file.name != "level4":
                continue
            go = obj.read()
            name = go.m_Name or ""
            category = classify(name, original)
            if category is None and name.lower() in {"bodyexternal", "glass", "mechanism", "hinges",
                                                       "topbutton", "bottombutton", "turntable"}:
                transform_part = next((p for p in original.parts(go) if p.type.name == "Transform"), None)
                if transform_part and microwave_part(name, transform_part.read()):
                    category = 6
            if category is None and name.lower() in {"d_body", "d_door"}:
                transform_part = next((p for p in original.parts(go) if p.type.name == "Transform"), None)
                if transform_part and under_object(transform_part.read(), "dryer"):
                    category = 6
            if category is None and name.lower() == "glass":
                transform_part = next((p for p in original.parts(go) if p.type.name == "Transform"), None)
                if transform_part and any(under_object(transform_part.read(), parent)
                    for parent in ("interior", "frontdoor_door", "wallclock_modern_0001")):
                    category = 4
            if category is None and name.lower() in {"base", "wire", "scissors", "brush", "headphones"}:
                transform_part = next((p for p in original.parts(go) if p.type.name == "Transform"), None)
                if transform_part and ordinary_detail(name, transform_part.read()):
                    category = 6
            if category is None and name.lower() == "screen":
                transform_part = next((p for p in original.parts(go) if p.type.name == "Transform"), None)
                if transform_part and any(under_object(transform_part.read(), parent)
                                          for parent in ("tv", "lp_tvscreen_prefab")):
                    category = 6
            if category is None and name.lower() == "block_lp":
                transform_part = next((p for p in original.parts(go) if p.type.name == "Transform"), None)
                if transform_part and under_object(transform_part.read(), "knifeblock"):
                    category = 6
            if category is None or not go.m_IsActive:
                continue
            comps = {p.type.name: p for p in original.parts(go)}
            if not all(k in comps for k in ("Transform", "MeshFilter", "MeshRenderer")) or "SkinnedMeshRenderer" in comps:
                continue
            start = f.tell()
            try:
                transform = comps["Transform"].read()
                if not active(transform):
                    continue
                renderer = comps["MeshRenderer"].read()
                if not renderer.m_Enabled:
                    continue
                mesh_obj = comps["MeshFilter"].read().m_Mesh.deref()
                handler, all_subs = mesh_data(mesh_obj)
                batch = getattr(renderer, "m_StaticBatchInfo", None)
                count = getattr(batch, "subMeshCount", 0) if batch else 0
                first = getattr(batch, "firstSubMesh", 0) if batch else 0
                if count:
                    if first + count > len(all_subs):
                        raise ValueError("Invalid static batch range")
                    subs = all_subs[first:first + count]
                else:
                    if "Combined Mesh" in handler.src.m_Name and len(all_subs) > 1:
                        raise ValueError("Unbounded combined mesh")
                    subs = all_subs
                subs = [sub for sub in subs if sub]
                if not subs:
                    continue
                transforms = original.chain(transform)
                if count:
                    batch_root = getattr(renderer, "m_StaticBatchRoot", None)
                    if batch_root and batch_root.m_PathID:
                        transforms = original.chain(batch_root.deref().read())
                    else:
                        # Other rootless static batches already use scene coordinates.
                        transforms = []
                used = sorted({i for sub in subs for tri in sub for i in tri})
                verts = [original.position(tuple(handler.m_Vertices[i][:3]), transforms) for i in used]
                if not verts or not all(math.isfinite(x) and abs(x) < 10000 for v in verts for x in v):
                    raise ValueError("Invalid vertices")
                center = tuple((min(v[i] for v in verts) + max(v[i] for v in verts)) * 0.5 for i in range(3))
                if not (-35 <= center[0] <= 35 and -5 <= center[1] <= 14 and -35 <= center[2] <= 35):
                    continue
                remap = {old: new for new, old in enumerate(used)}
                normals = handler.m_Normals
                uv = handler.m_UV0
                uv2 = handler.m_UV1
                has_normals = bool(normals) and len(normals) == len(handler.m_Vertices) and all(
                    math.isfinite(float(x)) for i in used for x in normals[i][:3])
                has_uv = bool(uv) and len(uv) == len(handler.m_Vertices) and all(
                    math.isfinite(float(x)) for i in used for x in uv[i][:2])
                has_uv2 = bool(uv2) and len(uv2) == len(handler.m_Vertices) and all(
                    math.isfinite(float(x)) for i in used for x in uv2[i][:2])
                light = int(getattr(renderer, "m_LightmapIndex", 65535))
                if not has_uv2 or not 0 <= light < len(settings.m_Lightmaps):
                    light = -1
                st = getattr(renderer, "m_LightmapTilingOffset", None)
                mirrored = sum(1 for _, _, s in transforms for x in s if x < 0) % 2 == 1
                material_ptrs = renderer.m_Materials
                sub_materials = []
                for si in range(len(subs)):
                    ptr = material_ptrs[min(si, len(material_ptrs) - 1)] if material_ptrs else None
                    sub_materials.append(materials.material(ptr))
                pivot = original.position((0, 0, 0), original.chain(transform))
                encoded = name.encode("utf8")
                f.write(struct.pack("<H", len(encoded)))
                f.write(encoded)
                f.write(struct.pack("<BB3fhIH", category, int(has_normals), *pivot, light, len(used), len(subs)))
                for i, v in zip(used, verts):
                    n = original.normal(tuple(normals[i][:3]), transforms) if has_normals else (0, 0, 0)
                    t = tuple(uv[i][:2]) if has_uv else (0, 0)
                    t2 = tuple(uv2[i][:2]) if has_uv2 else (0, 0)
                    if light >= 0 and not count and st:
                        t2 = (t2[0] * st.x + st.z, t2[1] * st.y + st.w)
                    f.write(struct.pack("<10f", *v, *n, *t, *t2))
                for sub, mat in zip(subs, sub_materials):
                    f.write(struct.pack("<II", mat, len(sub) * 3))
                    for tri in sub:
                        order = reversed(tri) if mirrored else tri
                        f.write(struct.pack("<3I", *(remap[i] for i in order)))
                if light >= 0:
                    used_lights.add(light)
                counts[category] += 1
            except (ValueError, KeyError, AttributeError, FileNotFoundError, IndexError) as exc:
                f.seek(start)
                f.truncate()
                skipped[(name, type(exc).__name__, str(exc)[:80])] += 1
                if f.tell() > 8 and not counts:
                    raise
        if not counts[0] or not counts[1] or not counts[3]:
            raise RuntimeError("Missing essential house geometry.")
        f.seek(4)
        f.write(struct.pack("<I", sum(counts.values())))
    materials.export_lightmaps(settings, used_lights)
    materials.save()
    temp.replace(output)
    print("Exported objects by category", dict(counts), flush=True)
    print("Materials", len(materials.materials), "textures", len(materials.textures), flush=True)
    print("Skipped", sum(skipped.values()), list(skipped.items())[:15], flush=True)
    print("Map", output, output.stat().st_size, "bytes", flush=True)
