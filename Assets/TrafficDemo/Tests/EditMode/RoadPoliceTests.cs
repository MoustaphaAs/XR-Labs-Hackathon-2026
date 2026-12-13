using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace TrafficDemo.Tests
{
    // Road-police game rules on the real city geometry. Synthetic body -> real recognizer -> controller -> sim -> session.
    public class RoadPoliceTests
    {
        const float Dt = 0.02f;
        DemoPipeline P; GameSession G;
        readonly List<Order> accepted = new List<Order>(), rejected = new List<Order>();

        [SetUp] public void Setup() { P = new DemoPipeline(SimConfig.City(), new GestureConfig()); G = new GameSession(); accepted.Clear(); rejected.Clear(); }

        void Run(float seconds, bool session = true)
        {
            for (int i = 0; i < Mathf.RoundToInt(seconds / Dt); i++)
            {
                foreach (var (o, ok) in P.StepSynthetic(Dt)) if (o.Kind != OrderKind.Expire) (ok ? accepted : rejected).Add(o);
                if (session) G.Tick(P.Sim, Dt);
            }
        }
        float StopLine => P.Sim.StopLineS;
        float FromCentre(float s) => P.Sim.Cfg.spawnDistance - s;
        bool Ev(string kind, string id = null) => P.Sim.Events.Concat(P.Control.Events).Any(e => e.Kind == kind && (id == null || e.VehicleId == id));
        void GeneralStop() { P.Synth.Right = SynthArm.Up; Run(0.6f); P.Synth.Right = SynthArm.Down; Run(0.4f); Assert.AreEqual(PolicyMode.GeneralStop, P.Control.Policy.Mode); }

        // ---- city geometry ----
        [Test] public void City_StoppedFrontBumper_IsBehindTheStopBar_AndBeforeTheZebra()
        {
            Assert.AreEqual(16.6f, FromCentre(StopLine), 0.01f, "stop position from the junction centre");
            var v = P.Sim.Spawn(Approach.North, 0, 4.25f, 20f);
            GeneralStop(); Run(14f);
            Assert.IsTrue(v.Waiting, v.WhyWaiting);
            float front = FromCentre(v.S);
            Assert.That(front, Is.GreaterThanOrEqualTo(15.75f), "front bumper must not pass the stop bar (15.75 m)");
            Assert.That(front, Is.GreaterThan(14.5f), "and never stand on the zebra (11.0-14.5 m)");
            Assert.AreEqual(5.25f, Mathf.Abs(P.Sim.WorldPosition(v).x), 0.01f, "outer lane, right-hand traffic");
            Assert.Less(P.Sim.WorldPosition(v).x, 0f, "southbound traffic keeps to the west half of the north road");
        }

        [Test] public void City_ReactionDelay_IsSampledPerDecision_Between0_4And0_9()
        {
            var cars = Enumerable.Range(0, 4).Select(i => P.Sim.Spawn((Approach)i, 0, 4.25f, 5f)).ToList();
            GeneralStop();
            var delays = cars.Select(c => c.Delay).ToList();
            Assert.IsTrue(delays.All(d => d >= 0.4f && d <= 0.9f), string.Join(",", delays));
            Assert.That(delays.Distinct().Count(), Is.GreaterThan(1), "delays should vary between drivers");
        }

        [Test] public void City_CourtesyRule_IsOff_InGameModes_AndOnInRehearsal()
        {
            Assert.IsFalse(SimConfig.City().courtesyEnabled);
            Assert.IsTrue(new SimConfig().courtesyEnabled, "rehearsal scene keeps the 10 s courtesy");
            // A steady stream on South's right (East) keeps South waiting: no courtesy in game modes.
            var s = P.Sim.Spawn(Approach.South, 0, 4.25f, StopLine - 1f, 0f);
            for (int i = 0; i < 6; i++) P.Sim.Spawn(Approach.East, 0, 4.25f, 70f - i * 9f);
            Run(16f, false);
            Assert.IsFalse(P.Sim.Events.Any(e => e.Kind == "enter" && e.VehicleId == s.Id && P.Sim.Time < 12), "South must not be waved through by courtesy");
            Assert.IsFalse(P.Sim.Vehicles.Any(v => v.WhyWaiting.Contains("lets ")), "no courtesy holds");
        }

        // ---- trucks ----
        [Test] public void Truck_BrakesGentler_ReachesNoReturnWhereACarCanStillStop()
        {
            var cfg = SimConfig.City(); cfg.reactionDelayMin = cfg.reactionDelayMax = 0.6f; // fixed delay: car needs 12.2 m, truck 15.5 m at 9 m/s
            P = new DemoPipeline(cfg, new GestureConfig());
            var car = P.Sim.Spawn(Approach.North, VehicleProfile.Car(4.25f), 0, StopLine - 14f, 9f);
            var truck = P.Sim.Spawn(Approach.South, VehicleProfile.BoxTruck, -1, StopLine - 14f, 9f);
            Assert.IsTrue(truck.Truck && truck.Length > 9f && truck.Id.StartsWith("T"));
            P.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), P.Sim.Time, P.Sim); Run(Dt, false);
            Assert.IsFalse(car.NoReturn, "the car can stop");
            Assert.IsTrue(truck.NoReturn, "the truck cannot stop in 14 m: it clears");
            Run(8f, false);
            Assert.IsTrue(truck.Phase != VehiclePhase.Approaching);
            Assert.IsTrue(car.Waiting);
        }

        [Test] public void Truck_KeepsALargerGap_AndAcceleratesSlower()
        {
            var lead = P.Sim.Spawn(Approach.West, 0, 4.25f, 30f);
            var truck = P.Sim.Spawn(Approach.West, VehicleProfile.BoxTruck, -1, 10f);
            GeneralStop(); Run(20f, false);
            Assert.IsTrue(lead.Waiting && truck.Waiting);
            Assert.That(lead.S - lead.Length - truck.S, Is.GreaterThanOrEqualTo(3.4f), "truck gap behind the car");
            Assert.Less(P.Sim.AccelOf(truck), P.Sim.AccelOf(lead));
            Assert.Less(P.Sim.MaxDecelOf(truck), P.Sim.MaxDecelOf(lead));
        }

        // ---- distraction, whistle and palm stop ----
        [Test] public void DistractedDriver_MissesTheStop_UntilWhistled_ThenStopsBeforeTheLine()
        {
            var d = P.Sim.Spawn(Approach.North, VehicleProfile.Car(4.25f), 0, 5f, -1f, distracted: true);
            // Update 3: a fresh GENERAL stop alerts every driver, so the missed order here is a directional stop of the north road.
            P.Control.Apply(Order.Of(OrderKind.Directional, "test", Axis.NorthSouth), P.Sim.Time, P.Sim); Run(0.1f);
            Assert.IsTrue(Ev("missed_stop", d.Id), "distracted driver should miss the stop");
            Assert.IsTrue(d.RunningStop);
            P.Synth.Right = SynthArm.Whistle; Run(0.5f); P.Synth.Right = SynthArm.Down; Run(0.3f);
            Assert.IsTrue(accepted.Any(o => o.Kind == OrderKind.Whistle), "whistle order");
            Assert.IsTrue(Ev("alerted", d.Id));
            Assert.IsFalse(d.Distracted);
            Assert.AreEqual(PolicyMode.Directional, P.Control.Policy.Mode, "whistle never changes the lane order");
            Run(12f);
            Assert.IsTrue(d.Waiting && d.Phase == VehiclePhase.Approaching, d.WhyWaiting);
        }

        [Test] public void Whistle_GrantsNoMovement_AndHeadScratchIsNotAWhistle()
        {
            var v = P.Sim.Spawn(Approach.East, 0, 4.25f, 40f);
            GeneralStop(); Run(10f);
            Assert.IsTrue(v.Waiting);
            P.Synth.Right = SynthArm.Scratch; Run(1f); P.Synth.Right = SynthArm.Down; Run(0.3f);
            Assert.IsFalse(accepted.Any(o => o.Kind == OrderKind.Whistle), "head scratch must not whistle");
            P.Synth.Left = SynthArm.Whistle; Run(0.5f); P.Synth.Left = SynthArm.Down; Run(2f);
            Assert.AreEqual(1, accepted.Count(o => o.Kind == OrderKind.Whistle), "one whistle per hand-to-mouth");
            Assert.IsTrue(v.Waiting && v.Phase == VehiclePhase.Approaching, "a whistle does not release anyone");
        }

        [Test] public void Whistle_ThreeIndependentRepetitions_NeedTheHandToLeaveTheMouth()
        {
            P.Synth.Right = SynthArm.Whistle; Run(2f);
            Assert.AreEqual(1, accepted.Count(o => o.Kind == OrderKind.Whistle), "holding the hand at the mouth is one whistle");
            for (int i = 0; i < 2; i++) { P.Synth.Right = SynthArm.Down; Run(0.4f); P.Synth.Right = SynthArm.Whistle; Run(0.5f); }
            Assert.AreEqual(3, accepted.Count(o => o.Kind == OrderKind.Whistle));
        }

        [Test] public void PalmStop_StopsOnlyThatCar_OthersKeepPriority()
        {
            var n = P.Sim.Spawn(Approach.North, 0, 4.25f, 30f);
            var s = P.Sim.Spawn(Approach.South, 0, 4.25f, 30f);
            Run(0.5f);
            P.PalmAt(n); Run(0.8f); P.Synth.Neutral(); Run(0.2f);
            Assert.IsTrue(accepted.Any(o => o.Kind == OrderKind.PalmStop && o.VehicleId == n.Id), string.Join(",", rejected) + " palm=" + P.Recognizer.PalmCandidate);
            Assert.IsTrue(P.Control.Policy.IsHeld(n.Id));
            Assert.AreEqual(PolicyMode.Normal, P.Control.Policy.Mode, "lane order unchanged");
            Assert.IsFalse(accepted.Any(o => o.Kind == OrderKind.Directional || o.Kind == OrderKind.GeneralStop), "a palm is not an arm order");
            Run(12f);
            Assert.IsTrue(n.Waiting && n.Phase == VehiclePhase.Approaching, "held car waits at its line");
            Assert.IsTrue(s.Phase != VehiclePhase.Approaching, "the opposite car still drives");
        }

        [Test] public void PalmStop_TooCloseToStop_IsRejected_AndTheCarClears()
        {
            var v = P.Sim.Spawn(Approach.West, 0, 4.25f, StopLine - 3f, 9f);
            var o = Order.Of(OrderKind.PalmStop, "test", id: v.Id);
            Assert.IsFalse(P.Control.Apply(o, P.Sim.Time, P.Sim));
            StringAssert.Contains("too close", P.Control.LastRejection);
            Run(6f, false);
            Assert.IsTrue(v.Phase != VehiclePhase.Approaching);
        }

        [Test] public void PalmStoppedCar_IsReleasedByPointAndBeckon_AndTheHoldEnds()
        {
            var v = P.Sim.Spawn(Approach.East, 0, 4.25f, 40f);
            Assert.IsTrue(P.Control.Apply(Order.Of(OrderKind.PalmStop, "test", id: v.Id), P.Sim.Time, P.Sim));
            Run(10f);
            Assert.IsTrue(v.Waiting);
            P.PointAt(v); Run(0.8f);
            Assert.AreEqual(v.Id, P.Control.SelectedId);
            P.Beckon(); Run(1.5f); P.Synth.Neutral(); Run(6f);
            Assert.IsTrue(v.Phase != VehiclePhase.Approaching, "released car drives");
            Assert.IsFalse(P.Control.Policy.IsHeld(v.Id), "hold removed");
        }

        [Test] public void PalmStop_RemovesDistraction()
        {
            var d = P.Sim.Spawn(Approach.South, VehicleProfile.Car(4.25f), 0, 10f, -1f, distracted: true);
            Assert.IsTrue(P.Control.Apply(Order.Of(OrderKind.PalmStop, "test", id: d.Id), P.Sim.Time, P.Sim));
            Assert.IsFalse(d.Distracted);
            Run(12f, false);
            Assert.IsTrue(d.Waiting);
        }

        // ---- collisions and losses ----
        [Test] public void DistractedRunner_CollidesWithReleasedCrossTraffic_GameOverOnce()
        {
            G.Start(GameMode.Timed, Difficulty.Medium, P.Sim);
            P.Control.Apply(Order.Of(OrderKind.Directional, "test", Axis.EastWest), 0, P.Sim); // N/S may drive, E/W stop
            var n = P.Sim.Spawn(Approach.North, 0, 4.25f, 50f);
            // N commits first; the runner arrives ~1.1 s later, while N is crossing its lane (careful drivers would see it coming otherwise).
            var w = P.Sim.Spawn(Approach.West, VehicleProfile.Car(4.25f), 0, 40f, -1f, distracted: true);
            Run(10f);
            Assert.IsTrue(P.Sim.Collisions.Count >= 1, "running the stop into crossing traffic must collide: " + string.Join(" ", P.Sim.Events.Select(e => $"{e.Time:0.0}:{e.Kind}:{e.VehicleId}:{e.Detail}")));
            Assert.AreEqual(GameState.Results, G.State);
            Assert.IsFalse(G.Won); Assert.AreEqual("end_distracted", G.EndKey, "expansion: the contact is classified from the pair's facts"); Assert.AreEqual(RoadIncidents.Result.DistractedCrash, G.EndCause);
            string detail = G.EndDetail; Run(3f);
            Assert.AreEqual(detail, G.EndDetail, "one terminal result per run");
        }

        [Test] public void Gridlock_WarnsThenEndsAfter15Seconds()
        {
            G.Start(GameMode.Timed, Difficulty.Easy, P.Sim);
            var v = P.Sim.Spawn(Approach.North, 0, 4.25f, 50f);
            // Update 3: a general stop now ends the run after 5 s of officer inaction; a directional hold still tests the gridlock rule.
            P.Control.Apply(Order.Of(OrderKind.Directional, "test", Axis.NorthSouth), P.Sim.Time, P.Sim);
            float firstWarn = -1;
            for (int i = 0; i < 1500 && G.State == GameState.Playing; i++) { Run(Dt); if (firstWarn < 0 && G.WarningKey == "warn_gridlock") firstWarn = (float)P.Sim.Time; }
            Assert.AreEqual("end_gridlock", G.EndKey);
            Assert.AreEqual("North", G.EndDetail);
            Assert.That(firstWarn, Is.GreaterThan(0), "a warning comes before the loss");
            Assert.That(G.Elapsed, Is.GreaterThan(15f));
        }

        [Test] public void QueueReachingTheSpawnBoundary_EndsTheRun()
        {
            G.Start(GameMode.Endless, Difficulty.Easy, P.Sim);
            P.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), 0, P.Sim);
            for (int i = 0; i < 4; i++) P.Sim.Spawn((Approach)i, 0, 4.25f, 3f, 0f);
            var sched = new SpawnScheduler(3, G.Rules, GameMode.Endless, Difficulty.Easy);
            for (int i = 0; i < 600 && G.State == GameState.Playing; i++) { sched.Tick(P.Sim, P.Sim.Time, r => (0, 4.25f)); Run(Dt); }
            Assert.AreEqual("end_spawn", G.EndKey);
        }

        [Test] public void TimerMode_IsWonAfter180SecondsWithoutAccident()
        {
            G.Start(GameMode.Timed, Difficulty.Easy, P.Sim);
            Assert.AreEqual(180.0, G.TimeLeft, 1e-6);
            for (int i = 0; i < 9100 && G.State == GameState.Playing; i++) G.Tick(P.Sim, Dt);
            Assert.IsTrue(G.Won); Assert.AreEqual("end_time", G.EndKey);
        }

        [Test] public void Score_IsAwardedOnceWhenTheRearClears_TrucksWorthMore()
        {
            G.Start(GameMode.Endless, Difficulty.Easy, P.Sim);
            var c = P.Sim.Spawn(Approach.North, 0, 4.25f, 60f);
            var t = P.Sim.Spawn(Approach.South, VehicleProfile.BoxTruck, -1, 60f);
            Run(12f);
            Assert.AreEqual(2, G.Cleared); Assert.AreEqual(1, G.Trucks);
            Assert.AreEqual(G.Rules.carPoints + G.Rules.truckPoints, G.Score);
            Run(10f);
            Assert.AreEqual(G.Rules.carPoints + G.Rules.truckPoints, G.Score, "no double scoring after despawn");
        }

        [Test] public void TutorialAndDemo_HaveNoLosses()
        {
            G.Start(GameMode.Tutorial, Difficulty.Easy, P.Sim);
            P.Sim.Spawn(Approach.North, 0, 4.25f, 50f); GeneralStop(); Run(20f);
            Assert.AreEqual(GameState.Playing, G.State);
        }

        // ---- spawning ----
        [Test] public void DifficultyPresets_ShapeTraffic()
        {
            int Count(Difficulty d, System.Func<Vehicle, bool> pred)
            {
                var p = new DemoPipeline(SimConfig.City(), new GestureConfig()); var s = new SpawnScheduler(11, new GameRules(), GameMode.Timed, d);
                int n = 0; for (double t = 0; t < 600; t += 0.1) { var v = s.Tick(p.Sim, t, r => (r.Next(3), 4.5f)); if (v != null && pred(v)) n++; p.Sim.Vehicles.Clear(); }
                return n;
            }
            Assert.AreEqual(0, Count(Difficulty.Easy, v => v.Distracted), "easy drivers are all compliant");
            Assert.Greater(Count(Difficulty.Hard, v => v.Distracted), Count(Difficulty.Medium, v => v.Distracted));
            Assert.Greater(Count(Difficulty.Hard, v => v.Truck), Count(Difficulty.Easy, v => v.Truck));
            Assert.Greater(Count(Difficulty.Hard, v => true), Count(Difficulty.Easy, v => true) * 1.5f, "rush hour spawns more often");
        }

        [Test] public void EndlessMode_RampsDensityAndTrucks()
        {
            var p = new DemoPipeline(SimConfig.City(), new GestureConfig()); var s = new SpawnScheduler(5, new GameRules(), GameMode.Endless, Difficulty.Easy);
            s.Tick(p.Sim, 0, r => (0, 4.25f)); float i0 = s.Interval, t0 = s.TruckShare;
            s.Tick(p.Sim, 300, r => (0, 4.25f));
            Assert.Less(s.Interval, i0 * 0.6f); Assert.Greater(s.TruckShare, t0);
        }

        // ---- menu pinch ----
        [Test] public void Pinch_OneClickPerPinch_ReleaseRequired_InvalidCancels()
        {
            var pd = new PinchDetector();
            HandJoints J(float d, bool valid = true) => new HandJoints { Valid = valid, HasThumb = true, IndexTip = Vector3.zero, ThumbTip = new Vector3(d, 0, 0) };
            Assert.IsFalse(pd.Update(J(0.06f)));
            Assert.IsTrue(pd.Update(J(0.015f)), "close -> click");
            Assert.IsFalse(pd.Update(J(0.01f)), "held: no repeat");
            Assert.IsFalse(pd.Update(J(0.03f)), "between thresholds: still pinching");
            Assert.IsFalse(pd.Update(J(0.015f)), "no new click before release");
            pd.Update(J(0.05f)); Assert.IsTrue(pd.Update(J(0.015f)), "after release a new click");
            Assert.IsFalse(pd.Update(J(0.01f, false))); Assert.IsFalse(pd.Pinching, "tracking loss cancels");
        }

        [Test] public void MenuPinch_NeverIssuesATrafficOrder()
        {
            var v = P.Sim.Spawn(Approach.North, 0, 4.25f, 40f); GeneralStop(); Run(10f);
            P.PointAt(v); Run(0.8f); Assert.AreEqual(v.Id, P.Control.SelectedId);
            int before = accepted.Count;
            for (int i = 0; i < 3; i++) { P.Synth.PinchRight = true; Run(0.3f); P.Synth.PinchRight = false; Run(0.3f); }
            Assert.IsFalse(accepted.Skip(before).Any(o => o.Kind == OrderKind.Beckon), "a pinch is not a beckon");
            Assert.IsTrue(v.Waiting && v.Phase == VehiclePhase.Approaching);
        }

        // ---- torso ----
        [Test] public void HeadTurnBeyond65_LowersTorsoConfidence_ButKeepsTheOrderAndAxis()
        {
            P.Synth.Left = P.Synth.Right = SynthArm.Side; Run(0.6f); P.Synth.Neutral(); Run(0.8f);
            Assert.AreEqual(PolicyMode.Directional, P.Control.Policy.Mode);
            P.Synth.HeadYawOffset = 80; Run(2f);
            Assert.AreEqual(Axis.NorthSouth, P.Control.Policy.StopAxis, "head yaw alone never changes the order");
            P.Synth.HeadYawOffset = 50; Run(1f);
            Assert.IsTrue(P.Recognizer.TorsoConfident);
        }

        [Test] public void QuarterTurnWithArmsDown_SwapsTheDirectionalOrder()
        {
            P.Synth.Left = P.Synth.Right = SynthArm.Side; Run(0.6f); P.Synth.Neutral(); Run(0.8f);
            P.Synth.BodyYaw = 90; Run(1.5f);
            Assert.AreEqual(Axis.EastWest, P.Control.Policy.StopAxis);
        }

        // ---- tutorial ----
        [Test] public void Tutorial_NeedsThreeRepsPerLesson_Lesson3NeedsPersistenceAndTurn()
        {
            var tut = new TutorialController(); tut.Restart();
            for (int i = 0; i < 3; i++) tut.OnOrder(Order.Of(OrderKind.GeneralStop, "t"), true); // wrong gesture for lesson 1
            Assert.AreEqual(TutorialController.Lesson.Whistle, tut.Current);
            for (int i = 0; i < 3; i++) tut.OnOrder(Order.Of(OrderKind.Whistle, "t"), true);
            Assert.AreEqual(TutorialController.Lesson.VerticalStop, tut.Current);
            tut.OnOrder(Order.Of(OrderKind.GeneralStop, "t"), false); Assert.AreEqual(0, tut.Reps, "rejected orders do not count");
            for (int i = 0; i < 3; i++) tut.OnOrder(Order.Of(OrderKind.GeneralStop, "t"), true);
            Assert.AreEqual(TutorialController.Lesson.Horizontal, tut.Current);
            // lesson 3 through the real pipeline: order, lower arms (persistence), quarter turn
            for (int rep = 0; rep < 3; rep++)
            {
                P.Synth.Left = P.Synth.Right = SynthArm.Side; StepTut(tut, 0.6f);
                Assert.AreEqual(1, tut.Stage, "order given");
                P.Synth.Neutral(); StepTut(tut, 1.3f);
                Assert.AreEqual(2, tut.Stage, "arms down, order persists");
                P.Synth.BodyYaw = Mathf.Repeat(P.Synth.BodyYaw + 90, 360); StepTut(tut, 1.5f);
                Assert.AreEqual(rep + 1 < 3 ? rep + 1 : 0, tut.Reps);
            }
            Assert.AreEqual(TutorialController.Lesson.PointBeckon, tut.Current);
            for (int i = 0; i < 3; i++) tut.OnOrder(Order.Of(OrderKind.Beckon, "t"), true);
            Assert.AreEqual(TutorialController.Lesson.PalmStop, tut.Current); Assert.AreEqual(4, tut.LessonNumber);
            for (int i = 0; i < 3; i++) tut.OnOrder(Order.Of(OrderKind.PalmStop, "t"), true);
            // Update 5 (supersedes "complete after lesson 4"): two guided lessons follow, one success each
            Assert.IsFalse(tut.Complete); Assert.AreEqual(TutorialController.Lesson.DistractedGuided, tut.Current); Assert.AreEqual(5, tut.LessonNumber);
            tut.OnOrder(Order.Of(OrderKind.Whistle, "t"), true); Assert.AreEqual(0, tut.Reps, "a whistle with no distracted driver in play does not count");
            tut.TargetActive = true; tut.OnOrder(Order.Of(OrderKind.Whistle, "t"), true);
            Assert.AreEqual(TutorialController.Lesson.AmbulanceGuided, tut.Current); Assert.AreEqual(6, tut.LessonNumber);
            tut.OnOrder(Order.Of(OrderKind.GeneralStop, "t"), true); Assert.IsFalse(tut.Complete, "the ambulance lesson ends only when it has passed");
            tut.ObjectiveReached();
            Assert.IsTrue(tut.Complete);
        }

        void StepTut(TutorialController tut, float seconds)
        {
            for (int i = 0; i < Mathf.RoundToInt(seconds / Dt); i++)
            {
                foreach (var (o, ok) in P.StepSynthetic(Dt)) tut.OnOrder(o, ok);
                tut.Tick(P.Recognizer, P.Control, P.Sim.Time);
            }
        }

        // ---- localization ----
        [Test] public void Localization_EveryKeyHasEnglishFrenchDutch_AndSwitchesLive()
        {
            var keep = Loc.Current; int changed = 0; System.Action h = () => changed++;
            Loc.Changed += h;
            try
            {
                foreach (var k in Loc.Keys)
                    foreach (Loc.Lang l in System.Enum.GetValues(typeof(Loc.Lang))) { Loc.Current = l; Assert.IsFalse(string.IsNullOrEmpty(Loc.T(k)), $"{k}/{l}"); }
                Loc.Current = Loc.Lang.FR; Assert.AreEqual("Tutoriel", Loc.T("menu_tutorial"));
                Loc.Current = Loc.Lang.NL; Assert.AreEqual("Handleiding", Loc.T("menu_tutorial"));
                Loc.Current = Loc.Lang.EN; Assert.AreEqual("Tutorial", Loc.T("menu_tutorial"));
                Assert.Greater(changed, 0);
                // Update 5 supersedes the compass wording: roads are named relative to where the officer looks
                var keepYaw = Loc.ViewerYaw; Loc.ViewerYaw = () => 0f;
                try { Assert.AreEqual("VOIE BLOQUÉE DEVANT VOUS - 4 s", WithLang(Loc.Lang.FR, () => Loc.T("warn_gridlock", Loc.Road("North"), 4))); }
                finally { Loc.ViewerYaw = keepYaw; }
            }
            finally { Loc.Changed -= h; Loc.Current = keep; }
        }
        static string WithLang(Loc.Lang l, System.Func<string> f) { var k = Loc.Current; Loc.Current = l; try { return f(); } finally { Loc.Current = k; } }
    }
}
