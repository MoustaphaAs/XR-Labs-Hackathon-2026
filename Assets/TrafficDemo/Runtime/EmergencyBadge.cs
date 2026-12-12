using UnityEngine;

namespace TrafficDemo
{
    // Floating countdown above a blocked emergency vehicle: icon, "EMERGENCY", seconds left and a ring that shrinks with the time left.
    // Green 5-3 s, yellow 3-2 s, orange 2-1 s, flashing red 1-0 s. Driven by the vehicle's own BlockedClock (the HUD reads the same clock).
    public sealed class EmergencyBadge : MonoBehaviour
    {
        const int Segments = 48;
        TextMesh label; LineRenderer ring, track; Transform pivot;
        public string Text => label ? label.text : "";
        public Color Colour { get; private set; }
        public double Remaining { get; private set; }

        public static EmergencyBadge Create(Font font, Material line)
        {
            var go = new GameObject("Emergency countdown"); var b = go.AddComponent<EmergencyBadge>();
            b.pivot = new GameObject("pivot").transform; b.pivot.SetParent(go.transform, false);
            var t = new GameObject("text"); t.transform.SetParent(b.pivot, false);
            b.label = t.AddComponent<TextMesh>(); b.label.font = font; t.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            b.label.fontSize = 64; b.label.characterSize = 0.035f; b.label.anchor = TextAnchor.MiddleCenter; b.label.alignment = TextAlignment.Center; b.label.richText = true;
            b.track = Ring(b.pivot, line, new Color(0f, 0f, 0f, 0.55f), 0.11f); b.ring = Ring(b.pivot, line, Color.green, 0.075f);
            go.SetActive(false); return b;
        }

        static LineRenderer Ring(Transform parent, Material m, Color c, float w)
        {
            var go = new GameObject("ring"); go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>(); lr.sharedMaterial = m; lr.useWorldSpace = false; lr.startWidth = lr.endWidth = w;
            lr.startColor = lr.endColor = c; lr.positionCount = 0; lr.alignment = LineAlignment.TransformZ; return lr;
        }

        public static Color ColourFor(double remaining, float time)
        {
            if (remaining > 3) return new Color(0.2f, 0.9f, 0.35f);
            if (remaining > 2) return new Color(1f, 0.88f, 0.15f);
            if (remaining > 1) return new Color(1f, 0.55f, 0.1f);
            return Mathf.Repeat(time, 0.4f) < 0.2f ? new Color(1f, 0.12f, 0.1f) : new Color(0.45f, 0.03f, 0.03f);
        }

        public void Show(Vector3 at, double blockedSeconds, double limit, Camera cam)
        {
            if (!gameObject.activeSelf) gameObject.SetActive(true);
            Remaining = System.Math.Max(0, limit - blockedSeconds);
            transform.position = at;
            if (cam)
            {
                Vector3 d = at - cam.transform.position; if (d.sqrMagnitude > 1e-4f) transform.rotation = Quaternion.LookRotation(d);
                transform.localScale = Vector3.one * Mathf.Clamp(d.magnitude / 12f, 1f, 3f); // readable from the junction centre
            }
            Colour = ColourFor(Remaining, Time.unscaledTime);
            string hex = ColorUtility.ToHtmlStringRGB(Colour);
            label.text = $"<color=#{hex}>+</color> {Loc.T("emergency_badge")}\n<size=96><color=#{hex}>{Remaining:0.0} s</color></size>";
            label.color = Color.white;
            float frac = Mathf.Clamp01((float)(Remaining / limit)); int n = Mathf.Max(2, Mathf.CeilToInt(Segments * frac) + 1);
            Fill(track, Segments + 1, 1f); Fill(ring, n, frac);
            ring.startColor = ring.endColor = Colour;
        }

        static void Fill(LineRenderer lr, int n, float frac)
        {
            lr.positionCount = n;
            for (int i = 0; i < n; i++) { float a = Mathf.PI * 0.5f - 2f * Mathf.PI * frac * i / (n - 1); lr.SetPosition(i, new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * 0.62f); }
        }

        public void Hide() { if (gameObject.activeSelf) gameObject.SetActive(false); }
    }
}
