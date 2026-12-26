#!/usr/bin/env python3
"""
Blender 4.3.2 Original Rigged Pedestrian, Skeletal Animations & VAT Baker.

Outputs:
  /workspace/blender-assets/CyberPedestrian.blend
  /workspace/unity-projects/AeroplaneChess2D/Assets/Models/CyberCity/CyberPedestrian.fbx
  /workspace/unity-projects/AeroplaneChess2D/Assets/Models/CyberCity/CyberPedestrian_VAT.fbx
  /workspace/unity-projects/AeroplaneChess2D/Assets/VAT/Pedestrians/Pedestrian_VAT_Pos.exr
  /workspace/unity-projects/AeroplaneChess2D/Assets/VAT/Pedestrians/Pedestrian_VAT_Norm.exr
  /workspace/unity-projects/AeroplaneChess2D/Assets/VAT/Pedestrians/Pedestrian_VAT_Config.json

Coordinate convention:
  Unity (ux, uy, uz) <-> Blender (-ux, -uz, uy) when exported with axis_forward='-Z', axis_up='Y'.
  So character faces Blender -Y (Unity +Z), feet rest at Blender Z=0 (Unity Y=0), head at ~1.78m.
"""
import json
import math
import os
import bpy
import bmesh
from mathutils import Vector, Matrix, Euler
import numpy as np

BLEND_OUT = "/workspace/blender-assets/CyberPedestrian.blend"
MODELS_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/Models/CyberCity"
TEX_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/Textures/CyberCity"
VAT_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/VAT/Pedestrians"
RIGGED_FBX = os.path.join(MODELS_DIR, "CyberPedestrian.fbx")
VAT_FBX = os.path.join(MODELS_DIR, "CyberPedestrian_VAT.fbx")
POS_EXR = os.path.join(VAT_DIR, "Pedestrian_VAT_Pos.exr")
NORM_EXR = os.path.join(VAT_DIR, "Pedestrian_VAT_Norm.exr")
CONFIG_JSON = os.path.join(VAT_DIR, "Pedestrian_VAT_Config.json")

os.makedirs(MODELS_DIR, exist_ok=True)
os.makedirs(VAT_DIR, exist_ok=True)

FPS = 30


def b2u(v):
    """Exact inverse of generate_vine_ring.py u2b: Blender (bx, by, bz) -> Unity (-bx, bz, -by)."""
    return Vector((-v.x, v.z, -v.y))


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def make_pedestrian_mat():
    mat = bpy.data.materials.new("PedestrianVatMat")
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    for slot, fname, cs in [
        ("Base Color", "Pedestrian_Albedo.png", "sRGB"),
        ("Emission Color", "Pedestrian_Emission.png", "sRGB"),
    ]:
        p = os.path.join(TEX_DIR, fname)
        if os.path.exists(p) and slot in bsdf.inputs:
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = cs
            tex = nt.nodes.new("ShaderNodeTexImage")
            tex.image = img
            nt.links.new(tex.outputs["Color"], bsdf.inputs[slot])
            if slot == "Emission Color":
                bsdf.inputs["Emission Strength"].default_value = 2.0
    p_n = os.path.join(TEX_DIR, "Pedestrian_Normal.png")
    if os.path.exists(p_n):
        img = bpy.data.images.load(p_n, check_existing=True)
        img.colorspace_settings.name = "Non-Color"
        tex = nt.nodes.new("ShaderNodeTexImage")
        tex.image = img
        nm = nt.nodes.new("ShaderNodeNormalMap")
        nt.links.new(tex.outputs["Color"], nm.inputs["Color"])
        nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    return mat


def add_limb_tube(bm, rings, bone_name, vgroup_map, closed_end=True):
    """Build a smooth closed rounded tube and record vertex bone weights."""
    vert_rings = []
    for cx, cy, cz, rx, ry, segs in rings:
        ring = []
        for i in range(segs):
            a = (i / segs) * math.pi * 2.0
            v = bm.verts.new((cx + math.cos(a) * rx, cy + math.sin(a) * ry, cz))
            vgroup_map[v] = {bone_name: 1.0}
            ring.append(v)
        vert_rings.append(ring)

    segs = len(vert_rings[0])
    for r in range(len(vert_rings) - 1):
        r0, r1 = vert_rings[r], vert_rings[r + 1]
        for i in range(segs):
            inext = (i + 1) % segs
            f = bm.faces.new((r0[i], r0[inext], r1[inext], r1[i]))
            f.smooth = True

    if closed_end:
        f_bot = bm.faces.new(list(reversed(vert_rings[0])))
        f_bot.smooth = True
        f_top = bm.faces.new(vert_rings[-1])
        f_top.smooth = True


def build_humanoid_mesh_and_weights(mat):
    """Stylized ~1.78m cyberpunk pedestrian mesh facing Blender -Y, feet at Z=0."""
    bm = bmesh.new()
    vgroup_map = {}  # BMVert -> {bone_name: weight}

    # Pelvis / waist
    add_limb_tube(bm, [
        (0, 0, 0.80, 0.145, 0.100, 10),
        (0, 0, 0.90, 0.160, 0.110, 10),
        (0, 0, 0.98, 0.150, 0.105, 10),
    ], "Pelvis", vgroup_map)

    # Spine & Chest (cyber jacket with popped collar)
    add_limb_tube(bm, [
        (0, 0, 0.96, 0.155, 0.110, 10),
        (0, 0, 1.12, 0.175, 0.120, 10),
        (0, 0, 1.24, 0.195, 0.125, 10),
    ], "Spine", vgroup_map)

    add_limb_tube(bm, [
        (0, 0, 1.20, 0.210, 0.130, 12),
        (0, 0, 1.38, 0.220, 0.135, 12),
        (0, 0, 1.46, 0.170, 0.115, 12),
        (0, 0, 1.52, 0.110, 0.095, 12),  # popped jacket collar base
    ], "Chest", vgroup_map)

    # Head + cyber visor protrusion facing -Y
    add_limb_tube(bm, [
        (0, -0.01, 1.50, 0.068, 0.068, 10),
        (0, -0.01, 1.57, 0.095, 0.102, 10),
        (0, -0.01, 1.66, 0.105, 0.112, 10),
        (0, -0.01, 1.74, 0.090, 0.098, 10),
        (0, -0.01, 1.78, 0.052, 0.056, 10),
    ], "Head", vgroup_map)
    # Visor band on front (-Y)
    visor_mat = Matrix.Translation((0, -0.105, 1.655)) @ Matrix.Diagonal((0.165, 0.045, 0.045, 1.0))
    vr = bmesh.ops.create_cube(bm, size=1.0, matrix=visor_mat)
    for v in vr["verts"]:
        vgroup_map[v] = {"Head": 1.0}

    # Arms & Legs
    for side, sfx in ((-1.0, ".L"), (+1.0, ".R")):
        # Upper Arm
        add_limb_tube(bm, [
            (side * 0.245, 0.00, 1.41, 0.060, 0.060, 8),
            (side * 0.265, 0.00, 1.28, 0.056, 0.056, 8),
            (side * 0.275, 0.00, 1.14, 0.050, 0.050, 8),
        ], f"UpperArm{sfx}", vgroup_map)
        # Lower Arm + Hand
        add_limb_tube(bm, [
            (side * 0.275, 0.00, 1.15, 0.048, 0.048, 8),
            (side * 0.280, -0.01, 1.00, 0.042, 0.042, 8),
            (side * 0.282, -0.02, 0.87, 0.038, 0.030, 8),
            (side * 0.282, -0.02, 0.80, 0.030, 0.024, 8),
        ], f"LowerArm{sfx}", vgroup_map)

        # Thigh
        add_limb_tube(bm, [
            (side * 0.095, 0.00, 0.86, 0.082, 0.082, 8),
            (side * 0.098, 0.00, 0.68, 0.072, 0.072, 8),
            (side * 0.100, 0.00, 0.48, 0.060, 0.060, 8),
        ], f"Thigh{sfx}", vgroup_map)
        # Shin
        add_limb_tube(bm, [
            (side * 0.100, 0.00, 0.49, 0.058, 0.058, 8),
            (side * 0.100, 0.01, 0.28, 0.050, 0.052, 8),
            (side * 0.100, 0.00, 0.10, 0.046, 0.048, 8),
        ], f"Shin{sfx}", vgroup_map)
        # Boot / Foot extending forward toward -Y
        foot_mat = Matrix.Translation((side * 0.100, -0.055, 0.052)) @ Matrix.Diagonal((0.102, 0.220, 0.104, 1.0))
        fr = bmesh.ops.create_cube(bm, size=1.0, matrix=foot_mat)
        for v in fr["verts"]:
            vgroup_map[v] = {f"Foot{sfx}": 1.0}

    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.verts.ensure_lookup_table()
    bm.verts.index_update()

    # Smooth height-based UV0 ("UVMap") matching Pedestrian_* texture layout
    uv0 = bm.loops.layers.uv.new("UVMap")
    # Also create exact per-vertex UV1 ("UV_VAT"): u = (vert_idx + 0.5) / N, v = 0.5
    n_verts = len(bm.verts)
    uv1 = bm.loops.layers.uv.new("UV_VAT")

    for f in bm.faces:
        for loop in f.loops:
            v = loop.vert
            co = v.co
            u = (math.atan2(co.y, co.x) / (2.0 * math.pi)) + 0.5
            vv = max(0.01, min(0.99, co.z / 1.78))
            loop[uv0].uv = (u, vv)
            loop[uv1].uv = ((v.index + 0.5) / float(n_verts), 0.5)

    # Capture vertex index -> weight dict before converting bmesh
    weights_by_idx = {v.index: vgroup_map.get(v, {"Pelvis": 1.0}) for v in bm.verts}

    mesh = bpy.data.meshes.new("CyberPedestrianMesh")
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()

    obj = bpy.data.objects.new("CyberPedestrianMesh", mesh)
    obj.data.materials.append(mat)
    bpy.context.scene.collection.objects.link(obj)
    return obj, weights_by_idx, n_verts


def build_armature():
    arm_data = bpy.data.armatures.new("CyberPedestrianRig")
    arm_obj = bpy.data.objects.new("CyberPedestrianRig", arm_data)
    bpy.context.scene.collection.objects.link(arm_obj)
    bpy.context.view_layer.objects.active = arm_obj
    bpy.ops.object.mode_set(mode="EDIT")

    eb = arm_data.edit_bones

    def make_bone(name, head, tail, parent=None, connect=False):
        b = eb.new(name)
        b.head = head
        b.tail = tail
        if parent:
            b.parent = eb[parent]
            b.use_connect = connect
        return b

    make_bone("Root", (0, 0, 0.0), (0, 0, 0.20))
    make_bone("Pelvis", (0, 0, 0.86), (0, 0, 0.98), "Root")
    make_bone("Spine", (0, 0, 0.98), (0, 0, 1.22), "Pelvis", True)
    make_bone("Chest", (0, 0, 1.22), (0, 0, 1.49), "Spine", True)
    make_bone("Head", (0, 0, 1.49), (0, 0, 1.78), "Chest", True)

    for side, sfx in ((-1.0, ".L"), (+1.0, ".R")):
        make_bone(f"UpperArm{sfx}", (side * 0.245, 0, 1.41), (side * 0.275, 0, 1.14), "Chest")
        make_bone(f"LowerArm{sfx}", (side * 0.275, 0, 1.14), (side * 0.282, -0.02, 0.82), f"UpperArm{sfx}", True)
        make_bone(f"Thigh{sfx}", (side * 0.095, 0, 0.86), (side * 0.100, 0, 0.48), "Pelvis")
        make_bone(f"Shin{sfx}", (side * 0.100, 0, 0.48), (side * 0.100, 0, 0.10), f"Thigh{sfx}", True)
        make_bone(f"Foot{sfx}", (side * 0.100, 0, 0.10), (side * 0.100, -0.16, 0.02), f"Shin{sfx}", True)

    bpy.ops.object.mode_set(mode="OBJECT")
    return arm_obj


def bind_mesh_to_armature(mesh_obj, arm_obj, weights_by_idx):
    bone_names = [b.name for b in arm_obj.data.bones]
    vg_by_name = {bn: mesh_obj.vertex_groups.new(name=bn) for bn in bone_names}
    for vidx, wdict in weights_by_idx.items():
        for bn, w in wdict.items():
            if bn in vg_by_name:
                vg_by_name[bn].add([vidx], w, "REPLACE")
    mod = mesh_obj.modifiers.new("Armature", type="ARMATURE")
    mod.object = arm_obj
    mesh_obj.parent = arm_obj


def set_pose_rot(pose_bones, bone_name, rx_deg=0.0, ry_deg=0.0, rz_deg=0.0, frame=0):
    pb = pose_bones[bone_name]
    pb.rotation_mode = "XYZ"
    pb.rotation_euler = Euler((math.radians(rx_deg), math.radians(ry_deg), math.radians(rz_deg)), "XYZ")
    pb.keyframe_insert(data_path="rotation_euler", frame=frame)


def set_pose_loc(pose_bones, bone_name, lx=0.0, ly=0.0, lz=0.0, frame=0):
    pb = pose_bones[bone_name]
    pb.location = Vector((lx, ly, lz))
    pb.keyframe_insert(data_path="location", frame=frame)


def create_actions(arm_obj):
    arm_obj.animation_data_create()
    pbs = arm_obj.pose.bones
    clips = []

    def reset_all():
        for pb in pbs:
            pb.rotation_mode = "XYZ"
            pb.rotation_euler = (0, 0, 0)
            pb.location = (0, 0, 0)

    # 1. Idle (30 frames, 0..29, looping)
    act_idle = bpy.data.actions.new("Idle")
    arm_obj.animation_data.action = act_idle
    reset_all()
    for f in range(30):
        t = (f / 30.0) * math.pi * 2.0
        breath = math.sin(t)
        sway = math.sin(t * 1.0 + 0.5)
        set_pose_loc(pbs, "Pelvis", lx=0.012 * sway, lz=0.008 * breath, frame=f)
        set_pose_rot(pbs, "Spine", rx_deg=1.8 * breath, rz_deg=1.5 * sway, frame=f)
        set_pose_rot(pbs, "Chest", rx_deg=2.2 * breath, frame=f)
        set_pose_rot(pbs, "Head", rx_deg=-1.5 * breath, rz_deg=5.0 * math.sin(t - 0.3), frame=f)
        set_pose_rot(pbs, "UpperArm.L", rx_deg=3.0 * breath, ry_deg=-4.0, frame=f)
        set_pose_rot(pbs, "UpperArm.R", rx_deg=-3.0 * breath, ry_deg=4.0, frame=f)
        set_pose_rot(pbs, "LowerArm.L", rx_deg=-10.0 - 3.0 * breath, frame=f)
        set_pose_rot(pbs, "LowerArm.R", rx_deg=-10.0 + 3.0 * breath, frame=f)
    clips.append({"clipName": "Idle", "sourceActionName": "Idle", "action": act_idle, "frameCount": 30, "looping": True})

    # 2. Walk (30 frames, 0..29, looping)
    act_walk = bpy.data.actions.new("Walk")
    arm_obj.animation_data.action = act_walk
    reset_all()
    for f in range(30):
        t = (f / 30.0) * math.pi * 2.0
        s = math.sin(t)
        c = math.cos(t)
        bob = 0.032 * abs(s) - 0.016
        set_pose_loc(pbs, "Pelvis", lz=bob, frame=f)
        set_pose_rot(pbs, "Pelvis", rz_deg=6.0 * s, frame=f)
        set_pose_rot(pbs, "Spine", rx_deg=4.0, rz_deg=-6.0 * s, frame=f)
        set_pose_rot(pbs, "Chest", rx_deg=3.0, rz_deg=-5.0 * s, frame=f)
        set_pose_rot(pbs, "Head", rx_deg=-3.0, frame=f)

        # Thigh forward swing is positive X rotation for bones pointing downward (-Z) toward -Y?
        # Verify: +X rotation in right-hand rule rotates -Z toward +Y (backward) and +Z toward -Y (forward).
        # So -X rotates thigh (-Z) forward toward -Y!
        l_thigh = -28.0 * s
        r_thigh = +28.0 * s
        l_knee = max(0.0, 36.0 * math.sin(t - 0.7))
        r_knee = max(0.0, 36.0 * math.sin(t + math.pi - 0.7))
        set_pose_rot(pbs, "Thigh.L", rx_deg=l_thigh, frame=f)
        set_pose_rot(pbs, "Thigh.R", rx_deg=r_thigh, frame=f)
        set_pose_rot(pbs, "Shin.L", rx_deg=l_knee, frame=f)
        set_pose_rot(pbs, "Shin.R", rx_deg=r_knee, frame=f)
        set_pose_rot(pbs, "Foot.L", rx_deg=-0.45 * l_knee + 8.0 * c, frame=f)
        set_pose_rot(pbs, "Foot.R", rx_deg=-0.45 * r_knee - 8.0 * c, frame=f)

        # Opposite arm swing
        set_pose_rot(pbs, "UpperArm.L", rx_deg=-l_thigh * 0.85, frame=f)
        set_pose_rot(pbs, "UpperArm.R", rx_deg=-r_thigh * 0.85, frame=f)
        set_pose_rot(pbs, "LowerArm.L", rx_deg=-18.0 - 10.0 * max(0.0, -s), frame=f)
        set_pose_rot(pbs, "LowerArm.R", rx_deg=-18.0 - 10.0 * max(0.0, s), frame=f)
    clips.append({"clipName": "Walk", "sourceActionName": "Walk", "action": act_walk, "frameCount": 30, "looping": True})

    # 3. Run / Crosswalk brisk run (24 frames, 0..23, looping)
    act_run = bpy.data.actions.new("Run")
    arm_obj.animation_data.action = act_run
    reset_all()
    for f in range(24):
        t = (f / 24.0) * math.pi * 2.0
        s = math.sin(t)
        bob = 0.075 * abs(s) - 0.030
        set_pose_loc(pbs, "Pelvis", lz=bob, frame=f)
        set_pose_rot(pbs, "Pelvis", rx_deg=-12.0, rz_deg=9.0 * s, frame=f)
        set_pose_rot(pbs, "Spine", rx_deg=-10.0, rz_deg=-10.0 * s, frame=f)
        set_pose_rot(pbs, "Chest", rx_deg=-6.0, rz_deg=-8.0 * s, frame=f)
        set_pose_rot(pbs, "Head", rx_deg=14.0, frame=f)

        l_thigh = -48.0 * s
        r_thigh = +48.0 * s
        l_knee = max(0.0, 68.0 * math.sin(t - 0.65))
        r_knee = max(0.0, 68.0 * math.sin(t + math.pi - 0.65))
        set_pose_rot(pbs, "Thigh.L", rx_deg=l_thigh, frame=f)
        set_pose_rot(pbs, "Thigh.R", rx_deg=r_thigh, frame=f)
        set_pose_rot(pbs, "Shin.L", rx_deg=l_knee, frame=f)
        set_pose_rot(pbs, "Shin.R", rx_deg=r_knee, frame=f)
        set_pose_rot(pbs, "Foot.L", rx_deg=-0.35 * l_knee, frame=f)
        set_pose_rot(pbs, "Foot.R", rx_deg=-0.35 * r_knee, frame=f)

        set_pose_rot(pbs, "UpperArm.L", rx_deg=-l_thigh * 0.95, frame=f)
        set_pose_rot(pbs, "UpperArm.R", rx_deg=-r_thigh * 0.95, frame=f)
        set_pose_rot(pbs, "LowerArm.L", rx_deg=-65.0 - 15.0 * max(0.0, -s), frame=f)
        set_pose_rot(pbs, "LowerArm.R", rx_deg=-65.0 - 15.0 * max(0.0, s), frame=f)
    clips.append({"clipName": "Run", "sourceActionName": "Run", "action": act_run, "frameCount": 24, "looping": True})

    # Push all actions to NLA tracks so FBX exporter embeds them cleanly
    arm_obj.animation_data.action = None
    for clip in clips:
        track = arm_obj.animation_data.nla_tracks.new()
        track.name = clip["clipName"]
        track.strips.new(clip["clipName"], 0, clip["action"])

    return clips


def bake_vat(mesh_obj, arm_obj, clips, n_verts):
    scene = bpy.context.scene
    scene.render.fps = FPS
    # Disable NLA while baking individual actions directly
    for t in arm_obj.animation_data.nla_tracks:
        t.mute = True

    total_frames = sum(c["frameCount"] for c in clips)
    positions = np.zeros((total_frames, n_verts, 3), dtype=np.float32)
    normals = np.zeros((total_frames, n_verts, 3), dtype=np.float32)

    clip_meta = []
    cursor = 0
    for c in clips:
        arm_obj.animation_data.action = c["action"]
        fc = c["frameCount"]
        for local_f in range(fc):
            scene.frame_set(local_f)
            depsgraph = bpy.context.evaluated_depsgraph_get()
            eval_obj = mesh_obj.evaluated_get(depsgraph)
            eval_mesh = eval_obj.to_mesh()
            if len(eval_mesh.vertices) != n_verts:
                raise RuntimeError(f"Vertex count mismatch during VAT bake: {len(eval_mesh.vertices)} vs {n_verts}")
            row = cursor + local_f
            for i, v in enumerate(eval_mesh.vertices):
                # Transform to exact Unity mesh local space!
                pu = b2u(v.co)
                nu = b2u(v.normal)
                if nu.length_squared > 1e-8:
                    nu.normalize()
                else:
                    nu = Vector((0.0, 1.0, 0.0))
                positions[row, i, 0] = pu.x
                positions[row, i, 1] = pu.y
                positions[row, i, 2] = pu.z
                normals[row, i, 0] = nu.x
                normals[row, i, 1] = nu.y
                normals[row, i, 2] = nu.z
            eval_obj.to_mesh_clear()

        clip_meta.append({
            "clipName": c["clipName"],
            "sourceActionName": c["sourceActionName"],
            "startFrame": cursor,
            "endFrame": cursor + fc - 1,
            "frameCount": fc,
            "looping": c["looping"],
        })
        cursor += fc

    for t in arm_obj.animation_data.nla_tracks:
        t.mute = False
    arm_obj.animation_data.action = None

    bmin = positions.min(axis=(0, 1)) - 1e-4
    bmax = positions.max(axis=(0, 1)) + 1e-4
    extent = np.maximum(bmax - bmin, 1e-5)

    # Verify height & feet in Unity local space
    print(f"VAT baked: {n_verts} verts x {total_frames} frames, boundsMin={bmin.tolist()}, boundsMax={bmax.tolist()}")
    pos_norm = np.clip((positions - bmin[None, None, :]) / extent[None, None, :], 0.0, 1.0)
    norm_enc = np.clip(normals * 0.5 + 0.5, 0.0, 1.0)

    def save_exr(path, rgb_array, name):
        h, w, _ = rgb_array.shape
        img = bpy.data.images.new(name, width=w, height=h, alpha=True, float_buffer=True)
        img.colorspace_settings.name = "Non-Color"
        rgba = np.ones((h, w, 4), dtype=np.float32)
        rgba[:, :, :3] = rgb_array
        # Blender image pixels are bottom-to-top row-major flat RGBA, matching Unity UV v=0 at bottom!
        img.pixels.foreach_set(rgba.ravel())
        img.filepath_raw = path
        img.file_format = "OPEN_EXR"
        scene.render.image_settings.file_format = "OPEN_EXR"
        scene.render.image_settings.color_depth = "32"
        scene.render.image_settings.exr_codec = "NONE"
        img.save_render(path, scene=scene)
        bpy.data.images.remove(img)
        print(f"Saved {path} ({os.path.getsize(path) // 1024} KB)")

    save_exr(POS_EXR, pos_norm, "Pedestrian_VAT_Pos")
    save_exr(NORM_EXR, norm_enc, "Pedestrian_VAT_Norm")

    cfg = {
        "sourceBlendPath": BLEND_OUT,
        "sourceFbxPath": "Assets/Models/CyberCity/CyberPedestrian.fbx",
        "vatMeshFbxPath": "Assets/Models/CyberCity/CyberPedestrian_VAT.fbx",
        "rigName": "CyberPedestrianRig",
        "meshName": "CyberPedestrianMesh",
        "vertexCount": int(n_verts),
        "textureWidth": int(n_verts),
        "textureHeight": int(total_frames),
        "boundsMin": [float(bmin[0]), float(bmin[1]), float(bmin[2])],
        "boundsMax": [float(bmax[0]), float(bmax[1]), float(bmax[2])],
        "fps": FPS,
        "totalFrames": int(total_frames),
        "positionTexturePath": "Assets/VAT/Pedestrians/Pedestrian_VAT_Pos.exr",
        "normalTexturePath": "Assets/VAT/Pedestrians/Pedestrian_VAT_Norm.exr",
        "clips": clip_meta,
    }
    with open(CONFIG_JSON, "w", encoding="utf-8") as f:
        json.dump(cfg, f, indent=2)
    print(f"Saved {CONFIG_JSON}")


def main():
    clear_scene()
    mat = make_pedestrian_mat()
    mesh_obj, weights_by_idx, n_verts = build_humanoid_mesh_and_weights(mat)
    arm_obj = build_armature()
    bind_mesh_to_armature(mesh_obj, arm_obj, weights_by_idx)
    clips = create_actions(arm_obj)

    # Bake VAT textures + config directly from Blender actions
    bake_vat(mesh_obj, arm_obj, clips, n_verts)

    # Save master .blend
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT)
    print(f"Saved {BLEND_OUT}")

    # Export rigged FBX with all NLA actions
    bpy.ops.object.select_all(action="DESELECT")
    arm_obj.select_set(True)
    mesh_obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=RIGGED_FBX,
        use_selection=True,
        axis_forward="-Z",
        axis_up="Y",
        use_space_transform=True,
        apply_unit_scale=True,
        bake_anim=True,
        bake_anim_use_nla_strips=True,
        bake_anim_use_all_actions=False,
        add_leaf_bones=False,
        mesh_smooth_type="FACE",
    )
    print(f"Exported {RIGGED_FBX} ({os.path.getsize(RIGGED_FBX) // 1024} KB)")

    # Export clean static rest-pose VAT mesh (no armature)
    vat_mesh_obj = mesh_obj.copy()
    vat_mesh_obj.data = mesh_obj.data.copy()
    vat_mesh_obj.name = "CyberPedestrian_VAT"
    vat_mesh_obj.parent = None
    vat_mesh_obj.modifiers.clear()
    bpy.context.scene.collection.objects.link(vat_mesh_obj)

    bpy.ops.object.select_all(action="DESELECT")
    vat_mesh_obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=VAT_FBX,
        use_selection=True,
        axis_forward="-Z",
        axis_up="Y",
        use_space_transform=True,
        apply_unit_scale=True,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=False,
    )
    print(f"Exported {VAT_FBX} ({os.path.getsize(VAT_FBX) // 1024} KB)")


if __name__ == "__main__":
    main()
