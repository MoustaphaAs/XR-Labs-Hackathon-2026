using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace TrafficDemo.EditorTools
{
    // Import settings and an inspection report for the two supplied officer models.
    //  Male_13.fbx   : complete officer (CC_Base skeleton) for spectator views and the tutorial ghost.
    //  StartPlank.fbx: headless Mixamo body for the first-person view. Its only clip is a plank exercise: animation is not imported.
    public static class OfficerModels
    {
        public const string Dir = "Assets/TrafficDemo/Models/Officer";
        public const string Male13 = Dir + "/Male_13.fbx", StartPlank = Dir + "/StartPlank.fbx";

        public static void Configure()
        {
            foreach (var p in new[] { Male13, StartPlank })
            {
                var imp = AssetImporter.GetAtPath(p) as ModelImporter; if (imp == null) continue;
                if (imp.animationType == ModelImporterAnimationType.Generic && !imp.importAnimation && !imp.importCameras && !imp.importLights) continue;
                imp.animationType = ModelImporterAnimationType.Generic; imp.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
                imp.importAnimation = false; imp.importCameras = false; imp.importLights = false; imp.importBlendShapes = false;
                imp.SaveAndReimport();
            }
        }

        public static void PoseReportBatch()
        {
            try { Configure(); PoseReport(); EditorApplication.Exit(0); } catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        // Both models driven by the synthetic body through the real recognizer, one gesture per column.
        [MenuItem("XR Labs/Traffic Demo/Diagnostics/Report Officer Pose")]
        public static void PoseReport()
        {
            var prev = EditorSceneManager.NewPreviewScene();
            var cam = new GameObject("cam").AddComponent<Camera>(); EditorSceneManager.MoveGameObjectToScene(cam.gameObject, prev);
            cam.scene = prev; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = new Color(0.35f, 0.35f, 0.35f); cam.orthographic = true; cam.orthographicSize = 1.6f;
            var lg = new GameObject("l"); var l = lg.AddComponent<Light>(); l.type = LightType.Directional; lg.transform.rotation = Quaternion.Euler(30, 160, 0); EditorSceneManager.MoveGameObjectToScene(lg, prev);
            var arms = new (SynthArm L, SynthArm R, string n)[] { (SynthArm.Down, SynthArm.Down, "down"), (SynthArm.Down, SynthArm.Up, "vertical"), (SynthArm.Side, SynthArm.Side, "horizontal"), (SynthArm.Down, SynthArm.Point, "point"), (SynthArm.Down, SynthArm.Palm, "palm"), (SynthArm.Whistle, SynthArm.Down, "whistle") };
            for (int row = 0; row < 2; row++)
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(row == 0 ? Male13 : StartPlank); if (asset == null) continue;
                for (int c = 0; c < arms.Length; c++)
                {
                    var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, prev);
                    var av = go.AddComponent<OfficerAvatar>(); av.rig = row == 0 ? OfficerAvatar.RigKind.CCBase : OfficerAvatar.RigKind.Mixamo; av.Bind();
                    var synth = new SyntheticBody { Left = arms[c].L, Right = arms[c].R, PointTarget = new Vector3(-6, 1, 14), PalmTarget = new Vector3(-6, 1, 14) };
                    var g = new GestureRecognizer(); g.ResetState(180); synth.BodyYaw = 180; synth.Cal = g.Cal; // face the camera
                    BodyFrame f = null; for (int i = 0; i < 10; i++) { f = synth.Frame(i * 0.02); g.Update(f, null, null, null); }
                    var pose = OfficerAvatar.PoseFrom(f, g);
                    var off = new Vector3(c * 1.6f + row * 20f, 0, 0);
                    pose.neck += off; pose.leftHand += off; pose.rightHand += off;
                    av.Apply(pose);
                }
            }
            Directory.CreateDirectory("Logs/TrafficDemo/photos");
            cam.orthographicSize = 1.1f;
            foreach (var (name, z) in new[] { ("pose_male13", 0f), ("pose_startplank", 20f) })
            {
                cam.transform.SetPositionAndRotation(new Vector3(4f + z, 1.1f, -4f), Quaternion.identity); cam.aspect = 9.6f / 2.2f;
                var rt = new RenderTexture(1920, 440, 24); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                var tex = new Texture2D(1920, 440, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1920, 440), 0, 0); tex.Apply();
                File.WriteAllBytes($"Logs/TrafficDemo/photos/{name}.png", tex.EncodeToPNG()); RenderTexture.active = null; cam.targetTexture = null;
            }
            EditorSceneManager.ClosePreviewScene(prev);
        }

        public static void ReportBatch()
        {
            try { Configure(); Report(); EditorApplication.Exit(0); } catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
        }

        [MenuItem("XR Labs/Traffic Demo/Diagnostics/Report Officer Models")]
        public static void Report()
        {
            var sb = new StringBuilder();
            var prev = EditorSceneManager.NewPreviewScene();
            var cam = new GameObject("cam").AddComponent<Camera>(); EditorSceneManager.MoveGameObjectToScene(cam.gameObject, prev);
            cam.scene = prev; cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Color.gray; cam.orthographic = true;
            var lg = new GameObject("l"); var l = lg.AddComponent<Light>(); l.type = LightType.Directional; lg.transform.rotation = Quaternion.Euler(30, 150, 0); EditorSceneManager.MoveGameObjectToScene(lg, prev);
            Directory.CreateDirectory("Logs/TrafficDemo/photos");
            float x = 0;
            foreach (var p in new[] { Male13, StartPlank })
            {
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (asset == null) { sb.AppendLine($"{p}: MISSING"); continue; }
                var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, prev); go.transform.position = new Vector3(x, 0, 0); x += 2.5f;
                var rs = go.GetComponentsInChildren<Renderer>(); var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds);
                sb.AppendLine($"== {p}: renderers={rs.Length} bounds centre={b.center - go.transform.position:F3} size={b.size:F3} skinned={go.GetComponentsInChildren<SkinnedMeshRenderer>().Length} animator={go.GetComponent<Animator>() != null}");
                foreach (var r in rs) sb.AppendLine($"   renderer {r.name}: {string.Join(", ", r.sharedMaterials.Select(m => m ? m.name : "null"))}");
                foreach (var t in go.GetComponentsInChildren<Transform>())
                {
                    string n = t.name;
                    if (n.Contains("Upperarm") || n.Contains("Forearm") && !n.Contains("Twist") || n.EndsWith("_Hand") || n.EndsWith("Arm") || n.EndsWith("ForeArm") || n.EndsWith("Hand") || n.Contains("Head") || n.Contains("Hips") || n.Contains("Hip") || n.Contains("Neck") || n.Contains("Index1") || n.Contains("Thumb1") || n.Contains("Spine"))
                        sb.AppendLine($"   bone {n}: pos={t.position - go.transform.position:F3} rot={t.rotation.eulerAngles:F1} fwd={t.forward:F2} up={t.up:F2} right={t.right:F2}");
                }
            }
            void Shot(string name, Vector3 pos, Vector3 look)
            {
                cam.orthographicSize = 1.2f; cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look));
                var rt = new RenderTexture(1000, 600, 24); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                var tex = new Texture2D(1000, 600, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1000, 600), 0, 0); tex.Apply();
                File.WriteAllBytes($"Logs/TrafficDemo/photos/{name}.png", tex.EncodeToPNG()); RenderTexture.active = null; cam.targetTexture = null;
            }
            Shot("officers_front", new Vector3(1.25f, 1.0f, 6f), Vector3.back);
            Shot("officers_side", new Vector3(8f, 1.0f, 0f), Vector3.left);
            EditorSceneManager.ClosePreviewScene(prev);
            File.WriteAllText("Logs/TrafficDemo/officer_models.txt", sb.ToString());
        }
    }
}
