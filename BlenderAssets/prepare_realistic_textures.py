#!/usr/bin/env python3
"""
1. Converts downloaded Poly Haven 2k Roughness/Metal maps into Unity URP MetallicSmoothness PNGs
   (R = Metallic, G = 0, B = 0, A = Smoothness = 1 - Roughness, tuned for realistic wet/dry surfaces).
2. Generates 3 high-resolution (2048x2048) photorealistic metropolitan architectural facade PBR sets
   (Albedo, Normal, MetallicSmoothness, Emission) combining Poly Haven scanned concrete/metal with
   realistic recessed glass curtain-wall mullions, spandrel panels, office blinds, and warm/cool
   interior room lighting (no plastic neon stripes).
"""
import os
import numpy as np
from PIL import Image, ImageFilter

BASE = "/workspace/unity-projects/AeroplaneChess2D/Assets/RealisticAssets/Textures"

def make_unity_metal_smooth(rough_path, out_path, metal_path=None, metal_val=0.0,
                            smooth_scale=1.0, smooth_bias=0.0, clamp_min=0.05, clamp_max=0.96):
    r_img = Image.open(rough_path).convert("L")
    rough = np.asarray(r_img, dtype=np.float32) / 255.0
    smooth = np.clip((1.0 - rough) * smooth_scale + smooth_bias, clamp_min, clamp_max)
    if metal_path and os.path.exists(metal_path):
        m_img = Image.open(metal_path).convert("L").resize(r_img.size, Image.BILINEAR)
        metal = np.asarray(m_img, dtype=np.float32) / 255.0
    else:
        metal = np.full_like(smooth, metal_val)
    rgba = np.zeros((rough.shape[0], rough.shape[1], 4), dtype=np.uint8)
    rgba[..., 0] = np.clip(metal * 255.0, 0, 255).astype(np.uint8)
    rgba[..., 3] = np.clip(smooth * 255.0, 0, 255).astype(np.uint8)
    Image.fromarray(rgba, mode="RGBA").save(out_path)
    print(f"Saved {out_path} ({rgba.shape[1]}x{rgba.shape[0]}, mean smooth={smooth.mean():.2f})")

# 1. Convert Poly Haven scanned Roughness -> Unity MetallicSmoothness
# Race Track Asphalt: slightly damp/wet urban twilight sheen so headlights & skybox reflect realistically!
make_unity_metal_smooth(
    f"{BASE}/AsphaltTrack/asphalt_track_rough_2k.jpg",
    f"{BASE}/AsphaltTrack/asphalt_track_metal_smooth_2k.png",
    metal_val=0.04, smooth_scale=1.15, smooth_bias=0.22, clamp_min=0.18, clamp_max=0.84
)
# City Street Asphalt (asphalt_05): subtle urban dampness
make_unity_metal_smooth(
    f"{BASE}/Asphalt05/asphalt_05_rough_2k.jpg",
    f"{BASE}/Asphalt05/asphalt_05_metal_smooth_2k.png",
    metal_val=0.03, smooth_scale=1.10, smooth_bias=0.18, clamp_min=0.15, clamp_max=0.78
)
# Architectural Brushed Concrete
make_unity_metal_smooth(
    f"{BASE}/BrushedConcrete/brushed_concrete_rough_2k.jpg",
    f"{BASE}/BrushedConcrete/brushed_concrete_metal_smooth_2k.png",
    metal_val=0.02, smooth_scale=0.95, smooth_bias=0.02, clamp_min=0.08, clamp_max=0.48
)
# Industrial Metal Plate (uses actual scanned metal map!)
make_unity_metal_smooth(
    f"{BASE}/MetalPlate02/metal_plate_02_rough_2k.jpg",
    f"{BASE}/MetalPlate02/metal_plate_02_metal_smooth_2k.png",
    metal_path=f"{BASE}/MetalPlate02/metal_plate_02_metal_2k.jpg",
    smooth_scale=1.05, smooth_bias=0.10, clamp_min=0.25, clamp_max=0.88
)
# Concrete Floor / Sidewalk Slabs
make_unity_metal_smooth(
    f"{BASE}/ConcreteFloor02/concrete_floor_02_rough_2k.jpg",
    f"{BASE}/ConcreteFloor02/concrete_floor_02_metal_smooth_2k.png",
    metal_val=0.02, smooth_scale=1.0, smooth_bias=0.06, clamp_min=0.12, clamp_max=0.58
)
# Concrete Road Barrier
BARRIER_DIR = "/workspace/unity-projects/AeroplaneChess2D/Assets/RealisticAssets/Models/ConcreteBarrier"
make_unity_metal_smooth(
    f"{BARRIER_DIR}/concrete_road_barrier_rough_2k.jpg",
    f"{BARRIER_DIR}/concrete_road_barrier_metal_smooth_2k.png",
    metal_val=0.02, smooth_scale=0.95, smooth_bias=0.02, clamp_min=0.08, clamp_max=0.45
)

# 2. Generate 3 High-Res (2048x2048) Photorealistic Architectural Facade PBR Sets
# Blending real Poly Haven scanned concrete/metal textures into structural frames & spandrels!
SIZE = 2048
concrete_diff = np.asarray(Image.open(f"{BASE}/BrushedConcrete/brushed_concrete_diff_2k.jpg").convert("RGB").resize((SIZE, SIZE)), dtype=np.float32) / 255.0
concrete_norm = np.asarray(Image.open(f"{BASE}/BrushedConcrete/brushed_concrete_nor_gl_2k.jpg").convert("RGB").resize((SIZE, SIZE)), dtype=np.float32) / 255.0
metal_diff = np.asarray(Image.open(f"{BASE}/MetalPlate02/metal_plate_02_diff_2k.jpg").convert("RGB").resize((SIZE, SIZE)), dtype=np.float32) / 255.0

def height_to_normal(height_map, strength=3.0):
    gy, gx = np.gradient(height_map)
    nx = -gx * strength
    ny = gy * strength  # OpenGL +Y up normal map for Unity
    nz = np.ones_like(height_map)
    length = np.sqrt(nx * nx + ny * ny + nz * nz) + 1e-6
    norm = np.stack([nx / length * 0.5 + 0.5, ny / length * 0.5 + 0.5, nz / length * 0.5 + 0.5], axis=-1)
    return np.clip(norm, 0.0, 1.0)

def build_facade(name, seed, cols, rows, frame_col, glass_tint, spandrel_ratio, mullion_px, lit_prob, use_concrete=False):
    rng = np.random.default_rng(seed)
    albedo = np.zeros((SIZE, SIZE, 3), dtype=np.float32)
    emit = np.zeros((SIZE, SIZE, 3), dtype=np.float32)
    metal = np.zeros((SIZE, SIZE), dtype=np.float32)
    smooth = np.zeros((SIZE, SIZE), dtype=np.float32)
    height = np.ones((SIZE, SIZE), dtype=np.float32)  # 1.0 = structural frame, 0.25 = recessed glass

    # Base structural material (real scanned concrete or brushed dark aluminum)
    if use_concrete:
        base_struct = concrete_diff * np.array(frame_col, dtype=np.float32) * 1.45
        struct_metal = 0.06
        struct_smooth = 0.26
    else:
        base_struct = (metal_diff * 0.55 + 0.45) * np.array(frame_col, dtype=np.float32)
        struct_metal = 0.72
        struct_smooth = 0.56

    albedo[...] = base_struct
    metal[...] = struct_metal
    smooth[...] = struct_smooth

    cell_w = SIZE // cols
    cell_h = SIZE // rows
    spandrel_h = int(cell_h * spandrel_ratio)
    m_x = mullion_px
    m_y = max(4, mullion_px // 2)

    # Subtle vertical weathering gradient per floor
    y_grid = np.linspace(0, 1, SIZE, dtype=np.float32)[:, None]

    for r in range(rows):
        y0 = r * cell_h
        y1 = (r + 1) * cell_h
        # Mechanical / service floor every 12 floors (dark louvers, unlit)
        is_mech_floor = (r % 12 == 5)
        # Floor-wide office lighting coherence (some floors busier than others)
        floor_busy = rng.uniform(0.35, 1.35)

        for c in range(cols):
            x0 = c * cell_w
            x1 = (c + 1) * cell_w

            # Spandrel band at bottom of each floor (opaque architectural panel)
            wy0 = y0 + m_y
            wy1 = y1 - spandrel_h
            wx0 = x0 + m_x
            wx1 = x1 - m_x
            if wy1 <= wy0 + 4 or wx1 <= wx0 + 4:
                continue

            if is_mech_floor:
                # Louvered mechanical vent floor
                yy = np.arange(wy0, wy1)
                louver = ((yy % 8) < 4).astype(np.float32)[:, None]
                albedo[wy0:wy1, wx0:wx1] = np.array([0.07, 0.08, 0.095])[None, None, :] * (0.65 + 0.35 * louver[..., None])
                metal[wy0:wy1, wx0:wx1] = 0.55
                smooth[wy0:wy1, wx0:wx1] = 0.35
                height[wy0:wy1, wx0:wx1] = 0.35 + 0.25 * louver
                continue

            # Recessed architectural glass pane
            height[wy0:wy1, wx0:wx1] = 0.22
            # Subtle per-pane glass reflection variation (real skyscrapers have slight tint/angle differences)
            pane_var = rng.uniform(0.86, 1.14)
            glass_col = np.array(glass_tint, dtype=np.float32) * pane_var
            albedo[wy0:wy1, wx0:wx1] = glass_col
            metal[wy0:wy1, wx0:wx1] = 0.18
            smooth[wy0:wy1, wx0:wx1] = rng.uniform(0.86, 0.95)  # crisp skybox reflections!

            # Realistic interior room lighting (warm tungsten 2900K, neutral office 4200K, cool daylight 5800K)
            if rng.random() < lit_prob * floor_busy:
                temp_roll = rng.random()
                if temp_roll < 0.48:
                    # Warm tungsten interior
                    room_col = np.array([1.00, 0.78, 0.48], dtype=np.float32)
                elif temp_roll < 0.82:
                    # Neutral warm-white office
                    room_col = np.array([0.96, 0.90, 0.78], dtype=np.float32)
                else:
                    # Cool modern office / monitor glow
                    room_col = np.array([0.74, 0.86, 1.00], dtype=np.float32)

                intensity = rng.uniform(0.35, 1.25)
                # Interior vertical gradient (ceiling lights brighter near top, darker desks/sill at bottom)
                gh = wy1 - wy0
                gw = wx1 - wx0
                gy = np.linspace(1.0, 0.28, gh, dtype=np.float32)[:, None]
                gx = (1.0 - 0.22 * np.abs(np.linspace(-1.0, 1.0, gw, dtype=np.float32)))[None, :]
                room_grad = gy * gx

                # Venetian blind / curtain partial cover on ~40% of lit windows
                if rng.random() < 0.40:
                    blind_h = int(gh * rng.uniform(0.25, 0.65))
                    room_grad[:blind_h, :] *= 0.22

                # Subtle interior furniture / partition silhouette near bottom
                if rng.random() < 0.55:
                    sil_h = int(gh * rng.uniform(0.18, 0.35))
                    sil_x0 = int(gw * rng.uniform(0.05, 0.45))
                    sil_x1 = min(gw, sil_x0 + int(gw * rng.uniform(0.25, 0.55)))
                    room_grad[gh - sil_h:, sil_x0:sil_x1] *= 0.35

                em_patch = room_grad[..., None] * room_col[None, None, :] * intensity
                emit[wy0:wy1, wx0:wx1] = em_patch
                albedo[wy0:wy1, wx0:wx1] = np.clip(albedo[wy0:wy1, wx0:wx1] + em_patch * 0.28, 0.0, 1.0)

        # Subtle horizontal spandrel shadow line & concrete joint
        if y1 - 2 >= 0:
            height[y1 - 3:y1, :] *= 0.65
            albedo[y1 - 3:y1, :] *= 0.72

    # Compute crisp architectural normal map + blend scanned concrete micro-normal on structural frames
    arch_norm = height_to_normal(height, strength=4.5)
    frame_mask = (height > 0.6)[..., None].astype(np.float32)
    final_norm = arch_norm * (1.0 - frame_mask * 0.35) + concrete_norm * (frame_mask * 0.35)
    final_norm = np.clip(final_norm, 0.0, 1.0)

    # Save 4 maps
    out_dir = f"{BASE}/Facades"
    os.makedirs(out_dir, exist_ok=True)
    Image.fromarray(np.clip(albedo * 255, 0, 255).astype(np.uint8), "RGB").save(f"{out_dir}/{name}_Albedo.png")
    Image.fromarray(np.clip(final_norm * 255, 0, 255).astype(np.uint8), "RGB").save(f"{out_dir}/{name}_Normal.png")
    ms = np.zeros((SIZE, SIZE, 4), dtype=np.uint8)
    ms[..., 0] = np.clip(metal * 255, 0, 255).astype(np.uint8)
    ms[..., 3] = np.clip(smooth * 255, 0, 255).astype(np.uint8)
    Image.fromarray(ms, "RGBA").save(f"{out_dir}/{name}_MetallicSmoothness.png")
    Image.fromarray(np.clip(emit * 255, 0, 255).astype(np.uint8), "RGB").save(f"{out_dir}/{name}_Emission.png")
    print(f"Generated architectural facade PBR set: {name} ({SIZE}x{SIZE})")

# Facade A: Modern Shanghai/Tokyo Steel & Blue-Slate Glass Curtain Wall Skyscraper
build_facade("ArchFacadeA", seed=101, cols=16, rows=24,
             frame_col=(0.24, 0.27, 0.32), glass_tint=(0.08, 0.13, 0.19),
             spandrel_ratio=0.22, mullion_px=8, lit_prob=0.34, use_concrete=False)

# Facade B: Architectural Precast Concrete & Warm-Lit Metropolitan Mid-Rise / Residential Tower
build_facade("ArchFacadeB", seed=202, cols=12, rows=20,
             frame_col=(0.44, 0.42, 0.40), glass_tint=(0.09, 0.11, 0.14),
             spandrel_ratio=0.30, mullion_px=14, lit_prob=0.40, use_concrete=True)

# Facade C: Sleek Dark Bronze/Charcoal Corporate Glass Tower
build_facade("ArchFacadeC", seed=303, cols=20, rows=28,
             frame_col=(0.16, 0.17, 0.20), glass_tint=(0.06, 0.09, 0.13),
             spandrel_ratio=0.18, mullion_px=6, lit_prob=0.28, use_concrete=False)
