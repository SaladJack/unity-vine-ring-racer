#!/usr/bin/env python3
"""
Photorealistic Metropolitan City, Overpass & Traffic Vehicle Generator (Blender 4.3.2).
Rebuilds CyberCityBuildings.fbx, CyberCityOverpass.fbx, and CyberTrafficVehicles.fbx
with high-detail architectural geometry, chamfered silhouettes, rooftop HVAC/mechanical
structures, sculpted smooth-shaded aerodynamic vehicles, and clean metric box-projected UVs.
"""
import math
import os
import bpy
import bmesh
from mathutils import Vector, Matrix

MODELS_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/Models/CyberCity"
REALISTIC_TEX = "/workspace/unity-projects/AeroplaneChess2D/Assets/RealisticAssets/Textures"
BLEND_OUT = "/workspace/blender-assets/CyberCityAssets.blend"

os.makedirs(MODELS_DIR, exist_ok=True)


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def make_mat(name, base_color=(0.75, 0.78, 0.82, 1.0), metallic=0.1, roughness=0.5,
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


def apply_box_uv(bm, uv_layer, faces, scale_xy=(16.0, 24.0)):
    """World-space architectural box projection so facade floors & concrete never stretch."""
    bm.normal_update()
    sx, sy = max(0.01, scale_xy[0]), max(0.01, scale_xy[1])
    for f in faces:
        n = f.normal
        ax, ay, az = abs(n.x), abs(n.y), abs(n.z)
        for loop in f.loops:
            co = loop.vert.co
            if az >= ax and az >= ay:
                loop[uv_layer].uv = (co.x / sx, co.y / sx)
            elif ax >= ay:
                loop[uv_layer].uv = (co.y / sx, co.z / sy)
            else:
                loop[uv_layer].uv = (co.x / sx, co.z / sy)


def add_box(bm, center, size, mat_idx=0, uv_layer=None, uv_meters=(16.0, 24.0), chamfer=0.0, smooth=False):
    prev_faces = set(bm.faces)
    mat = Matrix.Translation(center) @ Matrix.Diagonal((size[0], size[1], size[2], 1.0))
    res = bmesh.ops.create_cube(bm, size=1.0, matrix=mat)
    verts = res["verts"]
    edges = list({e for v in verts for e in v.link_edges})
    if chamfer > 0.0:
        bmesh.ops.bevel(bm, geom=edges, offset=chamfer, offset_type='OFFSET',
                        segments=1, profile=0.5, affect='EDGES', clamp_overlap=True)
    faces = [f for f in bm.faces if f not in prev_faces and f.is_valid]
    for f in faces:
        f.material_index = mat_idx
        f.smooth = smooth
    if uv_layer is not None:
        bmesh.ops.recalc_face_normals(bm, faces=faces)
        apply_box_uv(bm, uv_layer, faces, uv_meters)
    return faces


def add_cylinder(bm, center, r_bottom, r_top, height, segs=16, mat_idx=0, uv_layer=None,
                 axis='Z', smooth=True, uv_meters=(8.0, 8.0)):
    rot = Matrix.Identity(4)
    if axis == 'X':
        rot = Matrix.Rotation(math.pi * 0.5, 4, 'Y')
    elif axis == 'Y':
        rot = Matrix.Rotation(math.pi * 0.5, 4, 'X')
    mat = Matrix.Translation(center) @ rot
    res = bmesh.ops.create_cone(
        bm, cap_ends=True, cap_tris=False, segments=segs,
        radius1=r_bottom, radius2=r_top, depth=height, matrix=mat
    )
    faces = list({f for v in res["verts"] for f in v.link_faces})
    for f in faces:
        f.material_index = mat_idx
        f.smooth = smooth
    if uv_layer is not None:
        bmesh.ops.recalc_face_normals(bm, faces=faces)
        apply_box_uv(bm, uv_layer, faces, uv_meters)
    return faces


def add_loft_solid(bm, uv_layer, rings, mat_idx=0, smooth=True, cap_start=True, cap_end=True, uv_scale=(1.0, 1.0)):
    """Lofts closed polygon rings into a clean quad solid with smooth normals."""
    n_rings = len(rings)
    n_pts = len(rings[0])
    v_rings = [[bm.verts.new(p) for p in r] for r in rings]
    created_faces = []

    for i in range(n_rings - 1):
        v0 = i / max(1, n_rings - 1) * uv_scale[1]
        v1 = (i + 1) / max(1, n_rings - 1) * uv_scale[1]
        for j in range(n_pts):
            jn = (j + 1) % n_pts
            u0 = j / n_pts * uv_scale[0]
            u1 = (j + 1) / n_pts * uv_scale[0]
            try:
                f = bm.faces.new([v_rings[i][j], v_rings[i][jn], v_rings[i + 1][jn], v_rings[i + 1][j]])
                f.material_index = mat_idx
                f.smooth = smooth
                if uv_layer is not None:
                    for lp, uv_pt in zip(f.loops, [(u0, v0), (u1, v0), (u1, v1), (u0, v1)]):
                        lp[uv_layer].uv = uv_pt
                created_faces.append(f)
            except ValueError:
                pass

    if cap_start:
        c0 = sum((v.co for v in v_rings[0]), Vector()) / n_pts
        vc0 = bm.verts.new(c0)
        for j in range(n_pts):
            jn = (j + 1) % n_pts
            try:
                f = bm.faces.new([v_rings[0][jn], v_rings[0][j], vc0])
                f.material_index = mat_idx
                f.smooth = smooth
                if uv_layer is not None:
                    for lp in f.loops:
                        lp[uv_layer].uv = (0.5, 0.0)
                created_faces.append(f)
            except ValueError:
                pass

    if cap_end:
        c1 = sum((v.co for v in v_rings[-1]), Vector()) / n_pts
        vc1 = bm.verts.new(c1)
        for j in range(n_pts):
            jn = (j + 1) % n_pts
            try:
                f = bm.faces.new([v_rings[-1][j], v_rings[-1][jn], vc1])
                f.material_index = mat_idx
                f.smooth = smooth
                if uv_layer is not None:
                    for lp in f.loops:
                        lp[uv_layer].uv = (0.5, 1.0)
                created_faces.append(f)
            except ValueError:
                pass

    return created_faces


def finalize_obj(name, bm, col, mats, add_weighted_normals=False):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    for m in mats:
        obj.data.materials.append(m)
    col.objects.link(obj)
    if add_weighted_normals:
        mod = obj.modifiers.new(name="WeightedNormal", type='WEIGHTED_NORMAL')
        mod.keep_sharp = True
    return obj


def add_rooftop_hvac_cluster(bm, uv, z_roof, half_w, half_d, metal_idx, accent_idx):
    """Adds realistic parapet walls, HVAC chillers, cooling fans, and roof access penthouse."""
    # Parapet rim walls around roof edge
    ph = 1.4
    pt = 0.65
    add_box(bm, (0, -half_d + pt * 0.5, z_roof + ph * 0.5), (half_w * 2, pt, ph), mat_idx=metal_idx, uv_layer=uv, uv_meters=(6, 6), chamfer=0.06)
    add_box(bm, (0,  half_d - pt * 0.5, z_roof + ph * 0.5), (half_w * 2, pt, ph), mat_idx=metal_idx, uv_layer=uv, uv_meters=(6, 6), chamfer=0.06)
    add_box(bm, (-half_w + pt * 0.5, 0, z_roof + ph * 0.5), (pt, half_d * 2 - pt * 2, ph), mat_idx=metal_idx, uv_layer=uv, uv_meters=(6, 6), chamfer=0.06)
    add_box(bm, ( half_w - pt * 0.5, 0, z_roof + ph * 0.5), (pt, half_d * 2 - pt * 2, ph), mat_idx=metal_idx, uv_layer=uv, uv_meters=(6, 6), chamfer=0.06)

    # Mechanical penthouse
    pw = min(6.0, half_w * 0.7)
    pd = min(5.0, half_d * 0.65)
    add_box(bm, (-half_w * 0.25, -half_d * 0.2, z_roof + 1.8), (pw, pd, 3.6), mat_idx=metal_idx, uv_layer=uv, uv_meters=(6, 6), chamfer=0.1)

    # Twin HVAC chiller units with cylindrical fan shrouds
    for i, ox in enumerate((half_w * 0.28, half_w * 0.28)):
        oy = (-half_d * 0.28) if i == 0 else (half_d * 0.22)
        add_box(bm, (ox, oy, z_roof + 1.0), (3.2, 2.2, 2.0), mat_idx=metal_idx, uv_layer=uv, uv_meters=(4, 4), chamfer=0.08)
        add_cylinder(bm, (ox - 0.7, oy, z_roof + 2.15), 0.55, 0.55, 0.35, segs=12, mat_idx=metal_idx, uv_layer=uv)
        add_cylinder(bm, (ox + 0.7, oy, z_roof + 2.15), 0.55, 0.55, 0.35, segs=12, mat_idx=metal_idx, uv_layer=uv)

    # Subtle architectural crown beacon (aviation obstruction / architectural uplight)
    add_cylinder(bm, (0, 0, z_roof + 8.0), 0.45, 0.12, 16.0, segs=12, mat_idx=metal_idx, uv_layer=uv)
    add_cylinder(bm, (0, 0, z_roof + 16.3), 0.22, 0.22, 0.6, segs=10, mat_idx=accent_idx, uv_layer=uv)


# =====================================================================
# 1. Photorealistic Metropolitan Skyscrapers & Street Furniture
# =====================================================================
def build_skyscraper_a(col, mats):
    """24x24m footprint, 100m tall modern Shanghai/Tokyo steel-and-glass curtain wall tower."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")

    # Podium base (0..18m) with chamfered corners & entrance canopy
    add_box(bm, (0, 0, 9.0), (24.0, 24.0, 18.0), mat_idx=0, uv_layer=uv, uv_meters=(16, 24), chamfer=0.6)
    add_box(bm, (0, 0, 18.4), (24.8, 24.8, 0.8), mat_idx=1, uv_layer=uv, uv_meters=(8, 8), chamfer=0.12)
    # Ground-floor architectural entrance canopy
    for sy in (-12.8, 12.8):
        add_box(bm, (0, sy, 4.6), (12.0, 2.2, 0.45), mat_idx=1, uv_layer=uv, uv_meters=(6, 6), chamfer=0.06)

    # Main chamfered glass tower shaft (18..76m)
    add_box(bm, (0, 0, 47.0), (20.0, 20.0, 58.0), mat_idx=0, uv_layer=uv, uv_meters=(16, 24), chamfer=1.2)

    # Exterior structural steel mega-columns & floor cornice bands (no glowing neon!)
    for sx in (-10.1, 10.1):
        for sy in (-10.1, 10.1):
            add_box(bm, (sx, sy, 47.0), (0.95, 0.95, 58.0), mat_idx=1, uv_layer=uv, uv_meters=(6, 12), chamfer=0.1)
    for hz in (36.0, 56.0, 76.0):
        add_box(bm, (0, 0, hz), (20.8, 20.8, 1.1), mat_idx=1, uv_layer=uv, uv_meters=(8, 8), chamfer=0.12)

    # Upper tapered setback (76..94m)
    add_box(bm, (0, 0, 85.0), (14.4, 14.4, 18.0), mat_idx=0, uv_layer=uv, uv_meters=(16, 24), chamfer=0.9)
    # Subtle warm architectural crown trim line
    add_box(bm, (0, 0, 94.4), (15.0, 15.0, 0.8), mat_idx=1, uv_layer=uv, uv_meters=(8, 8), chamfer=0.1)
    add_box(bm, (0, 0, 95.0), (14.6, 14.6, 0.25), mat_idx=2, uv_layer=uv, uv_meters=(8, 8))

    add_rooftop_hvac_cluster(bm, uv, 94.8, 7.2, 7.2, metal_idx=1, accent_idx=2)
    return finalize_obj("Skyscraper_TowerA", bm, col, [mats["facade_a"], mats["metal"], mats["neon_cyan"]])


def build_arcology_b(col, mats):
    """28x28m footprint, 110m tall stepped corporate financial tower with recessed concrete piers."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")

    # Stone/concrete podium (0..22m)
    add_box(bm, (0, 0, 11.0), (28.0, 28.0, 22.0), mat_idx=0, uv_layer=uv, uv_meters=(16, 24), chamfer=0.8)
    add_box(bm, (0, 0, 22.5), (28.8, 28.8, 1.0), mat_idx=0, uv_layer=uv, uv_meters=(8, 8), chamfer=0.12)

    # Mid-tower glass-and-concrete volume (22..78m)
    add_box(bm, (0, 0, 50.0), (22.0, 24.0, 56.0), mat_idx=1, uv_layer=uv, uv_meters=(16, 24), chamfer=1.1)
    # Sky-lobby cantilevered terrace
    add_box(bm, (0, 0, 46.0), (25.2, 20.0, 5.2), mat_idx=0, uv_layer=uv, uv_meters=(16, 12), chamfer=0.4)

    # Architectural vertical fins (structural precast concrete/metal, NOT neon)
    for sx in (-11.2, 11.2):
        for sy in (-7.5, 0.0, 7.5):
            add_box(bm, (sx, sy, 52.0), (0.85, 1.2, 60.0), mat_idx=0, uv_layer=uv, uv_meters=(6, 18), chamfer=0.1)

    # Upper stepped setbacks (78..106m)
    add_box(bm, (0, 0, 86.0), (20.0, 19.0, 16.0), mat_idx=1, uv_layer=uv, uv_meters=(16, 24), chamfer=0.9)
    add_box(bm, (0, 0, 100.0), (15.0, 15.0, 12.0), mat_idx=0, uv_layer=uv, uv_meters=(16, 24), chamfer=0.7)
    # Subtle architectural crown accent
    add_box(bm, (0, 0, 106.2), (15.4, 15.4, 0.3), mat_idx=2, uv_layer=uv, uv_meters=(8, 8))

    add_rooftop_hvac_cluster(bm, uv, 106.2, 7.5, 7.5, metal_idx=0, accent_idx=2)
    return finalize_obj("Skyscraper_ArcologyB", bm, col, [mats["facade_b"], mats["facade_c"], mats["neon_magenta"]])


def build_megablock_c(col, mats):
    """32x26m footprint, 55m architectural precast concrete & glass mid-rise office block."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")

    # Ground-floor colonnade & retail podium (0..9m)
    add_box(bm, (0, 0, 4.5), (31.0, 25.0, 9.0), mat_idx=0, uv_layer=uv, uv_meters=(16, 20), chamfer=0.4)
    add_box(bm, (0, 0, 9.3), (32.4, 26.4, 0.8), mat_idx=2, uv_layer=uv, uv_meters=(8, 8), chamfer=0.1)
    # Warm ground-floor retail lobby light band
    add_box(bm, (0, 0, 8.7), (31.8, 25.8, 0.25), mat_idx=1, uv_layer=uv, uv_meters=(8, 8))

    # Main mid-rise volume (9..44m)
    add_box(bm, (0, 0, 26.5), (32.0, 26.0, 35.0), mat_idx=0, uv_layer=uv, uv_meters=(16, 22), chamfer=0.6)
    # Architectural concrete pilaster buttresses
    for sx in (-16.2, 16.2):
        for sy in (-8.0, 0.0, 8.0):
            add_box(bm, (sx, sy, 26.5), (1.1, 2.2, 35.0), mat_idx=2, uv_layer=uv, uv_meters=(6, 16), chamfer=0.12)

    # Upper penthouse setback (44..54m)
    add_box(bm, (0, 0, 44.4), (32.6, 26.6, 0.85), mat_idx=2, uv_layer=uv, uv_meters=(8, 8), chamfer=0.1)
    add_box(bm, (0, 0, 49.0), (24.0, 18.0, 9.5), mat_idx=0, uv_layer=uv, uv_meters=(16, 20), chamfer=0.5)

    add_rooftop_hvac_cluster(bm, uv, 53.8, 12.0, 9.0, metal_idx=2, accent_idx=1)
    return finalize_obj("Megablock_MidRiseC", bm, col, [mats["facade_b"], mats["neon_amber"], mats["metal"]])


def build_cyber_spire_d(col, mats):
    """22x22m footprint, 130m twin-tower modern corporate headquarters with glass skybridges."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")

    # Podium (0..38m)
    add_box(bm, (0, 0, 19.0), (22.0, 22.0, 38.0), mat_idx=0, uv_layer=uv, uv_meters=(16, 24), chamfer=1.0)
    # Twin chamfered corporate blades (38..108m)
    add_box(bm, (-6.2, 0, 73.0), (8.2, 18.0, 70.0), mat_idx=0, uv_layer=uv, uv_meters=(16, 24), chamfer=0.8)
    add_box(bm, (+6.2, 0, 73.0), (8.2, 18.0, 70.0), mat_idx=0, uv_layer=uv, uv_meters=(16, 24), chamfer=0.8)
    # Structural glass skybridges
    for hz in (56.0, 82.0, 104.0):
        add_box(bm, (0, 0, hz), (5.0, 11.0, 4.4), mat_idx=0, uv_layer=uv, uv_meters=(12, 12), chamfer=0.25)
    # Subtle architectural crown uplight bands
    add_box(bm, (-6.2, 0, 108.2), (8.4, 18.2, 0.3), mat_idx=1, uv_layer=uv, uv_meters=(8, 8))
    add_box(bm, (+6.2, 0, 108.2), (8.4, 18.2, 0.3), mat_idx=2, uv_layer=uv, uv_meters=(8, 8))
    # Twin rooftop spires
    add_cylinder(bm, (-6.2, 0, 119.0), 0.55, 0.12, 22.0, segs=12, mat_idx=0, uv_layer=uv)
    add_cylinder(bm, (+6.2, 0, 119.0), 0.55, 0.12, 22.0, segs=12, mat_idx=0, uv_layer=uv)
    return finalize_obj("Tower_CyberSpireD", bm, col, [mats["facade_c"], mats["neon_cyan"], mats["neon_magenta"]])


def build_billboards(col, mats):
    """Realistic metropolitan LED architectural signage with steel truss backing."""
    bm_v = bmesh.new()
    uv_v = bm_v.loops.layers.uv.new("UVMap")
    add_box(bm_v, (0, 0, 0), (8.4, 0.75, 22.4), mat_idx=1, uv_layer=uv_v, uv_meters=(4, 4), chamfer=0.08)
    for sy, flip in ((-0.42, False), (+0.42, True)):
        f = bm_v.faces.new([
            bm_v.verts.new((-3.9, sy, -10.8)),
            bm_v.verts.new((+3.9, sy, -10.8)),
            bm_v.verts.new((+3.9, sy, +10.8)),
            bm_v.verts.new((-3.9, sy, +10.8)),
        ])
        if flip:
            f.normal_flip()
        f.material_index = 0
        for loop, uv_pt in zip(f.loops, [(0.02, 0.52), (0.48, 0.52), (0.48, 0.98), (0.02, 0.98)]):
            loop[uv_v].uv = uv_pt
    obj_v = finalize_obj("Billboard_VerticalHolo", bm_v, col, [mats["billboard"], mats["metal"]])

    bm_w = bmesh.new()
    uv_w = bm_w.loops.layers.uv.new("UVMap")
    add_box(bm_w, (0, 0, 0), (24.4, 0.85, 9.4), mat_idx=1, uv_layer=uv_w, uv_meters=(4, 4), chamfer=0.08)
    for sy, flip in ((-0.46, False), (+0.46, True)):
        f = bm_w.faces.new([
            bm_w.verts.new((-11.8, sy, -4.3)),
            bm_w.verts.new((+11.8, sy, -4.3)),
            bm_w.verts.new((+11.8, sy, +4.3)),
            bm_w.verts.new((-11.8, sy, +4.3)),
        ])
        if flip:
            f.normal_flip()
        f.material_index = 0
        for loop, uv_pt in zip(f.loops, [(0.02, 0.02), (0.98, 0.02), (0.98, 0.48), (0.02, 0.48)]):
            loop[uv_w].uv = uv_pt
    obj_w = finalize_obj("Billboard_WideSkySign", bm_w, col, [mats["billboard"], mats["metal"]])
    return [obj_v, obj_w]


def build_street_lamp(col, mats):
    """Sleek tapered metropolitan cobra-head LED streetlamp with base flange."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_cylinder(bm, (0, 0, 0.25), 0.26, 0.20, 0.50, segs=12, mat_idx=0, uv_layer=uv)
    add_cylinder(bm, (0, 0, 3.85), 0.14, 0.08, 6.9, segs=12, mat_idx=0, uv_layer=uv)
    # Curved cantilevered arm (3-segment arc)
    add_box(bm, (0.45, 0, 7.35), (1.0, 0.12, 0.12), mat_idx=0, uv_layer=uv, uv_meters=(2, 2), chamfer=0.02)
    add_box(bm, (1.25, 0, 7.45), (0.95, 0.24, 0.14), mat_idx=0, uv_layer=uv, uv_meters=(2, 2), chamfer=0.03)
    # Warm LED luminaire lens
    add_box(bm, (1.30, 0, 7.36), (0.80, 0.20, 0.05), mat_idx=1, uv_layer=uv, uv_meters=(2, 2))
    return finalize_obj("StreetLamp_Cyber", bm, col, [mats["metal"], mats["neon_amber"]])


# =====================================================================
# 2. Realistic Concrete Viaduct Overpass, Piers, Roads & Traffic Lights
# =====================================================================
def build_overpass_deck(col, mats):
    """20m long, 14m wide realistic precast concrete viaduct with Jersey barriers (top at Z=0)."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    # Asphalt road deck slab
    add_box(bm, (0, 0, -0.25), (13.4, 20.0, 0.50), mat_idx=0, uv_layer=uv, uv_meters=(12, 16))
    # Tapered precast concrete box-girder underside
    girder_profile = [
        Vector((-6.8, -10.0, -0.50)), Vector((6.8, -10.0, -0.50)),
        Vector((5.4, -10.0, -2.10)), Vector((-5.4, -10.0, -2.10)),
    ]
    girder_profile_end = [Vector((p.x, 10.0, p.z)) for p in girder_profile]
    faces_g = add_loft_solid(bm, uv, [girder_profile, girder_profile_end], mat_idx=1, smooth=False)
    apply_box_uv(bm, uv, faces_g, (8.0, 8.0))

    # Realistic angled concrete Jersey crash barriers + steel top rail
    for side in (-1.0, 1.0):
        bx = side * 6.65
        j_start = [
            Vector((bx - side * 0.32, -10.0, -0.02)),
            Vector((bx + side * 0.30, -10.0, -0.02)),
            Vector((bx + side * 0.24, -10.0,  1.05)),
            Vector((bx - side * 0.08, -10.0,  1.05)),
            Vector((bx - side * 0.16, -10.0,  0.34)),
        ]
        if side < 0:
            j_start = list(reversed(j_start))
        j_end = [Vector((p.x, 10.0, p.z)) for p in j_start]
        jf = add_loft_solid(bm, uv, [j_start, j_end], mat_idx=1, smooth=False)
        apply_box_uv(bm, uv, jf, (4.0, 4.0))
        # Steel guardrail above concrete barrier
        add_box(bm, (bx + side * 0.08, 0, 1.24), (0.12, 20.0, 0.12), mat_idx=2, uv_layer=uv, uv_meters=(4, 4), chamfer=0.02)

    return finalize_obj("Overpass_DeckSegment", bm, col, [mats["road"], mats["overpass"], mats["metal"], mats["neon_amber"]])


def build_overpass_pillar(col, mats):
    """Realistic precast octagonal/chamfered concrete viaduct pier & hammerhead cap."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    # Hammerhead cap beam (tapered)
    add_box(bm, (0, 0, -0.85), (11.2, 2.2, 1.7), mat_idx=0, uv_layer=uv, uv_meters=(6, 6), chamfer=0.18)
    # Chamfered main concrete column
    add_box(bm, (0, 0, -10.8), (2.4, 2.1, 18.4), mat_idx=0, uv_layer=uv, uv_meters=(6, 12), chamfer=0.32)
    # Haunched cap flares
    add_box(bm, (-2.6, 0, -2.3), (3.4, 1.7, 1.8), mat_idx=0, uv_layer=uv, uv_meters=(6, 6), chamfer=0.15)
    add_box(bm, (+2.6, 0, -2.3), (3.4, 1.7, 1.8), mat_idx=0, uv_layer=uv, uv_meters=(6, 6), chamfer=0.15)
    # Steel base footing collar
    add_box(bm, (0, 0, -19.2), (3.6, 3.4, 1.6), mat_idx=1, uv_layer=uv, uv_meters=(4, 4), chamfer=0.15)
    return finalize_obj("Overpass_Pillar", bm, col, [mats["overpass"], mats["metal"], mats["neon_cyan"]])


def build_road_straight(col, mats):
    """20m long, 16m wide asphalt street + beveled 4m concrete sidewalks & curbs."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_box(bm, (0, 0, -0.25), (16.0, 20.0, 0.5), mat_idx=0, uv_layer=uv, uv_meters=(12, 16))
    for sx in (-10.0, +10.0):
        add_box(bm, (sx, 0, -0.06), (4.0, 20.0, 0.58), mat_idx=1, uv_layer=uv, uv_meters=(6, 8), chamfer=0.05)
    return finalize_obj("Road_StraightSegment", bm, col, [mats["road"], mats["overpass"]])


def build_road_intersection(col, mats):
    """24x24m ground intersection with realistic zebra crosswalk stripes."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_box(bm, (0, 0, -0.25), (24.0, 24.0, 0.5), mat_idx=0, uv_layer=uv, uv_meters=(12, 12))
    # Corner sidewalk aprons
    for sx in (-10.0, +10.0):
        for sy in (-10.0, +10.0):
            add_box(bm, (sx, sy, -0.06), (4.0, 4.0, 0.58), mat_idx=1, uv_layer=uv, uv_meters=(6, 6), chamfer=0.05)
    # 4 zebra crosswalks
    for i in range(-5, 6, 2):
        add_box(bm, (i * 1.15, -9.0, 0.015), (0.65, 3.2, 0.03), mat_idx=2, uv_layer=uv, uv_meters=(2, 2))
        add_box(bm, (i * 1.15, +9.0, 0.015), (0.65, 3.2, 0.03), mat_idx=2, uv_layer=uv, uv_meters=(2, 2))
        add_box(bm, (-9.0, i * 1.15, 0.015), (3.2, 0.65, 0.03), mat_idx=2, uv_layer=uv, uv_meters=(2, 2))
        add_box(bm, (+9.0, i * 1.15, 0.015), (3.2, 0.65, 0.03), mat_idx=2, uv_layer=uv, uv_meters=(2, 2))
    return finalize_obj("Road_IntersectionTile", bm, col, [mats["road"], mats["overpass"], mats["white_paint"]])


def build_traffic_light_pole(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_cylinder(bm, (0, 0, 0.2), 0.24, 0.18, 0.4, segs=12, mat_idx=0, uv_layer=uv)
    add_cylinder(bm, (0, 0, 3.2), 0.14, 0.10, 6.0, segs=12, mat_idx=0, uv_layer=uv)
    add_box(bm, (2.2, 0, 5.95), (4.6, 0.16, 0.18), mat_idx=0, uv_layer=uv, uv_meters=(2, 2), chamfer=0.03)
    # Traffic signal housing box with visors
    add_box(bm, (3.8, 0, 5.65), (0.42, 0.42, 1.15), mat_idx=0, uv_layer=uv, uv_meters=(2, 2), chamfer=0.04)
    return finalize_obj("TrafficLight_Pole", bm, col, [mats["metal"]])


def build_traffic_light_lens(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_cylinder(bm, (0, 0, 0), 0.16, 0.16, 0.10, segs=14, mat_idx=0, uv_layer=uv, axis='Y')
    return finalize_obj("TrafficLight_Lens", bm, col, [mats["neon_cyan"]])


# =====================================================================
# 3. Sculpted Smooth-Shaded Realistic Traffic Vehicles (LOD0 & LOD1)
#    Front = -Y in Blender (becomes +Z in Unity via axis_forward='-Z')
# =====================================================================
def make_car_ring(y, half_w_bot, half_w_mid, half_w_top, z_bot, z_mid, z_top):
    """8-point curved automotive cross-section ring at longitudinal position y."""
    return [
        Vector((-half_w_bot, y, z_bot)),
        Vector(( half_w_bot, y, z_bot)),
        Vector(( half_w_mid, y, z_mid)),
        Vector(( half_w_top, y, z_top)),
        Vector(( half_w_top * 0.55, y, z_top + 0.04)),
        Vector((-half_w_top * 0.55, y, z_top + 0.04)),
        Vector((-half_w_top, y, z_top)),
        Vector((-half_w_mid, y, z_mid)),
    ]


def build_vehicle(col, mats, name, length, width, height, kind, lod):
    """
    Sculpts realistic curved automotive bodywork with sloped hood, greenhouse cabin,
    recessed LED headlights, full-width rear taillight bar, side mirrors, and wheels.
    Submeshes: 0=BodyPaint, 1=DarkGlass/Trim/Tires, 2=HeadlightLED, 3=TaillightLED.
    """
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    hw = width * 0.5
    hl = length * 0.5
    wheel_r = 0.34 if kind in ("sedan", "taxi") else (0.40 if kind == "van" else 0.46)
    z0 = wheel_r * 0.48  # ground clearance

    if kind in ("sedan", "taxi"):
        # Sleek modern sports sedan / executive taxi profile (10 longitudinal cross-sections!)
        body_rings = [
            make_car_ring(-hl * 1.00, hw * 0.78, hw * 0.88, hw * 0.76, z0 + 0.08, z0 + 0.36, z0 + 0.50),  # front nose
            make_car_ring(-hl * 0.90, hw * 0.88, hw * 0.98, hw * 0.88, z0 + 0.04, z0 + 0.44, z0 + 0.64),  # front bumper/hood
            make_car_ring(-hl * 0.60, hw * 0.92, hw * 1.00, hw * 0.94, z0 + 0.02, z0 + 0.48, z0 + 0.74),  # front fender arch
            make_car_ring(-hl * 0.32, hw * 0.93, hw * 1.00, hw * 0.94, z0 + 0.02, z0 + 0.50, z0 + 0.78),  # A-pillar base
            make_car_ring( 0.00,      hw * 0.93, hw * 0.99, hw * 0.93, z0 + 0.02, z0 + 0.52, z0 + 0.80),  # doors mid
            make_car_ring( hl * 0.38, hw * 0.93, hw * 1.00, hw * 0.94, z0 + 0.02, z0 + 0.54, z0 + 0.84),  # rear fender haunch
            make_car_ring( hl * 0.72, hw * 0.90, hw * 0.98, hw * 0.90, z0 + 0.05, z0 + 0.54, z0 + 0.84),  # trunk deck
            make_car_ring( hl * 0.96, hw * 0.82, hw * 0.92, hw * 0.82, z0 + 0.14, z0 + 0.52, z0 + 0.78),  # rear tail
            make_car_ring( hl * 1.00, hw * 0.76, hw * 0.84, hw * 0.74, z0 + 0.20, z0 + 0.48, z0 + 0.72),  # rear diffuser lip
        ]
        add_loft_solid(bm, uv, body_rings, mat_idx=0, smooth=True, uv_scale=(2.0, 2.0))

        # Sculpted tinted glass greenhouse cabin (mat 1 = dark reflective glass/trim)
        cab_rings = [
            make_car_ring(-hl * 0.34, hw * 0.84, hw * 0.80, hw * 0.68, z0 + 0.74, z0 + 0.84, z0 + 0.92),  # windshield base
            make_car_ring(-hl * 0.14, hw * 0.83, hw * 0.76, hw * 0.64, z0 + 0.76, z0 + 1.02, height - 0.04),  # roof front
            make_car_ring( hl * 0.22, hw * 0.83, hw * 0.75, hw * 0.63, z0 + 0.78, z0 + 1.02, height - 0.04),  # roof rear
            make_car_ring( hl * 0.56, hw * 0.82, hw * 0.78, hw * 0.66, z0 + 0.80, z0 + 0.90, z0 + 0.95),  # rear glass base
        ]
        add_loft_solid(bm, uv, cab_rings, mat_idx=1, smooth=True, uv_scale=(1.0, 1.0))

        # Body-colored roof skin cap above glass greenhouse
        roof_rings = [
            make_car_ring(-hl * 0.12, hw * 0.62, hw * 0.62, hw * 0.58, height - 0.06, height - 0.03, height),
            make_car_ring( hl * 0.20, hw * 0.61, hw * 0.61, hw * 0.57, height - 0.06, height - 0.03, height),
        ]
        add_loft_solid(bm, uv, roof_rings, mat_idx=0, smooth=True)

        if kind == "taxi":
            add_box(bm, (0, 0.05, height + 0.08), (0.62, 0.22, 0.14), mat_idx=2, uv_layer=uv, uv_meters=(1, 1), chamfer=0.03)

    elif kind == "van":
        # Modern sleek luxury SUV / MPV van
        body_rings = [
            make_car_ring(-hl * 1.00, hw * 0.82, hw * 0.90, hw * 0.82, z0 + 0.10, z0 + 0.55, z0 + 0.75),
            make_car_ring(-hl * 0.85, hw * 0.92, hw * 0.98, hw * 0.90, z0 + 0.04, z0 + 0.62, z0 + 0.95),
            make_car_ring(-hl * 0.58, hw * 0.94, hw * 1.00, hw * 0.92, z0 + 0.02, z0 + 0.70, z0 + 1.08),
            make_car_ring(-hl * 0.35, hw * 0.95, hw * 1.00, hw * 0.88, z0 + 0.02, z0 + 0.95, height - 0.08),
            make_car_ring( hl * 0.72, hw * 0.95, hw * 1.00, hw * 0.88, z0 + 0.04, z0 + 0.98, height - 0.06),
            make_car_ring( hl * 0.96, hw * 0.90, hw * 0.96, hw * 0.84, z0 + 0.12, z0 + 0.90, height - 0.14),
            make_car_ring( hl * 1.00, hw * 0.84, hw * 0.90, hw * 0.80, z0 + 0.18, z0 + 0.82, height - 0.22),
        ]
        add_loft_solid(bm, uv, body_rings, mat_idx=0, smooth=True, uv_scale=(2.0, 2.0))
        # Wrap-around tinted window band
        add_box(bm, (0, -hl * 0.45, z0 + 1.25), (width * 0.90, length * 0.22, 0.56), mat_idx=1, uv_layer=uv, uv_meters=(2, 2), chamfer=0.06, smooth=True)
        add_box(bm, (0,  hl * 0.18, z0 + 1.28), (width * 0.96, length * 0.62, 0.52), mat_idx=1, uv_layer=uv, uv_meters=(2, 2), chamfer=0.05, smooth=True)

    else:  # truck
        # Modern urban cab-over logistics box truck
        cab_rings = [
            make_car_ring(-hl * 1.00, hw * 0.86, hw * 0.92, hw * 0.84, z0 + 0.14, z0 + 0.95, height * 0.84),
            make_car_ring(-hl * 0.88, hw * 0.92, hw * 0.96, hw * 0.88, z0 + 0.08, z0 + 1.10, height * 0.92),
            make_car_ring(-hl * 0.48, hw * 0.92, hw * 0.96, hw * 0.90, z0 + 0.08, z0 + 1.10, height * 0.92),
        ]
        add_loft_solid(bm, uv, cab_rings, mat_idx=0, smooth=True)
        # Panoramic truck windshield
        add_box(bm, (0, -hl * 0.97, z0 + 1.38), (width * 0.82, 0.14, 0.72), mat_idx=1, uv_layer=uv, uv_meters=(2, 2), chamfer=0.04, smooth=True)
        # Rear aluminum/composite cargo box
        add_box(bm, (0, hl * 0.26, z0 + height * 0.50), (width * 0.98, length * 0.68, height * 0.76),
                mat_idx=1, uv_layer=uv, uv_meters=(4, 4), chamfer=0.10)
        # Chassis frame rails
        add_box(bm, (0, 0, z0 + 0.22), (width * 0.76, length * 0.92, 0.32), mat_idx=1, uv_layer=uv, uv_meters=(2, 2))

    # Front grille + recessed crisp LED headlights & rear full-width LED taillight bar
    hl_z = z0 + (0.42 if kind in ("sedan", "taxi") else 0.56)
    add_box(bm, (0, -hl * 0.99, z0 + 0.26), (width * 0.56, 0.10, 0.20), mat_idx=1, uv_layer=uv, uv_meters=(1, 1), chamfer=0.02)
    for sx in (-hw * 0.68, hw * 0.68):
        add_box(bm, (sx, -hl * 0.985, hl_z), (width * 0.22, 0.09, 0.11), mat_idx=2, uv_layer=uv, uv_meters=(1, 1), chamfer=0.02)
        add_box(bm, (sx,  hl * 0.99,  hl_z + 0.08), (width * 0.24, 0.08, 0.11), mat_idx=3, uv_layer=uv, uv_meters=(1, 1), chamfer=0.02)
    # Full-width rear LED light bar
    add_box(bm, (0, hl * 0.995, hl_z + 0.08), (width * 0.76, 0.06, 0.06), mat_idx=3, uv_layer=uv, uv_meters=(1, 1))

    # Wheels & tires (smooth cylinders, higher detail on LOD0, clean on LOD1)
    wheel_segs = 18 if lod == 0 else 10
    wheel_y = (-hl * 0.62, hl * 0.62)
    for sx in (-hw * 0.92, hw * 0.92):
        for wy in wheel_y:
            add_cylinder(bm, (sx, wy, wheel_r), wheel_r, wheel_r, 0.26, segs=wheel_segs, mat_idx=1, uv_layer=uv, axis='X', smooth=True)
            if lod == 0:
                # Alloy rim hubcap accent
                add_cylinder(bm, (sx + (0.04 if sx > 0 else -0.04), wy, wheel_r), wheel_r * 0.62, wheel_r * 0.62, 0.22, segs=12, mat_idx=0, uv_layer=uv, axis='X', smooth=True)

    # Side mirrors on LOD0
    if lod == 0:
        for sx in (-hw * 1.03, hw * 1.03):
            add_box(bm, (sx, -hl * 0.22, z0 + 0.84), (0.16, 0.12, 0.09), mat_idx=0, uv_layer=uv, uv_meters=(1, 1), chamfer=0.02, smooth=True)

    return finalize_obj(
        f"{name}_LOD{lod}", bm, col,
        [mats["car_body"], mats["car_trim"], mats["car_headlight"], mats["car_taillight"]],
        add_weighted_normals=(lod == 0)
    )


def export_collection(col, filepath):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in col.objects:
        obj.select_set(True)
    bpy.ops.export_scene.fbx(
        filepath=filepath,
        use_selection=True,
        axis_forward="-Z",
        axis_up="Y",
        use_space_transform=True,
        apply_unit_scale=True,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        path_mode="AUTO",
    )
    print(f"Exported {filepath} ({os.path.getsize(filepath) // 1024} KB)")


def main():
    clear_scene()
    bldg_col = bpy.data.collections.new("Buildings")
    over_col = bpy.data.collections.new("Overpass")
    veh_col = bpy.data.collections.new("Vehicles")
    for c in (bldg_col, over_col, veh_col):
        bpy.context.scene.collection.children.link(c)

    # Material names match CyberCityAssetSetup.cs remap keys 1:1
    mats = {
        "facade_a": make_mat("BuildingFacadeAMat", (0.65, 0.72, 0.80, 1.0), metallic=0.45, roughness=0.25),
        "facade_b": make_mat("BuildingFacadeBMat", (0.62, 0.60, 0.58, 1.0), metallic=0.10, roughness=0.62),
        "facade_c": make_mat("BuildingFacadeCMat", (0.35, 0.40, 0.46, 1.0), metallic=0.65, roughness=0.22),
        "road": make_mat("CityRoadMat", (0.22, 0.23, 0.25, 1.0), metallic=0.04, roughness=0.48),
        "overpass": make_mat("OverpassConcreteMat", (0.52, 0.52, 0.51, 1.0), metallic=0.02, roughness=0.72),
        "billboard": make_mat("NeonBillboardMat", (0.85, 0.85, 0.85, 1.0), metallic=0.1, roughness=0.25),
        "metal": make_mat("MetalTrimMat", (0.24, 0.26, 0.30, 1.0), metallic=0.82, roughness=0.35),
        "white_paint": make_mat("CrosswalkPaintMat", (0.85, 0.85, 0.84, 1.0), metallic=0.02, roughness=0.65),
        "neon_cyan": make_mat("NeonCyanMat", (0.82, 0.92, 1.0, 1.0), emission_color=(0.82, 0.92, 1.0, 1.0), emission_strength=1.5),
        "neon_magenta": make_mat("NeonMagentaMat", (1.0, 0.86, 0.72, 1.0), emission_color=(1.0, 0.86, 0.72, 1.0), emission_strength=1.4),
        "neon_amber": make_mat("NeonAmberMat", (1.0, 0.82, 0.52, 1.0), emission_color=(1.0, 0.82, 0.52, 1.0), emission_strength=1.8),
        "car_body": make_mat("TrafficBodyMat", (0.78, 0.80, 0.84, 1.0), metallic=0.80, roughness=0.14),
        "car_trim": make_mat("TrafficTrimMat", (0.05, 0.06, 0.08, 1.0), metallic=0.25, roughness=0.18),
        "car_headlight": make_mat("TrafficHeadlightMat", (1.0, 0.98, 0.94, 1.0), emission_color=(1.0, 0.98, 0.94, 1.0), emission_strength=3.5),
        "car_taillight": make_mat("TrafficTaillightMat", (1.0, 0.12, 0.10, 1.0), emission_color=(1.0, 0.12, 0.10, 1.0), emission_strength=3.5),
    }

    build_skyscraper_a(bldg_col, mats)
    build_arcology_b(bldg_col, mats)
    build_megablock_c(bldg_col, mats)
    build_cyber_spire_d(bldg_col, mats)
    build_billboards(bldg_col, mats)
    build_street_lamp(bldg_col, mats)

    build_overpass_deck(over_col, mats)
    build_overpass_pillar(over_col, mats)
    build_road_straight(over_col, mats)
    build_road_intersection(over_col, mats)
    build_traffic_light_pole(over_col, mats)
    build_traffic_light_lens(over_col, mats)

    specs = [
        ("CyberSedan", 4.6, 1.9, 1.38, "sedan"),
        ("CyberHoverVan", 5.4, 2.1, 2.20, "van"),
        ("CyberTruck", 7.2, 2.4, 2.80, "truck"),
        ("CyberSpinnerTaxi", 4.6, 1.95, 1.48, "taxi"),
    ]
    for name, length, width, height, kind in specs:
        build_vehicle(veh_col, mats, name, length, width, height, kind, lod=0)
        build_vehicle(veh_col, mats, name, length, width, height, kind, lod=1)

    export_collection(bldg_col, os.path.join(MODELS_DIR, "CyberCityBuildings.fbx"))
    export_collection(over_col, os.path.join(MODELS_DIR, "CyberCityOverpass.fbx"))
    export_collection(veh_col, os.path.join(MODELS_DIR, "CyberTrafficVehicles.fbx"))

    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT)
    print(f"Saved {BLEND_OUT}")


if __name__ == "__main__":
    main()
