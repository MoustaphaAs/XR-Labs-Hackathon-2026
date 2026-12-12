using System.Collections;
using System.IO;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TrafficDemo.Tests
{
    // Normal entry path: load the built scene, let traffic run, give a raised-arm stop through the runner.
    public class TrafficDemoSceneSmokeTest
    {
        [UnityTest] public IEnumerator Scene_Loads_RunsTraffic_AndAcceptsGeneralStop()
        {
            SceneManager.LoadScene("TrafficDemo");
            yield return null; yield return null;
            var runner = Object.FindFirstObjectByType<TrafficDemoRunner>();
            Assert.IsNotNull(runner, "TrafficDemoRunner missing from scene");
            Assert.AreEqual("EDITOR_REHEARSAL", runner.ActiveSource);
            Assert.IsTrue(runner.carModels.Length == 3 && System.Array.TrueForAll(runner.carModels, m => m != null), "car models not bound");
            yield return new WaitForSeconds(3f);
            Assert.That(runner.Sim.Vehicles.Count, Is.GreaterThan(0));
            Assert.That(runner.Sim.Time, Is.GreaterThan(2.0));
            runner.Synth.Right = SynthArm.Up;
            yield return new WaitForSeconds(1.0f);
            Assert.AreEqual(PolicyMode.GeneralStop, runner.Control.Policy.Mode);
            yield return new WaitForSeconds(4f);
            Assert.IsTrue(File.Exists(runner.LogPath), runner.LogPath);
            // spectator snapshot for visual review
            var cam = runner.spectatorCamera; var rt = new RenderTexture(1280, 720, 24);
            cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
            var tex = new Texture2D(1280, 720, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1280, 720), 0, 0); tex.Apply();
            RenderTexture.active = null; cam.targetTexture = null;
            string dir = Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/TrafficDemo")); Directory.CreateDirectory(dir);
            File.WriteAllBytes(Path.Combine(dir, "smoke_general_stop.png"), tex.EncodeToPNG());
        }
    }
}
