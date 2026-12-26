#!/usr/bin/env python3
"""Generate tileable realistic cyberpunk PBR texture sets for CyberCity (Unity URP Lit)."""
import os
import numpy as np
from PIL import Image, ImageDraw

OUT_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/Textures/CyberCity"
os.makedirs(OUT_DIR, exist_ok=True)


def tileable_noise(freq_x, freq_y, seed=0, size=1024):
    rng = np.random.default_rng(seed)
    grid = rng.random((freq_y, freq_x), dtype=np.float32)
    y = np.linspace(0, freq_y, size, endpoint=False, dtype=np.float32)
    x = np.linspace(0, freq_x, size, endpoint=False, dtype=np.float32)
    xi = np.floor(x).astype(np.int32)
    yi = np.floor(y).astype(np.int32)
    xf = x - xi
    yf = y - yi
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


def fbm(base_fx, base_fy, octaves=4, persistence=0.5, seed=0, size=1024):
    acc = np.zeros((size, size), dtype=np.float32)
    amp = 1.0
    total_amp = 0.0
    fx, fy = base_fx, base_fy
    for o in range(octaves):
        acc += amp * tileable_noise(min(fx, size // 2), min(fy, size // 2), seed=seed + o * 41, size=size)
        total_amp += amp
        amp *= persistence
        fx *= 2
        fy *= 2
    return acc / total_amp


def height_to_normal(h, strength=2.5):
    dx = (np.roll(h, -1, axis=1) - np.roll(h, 1, axis=1)) * 0.5 * strength
    dy = (np.roll(h, -1, axis=0) - np.roll(h, 1, axis=0)) * 0.5 * strength
    nx = -dx
    ny = dy
    nz = np.ones_like(h)
    inv_len = 1.0 / np.sqrt(nx * nx + ny * ny + nz * nz + 1e-8)
    r = np.clip((nx * inv_len * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)
    g = np.clip((ny * inv_len * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)
    b = np.clip((nz * inv_len * 0.5 + 0.5) * 255.0, 0, 255).astype(np.uint8)
    return np.stack([r, g, b], axis=-1)


def save_rgb(name, arr):
    Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8), mode="RGB").save(os.path.join(OUT_DIR, name))


def save_ms(name, metallic, smoothness):
    m = np.clip(metallic * 255.0, 0, 255).astype(np.uint8)
    s = np.clip(smoothness * 255.0, 0, 255).astype(np.uint8)
    rgba = np.stack([m, m, m, s], axis=-1)
    Image.fromarray(rgba, mode="RGBA").save(os.path.join(OUT_DIR, name))


def uv_grids(size):
    u1 = np.linspace(0, 1, size, endpoint=False, dtype=np.float32)
    v1 = np.linspace(0, 1, size, endpoint=False, dtype=np.float32)
    u, v = np.meshgrid(u1, v1)  # both shape (size, size)
    return u, v


def generate_facade_a(size=1024):
    """Dark glass curtain wall skyscraper with glowing cyan/amber/magenta window grids and neon strips."""
    print("Generating BuildingFacadeA...")
    rng = np.random.default_rng(1001)
    u, v = uv_grids(size)

    cols, rows = 16, 32
    cu = (u * cols) % 1.0
    rv = (v * rows) % 1.0
    col_i = np.floor(u * cols).astype(np.int32)
    row_i = np.floor(v * rows).astype(np.int32)

    frame = (cu < 0.09) | (cu > 0.91) | (rv < 0.14) | (rv > 0.86)
    major_mullion = (cu < 0.04) | (cu > 0.96) | (rv < 0.06) | (rv > 0.94)
    glass = ~frame

    noise = fbm(8, 16, octaves=4, seed=11, size=size)
    lit_prob = rng.random((rows, cols))
    color_sel = rng.random((rows, cols))
    band_dark = rng.random(rows) < 0.18

    win_lit = lit_prob[row_i, col_i]
    win_col = color_sel[row_i, col_i]
    active = glass & (~band_dark[row_i]) & (win_lit > 0.42)

    win_grad = 0.55 + 0.45 * np.clip(1.0 - rv, 0, 1)

    albedo = np.zeros((size, size, 3), dtype=np.float32)
    albedo[:, :, 0] = 0.04 + 0.03 * noise
    albedo[:, :, 1] = 0.06 + 0.04 * noise
    albedo[:, :, 2] = 0.10 + 0.05 * noise
    albedo[frame] *= 0.65
    albedo[major_mullion] = [0.025, 0.032, 0.048]

    emit = np.zeros((size, size, 3), dtype=np.float32)
    cyan_m = active & (win_col < 0.48)
    amber_m = active & (win_col >= 0.48) & (win_col < 0.78)
    mag_m = active & (win_col >= 0.78) & (win_col < 0.92)
    cool_m = active & (win_col >= 0.92)

    strength = np.clip((win_lit - 0.35) * 1.45, 0.25, 1.0) * win_grad
    emit[cyan_m] = np.stack([0.15 * strength[cyan_m], 0.85 * strength[cyan_m], 1.0 * strength[cyan_m]], axis=-1)
    emit[amber_m] = np.stack([1.0 * strength[amber_m], 0.68 * strength[amber_m], 0.24 * strength[amber_m]], axis=-1)
    emit[mag_m] = np.stack([0.95 * strength[mag_m], 0.18 * strength[mag_m], 0.88 * strength[mag_m]], axis=-1)
    emit[cool_m] = np.stack([0.75 * strength[cool_m], 0.90 * strength[cool_m], 1.0 * strength[cool_m]], axis=-1)

    strip_c = np.abs(u - 0.02) < 0.008
    strip_m = np.abs(u - 0.98) < 0.008
    emit[strip_c] = [0.10, 0.95, 1.0]
    emit[strip_m] = [1.0, 0.18, 0.75]

    albedo = np.clip(albedo + emit * 0.22, 0, 1)
    height = np.where(frame, 0.78, 0.25) + 0.05 * noise
    metallic = np.where(frame, 0.78, 0.35)
    smoothness = np.where(frame, 0.45, 0.88 - 0.08 * noise)

    save_rgb("BuildingFacadeA_Albedo.png", albedo * 255)
    save_rgb("BuildingFacadeA_Emission.png", emit * 255)
    save_rgb("BuildingFacadeA_Normal.png", height_to_normal(height, 3.2))
    save_ms("BuildingFacadeA_MetallicSmoothness.png", metallic, smoothness)


def generate_facade_b(size=1024):
    """Brutalist ribbed cyberpunk megablock concrete with recessed warm/teal habitation windows."""
    print("Generating BuildingFacadeB...")
    rng = np.random.default_rng(2002)
    u, v = uv_grids(size)

    noise = fbm(12, 12, octaves=5, seed=22, size=size)
    streak = fbm(48, 4, octaves=3, seed=23, size=size)

    cols, rows = 8, 24
    cu = (u * cols) % 1.0
    rv = (v * rows) % 1.0
    col_i = np.floor(u * cols).astype(np.int32)
    row_i = np.floor(v * rows).astype(np.int32)

    rib = (cu < 0.16) | (cu > 0.84)
    ledge = (rv < 0.22) | (rv > 0.82)
    window = (~rib) & (~ledge)

    luma = 0.11 + 0.07 * noise - 0.03 * streak
    albedo = np.stack([luma * 0.94, luma * 0.97, luma * 1.05], axis=-1)
    albedo[rib] *= 1.18
    albedo[ledge] *= 0.82

    lit = rng.random((rows, cols))[row_i, col_i]
    csel = rng.random((rows, cols))[row_i, col_i]
    active = window & (lit > 0.50)

    emit = np.zeros((size, size, 3), dtype=np.float32)
    warm = active & (csel < 0.58)
    teal = active & (csel >= 0.58) & (csel < 0.88)
    red = active & (csel >= 0.88)
    s = np.clip((lit - 0.45) * 1.6, 0.3, 1.0)
    emit[warm] = np.stack([1.0 * s[warm], 0.62 * s[warm], 0.22 * s[warm]], axis=-1)
    emit[teal] = np.stack([0.16 * s[teal], 0.92 * s[teal], 0.86 * s[teal]], axis=-1)
    emit[red] = np.stack([1.0 * s[red], 0.20 * s[red], 0.35 * s[red]], axis=-1)

    fascia = np.abs(((v * 3.0) % 1.0) - 0.05) < 0.012
    emit[fascia] = [1.0, 0.56, 0.12]
    albedo = np.clip(albedo + emit * 0.18, 0, 1)

    height = np.where(rib, 0.85, np.where(ledge, 0.62, 0.18)) + 0.08 * noise
    metallic = np.where(window, 0.35, 0.14)
    smoothness = np.where(window, 0.82, 0.28 + 0.18 * streak)

    save_rgb("BuildingFacadeB_Albedo.png", albedo * 255)
    save_rgb("BuildingFacadeB_Emission.png", emit * 255)
    save_rgb("BuildingFacadeB_Normal.png", height_to_normal(height, 4.0))
    save_ms("BuildingFacadeB_MetallicSmoothness.png", metallic, smoothness)


def generate_facade_c(size=1024):
    """Futuristic arcology hex/diamond panel facade with cyan/violet vertical energy conduits."""
    print("Generating BuildingFacadeC...")
    rng = np.random.default_rng(3003)
    u, v = uv_grids(size)

    noise = fbm(16, 16, octaves=4, seed=33, size=size)
    d1 = np.abs(((u * 12 + v * 12) % 1.0) - 0.5)
    d2 = np.abs(((u * 12 - v * 12) % 1.0) - 0.5)
    seam = (d1 < 0.035) | (d2 < 0.035)
    center_node = (d1 > 0.44) & (d2 > 0.44)

    albedo = np.zeros((size, size, 3), dtype=np.float32)
    albedo[:, :, 0] = 0.06 + 0.04 * noise
    albedo[:, :, 1] = 0.07 + 0.05 * noise
    albedo[:, :, 2] = 0.13 + 0.06 * noise
    albedo[seam] *= 0.45

    emit = np.zeros((size, size, 3), dtype=np.float32)
    conduit_cyan = np.abs(((u * 4.0) % 1.0) - 0.5) < 0.014
    conduit_violet = np.abs(((u * 4.0) % 1.0) - 0.0) < 0.010
    emit[conduit_cyan] = [0.12, 0.92, 1.0]
    emit[conduit_violet] = [0.68, 0.22, 1.0]

    pu = np.floor(u * 12).astype(np.int32)
    pv = np.floor(v * 12).astype(np.int32)
    mask_node = rng.random((12, 12))[pv, pu] > 0.55
    glow_ring = (np.abs(d1 - 0.35) < 0.015) & (d2 > 0.15) & mask_node
    emit[glow_ring] += [0.22, 0.72, 1.0]
    emit[center_node & mask_node] += [0.92, 0.24, 0.98]
    emit = np.clip(emit, 0, 1)

    albedo = np.clip(albedo + emit * 0.2, 0, 1)
    height = np.where(seam, 0.15, 0.72) + 0.06 * noise
    metallic = np.where(seam, 0.85, 0.58)
    smoothness = np.where(seam, 0.40, 0.78)

    save_rgb("BuildingFacadeC_Albedo.png", albedo * 255)
    save_rgb("BuildingFacadeC_Emission.png", emit * 255)
    save_rgb("BuildingFacadeC_Normal.png", height_to_normal(height, 3.0))
    save_ms("BuildingFacadeC_MetallicSmoothness.png", metallic, smoothness)


def generate_city_road(size=1024):
    """Wet dark cyberpunk asphalt + dashed lane lines + glowing cyan/amber curb edges."""
    print("Generating CityRoad...")
    u, v = uv_grids(size)

    fine = fbm(64, 64, octaves=4, seed=41, size=size)
    puddle = fbm(6, 6, octaves=4, seed=42, size=size)
    puddle_mask = np.clip((puddle - 0.48) * 3.8, 0, 1)

    luma = 0.075 + 0.045 * fine + 0.018 * (1.0 - puddle_mask)
    albedo = np.stack([luma * 0.95, luma * 0.98, luma * 1.08], axis=-1)

    center = (np.abs(u - 0.488) < 0.008) | (np.abs(u - 0.512) < 0.008)
    dash = ((v * 6.0) % 1.0) < 0.42
    lane_div = ((np.abs(u - 0.27) < 0.007) | (np.abs(u - 0.73) < 0.007)) & dash
    edge_line = (np.abs(u - 0.07) < 0.009) | (np.abs(u - 0.93) < 0.009)

    albedo[center] = [0.92, 0.68, 0.14]
    albedo[lane_div] = [0.78, 0.84, 0.90]
    albedo[edge_line] = [0.18, 0.82, 0.96]

    emit = np.zeros((size, size, 3), dtype=np.float32)
    curb_glow = ((np.abs(u - 0.03) < 0.011) | (np.abs(u - 0.97) < 0.011)) & (((v * 8.0) % 1.0) < 0.80)
    emit[curb_glow] = [0.12, 0.88, 1.0]
    emit[center & (((v * 12.0) % 1.0) < 0.15)] = [0.85, 0.55, 0.10]

    height = 0.5 + 0.18 * fine * (1.0 - 0.75 * puddle_mask)
    metallic = np.full((size, size), 0.12, dtype=np.float32) + 0.18 * puddle_mask
    smoothness = 0.28 + 0.58 * puddle_mask + 0.08 * fine

    save_rgb("CityRoad_Albedo.png", albedo * 255)
    save_rgb("CityRoad_Emission.png", emit * 255)
    save_rgb("CityRoad_Normal.png", height_to_normal(height, 2.2))
    save_ms("CityRoad_MetallicSmoothness.png", metallic, smoothness)


def generate_overpass_concrete(size=1024):
    """Precast viaduct box-girder concrete + steel ribs + bright cyan/magenta neon edge strips."""
    print("Generating OverpassConcrete...")
    u, v = uv_grids(size)

    noise = fbm(16, 16, octaves=4, seed=51, size=size)
    streak = fbm(8, 32, octaves=3, seed=52, size=size)
    panel_seam = (np.abs(((u * 6.0) % 1.0) - 0.5) > 0.48) | (np.abs(((v * 6.0) % 1.0) - 0.5) > 0.48)

    luma = 0.16 + 0.08 * noise - 0.04 * streak
    albedo = np.stack([luma * 0.94, luma * 0.98, luma * 1.06], axis=-1)
    albedo[panel_seam] *= 0.55

    emit = np.zeros((size, size, 3), dtype=np.float32)
    rail_cyan = (np.abs(u - 0.06) < 0.015) | (np.abs(u - 0.94) < 0.015)
    rail_mag = (np.abs(u - 0.50) < 0.010) & (((v * 10.0) % 1.0) < 0.55)
    emit[rail_cyan] = [0.12, 0.95, 1.0]
    emit[rail_mag] = [1.0, 0.18, 0.78]

    height = np.where(panel_seam, 0.25, 0.72) + 0.08 * noise
    metallic = np.where(panel_seam, 0.65, 0.28)
    smoothness = 0.36 + 0.20 * (1.0 - streak)

    save_rgb("OverpassConcrete_Albedo.png", albedo * 255)
    save_rgb("OverpassConcrete_Emission.png", emit * 255)
    save_rgb("OverpassConcrete_Normal.png", height_to_normal(height, 2.8))
    save_ms("OverpassConcrete_MetallicSmoothness.png", metallic, smoothness)


def generate_neon_billboard(size=1024):
    """Vibrant cyberpunk holographic signage atlas with geometric emblems, scanlines, and glowing frames."""
    print("Generating NeonBillboard...")
    img = Image.new("RGB", (size, size), (8, 12, 26))
    draw = ImageDraw.Draw(img)

    panels = [
        ((16, 16, 496, 496), (0, 240, 255), (255, 40, 170), "rings"),
        ((528, 16, 1008, 496), (255, 50, 185), (255, 195, 40), "chevrons"),
        ((16, 528, 1008, 1008), (255, 180, 35), (0, 245, 220), "citywave"),
    ]

    for (x0, y0, x1, y1), c1, c2, kind in panels:
        draw.rectangle([x0, y0, x1, y1], fill=(10, 16, 36), outline=c1, width=14)
        draw.rectangle([x0 + 22, y0 + 22, x1 - 22, y1 - 22], outline=c2, width=5)
        cx, cy = (x0 + x1) // 2, (y0 + y1) // 2
        if kind == "rings":
            for r in (60, 110, 155):
                draw.ellipse([cx - r, cy - r, cx + r, cy + r], outline=c1 if r != 110 else c2, width=12)
            draw.line([x0 + 50, cy, x1 - 50, cy], fill=c2, width=10)
            draw.rectangle([cx - 120, y0 + 55, cx + 120, y0 + 95], fill=c1)
            draw.rectangle([cx - 90, y1 - 95, cx + 90, y1 - 55], fill=c2)
        elif kind == "chevrons":
            for i in range(4):
                yy = y0 + 100 + i * 78
                pts = [(x0 + 60, yy + 48), (cx, yy), (x1 - 60, yy + 48)]
                draw.line(pts, fill=c1 if i % 2 == 0 else c2, width=18)
            draw.rectangle([x0 + 60, y1 - 105, x1 - 60, y1 - 65], fill=c2)
        else:
            for i in range(18):
                bx = x0 + 56 + i * 48
                bh = int(90 + 110 * abs(np.sin(i * 0.55)))
                draw.rectangle([bx, y1 - 70 - bh, bx + 28, y1 - 70], fill=c1 if i % 3 else c2)
            draw.line([x0 + 48, y0 + 120, x1 - 48, y0 + 120], fill=c2, width=16)
            draw.line([x0 + 48, y0 + 165, x1 - 240, y0 + 165], fill=c1, width=12)
            draw.ellipse([x1 - 210, y0 + 75, x1 - 80, y0 + 205], outline=c1, width=12)

    arr = np.asarray(img, dtype=np.float32) / 255.0
    scan = 0.80 + 0.20 * (np.sin(np.linspace(0, size * 0.9, size))[:, None] > 0).astype(np.float32)
    arr = np.clip(arr * scan[:, :, None], 0, 1)

    albedo = np.clip(arr * 0.95 + 0.03, 0, 1)
    height = np.mean(arr, axis=-1) * 0.3 + 0.5
    metallic = np.full((size, size), 0.15, dtype=np.float32)
    smoothness = np.full((size, size), 0.88, dtype=np.float32)

    save_rgb("NeonBillboard_Albedo.png", albedo * 255)
    save_rgb("NeonBillboard_Emission.png", arr * 255)
    save_rgb("NeonBillboard_Normal.png", height_to_normal(height, 1.2))
    save_ms("NeonBillboard_MetallicSmoothness.png", metallic, smoothness)


def generate_traffic_car(size=512):
    """Metallic cyber vehicle body paneling + subtle panel seams + metallic smoothness."""
    print("Generating TrafficCar...")
    u, v = uv_grids(size)

    grain = fbm(24, 24, octaves=3, seed=71, size=size)
    seam = (np.abs(((u * 4.0) % 1.0) - 0.5) > 0.485) | (np.abs(((v * 4.0) % 1.0) - 0.5) > 0.485)

    luma = 0.82 + 0.08 * grain
    albedo = np.stack([luma, luma, luma], axis=-1)
    albedo[seam] *= 0.45

    emit = np.zeros((size, size, 3), dtype=np.float32)
    accent = np.abs(v - 0.5) < 0.015
    emit[accent] = [0.22, 0.82, 1.0]

    height = np.where(seam, 0.2, 0.75) + 0.04 * grain
    metallic = np.where(seam, 0.4, 0.78)
    smoothness = np.where(seam, 0.35, 0.86)

    save_rgb("TrafficCar_Albedo.png", albedo * 255)
    save_rgb("TrafficCar_Emission.png", emit * 255)
    save_rgb("TrafficCar_Normal.png", height_to_normal(height, 1.8))
    save_ms("TrafficCar_MetallicSmoothness.png", metallic, smoothness)


def generate_pedestrian(size=512):
    """Cyberpunk streetwear jacket, dark tactical pants, neon collar/sleeve/boot accent stripes."""
    print("Generating Pedestrian...")
    u, v = uv_grids(size)

    fabric = fbm(32, 32, octaves=3, seed=81, size=size)
    albedo = np.zeros((size, size, 3), dtype=np.float32)
    emit = np.zeros((size, size, 3), dtype=np.float32)

    boots = v < 0.14
    pants = (v >= 0.14) & (v < 0.48)
    jacket = (v >= 0.48) & (v < 0.82)
    head = v >= 0.82

    bval = 0.14 + 0.06 * fabric[boots]
    albedo[boots] = np.stack([bval, bval, bval], axis=-1)
    albedo[pants] = np.stack([0.20 + 0.06 * fabric[pants], 0.22 + 0.06 * fabric[pants], 0.28 + 0.06 * fabric[pants]], axis=-1)
    albedo[jacket] = np.stack([0.78 + 0.10 * fabric[jacket], 0.80 + 0.10 * fabric[jacket], 0.84 + 0.10 * fabric[jacket]], axis=-1)
    albedo[head] = np.stack([0.55 + 0.05 * fabric[head], 0.50 + 0.05 * fabric[head], 0.54 + 0.05 * fabric[head]], axis=-1)

    boot_trim = np.abs(v - 0.10) < 0.015
    jacket_trim = (np.abs(v - 0.50) < 0.018) | (np.abs(v - 0.78) < 0.018) | ((np.abs(u - 0.50) < 0.016) & jacket)
    visor = (v >= 0.88) & (v <= 0.94)
    emit[boot_trim] = [0.25, 0.95, 1.0]
    emit[jacket_trim] = [0.95, 0.95, 1.0]
    emit[visor] = [0.18, 0.98, 1.0]

    height = 0.5 + 0.15 * fabric + np.where(jacket_trim | boot_trim, 0.15, 0.0)
    metallic = np.where(visor | boot_trim, 0.85, np.where(jacket, 0.22, 0.12))
    smoothness = np.where(visor, 0.95, np.where(jacket, 0.48, 0.34))

    save_rgb("Pedestrian_Albedo.png", albedo * 255)
    save_rgb("Pedestrian_Emission.png", emit * 255)
    save_rgb("Pedestrian_Normal.png", height_to_normal(height, 1.6))
    save_ms("Pedestrian_MetallicSmoothness.png", metallic, smoothness)


def main():
    generate_facade_a()
    generate_facade_b()
    generate_facade_c()
    generate_city_road()
    generate_overpass_concrete()
    generate_neon_billboard()
    generate_traffic_car()
    generate_pedestrian()
    files = sorted(os.listdir(OUT_DIR))
    print(f"Generated {len(files)} CyberCity PBR textures in {OUT_DIR}")


if __name__ == "__main__":
    main()
