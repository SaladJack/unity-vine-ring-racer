#!/usr/bin/env python3
"""
Sky Garden art pass for the Anti-Gravity Vine Ring racer.

Keeps the existing drivable FBX meshes (RoadDeck, Guardrails, RollerCoasterLoops,
ShortcutBridges, JumpRamps, BoostPads) so AI autopilot physics stay intact, then
rebuilds decorative scenery as a sunny nature-and-machinery sky garden:
giant vines, floating islands, bronze/teal mechanical rings, foliage, and a
restyled hover racer.

Imported Unity FBX coordinates in Blender are (ux, uz, uy).
"""
from __future__ import annotations

import math
import os
import random

import bmesh
import bpy
from mathutils import Matrix, Vector

ROOT = os.path.abspath(os.path.join(os.path.dirname(__file__), ".."))
MODELS_DIR = os.path.join(ROOT, "UnityProject", "Assets", "Models", "RingRace")
BLEND_OUT = os.path.join(ROOT, "BlenderAssets", "SkyGardenScene.blend")
ENV_FBX = os.path.join(MODELS_DIR, "VineRingEnvironment.fbx")
SCENERY_FBX = os.path.join(MODELS_DIR, "SkyGardenScenery.fbx")
RACER_FBX = os.path.join(MODELS_DIR, "HoverRacer.fbx")
PREVIEW_PNG = os.path.join(ROOT, "BlenderAssets", "sky_garden_blender_preview.png")
RACER_CHECK_PNG = os.path.join(ROOT, "BlenderAssets", "racer_blender_check.png")

BASE_RADIUS = 150.0
SAMPLE_COUNT = 240
RNG = random.Random(27)

KEEP_MESHES = {
    "RoadDeck",
    "Guardrails",
    "RollerCoasterLoops",
    "ShortcutBridges",
    "JumpRamps",
    "BoostPads",
    "ForkSignposts",
    "StartGantry",
    "ShortcutBridgeDetails",
    "RollerCoasterLoopTrusses",
}

REPLACE_MESHES = {
    "VineTrunksAndRoots",
    "MegastructureRing",
    "RingCenterCore",
    "OrbitalStarfield",
}


def repeat01(t):
    r = math.fmod(t, 1.0)
    return r + 1.0 if r < 0.0 else r


def eval_position_u(t):
    u = repeat01(t)
    theta = u * math.pi * 2.0 - math.pi * 0.5
    r = BASE_RADIUS + 12.0 * math.sin(4.0 * theta + 0.3) + 6.0 * math.cos(6.0 * theta - 0.5)
    z = 26.0 * math.sin(3.0 * theta) + 14.0 * math.cos(5.0 * theta + 0.6) + 7.0 * math.sin(7.0 * theta - 0.4)
    return Vector((r * math.cos(theta), r * math.sin(theta), z))


def u_to_imported(v):
    """Unity Y-up (ux, uy, uz) -> imported FBX Blender space (ux, uz, uy)."""
    return Vector((v.x, v.z, v.y))


def eval_frame_u(t):
    u = repeat01(t)
    eps = 1e-4
    pos = eval_position_u(u)
    tangent = (eval_position_u(u + eps) - eval_position_u(u - eps)).normalized()
    radial = Vector((pos.x, pos.y, 0.0))
    gravity = radial.normalized() if radial.length_squared > 1e-8 else Vector((0.0, -1.0, 0.0))
    inward = -gravity
    normal = inward - tangent * inward.dot(tangent)
    if normal.length_squared < 1e-6:
        normal = tangent.cross(Vector((0.0, 0.0, 1.0)))
    normal.normalize()
    right = tangent.cross(normal).normalized()
    return pos, tangent, normal, right, gravity


def imported_frame(t):
    pos, tangent, normal, right, gravity = eval_frame_u(t)
    return (
        u_to_imported(pos),
        u_to_imported(tangent).normalized(),
        u_to_imported(normal).normalized(),
        u_to_imported(right).normalized(),
        u_to_imported(gravity).normalized(),
    )


def ensure_mat(name, color, emission=None, metallic=0.1, roughness=0.45):
    mat = bpy.data.materials.get(name)
    if mat is None:
        mat = bpy.data.materials.new(name)
    mat.use_nodes = True
    bsdf = mat.node_tree.nodes.get("Principled BSDF")
    if bsdf:
        bsdf.inputs["Base Color"].default_value = (*color, 1.0)
        bsdf.inputs["Metallic"].default_value = metallic
        bsdf.inputs["Roughness"].default_value = roughness
        if emission is not None and "Emission Color" in bsdf.inputs:
            bsdf.inputs["Emission Color"].default_value = (*emission, 1.0)
            if "Emission Strength" in bsdf.inputs:
                bsdf.inputs["Emission Strength"].default_value = 4.0
    mat.diffuse_color = (*color, 1.0)
    return mat


def new_mesh_object(name, bm, materials):
    mesh = bpy.data.meshes.new(name)
    bm.to_mesh(mesh)
    bm.free()
    mesh.update()
    obj = bpy.data.objects.new(name, mesh)
    bpy.context.scene.collection.objects.link(obj)
    for mat in materials:
        obj.data.materials.append(mat)
    for poly in obj.data.polygons:
        poly.use_smooth = True
    return obj


def add_tube(bm, points, radius, segments=8, cap=True):
    if len(points) < 2:
        return
    rings = []
    for i, p in enumerate(points):
        if i == 0:
            tangent = (points[1] - points[0]).normalized()
        elif i == len(points) - 1:
            tangent = (points[-1] - points[-2]).normalized()
        else:
            tangent = (points[i + 1] - points[i - 1]).normalized()
        up = Vector((0.0, 0.0, 1.0))
        if abs(tangent.dot(up)) > 0.92:
            up = Vector((1.0, 0.0, 0.0))
        side = tangent.cross(up).normalized()
        up2 = side.cross(tangent).normalized()
        ring = []
        for s in range(segments):
            ang = (s / segments) * math.tau
            offset = (side * math.cos(ang) + up2 * math.sin(ang)) * radius
            ring.append(bm.verts.new(p + offset))
        rings.append(ring)
    for i in range(len(rings) - 1):
        for s in range(segments):
            v0 = rings[i][s]
            v1 = rings[i][(s + 1) % segments]
            v2 = rings[i + 1][(s + 1) % segments]
            v3 = rings[i + 1][s]
            bm.faces.new((v0, v1, v2, v3))
    if cap:
        bm.faces.new(list(reversed(rings[0])))
        bm.faces.new(rings[-1])


def add_ico(bm, center, radius, subdiv=1):
    geom = bmesh.ops.create_icosphere(bm, subdivisions=subdiv, radius=radius, matrix=Matrix.Translation(center))
    return geom


def add_uv_sphere(bm, center, scale, segments=12, rings=8):
    geom = bmesh.ops.create_uvsphere(
        bm,
        u_segments=segments,
        v_segments=rings,
        radius=1.0,
        matrix=Matrix.Translation(center) @ Matrix.Diagonal((scale.x, scale.y, scale.z, 1.0)),
    )
    return geom


def add_cylinder(bm, center, radius, depth, axis="Z", segments=12):
    rot = Matrix.Identity(4)
    if axis == "X":
        rot = Matrix.Rotation(math.pi * 0.5, 4, "Y")
    elif axis == "Y":
        rot = Matrix.Rotation(math.pi * 0.5, 4, "X")
    bmesh.ops.create_cone(
        bm,
        cap_ends=True,
        cap_tris=False,
        segments=segments,
        radius1=radius,
        radius2=radius,
        depth=depth,
        matrix=Matrix.Translation(center) @ rot,
    )


def add_torus(bm, center, normal, major, minor, major_seg=36, minor_seg=10):
    normal = normal.normalized()
    up = Vector((0.0, 0.0, 1.0))
    if abs(normal.dot(up)) > 0.92:
        up = Vector((1.0, 0.0, 0.0))
    side = normal.cross(up).normalized()
    up2 = side.cross(normal).normalized()
    rings = []
    for i in range(major_seg):
        ang = (i / major_seg) * math.tau
        radial = side * math.cos(ang) + up2 * math.sin(ang)
        ring_center = center + radial * major
        ring = []
        for j in range(minor_seg):
            bang = (j / minor_seg) * math.tau
            offset = radial * math.cos(bang) * minor + normal * math.sin(bang) * minor
            ring.append(bm.verts.new(ring_center + offset))
        rings.append(ring)
    for i in range(major_seg):
        nxt = rings[(i + 1) % major_seg]
        cur = rings[i]
        for j in range(minor_seg):
            v0 = cur[j]
            v1 = cur[(j + 1) % minor_seg]
            v2 = nxt[(j + 1) % minor_seg]
            v3 = nxt[j]
            bm.faces.new((v0, v1, v2, v3))


def restyle_kept_materials():
    palette = {
        "RoadDeckMat": ((0.86, 0.88, 0.84), None, 0.08, 0.38),
        "VineBarkMat": ((0.28, 0.42, 0.18), None, 0.02, 0.72),
        "MetalTrussMat": ((0.62, 0.46, 0.24), None, 0.78, 0.32),
        "BoostPadMat": ((0.18, 0.82, 0.78), (0.15, 0.95, 0.88), 0.2, 0.28),
        "JumpRampMat": ((0.92, 0.74, 0.28), (1.0, 0.72, 0.18), 0.25, 0.3),
        "GuideLightMat": ((0.22, 0.86, 0.82), (0.2, 1.0, 0.92), 0.05, 0.22),
        "ShortcutGlowMat": ((0.28, 0.92, 0.48), (0.2, 1.0, 0.45), 0.05, 0.22),
        "CoreGlowMat": ((1.0, 0.84, 0.38), (1.0, 0.78, 0.22), 0.08, 0.2),
    }
    for name, (color, emission, metallic, roughness) in palette.items():
        ensure_mat(name, color, emission, metallic, roughness)


def delete_replaced_meshes():
    for name in list(REPLACE_MESHES):
        obj = bpy.data.objects.get(name)
        if obj is not None:
            bpy.data.objects.remove(obj, do_unlink=True)


def build_giant_vines(mats):
    bm = bmesh.new()
    for vine_i, phase in enumerate((0.00, 0.13, 0.27, 0.41, 0.56, 0.70, 0.84)):
        pts = []
        radius = 7.2 - vine_i * 0.28
        for i in range(SAMPLE_COUNT + 1):
            t = i / SAMPLE_COUNT
            pos, _tan, _n, right, gravity = imported_frame(t + phase)
            wobble = math.sin((t + phase) * math.tau * 4.0 + vine_i) * 4.2
            pts.append(pos + gravity * (13.5 + vine_i * 1.1) + right * wobble)
        add_tube(bm, pts, radius, segments=10, cap=True)

        # Secondary curling tendrils that stay outside the racing line.
        for k in range(12):
            t = (k / 12.0 + phase) % 1.0
            pos, tan, _n, right, gravity = imported_frame(t)
            start = pos + gravity * 14.0 + right * math.sin(k + vine_i) * 5.0
            curl = []
            for s in range(14):
                u = s / 13.0
                curl.append(
                    start
                    + gravity * (u * 12.0)
                    + right * math.sin(u * math.pi * 2.0 + k) * 5.5
                    + tan * (u * 10.0 - 5.0)
                )
            add_tube(bm, curl, 1.45, segments=6, cap=True)
    return new_mesh_object("VineTrunksAndRoots", bm, [mats["VineBarkMat"]])


def island_center(index, total):
    ang = (index / total) * math.tau + 0.35
    radius = 228.0 + (index % 5) * 26.0
    height = math.sin(index * 1.7) * 86.0
    lateral = math.cos(index * 1.3) * 78.0
    # Imported space: X/Z form the ring plane, Y is Unity Z / lateral.
    return Vector((math.cos(ang) * radius, lateral, math.sin(ang) * radius + height * 0.18))


def build_floating_islands(mats):
    bm = bmesh.new()
    count = 16
    for i in range(count):
        c = island_center(i, count)
        sx = 28.0 + (i % 4) * 7.0
        sy = 22.0 + (i % 3) * 5.0
        sz = 11.0 + (i % 3) * 2.4
        add_uv_sphere(bm, c, Vector((sx, sy, sz)), segments=16, rings=10)
        add_uv_sphere(bm, c + Vector((sx * 0.28, -sy * 0.18, -sz * 0.15)), Vector((sx * 0.55, sy * 0.5, sz * 0.7)), segments=12, rings=8)
        # Underside rock keel
        add_uv_sphere(bm, c + Vector((0.0, 0.0, -sz * 0.72)), Vector((sx * 0.42, sy * 0.42, sz * 1.15)), segments=12, rings=8)
    return new_mesh_object("FloatingIslands", bm, [mats["GardenStoneMat"]])


def build_grass_caps(mats):
    bm = bmesh.new()
    count = 16
    for i in range(count):
        c = island_center(i, count)
        sx = 28.0 + (i % 4) * 7.0
        sy = 22.0 + (i % 3) * 5.0
        sz = 11.0 + (i % 3) * 2.4
        add_uv_sphere(bm, c + Vector((0.0, 0.0, sz * 0.48)), Vector((sx * 0.96, sy * 0.96, sz * 0.34)), segments=14, rings=8)
    return new_mesh_object("GardenGrassCaps", bm, [mats["GardenLeafMat"]])


def build_foliage(mats):
    bm = bmesh.new()
    count = 16
    for i in range(count):
        c = island_center(i, count)
        top = c + Vector((0.0, 0.0, 12.5))
        for k in range(11):
            ox = math.sin(i * 2.1 + k * 0.9) * 12.5
            oy = math.cos(i * 1.4 + k * 0.8) * 10.0
            h = 6.5 + (k % 4) * 2.1
            trunk_base = top + Vector((ox, oy, 0.0))
            add_cylinder(bm, trunk_base + Vector((0.0, 0.0, h * 0.45)), 0.72, h, axis="Z", segments=8)
            canopy = trunk_base + Vector((0.0, 0.0, h + 2.8))
            add_ico(bm, canopy, 4.6 + (k % 3) * 0.8, subdiv=2)
            add_ico(bm, canopy + Vector((2.2, -1.2, 0.7)), 3.1, subdiv=1)
            add_ico(bm, canopy + Vector((-1.8, 1.4, 0.3)), 2.7, subdiv=1)
        # Hanging vines under the island
        for k in range(6):
            start = c + Vector((math.sin(k + i) * 10.0, math.cos(k * 1.3) * 8.0, -9.0))
            pts = []
            for s in range(10):
                u = s / 9.0
                pts.append(start + Vector((math.sin(u * 4 + k) * 2.0, math.cos(u * 3) * 1.6, -u * 22.0)))
            add_tube(bm, pts, 0.42, segments=5, cap=True)
    # Extra canopy clumps along giant vines, still outside the track.
    for i in range(64):
        t = i / 64.0
        pos, _tan, _n, right, gravity = imported_frame(t)
        p = pos + gravity * 18.5 + right * math.sin(i * 1.7) * 7.0
        add_ico(bm, p, 4.2 + (i % 3) * 0.8, subdiv=1)
        add_ico(bm, p + right * 2.4 + gravity * 1.6, 2.8, subdiv=1)
    return new_mesh_object("GardenFoliage", bm, [mats["GardenLeafMat"], mats["VineBarkMat"]])


def build_mechanical_arches(mats):
    bm = bmesh.new()
    for i, t in enumerate((0.02, 0.14, 0.26, 0.38, 0.50, 0.62, 0.74, 0.86)):
        pos, tan, normal, right, _g = imported_frame(t)
        center = pos + normal * 1.2
        add_torus(bm, center, tan, major=13.8, minor=0.72, major_seg=28, minor_seg=8)
        # Bronze pylons beside the track, outside the 15 m deck.
        for side in (-1.0, 1.0):
            base = pos + right * (side * 11.6) - normal * 0.4
            top = base + normal * 9.5
            add_tube(bm, [base, top], 0.55, segments=8, cap=True)
            add_cylinder(bm, top, 1.05, 0.7, axis="Z", segments=10)
        if i % 2 == 0:
            add_torus(bm, center + tan * 2.4, tan, major=12.6, minor=0.28, major_seg=24, minor_seg=6)
    # Outer ceremonial ring around the whole circuit.
    add_torus(bm, Vector((0.0, 0.0, 0.0)), Vector((0.0, 1.0, 0.0)), major=188.0, minor=2.4, major_seg=72, minor_seg=10)
    add_torus(bm, Vector((0.0, 18.0, 0.0)), Vector((0.0, 1.0, 0.0)), major=196.0, minor=0.85, major_seg=64, minor_seg=8)
    return new_mesh_object("MegastructureRing", bm, [mats["GardenBronzeMat"], mats["MetalTrussMat"]])


def build_center_core(mats):
    bm = bmesh.new()
    add_uv_sphere(bm, Vector((0.0, 0.0, 0.0)), Vector((11.0, 11.0, 11.0)), segments=18, rings=12)
    add_torus(bm, Vector((0.0, 0.0, 0.0)), Vector((0.0, 1.0, 0.0)), major=18.0, minor=1.3, major_seg=36, minor_seg=8)
    add_torus(bm, Vector((0.0, 0.0, 0.0)), Vector((1.0, 0.0, 0.0)), major=16.5, minor=0.7, major_seg=32, minor_seg=8)
    add_torus(bm, Vector((0.0, 0.0, 0.0)), Vector((0.0, 0.0, 1.0)), major=15.0, minor=0.55, major_seg=32, minor_seg=8)
    for i in range(8):
        ang = i / 8.0 * math.tau
        p = Vector((math.cos(ang) * 18.0, 0.0, math.sin(ang) * 18.0))
        add_ico(bm, p, 1.6, subdiv=1)
    obj = new_mesh_object("RingCenterCore", bm, [mats["GardenBronzeMat"], mats["CoreGlowMat"]])
    if len(obj.data.polygons) > 0:
        for poly in obj.data.polygons:
            poly.material_index = 1 if poly.center.length < 12.5 else 0
    return obj


def build_garden_motes(mats):
    bm = bmesh.new()
    for i in range(180):
        ang = RNG.random() * math.tau
        radius = 210.0 + RNG.random() * 280.0
        y = (RNG.random() - 0.5) * 260.0
        z = math.sin(ang) * radius * 0.15 + (RNG.random() - 0.5) * 220.0
        p = Vector((math.cos(ang) * radius, y, math.sin(ang) * radius + z * 0.2))
        add_ico(bm, p, 0.55 + RNG.random() * 1.1, subdiv=1)
    return new_mesh_object("OrbitalStarfield", bm, [mats["CoreGlowMat"]])


def build_inner_isles(mats):
    stone = bmesh.new()
    leaf = bmesh.new()
    for i in range(10):
        ang = (i / 10.0) * math.tau + 0.2
        radius = 78.0 + (i % 3) * 10.0
        y = math.sin(i * 1.1) * 36.0
        c = Vector((math.cos(ang) * radius, y, math.sin(ang) * radius))
        sx = 14.0 + (i % 3) * 3.0
        sy = 11.0 + (i % 2) * 2.5
        sz = 6.0
        add_uv_sphere(stone, c, Vector((sx, sy, sz)), segments=12, rings=8)
        add_uv_sphere(stone, c + Vector((0.0, 0.0, -sz * 0.7)), Vector((sx * 0.4, sy * 0.4, sz * 0.95)), segments=10, rings=6)
        add_uv_sphere(leaf, c + Vector((0.0, 0.0, sz * 0.45)), Vector((sx * 0.92, sy * 0.92, sz * 0.32)), segments=12, rings=6)
        for k in range(5):
            ox = math.sin(i + k) * 5.5
            oy = math.cos(i * 0.7 + k) * 4.5
            base = c + Vector((ox, oy, 6.2))
            add_cylinder(leaf, base + Vector((0.0, 0.0, 2.4)), 0.45, 4.6, axis="Z", segments=7)
            add_ico(leaf, base + Vector((0.0, 0.0, 5.6)), 2.8, subdiv=1)
    stone_obj = new_mesh_object("InnerGardenIsles", stone, [mats["GardenStoneMat"]])
    leaf_obj = new_mesh_object("InnerGardenFoliage", leaf, [mats["GardenLeafMat"]])
    return stone_obj, leaf_obj


def build_near_track_gardens(mats):
    bm = bmesh.new()
    for i in range(28):
        t = i / 28.0
        pos, tan, normal, right, gravity = imported_frame(t)
        side = -1.0 if i % 2 == 0 else 1.0
        c = pos + gravity * 18.0 + right * (side * 16.0) + tan * 2.0
        add_uv_sphere(bm, c, Vector((7.5, 6.0, 3.4)), segments=10, rings=6)
        add_uv_sphere(bm, c + Vector((0.0, 0.0, 2.4)), Vector((6.6, 5.4, 1.6)), segments=10, rings=6)
        add_cylinder(bm, c + Vector((0.0, 0.0, 5.2)), 0.4, 4.2, axis="Z", segments=7)
        add_ico(bm, c + Vector((0.0, 0.0, 8.2)), 2.6, subdiv=1)
        add_ico(bm, c + right * 1.8 + Vector((0.0, 0.0, 7.4)), 1.8, subdiv=1)
    return new_mesh_object("NearTrackGardens", bm, [mats["GardenLeafMat"], mats["GardenStoneMat"]])


def build_garden_falls(mats):
    bm = bmesh.new()
    for i in range(10):
        c = island_center(i, 16)
        start = c + Vector((0.0, 0.0, -8.0))
        pts = [start + Vector((math.sin(s) * 0.6, math.cos(s * 0.7) * 0.4, -s * 3.4)) for s in range(10)]
        add_tube(bm, pts, 1.15, segments=7, cap=False)
    return new_mesh_object("GardenWaterfalls", bm, [mats["GardenWaterMat"]])


def export_fbx(path, objects):
    bpy.ops.object.select_all(action="DESELECT")
    for obj in objects:
        if obj is None:
            continue
        obj.select_set(True)
        bpy.context.view_layer.objects.active = obj
    bpy.ops.export_scene.fbx(
        filepath=path,
        use_selection=True,
        axis_forward="-Z",
        axis_up="Y",
        use_space_transform=True,
        apply_unit_scale=True,
        mesh_smooth_type="FACE",
        use_mesh_modifiers=True,
        path_mode="AUTO",
    )


def build_hover_racer():
    bpy.ops.wm.read_factory_settings(use_empty=True)
    mats = {
        "BodyPaint": ensure_mat("BodyPaint", (0.78, 0.16, 0.18), metallic=0.72, roughness=0.22),
        "CarbonTrim": ensure_mat("CarbonTrim", (0.10, 0.12, 0.13), metallic=0.45, roughness=0.48),
        "CanopyGlass": ensure_mat("CanopyGlass", (0.08, 0.16, 0.18), metallic=0.12, roughness=0.06),
        "HeadlightLED": ensure_mat("HeadlightLED", (0.92, 0.98, 1.0), emission=(0.8, 0.95, 1.0), metallic=0.05, roughness=0.12),
        "ThrusterGlow": ensure_mat("ThrusterGlow", (0.22, 0.94, 0.88), emission=(0.2, 1.0, 0.9), metallic=0.0, roughness=0.18),
    }
    bm = bmesh.new()
    # Imported racer space: +Y forward, +Z up, matching existing HoverRacer.fbx.
    add_uv_sphere(bm, Vector((0.0, 0.15, 0.52)), Vector((0.92, 2.15, 0.38)), segments=16, rings=10)
    add_uv_sphere(bm, Vector((0.0, 0.55, 0.78)), Vector((0.62, 0.95, 0.28)), segments=14, rings=8)  # canopy
    add_uv_sphere(bm, Vector((0.0, -1.55, 0.58)), Vector((0.78, 0.72, 0.30)), segments=12, rings=8)
    # Side pods / hover nacelles
    for side in (-1.0, 1.0):
        add_uv_sphere(bm, Vector((side * 0.95, 0.05, 0.42)), Vector((0.28, 1.55, 0.22)), segments=12, rings=8)
        add_cylinder(bm, Vector((side * 0.95, -1.85, 0.46)), 0.22, 0.55, axis="Y", segments=10)
        add_cylinder(bm, Vector((side * 0.42, -2.15, 0.50)), 0.18, 0.42, axis="Y", segments=10)
    # Nose and rear wing
    add_uv_sphere(bm, Vector((0.0, 2.05, 0.46)), Vector((0.38, 0.42, 0.16)), segments=10, rings=6)
    add_cylinder(bm, Vector((0.0, -1.95, 0.92)), 0.08, 1.55, axis="X", segments=8)
    add_uv_sphere(bm, Vector((0.0, 1.55, 0.58)), Vector((0.18, 0.12, 0.10)), segments=8, rings=6)
    add_uv_sphere(bm, Vector((0.42, 1.55, 0.58)), Vector((0.12, 0.10, 0.08)), segments=8, rings=6)
    add_uv_sphere(bm, Vector((-0.42, 1.55, 0.58)), Vector((0.12, 0.10, 0.08)), segments=8, rings=6)

    obj = new_mesh_object("HoverRacer", bm, [
        mats["BodyPaint"],
        mats["CarbonTrim"],
        mats["CanopyGlass"],
        mats["HeadlightLED"],
        mats["ThrusterGlow"],
    ])
    for poly in obj.data.polygons:
        c = poly.center
        if c.y > 1.35 and abs(c.x) < 0.55 and c.z > 0.45:
            poly.material_index = 3  # headlights
        elif c.y < -1.7:
            poly.material_index = 4  # thrusters
        elif c.z > 0.78 and abs(c.y) < 1.1:
            poly.material_index = 2  # canopy
        elif abs(c.x) > 0.78 or c.z < 0.32:
            poly.material_index = 1  # carbon
        else:
            poly.material_index = 0
    # Subdivision for a smoother garden racer, then apply so Unity gets the dense mesh.
    sub = obj.modifiers.new("SmoothGarden", "SUBSURF")
    sub.levels = 2
    sub.render_levels = 2
    bpy.context.view_layer.objects.active = obj
    obj.select_set(True)
    bpy.ops.object.modifier_apply(modifier=sub.name)
    return obj


def setup_preview_world():
    world = bpy.data.worlds.new("SkyGardenWorld")
    bpy.context.scene.world = world
    world.use_nodes = True
    bg = world.node_tree.nodes["Background"]
    bg.inputs[0].default_value = (0.38, 0.72, 0.86, 1.0)
    bg.inputs[1].default_value = 1.15
    sun = bpy.data.objects.new("Sun", bpy.data.lights.new("Sun", "SUN"))
    sun.data.energy = 6.5
    sun.data.color = (1.0, 0.96, 0.86)
    sun.rotation_euler = (math.radians(48.0), math.radians(18.0), math.radians(-30.0))
    bpy.context.scene.collection.objects.link(sun)


def render_preview(path, camera_loc, look_at, lens=32.0):
    cam_data = bpy.data.cameras.new("PreviewCam")
    cam_data.lens = lens
    cam = bpy.data.objects.new("PreviewCam", cam_data)
    bpy.context.scene.collection.objects.link(cam)
    cam.location = camera_loc
    direction = look_at - camera_loc
    cam.rotation_euler = direction.to_track_quat("-Z", "Y").to_euler()
    bpy.context.scene.camera = cam
    scene = bpy.context.scene
    scene.render.engine = "BLENDER_EEVEE"
    scene.render.resolution_x = 1600
    scene.render.resolution_y = 900
    scene.render.filepath = path
    scene.render.image_settings.file_format = "PNG"
    bpy.ops.render.render(write_still=True)


def main():
    os.makedirs(MODELS_DIR, exist_ok=True)
    bpy.ops.wm.read_factory_settings(use_empty=True)
    bpy.ops.import_scene.fbx(filepath=ENV_FBX)

    restyle_kept_materials()
    mats = {
        "RoadDeckMat": bpy.data.materials["RoadDeckMat"],
        "VineBarkMat": ensure_mat("VineBarkMat", (0.22, 0.48, 0.16), metallic=0.02, roughness=0.74),
        "MetalTrussMat": bpy.data.materials["MetalTrussMat"],
        "BoostPadMat": bpy.data.materials["BoostPadMat"],
        "JumpRampMat": bpy.data.materials["JumpRampMat"],
        "GuideLightMat": bpy.data.materials["GuideLightMat"],
        "ShortcutGlowMat": bpy.data.materials["ShortcutGlowMat"],
        "CoreGlowMat": bpy.data.materials["CoreGlowMat"],
        "GardenLeafMat": ensure_mat("GardenLeafMat", (0.18, 0.58, 0.24), metallic=0.0, roughness=0.62),
        "GardenStoneMat": ensure_mat("GardenStoneMat", (0.62, 0.58, 0.48), metallic=0.04, roughness=0.78),
        "GardenBronzeMat": ensure_mat("GardenBronzeMat", (0.70, 0.50, 0.24), metallic=0.82, roughness=0.30),
        "GardenWaterMat": ensure_mat("GardenWaterMat", (0.28, 0.72, 0.82), emission=(0.12, 0.45, 0.55), metallic=0.05, roughness=0.12),
    }

    missing = [name for name in KEEP_MESHES if bpy.data.objects.get(name) is None]
    if missing:
        raise RuntimeError(f"Missing required track meshes: {missing}")

    delete_replaced_meshes()
    build_giant_vines(mats)
    build_floating_islands(mats)
    build_grass_caps(mats)
    build_foliage(mats)
    build_mechanical_arches(mats)
    build_center_core(mats)
    build_garden_motes(mats)
    build_garden_falls(mats)
    build_inner_isles(mats)
    build_near_track_gardens(mats)

    scenery_objects = [
        obj for obj in bpy.data.objects
        if obj.type == "MESH" and obj.name not in KEEP_MESHES
    ]
    export_fbx(SCENERY_FBX, scenery_objects)
    print(f"Exported scenery {SCENERY_FBX} meshes={len(scenery_objects)}; kept original {ENV_FBX}")

    setup_preview_world()
    try:
        render_preview(PREVIEW_PNG, Vector((260.0, -310.0, 120.0)), Vector((20.0, 0.0, 10.0)), lens=30.0)
        print(f"Wrote {PREVIEW_PNG}")
    except Exception as exc:
        print(f"Preview render skipped: {exc}")

    bpy.ops.wm.save_as_mainfile(filepath=BLEND_OUT)

    print("Keeping original sculpted HoverRacer.fbx")
    print("Sky Garden generation complete")


if __name__ == "__main__":
    main()
