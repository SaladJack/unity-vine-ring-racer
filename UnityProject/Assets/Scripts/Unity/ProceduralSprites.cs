using System;
using UnityEngine;

namespace AeroplaneChess.Unity
{
    public static class ProceduralSprites
    {
        public static Sprite RoundedTile { get; private set; }
        public static Sprite Circle { get; private set; }
        public static Sprite GlowRing { get; private set; }
        public static Sprite Airplane { get; private set; }
        public static Sprite CenterFinish { get; private set; }
        public static Sprite[] DiceFaces { get; private set; }

        private static bool _initialized;

        public static void EnsureInitialized()
        {
            if (_initialized && RoundedTile != null) return;
            _initialized = true;

            RoundedTile = CreateRoundedSquareSprite(128, 22, 4);
            Circle = CreateCircleSprite(128);
            GlowRing = CreateGlowRingSprite(128);
            Airplane = CreateAirplaneSprite(128);
            CenterFinish = CreateCenterFinishSprite(256);

            DiceFaces = new Sprite[7];
            for (int v = 1; v <= 6; v++)
            {
                DiceFaces[v] = CreateDiceFaceSprite(128, v);
            }
        }

        private static Sprite ToSprite(Texture2D tex, Vector4 border = default)
        {
            tex.filterMode = FilterMode.Bilinear;
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.Apply();
            return Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, border);
        }

        private static Sprite CreateRoundedSquareSprite(int size, float radius, float borderWidth)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float half = size * 0.5f;
            float innerHalf = half - radius - 1f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Abs(x + 0.5f - half) - innerHalf;
                    float dy = Mathf.Abs(y + 0.5f - half) - innerHalf;
                    float dist = Mathf.Sqrt(Mathf.Max(dx, 0f) * Mathf.Max(dx, 0f) + Mathf.Max(dy, 0f) * Mathf.Max(dy, 0f))
                                 + Mathf.Min(Mathf.Max(dx, dy), 0f) - radius;

                    float alpha = Mathf.Clamp01(0.5f - dist);
                    if (alpha <= 0f)
                    {
                        pixels[y * size + x] = Color.clear;
                        continue;
                    }

                    // Subtle top-to-bottom sheen and soft border
                    float borderFactor = Mathf.Clamp01((dist + borderWidth) / borderWidth);
                    float grad = Mathf.Lerp(0.93f, 1.0f, (float)y / size);
                    float shade = Mathf.Lerp(grad, 0.80f, borderFactor * 0.55f);
                    pixels[y * size + x] = new Color(shade, shade, shade, alpha);
                }
            }

            tex.SetPixels(pixels);
            return ToSprite(tex, new Vector4(26f, 26f, 26f, 26f));
        }

        private static Sprite CreateCircleSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float half = size * 0.5f;
            float r = half - 2f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float dist = Mathf.Sqrt(dx * dx + dy * dy) - r;
                    float alpha = Mathf.Clamp01(0.5f - dist);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, alpha);
                }
            }

            tex.SetPixels(pixels);
            return ToSprite(tex);
        }

        private static Sprite CreateGlowRingSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float half = size * 0.5f;
            float ringR = half * 0.78f;
            float thickness = half * 0.16f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float d = Mathf.Abs(Mathf.Sqrt(dx * dx + dy * dy) - ringR);
                    float alpha = Mathf.Clamp01(1f - d / thickness);
                    alpha = alpha * alpha;
                    pixels[y * size + x] = new Color(1f, 0.96f, 0.45f, alpha);
                }
            }

            tex.SetPixels(pixels);
            return ToSprite(tex);
        }

        private static Sprite CreateAirplaneSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float half = size * 0.5f;

            // Signed distance function for a crisp top-down airplane pointing UP (+Y)
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    // Normalized coordinates in [-1, 1]
                    float nx = (x + 0.5f - half) / (half * 0.90f);
                    float ny = (y + 0.5f - half) / (half * 0.90f);
                    float ax = Mathf.Abs(nx);

                    // Fuselage: capsule along Y from -0.78 to +0.86, tapering at nose & tail
                    float bodyHalfW = ny > 0.35f
                        ? Mathf.Lerp(0.15f, 0.03f, Mathf.Clamp01((ny - 0.35f) / 0.52f))
                        : Mathf.Lerp(0.08f, 0.15f, Mathf.Clamp01((ny + 0.80f) / 1.15f));
                    float dBody = Mathf.Max(ax - bodyHalfW, Mathf.Max(ny - 0.86f, -0.78f - ny));

                    // Main swept wings: y around +0.18 at root sweeping back to -0.18 at tip (ax=0.88)
                    float wingFront = 0.24f - ax * 0.38f;
                    float wingBack = -0.06f - ax * 0.22f;
                    float dWing = Mathf.Max(ax - 0.88f, Mathf.Max(ny - wingFront, wingBack - ny));

                    // Tail stabilizer: y around -0.52 sweeping back to -0.72 at ax=0.40
                    float tailFront = -0.46f - ax * 0.30f;
                    float tailBack = -0.68f - ax * 0.18f;
                    float dTail = Mathf.Max(ax - 0.42f, Mathf.Max(ny - tailFront, tailBack - ny));

                    float d = Mathf.Min(dBody, Mathf.Min(dWing, dTail));
                    float pixelScale = 1f / (half * 0.90f);

                    float fillAlpha = Mathf.Clamp01((-d) / (pixelScale * 1.4f) + 0.5f);
                    float outlineAlpha = Mathf.Clamp01((0.055f - d) / (pixelScale * 1.4f) + 0.5f);

                    if (outlineAlpha <= 0f)
                    {
                        pixels[y * size + x] = Color.clear;
                    }
                    else
                    {
                        // White interior with crisp dark outline for contrast on any tile color
                        Color interior = Color.Lerp(new Color(0.88f, 0.90f, 0.95f, 1f), Color.white, Mathf.Clamp01(ny * 0.5f + 0.5f));
                        Color outline = new Color(0.12f, 0.14f, 0.18f, 1f);
                        Color c = Color.Lerp(outline, interior, fillAlpha);
                        c.a = outlineAlpha;
                        pixels[y * size + x] = c;
                    }
                }
            }

            tex.SetPixels(pixels);
            return ToSprite(tex);
        }

        private static Sprite CreateDiceFaceSprite(int size, int value)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float half = size * 0.5f;
            float radius = size * 0.18f;
            float innerHalf = half - radius - 2f;

            Vector2[] pips = value switch
            {
                1 => new[] { new Vector2(0f, 0f) },
                2 => new[] { new Vector2(-0.46f, 0.46f), new Vector2(0.46f, -0.46f) },
                3 => new[] { new Vector2(-0.48f, 0.48f), new Vector2(0f, 0f), new Vector2(0.48f, -0.48f) },
                4 => new[] { new Vector2(-0.46f, 0.46f), new Vector2(0.46f, 0.46f), new Vector2(-0.46f, -0.46f), new Vector2(0.46f, -0.46f) },
                5 => new[] { new Vector2(-0.48f, 0.48f), new Vector2(0.48f, 0.48f), new Vector2(0f, 0f), new Vector2(-0.48f, -0.48f), new Vector2(0.48f, -0.48f) },
                _ => new[] { new Vector2(-0.46f, 0.50f), new Vector2(0.46f, 0.50f), new Vector2(-0.46f, 0f), new Vector2(0.46f, 0f), new Vector2(-0.46f, -0.50f), new Vector2(0.46f, -0.50f) }
            };

            Color pipColor = (value == 1 || value == 4)
                ? new Color(0.86f, 0.18f, 0.22f, 1f)
                : new Color(0.14f, 0.18f, 0.25f, 1f);
            float pipR = value == 1 ? size * 0.125f : size * 0.088f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = Mathf.Abs(x + 0.5f - half) - innerHalf;
                    float dy = Mathf.Abs(y + 0.5f - half) - innerHalf;
                    float dist = Mathf.Sqrt(Mathf.Max(dx, 0f) * Mathf.Max(dx, 0f) + Mathf.Max(dy, 0f) * Mathf.Max(dy, 0f))
                                 + Mathf.Min(Mathf.Max(dx, dy), 0f) - radius;

                    float alpha = Mathf.Clamp01(0.5f - dist);
                    if (alpha <= 0f)
                    {
                        pixels[y * size + x] = Color.clear;
                        continue;
                    }

                    // Ivory die face with crisp border
                    float border = Mathf.Clamp01((dist + 4.5f) / 4.5f);
                    Color baseCol = Color.Lerp(new Color(0.99f, 0.98f, 0.95f, 1f), new Color(0.74f, 0.72f, 0.68f, 1f), border * 0.75f);

                    // Draw pips
                    for (int p = 0; p < pips.Length; p++)
                    {
                        float px = half + pips[p].x * (half * 0.68f);
                        float py = half + pips[p].y * (half * 0.68f);
                        float pd = Mathf.Sqrt((x + 0.5f - px) * (x + 0.5f - px) + (y + 0.5f - py) * (y + 0.5f - py)) - pipR;
                        float pa = Mathf.Clamp01(0.5f - pd);
                        if (pa > 0f)
                            baseCol = Color.Lerp(baseCol, pipColor, pa);
                    }

                    baseCol.a = alpha;
                    pixels[y * size + x] = baseCol;
                }
            }

            tex.SetPixels(pixels);
            return ToSprite(tex);
        }

        private static Sprite CreateCenterFinishSprite(int size)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            var pixels = new Color[size * size];
            float half = size * 0.5f;

            Color red = new Color(0.91f, 0.29f, 0.37f, 1f);
            Color yellow = new Color(0.96f, 0.73f, 0.24f, 1f);
            Color blue = new Color(0.23f, 0.51f, 0.96f, 1f);
            Color green = new Color(0.15f, 0.76f, 0.42f, 1f);
            Color border = new Color(0.98f, 0.97f, 0.94f, 1f);
            Color gold = new Color(1.0f, 0.88f, 0.36f, 1f);

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - half;
                    float dy = y + 0.5f - half;
                    float distCenter = Mathf.Sqrt(dx * dx + dy * dy);

                    // Outer rounded border
                    if (x < 5 || x >= size - 5 || y < 5 || y >= size - 5)
                    {
                        pixels[y * size + x] = border;
                        continue;
                    }

                    // Diagonal lines separating the 4 home triangles
                    float diagDist = Mathf.Min(Mathf.Abs(dx - dy), Mathf.Abs(dx + dy));
                    if (diagDist < 3.5f)
                    {
                        pixels[y * size + x] = border;
                        continue;
                    }

                    // Center gold medallion
                    if (distCenter < size * 0.16f)
                    {
                        pixels[y * size + x] = distCenter > size * 0.135f ? border : gold;
                        continue;
                    }

                    // Determine triangle: Left=Red, Top=Yellow, Right=Blue, Bottom=Green
                    Color tri;
                    if (Mathf.Abs(dy) >= Mathf.Abs(dx))
                        tri = dy > 0 ? yellow : green;
                    else
                        tri = dx < 0 ? red : blue;

                    pixels[y * size + x] = tri;
                }
            }

            tex.SetPixels(pixels);
            return ToSprite(tex);
        }
    }
}
