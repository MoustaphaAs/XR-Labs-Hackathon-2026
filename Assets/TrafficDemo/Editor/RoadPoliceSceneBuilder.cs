using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TrafficDemo.EditorTools
{
    // Builds the game scenes in the real city: RoadPoliceCity (full city, desktop/jury) and RoadPoliceCity_Light (Focus 3).
    // Idempotent: rebuilding replaces the scenes; the GameConfig asset is created once and then kept (it holds tuning).
    // Menu: XR Labs > Road Police > Build Game Scenes. Needs the city prefabs (XR Labs > Traffic Demo > City > Build City Environment).
    public static class RoadPoliceSceneBuilder
    {
        const string Root = TrafficSceneBuilder.Root;
        public const string FullScene = Root + "/Scenes/RoadPoliceCity.unity";
        public const string LightScene = Root + "/Scenes/RoadPoliceCity_Light.unity";
        const string ConfigPath = Root + "/Config/RoadPoliceGame.asset";
        const string MonoDir = Root + "/Materials/Mono";
        const string Male13 = Root + "/Models/Officer/Male_13.fbx", StartPlank = Root + "/Models/Officer/StartPlank.fbx";
        const int LayerFP = 8, LayerTP = 9;
        public static bool FirstPersonStartPlank = false;
        static readonly string[] HeadParts = { "CC_Base_Body.001", "CC_Base_Eye", "CC_Base_Teeth", "CC_Base_Tongue", "Classic_short", "Kevin_Brow" };

        [MenuItem("XR Labs/Road Police/Build Game Scenes")]
        public static void BuildBoth()
        {
            OfficerModels.Configure();
            Build(false); Build(true);
            var keep = EditorBuildSettings.scenes.Where(s => s.path != FullScene && s.path != LightScene);
            EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(FullScene, true), new EditorBuildSettingsScene(LightScene, true) }.Concat(keep).ToArray();
            AssetDatabase.SaveAssets();
            EditorSceneManager.OpenScene(FullScene);
        }

        public static void BuildBothBatch() => Run(BuildBoth);

        [MenuItem("XR Labs/Road Police/Open Game Scene")]
        public static void OpenGame() { if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) EditorSceneManager.OpenScene(FullScene); }

        [MenuItem("XR Labs/Road Police/Play Game Scene")]
        public static void PlayGame()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(FullScene); EditorApplication.isPlaying = true;
        }

        static void Build(bool light)
        {
            string cityPrefab = CityEnvironmentBuilder.PrefabPath(light);
            var city = AssetDatabase.LoadAssetAtPath<GameObject>(cityPrefab);
            if (city == null) throw new Exception($"City prefab missing: {cityPrefab}. Run XR Labs > Traffic Demo > City > Build City Environment first.");
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            var cfg = Config();
            var sim = cfg.city;
            Color fog = new Color(0.70f, 0.70f, 0.70f);

            // ---- light and atmosphere (monochrome: grey sky, grey fog that hides the cut edge of the city) ----
            var sun = new GameObject("Sun").AddComponent<Light>(); sun.type = LightType.Directional; sun.intensity = 1.15f;
            sun.transform.rotation = Quaternion.Euler(48, -35, 0); sun.color = Color.white;
            sun.shadows = light ? LightShadows.Hard : LightShadows.Soft; sun.shadowStrength = 0.75f; sun.shadowBias = 0.04f; sun.shadowNormalBias = 0.3f;
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.62f, 0.62f, 0.62f); RenderSettings.ambientEquatorColor = new Color(0.50f, 0.50f, 0.50f); RenderSettings.ambientGroundColor = new Color(0.28f, 0.28f, 0.28f);
            RenderSettings.skybox = null; RenderSettings.fog = true; RenderSettings.fogMode = FogMode.Linear; RenderSettings.fogColor = fog;
            RenderSettings.fogStartDistance = light ? 45f : 60f; RenderSettings.fogEndDistance = light ? 115f : 165f;

            var env = ((GameObject)PrefabUtility.InstantiatePrefab(city, scene)).transform; env.name = light ? "City (light)" : "City";
            var ground = GameObject.CreatePrimitive(PrimitiveType.Plane); ground.name = "Horizon ground"; UnityEngine.Object.DestroyImmediate(ground.GetComponent<Collider>());
            ground.transform.position = new Vector3(0, -0.05f, 0); ground.transform.localScale = Vector3.one * 60f; ground.isStatic = true;
            ground.GetComponent<Renderer>().sharedMaterial = Mono("Ground", 0.30f); ground.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            // ---- cameras ----
            var officer = new GameObject("Officer").transform;
            var rig = new GameObject("XR Rig").transform;
            var camGo = new GameObject("Head Camera"); camGo.tag = "MainCamera"; camGo.transform.SetParent(rig); camGo.transform.localPosition = new Vector3(0, 1.7f, 0);
            var cam = camGo.AddComponent<Camera>(); cam.nearClipPlane = 0.05f; cam.farClipPlane = light ? 125f : 175f; cam.stereoTargetEye = StereoTargetEyeMask.Both;
            cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = fog; cam.cullingMask = ~(1 << LayerTP);
            camGo.AddComponent<AudioListener>();
            var spec = new GameObject("Spectator Camera").AddComponent<Camera>();
            spec.stereoTargetEye = StereoTargetEyeMask.None; spec.depth = 1; spec.farClipPlane = 400f; spec.nearClipPlane = 0.05f; spec.fieldOfView = 55f;
            spec.clearFlags = CameraClearFlags.SolidColor; spec.backgroundColor = fog; spec.cullingMask = ~(1 << LayerFP);
            var sv = spec.gameObject.AddComponent<SpectatorView>(); sv.officer = officer; sv.includeEyes = true;
            sv.overviewOffset = new Vector3(0f, 24f, -44f); sv.overviewLook = new Vector3(0f, 0f, 6f); // down the south street: the corners are built up
            sv.topDownHeight = 82f; sv.orbitRadius = 40f; sv.orbitHeight = 72f; sv.behindDistance = 8f; sv.behindHeight = 4.5f;

            // ---- traffic runner ----
            var runner = new GameObject("TrafficDemo").AddComponent<TrafficDemoRunner>();
            runner.sim = sim; runner.gestures = cfg.gestures; runner.seed = cfg.seed; runner.monochrome = true; runner.autoSpawn = false;
            runner.carModels = TrafficSceneBuilder.ModelPaths.Select(p => AssetDatabase.LoadAssetAtPath<GameObject>(p)).ToArray();
            runner.baseMaterial = TrafficSceneBuilder.MatAsset("Base", Color.white);
            runner.lineMaterial = TrafficSceneBuilder.MatAsset("Line", Color.white, "Sprites/Default");
            runner.monoMaterial = Mono("Base", 1f); runner.glowMaterial = Mono("Glow", 1f, 1f);
            runner.officer = officer; runner.rigCamera = cam; runner.spectatorCamera = spec;
            var liveType = Type.GetType("TrafficDemo.XR.LiveXRInputSource, TrafficDemo.XR");
            if (liveType != null)
            {
                var live = (MonoBehaviour)rig.gameObject.AddComponent(liveType);
                liveType.GetField("rigCamera")?.SetValue(live, cam);
                runner.liveSource = live;
            }

            // ---- officer bodies: Male_13 for the spectator, headless Start Plank for the wearer, translucent Male_13 ghost for lessons ----
            var tp = Avatar(Male13, "Officer (spectator view)", OfficerAvatar.RigKind.CCBase, false, LayerTP, null);
            // Start Plank's rig has only thumb and index finger bones, so it cannot show individual fingers: the wearer's
            // body is Male_13 (five fingers x three bones) with its head drawn as a shadow only. Set the flag to use Start Plank.
            var fp = FirstPersonStartPlank
                ? Avatar(StartPlank, "Officer (first person)", OfficerAvatar.RigKind.Mixamo, true, LayerFP, null)
                : Avatar(Male13, "Officer (first person)", OfficerAvatar.RigKind.CCBase, true, LayerFP, null);
            var ghostMat = AssetAt(MonoDir + "/Ghost.mat", () => new Material(Shader.Find("TrafficDemo/MonoGhost")));
            var ghost = Avatar(Male13, "Tutorial ghost", OfficerAvatar.RigKind.CCBase, false, 0, ghostMat);

            // ---- world UI and game flow ----
            var director = new GameObject("Game Director").AddComponent<GameDirector>();
            director.runner = runner; director.config = cfg; director.thirdPerson = tp; director.firstPerson = fp; director.ghost = ghost;
            director.menu = new GameObject("World Menu").AddComponent<WorldPanel>(); director.menu.width = 1.2f;
            director.hud = new GameObject("World HUD").AddComponent<WorldPanel>(); director.hud.width = 0.9f;
            director.cursorL = new GameObject("Hand Ray L").AddComponent<RayCursor>(); director.cursorR = new GameObject("Hand Ray R").AddComponent<RayCursor>();
            director.lineMaterial = runner.lineMaterial;

            string path = light ? LightScene : FullScene;
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            EditorSceneManager.SaveScene(scene, path);
            Debug.Log($"[RoadPolice] Scene built: {path} (city {cityPrefab}); live adapter bound: {liveType != null}; avatars tp={tp != null} fp={fp != null} ghost={ghost != null}");
        }

        static GameConfig Config()
        {
            var c = AssetDatabase.LoadAssetAtPath<GameConfig>(ConfigPath);
            if (c != null) return c;
            Directory.CreateDirectory(Path.GetDirectoryName(ConfigPath));
            c = ScriptableObject.CreateInstance<GameConfig>(); c.city = SimConfig.City();
            AssetDatabase.CreateAsset(c, ConfigPath); AssetDatabase.SaveAssets(); return c;
        }

        static OfficerAvatar Avatar(string fbx, string name, OfficerAvatar.RigKind rig, bool firstPerson, int layer, Material overrideMat)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(fbx);
            if (asset == null) { Debug.LogWarning($"[RoadPolice] {fbx} missing: {name} not created (copy the officer FBX files, README)."); return null; }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset); go.name = name;
            foreach (var t in go.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
            foreach (var r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r.name.Contains("EyeOcclusion") || r.name.Contains("TearLine")) { r.enabled = false; continue; }
                r.sharedMaterials = r.sharedMaterials.Select(m => overrideMat ? overrideMat : Mono("Officer_" + Category(m ? m.name : ""), Value(Category(m ? m.name : ""), firstPerson))).ToArray();
                r.shadowCastingMode = overrideMat ? UnityEngine.Rendering.ShadowCastingMode.Off : UnityEngine.Rendering.ShadowCastingMode.On;
                if (firstPerson && Array.IndexOf(HeadParts, r.name) >= 0) r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.ShadowsOnly; // no head inside the camera
                if (r is SkinnedMeshRenderer s) s.updateWhenOffscreen = true; // IK moves the hands far outside the bind-pose bounds
            }
            var av = go.AddComponent<OfficerAvatar>(); av.rig = rig; av.firstPerson = firstPerson;
            return av;
        }

        // Officer uniform in grey values: dark vest and boots, mid shirt, light skin, white tags.
        static string Category(string m)
        {
            m = m.ToLowerInvariant();
            if (m.Contains("skin") || m.Contains("nail")) return "Skin";
            if (m.Contains("hair") || m.Contains("scalp") || m.Contains("brow") || m.Contains("eyelash")) return "Hair";
            if (m.Contains("eye") || m.Contains("cornea")) return "Eye";
            if (m.Contains("teeth")) return "Teeth";
            if (m.Contains("tongue")) return "Tongue";
            if (m.Contains("tag") || m.Contains("plare") || m.Contains("plate")) return "Tag";
            if (m.Contains("boot")) return "Boots";
            if (m.Contains("pant")) return "Pants";
            if (m.Contains("shirt")) return "Shirt";
            if (m == "material_001") return "Vest";
            if (m == "material.001") return "Body";   // Start Plank: one material for the whole first-person body
            return "Gear";
        }
        static float Value(string cat, bool fp) => cat switch
        {
            "Skin" => 0.70f, "Hair" => 0.08f, "Eye" => 0.30f, "Teeth" => 0.80f, "Tongue" => 0.40f, "Tag" => 0.95f,
            "Boots" => 0.07f, "Pants" => 0.20f, "Shirt" => 0.36f, "Vest" => 0.14f, "Body" => 0.34f, _ => 0.25f
        };

        static Material Mono(string name, float value, float emission = 0f) => AssetAt($"{MonoDir}/{name}.mat", () => new Material(Shader.Find("TrafficDemo/Mono")), m =>
        {
            m.SetColor("_Color", new Color(value, value, value)); m.SetFloat("_Emission", emission); m.enableInstancing = true;
        });

        static Material AssetAt(string path, Func<Material> make, Action<Material> set = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            var m = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (m == null) { m = make(); AssetDatabase.CreateAsset(m, path); }
            set?.Invoke(m); EditorUtility.SetDirty(m); return m;
        }

        // ---------- builds ----------
        public static void BuildWindowsBatch() => Run(() => BuildPlayer(BuildTarget.StandaloneWindows64, "Builds/Desktop/TrafficControlVR.exe", FullScene));

        public static void BuildPlayer(BuildTarget target, string path, string scene)
        {
            if (!File.Exists(scene)) BuildBoth();
            var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { scene }, locationPathName = path, target = target, options = BuildOptions.None });
            Debug.Log($"[RoadPolice] Build {target}: {r.summary.result}, {r.summary.totalSize / 1048576f:0.0} MB, errors {r.summary.totalErrors}, output {path}");
            if (r.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded) throw new Exception("Build failed: " + r.summary.result);
        }

        static void Run(Action a)
        {
            try { a(); EditorApplication.Exit(0); }
            catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }
    }
}
