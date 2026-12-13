using UnityEngine;

namespace TrafficDemo
{
    // Timer mode countdown: a large MM:SS readout near the top centre of the officer's view. World-space (both eyes, Focus 3),
    // dark translucent plate with a thin yellow border and a clock icon. It follows the head's heading lazily (no head-lock judder)
    // and sits above the horizon so it never covers approaching traffic. White > 30 s, amber 10-30 s, red with a gentle pulse in
    // the last 10 s.
    public sealed class TimerDisplay : MonoBehaviour
    {
        public float distance = 1.9f, height = 0.42f, followTime = 0.35f;
        public static readonly Color White = Color.white, Amber = new Color(1f, 0.76f, 0.12f), Red = new Color(1f, 0.26f, 0.2f);
        TextMesh digits, caption; Transform plate; float yaw; bool placed;
        public string Text => digits ? digits.text : "";
        public Color Colour => digits ? digits.color : Color.white;

        public static string Format(double secondsLeft)
        {
            int s = Mathf.Max(0, Mathf.CeilToInt((float)secondsLeft - 1e-4f));
            return $"{s / 60:00}:{s % 60:00}";
        }
        public static Color ColourFor(double secondsLeft)
        {
            int s = Mathf.Max(0, Mathf.CeilToInt((float)secondsLeft - 1e-4f));
            return s > 30 ? White : s > 10 ? Amber : Red;
        }

        public static TimerDisplay Create(Font font, Material line, Texture icon, int layer)
        {
            var go = new GameObject("Timer display"); go.layer = layer; var t = go.AddComponent<TimerDisplay>();
            t.plate = new GameObject("plate").transform; t.plate.SetParent(go.transform, false);
            Quad(t.plate, line, new Vector3(0, 0, 0.004f), new Vector2(0.62f, 0.24f), new Color(0.03f, 0.05f, 0.10f, 0.78f), layer, "background");
            var border = new Color(1f, 0.78f, 0.12f, 0.95f);
            Quad(t.plate, line, new Vector3(0, 0.12f, 0.003f), new Vector2(0.62f, 0.008f), border, layer, "border top", 2992);
            Quad(t.plate, line, new Vector3(0, -0.12f, 0.003f), new Vector2(0.62f, 0.008f), border, layer, "border bottom", 2992);
            Quad(t.plate, line, new Vector3(-0.31f, 0, 0.003f), new Vector2(0.008f, 0.248f), border, layer, "border left", 2992);
            Quad(t.plate, line, new Vector3(0.31f, 0, 0.003f), new Vector2(0.008f, 0.248f), border, layer, "border right", 2992);
            if (icon) { var ic = Quad(t.plate, line, new Vector3(-0.235f, 0.0f, 0.002f), new Vector2(0.09f, 0.09f), Color.white, layer, "clock icon", 2995); ic.material.mainTexture = icon; }
            t.digits = Text(t.plate, font, new Vector3(0.045f, -0.005f, 0f), 0.135f, FontStyle.Bold, layer);
            t.caption = Text(t.plate, font, new Vector3(0.045f, 0.093f, 0f), 0.024f, FontStyle.Normal, layer);
            t.caption.color = new Color(0.78f, 0.84f, 0.90f);
            go.SetActive(false); return t;
        }

        static Renderer Quad(Transform parent, Material m, Vector3 pos, Vector2 size, Color c, int layer, string name, int queue = 2990)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(q.GetComponent<Collider>()); q.name = name; q.layer = layer;
            q.transform.SetParent(parent, false); q.transform.localPosition = pos; q.transform.localScale = new Vector3(size.x, size.y, 1f);
            var r = q.GetComponent<Renderer>(); r.material = m ? new Material(m) : new Material(Shader.Find("Sprites/Default"));
            r.material.color = c; r.material.renderQueue = queue;   // before the text (font material, queue 3000) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false;
            return r;
        }

        static TextMesh Text(Transform parent, Font font, Vector3 pos, float height, FontStyle style, int layer)
        {
            var go = new GameObject("text"); go.layer = layer; go.transform.SetParent(parent, false); go.transform.localPosition = pos;
            var tm = go.AddComponent<TextMesh>(); tm.font = font; go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            tm.fontSize = 96; tm.characterSize = height / 9.6f; tm.anchor = TextAnchor.MiddleCenter; tm.alignment = TextAlignment.Center; tm.fontStyle = style;
            return tm;
        }

        // Called every frame by the director while a timed run is shown.
        public void Show(double secondsLeft, Vector3 headPos, Quaternion headRot, float dt, bool pulse = true)
        {
            if (!gameObject.activeSelf) { gameObject.SetActive(true); placed = false; }
            digits.text = Format(secondsLeft);
            var c = ColourFor(secondsLeft); digits.color = c;
            caption.text = Loc.T("timer_label");
            float k = c == Red && pulse ? 1f + 0.06f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * Mathf.PI)) : 1f;   // gentle 1 Hz pulse
            plate.localScale = Vector3.one * k;
            float targetYaw = Compass.YawOf(GestureRecognizer.Flat(headRot * Vector3.forward));
            yaw = !placed || dt <= 0f ? targetYaw : Mathf.LerpAngle(yaw, targetYaw, 1f - Mathf.Exp(-dt / Mathf.Max(0.01f, followTime)));
            placed = true;
            var rot = Quaternion.Euler(0, yaw, 0);
            Vector3 pos = headPos + rot * new Vector3(0, height, distance);
            transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - headPos));
        }

        public void Hide() { if (gameObject.activeSelf) gameObject.SetActive(false); }
    }
}
