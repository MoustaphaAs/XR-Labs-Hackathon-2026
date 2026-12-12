using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace TrafficDemo.EditorTools
{
    // Builds a lightweight, monochrome junction environment from the original City_1_Map_FBX.fbx.
    //  * Keeps only meshes around the central four-way junction (two variants: Full for desktop, Light for the headset).
    //  * Re-maps the 1,100+ imported materials to a few dozen shared grayscale materials (TrafficDemo/Mono) that keep the
    //    embedded textures (extracted by Tools/fbx_extract_media.py into City/Textures).
    //  * Bakes kept sub-meshes into one mesh per (grayscale material, quadrant), re-centred on the junction, so draw calls
    //    drop from thousands to tens. Mirrored source transforms (scale -2.54) get their triangle winding fixed.
    // Idempotent: rerunning overwrites the same assets (prefab GUIDs stay stable). Source FBX and textures are never modified.
    public static class CityEnvironmentBuilder
    {
        public const string CityDir = "Assets/TrafficDemo/City";
        public const string FbxPath = CityDir + "/City_1_Map_FBX.fbx";
        public const string TexDir = CityDir + "/Textures";
        public const string MatDir = CityDir + "/Materials";
        public const string GenDir = CityDir + "/Generated";
        public static string PrefabPath(bool light) => $"{CityDir}/CityJunction_{(light ? "Light" : "Full")}.prefab";

        // Junction centre in the imported FBX (Unity axes). Blender measured (-7.3476, -49.849, 0) Z-up; the importer maps
        // Blender X -> -X and Blender Y -> -Z, and the four 100 m block tiles meet exactly here (see Logs/TrafficDemo/city_probe.txt).
        public static readonly Vector3 JunctionFbx = new Vector3(7.35f, 0f, 49.85f);
        public const float FullRadius = 75f;

        static readonly string[] LightKeep = { "Block1", "Block2", "Block3", "Block04", "KC7BG29", "KC7BG15", "KC7BG05", "KC7BG20" };

        public static bool SourcePresent => File.Exists(FbxPath);

        [MenuItem("XR Labs/Traffic Demo/City/Build City Environment (Full + Light)")]
        public static void BuildBoth()
        {
            if (!SourcePresent) { Debug.LogError($"[TrafficDemo] {FbxPath} missing. Copy City_1_Map_FBX.fbx from FilesGameJam.zip there (README)."); return; }
            ConfigureCityImporter();
            var report = new StringBuilder();
            float ground = Build(false, report);
            Build(true, report);
            report.AppendLine($"junction ground height (FBX space) = {ground:0.000}");
            Directory.CreateDirectory("Logs/TrafficDemo");
            File.WriteAllText("Logs/TrafficDemo/city_build.txt", report.ToString());
            Debug.Log("[TrafficDemo] City environment built:\n" + report);
        }

        public static void BuildBothBatch() => Batch(BuildBoth);
        public static void RenderPhotosBatch() => Batch(() => RenderPhotos(false));
        public static void RenderSourcePhotosBatch() => Batch(() => RenderPhotos(false, true));

        static void Batch(Action a)
        {
            try { a(); EditorApplication.Exit(0); } catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        public static void ConfigureCityImporter()
        {
            var imp = (ModelImporter)AssetImporter.GetAtPath(FbxPath);
            bool dirty = imp.importCameras || imp.importLights || imp.addCollider || imp.generateSecondaryUV || imp.animationType != ModelImporterAnimationType.None || imp.importAnimation;
            if (!dirty) return;
            imp.importCameras = false; imp.importLights = false; imp.addCollider = false; imp.generateSecondaryUV = false;
            imp.animationType = ModelImporterAnimationType.None; imp.importAnimation = false; imp.importBlendShapes = false;
            imp.SaveAndReimport();
        }

        sealed class MapEntry { public string diffuse, alpha; public Color color; }
        static Dictionary<string, MapEntry> LoadMap()
        {
            var map = new Dictionary<string, MapEntry>();
            string p = TexDir + "/material_textures.tsv";
            if (!File.Exists(p)) { Debug.LogWarning("[TrafficDemo] " + p + " missing: city uses flat grey materials."); return map; }
            foreach (var line in File.ReadAllLines(p).Skip(1))
            {
                var c = line.Split('\t'); if (c.Length < 6) continue;
                float F(string s) => float.TryParse(s, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var f) ? f : 0.6f;
                map[c[0]] = new MapEntry { diffuse = c[1], alpha = c[2], color = new Color(F(c[3]), F(c[4]), F(c[5])) };
            }
            return map;
        }

        static string Sanitize(string s) => new string(s.Select(ch => char.IsLetterOrDigit(ch) ? ch : '_').ToArray());

        static readonly Dictionary<string, Material> matCache = new Dictionary<string, Material>();
        // One shared grayscale material per texture (or per flat grey value).
        static Material MonoMaterial(string sourceName, Dictionary<string, MapEntry> map)
        {
            map.TryGetValue(sourceName, out var e);
            string tex = e?.diffuse ?? "";
            bool glass = sourceName.IndexOf("glass", StringComparison.OrdinalIgnoreCase) >= 0;
            float gray = e == null ? 0.6f : e.color.grayscale;
            string key = glass ? "glass" : tex != "" ? "tex_" + Path.GetFileNameWithoutExtension(tex) : $"flat_{Mathf.RoundToInt(gray * 20) * 5:00}";
            if (matCache.TryGetValue(key, out var cached) && cached) return cached;
            Directory.CreateDirectory(MatDir);
            string path = $"{MatDir}/Mono_{Sanitize(key)}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = new Material(Shader.Find("TrafficDemo/Mono")); AssetDatabase.CreateAsset(m, path); }
            m.shader = Shader.Find("TrafficDemo/Mono");
            if (glass) { m.SetColor("_Color", new Color(0.32f, 0.32f, 0.34f)); m.SetTexture("_MainTex", null); }
            else if (tex != "") { m.SetTexture("_MainTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{tex}")); m.SetColor("_Color", Color.white); }
            else { m.SetTexture("_MainTex", null); m.SetColor("_Color", new Color(gray, gray, gray)); }
            bool cut = e != null && e.alpha != "";
            if (cut) { m.EnableKeyword("_CUTOUT"); m.SetTexture("_AlphaTex", AssetDatabase.LoadAssetAtPath<Texture2D>($"{TexDir}/{e.alpha}")); m.renderQueue = (int)RenderQueue.AlphaTest; }
            else { m.DisableKeyword("_CUTOUT"); m.renderQueue = -1; }
            m.SetFloat("_Contrast", 1.12f);
            m.enableInstancing = true;
            EditorUtility.SetDirty(m);
            matCache[key] = m; return m;
        }

        sealed class Acc { public readonly List<Vector3> v = new List<Vector3>(); public readonly List<Vector3> n = new List<Vector3>(); public readonly List<Vector2> uv = new List<Vector2>(); public readonly List<int> t = new List<int>(); public Material mat; public string key; public bool castShadows; }

        // Returns the junction ground height in FBX space.
        static float Build(bool light, StringBuilder report)
        {
            matCache.Clear();
            var map = LoadMap();
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(FbxPath);
            var prev = EditorSceneManager.NewPreviewScene();
            var city = (GameObject)PrefabUtility.InstantiatePrefab(asset, prev);
            city.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            float ground = GroundHeight(city);
            var origin = new Vector3(JunctionFbx.x, ground, JunctionFbx.z);
            var toLocal = Matrix4x4.Translate(-origin);

            var kept = new List<MeshRenderer>();
            foreach (var r in city.GetComponentsInChildren<MeshRenderer>(true))
            {
                string n = r.name;
                if (light) { if (LightKeep.Contains(n)) kept.Add(r); continue; }
                if (n.IndexOf("Trees", StringComparison.OrdinalIgnoreCase) >= 0) continue; // dense cut-out foliage: overdraw
                var b = r.bounds; var c = new Vector2(Mathf.Clamp(origin.x, b.min.x, b.max.x), Mathf.Clamp(origin.z, b.min.z, b.max.z));
                if (Vector2.Distance(c, new Vector2(origin.x, origin.z)) <= FullRadius) kept.Add(r);
            }

            var accs = new Dictionary<string, Acc>();
            int srcVerts = 0, droppedSignals = 0, droppedSlivers = 0;
            foreach (var r in kept)
            {
                var mf = r.GetComponent<MeshFilter>(); var mesh = mf ? mf.sharedMesh : null; if (mesh == null) continue;
                var m = toLocal * r.transform.localToWorldMatrix; bool flip = m.determinant < 0; var nm = m.inverse.transpose;
                var verts = mesh.vertices; var norms = mesh.normals; var uvs = mesh.uv; srcVerts += verts.Length;
                bool hasN = norms != null && norms.Length == verts.Length, hasUv = uvs != null && uvs.Length == verts.Length;
                var mats = r.sharedMaterials;
                bool building = r.name.StartsWith("KC7BG") || r.name.Contains("Construction") || r.name.Contains("Crane");
                var remap = new int[verts.Length];
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var src = s < mats.Length && mats[s] ? mats[s].name : "default";
                    var mono = MonoMaterial(src, map);
                    var tris = mesh.GetTriangles(s); if (tris.Length == 0) continue;
                    bool[] drop = r.name.Contains("StreetDetails") ? SignalIslands(tris, verts, m, ref droppedSignals) : null;
                    // quadrant by sub-mesh centroid: lets the camera cull the far side of the junction
                    Vector3 cen = Vector3.zero; for (int i = 0; i < tris.Length; i += Mathf.Max(3, tris.Length / 60 * 3)) cen += m.MultiplyPoint3x4(verts[tris[i]]);
                    int q = (cen.x >= 0 ? 1 : 0) + (cen.z >= 0 ? 2 : 0);
                    string key = $"{mono.name}|{q}";
                    if (!accs.TryGetValue(key, out var acc)) accs[key] = acc = new Acc { mat = mono, key = $"{mono.name}_q{q}" };
                    acc.castShadows |= building;
                    for (int i = 0; i < remap.Length; i++) remap[i] = -1;
                    for (int i = 0; i < tris.Length; i += 3)
                    {
                        int a = tris[i], b = tris[i + 1], c = tris[i + 2];
                        if (drop != null && drop[i / 3]) continue;
                        if (Sliver(m.MultiplyPoint3x4(verts[a]), m.MultiplyPoint3x4(verts[b]), m.MultiplyPoint3x4(verts[c]))) { droppedSlivers++; continue; }
                        int A = Vtx(acc, remap, a, verts, norms, uvs, hasN, hasUv, m, nm), B = Vtx(acc, remap, b, verts, norms, uvs, hasN, hasUv, m, nm), C = Vtx(acc, remap, c, verts, norms, uvs, hasN, hasUv, m, nm);
                        if (flip) { acc.t.Add(A); acc.t.Add(C); acc.t.Add(B); } else { acc.t.Add(A); acc.t.Add(B); acc.t.Add(C); }
                    }
                }
            }
            var keptNames = kept.Select(k => k.name).ToList();
            EditorSceneManager.ClosePreviewScene(prev);

            // Meshes go into one binary bundle per variant.
            Directory.CreateDirectory(GenDir);
            string bundlePath = $"{GenDir}/CityMeshes_{(light ? "Light" : "Full")}.asset";
            var bundle = AssetDatabase.LoadAssetAtPath<MeshBundle>(bundlePath);
            if (bundle == null) { bundle = ScriptableObject.CreateInstance<MeshBundle>(); AssetDatabase.CreateAsset(bundle, bundlePath); }
            foreach (var old in AssetDatabase.LoadAllAssetRepresentationsAtPath(bundlePath)) UnityEngine.Object.DestroyImmediate(old, true);

            var root = new GameObject(light ? "CityJunction_Light" : "CityJunction_Full");
            int verts2 = 0, tris2 = 0;
            foreach (var acc in accs.Values.OrderBy(a => a.key))
            {
                var mesh = new Mesh { name = acc.key, indexFormat = acc.v.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                mesh.SetVertices(acc.v); mesh.SetNormals(acc.n); mesh.SetUVs(0, acc.uv); mesh.SetTriangles(acc.t, 0, true);
                mesh.UploadMeshData(false);
                AssetDatabase.AddObjectToAsset(mesh, bundle);
                var go = new GameObject(acc.key); go.transform.SetParent(root.transform, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = go.AddComponent<MeshRenderer>(); mr.sharedMaterial = acc.mat;
                mr.shadowCastingMode = acc.castShadows && !light ? ShadowCastingMode.TwoSided : ShadowCastingMode.Off; // facades are single-sided
                mr.receiveShadows = true; mr.lightProbeUsage = LightProbeUsage.Off; mr.reflectionProbeUsage = ReflectionProbeUsage.Off;
                GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic | StaticEditorFlags.OccluderStatic | StaticEditorFlags.OccludeeStatic);
                verts2 += acc.v.Count; tris2 += acc.t.Count / 3;
            }
            bundle.vertexCount = verts2; bundle.triangleCount = tris2; bundle.sourceRenderers = kept.Count;
            bundle.notes = $"origin(FBX)={origin}; kept: {string.Join(", ", keptNames)}";
            EditorUtility.SetDirty(bundle);
            AssetDatabase.SaveAssets();
            PrefabUtility.SaveAsPrefabAsset(root, PrefabPath(light));
            UnityEngine.Object.DestroyImmediate(root);
            AssetDatabase.SaveAssets();
            report.AppendLine($"{(light ? "LIGHT" : "FULL")}: kept {kept.Count} source renderers ({srcVerts} source verts) -> {accs.Count} draw meshes, {verts2} verts, {tris2} tris, {matCache.Count} grayscale materials");
            report.AppendLine("  kept: " + string.Join(", ", keptNames));
            report.AppendLine($"  removed: {droppedSignals} traffic-signal/pole triangles within {SignalRadius} m of the centre, {droppedSlivers} sliver triangles (cables casting streak shadows)");
            return ground;
        }

        public const float SignalRadius = 24f;
        // Street-furniture islands near the junction that are tall and slender (traffic signals, their mast arms, poles):
        // removed so no misleading signal heads remain at the officer's junction.
        static bool[] SignalIslands(int[] tris, Vector3[] verts, Matrix4x4 m, ref int dropped)
        {
            int nt = tris.Length / 3; var parent = new Dictionary<int, int>();
            int Find(int x) { while (parent.TryGetValue(x, out var p) && p != x) { parent[x] = parent.TryGetValue(p, out var pp) ? pp : p; x = p; } return x; }
            void Union(int a, int b) { a = Find(a); b = Find(b); if (a != b) parent[a] = b; }
            for (int i = 0; i < tris.Length; i += 3) { foreach (var k in new[] { tris[i], tris[i + 1], tris[i + 2] }) if (!parent.ContainsKey(k)) parent[k] = k; Union(tris[i], tris[i + 1]); Union(tris[i], tris[i + 2]); }
            var bounds = new Dictionary<int, Bounds>();
            for (int i = 0; i < tris.Length; i++)
            {
                int root = Find(tris[i]); var p = m.MultiplyPoint3x4(verts[tris[i]]);
                if (bounds.TryGetValue(root, out var b)) { b.Encapsulate(p); bounds[root] = b; } else bounds[root] = new Bounds(p, Vector3.zero);
            }
            var bad = new HashSet<int>();
            foreach (var kv in bounds)
            {
                var b = kv.Value; float d = new Vector2(b.center.x, b.center.z).magnitude;
                if (d < SignalRadius && b.max.y > 2.6f && Mathf.Max(b.size.x, b.size.z) < 15f) bad.Add(kv.Key); // signals, mast arms, signal heads, poles
            }
            var drop = new bool[nt];
            for (int t = 0; t < nt; t++) if (bad.Contains(Find(tris[t * 3]))) { drop[t] = true; dropped++; }
            return drop;
        }

        static bool Sliver(Vector3 a, Vector3 b, Vector3 c)
        {
            float ab = (b - a).magnitude, bc = (c - b).magnitude, ca = (a - c).magnitude, L = Mathf.Max(ab, Mathf.Max(bc, ca));
            if (L < 12f) return false;
            float h = Vector3.Cross(b - a, c - a).magnitude / L; // triangle height over its longest edge
            return h < 0.06f;
        }

        static int Vtx(Acc acc, int[] remap, int i, Vector3[] v, Vector3[] n, Vector2[] uv, bool hasN, bool hasUv, Matrix4x4 m, Matrix4x4 nm)
        {
            if (remap[i] >= 0) return remap[i];
            remap[i] = acc.v.Count;
            acc.v.Add(m.MultiplyPoint3x4(v[i]));
            acc.n.Add(hasN ? nm.MultiplyVector(n[i]).normalized : Vector3.up);
            acc.uv.Add(hasUv ? uv[i] : Vector2.zero);
            return remap[i];
        }

        // Highest upward-facing road triangle under the junction centre (block tiles only).
        static float GroundHeight(GameObject city)
        {
            float best = float.NegativeInfinity; var p = new Vector2(JunctionFbx.x + 0.8f, JunctionFbx.z + 0.8f);
            foreach (var r in city.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!r.name.StartsWith("Block") || r.name.Contains("Street")) continue;
                var mesh = r.GetComponent<MeshFilter>().sharedMesh; var m = r.transform.localToWorldMatrix;
                var v = mesh.vertices.Select(x => m.MultiplyPoint3x4(x)).ToArray(); var t = mesh.triangles;
                for (int i = 0; i < t.Length; i += 3)
                {
                    Vector3 a = v[t[i]], b = v[t[i + 1]], c = v[t[i + 2]];
                    if (Mathf.Abs(Vector3.Cross(b - a, c - a).normalized.y) < 0.7f) continue;
                    if (!Bary(p, a, b, c, out float y)) continue;
                    if (y < 10f && y > best) best = y;
                }
            }
            return float.IsNegativeInfinity(best) ? 0f : best;
        }

        static bool Bary(Vector2 p, Vector3 a, Vector3 b, Vector3 c, out float y)
        {
            Vector2 A = new Vector2(a.x, a.z), B = new Vector2(b.x, b.z), C = new Vector2(c.x, c.z);
            float d = (B.y - C.y) * (A.x - C.x) + (C.x - B.x) * (A.y - C.y); y = 0;
            if (Mathf.Abs(d) < 1e-8f) return false;
            float w1 = ((B.y - C.y) * (p.x - C.x) + (C.x - B.x) * (p.y - C.y)) / d, w2 = ((C.y - A.y) * (p.x - C.x) + (A.x - C.x) * (p.y - C.y)) / d, w3 = 1 - w1 - w2;
            if (w1 < 0 || w2 < 0 || w3 < 0) return false;
            y = w1 * a.y + w2 * b.y + w3 * c.y; return true;
        }

        // ---------- inspection photos (needs a GPU: run batch mode without -nographics) ----------
        [MenuItem("XR Labs/Traffic Demo/City/Render Inspection Photos")]
        public static void RenderPhotosMenu() => RenderPhotos(false);

        public static void RenderPhotos(bool light, bool source = false)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(source ? FbxPath : PrefabPath(light));
            if (prefab == null) { Debug.LogError("[TrafficDemo] build the city environment first"); return; }
            var prev = EditorSceneManager.NewPreviewScene();
            var city = (GameObject)PrefabUtility.InstantiatePrefab(prefab, prev);
            if (source) { city.transform.position = -JunctionFbx; foreach (var t in city.GetComponentsInChildren<Transform>()) if (t.name.Contains("Trees")) t.gameObject.SetActive(false); }
            string tag = source ? "source" : light ? "light" : "full";
            var lightGo = new GameObject("sun"); var l = lightGo.AddComponent<Light>(); l.type = LightType.Directional; l.intensity = 1.1f; l.shadows = LightShadows.Soft;
            lightGo.transform.rotation = Quaternion.Euler(55, -35, 0); EditorSceneManager.MoveGameObjectToScene(lightGo, prev);
            var camGo = new GameObject("cam"); var cam = camGo.AddComponent<Camera>(); EditorSceneManager.MoveGameObjectToScene(camGo, prev);
            cam.scene = prev; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.82f, 0.82f, 0.82f); cam.farClipPlane = 600;
            Directory.CreateDirectory("Logs/TrafficDemo/photos");
            void Shot(string name, int w, int h)
            {
                var rt = new RenderTexture(w, h, 24); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
                File.WriteAllBytes($"Logs/TrafficDemo/photos/{name}.png", tex.EncodeToPNG()); RenderTexture.active = null; cam.targetTexture = null;
                UnityEngine.Object.DestroyImmediate(rt); UnityEngine.Object.DestroyImmediate(tex);
            }
            // top-down orthographic, 0.05 m per pixel, 60 x 60 m around the junction; +Z (north) is up in the image
            cam.orthographic = true; cam.orthographicSize = 30f; cam.transform.SetPositionAndRotation(new Vector3(0, 120, 0), Quaternion.Euler(90, 0, 0)); Shot($"top_60m_{tag}", 1200, 1200);
            cam.orthographicSize = 100f; Shot($"top_200m_{tag}", 1000, 1000);
            cam.orthographic = false; cam.fieldOfView = 60;
            cam.transform.SetPositionAndRotation(new Vector3(0, 22, -46), Quaternion.LookRotation(new Vector3(0, -22, 46))); Shot($"overview_{tag}", 1280, 720);
            foreach (var (n, yaw) in new[] { ("north", 0f), ("east", 90f), ("south", 180f), ("west", 270f) })
            { cam.transform.SetPositionAndRotation(new Vector3(0, 1.7f, 0), Quaternion.Euler(8, yaw, 0)); Shot($"officer_{n}_{tag}", 1280, 720); }
            EditorSceneManager.ClosePreviewScene(prev);
            Debug.Log("[TrafficDemo] photos written to Logs/TrafficDemo/photos");
        }
    }

    // Texture import settings for the extracted city images: shared, mip-mapped, 1024 max (headset-friendly), ASTC on Android.
    public sealed class CityTexturePostprocessor : AssetPostprocessor
    {
        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(CityEnvironmentBuilder.TexDir + "/")) return;
            var ti = (TextureImporter)assetImporter;
            ti.maxTextureSize = 1024; ti.mipmapEnabled = true; ti.anisoLevel = 4;
            bool mask = assetPath.Contains(" alpha") || assetPath.EndsWith("a.jpg") && (assetPath.Contains("cfence") || assetPath.Contains("chainlink") || assetPath.Contains("blatt1a"));
            ti.sRGBTexture = !mask;
            var android = ti.GetPlatformTextureSettings("Android");
            android.overridden = true; android.maxTextureSize = 1024; android.format = TextureImporterFormat.ASTC_6x6;
            ti.SetPlatformTextureSettings(android);
        }
    }
}
