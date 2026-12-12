using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace TrafficDemo.Tests
{
    // All tests drive the synthetic body through the real recognizer -> controller -> sim pipeline.
    public class TrafficDemoTests
    {
        const float Dt = 0.02f;
        DemoPipeline P;
        readonly List<Order> accepted = new List<Order>();

        [SetUp] public void Setup() { P = new DemoPipeline(new SimConfig(), new GestureConfig()); accepted.Clear(); }

        void Run(float seconds)
        {
            for (int i = 0; i < Mathf.RoundToInt(seconds / Dt); i++)
                foreach (var (o, ok) in P.StepSynthetic(Dt)) if (ok && o.Kind != OrderKind.Expire) accepted.Add(o);
        }
        Vehicle Car(Approach a, float s) => P.Sim.Spawn(a, 0, 4.3f, s);
        bool Entered(Vehicle v) => v.Phase != VehiclePhase.Approaching;
        float StopLine => P.Sim.StopLineS;
        string Ev(string kind, string id) => P.Sim.Events.Concat(P.Control.Events).Where(e => e.Kind == kind && e.VehicleId == id).Select(e => e.Detail).FirstOrDefault();

        void HoldDirectionalNorthSouth()
        {
            P.Synth.Left = P.Synth.Right = SynthArm.Side; Run(0.6f);
            P.Synth.Left = P.Synth.Right = SynthArm.Down; Run(0.4f);
            Assert.AreEqual(PolicyMode.Directional, P.Control.Policy.Mode);
            Assert.AreEqual(Axis.NorthSouth, P.Control.Policy.StopAxis);
        }

        // ---- default priority ----
        [Test] public void Neutral_YieldsToTrafficOnTheRight()
        {
            var s = P.Sim.Spawn(Approach.South, 0, 4.3f, StopLine - 2f, 0f); var e = Car(Approach.East, 16); // same staging as the scene
            bool sawYield = false; double eIn = -1, sIn = -1;
            for (int i = 0; i < 600; i++)
            {
                Run(Dt);
                if (s.WhyWaiting.Contains("yield to East")) sawYield = true;
                if (eIn < 0 && Entered(e)) eIn = P.Sim.Time; if (sIn < 0 && Entered(s)) sIn = P.Sim.Time;
            }
            Assert.IsTrue(sawYield, "South should wait for East (on its right)");
            Assert.That(eIn, Is.GreaterThan(0)); Assert.That(sIn, Is.GreaterThan(eIn));
            Assert.AreEqual(0, accepted.Count, "no order from a neutral officer");
        }

        [Test] public void FourWayTie_DoesNotDeadlock()
        {
            var cars = new[] { Car(Approach.North, 15), Car(Approach.East, 15), Car(Approach.South, 15), Car(Approach.West, 15) };
            Run(40);
            Assert.IsTrue(cars.All(Entered), string.Join(",", cars.Select(c => c.Id + ":" + c.WhyWaiting)));
        }

        // ---- regression: cars must not stop after the junction ----
        [Test] public void ClearedCar_KeepsDrivingDownTheExitRoad_AndDespawns()
        {
            var c = Car(Approach.North, 20);
            Run(9);
            Assert.AreEqual(VehiclePhase.Cleared, c.Phase, "car should have crossed");
            float s0 = c.S; Run(1);
            Assert.That(c.S - s0, Is.GreaterThan(0.9f * P.Sim.Cfg.cruiseSpeed * 0.9f), "cleared car must keep moving");
            Assert.That(c.Speed, Is.GreaterThan(0.9f * P.Sim.Cfg.cruiseSpeed));
            Run(15);
            Assert.IsNull(P.Sim.Find(c.Id), "car must be removed once out of view");
            Assert.IsNotNull(Ev("despawn", c.Id));
        }

        [Test] public void ClearedCars_NeverStopOrOverlap_AfterTheJunction_UnderAnyOrder()
        {
            for (int k = 0; k < 4; k++) { Car((Approach)k, 10); Car((Approach)k, 2); }
            Run(6);
            P.Synth.Right = SynthArm.Up; Run(1.2f); P.Synth.Right = SynthArm.Down; // general stop mid-flow
            for (int i = 0; i < 1500; i++)
            {
                Run(Dt);
                foreach (var v in P.Sim.Vehicles.Where(v => v.Phase == VehiclePhase.Cleared && v.S > P.Sim.BoxExitS(v) + 12f))
                    Assert.That(v.Speed, Is.GreaterThan(1f), $"{v.Id} stopped on the exit road at s={v.S:0.0}");
                foreach (var g in P.Sim.Vehicles.GroupBy(v => v.From))
                {
                    var lane = g.OrderByDescending(v => v.S).ToList();
                    for (int j = 1; j < lane.Count; j++) Assert.That(lane[j - 1].S - lane[j - 1].Length - lane[j].S, Is.GreaterThan(0f), $"{lane[j].Id} overlaps {lane[j - 1].Id}");
                }
            }
        }

        // ---- pedestrian crossings ----
        [Test] public void StoppedCar_WaitsBeforeTheZebraCrossing()
        {
            var c = Car(Approach.North, 5);
            P.Synth.Right = SynthArm.Up; Run(1.2f); P.Synth.Right = SynthArm.Down; Run(10);
            Assert.IsTrue(c.Waiting, c.WhyWaiting);
            Assert.That(c.S, Is.LessThanOrEqualTo(P.Sim.CrosswalkStartS - P.Sim.Cfg.stopLineGap + 0.05f), "front bumper must stop before the crossing");
            Assert.That(P.Sim.Cfg.crosswalkWidth, Is.GreaterThan(0f));
        }

        [Test] public void CarAlreadyOnTheCrossing_FinishesCrossing_WhenStopIsGiven()
        {
            var c = P.Sim.Spawn(Approach.North, 0, 4.3f, P.Sim.CrosswalkStartS + 0.5f, 3f);
            var behind = Car(Approach.North, 5);
            P.Synth.Right = SynthArm.Up; Run(1.2f); P.Synth.Right = SynthArm.Down; Run(6);
            Assert.AreEqual(VehiclePhase.Cleared, c.Phase, "car on the zebra must not stop on it");
            Assert.IsTrue(behind.Waiting && behind.S <= P.Sim.StopLineS + 0.05f, behind.WhyWaiting);
        }

        [Test] public void CarPastTheLine_HeldByCrossTraffic_WaitsAtBoxEdge_NotOnZebraBack()
        {
            var w = P.Sim.Spawn(Approach.West, 0, 4.3f, P.Sim.BoxEntryS + 1f, 8f); // already in the box
            var n = P.Sim.Spawn(Approach.North, 0, 4.3f, P.Sim.StopLineS + 0.5f, 2f);
            Run(0.1f);
            Assert.That(n.S, Is.GreaterThan(P.Sim.StopLineS), "never pushed back behind the line");
            Run(8);
            Assert.AreEqual(VehiclePhase.Cleared, n.Phase);
        }

        [Test] public void SteadyStreamOnTheRight_DoesNotStarveARoad_AndNoConflict()
        {
            var south = P.Sim.Spawn(Approach.South, 0, 4.3f, StopLine, 0f); // waiting at its line
            double nextEast = 0;
            for (int i = 0; i < Mathf.RoundToInt(40f / Dt); i++)
            {
                // an East car every 3.5 s: under strict priority to the right South would never go
                if (P.Sim.Time >= nextEast) { P.Sim.Spawn(Approach.East, 0, 4.3f, 0f); nextEast += 3.5; }
                P.StepSynthetic(Dt);
                var inBox = P.Sim.Vehicles.Where(v => v.Phase == VehiclePhase.Entered).ToList();
                Assert.That(inBox.Select(v => v.From).Distinct().Count(), Is.LessThanOrEqualTo(1), "crossing cars inside the box together");
                if (Entered(south)) break;
            }
            Assert.IsTrue(Entered(south), "South starved by the stream on its right");
            Assert.That(P.Sim.Time, Is.LessThan(P.Sim.Cfg.maxYieldWait + 8f), string.Join(" ", P.Sim.Events.Where(e => e.Kind == "enter" || e.Kind == "brake").Select(e => $"{e.Time:0.0}:{e.Kind}:{e.VehicleId}:{e.Detail.Split(';')[0]}")));
            Assert.IsTrue(P.Sim.Events.Any(e => e.Kind == "enter" && e.VehicleId.StartsWith("E")), "East still had priority before the wait limit");
        }

        // ---- general stop ----
        [Test] public void RaisedArm_StopsApproaching_InsideClears_TooCloseClears()
        {
            var far = Car(Approach.North, 0);                 // 40 m out: stops
            var close = Car(Approach.East, StopLine - 4f);   // 4 m before the line at 8 m/s: cannot stop
            var inside = Car(Approach.West, P.Sim.BoxEntryS + 1f);
            Run(0.1f); Assert.AreEqual(VehiclePhase.Entered, inside.Phase);
            P.Synth.Right = SynthArm.Up; Run(8);
            Assert.AreEqual(PolicyMode.GeneralStop, P.Control.Policy.Mode);
            Assert.IsFalse(Entered(far)); Assert.That(far.S, Is.EqualTo(StopLine).Within(0.2f)); Assert.IsTrue(far.Waiting);
            Assert.IsTrue(close.NoReturn); Assert.IsTrue(Entered(close));
            Assert.AreNotEqual(VehiclePhase.Approaching, inside.Phase);
        }

        [Test] public void DriverReactsAfterReactionDelay()
        {
            var car = Car(Approach.North, P.Sim.StopLineS - 19f); // close enough that braking starts as soon as the driver reacts
            P.Synth.Right = SynthArm.Up; Run(6);
            var stop = P.Control.Events.First(e => e.Kind == "policy");
            var brake = P.Sim.Events.First(e => e.Kind == "brake" && e.VehicleId == car.Id);
            double delay = brake.Time - stop.Time;
            Assert.That(delay, Is.InRange(P.Sim.Cfg.reactionDelay - 0.001, P.Sim.Cfg.reactionDelay + 0.05), brake.Detail);
        }

        // ---- directional ----
        [TestCase("both")] [TestCase("left")] [TestCase("right")]
        public void HorizontalArms_FacingNorth_HoldNorthSouth_ReleaseEastWest(string arms)
        {
            var n = Car(Approach.North, 15); var s = Car(Approach.South, 15); var e = Car(Approach.East, 15); var w = Car(Approach.West, 15);
            if (arms != "right") P.Synth.Left = SynthArm.Side;
            if (arms != "left") P.Synth.Right = SynthArm.Side;
            Run(10);
            Assert.AreEqual(PolicyMode.Directional, P.Control.Policy.Mode);
            Assert.AreEqual(Axis.NorthSouth, P.Control.Policy.StopAxis);
            Assert.IsFalse(Entered(n)); Assert.IsFalse(Entered(s));
            Assert.IsTrue(Entered(e)); Assert.IsTrue(Entered(w));
        }

        [Test] public void PermissiveApproachStillYieldsToOccupiedJunction()
        {
            var inside = Car(Approach.North, P.Sim.BoxEntryS + 0.5f); inside.Speed = 1f; // slow car already in the box
            var e = Car(Approach.East, StopLine - 8f);
            P.Synth.Left = P.Synth.Right = SynthArm.Side; Run(1.0f);
            Assert.AreEqual(PolicyMode.Directional, P.Control.Policy.Mode);
            bool waitedForBox = false;
            for (int i = 0; i < 500 && !Entered(e); i++) { Run(Dt); if (e.WhyWaiting.Contains("conflicting")) waitedForBox = true; }
            Assert.IsTrue(waitedForBox);
            Assert.AreNotEqual(VehiclePhase.Entered, inside.Phase, "east entered while north still occupied the box");
        }

        [Test] public void LoweringArms_KeepsPolicy()
        {
            HoldDirectionalNorthSouth();
            int v = P.Control.Policy.Version;
            Run(5);
            var late = Car(Approach.North, 10); Run(8);
            Assert.AreEqual(v, P.Control.Policy.Version);
            Assert.IsFalse(Entered(late)); Assert.IsTrue(late.Waiting);
        }

        [Test] public void HeadTurn_KeepsPolicy_BodyQuarterTurn_SwapsAxis()
        {
            HoldDirectionalNorthSouth();
            int v = P.Control.Policy.Version;
            P.Synth.HeadYawOffset = 70; Run(3);
            Assert.AreEqual(v, P.Control.Policy.Version, "head-only turn changed the lane policy");
            Assert.AreEqual(Axis.NorthSouth, P.Recognizer.BodyAxis);
            P.Synth.HeadYawOffset = -80; Run(2);
            Assert.AreEqual(v, P.Control.Policy.Version);

            var n = Car(Approach.North, 15); var e = Car(Approach.East, 15);
            P.Synth.HeadYawOffset = 0; P.Synth.BodyYaw = 90; Run(10); // face east, arms down
            Assert.AreEqual(Axis.EastWest, P.Recognizer.BodyAxis);
            Assert.AreEqual(TorsoSource.HandsBaseline, P.Recognizer.TorsoSrc);
            Assert.AreEqual(PolicyMode.Directional, P.Control.Policy.Mode);
            Assert.AreEqual(Axis.EastWest, P.Control.Policy.StopAxis);
            Assert.IsTrue(Entered(n)); Assert.IsFalse(Entered(e));
        }

        [Test] public void BodyTurn_CommittedCarFinishes()
        {
            HoldDirectionalNorthSouth();
            var e = Car(Approach.East, StopLine - 6f); // moving at cruise, inside stopping distance
            P.Synth.BodyYaw = 90; Run(8);
            Assert.AreEqual(Axis.EastWest, P.Control.Policy.StopAxis);
            Assert.IsTrue(e.NoReturn); Assert.IsTrue(Entered(e));
        }

        [Test] public void BodyTurn_WithoutDirectionalOrder_DoesNothing()
        {
            P.Synth.BodyYaw = 90; Run(3);
            Assert.AreEqual(PolicyMode.Normal, P.Control.Policy.Mode);
            Assert.AreEqual(0, accepted.Count);
        }

        [Test] public void GeneralStop_OverridesDirectional()
        {
            var e = Car(Approach.East, 0);
            HoldDirectionalNorthSouth();
            P.Synth.Right = SynthArm.Up; Run(8);
            Assert.AreEqual(PolicyMode.GeneralStop, P.Control.Policy.Mode);
            Assert.IsFalse(Entered(e)); Assert.IsTrue(e.Waiting);
        }

        // ---- point and beckon ----
        (Vehicle lead, Vehicle follower, Vehicle other) HeldQueue()
        {
            var lead = Car(Approach.North, 20); var follower = Car(Approach.North, 12); var other = Car(Approach.South, 20);
            HoldDirectionalNorthSouth(); Run(8);
            Assert.IsTrue(lead.Waiting && other.Waiting);
            return (lead, follower, other);
        }

        [Test] public void PointThenBeckon_ReleasesExactlyThatCar()
        {
            var (lead, follower, other) = HeldQueue();
            P.PointAt(lead); Run(1);
            Assert.AreEqual(lead.Id, P.Control.SelectedId, P.Recognizer.PointCandidate + " " + P.Control.LastRejection);
            Assert.IsFalse(Entered(lead), "pointing alone must not release");
            P.Beckon(); Run(1.2f);
            Assert.IsNotNull(Ev("release", lead.Id), P.Control.LastRejection);
            P.Synth.Neutral(); Run(8);
            Assert.IsTrue(Entered(lead));
            Assert.IsFalse(Entered(follower)); Assert.IsFalse(Entered(other));
            Assert.IsNull(P.Control.SelectedId, "selection is one-shot");
            Assert.AreEqual(PolicyMode.Directional, P.Control.Policy.Mode);
        }

        [Test] public void Beckon_WithoutTarget_ReleasesNothing()
        {
            var (lead, follower, other) = HeldQueue();
            P.Synth.PointTarget = P.Sim.CenterPosition(lead); P.Beckon(); Run(1.5f); P.Synth.Neutral(); Run(6);
            Assert.IsFalse(Entered(lead) || Entered(follower) || Entered(other));
            Assert.IsNull(P.Control.Policy.ReleasedVehicle);
        }

        [Test] public void FingerLoss_ExpiresSelection_KeepsPolicy_NoOrder()
        {
            var (lead, _, _) = HeldQueue();
            int v = P.Control.Policy.Version;
            P.PointAt(lead); Run(1); Assert.AreEqual(lead.Id, P.Control.SelectedId);
            P.Synth.FingersLost = true; Run(1);
            Assert.IsNull(P.Control.SelectedId);
            Assert.AreEqual(v, P.Control.Policy.Version);
            Assert.IsTrue(Ev("selection_expired", lead.Id).Contains("finger"));
            P.Synth.FingersLost = false; P.Beckon(); Run(1.5f); P.Synth.Neutral(); Run(5);
            Assert.IsFalse(Entered(lead));
        }

        [Test] public void Selection_TimesOut()
        {
            var (lead, _, _) = HeldQueue();
            P.PointAt(lead); Run(1); Assert.AreEqual(lead.Id, P.Control.SelectedId);
            Run(P.Sim.Cfg.selectionTimeout + 0.5f); // keep the hand in view: lowering it out of view expires the selection earlier
            Assert.IsNull(P.Control.SelectedId);
            Assert.AreEqual("timeout", Ev("selection_expired", lead.Id));
        }

        [Test] public void GeneralStop_SupersedesPendingRelease()
        {
            var (lead, _, _) = HeldQueue();
            P.PointAt(lead); Run(1); P.Beckon(); Run(0.9f);
            Assert.IsNotNull(Ev("release", lead.Id));
            P.Synth.Right = SynthArm.Up; Run(0.5f);  // stop accepted before the driver reacted to the release
            Run(6);
            Assert.AreEqual(PolicyMode.GeneralStop, P.Control.Policy.Mode);
            Assert.IsNull(P.Control.Policy.ReleasedVehicle);
            Assert.IsFalse(Entered(lead));
        }

        [Test] public void AmbiguousOrVanishedTarget_IsNotSelected()
        {
            var (lead, _, _) = HeldQueue();
            Assert.AreEqual(0, P.Sim.HitTest(Vector3.up, Vector3.up).Count);
            var along = P.Sim.HitTest(new Vector3(-1.75f, 1, -60), Vector3.forward, 2.5f, 200); // through the lane: nearest car occludes the rest
            Assert.AreEqual(1, along.Count);
            var graze = P.Sim.HitTest(new Vector3(-1.75f + 1.2f, 1, -60), Vector3.forward, 2.5f, 200); // beside the bodies: lead + follower both in the cone
            Assert.That(graze.Count, Is.GreaterThanOrEqualTo(2), "a ray passing between cars stays ambiguous");
            Assert.IsFalse(P.Control.Apply(Order.Of(OrderKind.Select, "test", id: "N99"), P.Sim.Time, P.Sim));
            Assert.IsNull(P.Control.SelectedId);
        }

        // ---- false activations / tracking loss ----
        [Test] public void NeutralMotion_ProducesNoOrders()
        {
            Car(Approach.North, 0);
            foreach (var a in new[] { SynthArm.Scratch, SynthArm.Down, SynthArm.Reach, SynthArm.Down, SynthArm.Scratch })
            { P.Synth.Right = a; P.Synth.Left = a == SynthArm.Reach ? SynthArm.Reach : SynthArm.Down; Run(1.0f); }
            P.Synth.HeadYawOffset = 60; Run(1); P.Synth.HeadYawOffset = -60; Run(1); P.Synth.HeadYawOffset = 0; Run(1);
            Assert.AreEqual(0, accepted.Count, string.Join(",", accepted));
            Assert.AreEqual(PolicyMode.Normal, P.Control.Policy.Mode);
        }

        [Test] public void PointingAtSideCar_IsNotALateralStop()
        {
            var e = Car(Approach.East, 20);
            P.PointAt(e); Run(2);
            Assert.IsFalse(accepted.Any(o => o.Kind == OrderKind.Directional), string.Join(",", accepted));
        }

        [Test] public void TrackerLoss_NoOrder_PolicyPersists()
        {
            HoldDirectionalNorthSouth();
            int v = P.Control.Policy.Version;
            P.Synth.TrackersLost = true; P.Synth.Right = SynthArm.Up; Run(3);
            Assert.IsFalse(P.Recognizer.LeftTrackerValid || P.Recognizer.RightTrackerValid);
            Assert.AreEqual(v, P.Control.Policy.Version);
            Assert.AreEqual(TorsoSource.Held, P.Recognizer.TorsoSrc);
        }

        [Test] public void FrozenTrackerTransform_CountsAsLost()
        {
            var g = new GestureRecognizer(); g.ResetState(0);
            var frame = P.Synth.Frame(0);
            frame.LeftTracker.Age = 0.6f; // runtime stopped updating: pose left at its old position
            g.Update(frame, null, null, null);
            Assert.IsFalse(g.LeftTrackerValid, "a pose not updated for 0.6 s must be treated as lost tracking");
            Assert.IsTrue(g.RightTrackerValid);
        }

        [Test] public void StationaryUpdatingTracker_StaysValid()
        {
            var g = new GestureRecognizer(); g.ResetState(0);
            var frame = P.Synth.Frame(0); // identical positions every frame, runtime still updating (Age 0)
            for (int i = 0; i < 100; i++) { frame.Time = i * Dt; g.Update(frame, null, null, null); }
            Assert.IsTrue(g.LeftTrackerValid && g.RightTrackerValid && g.HeadValid, "a still hand is a valid hand");
        }

        [Test] public void BareHandPointing_WorksWithTrackersOff_AndKeepsPolicy()
        {
            var (lead, _, _) = HeldQueue();
            int v = P.Control.Policy.Version;
            P.Synth.TrackersLost = true; Run(0.5f);
            P.PointAt(lead); Run(1);
            Assert.IsFalse(P.Recognizer.LeftTrackerValid || P.Recognizer.RightTrackerValid);
            Assert.IsTrue(P.Recognizer.RightJointsValid);
            Assert.AreEqual(lead.Id, P.Control.SelectedId, P.Recognizer.PointCandidate);
            Assert.AreEqual(v, P.Control.Policy.Version);
            P.Beckon(); Run(1.2f); P.Synth.Neutral(); Run(8);
            Assert.IsTrue(Entered(lead));
        }

        [Test] public void AmbiguousTarget_CancelsPendingRelease()
        {
            var (lead, _, _) = HeldQueue();
            P.PointAt(lead); Run(1); P.Beckon(); Run(0.9f);
            Assert.IsNotNull(P.Control.Policy.ReleasedVehicle);
            var o = new Order { Kind = OrderKind.Expire, Source = "test", Detail = "ambiguous hit" };
            Assert.IsTrue(P.Control.Apply(o, P.Sim.Time, P.Sim));
            Assert.IsNull(P.Control.Policy.ReleasedVehicle);
            Assert.AreEqual(PolicyMode.Directional, P.Control.Policy.Mode);
            P.Synth.Neutral(); Run(6);
            Assert.IsFalse(Entered(lead));
        }

        [Test] public void CrossedHands_HoldLastHeading()
        {
            Run(1); Assert.AreEqual(TorsoSource.HandsBaseline, P.Recognizer.TorsoSrc);
            var g = P.Recognizer;
            for (int i = 0; i < 50; i++)
            {
                var f = P.Synth.Frame(P.Sim.Time + Dt);
                (f.LeftTracker, f.RightTracker) = (f.RightTracker, f.LeftTracker); // roles swapped / hands crossed
                P.Step(Dt, f);
            }
            Assert.AreEqual(TorsoSource.Held, g.TorsoSrc);
            Assert.That(Mathf.Abs(Mathf.DeltaAngle(g.BodyYaw, 0)), Is.LessThan(10f));
            Assert.AreEqual(Axis.NorthSouth, g.BodyAxis);
        }

        [Test] public void SessionLog_WritesHeaderAndRows()
        {
            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "TrafficDemoLogTest");
            using (var log = new SessionLog(dir, "EDITOR_REHEARSAL", "test"))
            {
                log.Row(1.5, "order_accepted", P.Recognizer, P.Control, "GeneralStop", "", "a,b");
                log.Flush();
                string[] lines;
                using (var fs = new System.IO.FileStream(log.Path, System.IO.FileMode.Open, System.IO.FileAccess.Read, System.IO.FileShare.ReadWrite))
                using (var rd = new System.IO.StreamReader(fs)) lines = rd.ReadToEnd().Split(new[] { "\r\n", "\n" }, System.StringSplitOptions.RemoveEmptyEntries);
                Assert.AreEqual(SessionLog.Header, lines[0]);
                Assert.That(lines[1], Does.Contain("EDITOR_REHEARSAL").And.Contain("\"a,b\""));
                Assert.That(log.Path, Does.Contain("EDITOR_REHEARSAL_"));
            }
        }
    }
}
