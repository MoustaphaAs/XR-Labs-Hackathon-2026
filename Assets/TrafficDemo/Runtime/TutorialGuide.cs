using System;
using UnityEngine;

namespace TrafficDemo
{
    // Tutorial-only guidance (Update 5): where to look for the guided target (a distracted car, an ambulance).
    //  * target outside the view: an amber arrow with a dark outline near the edge of the view, pointing towards it; behind the
    //    officer it points left or right, whichever turn is shorter (held steady near 180 deg so it does not flip);
    //  * target in view: a bobbing downward arrow above the vehicle plus an amber ring around it;
    //  * a short instruction with an icon, above the centre of the view.
    // Uses the headset's own view direction (not the torso). Never moves or rotates the camera. Smoothed, no jitter.
    public sealed class TutorialGuide : MonoBehaviour
    {
        public enum Cue { None, Visible, Left, Right, Up, Down }
        public float visibleHalfAngle = 28f;          // deg from the view centre that counts as "in view" (comfortable, not the full FOV)
        public float edgeRadius = 0.30f, edgeDistance = 1.4f, smoothTime = 0.12f;
        public static readonly Color Amber = new Color(1f, 0.78f, 0.12f), Outline = new Color(0.04f, 0.06f, 0.12f), Panel = new Color(0.03f, 0.05f, 0.11f, 0.82f);

        Transform edge, above, ring, panel; TextMesh instruction; Renderer icon; LineRenderer ringLine;
        Func<Vector3?> target; Func<float> targetHeight; Func<string> text;
        float angle; bool hasAngle, lastRight = true; float panelYaw; bool panelPlaced;
        public bool Active { get; private set; }
        public Cue LastCue { get; private set; }
        public string TargetId { get; private set; }
        public float ArrowAngle => angle;                 // deg in the view plane: 0 right, 90 up, 180 left
        public bool AboveArrowShown => above && above.gameObject.activeSelf;
        public bool EdgeArrowShown => edge && edge.gameObject.activeSelf;
        public string InstructionText => instruction ? instruction.text : "";

        // Direction of the target relative to the head. screenAngle: 0 = right, 90 = up, 180 = left, -90 = down.
        public static Cue Direction(Vector3 headPos, Quaternion headRot, Vector3 target, float visibleHalfAngle, out float screenAngle, bool preferRight = true)
        {
            Vector3 local = Quaternion.Inverse(headRot) * (target - headPos);
            if (local.sqrMagnitude < 1e-6f) { screenAngle = 0; return Cue.Visible; }
            if (Vector3.Angle(Vector3.forward, local) <= visibleHalfAngle) { screenAngle = 0; return Cue.Visible; }
            if (local.z < 0f)
            {   // behind: turn left or right (shorter way); near dead astern keep the previous side
                bool right = Mathf.Abs(local.x) < 0.08f * local.magnitude ? preferRight : local.x > 0f;
                screenAngle = right ? 0f : 180f; return right ? Cue.Right : Cue.Left;
            }
            screenAngle = Mathf.Atan2(local.y, local.x) * Mathf.Rad2Deg;
            if (Mathf.Abs(local.x) >= Mathf.Abs(local.y)) return local.x > 0 ? Cue.Right : Cue.Left;
            return local.y > 0 ? Cue.Up : Cue.Down;
        }

        public static TutorialGuide Create(Font font, Material line, int viewLayer)
        {
            var go = new GameObject("Tutorial guidance"); var g = go.AddComponent<TutorialGuide>();
            g.edge = Arrow(go.transform, line, "Edge arrow", 0.16f, viewLayer);
            g.above = Arrow(go.transform, line, "Arrow above target", 0.9f, 0);
            g.ring = new GameObject("Target ring").transform; g.ring.SetParent(go.transform, false);
            g.ringLine = g.ring.gameObject.AddComponent<LineRenderer>(); g.ringLine.sharedMaterial = line; g.ringLine.useWorldSpace = false; g.ringLine.loop = true;
            g.ringLine.startWidth = g.ringLine.endWidth = 0.12f; g.ringLine.startColor = g.ringLine.endColor = Amber; g.ringLine.positionCount = 40;
            for (int i = 0; i < 40; i++) { float a = i / 40f * Mathf.PI * 2f; g.ringLine.SetPosition(i, new Vector3(Mathf.Cos(a), 0.05f, Mathf.Sin(a))); }
            // instruction panel: dark plate, amber bar, icon, text
            g.panel = new GameObject("Instruction").transform; g.panel.SetParent(go.transform, false); g.panel.gameObject.layer = viewLayer;
            Quad(g.panel, line, new Vector3(0, 0, 0.004f), new Vector2(0.86f, 0.17f), Panel, viewLayer, 2990);
            Quad(g.panel, line, new Vector3(0, -0.085f, 0.003f), new Vector2(0.86f, 0.012f), Amber, viewLayer, 2992);
            g.icon = Quad(g.panel, line, new Vector3(-0.36f, 0, 0.002f), new Vector2(0.11f, 0.11f), Color.white, viewLayer, 2995);
            var t = new GameObject("text"); t.layer = viewLayer; t.transform.SetParent(g.panel, false); t.transform.localPosition = new Vector3(0.05f, 0, 0);
            g.instruction = t.AddComponent<TextMesh>(); g.instruction.font = font; t.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            g.instruction.fontSize = 64; g.instruction.characterSize = 0.034f / 6.4f; g.instruction.anchor = TextAnchor.MiddleCenter; g.instruction.alignment = TextAlignment.Center;
            g.instruction.fontStyle = FontStyle.Bold; g.instruction.color = Color.white;
            g.SetVisible(false, false, false); return g;
        }

        static Renderer Quad(Transform parent, Material m, Vector3 pos, Vector2 size, Color c, int layer, int queue)
        {
            var q = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(q.GetComponent<Collider>()); q.layer = layer;
            q.transform.SetParent(parent, false); q.transform.localPosition = pos; q.transform.localScale = new Vector3(size.x, size.y, 1f);
            var r = q.GetComponent<Renderer>(); r.material = m ? new Material(m) : new Material(Shader.Find("Sprites/Default"));
            r.material.color = c; r.material.renderQueue = queue; r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; return r;
        }

        // Flat arrow pointing along local +X: amber fill over a slightly larger dark outline (readable on sky, fog and snow).
        static Transform Arrow(Transform parent, Material line, string name, float size, int layer)
        {
            var root = new GameObject(name).transform; root.SetParent(parent, false); root.gameObject.layer = layer;
            Part(root, line, 1.22f, Outline, 0.003f, layer, 2993); Part(root, line, 1f, Amber, 0f, layer, 2996);
            root.localScale = Vector3.one * size; return root;
        }
        static void Part(Transform root, Material line, float k, Color c, float z, int layer, int queue)
        {
            var go = new GameObject("arrow part"); go.layer = layer; go.transform.SetParent(root, false); go.transform.localPosition = new Vector3(-0.05f * (k - 1f), 0, z);
            var mf = go.AddComponent<MeshFilter>(); var mr = go.AddComponent<MeshRenderer>();
            var v = new[] { new Vector3(-0.5f, -0.13f), new Vector3(0.08f, -0.13f), new Vector3(0.08f, 0.13f), new Vector3(-0.5f, 0.13f), new Vector3(0.08f, -0.34f), new Vector3(0.52f, 0f), new Vector3(0.08f, 0.34f) };
            for (int i = 0; i < v.Length; i++) v[i] *= k;
            var mesh = new Mesh { name = "arrow", vertices = v, triangles = new[] { 0, 2, 1, 0, 3, 2, 4, 6, 5 } };
            var cols = new Color[v.Length]; for (int i = 0; i < cols.Length; i++) cols[i] = c; mesh.colors = cols; mesh.RecalculateBounds();
            mf.sharedMesh = mesh; mr.material = line ? new Material(line) : new Material(Shader.Find("Sprites/Default")); mr.material.renderQueue = queue;
            mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; mr.receiveShadows = false;
        }

        public void Show(string id, Func<Vector3?> targetPos, Func<float> height, Texture iconTex, Func<string> instructionText)
        {
            if (!Active || id != TargetId) { hasAngle = false; panelPlaced = false; }
            Active = true; TargetId = id; target = targetPos; targetHeight = height; text = instructionText;
            icon.material.mainTexture = iconTex; icon.enabled = iconTex;
        }

        public void Hide() { Active = false; TargetId = null; LastCue = Cue.None; SetVisible(false, false, false); }

        void SetVisible(bool e, bool a, bool p)
        {
            if (edge.gameObject.activeSelf != e) edge.gameObject.SetActive(e);
            if (above.gameObject.activeSelf != a) above.gameObject.SetActive(a);
            if (ring.gameObject.activeSelf != a) ring.gameObject.SetActive(a);
            if (panel.gameObject.activeSelf != p) panel.gameObject.SetActive(p);
        }

        // Called every rendered frame by the director with the headset pose.
        public void Tick(Vector3 headPos, Quaternion headRot, float dt)
        {
            if (!Active) return;
            var p = target?.Invoke();
            if (p == null) { SetVisible(false, false, true); UpdatePanel(headPos, headRot, dt); return; }
            float h = targetHeight != null ? targetHeight() : 1.5f;
            Vector3 centre = p.Value + Vector3.up * (h * 0.5f);
            var cue = Direction(headPos, headRot, centre, visibleHalfAngle, out float a, lastRight);
            LastCue = cue;
            if (cue == Cue.Right) lastRight = true; else if (cue == Cue.Left) lastRight = false;
            float t = Time.unscaledTime;
            bool visible = cue == Cue.Visible;
            SetVisible(!visible, visible, true);
            if (!visible)
            {
                angle = !hasAngle || dt <= 0f ? a : Mathf.LerpAngle(angle, a, 1f - Mathf.Exp(-dt / smoothTime)); hasAngle = true;
                float r = angle * Mathf.Deg2Rad, bob = 0.015f * Mathf.Sin(t * 4f);
                var local = new Vector3(Mathf.Cos(r), Mathf.Sin(r), 0f) * (edgeRadius + bob) + Vector3.forward * edgeDistance;
                edge.SetPositionAndRotation(headPos + headRot * local, headRot * Quaternion.Euler(0, 0, angle));
            }
            else
            {
                hasAngle = false;
                Vector3 top = p.Value + Vector3.up * (h + 1.5f + 0.18f * Mathf.Sin(t * 2.2f));
                Vector3 toHead = GestureRecognizer.Flat(headPos - top); if (toHead.sqrMagnitude < 1e-4f) toHead = Vector3.forward;
                above.SetPositionAndRotation(top, Quaternion.LookRotation(-toHead) * Quaternion.Euler(0, 0, -90f));   // points down, faces the officer
                ring.position = new Vector3(p.Value.x, 0.02f, p.Value.z); ring.localScale = Vector3.one * (2.6f + 0.15f * Mathf.Sin(t * 2.2f));
            }
            UpdatePanel(headPos, headRot, dt);
        }

        void UpdatePanel(Vector3 headPos, Quaternion headRot, float dt)
        {
            instruction.text = text != null ? Wrap(text(), 38) : "";
            float ty = Compass.YawOf(GestureRecognizer.Flat(headRot * Vector3.forward));
            panelYaw = !panelPlaced || dt <= 0f ? ty : Mathf.LerpAngle(panelYaw, ty, 1f - Mathf.Exp(-dt / 0.35f)); panelPlaced = true;
            Vector3 pos = headPos + Quaternion.Euler(0, panelYaw, 0) * new Vector3(0, 0.24f, 1.7f);
            panel.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - headPos));
        }

        static string Wrap(string s, int width)
        {
            if (s.Length <= width) return s;
            var words = s.Split(' '); var sb = new System.Text.StringBuilder(); int col = 0;
            foreach (var w in words) { if (col > 0 && col + w.Length + 1 > width) { sb.Append('\n'); col = 0; } else if (col > 0) { sb.Append(' '); col++; } sb.Append(w); col += w.Length; }
            return sb.ToString();
        }
    }
}
