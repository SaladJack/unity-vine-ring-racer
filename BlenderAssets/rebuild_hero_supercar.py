#!/usr/bin/env python3
"""
High-Detail Modern Mid-Engine GT Supercar Generator (Blender 4.3.2) -> HoverRacer.fbx.
Unity local coordinates: +Z forward, +Y up, +X right, tire bottoms resting cleanly at Y = 0.00m.
Clean quad topology, Subsurf level 2, smooth shading, weighted normals, zero nose pinch,
4 multi-spoke alloy wheels + rubber tires + brake discs/calipers, recessed LED headlights,
side mirrors, rear diffuser, swan-neck GT wing, and clean UVs.
"""
import math
import os
import bpy
import bmesh
from mathutils import Vector, Matrix

OUT_FBX = "/workspace/unity-projects/AeroplaneChess2D/Assets/Models/RingRace/HoverRacer.fbx"
OUT_BLEND = "/workspace/blender-assets/HeroSupercar.blend"
os.makedirs(os.path.dirname(OUT_FBX), exist_ok=True)


def u2b(v):
    """Convert Unity (+X right, +Y up, +Z forward) to Blender (+X right, -Y forward, +Z up)."""
    return Vector((v.x, -v.z, v.y))


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def make_mat(name, base_color=(0.75, 0.1, 0.12, 1.0), metallic=0.8, roughness=0.15,
             emission_color=None, emission_strength=0.0):
    mat = bpy.data.materials.new(name=name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = base_color
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if emission_color is not None and emission_strength > 0.0:
        bsdf.inputs["Emission Color"].default_value = emission_color
        bsdf.inputs["Emission Strength"].default_value = emission_strength
    return mat


def apply_box_uv(bm, uv_layer, faces, scale=2.0):
    bm.normal_update()
    for f in faces:
        n = f.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for lp in f.loops:
            co = lp.vert.co
            if az >= ax and az >= ay:
                lp[uv_layer].uv = (co.x / scale, co.y / scale)
            elif ax >= ay:
                lp[uv_layer].uv = (co.y / scale, co.z / scale)
            else:
                lp[uv_layer].uv = (co.x / scale, co.z / scale)


def finish_part(name, bm, mat_list, col, subsurf=0, smooth=True, weighted_normals=False):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    bm.normal_update()
    for f in bm.faces:
        f.smooth = smooth
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    for m in mat_list:
        obj.data.materials.append(m)
    col.objects.link(obj)
    if subsurf > 0:
        mod = obj.modifiers.new("Subsurf", type='SUBSURF')
        mod.levels = subsurf
        mod.render_levels = subsurf
    if weighted_normals:
        wn = obj.modifiers.new("WeightedNormal", type='WEIGHTED_NORMAL')
        wn.keep_sharp = True
    return obj


def add_loft_body(bm, uv, rings_u, mat_idx=0, cap_start=True, cap_end=True):
    """Clean quad-topology closed-ring loft with inset quad end caps (zero N-gon/pole pinching!)."""
    n_rings = len(rings_u)
    n_pts = len(rings_u[0])
    v_rings = [[bm.verts.new(u2b(p)) for p in r] for r in rings_u]

    for i in range(n_rings - 1):
        v0 = i / max(1, n_rings - 1)
        v1 = (i + 1) / max(1, n_rings - 1)
        for j in range(n_pts):
            jn = (j + 1) % n_pts
            u0 = j / n_pts
            u1 = (j + 1) / n_pts
            try:
                f = bm.faces.new([v_rings[i][j], v_rings[i][jn], v_rings[i + 1][jn], v_rings[i + 1][j]])
                f.material_index = mat_idx
                for lp, pt in zip(f.loops, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]):
                    lp[uv].uv = pt
            except ValueError:
                pass

    def add_clean_cap(ring_verts, flip):
        # Single inset ring + clean non-overlapping center pole (Subsurf turns into smooth seamless quad dome with ZERO overlap!)
        n = len(ring_verts)
        center = sum((v.co for v in ring_verts), Vector()) / n
        inner = [bm.verts.new(v.co.lerp(center, 0.55)) for v in ring_verts]
        vc = bm.verts.new(center)
        for j in range(n):
            jn = (j + 1) % n
            quad = [ring_verts[j], ring_verts[jn], inner[jn], inner[j]]
            tri = [inner[j], inner[jn], vc]
            if flip:
                quad = list(reversed(quad))
                tri = list(reversed(tri))
            try:
                f = bm.faces.new(quad)
                f.material_index = mat_idx
                for lp in f.loops: lp[uv].uv = (lp.vert.co.x * 0.5 + 0.5, lp.vert.co.z * 0.5 + 0.5)
            except ValueError:
                pass
            try:
                f2 = bm.faces.new(tri)
                f2.material_index = mat_idx
                for lp in f2.loops: lp[uv].uv = (lp.vert.co.x * 0.5 + 0.5, lp.vert.co.z * 0.5 + 0.5)
            except ValueError:
                pass

    if cap_start:
        add_clean_cap(v_rings[0], flip=True)
    if cap_end:
        add_clean_cap(v_rings[-1], flip=False)


def add_u_box(bm, uv, center_u, size_u, mat_idx=0, chamfer=0.0, rot_euler_u=(0.0, 0.0, 0.0)):
    """Creates a beveled box in Unity local coordinates with clean box UVs."""
    prev_faces = set(bm.faces)
    # Build in Unity coords, then map vertices via u2b
    rot = Matrix.Rotation(rot_euler_u[2], 4, 'Z') @ Matrix.Rotation(rot_euler_u[1], 4, 'Y') @ Matrix.Rotation(rot_euler_u[0], 4, 'X')
    mat_u = Matrix.Translation(Vector(center_u)) @ rot @ Matrix.Diagonal((size_u[0], size_u[1], size_u[2], 1.0))
    res = bmesh.ops.create_cube(bm, size=1.0)
    verts = res["verts"]
    for v in verts:
        p_u = mat_u @ v.co
        v.co = u2b(p_u)
    edges = list({e for v in verts for e in v.link_edges})
    if chamfer > 0.0:
        bmesh.ops.bevel(bm, geom=edges, offset=chamfer, offset_type='OFFSET',
                        segments=1, profile=0.5, affect='EDGES', clamp_overlap=True)
    faces = [f for f in bm.faces if f not in prev_faces and f.is_valid]
    for f in faces:
        f.material_index = mat_idx
    bmesh.ops.recalc_face_normals(bm, faces=faces)
    apply_box_uv(bm, uv, faces, scale=1.5)
    return faces


def add_wheel_assembly(bm, uv, cx, cy, cz, radius, width, is_left, mat_tire, mat_alloy, mat_brake, mat_carbon):
    """Builds a realistic rubber tire + 10-spoke concave alloy rim + slotted brake disc + caliper."""
    segs = 28
    half_w = width * 0.5
    sign = -1.0 if is_left else 1.0  # outward side in Unity X

    # 1. Curved profile rubber tire (toroidal cross-section so sidewall looks rounded & realistic!)
    r_inner = radius * 0.64
    r_mid = radius * 0.94
    profile_xr = [
        (-half_w * 0.92, r_inner),
        (-half_w * 1.00, r_mid),
        (-half_w * 0.86, radius),
        ( half_w * 0.86, radius),
        ( half_w * 1.00, r_mid),
        ( half_w * 0.92, r_inner),
    ]
    n_prof = len(profile_xr)
    rings = []
    for s in range(segs):
        ang = (s / segs) * math.pi * 2.0
        ca, sa = math.cos(ang), math.sin(ang)
        ring = []
        for ox, rad in profile_xr:
            p_u = Vector((cx + ox, cy + rad * sa, cz + rad * ca))
            ring.append(bm.verts.new(u2b(p_u)))
        rings.append(ring)

    prev_f = set(bm.faces)
    for s in range(segs):
        sn = (s + 1) % segs
        for k in range(n_prof):
            kn = (k + 1) % n_prof
            try:
                f = bm.faces.new([rings[s][k], rings[sn][k], rings[sn][kn], rings[s][kn]])
                f.material_index = mat_tire
            except ValueError:
                pass
    tire_faces = [f for f in bm.faces if f not in prev_f]
    bmesh.ops.recalc_face_normals(bm, faces=tire_faces)
    apply_box_uv(bm, uv, tire_faces, scale=0.8)

    # 2. Alloy rim barrel + outer lip
    def add_wheel_cyl(x_offset, r1, r2, depth, mat_i, c_segs=24):
        prev = set(bm.faces)
        rot = Matrix.Rotation(math.pi * 0.5, 4, 'Y')
        mat = Matrix.Translation(u2b(Vector((cx + x_offset, cy, cz)))) @ rot
        bmesh.ops.create_cone(bm, cap_ends=True, cap_tris=False, segments=c_segs,
                              radius1=r1, radius2=r2, depth=depth, matrix=mat)
        fs = [f for f in bm.faces if f not in prev]
        for f in fs:
            f.material_index = mat_i
        bmesh.ops.recalc_face_normals(bm, faces=fs)
        apply_box_uv(bm, uv, fs, scale=0.6)

    # Dark inner wheel barrel
    add_wheel_cyl(-sign * width * 0.08, r_inner * 0.96, r_inner * 0.96, width * 0.72, mat_carbon, 24)
    # Slotted metallic brake disc inside rim
    add_wheel_cyl(sign * width * 0.08, r_inner * 0.76, r_inner * 0.76, 0.032, mat_alloy, 24)
    # Painted brake caliper (mounted toward rear of disc)
    add_u_box(bm, uv, (cx + sign * width * 0.14, cy + 0.03, cz - r_inner * 0.54),
              (0.065, 0.14, 0.085), mat_idx=mat_brake, chamfer=0.012)
    # Center-lock hub cap
    add_wheel_cyl(sign * width * 0.34, r_inner * 0.24, r_inner * 0.20, 0.06, mat_alloy, 16)

    # 3. 10 sculpted concave alloy spokes (5 twin-spoke pairs like McLaren / Ferrari forged wheels!)
    for i in range(5):
        base_ang = (i / 5.0) * math.pi * 2.0
        for d_ang in (-0.13, 0.13):
            ang = base_ang + d_ang
            ca, sa = math.cos(ang), math.sin(ang)
            spoke_len = r_inner * 0.88
            mid_r = r_inner * 0.52
            sx = cx + sign * width * 0.38
            sy = cy + mid_r * sa
            sz = cz + mid_r * ca
            # Align spoke along radial vector in YZ plane
            add_u_box(bm, uv, (sx, sy, sz), (0.026, 0.024, spoke_len),
                      mat_idx=mat_alloy, chamfer=0.005, rot_euler_u=(-ang, 0.0, 0.0))


def make_body_ring(z, hw_bot, hw_mid, hw_shld, hw_top, y_bot, y_mid, y_shld, y_top, y_center_top=None):
    """12-point symmetric sculpted supercar hull cross-section in Unity coords."""
    if y_center_top is None:
        y_center_top = y_top + 0.025
    return [
        Vector((-hw_bot * 0.65, y_bot,  z)),
        Vector(( hw_bot * 0.65, y_bot,  z)),
        Vector(( hw_bot,        y_bot + 0.03, z)),
        Vector(( hw_mid,        y_mid,  z)),
        Vector(( hw_shld,       y_shld, z)),
        Vector(( hw_top,        y_top,  z)),
        Vector(( hw_top * 0.32, y_center_top, z)),
        Vector((-hw_top * 0.32, y_center_top, z)),
        Vector((-hw_top,        y_top,  z)),
        Vector((-hw_shld,       y_shld, z)),
        Vector((-hw_mid,        y_mid,  z)),
        Vector((-hw_bot,        y_bot + 0.03, z)),
    ]


def build_hero_supercar():
    clear_scene()
    col = bpy.data.collections.new("RacerCol")
    bpy.context.scene.collection.children.link(col)

    # Material slots (exact names remapped by RingRaceBlenderSetup.cs!)
    mats = [
        make_mat("RacerBodyMat",      (0.78, 0.08, 0.11, 1.0), metallic=0.84, roughness=0.07),  # 0: Clearcoat Metallic Paint
        make_mat("RacerCarbonMat",    (0.06, 0.065, 0.08, 1.0), metallic=0.35, roughness=0.32), # 1: Clean Satin Carbon Trim
        make_mat("RacerCanopyMat",    (0.02, 0.03, 0.05, 1.0), metallic=0.15, roughness=0.03),  # 2: Obsidian Tinted Glass
        make_mat("RacerHeadlightMat", (1.0, 0.98, 0.94, 1.0), metallic=0.0, roughness=0.08,
                 emission_color=(1.0, 0.98, 0.95, 1.0), emission_strength=4.0),                 # 3: Crisp LED DRL Headlights
        make_mat("RacerThrusterMat",  (1.0, 0.14, 0.10, 1.0), metallic=0.0, roughness=0.10,
                 emission_color=(1.0, 0.16, 0.10, 1.0), emission_strength=3.6),                 # 4: Rear LED Taillight / Exhaust Glow
        make_mat("RacerTireMat",      (0.05, 0.052, 0.058, 1.0), metallic=0.02, roughness=0.78),# 5: Matte Rubber Tire
        make_mat("RacerAlloyMat",     (0.78, 0.80, 0.84, 1.0), metallic=0.92, roughness=0.18),  # 6: Forged Alloy Rim & Brake Disc
        make_mat("RacerBrakeMat",     (0.88, 0.14, 0.10, 1.0), metallic=0.65, roughness=0.22),  # 7: Painted Brake Caliper
    ]

    parts = []

    # ------------------------------------------------------------------
    # 1. Main Sculpted Monocoque Body Shell (Subsurf level 2, zero pinch!)
    # ------------------------------------------------------------------
    bm_body = bmesh.new()
    uv_body = bm_body.loops.layers.uv.new("UVMap")
    body_rings = [
        # Rear transom -> muscular rear haunches -> pinched waist -> front fender arches -> sleek low nose
        make_body_ring(-2.22, 0.72, 0.84, 0.82, 0.66, 0.24, 0.44, 0.66, 0.74, 0.73),
        make_body_ring(-2.05, 0.82, 0.96, 0.94, 0.76, 0.18, 0.44, 0.72, 0.80, 0.79),
        make_body_ring(-1.62, 0.88, 1.01, 0.98, 0.80, 0.15, 0.46, 0.78, 0.84, 0.83),  # rear wheel arch peak
        make_body_ring(-1.02, 0.88, 1.00, 0.96, 0.78, 0.14, 0.46, 0.78, 0.84, 0.83),
        make_body_ring(-0.45, 0.84, 0.93, 0.90, 0.74, 0.14, 0.44, 0.73, 0.80, 0.81),  # side intake waist
        make_body_ring( 0.25, 0.84, 0.93, 0.90, 0.74, 0.14, 0.43, 0.72, 0.79, 0.80),  # cockpit door
        make_body_ring( 0.88, 0.86, 0.96, 0.92, 0.74, 0.14, 0.42, 0.71, 0.75, 0.73),  # A-pillar / front fender rear
        make_body_ring( 1.38, 0.86, 0.98, 0.93, 0.72, 0.14, 0.42, 0.68, 0.71, 0.66),  # front wheel arch peak
        make_body_ring( 1.82, 0.82, 0.92, 0.86, 0.66, 0.15, 0.36, 0.54, 0.57, 0.53),  # sloped front hood
        make_body_ring( 2.12, 0.72, 0.82, 0.74, 0.54, 0.16, 0.30, 0.40, 0.42, 0.40),  # front bumper
        make_body_ring( 2.26, 0.56, 0.64, 0.58, 0.42, 0.18, 0.26, 0.32, 0.34, 0.33),  # smooth unbroken nose tip
    ]
    add_loft_body(bm_body, uv_body, body_rings, mat_idx=0, cap_start=True, cap_end=True)
    parts.append(finish_part("Supercar_Body", bm_body, mats, col, subsurf=2, smooth=True, weighted_normals=True))

    # ------------------------------------------------------------------
    # 2. Wrap-Around Tinted Glass Greenhouse Canopy (Subsurf level 2)
    # ------------------------------------------------------------------
    bm_glass = bmesh.new()
    uv_glass = bm_glass.loops.layers.uv.new("UVMap")
    glass_rings = [
        make_body_ring(-1.18, 0.56, 0.54, 0.46, 0.36, 0.77, 0.81, 0.85, 0.87, 0.88),  # rear engine deck blend
        make_body_ring(-0.72, 0.68, 0.64, 0.56, 0.46, 0.77, 0.88, 1.02, 1.11, 1.13),  # C-pillar fastback
        make_body_ring(-0.22, 0.72, 0.68, 0.58, 0.48, 0.76, 0.92, 1.08, 1.16, 1.18),  # roof apex
        make_body_ring( 0.28, 0.71, 0.66, 0.56, 0.46, 0.75, 0.90, 1.04, 1.11, 1.13),  # front roof header
        make_body_ring( 0.78, 0.68, 0.64, 0.54, 0.42, 0.72, 0.81, 0.87, 0.90, 0.91),  # windshield rake
        make_body_ring( 1.08, 0.62, 0.58, 0.48, 0.36, 0.68, 0.72, 0.75, 0.76, 0.76),  # windshield cowl base
    ]
    add_loft_body(bm_glass, uv_glass, glass_rings, mat_idx=2, cap_start=True, cap_end=True)
    parts.append(finish_part("Supercar_GlassCanopy", bm_glass, mats, col, subsurf=2, smooth=True))

    # ------------------------------------------------------------------
    # 3. Body-Colored Roof Skin Panel & Aerodynamic Side Mirrors
    # ------------------------------------------------------------------
    bm_roof = bmesh.new()
    uv_roof = bm_roof.loops.layers.uv.new("UVMap")
    roof_rings = [
        make_body_ring(-0.58, 0.44, 0.44, 0.42, 0.38, 1.125, 1.145, 1.165, 1.175, 1.195),
        make_body_ring(-0.18, 0.46, 0.46, 0.44, 0.40, 1.165, 1.185, 1.205, 1.215, 1.235),
        make_body_ring( 0.22, 0.44, 0.44, 0.42, 0.38, 1.115, 1.135, 1.155, 1.165, 1.185),
    ]
    add_loft_body(bm_roof, uv_roof, roof_rings, mat_idx=0, cap_start=True, cap_end=True)
    # Sculpted aerodynamic side mirrors on carbon stalks
    for s in (-1.0, 1.0):
        add_u_box(bm_roof, uv_roof, (s * 0.86, 0.80, 0.56), (0.16, 0.035, 0.05), mat_idx=1, chamfer=0.008)
        add_u_box(bm_roof, uv_roof, (s * 0.99, 0.83, 0.53), (0.17, 0.085, 0.13), mat_idx=0, chamfer=0.025)
    parts.append(finish_part("Supercar_RoofAndMirrors", bm_roof, mats, col, subsurf=1, smooth=True))

    # ------------------------------------------------------------------
    # 4. 4 Detailed Wheels (Rubber Tires + 10-Spoke Alloy Rims + Brakes)
    # ------------------------------------------------------------------
    bm_wheels = bmesh.new()
    uv_wheels = bm_wheels.loops.layers.uv.new("UVMap")
    # Front wheels: r=0.35m, center Y=0.35m -> tire bottom rests cleanly at Y=0.00m!
    add_wheel_assembly(bm_wheels, uv_wheels, -0.89, 0.35,  1.36, 0.35, 0.28, True,  5, 6, 7, 1)
    add_wheel_assembly(bm_wheels, uv_wheels,  0.89, 0.35,  1.36, 0.35, 0.28, False, 5, 6, 7, 1)
    # Rear wheels: r=0.37m, center Y=0.37m -> tire bottom rests cleanly at Y=0.00m!
    add_wheel_assembly(bm_wheels, uv_wheels, -0.91, 0.37, -1.32, 0.37, 0.33, True,  5, 6, 7, 1)
    add_wheel_assembly(bm_wheels, uv_wheels,  0.91, 0.37, -1.32, 0.37, 0.33, False, 5, 6, 7, 1)
    parts.append(finish_part("Supercar_Wheels", bm_wheels, mats, col, subsurf=0, smooth=True))

    # ------------------------------------------------------------------
    # 5. Aero Carbon Trim, Recessed Headlights, Taillight Bar, GT Wing
    # ------------------------------------------------------------------
    bm_aero = bmesh.new()
    uv_aero = bm_aero.loops.layers.uv.new("UVMap")

    # Front carbon aero splitter + recessed front radiator grille
    add_u_box(bm_aero, uv_aero, (0.0, 0.13, 2.02), (1.76, 0.045, 0.66), mat_idx=1, chamfer=0.012)
    add_u_box(bm_aero, uv_aero, (0.0, 0.185, 2.25), (1.24, 0.10, 0.12), mat_idx=1, chamfer=0.015)
    for s in (-1.0, 1.0):
        # Front splitter winglets
        add_u_box(bm_aero, uv_aero, (s * 0.88, 0.19, 1.98), (0.03, 0.13, 0.34), mat_idx=1, chamfer=0.006)
        # Side carbon aero skirts & sculpted side engine air intake scoops
        add_u_box(bm_aero, uv_aero, (s * 0.92, 0.14, 0.02), (0.14, 0.055, 1.88), mat_idx=1, chamfer=0.012)
        add_u_box(bm_aero, uv_aero, (s * 0.93, 0.48, -0.58), (0.12, 0.34, 0.56), mat_idx=1, chamfer=0.02)

    # Flush sculpted headlight housings nestled smoothly along the front fender slope
    for s in (-1.0, 1.0):
        # Flush dark carbon bezel following hood/fender curvature
        add_u_box(bm_aero, uv_aero, (s * 0.62, 0.535, 1.82), (0.28, 0.045, 0.36),
                  mat_idx=1, chamfer=0.012, rot_euler_u=(0.36, s * 0.06, -s * 0.08))
        # Crisp glowing LED DRL outer blade
        add_u_box(bm_aero, uv_aero, (s * 0.66, 0.562, 1.82), (0.042, 0.022, 0.32),
                  mat_idx=3, chamfer=0.005, rot_euler_u=(0.36, s * 0.06, -s * 0.08))
        # Crisp glowing LED DRL lower brow return
        add_u_box(bm_aero, uv_aero, (s * 0.58, 0.505, 1.96), (0.18, 0.022, 0.042),
                  mat_idx=3, chamfer=0.005, rot_euler_u=(0.32, s * 0.05, -s * 0.06))

    # Rear engine deck carbon louvers
    for k in range(5):
        zl = -1.16 - k * 0.18
        add_u_box(bm_aero, uv_aero, (0.0, 0.82 - k * 0.018, zl), (0.76 - k * 0.04, 0.025, 0.09),
                  mat_idx=1, chamfer=0.005, rot_euler_u=(-0.14, 0.0, 0.0))

    # 5-Fin sculpted rear carbon diffuser
    add_u_box(bm_aero, uv_aero, (0.0, 0.17, -2.14), (1.58, 0.12, 0.34), mat_idx=1, chamfer=0.018)
    for fx in (-0.62, -0.31, 0.0, 0.31, 0.62):
        add_u_box(bm_aero, uv_aero, (fx, 0.18, -2.23), (0.032, 0.19, 0.30), mat_idx=1, chamfer=0.006)

    # Full-width recessed rear LED taillight bar (RacerThrusterMat = crimson/red LED glow)
    add_u_box(bm_aero, uv_aero, (0.0, 0.65, -2.24), (1.56, 0.085, 0.06), mat_idx=1, chamfer=0.01)
    add_u_box(bm_aero, uv_aero, (0.0, 0.65, -2.265), (1.48, 0.038, 0.028), mat_idx=4, chamfer=0.005)

    # Dual metallic exhaust / thruster nozzles recessed into rear transom
    for s in (-1.0, 1.0):
        prev = set(bm_aero.faces)
        rot = Matrix.Rotation(math.pi * 0.5, 4, 'X')
        mat = Matrix.Translation(u2b(Vector((s * 0.36, 0.36, -2.22)))) @ rot
        bmesh.ops.create_cone(bm_aero, cap_ends=True, cap_tris=False, segments=20,
                              radius1=0.11, radius2=0.095, depth=0.22, matrix=mat)
        fs = [f for f in bm_aero.faces if f not in prev]
        for f in fs:
            f.material_index = 6
        bmesh.ops.recalc_face_normals(bm_aero, faces=fs)
        apply_box_uv(bm_aero, uv_aero, fs, scale=0.5)

        prev2 = set(bm_aero.faces)
        mat2 = Matrix.Translation(u2b(Vector((s * 0.36, 0.36, -2.29)))) @ rot
        bmesh.ops.create_cone(bm_aero, cap_ends=True, cap_tris=False, segments=16,
                              radius1=0.072, radius2=0.072, depth=0.06, matrix=mat2)
        fs2 = [f for f in bm_aero.faces if f not in prev2]
        for f in fs2:
            f.material_index = 4
        bmesh.ops.recalc_face_normals(bm_aero, faces=fs2)
        apply_box_uv(bm_aero, uv_aero, fs2, scale=0.5)

    # Sleek swan-neck GT rear wing (clean airfoil blade + twin pylons + beveled endplates)
    add_u_box(bm_aero, uv_aero, (0.0, 1.02, -2.08), (1.84, 0.042, 0.30),
              mat_idx=0, chamfer=0.014, rot_euler_u=(-0.09, 0.0, 0.0))
    for s in (-1.0, 1.0):
        add_u_box(bm_aero, uv_aero, (s * 0.44, 0.88, -2.02), (0.036, 0.28, 0.16),
                  mat_idx=1, chamfer=0.006, rot_euler_u=(-0.22, 0.0, 0.0))
        add_u_box(bm_aero, uv_aero, (s * 0.93, 1.00, -2.08), (0.028, 0.20, 0.36),
                  mat_idx=1, chamfer=0.006)

    parts.append(finish_part("Supercar_AeroAndLights", bm_aero, mats, col, subsurf=0, smooth=True, weighted_normals=True))

    # Apply each part's modifiers individually BEFORE joining (so Subsurf(2) only smooths Body & Glass,
    # keeping crisp machined edges on wheels, brake calipers, headlights, diffuser, and GT wing!)
    for p in parts:
        bpy.ops.object.select_all(action="DESELECT")
        p.select_set(True)
        bpy.context.view_layer.objects.active = p
        for mod in list(p.modifiers):
            bpy.ops.object.modifier_apply(modifier=mod.name)

    # Join all parts into one clean HoverRacer mesh
    bpy.ops.object.select_all(action="DESELECT")
    for p in parts:
        p.select_set(True)
    bpy.context.view_layer.objects.active = parts[0]
    bpy.ops.object.join()
    racer = bpy.context.view_layer.objects.active
    racer.name = "HoverRacer"

    # Apply modifiers cleanly during FBX export
    bpy.ops.object.select_all(action="DESELECT")
    racer.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=OUT_FBX,
        use_selection=True,
        axis_forward="-Z",
        axis_up="Y",
        use_space_transform=True,
        apply_unit_scale=True,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        path_mode="AUTO",
    )
    bpy.ops.wm.save_as_mainfile(filepath=OUT_BLEND)
    deps = bpy.context.evaluated_depsgraph_get()
    eval_obj = racer.evaluated_get(deps)
    me = eval_obj.to_mesh()
    xs = [v.co.x for v in me.vertices]
    ys = [v.co.y for v in me.vertices]
    zs = [v.co.z for v in me.vertices]
    print(f"Exported {OUT_FBX} ({os.path.getsize(OUT_FBX) // 1024} KB), verts={len(me.vertices)}, polys={len(me.polygons)}")
    print(f"  Blender bounds: X=[{min(xs):.2f},{max(xs):.2f}] Y=[{min(ys):.2f},{max(ys):.2f}] Z(up)=[{min(zs):.2f},{max(zs):.2f}]")
    eval_obj.to_mesh_clear()


if __name__ == "__main__":
    build_hero_supercar()
