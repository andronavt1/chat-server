#!/usr/bin/env python3
"""
Detailed / sculpted version of the clothed human (v2).

Strategy (no cubes, no visible primitive seams):
  1. Build the v1 character (tools/build_human_blender.py) from smooth lofts/tubes.
  2. JOIN clusters of overlapping parts and VOXEL-REMESH them into single
     continuous watertight surfaces, then polish with Corrective Smooth:
       - JacketBody : jacket shell + sleeves + deltoids  (voxel 5.5mm)
       - JeansBody  : pelvis + buttocks + legs           (voxel 5.0mm)
       - HeadSkin   : head + nose + ears + neck           (voxel 3.0mm)
       - HairMass   : hair cap + back panel + side locks  (voxel 4.5mm)
       - Hand_L     : wrist + palm + fingers + thumb      (voxel 2.8mm)
  3. Subdivision Surface (x4 faces) on every remaining part, x16 on the tee.
  Result: one dense, smooth, sculpted-looking character (~300k triangles),
  exported as models/human_detailed.glb (+ .blend + Cycles previews).
"""
import importlib.util
import os
import sys

import bpy

HERE = os.path.dirname(os.path.abspath(__file__))
ROOT = os.path.dirname(HERE)
OUT_DIR = os.path.join(ROOT, "models")
os.makedirs(OUT_DIR, exist_ok=True)

# load the v1 builder module without running its main()
spec = importlib.util.spec_from_file_location("human_v1", os.path.join(HERE, "build_human_blender.py"))
v1 = importlib.util.module_from_spec(spec)
spec.loader.exec_module(v1)

GLB_PATH = os.path.join(OUT_DIR, "human_detailed.glb")
BLEND_PATH = os.path.join(OUT_DIR, "human_detailed.blend")


def select_only(objs):
    bpy.ops.object.select_all(action='DESELECT')
    for o in objs:
        o.select_set(True)
    bpy.context.view_layer.objects.active = objs[0]


def apply_modifier(obj, mod):
    with bpy.context.temp_override(active_object=obj, object=obj, selected_objects=[obj]):
        bpy.ops.object.modifier_apply(modifier=mod.name)


def join_cluster(names, new_name):
    objs = []
    for n in names:
        o = bpy.data.objects.get(n)
        if o is None:
            print(f"[v2] WARNING missing object: {n}")
        else:
            objs.append(o)
    if not objs:
        return None
    select_only(objs)
    if len(objs) > 1:
        with bpy.context.temp_override(active_object=objs[0], object=objs[0], selected_objects=objs):
            bpy.ops.object.join()
    obj = bpy.context.view_layer.objects.active
    obj.name = new_name
    obj.data.name = new_name + "Mesh"
    return obj


def remesh_cluster(names, new_name, voxel, mat, smooth_iters=20, smooth_factor=0.5):
    obj = join_cluster(names, new_name)
    if obj is None:
        return None
    select_only([obj])
    mod = obj.modifiers.new("VoxelRemesh", 'REMESH')
    mod.mode = 'VOXEL'
    mod.voxel_size = voxel
    try:
        mod.adaptivity = 0.08
    except Exception:
        pass
    for prop in ("use_smooth_shade", "use_smooth_shading"):
        if hasattr(mod, prop):
            try:
                setattr(mod, prop, True)
            except Exception:
                pass
    apply_modifier(obj, mod)
    # polish away voxel steps
    try:
        sm = obj.modifiers.new("Polish", 'CORRECTIVE_SMOOTH')
        sm.iterations = smooth_iters
        sm.factor = smooth_factor
        try:
            sm.smooth_type = 'LENGTH_WEIGHTED'
        except Exception:
            pass
        apply_modifier(obj, sm)
    except Exception as e:
        print(f"[v2] corrective smooth skipped for {new_name}: {e}")
    remove_small_islands(obj)
    obj.data.materials.clear()
    if mat:
        obj.data.materials.append(mat)
    for p in obj.data.polygons:
        p.use_smooth = True
    obj.data.update()
    print(f"[v2] {new_name}: verts={len(obj.data.vertices)} polys={len(obj.data.polygons)}")
    return obj


def remove_small_islands(obj, min_faces=120):
    """Delete tiny disconnected voxel fragments (they show up as dark specks)."""
    import bmesh
    bm = bmesh.new(); bm.from_mesh(obj.data)
    bm.faces.ensure_lookup_table()
    seen = set(); islands = []
    for f in bm.faces:
        if f.index in seen:
            continue
        stack = [f]; faces = []
        while stack:
            cur = stack.pop()
            if cur.index in seen:
                continue
            seen.add(cur.index); faces.append(cur)
            for e in cur.edges:
                for lf in e.link_faces:
                    if lf.index not in seen:
                        stack.append(lf)
        islands.append(faces)
    if len(islands) > 1:
        total = sum(len(i) for i in islands)
        threshold = max(min_faces, int(total * 0.002))
        removed = 0
        for isl in islands:
            if len(isl) < threshold:
                removed += len(isl)
                bmesh.ops.delete(bm, geom=isl, context='FACES_ONLY')
        loose = [v for v in bm.verts if not v.link_faces]
        if loose:
            bmesh.ops.delete(bm, geom=loose, context='VERTS')
        print(f"[v2] {obj.name}: removed {removed} faces in {sum(1 for i in islands if len(i) < threshold)} tiny islands")
    bm.to_mesh(obj.data); bm.free()
    obj.data.update()


def subdiv_object(obj, levels, name_prefix="Subdiv"):
    select_only([obj])
    mod = obj.modifiers.new(name_prefix, 'SUBSURF')
    mod.levels = levels
    mod.render_levels = levels
    apply_modifier(obj, mod)


def stats():
    tris = 0; verts = 0
    for o in bpy.data.objects:
        if o.type == 'MESH':
            verts += len(o.data.vertices)
            tris += sum(len(p.vertices) - 2 for p in o.data.polygons)
    return verts, tris


def look_at(obj, point):
    from mathutils import Vector
    d = Vector(point) - obj.location
    obj.rotation_euler = d.to_track_quat('-Z', 'Y').to_euler()


def render_previews():
    import math as _m
    scene = bpy.context.scene
    world = bpy.data.worlds.new("World") if not scene.world else scene.world
    scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.10, 0.06, 0.16, 1.0)
    bg.inputs[1].default_value = 0.7

    bpy.ops.mesh.primitive_circle_add(vertices=48, radius=4.0, fill_type='NGON', location=(0, 0, 0))
    ground = bpy.context.active_object
    ground.name = "GroundDisc"
    gm = bpy.data.materials.new("Ground")
    gm.use_nodes = True
    gm.node_tree.nodes["Principled BSDF"].inputs["Base Color"].default_value = (0.16, 0.10, 0.22, 1.0)
    gm.node_tree.nodes["Principled BSDF"].inputs["Roughness"].default_value = 0.6
    ground.data.materials.append(gm)

    sun_data = bpy.data.lights.new("Sun", 'SUN')
    sun_data.energy = 3.0; sun_data.color = (1.0, 0.72, 0.5); sun_data.angle = 0.25
    sun = bpy.data.objects.new("Sun", sun_data)
    scene.collection.objects.link(sun)
    sun.rotation_euler = (_m.radians(52), 0, _m.radians(-38))

    key_data = bpy.data.lights.new("Key", 'AREA')
    key_data.energy = 500; key_data.size = 2.0; key_data.color = (1.0, 0.85, 0.7)
    key = bpy.data.objects.new("Key", key_data)
    scene.collection.objects.link(key)
    key.location = (1.8, 2.6, 2.6); look_at(key, (0, 0, 1.0))

    rim_data = bpy.data.lights.new("RimPink", 'AREA')
    rim_data.energy = 700; rim_data.size = 1.5; rim_data.color = (1.0, 0.3, 0.6)
    rim = bpy.data.objects.new("RimPink", rim_data)
    scene.collection.objects.link(rim)
    rim.location = (-2.2, -2.0, 2.2); look_at(rim, (0, 0, 1.2))

    cam_data = bpy.data.cameras.new("Camera")
    cam_data.lens = 52
    cam = bpy.data.objects.new("Camera", cam_data)
    scene.collection.objects.link(cam)
    scene.camera = cam

    scene.render.engine = 'CYCLES'
    scene.cycles.device = 'CPU'
    scene.cycles.samples = 64
    scene.cycles.use_denoising = True
    scene.render.resolution_x = 720
    scene.render.resolution_y = 960
    scene.render.resolution_percentage = 100
    scene.render.image_settings.file_format = 'PNG'
    views = [
        ("detailed_preview_front.png", (0.0, 3.1, 1.05), (0, 0, 0.94)),
        ("detailed_preview_3q.png", (1.7, 2.4, 1.35), (0, 0, 0.94)),
        ("detailed_preview_back.png", (0.4, -3.1, 1.10), (0, 0, 0.94)),
    ]
    for fname, loc, tgt in views:
        cam.location = loc
        look_at(cam, tgt)
        scene.render.filepath = os.path.join(OUT_DIR, fname)
        print("[v2] rendering", fname, "...", flush=True)
        bpy.ops.render.render(write_still=True)
        print("[v2] done:", scene.render.filepath, flush=True)


def main():
    # ---- build v1 character ----
    v1.clear_scene()
    v1.MATS.clear()
    v1.COLLECTION = bpy.data.collections.new("Human")
    bpy.context.scene.collection.children.link(v1.COLLECTION)
    v1.build_human()
    print("[v2] base character built:", len(bpy.data.objects), "objects")

    for _n in ("Buttock_L", "Buttock_R", "BackPocket_L", "BackPocket_R"):
        _o = bpy.data.objects.get(_n)
        if _o:
            bpy.data.objects.remove(_o, do_unlink=True)
    for _o in list(bpy.data.objects):
        if _o.name.startswith("HairStrand_"):
            bpy.data.objects.remove(_o, do_unlink=True)

    processed = set()

    # ---- continuous remeshed clusters ----
    clusters = [
        (["Jacket", "Sleeve_L", "Sleeve_R", "Deltoid_L", "Deltoid_R"],
         "JacketBody", 0.0055, v1.MATS["JacketTeal"], 12, 0.3),
        (["JeansPelvis", "Leg_L", "Leg_R"],
         "JeansBody", 0.0050, v1.MATS["Jeans"], 12, 0.3),
        (["Head", "NoseBridge", "NoseTip", "NoseBase", "Ear_L", "Ear_R", "Neck"],
         "HeadSkin", 0.0030, v1.MATS["Skin"], 10, 0.25),
        (["HairCap", "HairBack", "HairLock_L", "HairLock_R"],
         "HairMass", 0.0045, v1.MATS["Hair"], 12, 0.3),
        (["Wrist_L", "Hand_L_Palm", "Finger_L_0", "Finger_L_1", "Finger_L_2", "Finger_L_3", "Thumb_L"],
         "Hand_L", 0.0028, v1.MATS["Skin"], 10, 0.25),
    ]
    for names, new_name, voxel, mat, iters, factor in clusters:
        obj = remesh_cluster(names, new_name, voxel, mat, iters, factor)
        if obj:
            processed.add(obj.name)

    # ---- tee: heavy subdivision (smooth dense loft) ----
    tee = bpy.data.objects.get("Torso_Tee")
    if tee:
        subdiv_object(tee, 2)
        processed.add(tee.name)
        print(f"[v2] Torso_Tee subdiv2: verts={len(tee.data.vertices)} polys={len(tee.data.polygons)}")

    # ---- subdivision on everything else (all remaining smooth parts) ----
    for obj in list(bpy.data.objects):
        if obj.type != 'MESH' or obj.name in processed:
            continue
        try:
            subdiv_object(obj, 1)
            processed.add(obj.name)
        except Exception as e:
            print(f"[v2] subdiv skipped for {obj.name}: {e}")

    verts, tris = stats()
    print(f"[v2] FINAL objects={len(bpy.data.objects)} vertices={verts} triangles={tris}")

    bpy.ops.export_scene.gltf(filepath=GLB_PATH, export_format='GLB', export_yup=True)
    print("[v2] exported:", GLB_PATH, os.path.getsize(GLB_PATH) // 1024, "KB")
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_PATH)
    print("[v2] saved:", BLEND_PATH, os.path.getsize(BLEND_PATH) // 1024, "KB")

    render_previews()


if __name__ == "__main__":
    main()
