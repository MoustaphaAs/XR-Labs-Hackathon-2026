using System;
using System.Collections.Generic;
using UnityEngine;

namespace TrafficDemo
{
    // Minimal world-space UI made of quads and TextMesh (no uGUI dependency): readable in VR, hit-tested by rays.
    // Visible face and text face -Z: orient the panel with LookRotation(panel - viewer).
    public sealed class WorldPanel : MonoBehaviour
    {
        public sealed class Button
        {
            public string Id; public Func<string> Label; public Action OnClick; public bool Selected, Enabled = true;
            public Rect Rect; public Renderer Quad; public TextMesh Text; public Transform Root;
        }

        public Font font; public Func<float, float, Material> mono;   // (value, emission) -> shared material
        public float width = 1.2f;
        public readonly List<Button> Buttons = new List<Button>();
        readonly List<(TextMesh tm, Func<string> text)> labels = new List<(TextMesh, Func<string>)>();
        Transform content; Renderer background; float cursorY; public Button Hover { get; private set; }
        public float Height { get; private set; }

        public void Clear()
        {
            if (content) Destroy(content.gameObject);
            content = new GameObject("content").transform; content.SetParent(transform, false);
            Buttons.Clear(); labels.Clear(); Hover = null; cursorY = -0.06f;
            var bg = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(bg.GetComponent<Collider>()); bg.name = "background";
            bg.transform.SetParent(content, false); background = bg.GetComponent<Renderer>(); background.sharedMaterial = mono(0.06f, 1f);
            var edge = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(edge.GetComponent<Collider>()); edge.name = "edge";
            edge.transform.SetParent(bg.transform, false); edge.transform.localPosition = new Vector3(0, 0.5f, -0.001f); edge.transform.localScale = new Vector3(1f, 0.012f, 1f);
            edge.GetComponent<Renderer>().sharedMaterial = mono(1f, 1f);
        }

        TextMesh MakeText(Vector3 pos, float height, TextAnchor anchor, float value = 1f, int fontSize = 64)
        {
            var go = new GameObject("text"); go.transform.SetParent(content, false); go.transform.localPosition = pos + new Vector3(0, 0, -0.004f);
            var tm = go.AddComponent<TextMesh>(); tm.font = font; tm.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            tm.fontSize = fontSize; tm.characterSize = height / (fontSize * 0.1f); tm.anchor = anchor; tm.alignment = anchor == TextAnchor.MiddleLeft || anchor == TextAnchor.UpperLeft ? TextAlignment.Left : TextAlignment.Center; tm.lineSpacing = 1.05f;
            tm.color = new Color(value, value, value); tm.richText = true; return tm;
        }

        public TextMesh Label(Func<string> text, float height = 0.045f, float value = 1f, float gapAfter = 0.02f, bool left = false)
        {
            var tm = MakeText(new Vector3(left ? -width * 0.5f + 0.06f : 0, cursorY, 0), height, left ? TextAnchor.UpperLeft : TextAnchor.UpperCenter, value);
            labels.Add((tm, text)); tm.text = text();
            int lines = Mathf.Max(1, tm.text.Split('\n').Length);
            cursorY -= height * 1.3f * lines + gapAfter; return tm;
        }

        public void Space(float h) => cursorY -= h;

        // One row of buttons of equal width.
        public void Row(params (string id, Func<string> label, Action click)[] items) => RowSized(0.1f, items);
        public void RowSized(float h, params (string id, Func<string> label, Action click)[] items)
        {
            float gap = 0.02f, w = (width - 0.12f - gap * (items.Length - 1)) / items.Length, x = -width * 0.5f + 0.06f;
            foreach (var it in items)
            {
                var b = new Button { Id = it.id, Label = it.label, OnClick = it.click, Rect = new Rect(x, cursorY - h, w, h) };
                var root = new GameObject("button_" + it.id).transform; root.SetParent(content, false); b.Root = root;
                var q = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(q.GetComponent<Collider>());
                q.transform.SetParent(root, false); q.transform.localPosition = new Vector3(x + w * 0.5f, cursorY - h * 0.5f, -0.002f); q.transform.localScale = new Vector3(w, h, 1);
                b.Quad = q.GetComponent<Renderer>();
                b.Text = MakeText(new Vector3(x + w * 0.5f, cursorY - h * 0.5f, 0), Mathf.Min(0.042f, h * 0.42f), TextAnchor.MiddleCenter);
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
            foreach (var b in Buttons)
            {
                bool hot = b == Hover && b.Enabled;
                b.Quad.sharedMaterial = mono(hot ? 0.92f : b.Selected ? 0.55f : 0.16f, 1f);
                b.Text.text = b.Label(); float v = hot ? 0.02f : b.Enabled ? 1f : 0.45f; b.Text.color = new Color(v, v, v);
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
    }
}
