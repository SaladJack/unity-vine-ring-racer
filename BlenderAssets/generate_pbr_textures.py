#!/usr/bin/env python3
"""Generate 1024x1024 tileable realistic PBR texture sets for AntiGravityRingRace (Unity URP Lit)."""
import os
import numpy as np
from PIL import Image

OUT_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/Textures/RingRace"
os.makedirs(OUT_DIR, exist_ok=True)
SIZE = 1024

def tileable_noise(freq_x, freq_y, seed=0, size=SIZE):
    """Smooth tileable value noise via periodic bilinear/bicubic-like smoothstep interpolation."""
    rng = np.random.default_rng(seed)
    grid = rng.random((freq_y, freq_x), dtype=np.float32)
    y = np.linspace(0, freq_y, size, endpoint=False, dtype=np.float32)
    x = np.linspace(0, freq_x, size, endpoint=False, dtype=np.float32)
    xi = np.floor(x).astype(np.int32)
    yi = np.floor(y).astype(np.int32)
    xf = x - xi
    yf = y - yi
    # Quintic smoothstep
    u = xf * xf * xf * (xf * (xf * 6 - 15) + 10)
    v = yf * yf * yf * (yf * (yf * 6 - 15) + 10)
    x0 = xi % freq_x
    x1 = (xi + 1) % freq_x
    y0 = yi % freq_y
    y1 = (yi + 1) % freq_y
    c00 = grid[np.ix_(y0, x0)]
    c10 = grid[np.ix_(y0, x1)]
    c01 = grid[np.ix_(y1, x0)]
    c11 = grid[np.ix_(y1, x1)]
    nx0 = c00 * (1 - u[None, :]) + c10 * u[None, :]
    nx1 = c01 * (1 - u[None, :]) + c11 * u[None, :]
    return nx0 * (1 - v[:, None]) + nx1 * v[:, None]

def fbm(base_fx, base_fy, octaves=5, persistence=0.5, seed=0):
    acc = np.zeros((SIZE, SIZE), dtype=np.float32)
    amp = 1.0
    total_amp = 0.0
    fx, fy = base_fx, base_fy
    for o in range(octaves):
        acc += amp * tileable_noise(min(fx, SIZE // 2), min(fy, SIZE // 2), seed=seed + o * 37)
        total_amp += amp
        amp *= persistence
        fx *= 2
        fy *= 2
    return acc / total_amp

def height_to_normal(h, strength=2.5):
    """Convert periodic heightmap [0,1] to OpenGL tangent-space Normal Map RGB uint8."""
    dx = (np.roll(h, -1, axis=1) - np.roll(h, 1, axis=1)) * 0.5 * strength
    dy = (np.roll(h, -1, axis=0) - np.roll(h, 1, axis=0)) * 0.5 * strength
    nx = -dx
    ny = dy  # OpenGL +Y up in image coords (row 0 is top -> +Y is -row)
    nz = np.ones_like(h)
    inv_len = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    r = np.clip((nx * inv_len * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)
    g = np.clip((ny * inv_len * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)
    b = np.clip((nz * inv_len * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)
    return np.stack([r, g, b], axis=-1)

def save_rgb(name, arr):
    Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), mode="RGB").save(os.path.join(OUT_DIR, name))

def save_rgba(name, arr):
    Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), mode="RGBA").save(os.path.join(OUT_DIR, name))

def save_ms(name, metallic, smoothness):
    """Unity URP Lit MetallicGlossMap: R=Metallic, A=Smoothness."""
    m = np.clip(metallic * 255.0, 0, 255).astype(np.uint8)
    s = np.clip(smoothness * 255.0, 0, 255).astype(np.uint8)
    rgba = np.stack([m, m, m, s], axis=-1)
    save_rgba(name, rgba)

u = np.linspace(0, 1, SIZE, endpoint=False, dtype=np.float32)[None, :]
v = np.linspace(0, 1, SIZE, endpoint=False, dtype=np.float32)[:, None]

# =====================================================================
# 1. ROAD DECK (weathered dark composite asphalt + seams + tire wear + curb LEDs)
# =====================================================================
print("Generating Road PBR set...")
grain_fine = fbm(64, 64, octaves=4, persistence=0.55, seed=101)
grain_coarse = fbm(8, 8, octaves=4, persistence=0.5, seed=202)
streaks = fbm(32, 4, octaves=4, persistence=0.5, seed=303)

# Dark weathered asphalt base
road_luma = 0.14 + 0.08 * grain_coarse + 0.06 * grain_fine
# Worn racing tracks around u=0.33 and u=0.67
track_wear = np.exp(-((u - 0.34) / 0.09) ** 2) + np.exp(-((u - 0.66) / 0.09) ** 2)
track_wear = np.clip(track_wear * (0.65 + 0.35 * streaks), 0, 1)
road_luma = road_luma - 0.035 * track_wear

# Transverse expansion joints every 0.25 in V
joint_v = np.abs(((v * 4.0 + 0.5) % 1.0) - 0.5)
seam_mask = np.clip(1.0 - joint_v / 0.012, 0, 1)
# Longitudinal panel seam at u=0.12 and u=0.88 (shoulder boundary)
shoulder_seam = np.clip(1.0 - np.abs(u - 0.12) / 0.005, 0, 1) + np.clip(1.0 - np.abs(u - 0.88) / 0.005, 0, 1)
shoulder_seam = np.clip(shoulder_seam, 0, 1)
seam_all = np.clip(seam_mask + shoulder_seam, 0, 1)

# Shoulder concrete/metal plates (outer 12%)
shoulder_mask = ((u < 0.12) | (u > 0.88)).astype(np.float32)

# Subtle weathered center dashed line & side lane markings
dash_v = ((v * 4.0) % 1.0) < 0.45
center_line = (np.abs(u - 0.5) < 0.007) & dash_v
side_line = ((np.abs(u - 0.145) < 0.007) | (np.abs(u - 0.855) < 0.007))
paint_wear = np.clip(0.55 + 0.6 * grain_coarse - 0.35 * grain_fine, 0.2, 0.95)
paint_mask = (center_line.astype(np.float32) * 0.75 + side_line.astype(np.float32) * 0.85) * paint_wear

# Narrow recessed curb guide light strip at u=0.055 and u=0.945
led_mask = ((np.abs(u - 0.055) < 0.008) | (np.abs(u - 0.945) < 0.008)).astype(np.float32)
led_seg = (((v * 8.0) % 1.0) < 0.78).astype(np.float32)
led_emit = led_mask * led_seg

road_r = road_luma * 0.96 + shoulder_mask * 0.05 - seam_all * 0.07
road_g = road_luma * 0.98 + shoulder_mask * 0.055 - seam_all * 0.07
road_b = road_luma * 1.04 + shoulder_mask * 0.065 - seam_all * 0.07

# Weathered off-white/amber lane markings
road_r = road_r * (1 - paint_mask) + 0.68 * paint_mask
road_g = road_g * (1 - paint_mask) + 0.65 * paint_mask
road_b = road_b * (1 - paint_mask) + 0.56 * paint_mask

# Recessed LED strip tint
road_r = road_r * (1 - led_emit) + 0.35 * led_emit
road_g = road_g * (1 - led_emit) + 0.85 * led_emit
road_b = road_b * (1 - led_emit) + 0.92 * led_emit

save_rgb("Road_Albedo.png", np.stack([road_r, road_g, road_b], axis=-1) * 255.0)

road_h = 0.55 * grain_fine + 0.35 * grain_coarse - 0.35 * seam_all - 0.15 * led_mask + 0.1 * shoulder_mask
save_rgb("Road_Normal.png", height_to_normal(road_h, strength=4.2))

road_met = 0.08 + 0.38 * shoulder_mask + 0.12 * seam_all
road_smo = 0.24 + 0.22 * track_wear + 0.14 * shoulder_mask - 0.12 * grain_fine + 0.35 * led_emit
save_ms("Road_MetallicSmoothness.png", road_met, road_smo)

emit_r = led_emit * 0.18
emit_g = led_emit * 0.72
emit_b = led_emit * 0.82
save_rgb("Road_Emission.png", np.stack([emit_r, emit_g, emit_b], axis=-1) * 255.0)

# =====================================================================
# 2. ORGANIC TREE-VINE BARK (gnarled woody ridges + crevices + moss)
# =====================================================================
print("Generating Bark PBR set...")
warp = fbm(8, 4, octaves=3, persistence=0.5, seed=401)
# Vertical fibrous ridges warped horizontally
ridge_phase = (u * 18.0 + warp * 2.4) * np.pi * 2.0
ridges = 0.5 + 0.5 * np.sin(ridge_phase)
ridges = ridges ** 1.6  # sharper crevices
bark_detail = fbm(48, 12, octaves=5, persistence=0.55, seed=402)
bark_macro = fbm(6, 4, octaves=4, persistence=0.5, seed=403)

bark_h = 0.52 * ridges + 0.33 * bark_detail + 0.15 * bark_macro
# Moss settles in crevices (low ridges) and patchy macro zones
moss_mask = np.clip((0.52 - ridges) * 1.8, 0, 1) * np.clip((bark_macro - 0.44) * 3.2, 0, 1)

# Rich weathered dark brown / umber wood
wood_r = 0.14 + 0.20 * bark_h + 0.05 * bark_macro
wood_g = 0.10 + 0.14 * bark_h + 0.04 * bark_macro
wood_b = 0.07 + 0.09 * bark_h + 0.02 * bark_macro

# Realistic muted olive-emerald moss
bark_r = wood_r * (1 - moss_mask) + (0.14 + 0.10 * bark_detail) * moss_mask
bark_g = wood_g * (1 - moss_mask) + (0.24 + 0.14 * bark_detail) * moss_mask
bark_b = wood_b * (1 - moss_mask) + (0.10 + 0.06 * bark_detail) * moss_mask

save_rgb("Bark_Albedo.png", np.stack([bark_r, bark_g, bark_b], axis=-1) * 255.0)
save_rgb("Bark_Normal.png", height_to_normal(bark_h, strength=6.5))
bark_met = np.full((SIZE, SIZE), 0.02, dtype=np.float32)
bark_smo = 0.12 + 0.14 * bark_h - 0.06 * moss_mask
save_ms("Bark_MetallicSmoothness.png", bark_met, bark_smo)

# =====================================================================
# 3. MEGASTRUCTURE BRUSHED WEATHERED METAL (panels, seams, bolts, grime)
# =====================================================================
print("Generating Metal PBR set...")
brush = fbm(6, 96, octaves=4, persistence=0.55, seed=501)
grime = fbm(10, 10, octaves=4, persistence=0.5, seed=502)

# 4x4 plate grid seams
pu = (u * 4.0) % 1.0
pv = (v * 4.0) % 1.0
seam_u = np.clip(1.0 - np.minimum(pu, 1.0 - pu) / 0.015, 0, 1)
seam_v = np.clip(1.0 - np.minimum(pv, 1.0 - pv) / 0.015, 0, 1)
plate_seam = np.maximum(seam_u, seam_v)

# Corner rivets inside each plate
rivet = np.zeros((SIZE, SIZE), dtype=np.float32)
for ru in (0.08, 0.92):
    for rv in (0.08, 0.92):
        d = np.sqrt((pu - ru) ** 2 + (pv - rv) ** 2)
        rivet = np.maximum(rivet, np.clip(1.0 - d / 0.024, 0, 1))

# Per-plate slight value variation
plate_id_u = np.floor(u * 4.0).astype(np.int32) % 4
plate_id_v = np.floor(v * 4.0).astype(np.int32) % 4
plate_var = ((plate_id_u * 7 + plate_id_v * 13) % 5) * 0.018

base_m = 0.34 + 0.09 * brush - 0.11 * grime + plate_var - 0.18 * plate_seam + 0.07 * rivet
metal_r = base_m * 0.95
metal_g = base_m * 0.98
metal_b = base_m * 1.05

save_rgb("Metal_Albedo.png", np.stack([metal_r, metal_g, metal_b], axis=-1) * 255.0)
metal_h = 0.45 + 0.14 * brush - 0.38 * plate_seam + 0.25 * rivet - 0.08 * grime
save_rgb("Metal_Normal.png", height_to_normal(metal_h, strength=4.5))

metal_met = np.clip(0.86 - 0.25 * grime - 0.30 * plate_seam, 0.2, 0.95)
metal_smo = np.clip(0.62 + 0.16 * brush - 0.28 * grime - 0.20 * plate_seam, 0.15, 0.85)
save_ms("Metal_MetallicSmoothness.png", metal_met, metal_smo)

# =====================================================================
# 4. BOOST PAD (flush metallic inductive coil + glowing cyan/amber chevrons)
# =====================================================================
print("Generating BoostPad PBR set...")
frame_mask = ((u < 0.09) | (u > 0.91) | (v < 0.05) | (v > 0.95)).astype(np.float32)
dist_c = np.abs(u - 0.5)
chev_coord = (v * 3.0 - dist_c * 1.4 + 2.0) % 1.0
in_bay = ((u >= 0.11) & (u <= 0.89) & (v >= 0.06) & (v <= 0.94)).astype(np.float32)
chev_core = ((chev_coord < 0.22) & (dist_c < 0.36)).astype(np.float32) * in_bay
chev_halo = ((chev_coord < 0.34) & (dist_c < 0.38)).astype(np.float32) * in_bay
side_rail = (((np.abs(u - 0.095) < 0.015) | (np.abs(u - 0.905) < 0.015)) & (v > 0.05) & (v < 0.95)).astype(np.float32)

coil_grid = 0.5 + 0.5 * np.sin(v * 64.0 * np.pi) * np.sin(u * 24.0 * np.pi)
bp_base = 0.10 + 0.20 * frame_mask + 0.04 * coil_grid * in_bay

bp_r = bp_base * 0.95 + chev_core * 0.88 + (chev_halo - chev_core) * 0.10 + side_rail * 0.15
bp_g = bp_base * 1.02 + chev_core * 0.82 + (chev_halo - chev_core) * 0.78 + side_rail * 0.82
bp_b = bp_base * 1.12 + chev_core * 0.30 + (chev_halo - chev_core) * 0.95 + side_rail * 0.95

save_rgb("BoostPad_Albedo.png", np.stack([bp_r, bp_g, bp_b], axis=-1) * 255.0)
bp_h = 0.65 * frame_mask + 0.30 * in_bay + 0.08 * coil_grid * in_bay + 0.12 * chev_core
save_rgb("BoostPad_Normal.png", height_to_normal(bp_h, strength=4.0))
save_ms("BoostPad_MetallicSmoothness.png", 0.75 * frame_mask + 0.45 * in_bay, 0.68 * frame_mask + 0.78 * chev_halo + 0.35 * in_bay)

bp_er = chev_core * 0.95 + (chev_halo - chev_core) * 0.12 + side_rail * 0.18
bp_eg = chev_core * 0.85 + (chev_halo - chev_core) * 0.82 + side_rail * 0.85
bp_eb = chev_core * 0.35 + (chev_halo - chev_core) * 1.00 + side_rail * 1.00
save_rgb("BoostPad_Emission.png", np.stack([bp_er, bp_eg, bp_eb], axis=-1) * 255.0)

# =====================================================================
# 5. RACER FUSELAGE (carbon-fiber micro-weave + panel seams; neutral for tinting)
# =====================================================================
print("Generating Racer PBR set...")
# Diagonal twill carbon-fiber weave
ix = (np.arange(SIZE)[None, :] // 4) % 4
iy = (np.arange(SIZE)[:, None] // 4) % 4
twill = (((ix + iy) % 4) < 2).astype(np.float32)
micro = fbm(32, 32, octaves=3, persistence=0.5, seed=601)

# Clean fuselage panel seams
ru = (u * 2.0) % 1.0
rv = (v * 2.0) % 1.0
r_seam = np.maximum(
    np.clip(1.0 - np.minimum(ru, 1.0 - ru) / 0.008, 0, 1),
    np.clip(1.0 - np.minimum(rv, 1.0 - rv) / 0.008, 0, 1),
)

# Neutral bright-ish albedo (0.78..0.94) so Unity _BaseColor tints cleanly to crimson/gold/emerald/violet
racer_val = 0.82 + 0.08 * twill + 0.05 * micro - 0.30 * r_seam
save_rgb("Racer_Albedo.png", np.stack([racer_val, racer_val, racer_val], axis=-1) * 255.0)
racer_h = 0.50 + 0.14 * twill + 0.05 * micro - 0.42 * r_seam
save_rgb("Racer_Normal.png", height_to_normal(racer_h, strength=3.2))
racer_met = np.clip(0.76 - 0.25 * r_seam + 0.06 * twill, 0.2, 0.92)
racer_smo = np.clip(0.78 + 0.08 * twill - 0.35 * r_seam - 0.06 * micro, 0.2, 0.92)
save_ms("Racer_MetallicSmoothness.png", racer_met, racer_smo)

print("All 1024x1024 PBR textures generated successfully in", OUT_DIR)


# =====================================================================
# 6. JUMP RAMP CHEVRON DECK (dark ribbed steel + glowing golden launch chevrons)
# =====================================================================
print("Generating JumpRamp PBR set...")
ramp_grain = fbm(32, 32, octaves=4, persistence=0.5, seed=808)
rib = np.sin(v * 2.0 * np.pi * 40.0) * 0.5 + 0.5
ramp_base = 0.14 + 0.06 * ramp_grain + 0.03 * rib
# Three bright golden-amber upward-pointing chevrons along V
chev_period = (v * 3.0) % 1.0
chev_dist = np.abs(u - 0.5)
chev_band = np.abs(chev_period - (0.72 - chev_dist * 0.95))
chev_mask = np.clip(1.0 - chev_band / 0.065, 0, 1) * ((chev_dist < 0.36).astype(np.float32))
edge_stripe = ((u < 0.07) | (u > 0.93)).astype(np.float32)

ramp_r = ramp_base * 0.95 + chev_mask * 0.95 + edge_stripe * 0.85
ramp_g = ramp_base * 0.98 + chev_mask * 0.68 + edge_stripe * 0.45
ramp_b = ramp_base * 1.08 + chev_mask * 0.12 + edge_stripe * 0.08
save_rgb("JumpRamp_Albedo.png", np.stack([ramp_r, ramp_g, ramp_b], axis=-1) * 255.0)
save_rgb("JumpRamp_Normal.png", height_to_normal(ramp_base + 0.15 * chev_mask, strength=2.6))
save_ms("JumpRamp_MetallicSmoothness.png", 0.72 - 0.35 * chev_mask, 0.58 + 0.30 * chev_mask)
ramp_em = np.stack([
    (chev_mask * 1.0 + edge_stripe * 0.85),
    (chev_mask * 0.66 + edge_stripe * 0.42),
    (chev_mask * 0.12 + edge_stripe * 0.06),
], axis=-1)
save_rgb("JumpRamp_Emission.png", ramp_em * 255.0)

# =====================================================================
# 7. UPGRADED RACER BODY CLEARCOAT + RACING LIVERY + MICRO-FLAKE
# =====================================================================
print("Upgrading Racer PBR set (glossy clearcoat + subtle carbon micro-panel)...")
flake = fbm(128, 128, octaves=3, persistence=0.5, seed=909)
panel_line_u = np.clip(1.0 - np.abs(((u * 6.0 + 0.5) % 1.0) - 0.5) / 0.008, 0, 1) * 0.18
# Crisp center racing accent stripes (neutral white/silver so Unity tinting looks clean!)
stripe = (np.abs(u - 0.5) < 0.055).astype(np.float32) * 0.12 + ((np.abs(np.abs(u - 0.5) - 0.085) < 0.012).astype(np.float32)) * 0.16
racer_val = np.clip(0.84 + 0.05 * flake + stripe - panel_line_u * 0.25, 0.4, 1.0)
save_rgb("Racer_Albedo.png", np.stack([racer_val, racer_val, racer_val * 1.02], axis=-1) * 255.0)
save_rgb("Racer_Normal.png", height_to_normal(0.5 + 0.04 * flake - 0.20 * panel_line_u, strength=1.2))
save_ms("Racer_MetallicSmoothness.png", np.full_like(u + v, 0.72), np.full_like(u + v, 0.88))

# Woven carbon fiber trim texture
weave_x = np.sin(u * 2.0 * np.pi * 96.0)
weave_y = np.sin(v * 2.0 * np.pi * 96.0)
twill = 0.5 + 0.5 * np.sin((u * 96.0 + v * 96.0) * np.pi) * (0.5 + 0.5 * weave_x * weave_y)
c_val = 0.09 + 0.08 * twill
save_rgb("Carbon_Albedo.png", np.stack([c_val, c_val * 1.02, c_val * 1.08], axis=-1) * 255.0)
save_rgb("Carbon_Normal.png", height_to_normal(twill, strength=1.6))
save_ms("Carbon_MetallicSmoothness.png", np.full_like(twill, 0.42), 0.62 + 0.18 * twill)
print("All PBR textures ready!")
