using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TrafficDemo.Tests
{
    // Regression: traffic stays continuous, cleared cars leave the scene, and a general stop never blocks the demo permanently.
    public class TrafficDemoContinuousTraffic
    {
        TrafficDemoRunner r; bool checkStarvation;
        void Run(float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) { r.StepOnce(0.02f, false); Check(); } }
        void Check()
        {
            foreach (var g in r.Sim.Vehicles.GroupBy(v => v.From))
            {
                Assert.That(g.Count(v => v.Phase == VehiclePhase.Approaching), Is.LessThanOrEqualTo(4), $"queue on {g.Key} grows without bound");
                var lane = g.OrderByDescending(v => v.S).ToList();
                for (int j = 1; j < lane.Count; j++) Assert.That(lane[j - 1].S - lane[j - 1].Length - lane[j].S, Is.GreaterThan(0f), $"{lane[j].Id} overlaps {lane[j - 1].Id}");
            }
            if (checkStarvation) // only in the free-flow phase: waits that began under a general stop are the officer's doing
                foreach (var v in r.Sim.Vehicles.Where(v => v.WaitingSince >= 0))
                    Assert.That(r.Sim.Time - v.WaitingSince, Is.LessThan(35.0), $"{v.Id} starves under priority to the right ({v.WhyWaiting})");
            foreach (var v in r.Sim.Vehicles.Where(v => v.Phase == VehiclePhase.Cleared && v.S > r.Sim.BoxExitS(v) + 12f))
                Assert.That(v.Speed, Is.GreaterThan(1f), $"{v.Id} stopped after the junction");
        }

        [UnityTest] public IEnumerator Traffic_IsContinuous_LeavesTheScene_AndRecoversFromGeneralStop()
        {
            SceneManager.LoadScene("TrafficDemo");
            yield return null; yield return null;
            r = Object.FindFirstObjectByType<TrafficDemoRunner>();
            r.enabled = false; r.ResetDemo();

            int minMoving = int.MaxValue; checkStarvation = true;
            for (int sec = 0; sec < 180; sec++)
            {
                Run(1);
                if (sec > 2) minMoving = Mathf.Min(minMoving, r.Sim.Vehicles.Count(v => v.Phase != VehiclePhase.Cleared || v.Speed > 1f));
            }
            checkStarvation = false;
            int despawned = r.Sim.Events.Count(e => e.Kind == "despawn");
            Assert.That(minMoving, Is.GreaterThan(0), "the junction went empty");
            Assert.That(despawned, Is.GreaterThan(30), "cars must leave the scene continuously");
            foreach (Approach a in System.Enum.GetValues(typeof(Approach)))
                Assert.That(r.Sim.Events.Count(e => e.Kind == "enter" && e.VehicleId.StartsWith(a.ToString().Substring(0, 1))), Is.GreaterThan(5), $"{a} hardly ever gets through");
            Assert.That(r.Sim.Vehicles.Count, Is.LessThan(30), "cars accumulate somewhere");

            r.Synth.Right = SynthArm.Up; Run(1.2f); r.Synth.Right = SynthArm.Down; Run(40);
            Assert.AreEqual(PolicyMode.GeneralStop, r.Control.Policy.Mode);
            int entersBefore = r.Sim.Events.Count(e => e.Kind == "enter");
            r.ReturnToNormal(); Run(20);
            Assert.AreEqual(PolicyMode.Normal, r.Control.Policy.Mode);
            Assert.That(r.Sim.Events.Count(e => e.Kind == "enter") - entersBefore, Is.GreaterThan(4), "traffic must resume after the stop");
            r.CloseLogs();
        }
    }
}
