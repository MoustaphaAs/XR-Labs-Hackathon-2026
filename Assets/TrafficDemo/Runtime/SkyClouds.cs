using UnityEngine;
using RI = RoadIncidents;

namespace TrafficDemo
{
    // Visible cloud cover over the junction for the expansion's weather: a slow-drifting translucent layer (procedural noise,
    // generated once) whose cover and shade follow RoadFx.Current. The sky itself is the camera's solid background colour.
    public sealed class SkyClouds : MonoBehaviour
    {
        public RI.RoadFx weather;
        public Material material;          // any alpha-blended material that takes _MainTex and vertex colour (Sprites/Default)
        public float height = 55f, size = 320f;
        Material mat; Texture2D tex; Renderer quad; float cover, shade = 1f;
        public float Cover => cover;

        public static float CoverFor(RI.Weather w) => w switch { RI.Weather.Sunny => 0.22f, RI.Weather.Cloudy => 0.85f, RI.Weather.Fog => 0.35f, RI.Weather.Rain => 0.95f, _ => 0.8f };
        public static float ShadeFor(RI.Weather w) => w switch { RI.Weather.Rain => 0.55f, RI.Weather.Cloudy => 0.82f, RI.Weather.Snow => 0.92f, _ => 1f };

        void Start()
        {
            tex = new Texture2D(128, 128, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = "Clouds" };
            var px = new Color32[128 * 128];
            for (int y = 0; y < 128; y++) for (int x = 0; x < 128; x++)
            {
                float n = 0, amp = 0.5f, f = 1f / 32f;
                // shortcut: tiling by sampling a torus would remove the faint seams; the layer is mostly seen at a shallow angle
                for (int o = 0; o < 4; o++) { n += amp * Mathf.PerlinNoise(x * f + 13.1f * o, y * f + 7.7f * o); amp *= 0.5f; f *= 2f; }
                byte a = (byte)(Mathf.Clamp01((n - 0.38f) * 2.6f) * 255f);
                px[y * 128 + x] = new Color32(255, 255, 255, a);
            }
            tex.SetPixels32(px); tex.Apply(true, true);
            var go = GameObject.CreatePrimitive(PrimitiveType.Quad); go.name = "Clouds"; Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(transform, false); go.transform.localPosition = Vector3.up * height; go.transform.localRotation = Quaternion.Euler(90, 0, 0);
            go.transform.localScale = Vector3.one * size;
            quad = go.GetComponent<Renderer>(); quad.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; quad.receiveShadows = false;
            mat = material ? new Material(material) : new Material(Shader.Find("Sprites/Default"));
            mat.mainTexture = tex; mat.mainTextureScale = Vector2.one * 3f; mat.renderQueue = 2900;
            quad.sharedMaterial = mat;
            if (weather) { cover = CoverFor(weather.Current); shade = ShadeFor(weather.Current); }
        }

        void LateUpdate()
        {
            if (!mat) return;
            var w = weather ? weather.Current : RI.Weather.Sunny;
            float k = 1f - Mathf.Exp(-2f * Time.unscaledDeltaTime);
            cover = Mathf.Lerp(cover, CoverFor(w), k); shade = Mathf.Lerp(shade, ShadeFor(w), k);
            mat.color = new Color(shade, shade, shade * 1.02f, cover);
            if (!weather || !weather.Paused) mat.mainTextureOffset += new Vector2(0.004f, 0.0015f) * Time.deltaTime;
        }

        void OnDestroy() { if (mat) Destroy(mat); if (tex) Destroy(tex); }
    }
}
