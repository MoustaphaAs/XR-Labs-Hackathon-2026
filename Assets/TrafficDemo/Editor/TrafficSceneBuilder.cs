using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TrafficDemo.EditorTools
{
    // Deterministic builder for the traffic demo scene. Menu: XR Labs > Traffic Demo > Build Scene.
    public static class TrafficSceneBuilder
    {
        public const string Root = "Assets/TrafficDemo";
        public const string ScenePath = Root + "/Scenes/TrafficDemo.unity";
        public static readonly string[] ModelPaths = { Root + "/Models/Golf.fbx", Root + "/Models/Van.fbx", Root + "/Models/LandCruiser.fbx" };

        [MenuItem("XR Labs/Traffic Demo/Build Scene")]
        public static void BuildScene()
        {
            var sim = new SimConfig();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Directory.CreateDirectory(Root + "/Materials");
            var asphalt = MatAsset("Asphalt", new Color(0.18f, 0.18f, 0.2f));
            var marking = MatAsset("Marking", Color.white);
            var grass = MatAsset("Grass", new Color(0.3f, 0.45f, 0.25f));
            var baseMat = MatAsset("Base", Color.white);
            var lineMat = MatAsset("Line", Color.white, "Sprites/Default");

            var light = new GameObject("Sun").AddComponent<Light>(); light.type = LightType.Directional; light.intensity = 1.1f;
            light.transform.rotation = Quaternion.Euler(50, -30, 0); light.shadows = LightShadows.None; // mobile budget
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat; RenderSettings.ambientLight = new Color(0.55f, 0.55f, 0.6f);

            var env = new GameObject("Junction").transform;
            float roadLen = (sim.exitDistance + 15f) * 2f; // cars leave the view before the asphalt ends
            Box(env, "Ground", new Vector3(0, -0.06f, 0), new Vector3(roadLen + 20, 0.1f, roadLen + 20), grass);
            Box(env, "Road_NS", new Vector3(0, -0.01f, 0), new Vector3(sim.boxHalf * 2, 0.02f, roadLen), asphalt);
            Box(env, "Road_EW", new Vector3(0, -0.009f, 0), new Vector3(roadLen, 0.02f, sim.boxHalf * 2), asphalt);
            for (int i = 0; i < 4; i++)
            {
                var a = (Approach)i; Vector3 from = Compass.FromDir(a), travel = -from; Vector3 right = new Vector3(travel.z, 0, -travel.x);
                float stopDist = sim.boxHalf + sim.crosswalkWidth + sim.stopLineGap;
                // zebra crossing across the whole road, just outside the box; the stop line is before it
                for (float x = -sim.boxHalf + 0.35f; x < sim.boxHalf; x += 1.0f)
                {
                    var stripe = Box(env, "Zebra_" + a, from * (sim.boxHalf + sim.crosswalkWidth * 0.5f) + Vector3.Cross(Vector3.up, from) * x + Vector3.up * 0.011f, new Vector3(0.5f, 0.02f, sim.crosswalkWidth - 0.4f), marking);
                    stripe.rotation = Quaternion.LookRotation(travel);
                }
                var sl = Box(env, "StopLine_" + a, from * (stopDist + 0.2f) + right * sim.laneOffset + Vector3.up * 0.01f, new Vector3(sim.laneOffset * 2, 0.02f, 0.4f), marking);
                sl.rotation = Quaternion.LookRotation(travel);
                for (float d = stopDist + 2; d < roadLen * 0.5f; d += 6) // centre dashes
                { var dash = Box(env, "Dash", from * d + Vector3.up * 0.01f, new Vector3(0.15f, 0.02f, 3f), marking); dash.rotation = Quaternion.LookRotation(travel); }
                var letter = new GameObject("Label_" + a).AddComponent<TextMesh>();
                letter.transform.SetParent(env); letter.text = a.ToString().ToUpper(); letter.fontSize = 64; letter.characterSize = 0.3f;
                letter.anchor = TextAnchor.MiddleCenter; letter.color = Color.white;
                letter.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf"); letter.GetComponent<MeshRenderer>().sharedMaterial = letter.font.material;
                letter.transform.position = from * 16f - right * 5.5f + Vector3.up * 0.05f;
                letter.transform.rotation = Quaternion.LookRotation(Vector3.down, from);
            }

            var officer = new GameObject("Officer").transform;
            var rig = new GameObject("XR Rig").transform;
            var camGo = new GameObject("Head Camera"); camGo.tag = "MainCamera"; camGo.transform.SetParent(rig); camGo.transform.localPosition = new Vector3(0, 1.7f, 0);
            var cam = camGo.AddComponent<Camera>(); cam.nearClipPlane = 0.05f; cam.farClipPlane = 300f; cam.stereoTargetEye = StereoTargetEyeMask.Both;
            camGo.AddComponent<AudioListener>();
            var spec = new GameObject("Spectator Camera").AddComponent<Camera>();
            spec.transform.position = new Vector3(-17, 16, -17); spec.transform.LookAt(new Vector3(0, 0, 2));
            spec.stereoTargetEye = StereoTargetEyeMask.None; spec.depth = 1; spec.farClipPlane = 400f;
            spec.gameObject.AddComponent<SpectatorView>().officer = officer;

            var runnerGo = new GameObject("TrafficDemo");
            var runner = runnerGo.AddComponent<TrafficDemoRunner>();
            runner.carModels = ModelPaths.Select(p => AssetDatabase.LoadAssetAtPath<GameObject>(p)).ToArray();
            runner.baseMaterial = baseMat; runner.lineMaterial = lineMat;
            runner.officer = officer; runner.rigCamera = cam; runner.spectatorCamera = spec;

            // Live adapter lives in an optional assembly; bind it only when that assembly compiled.
            var liveType = Type.GetType("TrafficDemo.XR.LiveXRInputSource, TrafficDemo.XR");
            if (liveType != null)
            {
                var live = (MonoBehaviour)rig.gameObject.AddComponent(liveType);
                liveType.GetField("rigCamera")?.SetValue(live, cam);
                runner.liveSource = live;
            }
            else Debug.LogWarning("[TrafficDemo] TrafficDemo.XR not compiled (com.unity.xr.hands missing): scene has rehearsal input only.");

            Directory.CreateDirectory(Path.GetDirectoryName(ScenePath));
            EditorSceneManager.SaveScene(scene, ScenePath);
            var others = EditorBuildSettings.scenes.Where(s => s.path != ScenePath);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(ScenePath, true) }.Concat(others).ToArray();
            Debug.Log($"[TrafficDemo] Scene built: {ScenePath}; live adapter bound: {liveType != null}; models: {string.Join(",", runner.carModels.Select(m => m ? m.name : "MISSING"))}");
        }

        public static Material MatAsset(string name, Color c, string shader = "Standard")
        {
            string p = $"{Root}/Materials/{name}.mat";
            var m = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (m == null) { m = new Material(Shader.Find(shader)); AssetDatabase.CreateAsset(m, p); }
            m.color = c; EditorUtility.SetDirty(m); return m;
        }

        static Transform Box(Transform parent, string name, Vector3 pos, Vector3 size, Material m)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube); go.name = name;
            UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent); go.transform.position = pos; go.transform.localScale = size;
            go.GetComponent<Renderer>().sharedMaterial = m; go.isStatic = true; return go.transform;
        }

        // ---------- batch entry points (see README) ----------
        public static void BuildSceneBatch() => RunBatch(() => { BuildScene(); ReportModels(); });
        public static void ReportModelsBatch() => RunBatch(ReportModels);

        [MenuItem("XR Labs/Traffic Demo/Report Model Bounds")]
        public static void ReportModels()
        {
            var sb = new StringBuilder("model,renderers,triangles,raw_size,normalized_size,long_axis_was_x\n");
            var runnerLen = TrafficDemoRunner.DefaultModelLengths;
            var previewScene = EditorSceneManager.NewPreviewScene();
            var cam = new GameObject("cam").AddComponent<Camera>(); EditorSceneManager.MoveGameObjectToScene(cam.gameObject, previewScene);
            cam.scene = previewScene; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.8f, 0.85f, 0.9f);
            var lightGo = new GameObject("l"); var l = lightGo.AddComponent<Light>(); l.type = LightType.Directional; lightGo.transform.rotation = Quaternion.Euler(40, 30, 0);
            EditorSceneManager.MoveGameObjectToScene(lightGo, previewScene);
            for (int i = 0; i < ModelPaths.Length; i++)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(ModelPaths[i]);
                if (asset == null) { sb.AppendLine($"{ModelPaths[i]},MISSING"); continue; }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, previewScene);
                var raw = TrafficDemoRunner.Bounds(go).size;
                int tris = go.GetComponentsInChildren<MeshFilter>().Sum(mf => mf.sharedMesh ? mf.sharedMesh.triangles.Length / 3 : 0)
                         + go.GetComponentsInChildren<SkinnedMeshRenderer>().Sum(s => s.sharedMesh ? s.sharedMesh.triangles.Length / 3 : 0);
                TrafficDemoRunner.NormalizeModel(go, runnerLen[i], TrafficDemoRunner.DefaultModelYawOffsets[i]);
                go.transform.position += new Vector3(i * 4f, 0, 0);
                var n = TrafficDemoRunner.Bounds(go).size;
                sb.AppendLine($"{asset.name},{go.GetComponentsInChildren<Renderer>().Length},{tris},{raw.x:0.00}x{raw.y:0.00}x{raw.z:0.00},{n.x:0.00}x{n.y:0.00}x{n.z:0.00},{raw.x > raw.z}");
                // arrow showing +Z (direction of travel the runner assumes is the car's front)
                var arrow = GameObject.CreatePrimitive(PrimitiveType.Sphere); EditorSceneManager.MoveGameObjectToScene(arrow, previewScene);
                arrow.transform.position = new Vector3(i * 4f, 1.0f, runnerLen[i] * 0.5f + 0.6f); arrow.transform.localScale = Vector3.one * 0.6f;
                var red = new Material(Shader.Find("Standard")) { color = Color.red }; arrow.GetComponent<Renderer>().sharedMaterial = red;
            }
            cam.transform.position = new Vector3(14f, 7f, -3f); cam.transform.LookAt(new Vector3(4f, 0.5f, 0.5f));
            string outDir = Path.GetFullPath("Logs/TrafficDemo"); Directory.CreateDirectory(outDir);
            var rt = new RenderTexture(1280, 720, 24); cam.targetTexture = rt; cam.Render();
            RenderTexture.active = rt; var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply();
            File.WriteAllBytes(Path.Combine(outDir, "model_preview.png"), tex.EncodeToPNG()); RenderTexture.active = null;
            EditorSceneManager.ClosePreviewScene(previewScene);
            File.WriteAllText(Path.Combine(outDir, "model_report.csv"), sb.ToString());
            Debug.Log("[TrafficDemo] Model report:\n" + sb);
        }

        public static void BuildWindows() => RunBatch(() => Build(BuildTarget.StandaloneWindows64, "Builds/Desktop/TrafficControlVR.exe"));

        // Flat Android build as a toolchain check. The headset build additionally needs the VIVE OpenXR plugin (README).
        public static void BuildAndroid() => RunBatch(() =>
        {
            PlayerSettings.SetApplicationIdentifier(UnityEditor.Build.NamedBuildTarget.Android, "com.xrlabs.trafficcontrolvr");
            PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
            PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
            Build(BuildTarget.Android, "Builds/Android/TrafficControlVR.apk");
        });

        public static void Build(BuildTarget target, string path)
        {
            if (!File.Exists(ScenePath)) BuildScene();
            var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { ScenePath }, locationPathName = path, target = target, options = BuildOptions.None });
            Debug.Log($"[TrafficDemo] Build {target}: {r.summary.result}, {r.summary.totalSize / 1048576f:0.0} MB, errors {r.summary.totalErrors}, output {path}");
            if (r.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) throw new Exception("Build failed: " + r.summary.result);
        }

        static void RunBatch(Action a)
        {
            try { a(); EditorApplication.Exit(0); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }
    }
}
