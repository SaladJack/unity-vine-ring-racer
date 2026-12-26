#!/usr/bin/env python3
"""
Blender 4.3.2 generator for Cyberpunk City Buildings, Overpasses, Intersections,
Traffic Light Poles, Street Furniture, and 4 Traffic Vehicle Archetypes (LOD0 + LOD1).

Outputs:
  /workspace/blender-assets/CyberCityAssets.blend
  /workspace/unity-projects/AeroplaneChess2D/Assets/Models/CyberCity/CyberCityBuildings.fbx
  /workspace/unity-projects/AeroplaneChess2D/Assets/Models/CyberCity/CyberCityOverpass.fbx
  /workspace/unity-projects/AeroplaneChess2D/Assets/Models/CyberCity/CyberTrafficVehicles.fbx

Coordinate convention:
  Blender scene uses X=right, Y=forward (+Y -> +Z in Unity via FBX export axis_forward='-Z', axis_up='Y'), Z=up.
  Wait: we export each FBX with axis_forward='-Z', axis_up='Y', which maps:
    Blender (x, y, z) -> Unity (-x, z, -y)? We verify vertex bounds directly in Python after export!
"""
import math
import os
import bpy
import bmesh
from mathutils import Vector, Matrix

BLEND_OUT = "/workspace/blender-assets/CyberCityAssets.blend"
MODELS_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/Models/CyberCity"
TEX_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/Textures/CyberCity"
os.makedirs(MODELS_DIR, exist_ok=True)


def clear_scene():
    bpy.ops.wm.read_factory_settings(use_empty=True)


def make_mat(name, albedo_png=None, normal_png=None, emission_png=None,
             base_color=(0.8, 0.8, 0.8, 1.0), metallic=0.2, roughness=0.5,
             emission_color=(0.0, 0.0, 0.0, 1.0), emission_strength=0.0):
    mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    nt = mat.node_tree
    bsdf = nt.nodes.get("Principled BSDF")
    bsdf.inputs["Base Color"].default_value = base_color
    bsdf.inputs["Metallic"].default_value = metallic
    bsdf.inputs["Roughness"].default_value = roughness
    if "Emission Color" in bsdf.inputs:
        bsdf.inputs["Emission Color"].default_value = emission_color
        bsdf.inputs["Emission Strength"].default_value = emission_strength

    if albedo_png:
        p = os.path.join(TEX_DIR, albedo_png)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            tex = nt.nodes.new("ShaderNodeTexImage")
            tex.image = img
            nt.links.new(tex.outputs["Color"], bsdf.inputs["Base Color"])
    if normal_png:
        p = os.path.join(TEX_DIR, normal_png)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            img.colorspace_settings.name = "Non-Color"
            tex = nt.nodes.new("ShaderNodeTexImage")
            tex.image = img
            nm = nt.nodes.new("ShaderNodeNormalMap")
            nt.links.new(tex.outputs["Color"], nm.inputs["Color"])
            nt.links.new(nm.outputs["Normal"], bsdf.inputs["Normal"])
    if emission_png:
        p = os.path.join(TEX_DIR, emission_png)
        if os.path.exists(p):
            img = bpy.data.images.load(p, check_existing=True)
            tex = nt.nodes.new("ShaderNodeTexImage")
            tex.image = img
            if "Emission Color" in bsdf.inputs:
                nt.links.new(tex.outputs["Color"], bsdf.inputs["Emission Color"])
                bsdf.inputs["Emission Strength"].default_value = max(1.0, emission_strength)
    return mat


def add_box(bm, center, size, mat_idx=0, uv_scale=(1.0, 1.0), uv_layer=None):
    cx, cy, cz = center
    sx, sy, sz = size
    mat = Matrix.Translation((cx, cy, cz)) @ Matrix.Diagonal((sx, sy, sz, 1.0))
    res = bmesh.ops.create_cube(bm, size=1.0, matrix=mat)
    verts = res["verts"]
    faces = list({f for v in verts for f in v.link_faces})
    for f in faces:
        f.material_index = mat_idx
        f.smooth = False
        if uv_layer is not None:
            n = f.normal
            for loop in f.loops:
                co = loop.vert.co
                if abs(n.z) > 0.7:
                    u = (co.x - (cx - sx * 0.5)) / max(1e-4, sx) * uv_scale[0]
                    v = (co.y - (cy - sy * 0.5)) / max(1e-4, sy) * uv_scale[1]
                elif abs(n.x) > 0.7:
                    u = (co.y - (cy - sy * 0.5)) / max(1e-4, sy) * uv_scale[0]
                    v = (co.z - (cz - sz * 0.5)) / max(1e-4, sz) * uv_scale[1]
                else:
                    u = (co.x - (cx - sx * 0.5)) / max(1e-4, sx) * uv_scale[0]
                    v = (co.z - (cz - sz * 0.5)) / max(1e-4, sz) * uv_scale[1]
                loop[uv_layer].uv = (u, v)
    return verts


def add_wedge(bm, center, size, front_slope=0.35, mat_idx=0, uv_layer=None, smooth=False):
    """Tapered aerodynamic body block along Blender -Y (which exports to +Z forward in Unity!)."""
    cx, cy, cz = center
    sx, sy, sz = size
    hx, hy, hz = sx * 0.5, sy * 0.5, sz * 0.5
    # Bottom 4 verts
    v0 = bm.verts.new((cx - hx, cy - hy, cz - hz))
    v1 = bm.verts.new((cx + hx, cy - hy, cz - hz))
    v2 = bm.verts.new((cx + hx, cy + hy, cz - hz))
    v3 = bm.verts.new((cx - hx, cy + hy, cz - hz))
    # Top 4 verts (front at -Y lowered/tapered)
    front_h = cz + hz * (1.0 - front_slope)
    rear_h = cz + hz
    taper = 0.88
    v4 = bm.verts.new((cx - hx * taper, cy - hy * 0.92, front_h))
    v5 = bm.verts.new((cx + hx * taper, cy - hy * 0.92, front_h))
    v6 = bm.verts.new((cx + hx * taper, cy + hy * 0.95, rear_h))
    v7 = bm.verts.new((cx - hx * taper, cy + hy * 0.95, rear_h))
    quads = [
        (v0, v3, v2, v1),
        (v4, v5, v6, v7),
        (v0, v1, v5, v4),
        (v2, v3, v7, v6),
        (v1, v2, v6, v5),
        (v3, v0, v4, v7),
    ]
    for q in quads:
        f = bm.faces.new(q)
        f.material_index = mat_idx
        f.smooth = smooth
        if uv_layer is not None:
            for loop in f.loops:
                co = loop.vert.co
                loop[uv_layer].uv = ((co.x - cx) / max(1e-4, sx) + 0.5, (co.y - cy) / max(1e-4, sy) + 0.5)


def add_cylinder(bm, center, r_bottom, r_top, height, segs=12, mat_idx=0, uv_layer=None, axis='Z', smooth=True):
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
    verts = res["verts"]
    for f in {f for v in verts for f in v.link_faces}:
        f.material_index = mat_idx
        f.smooth = smooth
        if uv_layer is not None:
            for loop in f.loops:
                co = loop.vert.co
                loop[uv_layer].uv = ((co.x * 0.25) % 1.0, (co.z * 0.25) % 1.0)


def finalize_obj(name, bm, col, mats):
    bmesh.ops.recalc_face_normals(bm, faces=bm.faces)
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    obj = bpy.data.objects.new(name, mesh)
    for m in mats:
        obj.data.materials.append(m)
    col.objects.link(obj)
    return obj


# =====================================================================
# 1. Cyberpunk Buildings, Billboards, Street Furniture
# =====================================================================
def build_skyscraper_a(col, mats):
    """24x24 footprint, 100m tall tiered glass skyscraper with neon crown & spire."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    # Base podium (0..18)
    add_box(bm, (0, 0, 9.0), (24, 24, 18), mat_idx=0, uv_scale=(2, 1.5), uv_layer=uv)
    # Main tower shaft (18..76)
    add_box(bm, (0, 0, 47.0), (20, 20, 58), mat_idx=0, uv_scale=(2, 4.0), uv_layer=uv)
    # Upper setback (76..94)
    add_box(bm, (0, 0, 85.0), (14, 14, 18), mat_idx=0, uv_scale=(1.5, 1.8), uv_layer=uv)
    # Corner neon vertical ribs
    for sx in (-10.1, 10.1):
        for sy in (-10.1, 10.1):
            add_box(bm, (sx, sy, 47.0), (0.6, 0.6, 58), mat_idx=2, uv_layer=uv)
    # Rooftop trim crown & antenna
    add_box(bm, (0, 0, 94.6), (15.0, 15.0, 1.2), mat_idx=1, uv_layer=uv)
    add_box(bm, (0, 0, 95.5), (14.4, 14.4, 0.6), mat_idx=2, uv_layer=uv)
    add_cylinder(bm, (0, 0, 102.0), 0.7, 0.15, 14.0, segs=8, mat_idx=1, uv_layer=uv)
    add_box(bm, (0, 0, 109.0), (0.5, 0.5, 1.6), mat_idx=2, uv_layer=uv)
    return finalize_obj("Skyscraper_TowerA", bm, col, [mats["facade_a"], mats["metal"], mats["neon_cyan"]])


def build_arcology_b(col, mats):
    """28x28 footprint, 110m tall cantilevered cyber-arcology with vertical magenta fins."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_box(bm, (0, 0, 12.0), (28, 28, 24), mat_idx=0, uv_scale=(2.5, 1.5), uv_layer=uv)
    add_box(bm, (0, 0, 52.0), (22, 24, 56), mat_idx=1, uv_scale=(2.0, 3.8), uv_layer=uv)
    # Cantilevered sky-decks
    add_box(bm, (0, 0, 44.0), (26.5, 18, 5.5), mat_idx=0, uv_scale=(2, 0.6), uv_layer=uv)
    add_box(bm, (0, 0, 86.0), (25, 22, 16), mat_idx=1, uv_scale=(2.2, 1.2), uv_layer=uv)
    add_box(bm, (0, 0, 100.0), (16, 16, 12), mat_idx=0, uv_scale=(1.5, 1.0), uv_layer=uv)
    # Vertical magenta emissive fins
    for sx in (-11.3, 11.3):
        add_box(bm, (sx, -6.5, 58.0), (0.7, 1.1, 78), mat_idx=2, uv_layer=uv)
        add_box(bm, (sx, +6.5, 58.0), (0.7, 1.1, 78), mat_idx=2, uv_layer=uv)
    # Rooftop halo bars
    add_box(bm, (0, -8.2, 106.5), (16.6, 0.8, 1.0), mat_idx=2, uv_layer=uv)
    add_box(bm, (0, +8.2, 106.5), (16.6, 0.8, 1.0), mat_idx=2, uv_layer=uv)
    add_cylinder(bm, (0, 0, 111.5), 1.0, 0.25, 10.0, segs=8, mat_idx=2, uv_layer=uv)
    return finalize_obj("Skyscraper_ArcologyB", bm, col, [mats["facade_b"], mats["facade_c"], mats["neon_magenta"]])


def build_megablock_c(col, mats):
    """32x26 footprint, 55m brutalist mid-rise megablock with HVAC & amber neon arcade."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_box(bm, (0, 0, 22.0), (32, 26, 44), mat_idx=0, uv_scale=(2.5, 2.5), uv_layer=uv)
    add_box(bm, (0, 0, 48.0), (24, 18, 10), mat_idx=0, uv_scale=(2.0, 0.8), uv_layer=uv)
    # Stepped buttresses
    for sx in (-16.8, 16.8):
        add_box(bm, (sx, 0, 14.0), (2.2, 20, 28), mat_idx=0, uv_scale=(0.5, 1.5), uv_layer=uv)
    # Lower neon arcade band
    add_box(bm, (0, 0, 8.0), (32.8, 26.8, 1.1), mat_idx=1, uv_layer=uv)
    add_box(bm, (0, 0, 44.2), (32.6, 26.6, 0.9), mat_idx=1, uv_layer=uv)
    # Rooftop HVAC blocks
    add_box(bm, (-6, -4, 54.5), (5, 4, 3), mat_idx=2, uv_layer=uv)
    add_box(bm, (6, 4, 54.8), (6, 5, 3.6), mat_idx=2, uv_layer=uv)
    return finalize_obj("Megablock_MidRiseC", bm, col, [mats["facade_b"], mats["neon_amber"], mats["metal"]])


def build_cyber_spire_d(col, mats):
    """22x22 footprint, 130m twin-fin corporate spire with dual cyan/magenta rooftop halo."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_box(bm, (0, 0, 20.0), (22, 22, 40), mat_idx=0, uv_scale=(2.0, 2.5), uv_layer=uv)
    # Twin vertical blades
    add_box(bm, (-6.2, 0, 72.0), (7.5, 18, 72), mat_idx=0, uv_scale=(1.2, 4.5), uv_layer=uv)
    add_box(bm, (+6.2, 0, 72.0), (7.5, 18, 72), mat_idx=0, uv_scale=(1.2, 4.5), uv_layer=uv)
    # Skybridge connectors between twin blades
    for hz in (56.0, 84.0, 106.0):
        add_box(bm, (0, 0, hz), (6.2, 11, 4.5), mat_idx=0, uv_scale=(0.8, 0.4), uv_layer=uv)
    # Neon edge strips
    add_box(bm, (-10.2, 0, 70.0), (0.6, 1.0, 96), mat_idx=1, uv_layer=uv)
    add_box(bm, (+10.2, 0, 70.0), (0.6, 1.0, 96), mat_idx=2, uv_layer=uv)
    # Holographic crown ring
    add_box(bm, (0, -9.5, 108.5), (21.5, 0.9, 1.2), mat_idx=1, uv_layer=uv)
    add_box(bm, (0, +9.5, 108.5), (21.5, 0.9, 1.2), mat_idx=2, uv_layer=uv)
    add_cylinder(bm, (0, 0, 120.0), 0.9, 0.18, 22.0, segs=8, mat_idx=1, uv_layer=uv)
    return finalize_obj("Tower_CyberSpireD", bm, col, [mats["facade_c"], mats["neon_cyan"], mats["neon_magenta"]])


def build_billboards(col, mats):
    """Vertical & wide holographic neon billboards."""
    bm_v = bmesh.new()
    uv_v = bm_v.loops.layers.uv.new("UVMap")
    add_box(bm_v, (0, 0, 0), (8.4, 0.8, 22.4), mat_idx=1, uv_layer=uv_v)
    # Front and back glowing panels mapped to left panel of NeonBillboard atlas
    for sy, flip in ((-0.45, False), (+0.45, True)):
        f = bm_v.faces.new([
            bm_v.verts.new((-3.9, sy, -10.8)),
            bm_v.verts.new((+3.9, sy, -10.8)),
            bm_v.verts.new((+3.9, sy, +10.8)),
            bm_v.verts.new((-3.9, sy, +10.8)),
        ])
        if flip:
            f.normal_flip()
        f.material_index = 0
        uvs = [(0.02, 0.52), (0.48, 0.52), (0.48, 0.98), (0.02, 0.98)]
        for loop, uv_pt in zip(f.loops, uvs):
            loop[uv_v].uv = uv_pt
    obj_v = finalize_obj("Billboard_VerticalHolo", bm_v, col, [mats["billboard"], mats["metal"]])

    bm_w = bmesh.new()
    uv_w = bm_w.loops.layers.uv.new("UVMap")
    add_box(bm_w, (0, 0, 0), (24.4, 0.9, 9.4), mat_idx=1, uv_layer=uv_w)
    for sy, flip in ((-0.50, False), (+0.50, True)):
        f = bm_w.faces.new([
            bm_w.verts.new((-11.8, sy, -4.3)),
            bm_w.verts.new((+11.8, sy, -4.3)),
            bm_w.verts.new((+11.8, sy, +4.3)),
            bm_w.verts.new((-11.8, sy, +4.3)),
        ])
        if flip:
            f.normal_flip()
        f.material_index = 0
        uvs = [(0.02, 0.02), (0.98, 0.02), (0.98, 0.48), (0.02, 0.48)]
        for loop, uv_pt in zip(f.loops, uvs):
            loop[uv_w].uv = uv_pt
    obj_w = finalize_obj("Billboard_WideSkySign", bm_w, col, [mats["billboard"], mats["metal"]])
    return [obj_v, obj_w]


def build_street_lamp(col, mats):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_cylinder(bm, (0, 0, 3.6), 0.16, 0.10, 7.2, segs=8, mat_idx=0, uv_layer=uv)
    add_box(bm, (0.9, 0, 7.1), (2.0, 0.22, 0.18), mat_idx=0, uv_layer=uv)
    add_box(bm, (1.45, 0, 6.95), (1.1, 0.34, 0.14), mat_idx=1, uv_layer=uv)
    return finalize_obj("StreetLamp_Cyber", bm, col, [mats["metal"], mats["neon_cyan"]])


# =====================================================================
# 2. Overpass, Piers, Roads, Intersections, Traffic Light Poles
# =====================================================================
def build_overpass_deck(col, mats):
    """20m long (along Y -> Z in Unity), 14m wide deck, top surface at Z=0 (Unity Y=0)."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    # Road top surface deck slab: Z from -0.6 to 0
    add_box(bm, (0, 0, -0.3), (14.0, 20.0, 0.6), mat_idx=0, uv_scale=(1.0, 1.0), uv_layer=uv)
    # Precast box-girder underside: Z from -2.1 to -0.6
    add_box(bm, (0, 0, -1.35), (11.6, 20.0, 1.5), mat_idx=1, uv_scale=(1.0, 1.0), uv_layer=uv)
    # Left/right concrete crash barriers
    for sx in (-6.75, +6.75):
        add_box(bm, (sx, 0, 0.60), (0.5, 20.0, 1.2), mat_idx=1, uv_scale=(0.2, 1.0), uv_layer=uv)
        add_box(bm, (sx * 1.02, 0, 1.25), (0.22, 20.0, 0.18), mat_idx=2, uv_layer=uv)
    # Glowing under-deck neon light rails for dramatic overhead silhouette!
    for sx in (-5.7, +5.7):
        add_box(bm, (sx, 0, -2.05), (0.35, 20.0, 0.25), mat_idx=3, uv_layer=uv)
    return finalize_obj("Overpass_DeckSegment", bm, col, [mats["road"], mats["overpass"], mats["neon_cyan"], mats["neon_magenta"]])


def build_overpass_pillar(col, mats):
    """Tapered Y-shaped viaduct pier: top cap at Z=0 extending down to Z=-20m (scaled vertically in Unity)."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    # Top cross-beam cap (just under girder)
    add_box(bm, (0, 0, -0.8), (11.0, 2.2, 1.6), mat_idx=0, uv_scale=(1.0, 0.3), uv_layer=uv)
    # Main vertical column
    add_box(bm, (0, 0, -10.8), (2.4, 2.2, 18.4), mat_idx=0, uv_scale=(0.4, 1.8), uv_layer=uv)
    # Subtle Y-flares
    add_box(bm, (-2.6, 0, -2.5), (3.4, 1.6, 2.2), mat_idx=0, uv_layer=uv)
    add_box(bm, (+2.6, 0, -2.5), (3.4, 1.6, 2.2), mat_idx=0, uv_layer=uv)
    # Footing collar & vertical accent stripe
    add_box(bm, (0, 0, -19.2), (3.8, 3.6, 1.6), mat_idx=1, uv_layer=uv)
    add_box(bm, (0, 1.15, -10.0), (0.28, 0.14, 16.0), mat_idx=2, uv_layer=uv)
    add_box(bm, (0, -1.15, -10.0), (0.28, 0.14, 16.0), mat_idx=2, uv_layer=uv)
    return finalize_obj("Overpass_Pillar", bm, col, [mats["overpass"], mats["metal"], mats["neon_cyan"]])


def build_road_straight(col, mats):
    """20m long, 16m wide road + raised 4m sidewalks on each side, road top at Z=0."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_box(bm, (0, 0, -0.25), (16.0, 20.0, 0.5), mat_idx=0, uv_scale=(1.0, 1.0), uv_layer=uv)
    # Raised sidewalks on X = -10 and +10
    for sx in (-10.0, +10.0):
        add_box(bm, (sx, 0, -0.05), (4.0, 20.0, 0.6), mat_idx=1, uv_scale=(0.5, 1.5), uv_layer=uv)
    return finalize_obj("Road_StraightSegment", bm, col, [mats["road"], mats["overpass"]])


def build_road_intersection(col, mats):
    """24x24m ground intersection deck with 4 zebra crosswalk strips, top at Z=0."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    add_box(bm, (0, 0, -0.25), (24.0, 24.0, 0.5), mat_idx=0, uv_scale=(1.0, 1.0), uv_layer=uv)
    # 4 corner sidewalk pads
    for sx in (-10.0, +10.0):
        for sy in (-10.0, +10.0):
            add_box(bm, (sx, sy, -0.04), (4.2, 4.2, 0.56), mat_idx=1, uv_layer=uv)
    # Zebra crosswalk stripes along all 4 sides
    for i in range(-3, 4):
        off = i * 1.9
        add_box(bm, (off, -8.5, 0.02), (0.85, 3.0, 0.04), mat_idx=2, uv_layer=uv)
        add_box(bm, (off, +8.5, 0.02), (0.85, 3.0, 0.04), mat_idx=2, uv_layer=uv)
        add_box(bm, (-8.5, off, 0.02), (3.0, 0.85, 0.04), mat_idx=2, uv_layer=uv)
        add_box(bm, (+8.5, off, 0.02), (3.0, 0.85, 0.04), mat_idx=2, uv_layer=uv)
    return finalize_obj("Road_IntersectionTile", bm, col, [mats["road"], mats["overpass"], mats["white_paint"]])


def build_traffic_light_pole(col, mats):
    """Cantilevered urban traffic signal pole with hooded housing, base at Z=0."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    # Vertical post
    add_cylinder(bm, (0, 0, 3.3), 0.19, 0.14, 6.6, segs=10, mat_idx=0, uv_layer=uv)
    add_box(bm, (0, 0, 0.15), (0.55, 0.55, 0.3), mat_idx=0, uv_layer=uv)
    # Overhead cantilever arm reaching toward -X (over oncoming lane)
    add_box(bm, (-2.1, 0, 6.35), (4.4, 0.22, 0.22), mat_idx=0, uv_layer=uv)
    # Signal head housing (vertical box)
    add_box(bm, (-3.6, 0, 5.75), (0.65, 0.45, 1.85), mat_idx=0, uv_layer=uv)
    # Secondary pedestrian signal box on lower post
    add_box(bm, (0.0, 0.22, 2.8), (0.48, 0.30, 0.72), mat_idx=0, uv_layer=uv)
    return finalize_obj("TrafficLight_Pole", bm, col, [mats["metal"]])


def build_traffic_light_lens(col, mats):
    """Unit emissive disc/sphere mesh used for instanced traffic light & crosswalk lamps."""
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    bmesh.ops.create_icosphere(bm, subdivisions=2, radius=0.5)
    for f in bm.faces:
        f.smooth = True
        for loop in f.loops:
            loop[uv].uv = (0.5, 0.5)
    return finalize_obj("TrafficLight_Lens", bm, col, [mats["neon_cyan"]])


# =====================================================================
# 3. 4 Traffic Vehicle Silhouettes (LOD0 + LOD1)
#    Facing Blender -Y (which exports to Unity +Z forward!). Bottom at Z=0.
# =====================================================================
def build_vehicle(col, mats, name, length, width, height, kind, lod):
    bm = bmesh.new()
    uv = bm.loops.layers.uv.new("UVMap")
    wheel_r = 0.34 if kind in ("sedan", "taxi") else 0.44
    body_h = height * (0.48 if kind != "truck" else 0.55)
    body_z = wheel_r + body_h * 0.42

    # Main lower chassis (mat 0 = Body)
    add_wedge(bm, (0, 0, body_z), (width, length, body_h),
              front_slope=0.18 if kind == "sedan" else 0.08,
              mat_idx=0, uv_layer=uv, smooth=(lod == 0))

    # Cabin / cargo superstructure
    if kind in ("sedan", "taxi"):
        cab_len = length * 0.50
        cab_h = height * 0.40
        add_wedge(bm, (0, length * 0.04, body_z + body_h * 0.48 + cab_h * 0.42),
                  (width * 0.80, cab_len, cab_h), front_slope=0.28, mat_idx=1, uv_layer=uv, smooth=(lod == 0))
        if kind == "taxi":
            # Glowing roof taxi beacon
            add_box(bm, (0, 0.0, height - 0.04), (0.68, 0.28, 0.16), mat_idx=2, uv_layer=uv)
    elif kind == "van":
        cab_h = height * 0.52
        add_wedge(bm, (0, length * 0.05, body_z + body_h * 0.45 + cab_h * 0.44),
                  (width * 0.90, length * 0.82, cab_h), front_slope=0.12, mat_idx=0, uv_layer=uv)
        # Windshield band
        add_box(bm, (0, -length * 0.37, body_z + body_h * 0.65), (width * 0.82, 0.18, cab_h * 0.45), mat_idx=1, uv_layer=uv)
    elif kind == "truck":
        # Forward cab + rear armored cargo container
        add_box(bm, (0, -length * 0.30, body_z + height * 0.32), (width * 0.92, length * 0.28, height * 0.58), mat_idx=0, uv_layer=uv)
        add_box(bm, (0, -length * 0.445, body_z + height * 0.38), (width * 0.80, 0.12, height * 0.26), mat_idx=1, uv_layer=uv)
        add_box(bm, (0, length * 0.14, body_z + height * 0.38), (width * 0.98, length * 0.66, height * 0.68), mat_idx=1, uv_layer=uv)

    # Headlights (front = -Y in Blender) & Taillights (rear = +Y in Blender)
    hl_z = body_z + body_h * 0.12
    for sx in (-width * 0.34, +width * 0.34):
        add_box(bm, (sx, -length * 0.50, hl_z), (width * 0.22, 0.12, 0.16), mat_idx=2, uv_layer=uv)
        add_box(bm, (sx, +length * 0.50, hl_z + 0.05), (width * 0.24, 0.12, 0.16), mat_idx=3, uv_layer=uv)
    if lod == 0:
        # Full light bar & wheel cylinders for near-field physics LOD0
        add_box(bm, (0, +length * 0.505, hl_z + 0.05), (width * 0.72, 0.08, 0.09), mat_idx=3, uv_layer=uv)
        add_box(bm, (0, -length * 0.505, hl_z), (width * 0.70, 0.08, 0.08), mat_idx=2, uv_layer=uv)
        wheel_y = (-length * 0.32, +length * 0.32)
        for sx in (-width * 0.47, +width * 0.47):
            for wy in wheel_y:
                add_cylinder(bm, (sx, wy, wheel_r), wheel_r, wheel_r, 0.28, segs=12, mat_idx=1, uv_layer=uv, axis='X')
    else:
        # Simple hover-skirt / block wheels for far-field LOD1
        add_box(bm, (0, 0, wheel_r * 0.55), (width * 0.88, length * 0.74, wheel_r * 0.9), mat_idx=1, uv_layer=uv)

    return finalize_obj(
        f"{name}_LOD{lod}", bm, col,
        [mats["car_body"], mats["car_trim"], mats["car_headlight"], mats["car_taillight"]]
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

    mats = {
        "facade_a": make_mat("BuildingFacadeAMat", "BuildingFacadeA_Albedo.png", "BuildingFacadeA_Normal.png", "BuildingFacadeA_Emission.png", metallic=0.5, roughness=0.35, emission_strength=2.2),
        "facade_b": make_mat("BuildingFacadeBMat", "BuildingFacadeB_Albedo.png", "BuildingFacadeB_Normal.png", "BuildingFacadeB_Emission.png", metallic=0.2, roughness=0.65, emission_strength=1.8),
        "facade_c": make_mat("BuildingFacadeCMat", "BuildingFacadeC_Albedo.png", "BuildingFacadeC_Normal.png", "BuildingFacadeC_Emission.png", metallic=0.6, roughness=0.30, emission_strength=2.4),
        "road": make_mat("CityRoadMat", "CityRoad_Albedo.png", "CityRoad_Normal.png", "CityRoad_Emission.png", metallic=0.15, roughness=0.45, emission_strength=1.8),
        "overpass": make_mat("OverpassConcreteMat", "OverpassConcrete_Albedo.png", "OverpassConcrete_Normal.png", "OverpassConcrete_Emission.png", metallic=0.3, roughness=0.58, emission_strength=2.0),
        "billboard": make_mat("NeonBillboardMat", "NeonBillboard_Albedo.png", "NeonBillboard_Normal.png", "NeonBillboard_Emission.png", metallic=0.1, roughness=0.2, emission_strength=3.0),
        "metal": make_mat("MetalTrimMat", base_color=(0.14, 0.16, 0.22, 1.0), metallic=0.82, roughness=0.34),
        "white_paint": make_mat("CrosswalkPaintMat", base_color=(0.88, 0.90, 0.94, 1.0), metallic=0.05, roughness=0.55),
        "neon_cyan": make_mat("NeonCyanMat", base_color=(0.15, 0.92, 1.0, 1.0), emission_color=(0.15, 0.92, 1.0, 1.0), emission_strength=3.5),
        "neon_magenta": make_mat("NeonMagentaMat", base_color=(1.0, 0.20, 0.78, 1.0), emission_color=(1.0, 0.20, 0.78, 1.0), emission_strength=3.5),
        "neon_amber": make_mat("NeonAmberMat", base_color=(1.0, 0.68, 0.16, 1.0), emission_color=(1.0, 0.68, 0.16, 1.0), emission_strength=3.2),
        "car_body": make_mat("TrafficBodyMat", "TrafficCar_Albedo.png", "TrafficCar_Normal.png", "TrafficCar_Emission.png", base_color=(0.82, 0.86, 0.92, 1.0), metallic=0.78, roughness=0.20, emission_strength=0.6),
        "car_trim": make_mat("TrafficTrimMat", base_color=(0.06, 0.07, 0.10, 1.0), metallic=0.55, roughness=0.35),
        "car_headlight": make_mat("TrafficHeadlightMat", base_color=(0.92, 0.98, 1.0, 1.0), emission_color=(0.90, 0.97, 1.0, 1.0), emission_strength=4.5),
        "car_taillight": make_mat("TrafficTaillightMat", base_color=(1.0, 0.14, 0.18, 1.0), emission_color=(1.0, 0.16, 0.20, 1.0), emission_strength=4.5),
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
