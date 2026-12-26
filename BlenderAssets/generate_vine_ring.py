#!/usr/bin/env python3
"""
Blender 4.3 Unified Procedural Generator for Anti-Gravity Giant Vine Ring Race V2:
- ALL 3D models in the scene come from Blender (zero Unity primitives!).
- Exact parametric math shared with VineRingSpline.cs & TrackGraph.cs:
  * Main 360-deg Giant Vine Ring (R=150m, outward radial gravity)
  * 2 Roller-Coaster 360-deg Vertical Loops (t=0.285 Right-Helix, t=0.740 Left-Helix)
  * 2 Branching Shortcut Skybridges (Fork 1 LEFT 0.095->0.230, Fork 2 RIGHT 0.550->0.680)
  * 4 Smooth Concave-Up Physical Jump Ramps (t=0.048, 0.420, 0.855, 0.930)
  * 2 Overhead Fork Directional Signpost Gantries (t=0.082, 0.535)
  * Guardrails with clean gaps at every Fork & Loop entry/merge
  * BoostPads (main, pre-loop, and mid-shortcut), VineTrunksAndRoots, MegastructureRing,
    RingCenterCore, StartGantry, and OrbitalStarfield
- Completely redesigned sleek high-detail futuristic Hypercar / Jet-Racer (HoverRacer.fbx)
  sculpted with Subdivision Surface (level 2) + crisp edge creases + smooth shading!
"""
import math
import os
import random
import bpy
import bmesh
from mathutils import Vector, Matrix

BLEND_OUT = "/workspace/blender-assets/VineRingScene.blend"
MODELS_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/Models/RingRace"
TEX_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/Textures/RingRace"
ENV_FBX = os.path.join(MODELS_DIR, "VineRingEnvironment.fbx")
RACER_FBX = os.path.join(MODELS_DIR, "HoverRacer.fbx")
RACER_CHECK_PNG = "/workspace/blender-assets/racer_blender_check.png"

os.makedirs(MODELS_DIR, exist_ok=True)

# =====================================================================
# Shared Exact Math (identical to VineRingSpline.cs & TrackGraph.cs)
# =====================================================================
BASE_RADIUS = 150.0
TRACK_WIDTH = 15.0
SAMPLE_COUNT = 480

# Fork Definitions: (id, t_start, t_end, side_sign [-1=LEFT, +1=RIGHT], elev_boost, width)
FORKS = [
    {"id": 0, "t0": 0.095, "t1": 0.230, "side": -1.0, "elev": 3.2, "width": 10.2, "sign_t": 0.082},
    {"id": 1, "t0": 0.550, "t1": 0.680, "side": +1.0, "elev": 3.5, "width": 10.2, "sign_t": 0.535},
]

# Roller-Coaster Vertical Loops:
# (id, t_entry, radius, width, entry_lat, exit_lat, merge_dt)
LOOPS = [
    {"id": 0, "t_entry": 0.285, "radius": 18.0, "width": 10.5, "entry_lat": -2.0, "exit_lat": +11.0, "merge_dt": 0.042},
    {"id": 1, "t_entry": 0.740, "radius": 19.0, "width": 10.5, "entry_lat": +2.0, "exit_lat": -11.0, "merge_dt": 0.042},
]

# Physical Jump Ramps (concave-up quadratic h(u) = H * u^2, flush 0-deg entry!)
JUMP_RAMPS = [
    {"id": 0, "t": 0.048, "lat":  0.0, "width": 8.6, "length": 16.0, "height": 2.35},
    {"id": 1, "t": 0.420, "lat": -1.5, "width": 8.6, "length": 17.0, "height": 2.65},
    {"id": 2, "t": 0.855, "lat": +1.2, "width": 8.6, "length": 16.5, "height": 2.50},
    {"id": 3, "t": 0.930, "lat":  0.0, "width": 9.0, "length": 17.5, "height": 2.70},
]

# Main-track Boost Pads (including high-speed boost strips right before both vertical loops!)
MAIN_BOOST_PADS = [
    (0.025,  0.0),
    (0.160,  2.2),   # main route during Fork 1
    (0.268, -2.0),   # pre-Loop 1 entry booster!
    (0.370,  0.0),
    (0.490, -1.8),
    (0.615, -2.2),   # main route during Fork 2
    (0.723, +2.0),   # pre-Loop 2 entry booster!
    (0.818,  0.0),
    (0.900,  0.0),
]

def repeat01(t):
    r = math.fmod(t, 1.0)
    return r + 1.0 if r < 0.0 else r

def u_cross(a, b):
    return Vector((
        a.y * b.z - a.z * b.y,
        a.z * b.x - a.x * b.z,
        a.x * b.y - a.y * b.x,
    ))

def u_rotate_axis(v, axis, angle_rad):
    c = math.cos(angle_rad)
    s = math.sin(angle_rad)
    return v * c + u_cross(axis, v) * s + axis * (axis.dot(v) * (1.0 - c))

def eval_position(t):
    u = repeat01(t)
    theta = u * math.pi * 2.0 - math.pi * 0.5
    r = (BASE_RADIUS
         + 12.0 * math.sin(4.0 * theta + 0.3)
         + 6.0 * math.cos(6.0 * theta - 0.5))
    z = (26.0 * math.sin(3.0 * theta)
         + 14.0 * math.cos(5.0 * theta + 0.6)
         + 7.0 * math.sin(7.0 * theta - 0.4))
    return Vector((r * math.cos(theta), r * math.sin(theta), z))

def eval_frame(t):
    u = repeat01(t)
    eps = 1e-4
    pos = eval_position(u)
    p_prev = eval_position(u - eps)
    p_next = eval_position(u + eps)

    tangent = (p_next - p_prev).normalized()
    radial = Vector((pos.x, pos.y, 0.0))
    gravity = radial.normalized() if radial.length_squared > 1e-8 else Vector((0.0, -1.0, 0.0))
    inward_up = -gravity

    base_normal = inward_up - tangent * inward_up.dot(tangent)
    if base_normal.length_squared < 1e-6:
        base_normal = u_cross(tangent, Vector((0.0, 0.0, 1.0)))
    base_normal.normalize()

    theta = u * math.pi * 2.0 - math.pi * 0.5
    z_second_deriv = (
        -26.0 * 9.0 * math.sin(3.0 * theta)
        - 14.0 * 25.0 * math.cos(5.0 * theta + 0.6)
        - 7.0 * 49.0 * math.sin(7.0 * theta - 0.4)
    )
    bank_rad = max(-0.20, min(0.20, z_second_deriv * 0.00035))
    normal = u_rotate_axis(base_normal, tangent, bank_rad).normalized()
    if normal.dot(inward_up) < 0.0:
        normal = -normal

    right = u_cross(normal, tangent).normalized()
    normal = u_cross(tangent, right).normalized()
    return {
        "t": u,
        "pos": pos,
        "tangent": tangent,
        "normal": normal,
        "right": right,
        "gravity": gravity,
    }

def eval_shortcut_pos(fork, s):
    f0 = eval_frame(fork["t0"])
    f1 = eval_frame(fork["t1"])
    side = fork["side"]
    p0 = f0["pos"] + f0["right"] * (side * 2.6)
    p1 = f1["pos"] + f1["right"] * (side * 2.6)
    chord = (p1 - p0).length
    m0 = f0["tangent"] * (chord * 0.72)
    m1 = f1["tangent"] * (chord * 0.72)
    s2 = s * s
    s3 = s2 * s
    base = (
        p0 * (2.0 * s3 - 3.0 * s2 + 1.0)
        + m0 * (s3 - 2.0 * s2 + s)
        + p1 * (-2.0 * s3 + 3.0 * s2)
        + m1 * (s3 - s2)
    )
    lift = (math.sin(math.pi * s) ** 2) * fork["elev"]
    rad = Vector((base.x, base.y, 0.0))
    inward = -rad.normalized() if rad.length_squared > 1e-8 else Vector((0.0, 1.0, 0.0))
    return base + inward * lift

def eval_shortcut_frame(fork, s):
    eps = 1e-3
    s0 = max(0.0, s - eps)
    s1 = min(1.0, s + eps)
    pos = eval_shortcut_pos(fork, s)
    tangent = (eval_shortcut_pos(fork, s1) - eval_shortcut_pos(fork, s0)).normalized()
    rad = Vector((pos.x, pos.y, 0.0))
    inward = -rad.normalized() if rad.length_squared > 1e-8 else Vector((0.0, 1.0, 0.0))
    normal = inward - tangent * inward.dot(tangent)
    normal.normalize()
    right = u_cross(normal, tangent).normalized()
    normal = u_cross(tangent, right).normalized()
    return {"pos": pos, "tangent": tangent, "normal": normal, "right": right}

def eval_loop_frame(loop, u):
    """
    Evaluate 360-deg roller-coaster vertical loop frame for u in [0, 1].
    At u=0: flush with main road at (t_entry, entry_lat), Tangent=+T, Normal=+N.
    At u=0.5: inverted at top of loop (height = 2*R), Tangent=-T, Normal=-N.
    At u=1: flush with main road height at (t_entry, exit_lat), Tangent=+T, Normal=+N.
    """
    f = eval_frame(loop["t_entry"])
    P0, T0, N0, R0 = f["pos"], f["tangent"], f["normal"], f["right"]
    rad = loop["radius"]
    ang = u * math.pi * 2.0
    # Smooth S-curve helix lateral shift so entry & exit have 0 lateral slope at u=0 and u=1
    smooth_u = 3.0 * u * u - 2.0 * u * u * u
    lat = loop["entry_lat"] + (loop["exit_lat"] - loop["entry_lat"]) * smooth_u
    fwd = rad * math.sin(ang)
    up = rad * (1.0 - math.cos(ang))
    pos = P0 + T0 * fwd + N0 * up + R0 * lat
    # Analytical loop tangent & inward normal (pointing toward loop center)
    lat_deriv = (loop["exit_lat"] - loop["entry_lat"]) * (6.0 * u - 6.0 * u * u) / (2.0 * math.pi)
    tan_raw = T0 * (rad * math.cos(ang)) + N0 * (rad * math.sin(ang)) + R0 * lat_deriv
    tangent = tan_raw.normalized()
    inward_loop = -T0 * math.sin(ang) + N0 * math.cos(ang)
    right = u_cross(inward_loop, tangent).normalized()
    normal = u_cross(tangent, right).normalized()
    return {"pos": pos, "tangent": tangent, "normal": normal, "right": right}

def u2b(v):
    """Unity Left-Handed Y-up (ux, uy, uz) -> Blender Right-Handed Z-up (-ux, -uz, uy)."""
    return Vector((-v.x, -v.z, v.y))

# Precompute main ring frames
FRAMES = [eval_frame(i / SAMPLE_COUNT) for i in range(SAMPLE_COUNT)]

# =====================================================================
# Blender Scene & Material Helpers
# =====================================================================
def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)

def load_img(name, colorspace="sRGB"):
    path = os.path.join(TEX_DIR, name)
    if not os.path.exists(path):
        return None
    img = bpy.data.images.load(path, check_existing=True)
    img.colorspace_settings.name = colorspace
    return img

def make_pbr_mat(name, albedo_png=None, normal_png=None, base_color=(0.5, 0.5, 0.5, 1.0),
                 metallic=0.0, roughness=0.5, emission_color=None, emission_strength=0.0,
                 emission_png=None, clearcoat=0.0):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    nodes = mat.node_tree.nodes
    links = mat.node_tree.links
    nodes.clear()

    out = nodes.new("ShaderNodeOutputMaterial")
    bsdf = nodes.new("ShaderNodeBsdfPrincipled")
    bsdf.inputs["Base Color"].default_value = base_color
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if "Coat Weight" in bsdf.inputs and clearcoat > 0.0:
        bsdf.inputs["Coat Weight"].default_value = clearcoat
        bsdf.inputs["Coat Roughness"].default_value = 0.08
    links.new(bsdf.outputs["BSDF"], out.inputs["Surface"])

    if albedo_png:
        img = load_img(albedo_png, "sRGB")
        if img:
            tex = nodes.new("ShaderNodeTexImage")
            tex.image = img
            links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])

    if normal_png:
        img = load_img(normal_png, "Non-Color")
        if img:
            tex = nodes.new("ShaderNodeTexImage")
            tex.image = img
            nmap = nodes.new("ShaderNodeNormalMap")
            nmap.inputs["Strength"].default_value = 1.0
            links.new(tex.outputs["Color"], nmap.inputs["Color"])
            links.new(nmap.outputs["Normal"], bsdf.inputs["Normal"])

    if emission_png:
        img = load_img(emission_png, "sRGB")
        if img:
            tex = nodes.new("ShaderNodeTexImage")
            tex.image = img
            links.new(tex.outputs["Color"], bsdf.inputs["Emission Color"])
            bsdf.inputs["Emission Strength"].default_value = emission_strength
    elif emission_color is not None and emission_strength > 0.0:
        bsdf.inputs["Emission Color"].default_value = emission_color
        bsdf.inputs["Emission Strength"].default_value = emission_strength

    return mat

def finish_mesh_object(name, bm, materials, collection, smooth=True):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    if smooth and len(mesh.polygons) > 0:
        mesh.polygons.foreach_set("use_smooth", [True] * len(mesh.polygons))
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    for m in materials:
        obj.data.materials.append(m)
    collection.objects.link(obj)
    return obj

def add_loft(bm, uv_layer, rings_u, uv_us, uv_vs, mat_indices, closed_ring=False, closed_profile=False):
    """Loft a sequence of cross-section rings in Unity coords into Blender bmesh."""
    n_rings = len(rings_u)
    n_pts = len(rings_u[0])
    vert_rings = []
    for r in rings_u:
        vert_rings.append([bm.verts.new(u2b(p)) for p in r])

    ring_count = n_rings if closed_ring else n_rings - 1
    seg_count = n_pts if closed_profile else n_pts - 1

    for i in range(ring_count):
        i_next = (i + 1) % n_rings
        v0_ring = vert_rings[i]
        v1_ring = vert_rings[i_next]
        v0_coord = uv_vs[i]
        v1_coord = uv_vs[i + 1] if (i + 1) < len(uv_vs) else uv_vs[i] + 1.0
        for j in range(seg_count):
            j_next = (j + 1) % n_pts
            u0_coord = uv_us[j]
            u1_coord = uv_us[j + 1] if (j + 1) < len(uv_us) else 1.0
            try:
                f = bm.faces.new((v0_ring[j], v1_ring[j], v1_ring[j_next], v0_ring[j_next]))
                f.material_index = mat_indices[j] if isinstance(mat_indices, list) else mat_indices
                uvs = [(u0_coord, v0_coord), (u0_coord, v1_coord), (u1_coord, v1_coord), (u1_coord, v0_coord)]
                for loop, uv_val in zip(f.loops, uvs):
                    loop[uv_layer].uv = uv_val
            except ValueError:
                pass

def add_oriented_box(bm, uv_layer, center, ax_x, ax_y, ax_z, sx, sy, sz, mat_idx=0):
    hx, hy, hz = sx * 0.5, sy * 0.5, sz * 0.5
    corners_u = [
        center - ax_x*hx - ax_y*hy - ax_z*hz,
        center + ax_x*hx - ax_y*hy - ax_z*hz,
        center + ax_x*hx + ax_y*hy - ax_z*hz,
        center - ax_x*hx + ax_y*hy - ax_z*hz,
        center - ax_x*hx - ax_y*hy + ax_z*hz,
        center + ax_x*hx - ax_y*hy + ax_z*hz,
        center + ax_x*hx + ax_y*hy + ax_z*hz,
        center - ax_x*hx + ax_y*hy + ax_z*hz,
    ]
    vs = [bm.verts.new(u2b(p)) for p in corners_u]
    quads = [
        (0, 3, 2, 1), (4, 5, 6, 7),
        (0, 1, 5, 4), (2, 3, 7, 6),
        (0, 4, 7, 3), (1, 2, 6, 5),
    ]
    uvs = [(0, 0), (1, 0), (1, 1), (0, 1)]
    for q in quads:
        try:
            f = bm.faces.new([vs[k] for k in q])
            f.material_index = mat_idx
            for loop, uv_val in zip(f.loops, uvs):
                loop[uv_layer].uv = uv_val
        except ValueError:
            pass

def add_tube_segment(bm, uv_layer, p0, p1, r0, r1, sides, ref_up, mat_idx=0, uv_v0=0.0, uv_v1=1.0, cap=False):
    d = p1 - p0
    if d.length_squared < 1e-8:
        return
    t = d.normalized()
    u_vec = ref_up - t * ref_up.dot(t)
    if u_vec.length_squared < 1e-6:
        u_vec = u_cross(t, Vector((1, 0, 0)) if abs(t.x) < 0.9 else Vector((0, 1, 0)))
    u_vec.normalize()
    v_vec = u_cross(t, u_vec).normalized()
    ring0, ring1 = [], []
    for k in range(sides):
        a = (k / sides) * math.pi * 2.0
        dir_r = u_vec * math.cos(a) + v_vec * math.sin(a)
        ring0.append(bm.verts.new(u2b(p0 + dir_r * r0)))
        ring1.append(bm.verts.new(u2b(p1 + dir_r * r1)))
    for k in range(sides):
        kn = (k + 1) % sides
        try:
            f = bm.faces.new((ring0[k], ring1[k], ring1[kn], ring0[kn]))
            f.material_index = mat_idx
            u0, u1 = k / sides, (k + 1) / sides
            for loop, uv_val in zip(f.loops, [(u0, uv_v0), (u0, uv_v1), (u1, uv_v1), (u1, uv_v0)]):
                loop[uv_layer].uv = uv_val
        except ValueError:
            pass
    if cap:
        try:
            f0 = bm.faces.new(list(reversed(ring0)))
            f0.material_index = mat_idx
            f1 = bm.faces.new(ring1)
            f1.material_index = mat_idx
        except ValueError:
            pass

# =====================================================================
# 1. RoadDeck (exact 480-segment beveled asphalt composite road)
# =====================================================================
def build_road_deck(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    hw = TRACK_WIDTH * 0.5
    # 8-point cross-section with exact centerline vertex at x=0 for <0.20m alignment!
    profile = [
        (-hw - 0.55, -0.55, 0.00),
        (-hw - 0.25,  0.18, 0.06),
        (-hw + 0.25,  0.00, 0.14),
        ( 0.00,       0.00, 0.50),
        ( hw - 0.25,  0.00, 0.86),
        ( hw + 0.25,  0.18, 0.94),
        ( hw + 0.55, -0.55, 1.00),
        ( 0.00,      -1.35, 0.50),
    ]
    rings_u = []
    uv_us = [p[2] for p in profile] + [0.0]
    uv_vs = []
    dist = 0.0
    for i, f in enumerate(FRAMES):
        if i > 0:
            dist += (f["pos"] - FRAMES[i - 1]["pos"]).length
        uv_vs.append(dist / 14.0)
        pts = [f["pos"] + f["right"] * px + f["normal"] * py for px, py, _ in profile]
        rings_u.append(pts)
    dist += (FRAMES[0]["pos"] - FRAMES[-1]["pos"]).length
    uv_vs.append(dist / 14.0)
    # Top road faces = mat 0 (road), underside = mat 1 (metal)
    mat_indices = [0, 0, 0, 0, 0, 0, 1, 1]
    add_loft(bm, uv, rings_u, uv_us, uv_vs, mat_indices, closed_ring=True, closed_profile=True)
    return finish_mesh_object("RoadDeck", bm, [mats["road"], mats["metal"]], col, smooth=True)

# =====================================================================
# 2. Guardrails (with clean openings at Fork splits/merges & Loop merges!)
# =====================================================================
def is_guardrail_gap(t, side):
    """Return True if the main guardrail on 'side' (-1=left, +1=right) should be open at t."""
    # Open for Forks on their respective side at split & merge
    for fk in FORKS:
        if fk["side"] == side:
            if (fk["t0"] - 0.005 <= t <= fk["t0"] + 0.022) or (fk["t1"] - 0.022 <= t <= fk["t1"] + 0.005):
                return True
    # Open for Loop exit merge apron on the exit side
    for lp in LOOPS:
        exit_side = +1.0 if lp["exit_lat"] > 0 else -1.0
        if exit_side == side:
            if lp["t_entry"] - 0.004 <= t <= lp["t_entry"] + lp["merge_dt"] + 0.008:
                return True
    return False

def build_guardrails(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    hw = TRACK_WIDTH * 0.5

    for side in (-1.0, 1.0):
        # Collect contiguous non-gap runs of indices around the ring
        in_run = False
        runs = []
        cur_run = []
        for i in range(SAMPLE_COUNT):
            t = i / SAMPLE_COUNT
            if not is_guardrail_gap(t, side):
                cur_run.append(i)
                in_run = True
            else:
                if in_run and len(cur_run) >= 2:
                    runs.append(cur_run)
                cur_run = []
                in_run = False
        if in_run and len(cur_run) >= 2:
            runs.append(cur_run)
        # Merge wrap-around run if both index 0 and SAMPLE_COUNT-1 are non-gap
        if len(runs) >= 2 and runs[0][0] == 0 and runs[-1][-1] == SAMPLE_COUNT - 1:
            runs[-1] = runs[-1] + runs[0]
            runs.pop(0)

        for run in runs:
            # Main metallic barrier rail + glowing strip
            rings_metal = []
            rings_glow = []
            uv_vs = []
            dist = 0.0
            for k, idx in enumerate(run):
                f = FRAMES[idx % SAMPLE_COUNT]
                if k > 0:
                    dist += (f["pos"] - FRAMES[run[k - 1] % SAMPLE_COUNT]["pos"]).length
                uv_vs.append(dist / 6.0)
                base_x = side * (hw + 0.42)
                p = f["pos"] + f["right"] * base_x
                R, N = f["right"], f["normal"]
                rings_metal.append([
                    p - R * (side * 0.14) + N * 0.10,
                    p + R * (side * 0.24) + N * 0.10,
                    p + R * (side * 0.24) + N * 1.15,
                    p - R * (side * 0.14) + N * 1.15,
                ])
                rings_glow.append([
                    p - R * (side * 0.18) + N * 0.68,
                    p - R * (side * 0.12) + N * 0.68,
                    p - R * (side * 0.12) + N * 0.88,
                    p - R * (side * 0.18) + N * 0.88,
                ])
            add_loft(bm, uv, rings_metal, [0, 0.25, 0.5, 0.75, 1.0], uv_vs, 0, closed_ring=False, closed_profile=True)
            add_loft(bm, uv, rings_glow, [0, 0.25, 0.5, 0.75, 1.0], uv_vs, 1, closed_ring=False, closed_profile=True)

            # Vertical support posts every 4 samples
            for idx in run[::4]:
                f = FRAMES[idx % SAMPLE_COUNT]
                c = f["pos"] + f["right"] * (side * (hw + 0.55)) + f["normal"] * 0.55
                add_oriented_box(bm, uv, c, f["right"], f["normal"], f["tangent"], 0.22, 1.25, 0.22, mat_idx=0)

    return finish_mesh_object("Guardrails", bm, [mats["metal"], mats["guide_light"]], col, smooth=False)

# =====================================================================
# 3. RollerCoasterLoops (2 dramatic 360-deg vertical loops + exit merge!)
# =====================================================================
def build_roller_coaster_loops(col, mats):
    bm_road = bmesh.new()
    uv_road = bm_road.loops.layers.uv.new("UVMap")
    bm_truss = bmesh.new()
    uv_truss = bm_truss.loops.layers.uv.new("UVMap")

    for lp in LOOPS:
        hw = lp["width"] * 0.5
        loop_segs = 96
        # Part A: 360-deg vertical loop
        frames_all = [eval_loop_frame(lp, i / loop_segs) for i in range(loop_segs + 1)]
        # Part B: Smooth exit merge apron from (t_entry, exit_lat) back to (t_entry + merge_dt, 0.0)
        merge_segs = 28
        for j in range(1, merge_segs + 1):
            s = j / merge_segs
            smooth_s = 3.0 * s * s - 2.0 * s * s * s
            t_cur = repeat01(lp["t_entry"] + lp["merge_dt"] * s)
            mf = eval_frame(t_cur)
            lat = lp["exit_lat"] * (1.0 - smooth_s)
            pos = mf["pos"] + mf["right"] * lat + mf["normal"] * (0.04 * (1.0 - s))
            frames_all.append({
                "pos": pos,
                "tangent": mf["tangent"],
                "normal": mf["normal"],
                "right": mf["right"],
            })

        # Smooth tangent/right on merge section
        for k in range(loop_segs + 1, len(frames_all) - 1):
            t_vec = (frames_all[k + 1]["pos"] - frames_all[k - 1]["pos"]).normalized()
            n_vec = frames_all[k]["normal"]
            r_vec = u_cross(n_vec, t_vec).normalized()
            n_vec = u_cross(t_vec, r_vec).normalized()
            frames_all[k]["tangent"] = t_vec
            frames_all[k]["right"] = r_vec
            frames_all[k]["normal"] = n_vec

        # Road deck profile with raised curbs so cars stay centered inside the loop
        profile = [
            (-hw - 0.35, -0.45, 0.00),
            (-hw - 0.15,  0.42, 0.05),
            (-hw + 0.18,  0.02, 0.12),
            ( 0.00,       0.02, 0.50),
            ( hw - 0.18,  0.02, 0.88),
            ( hw + 0.15,  0.42, 0.95),
            ( hw + 0.35, -0.45, 1.00),
            ( 0.00,      -0.95, 0.50),
        ]
        rings_u = []
        uv_vs = []
        dist = 0.0
        for k, fr in enumerate(frames_all):
            if k > 0:
                dist += (fr["pos"] - frames_all[k - 1]["pos"]).length
            uv_vs.append(dist / 10.0)
            rings_u.append([fr["pos"] + fr["right"] * px + fr["normal"] * py for px, py, _ in profile])

        uv_us = [p[2] for p in profile] + [0.0]
        add_loft(bm_road, uv_road, rings_u, uv_us, uv_vs, [0, 0, 0, 0, 0, 0, 1, 1], closed_ring=False, closed_profile=True)

        # Steel roller-coaster spine truss + glowing guide rails on the loop!
        for side in (-1.0, 1.0):
            rail_rings = []
            for fr in frames_all:
                p = fr["pos"] + fr["right"] * (side * (hw + 0.18)) + fr["normal"] * 0.55
                R, N = fr["right"], fr["normal"]
                rail_rings.append([
                    p - R * 0.10 - N * 0.10,
                    p + R * 0.10 - N * 0.10,
                    p + R * 0.10 + N * 0.10,
                    p - R * 0.10 + N * 0.10,
                ])
            add_loft(bm_truss, uv_truss, rail_rings, [0, 0.25, 0.5, 0.75, 1.0], uv_vs, 1, closed_ring=False, closed_profile=True)

        # Heavy circular roller-coaster steel box-spine underneath the loop (segments 0..loop_segs)
        spine_rings = []
        for k in range(loop_segs + 1):
            fr = frames_all[k]
            c = fr["pos"] - fr["normal"] * 1.85
            R, N = fr["right"], fr["normal"]
            spine_rings.append([
                c - R * 0.65 - N * 0.55,
                c + R * 0.65 - N * 0.55,
                c + R * 0.65 + N * 0.55,
                c - R * 0.65 + N * 0.55,
            ])
        add_loft(bm_truss, uv_truss, spine_rings, [0, 0.25, 0.5, 0.75, 1.0], uv_vs[:loop_segs + 1], 0, closed_ring=False, closed_profile=True)

        # Structural ribs connecting box-spine to loop deck every 4 segments
        for k in range(0, loop_segs + 1, 4):
            fr = frames_all[k]
            p_spine = fr["pos"] - fr["normal"] * 1.85
            for s_side in (-1.0, 1.0):
                p_edge = fr["pos"] + fr["right"] * (s_side * (hw - 0.3)) - fr["normal"] * 0.35
                add_tube_segment(bm_truss, uv_truss, p_spine, p_edge, 0.24, 0.20, 6, fr["tangent"], mat_idx=0)

    obj_road = finish_mesh_object("RollerCoasterLoops", bm_road, [mats["road"], mats["metal"]], col, smooth=True)
    obj_truss = finish_mesh_object("RollerCoasterLoopTrusses", bm_truss, [mats["metal"], mats["guide_light"]], col, smooth=False)
    return obj_road, obj_truss

# =====================================================================
# 4. ShortcutBridges (2 Branching Vine-and-Steel Skybridge Shortcuts)
# =====================================================================
def build_shortcut_bridges(col, mats):
    bm_road = bmesh.new()
    uv_road = bm_road.loops.layers.uv.new("UVMap")
    bm_deco = bmesh.new()
    uv_deco = bm_deco.loops.layers.uv.new("UVMap")

    for fk in FORKS:
        segs = 64
        hw = fk["width"] * 0.5
        sframes = [eval_shortcut_frame(fk, i / segs) for i in range(segs + 1)]
        profile = [
            (-hw - 0.35, -0.45, 0.00),
            (-hw - 0.10,  0.22, 0.06),
            (-hw + 0.20,  0.03, 0.14),
            ( 0.00,       0.03, 0.50),
            ( hw - 0.20,  0.03, 0.86),
            ( hw + 0.10,  0.22, 0.94),
            ( hw + 0.35, -0.45, 1.00),
            ( 0.00,      -1.05, 0.50),
        ]
        rings_u = []
        uv_vs = []
        dist = 0.0
        for i, fr in enumerate(sframes):
            if i > 0:
                dist += (fr["pos"] - sframes[i - 1]["pos"]).length
            uv_vs.append(dist / 12.0)
            rings_u.append([fr["pos"] + fr["right"] * px + fr["normal"] * py for px, py, _ in profile])

        uv_us = [p[2] for p in profile] + [0.0]
        add_loft(bm_road, uv_road, rings_u, uv_us, uv_vs, [0, 0, 0, 0, 0, 0, 1, 1], closed_ring=False, closed_profile=True)

        # Glowing emerald/gold side rails + organic vine trunks cradling the shortcut bridge!
        for side in (-1.0, 1.0):
            rail_rings = []
            vine_rings = []
            for i, fr in enumerate(sframes):
                # Taper rails near s=0 and s=1 so cars never hit rail ends
                s = i / segs
                p_r = fr["pos"] + fr["right"] * (side * (hw + 0.22)) + fr["normal"] * 0.62
                R, N = fr["right"], fr["normal"]
                rail_rings.append([
                    p_r - R * 0.09 - N * 0.12,
                    p_r + R * 0.09 - N * 0.12,
                    p_r + R * 0.09 + N * 0.12,
                    p_r - R * 0.09 + N * 0.12,
                ])
                # Winding wooden vine along underside edge
                wob = math.sin(s * math.pi * 6.0 + side) * 0.45
                p_v = fr["pos"] + fr["right"] * (side * (hw + 0.65) + wob) - fr["normal"] * (0.85 + 0.35 * math.cos(s * math.pi * 4.0))
                v_rad = 0.55 + 0.15 * math.sin(s * math.pi * 8.0)
                vine_rings.append([
                    p_v + R * (v_rad * math.cos(a)) + N * (v_rad * math.sin(a))
                    for a in [k * math.pi * 2.0 / 6.0 for k in range(6)]
                ])
            add_loft(bm_deco, uv_deco, rail_rings[3:-3], [0, 0.25, 0.5, 0.75, 1.0], uv_vs[3:-3], 2, closed_ring=False, closed_profile=True)
            add_loft(bm_deco, uv_deco, vine_rings, [k / 6.0 for k in range(7)], uv_vs, 0, closed_ring=False, closed_profile=True)

        # Steel underside support arches every 8 segments
        for i in range(4, segs - 3, 8):
            fr = sframes[i]
            c = fr["pos"] - fr["normal"] * 1.15
            add_oriented_box(bm_deco, uv_deco, c, fr["right"], fr["normal"], fr["tangent"], fk["width"] + 1.0, 0.45, 0.55, mat_idx=1)

    obj_road = finish_mesh_object("ShortcutBridges", bm_road, [mats["road"], mats["metal"]], col, smooth=True)
    obj_deco = finish_mesh_object("ShortcutBridgeDetails", bm_deco, [mats["bark"], mats["metal"], mats["shortcut_glow"]], col, smooth=True)
    return obj_road, obj_deco

# =====================================================================
# 5. JumpRamps (4 Smooth Concave-Up Quadratic Launch Ramps)
# =====================================================================
def build_jump_ramps(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")

    # Estimate total ring length for dt conversion
    total_len = sum((FRAMES[(i + 1) % SAMPLE_COUNT]["pos"] - FRAMES[i]["pos"]).length for i in range(SAMPLE_COUNT))

    for rp in JUMP_RAMPS:
        segs = 18
        hw = rp["width"] * 0.5
        dt_span = rp["length"] / total_len
        t_start = rp["t"] - dt_span * 0.5
        rings_u = []
        uv_vs = []
        for i in range(segs + 1):
            u = i / segs
            t_cur = repeat01(t_start + dt_span * u)
            fr = eval_frame(t_cur)
            # Smooth concave-up quadratic: h(0)=0, h'(0)=0 (100% flush entry!), h(1)=height
            h = rp["height"] * (u * u)
            base_c = fr["pos"] + fr["right"] * rp["lat"]
            R, N = fr["right"], fr["normal"]
            rings_u.append([
                base_c - R * (hw + 0.25) + N * 0.01,
                base_c - R * hw          + N * (h + 0.04),
                base_c                   + N * (h + 0.04),
                base_c + R * hw          + N * (h + 0.04),
                base_c + R * (hw + 0.25) + N * 0.01,
                base_c                   + N * 0.00,
            ])
            uv_vs.append(u)

        uv_us = [0.0, 0.06, 0.50, 0.94, 1.0, 0.50, 0.0]
        add_loft(bm, uv, rings_u, uv_us, uv_vs, [1, 0, 0, 1, 1, 1], closed_ring=False, closed_profile=True)

        # Back vertical face & steel truss support at launch lip (u=1)
        fr_end = eval_frame(repeat01(t_start + dt_span))
        c_end = fr_end["pos"] + fr_end["right"] * rp["lat"]
        add_oriented_box(bm, uv, c_end + fr_end["normal"] * (rp["height"] * 0.5),
                         fr_end["right"], fr_end["normal"], fr_end["tangent"],
                         rp["width"] + 0.2, rp["height"], 0.45, mat_idx=1)

    return finish_mesh_object("JumpRamps", bm, [mats["jump_ramp"], mats["metal"]], col, smooth=True)

# =====================================================================
# 6. ForkSignposts (2 Overhead Glowing Directional Gantries at Forks)
# =====================================================================
def build_fork_signposts(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    hw = TRACK_WIDTH * 0.5

    for fk in FORKS:
        f = eval_frame(fk["sign_t"])
        pos, R, N, T = f["pos"], f["right"], f["normal"], f["tangent"]
        side = fk["side"]  # -1=LEFT shortcut, +1=RIGHT shortcut

        # Twin steel side towers
        for s in (-1.0, 1.0):
            c = pos + R * (s * (hw + 1.1)) + N * 5.2
            add_oriented_box(bm, uv, c, R, N, T, 0.65, 10.6, 0.65, mat_idx=0)
        # Overhead horizontal gantry beam
        add_oriented_box(bm, uv, pos + N * 9.8, R, N, T, TRACK_WIDTH + 3.0, 1.15, 0.85, mat_idx=0)

        # Glowing Shortcut Chevron Sign Panel on shortcut side (emerald/gold glow = mat 2)
        sc_x = side * 3.8
        add_oriented_box(bm, uv, pos + R * sc_x + N * 8.2, R, N, T, 5.2, 1.65, 0.25, mat_idx=2)
        # Glowing angled arrow chevron bars pointing toward shortcut side
        arrow_dir = R * side
        add_oriented_box(bm, uv, pos + R * (sc_x + side * 1.4) + N * 8.6,
                         (arrow_dir + N * 0.5).normalized(), (-arrow_dir * 0.5 + N).normalized(), T,
                         1.8, 0.35, 0.35, mat_idx=2)
        add_oriented_box(bm, uv, pos + R * (sc_x + side * 1.4) + N * 7.8,
                         (arrow_dir - N * 0.5).normalized(), (arrow_dir * 0.5 + N).normalized(), T,
                         1.8, 0.35, 0.35, mat_idx=2)

        # Main Route Panel on opposite side (cyan glow = mat 1)
        mn_x = -side * 3.8
        add_oriented_box(bm, uv, pos + R * mn_x + N * 8.2, R, N, T, 4.8, 1.45, 0.25, mat_idx=1)

    return finish_mesh_object("ForkSignposts", bm, [mats["metal"], mats["guide_light"], mats["shortcut_glow"]], col, smooth=False)

# =====================================================================
# 7. VineTrunksAndRoots + MegastructureRing + RingCenterCore + StartGantry
# =====================================================================
def build_vine_trunks(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    hw = TRACK_WIDTH * 0.5

    # 6 organic twisting woody vine trunks running along the giant ring
    trunk_specs = [
        (-hw - 2.6, -1.6, 1.05, 3.0, 0.0),
        ( hw + 2.6, -1.6, 1.05, 3.0, 1.2),
        (-hw - 4.4, -3.2, 1.35, 2.0, 2.4),
        ( hw + 4.4, -3.2, 1.35, 2.0, 3.8),
        (-hw - 1.5, -2.5, 0.78, 5.0, 0.7),
        ( hw + 1.5, -2.5, 0.78, 5.0, 4.5),
    ]
    sides = 7
    for lat0, n0, rad0, freq, phase in trunk_specs:
        rings_u = []
        uv_vs = []
        dist = 0.0
        prev_c = None
        for i in range(SAMPLE_COUNT):
            f = FRAMES[i]
            ang = (i / SAMPLE_COUNT) * math.pi * 2.0 * freq + phase
            lat = lat0 + math.sin(ang) * 1.45
            nv = n0 + math.cos(ang * 1.3) * 0.95
            c = f["pos"] + f["right"] * lat + f["normal"] * nv
            if prev_c is not None:
                dist += (c - prev_c).length
            prev_c = c
            uv_vs.append(dist / 6.0)
            rad = rad0 * (0.88 + 0.16 * math.sin(ang * 2.7))
            ring = []
            for k in range(sides):
                a = (k / sides) * math.pi * 2.0 + ang * 0.5
                ring.append(c + f["right"] * (rad * math.cos(a)) + f["normal"] * (rad * math.sin(a)))
            rings_u.append(ring)
        uv_vs.append(dist / 6.0 + 1.0)
        add_loft(bm, uv, rings_u, [k / sides for k in range(sides + 1)], uv_vs, 0, closed_ring=True, closed_profile=True)

    # 28 arched wooden vine root ribs cradling the road underside (skip near loops/forks)
    for k in range(28):
        t = k / 28.0
        f = FRAMES[int(t * SAMPLE_COUNT) % SAMPLE_COUNT]
        pts = [
            f["pos"] - f["right"] * (hw + 2.8) - f["normal"] * 0.8,
            f["pos"] - f["right"] * (hw * 0.5) - f["normal"] * 3.4,
            f["pos"] + f["right"] * (hw * 0.5) - f["normal"] * 3.4,
            f["pos"] + f["right"] * (hw + 2.8) - f["normal"] * 0.8,
        ]
        for j in range(3):
            add_tube_segment(bm, uv, pts[j], pts[j + 1], 0.62, 0.58, 6, f["tangent"], mat_idx=0, uv_v0=j, uv_v1=j+1)

    return finish_mesh_object("VineTrunksAndRoots", bm, [mats["bark"]], col, smooth=True)

def build_megastructure_ring(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    ring_r = 178.0
    segs = 96
    for z_off in (-34.0, 34.0):
        rings_u = []
        for i in range(segs):
            a = (i / segs) * math.pi * 2.0
            rad_dir = Vector((math.cos(a), math.sin(a), 0.0))
            z_dir = Vector((0.0, 0.0, 1.0))
            c = rad_dir * ring_r + z_dir * z_off
            rings_u.append([
                c - rad_dir * 1.8 - z_dir * 1.6,
                c + rad_dir * 1.8 - z_dir * 1.6,
                c + rad_dir * 1.8 + z_dir * 1.6,
                c - rad_dir * 1.8 + z_dir * 1.6,
            ])
        add_loft(bm, uv, rings_u, [0, 0.25, 0.5, 0.75, 1.0], [i * 1.5 for i in range(segs + 1)], 0, closed_ring=True, closed_profile=True)

    for i in range(48):
        a = (i / 48.0) * math.pi * 2.0
        a_next = ((i + 1) / 48.0) * math.pi * 2.0
        rad_dir = Vector((math.cos(a), math.sin(a), 0.0))
        tan_dir = Vector((-math.sin(a), math.cos(a), 0.0))
        z_dir = Vector((0.0, 0.0, 1.0))
        add_oriented_box(bm, uv, rad_dir * (ring_r + 1.2), rad_dir, tan_dir, z_dir, 2.4, 1.8, 70.0, mat_idx=0)
        p0 = rad_dir * ring_r + z_dir * (-33.0 if i % 2 == 0 else 33.0)
        rad_next = Vector((math.cos(a_next), math.sin(a_next), 0.0))
        p1 = rad_next * ring_r + z_dir * (33.0 if i % 2 == 0 else -33.0)
        add_tube_segment(bm, uv, p0, p1, 0.65, 0.65, 6, rad_dir, mat_idx=0, uv_v0=0.0, uv_v1=6.0)

    for i in range(32):
        f = FRAMES[int(i * SAMPLE_COUNT / 32)]
        rad_dir = f["gravity"]
        road_anchor = f["pos"] - f["normal"] * 1.5
        ring_anchor = Vector((rad_dir.x * ring_r, rad_dir.y * ring_r, max(-34.0, min(34.0, f["pos"].z))))
        add_tube_segment(bm, uv, road_anchor, ring_anchor, 1.15, 1.65, 6, f["tangent"], mat_idx=0, uv_v0=0.0, uv_v1=4.0, cap=True)

    return finish_mesh_object("MegastructureRing", bm, [mats["metal"]], col, smooth=False)

def build_center_core(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    ret = bmesh.ops.create_icosphere(bm, subdivisions=3, radius=8.5)
    for v in ret["verts"]:
        for f in v.link_faces:
            f.material_index = 1
            for loop in f.loops:
                p = loop.vert.co.normalized()
                loop[uv].uv = (math.atan2(p.y, p.x) / (2 * math.pi) + 0.5, p.z * 0.5 + 0.5)

    for rad, thick, ax1, ax2 in [
        (16.0, 1.1, (1, 0, 0), (0, 1, 0)),
        (22.0, 1.0, (0.866, 0.5, 0), (0, 0, 1)),
        (28.0, 0.9, (0.5, -0.866, 0), (0.3, 0.3, 0.905)),
    ]:
        u1 = Vector(ax1).normalized()
        u2 = (Vector(ax2) - u1 * Vector(ax2).dot(u1)).normalized()
        u3 = u_cross(u1, u2).normalized()
        segs = 36
        for i in range(segs):
            a0 = (i / segs) * math.pi * 2.0
            a1 = ((i + 1) / segs) * math.pi * 2.0
            add_tube_segment(bm, uv, (u1*math.cos(a0)+u2*math.sin(a0))*rad,
                             (u1*math.cos(a1)+u2*math.sin(a1))*rad, thick, thick, 6, u3, mat_idx=0)
        for k in range(6):
            a = (k / 6.0) * math.pi * 2.0
            d = u1 * math.cos(a) + u2 * math.sin(a)
            add_tube_segment(bm, uv, d * 8.0, d * rad, 0.55, 0.45, 6, u3, mat_idx=0)

    return finish_mesh_object("RingCenterCore", bm, [mats["metal"], mats["core_glow"]], col, smooth=True)

def build_start_gantry(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    f = FRAMES[0]
    hw = TRACK_WIDTH * 0.5
    pos, R, N, T = f["pos"], f["right"], f["normal"], f["tangent"]
    for side in (-1, 1):
        bx = side * (hw + 1.35)
        for z_leg in (-0.85, 0.85):
            add_oriented_box(bm, uv, pos + R * bx + N * 6.0 + T * z_leg, R, N, T, 0.85, 12.6, 0.85, mat_idx=0)
        for h_b in (2.2, 5.5, 8.8, 11.4):
            add_oriented_box(bm, uv, pos + R * bx + N * h_b, R, N, T, 0.95, 0.55, 2.2, mat_idx=0)
    add_oriented_box(bm, uv, pos + N * 11.6, R, N, T, TRACK_WIDTH + 3.8, 1.45, 2.1, mat_idx=0)
    add_oriented_box(bm, uv, pos + N * 10.6 - T * 0.9, R, N, T, TRACK_WIDTH + 1.2, 0.95, 0.25, mat_idx=1)
    add_oriented_box(bm, uv, pos + N * 10.6 + T * 0.9, R, N, T, TRACK_WIDTH + 1.2, 0.95, 0.25, mat_idx=1)
    return finish_mesh_object("StartGantry", bm, [mats["metal"], mats["core_glow"]], col, smooth=False)

def build_boost_pads(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    # Main-track boost pads
    for t_val, lat in MAIN_BOOST_PADS:
        f = eval_frame(t_val)
        c = f["pos"] + f["right"] * lat + f["normal"] * 0.06
        add_oriented_box(bm, uv, c, f["right"], f["normal"], f["tangent"], 4.4, 0.10, 9.2, mat_idx=0)
        add_oriented_box(bm, uv, c - f["normal"] * 0.02, f["right"], f["normal"], f["tangent"], 4.8, 0.08, 9.6, mat_idx=1)
    # Shortcut mid-bridge boost pads (s = 0.45)
    for fk in FORKS:
        f = eval_shortcut_frame(fk, 0.45)
        c = f["pos"] + f["normal"] * 0.08
        add_oriented_box(bm, uv, c, f["right"], f["normal"], f["tangent"], 4.2, 0.10, 8.8, mat_idx=0)
        add_oriented_box(bm, uv, c - f["normal"] * 0.02, f["right"], f["normal"], f["tangent"], 4.6, 0.08, 9.2, mat_idx=1)
    return finish_mesh_object("BoostPads", bm, [mats["boost_pad"], mats["metal"]], col, smooth=False)

def build_orbital_starfield(col, mats):
    """Blender-authored distant starfield cluster so 100% of scene 3D models come from Blender!"""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    rng = random.Random(2026)
    for _ in range(180):
        ang1 = rng.uniform(0.0, math.pi * 2.0)
        ang2 = rng.uniform(-0.85, 0.85)
        dist = rng.uniform(340.0, 560.0)
        p = Vector((
            dist * math.cos(ang1) * math.cos(ang2),
            dist * math.sin(ang1) * math.cos(ang2),
            dist * math.sin(ang2),
        ))
        sz = rng.uniform(0.75, 2.15)
        ret = bmesh.ops.create_icosphere(bm, subdivisions=1, radius=sz, matrix=Matrix.Translation(u2b(p)))
        for v in ret["verts"]:
            for f in v.link_faces:
                f.material_index = 0
                for loop in f.loops:
                    loop[uv].uv = (0.5, 0.5)
    return finish_mesh_object("OrbitalStarfield", bm, [mats["core_glow"]], col, smooth=False)

# =====================================================================
# 8. COMPLETELY REDESIGNED SLEEK HIGH-DETAIL HYPERCAR (HoverRacer.fbx)
#    Subdivision Surface (level 2) + crisp edge creases + smooth shading!
# =====================================================================
def build_sleek_hypercar(col, mats):
    """
    Sculpt a razor-sharp, aggressive Lamborghini Vision GT / Wipeout anti-gravity hypercar
    in Unity local space (+Z forward, +Y up, +X right), converted via u2b().
    Uses clean quad-topology lofting + crisp automotive creases + Bevel/Subsurf (no N-gon pinch!).
    Materials:
      0: BodyPaint     (metallic clearcoat automotive paint)
      1: CarbonTrim    (dark woven carbon fiber splitter, air dams, louvers, diffuser, pylons)
      2: CanopyGlass   (dark obsidian mirror-tinted angular fighter canopy)
      3: HeadlightLED  (razor-thin flush glowing white-cyan V-DRL blades)
      4: ThrusterGlow  (recessed twin plasma turbine cores + full-width rear LED taillight)
    """
    mat_list = [
        mats["racer_body"],
        mats["racer_carbon"],
        mats["racer_canopy"],
        mats["racer_headlight"],
        mats["racer_thruster"],
    ]

    def make_loft_part(name, rings_u, mat_idx=0, subsurf_level=1, crease_edge_indices=None, smooth=True, cap_mat0=None, cap_mat1=None):
        """Clean quad loft with zero N-gon pinching (collapses ends cleanly to 2-ring quad cap)."""
        bm = bmesh.new()
        uv = bm.loops.layers.uv.new("UVMap")
        crease_layer = bm.edges.layers.float.new("crease_edge")
        n_rings = len(rings_u)
        n_pts = len(rings_u[0])
        v_rings = [[bm.verts.new(u2b(p)) for p in r] for r in rings_u]

        for i in range(n_rings - 1):
            for j in range(n_pts):
                jn = (j + 1) % n_pts
                try:
                    f = bm.faces.new((v_rings[i][j], v_rings[i + 1][j], v_rings[i + 1][jn], v_rings[i][jn]))
                    f.material_index = mat_idx
                    u0, u1 = j / n_pts, (j + 1) / n_pts
                    v0, v1 = i / max(1, n_rings - 1), (i + 1) / max(1, n_rings - 1)
                    for loop, uvv in zip(f.loops, [(u0, v0), (u0, v1), (u1, v1), (u1, v0)]):
                        loop[uv].uv = uvv
                except ValueError:
                    pass

        # Clean quad/fan end caps with center vertex (zero N-gon subsurf pinch!)
        for end_idx, rev in ((0, True), (n_rings - 1, False)):
            ring = v_rings[end_idx]
            center_co = sum((v.co for v in ring), Vector((0, 0, 0))) / len(ring)
            vc = bm.verts.new(center_co)
            for j in range(n_pts):
                jn = (j + 1) % n_pts
                tri = (ring[jn], ring[j], vc) if rev else (ring[j], ring[jn], vc)
                try:
                    f = bm.faces.new(tri)
                    c_mat = (cap_mat0 if end_idx == 0 else cap_mat1)
                    f.material_index = mat_idx if c_mat is None else c_mat
                    for l in f.loops:
                        l[uv].uv = (0.5, 0.0 if end_idx == 0 else 1.0)
                except ValueError:
                    pass

        # Apply crisp longitudinal character-line creases (e.g. fender shoulders & lower rockers!)
        if crease_edge_indices:
            for i in range(n_rings - 1):
                for j_idx, c_val in crease_edge_indices.items():
                    v0 = v_rings[i][j_idx]
                    v1 = v_rings[i + 1][j_idx]
                    for e in v0.link_edges:
                        if e.other_vert(v0) == v1:
                            e[crease_layer] = c_val
            # Also crease end boundary rings so front/rear transoms stay razor-sharp!
            for end_idx in (0, n_rings - 1):
                rv = set(v_rings[end_idx])
                for e in bm.edges:
                    if e.verts[0] in rv and e.verts[1] in rv:
                        e[crease_layer] = 0.85

        obj = finish_mesh_object(name, bm, mat_list, col, smooth=smooth)
        if subsurf_level > 0:
            mod = obj.modifiers.new("Subsurf", "SUBSURF")
            mod.levels = subsurf_level
            mod.render_levels = subsurf_level
            bpy.context.view_layer.objects.active = obj
            bpy.ops.object.modifier_apply(modifier="Subsurf")
        return obj

    def add_quad_prism(bm, uv, ring0, ring1, mat_idx):
        """Add a crisp custom-shaped 4-sided (or N-sided) aerodynamic panel between two Unity-space rings."""
        v0 = [bm.verts.new(u2b(p)) for p in ring0]
        v1 = [bm.verts.new(u2b(p)) for p in ring1]
        n = len(ring0)
        for j in range(n):
            jn = (j + 1) % n
            try:
                f = bm.faces.new((v0[j], v1[j], v1[jn], v0[jn]))
                f.material_index = mat_idx
                for l, uvv in zip(f.loops, [(0, 0), (0, 1), (1, 1), (1, 0)]):
                    l[uv].uv = uvv
            except ValueError:
                pass
        for ring, rev in ((v0, True), (v1, False)):
            try:
                f = bm.faces.new(list(reversed(ring)) if rev else ring)
                f.material_index = mat_idx
                for l in f.loops: l[uv].uv = (0.5, 0.5)
            except ValueError:
                pass

    parts = []

    # --- 1. SHARP WEDGE CENTRAL HYPERCAR CHASSIS (low, wide, angular sculpted hood & fastback) ---
    # 10-point symmetric cross-section:
    # 0: bottom-center, 1: R-rocker, 2: R-mid-flank, 3: R-shoulder(CREASE), 4: R-hood-ridge(CREASE),
    # 5: top-center, 6: L-hood-ridge(CREASE), 7: L-shoulder(CREASE), 8: L-mid-flank, 9: L-rocker
    chassis_stations = [
        # z,     w_rock, w_mid, w_shld, w_hd,  y_bot, y_mid, y_shld, y_hd,  y_ctr
        (-2.22,  0.66,   0.78,  0.70,   0.38,  0.22,  0.40,  0.66,   0.70,  0.68),  # rear transom
        (-1.65,  0.78,   0.92,  0.84,   0.46,  0.16,  0.42,  0.74,   0.79,  0.76),  # wide rear haunch
        (-0.90,  0.74,   0.86,  0.76,   0.46,  0.14,  0.38,  0.70,   0.76,  0.74),  # mid engine deck
        (-0.15,  0.66,   0.74,  0.66,   0.44,  0.14,  0.36,  0.64,   0.68,  0.66),  # tight coke-bottle waist
        ( 0.65,  0.72,   0.80,  0.72,   0.42,  0.14,  0.35,  0.60,   0.62,  0.56),  # front fender climb (concave hood!)
        ( 1.38,  0.72,   0.82,  0.72,   0.36,  0.14,  0.32,  0.50,   0.46,  0.40),  # aggressive front brow
        ( 1.98,  0.56,   0.62,  0.52,   0.26,  0.15,  0.24,  0.34,   0.31,  0.27),  # sharp wedge nose
        ( 2.32,  0.34,   0.36,  0.28,   0.14,  0.16,  0.20,  0.24,   0.23,  0.21),  # nose lip
        ( 2.44,  0.18,   0.20,  0.14,   0.07,  0.17,  0.19,  0.20,   0.20,  0.19),  # sleek tapered nose tip
    ]
    ch_rings = []
    for z, wr, wm, ws, wh, yb, ym, ys, yh, yc in chassis_stations:
        ch_rings.append([
            Vector(( 0.0, yb - 0.02, z)),
            Vector((  wr, yb,        z)),
            Vector((  wm, ym,        z)),
            Vector((  ws, ys,        z)),
            Vector((  wh, yh,        z)),
            Vector(( 0.0, yc,        z)),
            Vector(( -wh, yh,        z)),
            Vector(( -ws, ys,        z)),
            Vector(( -wm, ym,        z)),
            Vector(( -wr, yb,        z)),
        ])
    parts.append(make_loft_part(
        "Racer_Chassis", ch_rings, mat_idx=0, subsurf_level=2,
        crease_edge_indices={1: 0.85, 3: 0.90, 4: 0.65, 6: 0.65, 7: 0.90, 9: 0.85}
    ))

    # --- 2. MUSCULAR SCULPTED FRONT & REAR HOVER-FENDER ARCHES (Lamborghini-style crisp fenders) ---
    for side in (-1.0, 1.0):
        # Front sculpted hover-fender blade (Z: +0.55 .. +2.15)
        f_fender = [
            # z,     x_in, x_out, y_bot, y_top
            ( 0.55, 0.72, 0.98,  0.15,  0.48),
            ( 0.98, 0.74, 1.12,  0.15,  0.60),  # crisp front fender peak
            ( 1.52, 0.70, 1.08,  0.16,  0.54),
            ( 1.96, 0.54, 0.90,  0.16,  0.38),
            ( 2.16, 0.36, 0.68,  0.16,  0.27),  # front blade taper
            ( 2.30, 0.42, 0.54,  0.17,  0.21),  # sleek closed aero tip
        ]
        # Rear wide muscular hover-haunch (Z: -2.18 .. -0.35)
        r_fender = [
            (-2.18, 0.68, 1.02,  0.20,  0.62),
            (-1.68, 0.76, 1.18,  0.16,  0.74),  # super-wide muscular rear haunch!
            (-1.05, 0.74, 1.16,  0.15,  0.72),
            (-0.42, 0.66, 0.96,  0.15,  0.52),  # intake flare behind cockpit
        ]
        for tag, stations in (("FrontFender", f_fender), ("RearHaunch", r_fender)):
            rings = []
            for z, xi, xo, yb, yt in stations:
                ym = yb + (yt - yb) * 0.45
                pts = [
                    Vector((side * xi,             yb, z)),
                    Vector((side * (xo - 0.04),    yb, z)),
                    Vector((side * xo,             ym, z)),
                    Vector((side * (xo - 0.05),    yt, z)),
                    Vector((side * (xi + 0.06),    yt + 0.03, z)),
                    Vector((side * xi,             ym, z)),
                ]
                if side < 0:
                    pts = list(reversed(pts))
                rings.append(pts)
            parts.append(make_loft_part(
                f"Racer_{tag}_{'L' if side < 0 else 'R'}", rings, mat_idx=0, subsurf_level=2,
                crease_edge_indices={1: 0.85, 3: 0.92, 4: 0.80},
                cap_mat0=1 if tag == "RearHaunch" else None,
                cap_mat1=1 if tag == "RearHaunch" else None
            ))

    # --- 3. ANGULAR FIGHTER-JET OBSIDIAN GLASS CANOPY (CanopyGlass = mat 2) ---
    canopy_stations = [
        # z,     wb,   wt,    yb,    yt
        (-1.15, 0.16, 0.08,  0.72,  0.79),
        (-0.52, 0.44, 0.24,  0.66,  0.98),
        ( 0.08, 0.54, 0.30,  0.62,  1.04),  # low sleek fighter apex!
        ( 0.68, 0.50, 0.28,  0.56,  0.88),  # sharply raked windshield
        ( 1.24, 0.34, 0.18,  0.46,  0.56),  # flush forward cowl
    ]
    c_rings = []
    for z, wb, wt, yb, yt in canopy_stations:
        c_rings.append([
            Vector(( 0.0, yb, z)),
            Vector((  wb, yb + 0.02, z)),
            Vector((  wt, yt - 0.02, z)),
            Vector(( 0.0, yt, z)),
            Vector(( -wt, yt - 0.02, z)),
            Vector(( -wb, yb + 0.02, z)),
        ])
    parts.append(make_loft_part(
        "Racer_Canopy", c_rings, mat_idx=2, subsurf_level=2,
        crease_edge_indices={1: 0.75, 2: 0.55, 4: 0.55, 5: 0.75}
    ))

    # --- 4. CRISP CARBON & AERO HARDWARE (Zero blobby boxes — custom angled aero prisms!) ---
    bm_aero = bmesh.new()
    uv_aero = bm_aero.loops.layers.uv.new("UVMap")
    ax_x, ax_y, ax_z = Vector((1, 0, 0)), Vector((0, 1, 0)), Vector((0, 0, 1))

    # A. Razor-sharp Carbon Front Splitter (swept V-profile)
    for s in (-1.0, 1.0):
        add_quad_prism(
            bm_aero, uv_aero,
            [Vector((0.0, 0.10, 2.48)), Vector((0.0, 0.14, 2.44)), Vector((0.0, 0.14, 1.75)), Vector((0.0, 0.10, 1.75))],
            [Vector((s*1.02, 0.10, 2.02)), Vector((s*1.02, 0.14, 2.00)), Vector((s*1.06, 0.14, 1.50)), Vector((s*1.06, 0.10, 1.50))],
            mat_idx=1
        )
        # Angled front dive-plane endplate canard
        add_quad_prism(
            bm_aero, uv_aero,
            [Vector((s*1.02, 0.10, 2.02)), Vector((s*1.02, 0.28, 1.88)), Vector((s*1.06, 0.26, 1.50)), Vector((s*1.06, 0.10, 1.50))],
            [Vector((s*1.06, 0.10, 2.02)), Vector((s*1.06, 0.28, 1.88)), Vector((s*1.10, 0.26, 1.50)), Vector((s*1.10, 0.10, 1.50))],
            mat_idx=1
        )
        # Sculpted Carbon Side Skirt + Deep Side Air Intake Duct (between front & rear fenders)
        add_quad_prism(
            bm_aero, uv_aero,
            [Vector((s*0.72, 0.11, 0.65)), Vector((s*0.72, 0.15, 0.65)), Vector((s*0.76, 0.15, -1.65)), Vector((s*0.76, 0.11, -1.65))],
            [Vector((s*1.06, 0.11, 0.55)), Vector((s*1.06, 0.15, 0.55)), Vector((s*1.14, 0.15, -1.60)), Vector((s*1.14, 0.11, -1.60))],
            mat_idx=1
        )
        # Recessed dark carbon side intake scoop mouth
        add_quad_prism(
            bm_aero, uv_aero,
            [Vector((s*0.72, 0.18, -0.45)), Vector((s*0.72, 0.50, -0.45)), Vector((s*0.76, 0.56, -0.92)), Vector((s*0.76, 0.18, -0.92))],
            [Vector((s*0.95, 0.18, -0.48)), Vector((s*0.95, 0.50, -0.48)), Vector((s*1.04, 0.56, -0.92)), Vector((s*1.04, 0.18, -0.92))],
            mat_idx=1
        )

    # B. Swept Multi-Element GT Rear Aero Wing + Swept Swan-Neck Pylons + Trapezoidal Endplates!
    # Main airfoil (curved & swept back slightly toward tips)
    wing_xs = [-1.14, -0.60, 0.0, 0.60, 1.14]
    for k in range(len(wing_xs) - 1):
        x0, x1 = wing_xs[k], wing_xs[k + 1]
        def wing_sec(x):
            z_le = -1.76 - abs(x) * 0.12
            z_te = -2.26 - abs(x) * 0.08
            y0 = 1.00 + (1.0 - (x / 1.2) ** 2) * 0.04
            return [
                Vector((x, y0,        z_le)),
                Vector((x, y0 + 0.05, z_le - 0.18)),
                Vector((x, y0 + 0.11, z_te)),
                Vector((x, y0 + 0.05, z_te)),
            ]
        add_quad_prism(bm_aero, uv_aero, wing_sec(x0), wing_sec(x1), mat_idx=0)

    # Swept swan-neck pylons + aggressive trapezoidal carbon wing endplates
    for s in (-1.0, 1.0):
        # Swept-back swan-neck pylon
        add_quad_prism(
            bm_aero, uv_aero,
            [Vector((s*0.34, 0.72, -1.62)), Vector((s*0.34, 0.72, -1.96)), Vector((s*0.38, 1.04, -2.08)), Vector((s*0.38, 1.04, -1.80))],
            [Vector((s*0.39, 0.72, -1.62)), Vector((s*0.39, 0.72, -1.96)), Vector((s*0.43, 1.04, -2.08)), Vector((s*0.43, 1.04, -1.80))],
            mat_idx=1
        )
        # Sleek swept trapezoidal endplate
        add_quad_prism(
            bm_aero, uv_aero,
            [Vector((s*1.14, 0.84, -1.84)), Vector((s*1.14, 1.18, -1.92)), Vector((s*1.14, 1.20, -2.38)), Vector((s*1.14, 0.90, -2.34))],
            [Vector((s*1.18, 0.84, -1.84)), Vector((s*1.18, 1.18, -1.92)), Vector((s*1.18, 1.20, -2.38)), Vector((s*1.18, 0.90, -2.34))],
            mat_idx=1
        )

    # C. Crisp Swept Central Shark-Fin Spine (rear engine cover)
    add_quad_prism(
        bm_aero, uv_aero,
        [Vector((-0.025, 0.74, -0.95)), Vector((-0.025, 0.70, -2.14)), Vector((-0.012, 0.96, -2.10)), Vector((-0.012, 0.92, -1.15))],
        [Vector(( 0.025, 0.74, -0.95)), Vector(( 0.025, 0.70, -2.14)), Vector(( 0.012, 0.96, -2.10)), Vector(( 0.012, 0.92, -1.15))],
        mat_idx=1
    )

    # D. Rear Carbon Engine Deck Louvers (4 crisp horizontal slats behind canopy)
    for k in range(4):
        zl = -1.15 - k * 0.22
        add_oriented_box(bm_aero, uv_aero, Vector((0.0, 0.75 - k * 0.015, zl)), ax_x, ax_y, ax_z, 0.72 - k * 0.04, 0.035, 0.11, mat_idx=1)

    # E. Sculpted 5-Fin Rear Carbon Diffuser
    add_oriented_box(bm_aero, uv_aero, Vector((0.0, 0.17, -2.12)), ax_x, ax_y, ax_z, 1.62, 0.14, 0.36, mat_idx=1)
    for fx in (-0.64, -0.32, 0.0, 0.32, 0.64):
        add_oriented_box(bm_aero, uv_aero, Vector((fx, 0.18, -2.22)), ax_x, ax_y, ax_z, 0.04, 0.22, 0.34, mat_idx=1)

    # F. FLUSH RAZOR-THIN V-SHAPED LED DRL HEADLIGHT BLADES (embedded cleanly along front fender brow!)
    for s in (-1.0, 1.0):
        # Outer brow LED strip lying flush on the front fender slope (Z: 1.55 -> 2.12)
        add_quad_prism(
            bm_aero, uv_aero,
            [Vector((s*0.48, 0.32, 2.10)), Vector((s*0.48, 0.36, 2.08)), Vector((s*0.84, 0.58, 1.54)), Vector((s*0.84, 0.54, 1.56))],
            [Vector((s*0.60, 0.31, 2.08)), Vector((s*0.60, 0.35, 2.06)), Vector((s*0.96, 0.57, 1.52)), Vector((s*0.96, 0.53, 1.54))],
            mat_idx=3
        )

    # G. FULL-WIDTH SLEEK GLOWING REAR LED TAILLIGHT BLADE (flush across rear transom!)
    add_oriented_box(bm_aero, uv_aero, Vector((0.0, 0.60, -2.24)), ax_x, ax_y, ax_z, 1.48, 0.055, 0.05, mat_idx=4)

    # H. TWIN RECESSED CIRCULAR AFTERBURNER JET TURBINE NOZZLES + GLOWING PLASMA CORES!
    for s in (-1.0, 1.0):
        # Outer metallic/carbon turbine shroud
        add_tube_segment(bm_aero, uv_aero, Vector((s*0.38, 0.39, -1.96)), Vector((s*0.38, 0.39, -2.30)),
                         0.22, 0.19, 20, ax_y, mat_idx=1, cap=False)
        # Bright glowing inner plasma core ring
        add_tube_segment(bm_aero, uv_aero, Vector((s*0.38, 0.39, -2.02)), Vector((s*0.38, 0.39, -2.27)),
                         0.15, 0.14, 18, ax_y, mat_idx=4, cap=True)

    parts.append(finish_mesh_object("Racer_AeroDetails", bm_aero, mat_list, col, smooth=False))

    # Join all sculpted parts into one clean HoverRacer mesh
    bpy.ops.object.select_all(action="DESELECT")
    for p in parts:
        p.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    racer_obj = bpy.context.view_layer.objects.active
    racer_obj.name = "HoverRacer"
    racer_obj.data.update()
    return racer_obj

def render_racer_studio_preview(racer_obj):
    # Hide environment collection temporarily
    for c in bpy.data.collections:
        if c.name != "RacerCol":
            c.hide_render = True
            c.hide_viewport = True

    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE_NEXT" if "BLENDER_EEVEE_NEXT" in [e.identifier for e in scene.render.bl_rna.properties["engine"].enum_items] else "CYCLES"
    scene.render.resolution_x = 1280
    scene.render.resolution_y = 720
    scene.render.filepath = RACER_CHECK_PNG

    # Dark studio world
    world = bpy.data.worlds.new("StudioWorld")
    world.use_nodes = True
    bg = world.node_tree.nodes.get("Background")
    if bg:
        bg.inputs["Color"].default_value = (0.04, 0.06, 0.09, 1.0)
        bg.inputs["Strength"].default_value = 0.8
    scene.world = world

    # Key, rim, and fill lights
    for name, loc, energy, color in [
        ("KeyLight", u2b(Vector((4.5, 5.0, 4.5))), 600.0, (1.0, 0.96, 0.92)),
        ("RimLight", u2b(Vector((-4.5, 3.2, -4.5))), 450.0, (0.45, 0.85, 1.0)),
        ("FillLight", u2b(Vector((-3.5, 2.5, 3.5))), 220.0, (0.8, 0.9, 1.0)),
    ]:
        ldata = bpy.data.lights.new(name, type="AREA")
        ldata.energy = energy
        ldata.size = 3.0
        ldata.color = color
        lobj = bpy.data.objects.new(name, ldata)
        lobj.location = loc
        direction = Vector((0, 0, 0.45)) - lobj.location
        lobj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
        scene.collection.objects.link(lobj)

    # 3/4 Hero Camera
    cdata = bpy.data.cameras.new("HeroCam")
    cdata.lens = 48.0
    cobj = bpy.data.objects.new("HeroCam", cdata)
    cobj.location = u2b(Vector((4.3, 1.95, 4.5)))
    direction = u2b(Vector((0.0, 0.45, 0.1))) - cobj.location
    cobj.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    scene.collection.objects.link(cobj)
    scene.camera = cobj

    try:
        bpy.ops.render.render(write_still=True)
        print(f"Rendered studio check to {RACER_CHECK_PNG}")
    except Exception as ex:
        print(f"Studio render skipped ({ex}); will verify in Unity.")

    # Unhide env collection before saving .blend
    for c in bpy.data.collections:
        c.hide_render = False
        c.hide_viewport = False

# =====================================================================
# Main
# =====================================================================
def main():
    clear_scene()
    env_col = bpy.data.collections.new("VineRingEnvironment")
    racer_col = bpy.data.collections.new("RacerCol")
    bpy.context.scene.collection.children.link(env_col)
    bpy.context.scene.collection.children.link(racer_col)

    mats = {
        "road": make_pbr_mat("RoadDeckMat", "Road_Albedo.png", "Road_Normal.png", metallic=0.18, roughness=0.58,
                             emission_png="Road_Emission.png", emission_strength=1.2),
        "bark": make_pbr_mat("VineBarkMat", "Bark_Albedo.png", "Bark_Normal.png", metallic=0.05, roughness=0.82),
        "metal": make_pbr_mat("MetalTrussMat", "Metal_Albedo.png", "Metal_Normal.png", metallic=0.82, roughness=0.34),
        "boost_pad": make_pbr_mat("BoostPadMat", "BoostPad_Albedo.png", "BoostPad_Normal.png", metallic=0.45, roughness=0.25,
                                  emission_png="BoostPad_Emission.png", emission_strength=3.0),
        "jump_ramp": make_pbr_mat("JumpRampMat", "JumpRamp_Albedo.png", "JumpRamp_Normal.png", metallic=0.65, roughness=0.32,
                                  emission_png="JumpRamp_Emission.png", emission_strength=2.6),
        "guide_light": make_pbr_mat("GuideLightMat", base_color=(0.18, 0.92, 1.0, 1.0), metallic=0.2, roughness=0.2,
                                    emission_color=(0.18, 0.92, 1.0, 1.0), emission_strength=3.2),
        "shortcut_glow": make_pbr_mat("ShortcutGlowMat", base_color=(0.25, 1.0, 0.58, 1.0), metallic=0.2, roughness=0.2,
                                      emission_color=(0.25, 1.0, 0.58, 1.0), emission_strength=3.5),
        "core_glow": make_pbr_mat("CoreGlowMat", base_color=(1.0, 0.80, 0.30, 1.0), metallic=0.1, roughness=0.15,
                                  emission_color=(1.0, 0.80, 0.30, 1.0), emission_strength=4.0),
        # Hypercar materials
        "racer_body": make_pbr_mat("BodyPaint", "Racer_Albedo.png", "Racer_Normal.png",
                                   base_color=(0.12, 0.72, 0.98, 1.0), metallic=0.72, roughness=0.16, clearcoat=1.0),
        "racer_carbon": make_pbr_mat("CarbonTrim", None, "Carbon_Normal.png",
                                     base_color=(0.04, 0.045, 0.055, 1.0), metallic=0.35, roughness=0.28),
        "racer_canopy": make_pbr_mat("CanopyGlass", base_color=(0.03, 0.06, 0.11, 1.0), metallic=0.35, roughness=0.05, clearcoat=1.0),
        "racer_headlight": make_pbr_mat("HeadlightLED", base_color=(0.90, 0.98, 1.0, 1.0), metallic=0.1, roughness=0.1,
                                        emission_color=(0.85, 0.96, 1.0, 1.0), emission_strength=5.0),
        "racer_thruster": make_pbr_mat("ThrusterGlow", base_color=(1.0, 0.28, 0.10, 1.0), metallic=0.1, roughness=0.1,
                                       emission_color=(1.0, 0.35, 0.12, 1.0), emission_strength=4.8),
    }

    print("Building unified Blender environment...")
    build_road_deck(env_col, mats)
    build_guardrails(env_col, mats)
    build_roller_coaster_loops(env_col, mats)
    build_shortcut_bridges(env_col, mats)
    build_jump_ramps(env_col, mats)
    build_fork_signposts(env_col, mats)
    build_vine_trunks(env_col, mats)
    build_megastructure_ring(env_col, mats)
    build_center_core(env_col, mats)
    build_start_gantry(env_col, mats)
    build_boost_pads(env_col, mats)
    build_orbital_starfield(env_col, mats)

    print("Sculpting redesigned sleek hypercar HoverRacer...")
    racer_obj = build_sleek_hypercar(racer_col, mats)
    print(f"HoverRacer mesh: {len(racer_obj.data.vertices)} verts, {len(racer_obj.data.polygons)} polys")

    # Export VineRingEnvironment.fbx (only env_col objects)
    bpy.ops.object.select_all(action="DESELECT")
    for obj in env_col.objects:
        obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=ENV_FBX,
        use_selection=True,
        axis_forward="-Z",
        axis_up="Y",
        use_space_transform=True,
        apply_unit_scale=True,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        path_mode="AUTO",
    )
    print(f"Exported {ENV_FBX} ({os.path.getsize(ENV_FBX) // 1024} KB)")

    # Export HoverRacer.fbx (only racer_obj)
    bpy.ops.object.select_all(action="DESELECT")
    racer_obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=RACER_FBX,
        use_selection=True,
        axis_forward="-Z",
        axis_up="Y",
        use_space_transform=True,
        apply_unit_scale=True,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        path_mode="AUTO",
    )
    print(f"Exported {RACER_FBX} ({os.path.getsize(RACER_FBX) // 1024} KB)")

    # Save master .blend
    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT)
    print(f"Saved {BLEND_OUT}")

    # Studio preview check of the redesigned hypercar
    render_racer_studio_preview(racer_obj)

if __name__ == "__main__":
    main()
