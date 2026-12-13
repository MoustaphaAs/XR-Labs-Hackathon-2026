using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace TrafficDemo.EditorTools
{
    // Draws the UI icons (original vector-style artwork, 4x4 supersampled) and the soft mist texture into PNG assets, and
    // collects the icons in Config/UiIcons.asset. Deterministic: rebuilding gives the same files.
    public static class IconBuilder
    {
        const string Dir = "Assets/TrafficDemo/UI/Icons", AssetPath = "Assets/TrafficDemo/Config/UiIcons.asset";
        public const string MistTexturePath = "Assets/TrafficDemo/UI/Mist.png";
        const int N = 128, SS = 4;

        // ---- a tiny coverage rasterizer: normalized coordinates, (0,0) bottom-left, premultiplied colour ----
        sealed class Canvas
        {
            public readonly Color[] px = new Color[N * N];
            Rect? clip;
            public void Clip(float x0, float y0, float x1, float y1) => clip = Rect.MinMaxRect(x0, y0, x1, y1);
            public void NoClip() => clip = null;

            public void Shape(Func<float, float, bool> inside, Color c, float x0 = 0, float y0 = 0, float x1 = 1, float y1 = 1, bool erase = false)
            {
                int ix0 = Mathf.Max(0, Mathf.FloorToInt(x0 * N) - 1), ix1 = Mathf.Min(N - 1, Mathf.CeilToInt(x1 * N) + 1);
                int iy0 = Mathf.Max(0, Mathf.FloorToInt(y0 * N) - 1), iy1 = Mathf.Min(N - 1, Mathf.CeilToInt(y1 * N) + 1);
                for (int y = iy0; y <= iy1; y++)
                    for (int x = ix0; x <= ix1; x++)
                    {
                        int hit = 0;
                        for (int sy = 0; sy < SS; sy++)
                            for (int sx = 0; sx < SS; sx++)
                            {
                                float u = (x + (sx + 0.5f) / SS) / N, v = (y + (sy + 0.5f) / SS) / N;
                                if (clip.HasValue && !clip.Value.Contains(new Vector2(u, v))) continue;
                                if (inside(u, v)) hit++;
                            }
                        if (hit == 0) continue;
                        float cov = hit / (float)(SS * SS); int i = y * N + x;
                        if (erase) { px[i] *= 1f - cov; continue; }
                        float a = cov * c.a;
                        px[i] = new Color(c.r * a, c.g * a, c.b * a, a) + px[i] * (1f - a);
                    }
            }

            public void Circle(float cx, float cy, float r, Color c, bool erase = false) =>
                Shape((u, v) => (u - cx) * (u - cx) + (v - cy) * (v - cy) <= r * r, c, cx - r, cy - r, cx + r, cy + r, erase);

            public void Ring(float cx, float cy, float r, float w, Color c, float a0 = 0, float a1 = 360) =>
                Shape((u, v) =>
                {
                    float d = Mathf.Sqrt((u - cx) * (u - cx) + (v - cy) * (v - cy));
                    if (Mathf.Abs(d - r) > w * 0.5f) return false;
                    float ang = Mathf.Repeat(Mathf.Atan2(v - cy, u - cx) * Mathf.Rad2Deg, 360f);
                    return a1 - a0 >= 360f || (ang >= a0 && ang <= a1);
                }, c, cx - r - w, cy - r - w, cx + r + w, cy + r + w);

            public void Line(float ax, float ay, float bx, float by, float w, Color c, bool erase = false) =>
                Shape((u, v) =>
                {
                    float dx = bx - ax, dy = by - ay, t = Mathf.Clamp01(((u - ax) * dx + (v - ay) * dy) / Mathf.Max(1e-6f, dx * dx + dy * dy));
                    float ex = u - (ax + t * dx), ey = v - (ay + t * dy);
                    return ex * ex + ey * ey <= w * w * 0.25f;
                }, c, Mathf.Min(ax, bx) - w, Mathf.Min(ay, by) - w, Mathf.Max(ax, bx) + w, Mathf.Max(ay, by) + w, erase);

            public void Poly(Color c, params Vector2[] p)
            {
                float x0 = 1, y0 = 1, x1 = 0, y1 = 0; foreach (var q in p) { x0 = Mathf.Min(x0, q.x); y0 = Mathf.Min(y0, q.y); x1 = Mathf.Max(x1, q.x); y1 = Mathf.Max(y1, q.y); }
                Shape((u, v) =>
                {
                    bool inside = false;
                    for (int i = 0, j = p.Length - 1; i < p.Length; j = i++)
                        if ((p[i].y > v) != (p[j].y > v) && u < (p[j].x - p[i].x) * (v - p[i].y) / (p[j].y - p[i].y) + p[i].x) inside = !inside;
                    return inside;
                }, c, x0, y0, x1, y1);
            }

            public void Box(float x0, float y0, float x1, float y1, float rad, Color c, bool erase = false) =>
                Shape((u, v) =>
                {
                    float qx = Mathf.Max(Mathf.Max(x0 + rad - u, u - (x1 - rad)), 0f), qy = Mathf.Max(Mathf.Max(y0 + rad - v, v - (y1 - rad)), 0f);
                    return u >= x0 && u <= x1 && v >= y0 && v <= y1 && qx * qx + qy * qy <= rad * rad + 1e-9f;
                }, c, x0, y0, x1, y1, erase);

            public Texture2D ToTexture(string name)
            {
                var t = new Texture2D(N, N, TextureFormat.RGBA32, false) { name = name };
                var o = new Color[N * N];
                for (int i = 0; i < o.Length; i++) { var p = px[i]; o[i] = p.a > 1e-4f ? new Color(p.r / p.a, p.g / p.a, p.b / p.a, p.a) : new Color(1, 1, 1, 0); }
                t.SetPixels(o); t.Apply(); return t;
            }
        }

        static Color Hex(uint v, float a = 1f) => new Color(((v >> 16) & 255) / 255f, ((v >> 8) & 255) / 255f, (v & 255) / 255f, a);
        static Vector2 V(float x, float y) => new Vector2(x, y);
        static readonly Color White = Hex(0xF4F6F8), Dark = Hex(0x15171A), Sun = Hex(0xFFC433), SunRay = Hex(0xFFAA1F);

        static void Cloud(Canvas c, float ox, float oy, float s, Color col, bool shadow = true)
        {
            void Body(Color k, float dy)
            {
                c.Circle(ox + (0.36f - 0.5f) * s + 0.5f, oy + (0.45f - 0.5f) * s + 0.5f + dy, 0.15f * s, k);
                c.Circle(ox + (0.55f - 0.5f) * s + 0.5f, oy + (0.53f - 0.5f) * s + 0.5f + dy, 0.20f * s, k);
                c.Circle(ox + (0.73f - 0.5f) * s + 0.5f, oy + (0.44f - 0.5f) * s + 0.5f + dy, 0.13f * s, k);
                c.Box(ox + (0.22f - 0.5f) * s + 0.5f, oy + (0.30f - 0.5f) * s + 0.5f + dy, ox + (0.86f - 0.5f) * s + 0.5f, oy + (0.44f - 0.5f) * s + 0.5f + dy, 0.07f * s, k);
            }
            if (shadow) Body(new Color(0, 0, 0, 0.25f), -0.025f);
            Body(col, 0f);
        }

        static void SunGlyph(Canvas c, float cx, float cy, float r, int rays, float a0 = 0, float a1 = 360)
        {
            for (int i = 0; i < rays; i++)
            {
                float a = (a0 + (a1 - a0) * (rays == 1 ? 0.5f : i / (float)(a1 - a0 >= 360 ? rays : rays - 1))) * Mathf.Deg2Rad;
                c.Line(cx + Mathf.Cos(a) * r * 1.45f, cy + Mathf.Sin(a) * r * 1.45f, cx + Mathf.Cos(a) * r * 2.05f, cy + Mathf.Sin(a) * r * 2.05f, 0.065f, SunRay);
            }
            c.Circle(cx, cy, r, Sun);
            c.Circle(cx - r * 0.25f, cy + r * 0.25f, r * 0.45f, new Color(1f, 0.93f, 0.6f, 0.55f));
        }

        static void Star(Canvas c, float cx, float cy, float r, Color col, int points = 5, float inner = 0.45f)
        {
            var p = new Vector2[points * 2];
            for (int i = 0; i < p.Length; i++) { float a = (90f + i * 180f / points) * Mathf.Deg2Rad, rr = i % 2 == 0 ? r : r * inner; p[i] = V(cx + Mathf.Cos(a) * rr, cy + Mathf.Sin(a) * rr); }
            c.Poly(col, p);
        }

        static void Flag(Canvas c, Action<float, float, float, float> draw)
        {
            const float x0 = 0.05f, y0 = 0.19f, x1 = 0.95f, y1 = 0.81f;
            c.Box(x0 - 0.02f, y0 - 0.02f, x1 + 0.02f, y1 + 0.02f, 0.06f, new Color(0, 0, 0, 0.55f));
            c.Clip(x0, y0, x1, y1); draw(x0, y0, x1, y1); c.NoClip();
            // rounded corners: erase outside a rounded rectangle
            c.Shape((u, v) =>
            {
                const float r = 0.045f; if (u < x0 || u > x1 || v < y0 || v > y1) return false;
                float qx = Mathf.Max(Mathf.Max(x0 + r - u, u - (x1 - r)), 0f), qy = Mathf.Max(Mathf.Max(y0 + r - v, v - (y1 - r)), 0f);
                return qx * qx + qy * qy > r * r;
            }, Color.clear, x0, y0, x1, y1, erase: true);
            c.Box(x0, y1 - 0.05f, x1, y1, 0.0f, new Color(1, 1, 1, 0.10f)); // soft sheen
        }

        static readonly Dictionary<string, Action<Canvas>> Art = new Dictionary<string, Action<Canvas>>
        {
            // weather
            ["w_sunny"] = c => SunGlyph(c, 0.5f, 0.5f, 0.2f, 8),
            ["w_cloudy"] = c => { SunGlyph(c, 0.66f, 0.66f, 0.13f, 6, 0, 300); Cloud(c, -0.04f, -0.06f, 1.0f, White); },
            ["w_fog"] = c =>
            {
                Cloud(c, 0f, 0.12f, 0.8f, Hex(0xD8DEE3));
                c.Line(0.16f, 0.34f, 0.84f, 0.34f, 0.075f, Hex(0xB9C3CA)); c.Line(0.10f, 0.22f, 0.70f, 0.22f, 0.075f, Hex(0xA6B1B9)); c.Line(0.30f, 0.10f, 0.90f, 0.10f, 0.075f, Hex(0x93A0A9));
            },
            ["w_rain"] = c =>
            {
                Cloud(c, 0f, 0.14f, 0.9f, Hex(0xC4CDD6));
                for (int i = 0; i < 3; i++) { float x = 0.32f + i * 0.17f; c.Line(x, 0.30f, x - 0.06f, 0.12f, 0.06f, Hex(0x3E9BFF)); }
            },
            ["w_snow"] = c =>
            {
                Cloud(c, 0f, 0.14f, 0.9f, Hex(0xE3EAF0));
                for (int i = 0; i < 3; i++)
                {
                    float x = 0.30f + i * 0.2f, y = i == 1 ? 0.14f : 0.22f, r = 0.065f;
                    for (int k = 0; k < 3; k++) { float a = k * 60f * Mathf.Deg2Rad; c.Line(x - Mathf.Cos(a) * r, y - Mathf.Sin(a) * r, x + Mathf.Cos(a) * r, y + Mathf.Sin(a) * r, 0.035f, Hex(0xBFE3FF)); }
                }
            },
            // languages
            ["flag_en"] = c => Flag(c, (x0, y0, x1, y1) =>
            {
                float cx = (x0 + x1) / 2, cy = (y0 + y1) / 2, h = y1 - y0;
                c.Box(x0, y0, x1, y1, 0, Hex(0x012169));
                c.Line(x0, y0, x1, y1, h * 0.22f, White); c.Line(x0, y1, x1, y0, h * 0.22f, White);
                c.Line(x0, y0, x1, y1, h * 0.08f, Hex(0xC8102E)); c.Line(x0, y1, x1, y0, h * 0.08f, Hex(0xC8102E));
                c.Box(x0, cy - h * 0.17f, x1, cy + h * 0.17f, 0, White); c.Box(cx - h * 0.17f, y0, cx + h * 0.17f, y1, 0, White);
                c.Box(x0, cy - h * 0.1f, x1, cy + h * 0.1f, 0, Hex(0xC8102E)); c.Box(cx - h * 0.1f, y0, cx + h * 0.1f, y1, 0, Hex(0xC8102E));
            }),
            ["flag_fr"] = c => Flag(c, (x0, y0, x1, y1) =>
            {
                float w = (x1 - x0) / 3; c.Box(x0, y0, x0 + w, y1, 0, Hex(0x0055A4)); c.Box(x0 + w, y0, x0 + 2 * w, y1, 0, White); c.Box(x0 + 2 * w, y0, x1, y1, 0, Hex(0xEF4135));
            }),
            ["flag_nl"] = c => Flag(c, (x0, y0, x1, y1) =>
            {
                float h = (y1 - y0) / 3; c.Box(x0, y1 - h, x1, y1, 0, Hex(0xAE1C28)); c.Box(x0, y0 + h, x1, y1 - h, 0, White); c.Box(x0, y0, x1, y0 + h, 0, Hex(0x21468B));
            }),
            // time of day (difficulty)
            ["tod_morning"] = c =>
            {
                c.Clip(0, 0.30f, 1, 1); SunGlyph(c, 0.5f, 0.30f, 0.21f, 5, 20, 160); c.NoClip();
                c.Circle(0.5f, 0.30f, 0.21f, Hex(0xFF9A3C)); c.Box(0, 0, 1, 0.30f, 0, Color.clear, erase: true);
                c.Line(0.08f, 0.27f, 0.92f, 0.27f, 0.06f, Hex(0xFFB66E)); c.Line(0.24f, 0.15f, 0.76f, 0.15f, 0.05f, Hex(0xE88A4A, 0.8f));
            },
            ["tod_midday"] = c => { SunGlyph(c, 0.5f, 0.56f, 0.19f, 8); c.Line(0.1f, 0.12f, 0.9f, 0.12f, 0.05f, Hex(0x9FD3FF)); },
            ["tod_evening"] = c =>
            {
                c.Circle(0.46f, 0.56f, 0.27f, Hex(0xF6E3A0)); c.Circle(0.60f, 0.66f, 0.23f, Color.clear, erase: true);
                Star(c, 0.76f, 0.34f, 0.06f, Hex(0xFFF2C2)); Star(c, 0.68f, 0.82f, 0.045f, Hex(0xFFF2C2)); Star(c, 0.86f, 0.62f, 0.035f, Hex(0xFFF2C2));
                c.Line(0.1f, 0.12f, 0.9f, 0.12f, 0.05f, Hex(0x8C6BD6));
            },
            // modes
            ["m_tutorial"] = c =>
            {
                c.Poly(White, V(0.5f, 0.76f), V(0.92f, 0.58f), V(0.5f, 0.40f), V(0.08f, 0.58f));
                c.Poly(White, V(0.27f, 0.50f), V(0.73f, 0.50f), V(0.71f, 0.28f), V(0.29f, 0.28f));
                c.Line(0.83f, 0.56f, 0.83f, 0.33f, 0.035f, Sun); c.Circle(0.83f, 0.31f, 0.045f, Sun);
            },
            ["m_training"] = c =>
            {
                c.Poly(Hex(0xFFC433), V(0.5f, 0.88f), V(0.94f, 0.13f), V(0.06f, 0.13f));
                c.Line(0.5f, 0.64f, 0.5f, 0.38f, 0.085f, Dark); c.Circle(0.5f, 0.24f, 0.05f, Dark);
            },
            ["m_endless"] = c => { c.Ring(0.32f, 0.5f, 0.15f, 0.075f, White); c.Ring(0.68f, 0.5f, 0.15f, 0.075f, White); },
            ["m_timer"] = c =>
            {
                c.Ring(0.5f, 0.44f, 0.30f, 0.075f, White); c.Line(0.5f, 0.44f, 0.5f, 0.64f, 0.065f, Sun); c.Line(0.5f, 0.44f, 0.64f, 0.36f, 0.05f, White);
                c.Circle(0.5f, 0.44f, 0.045f, White); c.Line(0.5f, 0.76f, 0.5f, 0.84f, 0.06f, White); c.Box(0.40f, 0.83f, 0.60f, 0.91f, 0.03f, White);
            },
            ["m_demo"] = c => Star(c, 0.5f, 0.48f, 0.38f, Sun),
            // actions
            ["a_play"] = c => c.Poly(White, V(0.32f, 0.18f), V(0.32f, 0.82f), V(0.84f, 0.5f)),
            ["a_restart"] = c => { c.Ring(0.5f, 0.48f, 0.28f, 0.085f, White, 40, 330); c.Poly(White, V(0.64f, 0.85f), V(0.84f, 0.62f), V(0.56f, 0.60f)); },
            ["a_home"] = c =>
            {
                c.Poly(White, V(0.5f, 0.86f), V(0.92f, 0.50f), V(0.08f, 0.50f)); c.Box(0.20f, 0.12f, 0.80f, 0.54f, 0.02f, White);
                c.Box(0.42f, 0.12f, 0.58f, 0.36f, 0.02f, Color.clear, erase: true);
            },
            ["a_back"] = c => { c.Line(0.62f, 0.80f, 0.34f, 0.5f, 0.1f, White); c.Line(0.34f, 0.5f, 0.62f, 0.20f, 0.1f, White); },
            ["a_tracking"] = c =>
            {
                var p = new Vector2[6]; for (int i = 0; i < 6; i++) { float a = (30 + 60 * i) * Mathf.Deg2Rad; p[i] = V(0.5f + Mathf.Cos(a) * 0.30f, 0.44f + Mathf.Sin(a) * 0.30f); }
                c.Poly(White, p); c.Circle(0.5f, 0.44f, 0.17f, Color.clear, true); c.Circle(0.5f, 0.44f, 0.08f, Sun);
                c.Ring(0.5f, 0.44f, 0.42f, 0.05f, Hex(0x9FD3FF), 60, 120); c.Ring(0.5f, 0.44f, 0.52f, 0.05f, Hex(0x9FD3FF, 0.7f), 65, 115);
            },
            ["a_recalibrate"] = c =>
            {
                c.Ring(0.5f, 0.5f, 0.27f, 0.065f, White);
                c.Line(0.5f, 0.06f, 0.5f, 0.28f, 0.06f, White); c.Line(0.5f, 0.72f, 0.5f, 0.94f, 0.06f, White);
                c.Line(0.06f, 0.5f, 0.28f, 0.5f, 0.06f, White); c.Line(0.72f, 0.5f, 0.94f, 0.5f, 0.06f, White); c.Circle(0.5f, 0.5f, 0.07f, Sun);
            },
            ["a_recenter"] = c =>
            {
                c.Line(0.5f, 0.16f, 0.5f, 0.84f, 0.07f, White); c.Line(0.16f, 0.5f, 0.84f, 0.5f, 0.07f, White);
                c.Poly(White, V(0.5f, 0.95f), V(0.38f, 0.78f), V(0.62f, 0.78f)); c.Poly(White, V(0.5f, 0.05f), V(0.38f, 0.22f), V(0.62f, 0.22f));
                c.Poly(White, V(0.05f, 0.5f), V(0.22f, 0.38f), V(0.22f, 0.62f)); c.Poly(White, V(0.95f, 0.5f), V(0.78f, 0.38f), V(0.78f, 0.62f));
                c.Circle(0.5f, 0.5f, 0.09f, Sun);
            },
            ["a_ambulance"] = c => { c.Circle(0.5f, 0.5f, 0.42f, White); c.Box(0.42f, 0.24f, 0.58f, 0.76f, 0.02f, Hex(0xE5322D)); c.Box(0.24f, 0.42f, 0.76f, 0.58f, 0.02f, Hex(0xE5322D)); },
            ["a_practice"] = c => { c.Ring(0.5f, 0.5f, 0.36f, 0.07f, White); c.Ring(0.5f, 0.5f, 0.2f, 0.07f, White); c.Circle(0.5f, 0.5f, 0.07f, Hex(0xE5322D)); },
            // incidents
            ["i_distracted"] = c =>
            {
                c.Box(0.31f, 0.10f, 0.69f, 0.90f, 0.08f, White); c.Box(0.36f, 0.24f, 0.64f, 0.80f, 0.02f, Hex(0x3D7BD9)); c.Circle(0.5f, 0.165f, 0.035f, Dark);
                c.Line(0.42f, 0.66f, 0.58f, 0.66f, 0.04f, White); c.Line(0.42f, 0.56f, 0.54f, 0.56f, 0.04f, White);
            },
            ["i_early"] = c => { Star(c, 0.5f, 0.5f, 0.44f, Hex(0xFF5A3C), 10, 0.55f); Star(c, 0.5f, 0.5f, 0.24f, Hex(0xFFD23F), 10, 0.55f); },
            ["i_emergency"] = c =>
            {
                c.Clip(0, 0.38f, 1, 1); c.Circle(0.5f, 0.38f, 0.26f, Hex(0x2E7BFF)); c.NoClip(); c.Box(0.18f, 0.18f, 0.82f, 0.36f, 0.03f, White);
                c.Line(0.5f, 0.74f, 0.5f, 0.92f, 0.06f, Hex(0x9FD3FF)); c.Line(0.2f, 0.62f, 0.08f, 0.74f, 0.06f, Hex(0x9FD3FF)); c.Line(0.8f, 0.62f, 0.92f, 0.74f, 0.06f, Hex(0x9FD3FF));
                c.Circle(0.42f, 0.48f, 0.05f, new Color(1, 1, 1, 0.6f));
            },
            ["i_inaction"] = c =>
            {
                c.Box(0.22f, 0.82f, 0.78f, 0.9f, 0.02f, White); c.Box(0.22f, 0.10f, 0.78f, 0.18f, 0.02f, White);
                c.Poly(White, V(0.28f, 0.80f), V(0.72f, 0.80f), V(0.5f, 0.5f)); c.Poly(White, V(0.28f, 0.20f), V(0.72f, 0.20f), V(0.5f, 0.5f));
                c.Poly(Sun, V(0.36f, 0.22f), V(0.64f, 0.22f), V(0.5f, 0.36f));
            },
            ["i_whistle"] = c =>
            {   // Update 5: police whistle (round chamber, mouthpiece, sound lines) for the guided distracted-driver lesson
                c.Circle(0.40f, 0.40f, 0.24f, White); c.Circle(0.40f, 0.40f, 0.09f, Dark);
                c.Box(0.40f, 0.48f, 0.88f, 0.64f, 0.04f, White); c.Box(0.30f, 0.56f, 0.46f, 0.66f, 0.02f, White);
                c.Line(0.70f, 0.78f, 0.80f, 0.92f, 0.045f, Sun); c.Line(0.82f, 0.74f, 0.96f, 0.82f, 0.045f, Sun); c.Line(0.58f, 0.80f, 0.60f, 0.95f, 0.045f, Sun);
            },
            ["h_score"] = c => Star(c, 0.5f, 0.48f, 0.4f, Sun),
        };

        public static IReadOnlyCollection<string> Names => Art.Keys;

        [MenuItem("XR Labs/Road Police/Build UI Icons")]
        public static UiIcons Build()
        {
            Directory.CreateDirectory(Dir);
            var list = new List<Texture2D>();
            foreach (var kv in Art)
            {
                var c = new Canvas(); kv.Value(c);
                string path = $"{Dir}/{kv.Key}.png";
                var t = c.ToTexture(kv.Key); File.WriteAllBytes(path, t.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(t);
                list.Add(Import(path, true));
            }
            WriteMist(); Import(MistTexturePath, true, TextureWrapMode.Clamp);
            var asset = AssetDatabase.LoadAssetAtPath<UiIcons>(AssetPath);
            if (!asset) { asset = ScriptableObject.CreateInstance<UiIcons>(); AssetDatabase.CreateAsset(asset, AssetPath); }
            asset.icons = list; EditorUtility.SetDirty(asset); AssetDatabase.SaveAssets();
            Debug.Log($"[RoadPolice] UI icons built: {list.Count}");
            return asset;
        }

        // Soft, lumpy mist puff (alpha only, white): radial falloff times smooth noise.
        static void WriteMist()
        {
            const int M = 128; var t = new Texture2D(M, M, TextureFormat.RGBA32, false); var o = new Color[M * M];
            for (int y = 0; y < M; y++) for (int x = 0; x < M; x++)
            {
                float u = (x + 0.5f) / M * 2 - 1, v = (y + 0.5f) / M * 2 - 1, r = Mathf.Sqrt(u * u + v * v);
                float n = 0, amp = 0.5f, f = 3f; for (int k = 0; k < 4; k++) { n += amp * Mathf.PerlinNoise(x / (float)M * f + 3.7f * k, y / (float)M * f + 9.1f * k); amp *= 0.5f; f *= 2f; }
                float fall = Mathf.Clamp01(1f - r); fall = fall * fall * (3 - 2 * fall);
                o[y * M + x] = new Color(1, 1, 1, Mathf.Clamp01(fall * (0.55f + 0.9f * n) - 0.05f));
            }
            t.SetPixels(o); t.Apply(); File.WriteAllBytes(MistTexturePath, t.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(t);
        }

        static Texture2D Import(string path, bool alpha, TextureWrapMode wrap = TextureWrapMode.Clamp)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var ti = (TextureImporter)AssetImporter.GetAtPath(path);
            ti.textureType = TextureImporterType.Default; ti.alphaIsTransparency = alpha; ti.mipmapEnabled = true; ti.wrapMode = wrap;
            ti.filterMode = FilterMode.Trilinear; ti.textureCompression = TextureImporterCompression.Uncompressed; ti.maxTextureSize = 128; ti.sRGBTexture = true;
            var android = ti.GetPlatformTextureSettings("Android"); android.overridden = true; android.format = TextureImporterFormat.RGBA32; android.maxTextureSize = 128; ti.SetPlatformTextureSettings(android);
            ti.SaveAndReimport();
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        public static void BuildBatch() { Build(); EditorApplication.Exit(0); }
    }
}
