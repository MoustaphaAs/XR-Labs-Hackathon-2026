using System;
using System.Collections.Generic;
using UnityEngine;

namespace TrafficDemo
{
    // Minimal world-space UI made of quads and TextMesh (no uGUI dependency): readable in VR, hit-tested by rays.
    // Visible face and text face -Z: orient the panel with LookRotation(panel - viewer).
    // Style: dark panel with a hi-vis accent edge; text buttons and icon tiles (icon + short caption, or icon only).
    // Hover = accent highlight (and a slightly larger icon); selected = blue fill with an accent bar.
    public sealed class WorldPanel : MonoBehaviour
    {
        public sealed class Button
        {
            public string Id; public Func<string> Label; public Action OnClick; public bool Selected, Enabled = true;
            public Rect Rect; public Renderer Quad; public TextMesh Text; public Transform Root;
            public Func<Texture> Icon; public Renderer IconQuad, Bar; public float IconSize;
        }

        public Font font; public Func<float, float, Material> mono;   // (value, emission) -> shared material
        public Func<Color, Material> colour;                           // accent fills (null: grey values only)
        public Material iconMaterial;                                  // alpha-blended, takes _MainTex and _Color (Sprites/Default)
        public float width = 1.2f;
        public static readonly Color Accent = new Color(1f, 0.78f, 0.12f), SelectedFill = new Color(0.16f, 0.30f, 0.52f);
        public readonly List<Button> Buttons = new List<Button>();
        readonly List<(TextMesh tm, Func<string> text)> labels = new List<(TextMesh, Func<string>)>();
        readonly List<(Renderer r, Func<Texture> tex)> images = new List<(Renderer, Func<Texture>)>();
        readonly Dictionary<Texture, Material> iconMats = new Dictionary<Texture, Material>();
        Transform content; Renderer background; float cursorY; public Button Hover { get; private set; }
        public float Height { get; private set; }

        Material Fill(Color c, float grey) => colour != null ? colour(c) : mono(grey, 1f);

        public void Clear()
        {
            if (content) Destroy(content.gameObject);
            content = new GameObject("content").transform; content.SetParent(transform, false);
            Buttons.Clear(); labels.Clear(); images.Clear(); Hover = null; cursorY = -0.06f;
            var bg = Quad("background", content); background = bg; background.sharedMaterial = mono(0.05f, 1f);
            var edge = Quad("edge", bg.transform); edge.transform.localPosition = new Vector3(0, 0.5f, -0.001f); edge.transform.localScale = new Vector3(1f, 0.014f, 1f);
            edge.sharedMaterial = Fill(Accent, 1f);
        }

        static Renderer Quad(string name, Transform parent)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(q.GetComponent<Collider>()); q.name = name;
            q.transform.SetParent(parent, false); var r = q.GetComponent<Renderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; return r;
        }

        TextMesh MakeText(Vector3 pos, float height, TextAnchor anchor, float value = 1f, int fontSize = 64)
        {
            var go = new GameObject("text"); go.transform.SetParent(content, false); go.transform.localPosition = pos + new Vector3(0, 0, -0.004f);
            var tm = go.AddComponent<TextMesh>(); tm.font = font; tm.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            tm.fontSize = fontSize; tm.characterSize = height / (fontSize * 0.1f); tm.anchor = anchor; tm.alignment = anchor == TextAnchor.MiddleLeft || anchor == TextAnchor.UpperLeft ? TextAlignment.Left : TextAlignment.Center; tm.lineSpacing = 1.05f;
            tm.color = new Color(value, value, value); tm.richText = true; return tm;
        }

        Material IconMat(Texture t)
        {
            if (!t) return null;
            if (iconMats.TryGetValue(t, out var m) && m) return m;
            m = iconMaterial ? new Material(iconMaterial) : new Material(Shader.Find("Sprites/Default"));
            m.mainTexture = t; m.color = Color.white; m.renderQueue = 3100; iconMats[t] = m; return m;
        }

        Renderer Image(Transform parent, Vector3 pos, float size, Func<Texture> tex)
        {
            var r = Quad("icon", parent); r.transform.localPosition = pos + new Vector3(0, 0, -0.003f); r.transform.localScale = new Vector3(size, size, 1f);
            var t = tex?.Invoke(); r.sharedMaterial = IconMat(t); r.enabled = t; return r;
        }

        public TextMesh Label(Func<string> text, float height = 0.045f, float value = 1f, float gapAfter = 0.02f, bool left = false)
        {
            var tm = MakeText(new Vector3(left ? -width * 0.5f + 0.06f : 0, cursorY, 0), height, left ? TextAnchor.UpperLeft : TextAnchor.UpperCenter, value);
            labels.Add((tm, text)); tm.text = text();
            int lines = Mathf.Max(1, tm.text.Split('\n').Length);
            cursorY -= height * 1.3f * lines + gapAfter; return tm;
        }

        public void Space(float h) => cursorY -= h;

        // A centred strip of small images (not buttons), e.g. the HUD's mode / shift / weather icons; text after them is optional.
        public void Icons(float h, Func<string> trailing, params Func<Texture>[] icons)
        {
            float gap = h * 0.25f, textW = trailing != null ? width * 0.45f : 0f, total = icons.Length * h + (icons.Length - 1) * gap + (trailing != null ? gap + textW : 0f);
            float x = -total * 0.5f + h * 0.5f;
            foreach (var f in icons) { images.Add((Image(content, new Vector3(x, cursorY - h * 0.5f, 0), h, f), f)); x += h + gap; }
            if (trailing != null) { var tm = MakeText(new Vector3(x - h * 0.5f, cursorY - h * 0.5f, 0), h * 0.42f, TextAnchor.MiddleLeft, 0.75f); labels.Add((tm, trailing)); tm.text = trailing(); }
            cursorY -= h + 0.015f;
        }

        // One row of buttons of equal width.
        public void Row(params (string id, Func<string> label, Action click)[] items) => RowSized(0.1f, items);
        public void RowSized(float h, params (string id, Func<string> label, Action click)[] items)
        {
            var tiles = new (string, Func<Texture>, Func<string>, Action)[items.Length];
            for (int i = 0; i < items.Length; i++) tiles[i] = (items[i].id, null, items[i].label, items[i].click);
            TileRow(h, tiles);
        }

        // Icon tiles: icon above a short caption, or the icon alone (caption null), or text alone (icon null).
        public void TileRow(float h, params (string id, Func<Texture> icon, Func<string> caption, Action click)[] items)
        {
            float gap = 0.02f, w = (width - 0.12f - gap * (items.Length - 1)) / items.Length, x = -width * 0.5f + 0.06f;
            foreach (var it in items)
            {
                var b = new Button { Id = it.id, Label = it.caption ?? (() => ""), OnClick = it.click, Icon = it.icon, Rect = new Rect(x, cursorY - h, w, h) };
                var root = new GameObject("button_" + it.id).transform; root.SetParent(content, false); b.Root = root;
                Vector3 c = new Vector3(x + w * 0.5f, cursorY - h * 0.5f, 0);
                b.Quad = Quad("fill", root); b.Quad.transform.localPosition = c + new Vector3(0, 0, -0.002f); b.Quad.transform.localScale = new Vector3(w, h, 1);
                b.Bar = Quad("bar", root); b.Bar.transform.localPosition = new Vector3(c.x, cursorY - h + 0.006f, -0.0025f); b.Bar.transform.localScale = new Vector3(w, 0.012f, 1);
                b.Bar.sharedMaterial = Fill(Accent, 1f);
                bool hasIcon = it.icon != null, hasText = it.caption != null;
                int lines = hasText ? Mathf.Max(1, it.caption().Split('\n').Length) : 1;
                if (hasIcon)
                {
                    b.IconSize = hasText ? Mathf.Min(w * 0.7f, h * (lines > 1 ? 0.5f : 0.58f)) : Mathf.Min(w, h) * 0.74f;
                    var ip = hasText ? new Vector3(c.x, cursorY - 0.012f - b.IconSize * 0.5f - h * 0.04f, 0) : c;
                    b.IconQuad = Image(root, ip, b.IconSize, it.icon);
                }
                float th = hasIcon ? Mathf.Min(0.032f, h * 0.22f) : Mathf.Min(0.042f, h * 0.42f);
                var tp = hasIcon ? new Vector3(c.x, cursorY - h + 0.012f + th * 1.3f * lines * 0.5f, 0) : c;
                b.Text = MakeText(tp, th, TextAnchor.MiddleCenter);
                b.Text.transform.SetParent(root, true);
                Buttons.Add(b); x += w + gap;
            }
            cursorY -= h + gap;
        }

        public void Finish()
        {
            Height = -cursorY + 0.05f;
            background.transform.localPosition = new Vector3(0, -Height * 0.5f, 0); background.transform.localScale = new Vector3(width, Height, 1);
            Refresh();
        }

        public void Refresh()
        {
            foreach (var (tm, text) in labels) tm.text = text();
            foreach (var (r, tex) in images) { var t = tex(); r.enabled = t; if (t) r.sharedMaterial = IconMat(t); }
            foreach (var b in Buttons)
            {
                bool hot = b == Hover && b.Enabled, icon = b.IconQuad != null;
                // text-only buttons light up in the accent colour; icon tiles brighten and grow their icon
                b.Quad.sharedMaterial = hot ? (icon ? mono(0.30f, 1f) : Fill(Accent, 0.92f)) : b.Selected ? Fill(SelectedFill, 0.4f) : mono(b.Enabled ? 0.13f : 0.09f, 1f);
                b.Bar.enabled = b.Selected || (hot && icon);
                b.Text.text = b.Label();
                b.Text.color = hot && !icon ? new Color(0.03f, 0.03f, 0.03f) : !b.Enabled ? new Color(0.45f, 0.45f, 0.45f) : hot ? Accent : Color.white;
                if (icon)
                {
                    var t = b.Icon(); b.IconQuad.enabled = t; if (t) b.IconQuad.sharedMaterial = IconMat(t);
                    float s = b.IconSize * (hot ? 1.12f : 1f); b.IconQuad.transform.localScale = new Vector3(s, s, 1f);
                }
            }
        }

        public void SetHover(Button b) { if (Hover == b) return; Hover = b; Refresh(); }

        // Ray against the panel plane; returns the button under the ray (or null) and the hit point when the panel is hit.
        public bool Raycast(Ray ray, out Button hit, out Vector3 point)
        {
            hit = null; point = default;
            if (!gameObject.activeInHierarchy) return false;
            var plane = new Plane(-transform.forward, transform.position);
            if (!plane.Raycast(ray, out float d) || d > 6f) return false;
            point = ray.GetPoint(d); var lp = transform.InverseTransformPoint(point);
            if (lp.x < -width * 0.5f || lp.x > width * 0.5f || lp.y > 0.02f || lp.y < -Height) return false;
            foreach (var b in Buttons) if (b.Enabled && b.Rect.Contains(new Vector2(lp.x, lp.y))) { hit = b; break; }
            return true;
        }

        public void MoveHover(int delta)
        {
            if (Buttons.Count == 0) return;
            int i = Hover == null ? (delta > 0 ? -1 : 0) : Buttons.IndexOf(Hover);
            for (int k = 0; k < Buttons.Count; k++) { i = (i + delta + Buttons.Count) % Buttons.Count; if (Buttons[i].Enabled) { SetHover(Buttons[i]); return; } }
        }

        void OnDestroy() { foreach (var m in iconMats.Values) if (m) Destroy(m); }
    }
}
