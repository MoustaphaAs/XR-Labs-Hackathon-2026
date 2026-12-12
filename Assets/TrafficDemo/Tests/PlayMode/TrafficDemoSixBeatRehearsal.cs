using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TrafficDemo.Tests
{
    // Scripted desktop rehearsal of the six demo beats through the real scene runner (synthetic body, EDITOR_REHEARSAL).
    // Steps the runner deterministically and keeps the CSV + DIAG logs as Logs/TrafficDemo/rehearsal_six_beats_*.
    public class TrafficDemoSixBeatRehearsal
    {
        TrafficDemoRunner r;
        void Run(float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) r.StepOnce(0.02f, false); }
        bool Entered(string id) => r.Sim.Events.Any(e => e.Kind == "enter" && e.VehicleId == id);
        double EnterTime(string id) => r.Sim.Events.First(e => e.Kind == "enter" && e.VehicleId == id).Time;

        [UnityTest] public IEnumerator SixBeats_RunInOrder_AndKeepLogs()
        {
            SceneManager.LoadScene("TrafficDemo");
            yield return null; yield return null;
            r = Object.FindFirstObjectByType<TrafficDemoRunner>();
            r.enabled = false;                     // drive the runner's fixed step by hand
            r.ResetDemo();
            Assert.AreEqual("EDITOR_REHEARSAL", r.ActiveSource);

            // Beat 1: priority to the right - S1 waits at its line for E1.
            Run(8);
            Assert.IsTrue(Entered("E1") && Entered("S1"), "beat 1 cars did not cross");
            Assert.Less(EnterTime("E1"), EnterTime("S1"), "S1 must yield to E1");

            // Beat 2: raised right arm = general stop.
            Run(4);
            r.Synth.Right = SynthArm.Up; Run(1.5f);
            Assert.AreEqual(PolicyMode.GeneralStop, r.Control.Policy.Mode);
            int enteredAtStop = r.Sim.Events.Count(e => e.Kind == "enter");
            Run(5);
            // only committed cars (past the point of no return) may still enter
            Assert.That(r.Sim.Events.Count(e => e.Kind == "enter") - enteredAtStop, Is.LessThanOrEqualTo(2));

            // Beat 3: both arms horizontal facing north = N/S stop, E/W may drive.
            r.Synth.Left = r.Synth.Right = SynthArm.Side; Run(1.5f);
            Assert.AreEqual(PolicyMode.Directional, r.Control.Policy.Mode);
            Assert.AreEqual(Axis.NorthSouth, r.Control.Policy.StopAxis);

            // Beat 4: lower the arms and turn the head: the order persists.
            int v = r.Control.Policy.Version;
            r.Synth.Left = r.Synth.Right = SynthArm.Down; Run(1.5f);
            r.Synth.HeadYawOffset = 70; Run(2f); r.Synth.HeadYawOffset = 0; Run(0.5f);
            Assert.AreEqual(v, r.Control.Policy.Version, "lowering arms / head turn must not change the order");

            // Beat 5: physical quarter turn (body) switches the stopped axis.
            r.Synth.BodyYaw = 90; Run(2.5f);
            Assert.AreEqual(Axis.EastWest, r.Control.Policy.StopAxis, r.Recognizer.LastNote);
            Run(6);

            // Beat 6: point at a held lead car, beckon: only that car leaves.
            Assert.IsTrue(r.PointAtNext(), "no held lead car to point at");
            Run(1);
            string sel = r.Control.SelectedId;
            Assert.IsNotNull(sel, r.Recognizer.PointCandidate + " " + r.Control.LastRejection);
            var lead = r.Sim.Find(sel);
            var follower = r.Sim.Vehicles.Where(x => x.From == lead.From && x.S < lead.S && x.Phase == VehiclePhase.Approaching).OrderByDescending(x => x.S).FirstOrDefault();
            r.Pipeline.Beckon(); Run(1.3f); r.Synth.Right = SynthArm.Down; r.Synth.HeadYawOffset = 0; Run(6);
            Assert.IsTrue(Entered(sel), "beckoned car did not leave");
            if (follower != null) Assert.AreEqual(VehiclePhase.Approaching, follower.Phase, "follower must keep waiting");

            string csv = r.LogPath; r.CloseLogs();
            string dir = Path.GetDirectoryName(csv);
            string keep = Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/TrafficDemo")), "rehearsal_six_beats.csv");
            File.Copy(csv, keep, true);
            var diag = Directory.GetFiles(dir, "DIAG_EDITOR_REHEARSAL_*.txt").OrderBy(File.GetLastWriteTimeUtc).Last();
            File.Copy(diag, Path.ChangeExtension(keep, null) + "_diag.txt", true);
        }
    }
}
