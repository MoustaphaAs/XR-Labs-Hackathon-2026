using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TrafficDemo.EditorTools
{
    // Builds Config/VehicleLibrary.asset: part-split meshes for the supplied Golf, Van and Land Cruiser (saved under
    // Models/Generated) and saved materials for every part and paint finish (Materials/Vehicles). The FBX files are never modified.
    // Parts come from the source material slots where they exist (Van, Land Cruiser) and from the geometry where they do not
    // (the Golf body is one mesh with a UV-checker placeholder material): wheels by axle position, glass above the belt line,
    // lamps, grille and lower trim by position on the front and rear faces. Check: Logs/TrafficDemo/photos/vehicle_parts.png.
    public static class VehicleLookBuilder
    {
        const string Root = TrafficSceneBuilder.Root;
        public const string LibraryPath = Root + "/Config/VehicleLibrary.asset";
        const string MatDir = Root + "/Materials/Vehicles", MeshDir = Root + "/Models/Generated";

        public static readonly (string name, Color c, float metal, float smooth)[] Paints =
        {
            ("Metallic silver", new Color(0.70f, 0.71f, 0.73f), 0.80f, 0.80f), ("Pearl white", new Color(0.93f, 0.93f, 0.90f), 0.25f, 0.85f),
            ("Midnight black", new Color(0.035f, 0.035f, 0.045f), 0.55f, 0.86f), ("Dark blue", new Color(0.05f, 0.11f, 0.30f), 0.70f, 0.82f),
            ("Red", new Color(0.62f, 0.04f, 0.04f), 0.50f, 0.82f), ("Grey", new Color(0.32f, 0.33f, 0.35f), 0.70f, 0.76f),
            ("Dark green", new Color(0.05f, 0.19f, 0.11f), 0.62f, 0.80f), ("Champagne", new Color(0.71f, 0.62f, 0.46f), 0.80f, 0.80f),
        };

        [MenuItem("XR Labs/Road Police/Build Vehicle Looks")]
        public static VehicleLibrary Build()
        {
            Directory.CreateDirectory(MatDir); Directory.CreateDirectory(MeshDir); Directory.CreateDirectory(Path.GetDirectoryName(LibraryPath));
            var lib = AssetDatabase.LoadAssetAtPath<VehicleLibrary>(LibraryPath);
            if (lib == null) { lib = ScriptableObject.CreateInstance<VehicleLibrary>(); AssetDatabase.CreateAsset(lib, LibraryPath); }
            lib.paintNames = Paints.Select(p => p.name).ToArray();
            lib.paints = Paints.Select(p => Std("Paint_" + p.name.Replace(" ", ""), p.c, p.metal, p.smooth)).ToArray();
            lib.glass = Std("Glass", new Color(0.05f, 0.07f, 0.09f, 0.78f), 0f, 0.96f, transparent: true);
            lib.tyre = Std("Tyre", new Color(0.045f, 0.045f, 0.05f), 0f, 0.22f);
            lib.rim = Std("Rim", new Color(0.72f, 0.73f, 0.75f), 0.95f, 0.78f);
            lib.chrome = Std("Chrome", new Color(0.86f, 0.86f, 0.88f), 1f, 0.92f);
            lib.trim = Std("TrimBlack", new Color(0.055f, 0.057f, 0.06f), 0f, 0.38f);
            lib.grille = Std("Grille", new Color(0.55f, 0.55f, 0.57f), 0.4f, 0.55f, tex: GrilleTexture(), tiling: new Vector2(8, 4));
            lib.headlight = Std("Headlight", new Color(0.95f, 0.96f, 1f), 0.2f, 0.96f, emission: new Color(0.85f, 0.88f, 0.95f) * 0.6f);
            lib.taillight = Std("Taillight", new Color(0.55f, 0.02f, 0.02f), 0.1f, 0.92f, emission: new Color(0.6f, 0.02f, 0.02f) * 0.5f);
            lib.indicator = Std("Indicator", new Color(1f, 0.55f, 0.05f), 0.1f, 0.9f, emission: new Color(1f, 0.5f, 0.02f));
            lib.interior = Std("Interior", new Color(0.10f, 0.10f, 0.11f), 0f, 0.3f);
            lib.under = Std("Underbody", new Color(0.04f, 0.04f, 0.04f), 0f, 0.15f);
            lib.plate = Std("Plate", new Color(0.92f, 0.92f, 0.90f), 0f, 0.5f);
            lib.entries = new List<VehicleLibrary.Entry>();
            for (int m = 0; m < TrafficSceneBuilder.ModelPaths.Length; m++) SplitModel(lib, m);
            EditorUtility.SetDirty(lib); AssetDatabase.SaveAssets();
            Debug.Log($"[RoadPolice] Vehicle library: {lib.entries.Count} meshes, {lib.paints.Length} paints");
            return lib;
        }

        public static void BuildBatch() { try { Build(); RenderParts(); EditorApplication.Exit(0); } catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); } }

        // ---------- materials ----------
        static Material Std(string name, Color c, float metal, float smooth, Color? emission = null, bool transparent = false, Texture2D tex = null, Vector2? tiling = null)
        {
            string path = $"{MatDir}/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("Standard")); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find("Standard"); m.color = c; m.SetFloat("_Metallic", metal); m.SetFloat("_Glossiness", smooth);
            m.mainTexture = tex; if (tex) m.mainTextureScale = tiling ?? Vector2.one;
            if (emission.HasValue) { m.EnableKeyword("_EMISSION"); m.SetColor("_EmissionColor", emission.Value); m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.None; }
            else { m.DisableKeyword("_EMISSION"); m.SetColor("_EmissionColor", Color.black); }
            if (transparent)
            {
                m.SetFloat("_Mode", 3f); m.SetOverrideTag("RenderType", "Transparent");
                m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.One); m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha); m.SetInt("_ZWrite", 0);
                m.DisableKeyword("_ALPHATEST_ON"); m.DisableKeyword("_ALPHABLEND_ON"); m.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            }
            m.enableInstancing = true; EditorUtility.SetDirty(m); return m;
        }

        static Texture2D GrilleTexture()
        {
            string path = $"{MatDir}/GrilleMesh.png";
            if (!File.Exists(path))
            {
                var t = new Texture2D(64, 64, TextureFormat.RGBA32, false); var px = new Color32[64 * 64];
                for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
                {
                    // offset hexagonal mesh: dark openings with a lighter lattice
                    int row = y / 16; float fx = ((x + (row % 2) * 16) % 32) / 32f, fy = (y % 16) / 16f;
                    float edge = Mathf.Min(Mathf.Min(fx, 1 - fx) * 2f, Mathf.Min(fy, 1 - fy) * 1.6f);
                    byte v = (byte)(edge < 0.22f ? 150 : 18);
                    px[y * 64 + x] = new Color32(v, v, (byte)(v + 4), 255);
                }
                t.SetPixels32(px); t.Apply(); File.WriteAllBytes(path, t.EncodeToPNG()); UnityEngine.Object.DestroyImmediate(t);
                AssetDatabase.ImportAsset(path);
                var ti = (TextureImporter)AssetImporter.GetAtPath(path); ti.wrapMode = TextureWrapMode.Repeat; ti.maxTextureSize = 64;
                ti.SetPlatformTextureSettings(new TextureImporterPlatformSettings { name = "Android", overridden = true, maxTextureSize = 64, format = TextureImporterFormat.RGBA32 });
                ti.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        }

        // ---------- mesh split ----------
        struct Frame { public Vector3 front, lateral, frontPoint, centre; public float L, W, H, ground; }

        // Model forward in FBX space (checked against the vehicle_parts render and the runner's yaw offsets {0, 180, 180}).
        static Vector3 ModelFront(int model) => model == 0 ? Vector3.left : Vector3.back;

        static void SplitModel(VehicleLibrary lib, int model)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(TrafficSceneBuilder.ModelPaths[model]);
            var go = UnityEngine.Object.Instantiate(asset); go.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            try
            {
                var rs = go.GetComponentsInChildren<MeshRenderer>(true);
                var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                var F = new Frame { front = ModelFront(model), centre = b.center, ground = b.min.y, H = b.size.y };
                F.lateral = Vector3.Cross(Vector3.up, F.front);
                F.L = Mathf.Abs(Vector3.Dot(b.size, new Vector3(Mathf.Abs(F.front.x), 0, Mathf.Abs(F.front.z))));
                F.W = Mathf.Abs(Vector3.Dot(b.size, new Vector3(Mathf.Abs(F.lateral.x), 0, Mathf.Abs(F.lateral.z))));
                F.frontPoint = b.center + F.front * F.L * 0.5f;
                string dir = $"{MeshDir}/{Path.GetFileNameWithoutExtension(TrafficSceneBuilder.ModelPaths[model])}";
                Directory.CreateDirectory(dir);
                foreach (var r in rs)
                {
                    var mf = r.GetComponent<MeshFilter>(); var src = mf ? mf.sharedMesh : null; if (src == null) continue;
                    var verts = src.vertices; var tr = r.transform;
                    var lb = src.bounds;
                    var byPart = new Dictionary<VehiclePart, List<int>>();
                    for (int s = 0; s < src.subMeshCount; s++)
                    {
                        string mat = s < r.sharedMaterials.Length && r.sharedMaterials[s] ? r.sharedMaterials[s].name : "";
                        var tri = src.GetTriangles(s);
                        for (int i = 0; i < tri.Length; i += 3)
                        {
                            Vector3 a = verts[tri[i]], c2 = verts[tri[i + 1]], d = verts[tri[i + 2]];
                            Vector3 cl = (a + c2 + d) / 3f, nl = Vector3.Cross(c2 - a, d - a);
                            Vector3 c = tr.TransformPoint(cl), n = tr.TransformDirection(nl).normalized;
                            float minY = Mathf.Min(tr.TransformPoint(a).y, Mathf.Min(tr.TransformPoint(c2).y, tr.TransformPoint(d).y));
                            var part = Classify(model, r.name, mat, c, n, cl, lb, F, minY);
                            if (!byPart.TryGetValue(part, out var l)) byPart[part] = l = new List<int>();
                            l.Add(tri[i]); l.Add(tri[i + 1]); l.Add(tri[i + 2]);
                        }
                    }
                    var mesh = UnityEngine.Object.Instantiate(src); mesh.name = src.name + "_parts";
                    var parts = byPart.Keys.OrderBy(p => (int)p).ToArray();
                    mesh.subMeshCount = parts.Length;
                    for (int i = 0; i < parts.Length; i++) mesh.SetTriangles(byPart[parts[i]], i, false);
                    mesh.RecalculateBounds();
                    string path = $"{dir}/{Sanitize(r.name)}.asset";
                    var old = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                    if (old != null) { EditorUtility.CopySerialized(mesh, old); UnityEngine.Object.DestroyImmediate(mesh); mesh = old; EditorUtility.SetDirty(old); }
                    else AssetDatabase.CreateAsset(mesh, path);
                    lib.entries.Add(new VehicleLibrary.Entry { model = model, renderer = r.name, mesh = mesh, parts = parts });
                }
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        static string Sanitize(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());

        // Wheel meshes: rim inside 64 % of the radius around the axle (smallest bounds axis), tyre outside.
        static VehiclePart WheelSplit(Vector3 local, Bounds lb)
        {
            Vector3 e = lb.extents, p = local - lb.center;
            int axis = e.x <= e.y && e.x <= e.z ? 0 : e.y <= e.z ? 1 : 2;
            float rad = axis == 0 ? new Vector2(p.y, p.z).magnitude : axis == 1 ? new Vector2(p.x, p.z).magnitude : new Vector2(p.x, p.y).magnitude;
            float rmax = axis == 0 ? Mathf.Max(e.y, e.z) : axis == 1 ? Mathf.Max(e.x, e.z) : Mathf.Max(e.x, e.y);
            return rad < 0.64f * rmax ? VehiclePart.Rim : VehiclePart.Tyre;
        }

        static VehiclePart Classify(int model, string rend, string mat, Vector3 c, Vector3 n, Vector3 local, Bounds lb, Frame F, float minY = float.MaxValue)
        {
            float xf = Vector3.Dot(F.frontPoint - c, F.front);                 // metres back from the front bumper
            float y = c.y - F.ground, s = Mathf.Abs(Vector3.Dot(c - F.centre, F.lateral));
            float nf = Vector3.Dot(n, F.front), ns = Mathf.Abs(Vector3.Dot(n, F.lateral)), H = F.H, W = F.W, L = F.L;
            string m = mat.ToLowerInvariant(), r = rend.ToLowerInvariant();
            bool front = xf < L * 0.5f;
            switch (model)
            {
                case 0: // Golf: one body mesh, geometry only
                {
                    if (r.Contains("window")) return VehiclePart.Glass;
                    const float wr = 0.31f;
                    foreach (float axle in new[] { 0.86f, L - 0.80f })
                    {
                        float d = new Vector2(xf - axle, y - wr).magnitude;
                        if (d < wr + 0.03f && s > W * 0.5f - 0.34f) return d < 0.58f * wr && ns > 0.55f ? VehiclePart.Rim : VehiclePart.Tyre;
                    }
                    if (y < 0.20f * H) return VehiclePart.Trim;
                    if (xf < 0.24f && y > 0.50f * H && y < 0.62f * H && s > 0.36f && nf > 0.35f) return VehiclePart.Headlight;
                    if (xf < 0.16f && y > 0.30f * H && y < 0.47f * H && s < 0.42f && nf > 0.65f) return VehiclePart.Grille;
                    if (xf > L - 0.32f && y > 0.52f * H && y < 0.76f * H && s > 0.42f && nf < -0.05f) return VehiclePart.Taillight;
                    if (minY - F.ground > 0.655f * H && y > 0.68f * H && y < 0.965f * H && Mathf.Abs(n.y) < 0.80f && xf > 0.95f) return VehiclePart.Glass;
                    return VehiclePart.Paint;
                }
                case 1: // Van: source slots
                    if (m.Contains("glass light")) return front ? VehiclePart.Headlight : VehiclePart.Taillight;
                    if (m.StartsWith("glass")) return VehiclePart.Glass;
                    if (m.Contains("inside")) return VehiclePart.Interior;
                    if (m.Contains("wheel")) return WheelSplit(local, lb);
                    // "Body 1" = the large painted panels; "Body 2" = bumpers, side protection strips, mirrors, pillar trims
                    if (xf < 0.22f && y > 0.18f * H && y < 0.45f * H && s < 0.62f && nf > 0.3f) return VehiclePart.Grille;
                    if (m.Contains("body 1")) return y < 0.16f * H ? VehiclePart.Trim : VehiclePart.Paint;
                    return y > 0.55f * H ? VehiclePart.Paint : VehiclePart.Trim;
                default: // Land Cruiser: source meshes and slots
                    if (r == "lights") return front ? VehiclePart.Headlight : VehiclePart.Taillight;
                    if (r == "leftsignal" || r == "rightglass") return VehiclePart.Headlight;
                    if (m.StartsWith("glass")) return VehiclePart.Glass;
                    if (m.StartsWith("tire")) return r.StartsWith("wheelmount") ? VehiclePart.Rim : WheelSplit(local, lb);
                    if (m.StartsWith("under")) return VehiclePart.Under;
                    if (m.StartsWith("interior")) return VehiclePart.Interior;
                    if (m.StartsWith("body1")) return r.StartsWith("stairing") ? VehiclePart.Interior : VehiclePart.Plate;
                    if (m.StartsWith("lambert2")) return VehiclePart.Chrome;
                    if (y < 0.20f * H) return VehiclePart.Trim;
                    if (xf < 0.18f && y < 0.50f * H && s < 0.55f && nf > 0.4f) return VehiclePart.Grille;
                    return VehiclePart.Paint;
            }
        }

        // ---------- diagnostic render: every part in a debug colour, four views per model ----------
        static readonly Color[] DebugCols = { new Color(0.85f, 0.2f, 0.2f), new Color(0.3f, 0.7f, 1f), new Color(0.1f, 0.1f, 0.1f), new Color(1f, 1f, 0.2f), new Color(0.8f, 0.8f, 0.8f),
                                         new Color(0.35f, 0.25f, 0.6f), new Color(0.2f, 0.9f, 0.3f), new Color(1f, 1f, 1f), new Color(1f, 0.4f, 0f), new Color(1f, 0.6f, 0.1f),
                                         new Color(0.5f, 0.35f, 0.2f), new Color(0.3f, 0.3f, 0.3f), new Color(0.9f, 0.3f, 0.9f) };

        public static void RenderParts()
        {
            var lib = AssetDatabase.LoadAssetAtPath<VehicleLibrary>(LibraryPath);
            var prev = EditorSceneManager.NewPreviewScene();
            var cam = new GameObject("cam").AddComponent<Camera>(); EditorSceneManager.MoveGameObjectToScene(cam.gameObject, prev);
            cam.scene = prev; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.55f, 0.6f, 0.65f); cam.fieldOfView = 32f;
            var lg = new GameObject("l"); var l = lg.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = 1.2f; lg.transform.rotation = Quaternion.Euler(45, 150, 0); EditorSceneManager.MoveGameObjectToScene(lg, prev);
            var dbg = DebugCols.Select(c => { var m = new Material(Shader.Find("Standard")); m.color = c; return m; }).ToArray();
            int W = 480, Hh = 300; var sheet = new Texture2D(W * 4, Hh * 3, TextureFormat.RGB24, false);
            for (int model = 0; model < 3; model++)
            {
                var go = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(TrafficSceneBuilder.ModelPaths[model]), prev);
                go.transform.SetPositionAndRotation(new Vector3(model * 20f, 0, 0), Quaternion.identity);
                lib.Apply(go, model, null, (p, paint) => dbg[(int)p]);
                var rs = go.GetComponentsInChildren<Renderer>(); var b = rs[0].bounds; foreach (var rr in rs) b.Encapsulate(rr.bounds);
                Vector3 f = ModelFront(model), side = Vector3.Cross(Vector3.up, f);
                var views = new[] { f * 1.2f + side * 0.9f + Vector3.up * 0.45f, -f * 1.2f + side * 0.9f + Vector3.up * 0.45f, side * 1.6f + Vector3.up * 0.2f, -f * 0.6f - side * 1.2f + Vector3.up * 0.9f };
                for (int v = 0; v < 4; v++)
                {
                    cam.transform.position = b.center + views[v].normalized * b.extents.magnitude * 3.2f; cam.transform.LookAt(b.center);
                    var rt = new RenderTexture(W, Hh, 24); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                    sheet.ReadPixels(new Rect(0, 0, W, Hh), v * W, (2 - model) * Hh); RenderTexture.active = null; cam.targetTexture = null;
                }
            }
            sheet.Apply(); Directory.CreateDirectory("Logs/TrafficDemo/photos"); File.WriteAllBytes("Logs/TrafficDemo/photos/vehicle_parts.png", sheet.EncodeToPNG());
            EditorSceneManager.ClosePreviewScene(prev);
        }
    }
}
