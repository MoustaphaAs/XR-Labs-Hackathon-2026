using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using RI = RoadIncidents;

namespace TrafficDemo.Tests
{
    // Update 3: general stop robustness, exact distraction schedule, per-finger poses, body rotation, point-and-release,
    // officer inaction, emergency countdown colours, vehicle looks and the arms-only first-person body. Synthetic data only.
    public class Update3Tests
    {
        static SimConfig Game() { var c = SimConfig.City(); c.turnShare = 0.45f; c.releaseTrustsOfficer = true; return c; }
        static void Step(DemoPipeline p, float s, List<Order> acc = null)
        {
            for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++)
                foreach (var (o, ok) in p.Step(0.02f, p.Synth.Frame(p.Sim.Time + 0.02), true)) if (ok) acc?.Add(o);
        }
        static DemoPipeline Calibrated(SimConfig c = null) { var p = new DemoPipeline(c ?? Game(), new GestureConfig()); p.Recognizer.Cal.calibrated = true; p.Recognizer.ResetState(0); return p; }

        // ---------------- 2. general stop ----------------
        [Test] public void GeneralStop_FromTheTrackerAlone_NoFingers_HeadSideways_OtherArmDown_AfterASelection()
        {
            var p = Calibrated(); var acc = new List<Order>();
            p.Control.Apply(Order.Of(OrderKind.GeneralStop, "setup"), 0, p.Sim);
            var car = p.Sim.Spawn(Approach.North, VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5), -1, p.Sim.StopLineS, 0f);
            Step(p, 0.5f); p.PointAt(car); Step(p, 1.0f); Assert.AreEqual(car.Id, p.Control.SelectedId);
            p.Control.Apply(Order.Of(OrderKind.Normal, "reset"), p.Sim.Time, p.Sim);
            p.Synth.Neutral(); p.Synth.FingersLost = true; p.Synth.HeadYawOffset = 70f; Step(p, 0.5f);
            p.Synth.Right = SynthArm.Up; Step(p, 1.0f, acc);
            Assert.IsTrue(acc.Any(o => o.Kind == OrderKind.GeneralStop), "raised arm recognized with no finger tracking, head turned, other arm down");
            p.Synth.Right = SynthArm.Down; Step(p, 1.0f);
            Assert.AreEqual(PolicyMode.GeneralStop, p.Control.Policy.Mode, "stays after the arm is lowered");
        }

        [Test] public void GeneralStop_BentArmAboveTheHead_IsRecognized_HeadScratchIsNot()
        {
            var g = new GestureRecognizer(); g.Cal.calibrated = true; g.ResetState(0);
            BodyFrame F(double t, Vector3 right) => new BodyFrame { Time = t, Head = TrackedPose.At(new Vector3(0, 1.7f, 0), Quaternion.identity),
                LeftTracker = TrackedPose.At(new Vector3(-0.25f, 0.9f, 0f), Quaternion.identity), RightTracker = TrackedPose.At(right - g.Cal.rightTrackerToHand, Quaternion.identity) };
            var orders = new List<Order>();
            for (int i = 0; i < 60; i++) orders.AddRange(g.Update(F(i * 0.02, new Vector3(0.22f, 1.93f, 0.05f)), null, null, null)); // elbow bent, hand 23 cm above the head
            Assert.IsTrue(orders.Any(o => o.Kind == OrderKind.GeneralStop));
            g.ResetState(0); orders.Clear();
            for (int i = 0; i < 60; i++) orders.AddRange(g.Update(F(i * 0.02, new Vector3(0.08f, 1.76f, 0.02f)), null, null, null)); // scratching the head
            Assert.IsFalse(orders.Any(o => o.Kind == OrderKind.GeneralStop));
        }

        [Test] public void GeneralStop_StopsEveryClassAndApproach_AlertsDistracted_NewSpawnsStop_CommittedClear()
        {
            var p = new DemoPipeline(Game(), new GestureConfig()); var sim = p.Sim;
            var kinds = new[] { RI.VehicleClass.Hatchback, RI.VehicleClass.Van, RI.VehicleClass.BoxTruck, RI.VehicleClass.Ambulance };
            var list = new List<Vehicle>();
            for (int a = 0; a < 4; a++) list.Add(sim.Spawn((Approach)a, VehicleProfile.FromClass(kinds[a], 0.5), -1, 20f, -1f, a == 0));
            var committed = sim.Spawn(Approach.South, VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5), -1, sim.StopLineS - 1f, 9f);
            Assert.IsTrue(list[0].Distracted);
            p.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), sim.Time, sim);
            Assert.IsFalse(list[0].Distracted, "a fresh general stop alerts the distracted driver");
            for (int i = 0; i < 300; i++) p.Step(0.02f, p.Synth.Frame(sim.Time + 0.02), false);
            var late = sim.Spawn(Approach.West, VehicleProfile.FromClass(RI.VehicleClass.SUV, 0.5), 2, 0f);
            for (int i = 0; i < 1200; i++) p.Step(0.02f, p.Synth.Frame(sim.Time + 0.02), false);
            foreach (var v in list.Append(late)) { Assert.AreEqual(VehiclePhase.Approaching, v.Phase, v.Id); Assert.IsTrue(v.Waiting, v.Id + " " + v.WhyWaiting); Assert.LessOrEqual(v.S, sim.StopLineS + 0.05f, v.Id + " stops before the crossing"); }
            Assert.AreNotEqual(VehiclePhase.Approaching, committed.Phase, "a car that cannot stop finishes crossing");
            Assert.AreEqual(0, sim.CollisionLog.Count);
        }

        // ---------------- 3. distraction schedule ----------------
        [Test] public void Distraction_ExactlyOnePerGroupOfTen_AlwaysTheLeader_Over1000Spawns()
        {
            var sim = new DemoPipeline(Game(), new GestureConfig()).Sim; var rules = new GameRules();
            var s = new SpawnScheduler(21, rules, GameMode.Timed, Difficulty.Medium);
            var flags = new List<bool>(); int notLeader = 0;
            for (int i = 0; i < 400000 && flags.Count < 1000; i++)
            {
                var v = s.Tick(sim, sim.Time, r => (0, 4.25f));
                if (v != null && !v.Emergency) { flags.Add(v.Distracted); if (v.Distracted && sim.LeadOf(v.From) != v) notLeader++; }
                sim.Step(0.05f);
                foreach (var x in sim.Vehicles) if (x.Distracted && x.Phase == VehiclePhase.Approaching && sim.LeadOf(x.From) != x) notLeader++;
            }
            Assert.GreaterOrEqual(flags.Count, 1000, "1000 ordinary spawns");
            for (int g = 0; g + 10 <= flags.Count; g += 10) Assert.AreEqual(1, flags.Skip(g).Take(10).Count(b => b), $"group {g / 10}: exactly one distracted driver");
            var slots = Enumerable.Range(0, flags.Count / 10).Select(g => flags.Skip(g * 10).Take(10).ToList().IndexOf(true)).Distinct().Count();
            Assert.Greater(slots, 5, "its position within the group is random");
            Assert.AreEqual(0, notLeader, "a distracted driver is never behind another vehicle");
            Assert.AreEqual(s.OrdinarySpawned / 10, s.DistractedSpawned, 1);
        }

        [Test] public void Distraction_EasyStaysCompliant()
        {
            var sim = new DemoPipeline(Game(), new GestureConfig()).Sim; var s = new SpawnScheduler(3, new GameRules(), GameMode.Timed, Difficulty.Easy);
            for (int i = 0; i < 20000; i++) { var v = s.Tick(sim, sim.Time, r => (0, 4.25f)); Assert.IsFalse(v != null && v.Distracted); sim.Step(0.05f); }
            Assert.IsFalse(s.DistractionEnabled);
        }

        // ---------------- 9. per-finger classification ----------------
        static HandJoints Hand(float[] deg, bool left = false) { var h = HandPoseMath.BuildHand(new Vector3(0.2f, 1.2f, 0.4f), Vector3.forward, Vector3.down, left, deg); h.Age = 0; return h; }
        static float[] Deg(float thumb, float i, float m, float r, float l)
        { float[] F(float s) => new[] { s * 0.35f, s * 0.4f, s * 0.25f }; var d = new List<float> { thumb * 0.2f, thumb * 0.4f, thumb * 0.4f }; foreach (var x in new[] { i, m, r, l }) d.AddRange(F(x)); return d.ToArray(); }
        static string Run(HandPoseClassifier c, HandJoints h, int frames = 4) { var cfg = new GestureConfig(); string p = ""; for (int k = 0; k < frames; k++) p = c.Update(h, cfg); return p; }

        [Test] public void Fingers_OnePointVsTwo_Open_Fist_AmbiguousRejected_ThumbIgnored()
        {
            foreach (bool left in new[] { true, false })
            {
                Assert.AreEqual("point", Run(new HandPoseClassifier(left), Hand(Deg(90, 0, 250, 250, 250), left)), "index only");
                Assert.AreEqual("point", Run(new HandPoseClassifier(left), Hand(Deg(0, 0, 250, 250, 250), left)), "thumb out does not make it two fingers");
                Assert.AreEqual("two", Run(new HandPoseClassifier(left), Hand(Deg(90, 0, 10, 250, 250), left)), "index + middle");
                Assert.AreEqual("open", Run(new HandPoseClassifier(left), Hand(Deg(0, 0, 0, 0, 0), left)));
                Assert.AreEqual("fist", Run(new HandPoseClassifier(left), Hand(Deg(120, 250, 250, 250, 250), left)));
                Assert.AreEqual("other", Run(new HandPoseClassifier(left), Hand(Deg(90, 0, 85, 250, 250), left)), "half-curled middle: ambiguous, not a point");
            }
        }

        [Test] public void Fingers_Hysteresis_Confirmation_AndMissingJointsNeverAPose()
        {
            var c = new HandPoseClassifier(false); var cfg = new GestureConfig();
            Assert.AreEqual("lost", c.Update(Hand(Deg(90, 0, 250, 250, 250)), cfg), "one frame is not enough");
            Run(c, Hand(Deg(90, 0, 250, 250, 250)));
            Assert.AreEqual("point", Run(c, Hand(Deg(90, 60, 250, 250, 250))), "index drifting to 60 deg stays extended (hysteresis)");
            Assert.AreEqual(FingerState.Extended, c.State[1]);
            var fresh = new HandPoseClassifier(false); Run(fresh, Hand(Deg(90, 60, 250, 250, 250)));
            Assert.AreEqual(FingerState.Partial, fresh.State[1], "the same 60 deg from scratch is not extended");
            Assert.AreEqual("lost", c.Update(default, cfg), "no joints: lost, never a pose");
            var gap = Hand(Deg(90, 0, 250, 250, 250)); gap.ValidMask &= ~(1 << HandJoint.MiddleDistal); gap.ValidCount--;
            Run(c, gap); Assert.IsFalse(c.UsingAngles, "25 joints: no angle measurement");
            Assert.Greater(Run(new HandPoseClassifier(false), Hand(Deg(90, 0, 250, 250, 250))).Length, 0);
            var conf = new HandPoseClassifier(false); Run(conf, Hand(Deg(90, 0, 250, 250, 250))); Assert.Greater(conf.PoseConfidence, 0.5f);
        }

        // ---------------- 8. rotation ----------------
        [Test] public void Rotation_FullTurn_ArmsStayOnTheirSides_HeadLookChangesNothing_CrossedWristsRejected()
        {
            var go = LiveTrackingTests.Rig();
            try
            {
                var av = go.AddComponent<OfficerAvatar>(); av.autoScale = false; av.Bind();
                var p = Calibrated(new SimConfig()); var acc = new List<Order>();
                void Frame()
                {
                    foreach (var (o, ok) in p.Step(0.02f, p.Synth.Frame(p.Sim.Time + 0.02), true)) if (ok) acc.Add(o);
                    av.Apply(OfficerAvatar.PoseFrom(p.Synth.Frame(p.Sim.Time), p.Recognizer), 0.02f);
                }
                void CheckSides(string at)
                {
                    float body = p.Synth.BodyYaw;
                    Assert.Less(Mathf.Abs(Mathf.DeltaAngle(body, p.Recognizer.BodyYaw)), 15f, at + ": torso follows the body");
                    Vector3 right = Quaternion.Euler(0, body, 0) * Vector3.right, root = go.transform.position;
                    Assert.Less(Vector3.Dot(av.HandBone(true).position - root, right), -0.05f, at + ": left hand on the left");
                    Assert.Greater(Vector3.Dot(av.HandBone(false).position - root, right), 0.05f, at + ": right hand on the right");
                }
                for (int i = 0; i < 25; i++) Frame();
                foreach (float target in new[] { 45f, 90f, 180f, 270f, 360f })
                {
                    while (p.Synth.BodyYaw < target - 0.01f) { p.Synth.BodyYaw = Mathf.Min(target, p.Synth.BodyYaw + 90f * 0.02f); Frame(); } // 90 deg/s
                    for (int i = 0; i < 25; i++) Frame();
                    CheckSides($"turned {target}");
                }
                p.Synth.BodyYaw = 0f; for (int i = 0; i < 10; i++) Frame(); CheckSides("back at 0 (360)");
                p.Synth.HeadYawOffset = 65f; for (int i = 0; i < 50; i++) Frame(); CheckSides("looking sideways");
                p.Synth.HeadYawOffset = 0f;
                // crossed wrists: tracker identities swap places instantly, the head still faces forward
                float before = p.Recognizer.BodyYaw; var cross = p.Synth.Frame(p.Sim.Time + 0.02); var l = cross.LeftTracker; cross.LeftTracker = cross.RightTracker; cross.RightTracker = l;
                for (int i = 0; i < 20; i++) { cross.Time = p.Sim.Time + 0.02 * (i + 1); p.Recognizer.Update(cross, null, null, null); }
                Assert.Less(Mathf.Abs(Mathf.DeltaAngle(before, p.Recognizer.BodyYaw)), 2f, "crossed wrists never flip the torso");
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test] public void Rotation_QuarterTurnWhileTurning_AxisSwitchesOnlyWhenSteady()
        {
            var p = Calibrated(new SimConfig()); var acc = new List<Order>();
            p.Synth.Left = p.Synth.Right = SynthArm.Side; Step(p, 1.0f, acc); p.Synth.Neutral(); Step(p, 1.0f, acc);
            Assert.AreEqual(PolicyMode.Directional, p.Control.Policy.Mode); var axis0 = p.Control.Policy.StopAxis;
            acc.Clear();
            for (int i = 0; i < 200; i++) { p.Synth.BodyYaw += 360f / 200f; Step(p, 0.02f, acc); } // a full turn in 4 s
            Assert.AreEqual(0, acc.Count(o => o.Kind == OrderKind.BodyAxis), "no axis change while turning");
            Step(p, 1.5f, acc); Assert.AreEqual(axis0, p.Control.Policy.StopAxis);
            for (int i = 0; i < 25; i++) { p.Synth.BodyYaw = 360f + Mathf.Min(90f, i * 4f); Step(p, 0.02f, acc); }
            Step(p, 1.5f, acc);
            Assert.AreEqual(1, acc.Count(o => o.Kind == OrderKind.BodyAxis), "a real quarter turn swaps the axis once"); Assert.AreNotEqual(axis0, p.Control.Policy.StopAxis);
        }

        // ---------------- 10. point and release ----------------
        [Test] public void PointThenBeckon_ReleasesOnlyTheSelectedCar_NextCarStopsAtTheLine_NoDuplicateRelease()
        {
            var p = Calibrated(); var sim = p.Sim; var acc = new List<Order>();
            p.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), 0, sim);
            var queue = new List<Vehicle>();
            for (int i = 0; i < 5; i++) queue.Add(sim.Spawn(Approach.North, VehicleProfile.FromClass(RI.VehicleClass.Hatchback, 0.5), 0, sim.StopLineS - i * 7f, 0f));
            var other = sim.Spawn(Approach.East, VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5), -1, sim.StopLineS, 0f);
            Step(p, 0.5f);
            p.PointAt(queue[1]); Step(p, 1.0f, acc);
            Assert.AreNotEqual(queue[1].Id, p.Control.SelectedId, "a car behind the leader cannot be selected through it");
            p.Synth.Neutral(); Step(p, 0.3f);
            p.PointAt(queue[0]); Step(p, 1.0f, acc);
            Assert.AreEqual(queue[0].Id, p.Control.SelectedId);
            p.Beckon(); Step(p, 1.3f, acc); p.Synth.Neutral();
            Assert.AreEqual(1, acc.Count(o => o.Kind == OrderKind.Beckon), "one release");
            Assert.IsNull(p.Control.SelectedId, "selection cleared");
            Step(p, 10f, acc);
            Assert.AreNotEqual(VehiclePhase.Approaching, queue[0].Phase, "the selected car went");
            Assert.AreEqual(VehiclePhase.Approaching, queue[1].Phase); Assert.IsTrue(queue[1].Waiting); Assert.AreEqual(sim.StopLineS, queue[1].S, 0.3f, "the next car advanced to the line and waits");
            for (int i = 2; i < 5; i++) Assert.IsTrue(queue[i].Waiting);
            Assert.IsTrue(other.Waiting, "other roads keep their order");
            Assert.AreEqual(PolicyMode.GeneralStop, p.Control.Policy.Mode, "the global order is preserved");
            p.Beckon(); Step(p, 1.3f, acc);
            Assert.AreEqual(1, acc.Count(o => o.Kind == OrderKind.Beckon), "no second release without a new selection");
            p.Synth.Neutral(); p.PointAt(queue[1]); Step(p, 1.0f); Assert.AreEqual(queue[1].Id, p.Control.SelectedId);
            p.Control.Apply(Order.Of(OrderKind.GeneralStop, "fresh"), sim.Time, sim); Assert.IsNull(p.Control.SelectedId, "a fresh general stop overrides the selection");
        }

        // ---------------- 11. officer inaction ----------------
        static (DemoPipeline p, GameSession g) Held()
        {
            var p = new DemoPipeline(Game(), new GestureConfig()); var g = new GameSession(); g.Start(GameMode.Timed, Difficulty.Easy, p.Sim);
            p.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), 0, p.Sim);
            p.Sim.Spawn(Approach.North, VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5), -1, p.Sim.StopLineS, 0f);
            p.Sim.Spawn(Approach.East, VehicleProfile.FromClass(RI.VehicleClass.Hatchback, 0.5), 0, p.Sim.StopLineS, 0f);
            return (p, g);
        }
        static void Tick(DemoPipeline p, GameSession g, float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) { p.Step(0.02f, p.Synth.Frame(p.Sim.Time + 0.02), false); g.Tick(p.Sim, 0.02f); } }

        [Test] public void Inaction_499_Plays_500_Ends_WithOneResult()
        {
            var (p, g) = Held(); int ended = 0; g.Ended += _ => ended++;
            Tick(p, g, 0.02f); // first step: everyone settled, the timer starts
            Tick(p, g, 4.96f);
            Assert.AreEqual(GameState.Playing, g.State); Assert.AreEqual(4.98, g.InactionSeconds, 0.011); Assert.AreEqual("warn_inaction", g.WarningKey);
            Tick(p, g, 0.02f); Tick(p, g, 0.02f);
            Assert.AreEqual(GameState.Results, g.State); Assert.AreEqual("end_inaction", g.EndKey); Assert.AreEqual(1, ended); Assert.IsNotNull(g.InactionLeaderId);
        }

        [Test] public void Inaction_ValidReleaseJustBeforeTimeoutPrevents_RepeatedStopDoesNotReset_PauseAndTrackingFreeze()
        {
            var (p, g) = Held();
            Tick(p, g, 3f); double t3 = g.InactionSeconds;
            p.Control.Apply(Order.Of(OrderKind.GeneralStop, "same gesture again"), p.Sim.Time, p.Sim); Tick(p, g, 0.02f);
            Assert.Greater(g.InactionSeconds, t3, "holding / repeating the stop does not reset the timer");
            g.Pause(); for (int i = 0; i < 100; i++) g.Tick(p.Sim, 0.02f); double paused = g.InactionSeconds; g.Resume();
            Assert.AreEqual(t3 + 0.02, paused, 0.03, "pause freezes it");
            g.TrackingOk = false; Tick(p, g, 1f); Assert.AreEqual(0, g.InactionSeconds, "tracking interruption: no inaction time"); g.TrackingOk = true;
            Tick(p, g, 4.9f); Assert.AreEqual(GameState.Playing, g.State);
            p.Control.Apply(Order.Of(OrderKind.Directional, "release", Axis.NorthSouth), p.Sim.Time, p.Sim); Tick(p, g, 0.02f);
            Assert.AreEqual(0, g.InactionSeconds); Tick(p, g, 6f); Assert.AreEqual(GameState.Playing, g.State, "a release before the deadline prevents the failure");
        }

        [Test] public void Inaction_DoesNotStartWhileCarsStillBrakeOrClear_NorOutsideScoredModes_SimultaneousLossOneResult()
        {
            var p = new DemoPipeline(Game(), new GestureConfig()); var g = new GameSession(); g.Start(GameMode.Timed, Difficulty.Easy, p.Sim);
            p.Sim.Spawn(Approach.North, VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5), -1, p.Sim.StopLineS, 0f);
            var crossing = p.Sim.Spawn(Approach.East, VehicleProfile.FromClass(RI.VehicleClass.BoxTruck, 0.5), -1, p.Sim.BoxEntryS + 1f, 4f);
            p.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), 0, p.Sim);
            Tick(p, g, 0.5f); Assert.IsFalse(g.InactionRunning, "a committed truck is still in the junction");
            foreach (var m in new[] { GameMode.Tutorial, GameMode.SponsorDemo })
            {
                var (q, s) = Held(); s.Start(m, Difficulty.Easy, q.Sim); Tick(q, s, 7f); Assert.AreEqual(GameState.Playing, s.State, m + ": no inaction loss");
            }
            var (p2, g2) = Held(); int ended = 0; g2.Ended += _ => ended++;
            Tick(p2, g2, 4.98f); p2.Sim.Log("emergency_blocked", "AN1", "approach=North;seconds=5.00"); Tick(p2, g2, 0.04f);
            Assert.AreEqual(1, ended); Assert.AreEqual("end_emergency", g2.EndKey, "simultaneous conditions: one result, the event first");
        }

        // ---------------- 6. countdown colours ----------------
        // Update 5 supersedes the Update 3 scheme (green / yellow / orange / red): it now starts yellow, then orange, then red.
        [Test] public void EmergencyBadge_Colours_YellowOrangeRedFlashing()
        {
            Assert.AreEqual(EmergencyBadge.Yellow, EmergencyBadge.ColourFor(4.2, 0));
            Assert.AreEqual(EmergencyBadge.Orange, EmergencyBadge.ColourFor(2.5, 0));
            Assert.AreEqual(EmergencyBadge.Red, EmergencyBadge.ColourFor(1.2, 0));
            Assert.AreNotEqual(EmergencyBadge.ColourFor(0.5, 0.1f), EmergencyBadge.ColourFor(0.5, 0.3f), "flashing in the last second");
        }

        // ---------------- 1. vehicle looks (persistent assets) ----------------
        [Test] public void VehicleLibrary_PersistentParts_EightPaints_SeparateMaterials()
        {
            var lib = AssetDatabase.LoadAssetAtPath<VehicleLibrary>("Assets/TrafficDemo/Config/VehicleLibrary.asset");
            Assert.IsNotNull(lib, "built by XR Labs > Road Police > Build Vehicle Looks (also by Build Game Scenes)");
            Assert.AreEqual(8, lib.paints.Length); Assert.AreEqual(8, lib.paints.Select(m => m.color).Distinct().Count(), "eight distinct finishes");
            foreach (var m in lib.paints.Concat(new[] { lib.glass, lib.tyre, lib.rim, lib.headlight, lib.taillight, lib.grille, lib.trim }))
            { Assert.IsTrue(AssetDatabase.Contains(m), m.name + " saved as an asset"); Assert.AreEqual("Standard", m.shader.name); }
            Assert.AreEqual(3000, lib.glass.renderQueue, "transparent glass");
            foreach (int model in new[] { 0, 1, 2 })
            {
                var parts = lib.entries.Where(e => e.model == model).SelectMany(e => e.parts).Distinct().ToList();
                Assert.That(parts, Is.SupersetOf(new[] { VehiclePart.Paint, VehiclePart.Glass, VehiclePart.Tyre, VehiclePart.Rim, VehiclePart.Headlight, VehiclePart.Taillight }), "model " + model);
                foreach (var e in lib.entries.Where(e => e.model == model)) { Assert.IsTrue(AssetDatabase.Contains(e.mesh)); Assert.AreEqual(e.parts.Length, e.mesh.subMeshCount); }
            }
            var golf = lib.entries.First(e => e.model == 0 && e.mesh.subMeshCount > 4);
            Assert.That(golf.parts, Is.SupersetOf(new[] { VehiclePart.Grille, VehiclePart.Trim }), "the single Golf body mesh is split by geometry");
        }

        // ---------------- 7. arms-only first-person body ----------------
        [Test] public void FirstPerson_ArmsOnly_KeepsArmsHandsFingersSleeves_HidesTheRest()
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/TrafficDemo/Models/Officer/Male_13.fbx");
            Assert.IsNotNull(asset);
            var go = UnityEngine.Object.Instantiate(asset);
            try
            {
                int full = go.GetComponentsInChildren<SkinnedMeshRenderer>().Sum(r => r.sharedMesh.triangles.Length / 3);
                int kept = OfficerAvatar.FilterArmsOnly(go);
                Assert.Greater(kept, 500, "arms, hands and fingers remain"); Assert.Less(kept, full / 3, "torso, legs, feet and head are gone");
                foreach (var r in go.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (!r.enabled) continue;
                    var bw = r.sharedMesh.boneWeights; var tri = r.sharedMesh.triangles;
                    foreach (int v in tri.Take(3000)) Assert.IsTrue(OfficerAvatar.IsArmBone(r.bones[bw[v].boneIndex0].name), r.name + " keeps only arm-skinned triangles");
                }
                Assert.IsTrue(go.GetComponentsInChildren<Transform>().Any(t => t.name == "CC_Base_Spine02"), "the hidden skeleton stays for the IK");
                Assert.IsTrue(go.GetComponentsInChildren<SkinnedMeshRenderer>().Where(r => r.name.Contains("Vest") || r.name.Contains("Pants") || r.name.Contains("Boots") || r.name.Contains("Classic_short")).All(r => !r.enabled));
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }
    }
}
