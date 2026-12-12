using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using RI = RoadIncidents;

namespace TrafficDemo.Tests
{
    // Expansion: incidents, blocked clock, turning routes, vehicle classes, emergency priority, causal collisions, body rotation.
    public class ExpansionTests
    {
        // ---------------- the three exercises (the kit's deterministic pairs) ----------------
        static RI.Drill Run(RI.Exercise ex, double at, RI.InputEvent e, double hz = 60)
        {
            var d = new RI.Drill(ex); d.Advance(at); d.Act(e);
            for (int i = 0; i < 32 * hz && d.Outcome == RI.Result.Running; i++) d.Advance(1 / hz);
            return d;
        }

        [Test] public void Distracted_NoAction_Crashes_FreshStopInTime_Clears()
        {
            Assert.AreEqual(RI.Result.DistractedCrash, Run(RI.Exercise.Distracted, 0, RI.InputEvent.None).Outcome);
            Assert.AreEqual(RI.Result.Clear, Run(RI.Exercise.Distracted, 1.05, RI.InputEvent.Whistle).Outcome, "whistle");
            Assert.AreEqual(RI.Result.Clear, Run(RI.Exercise.Distracted, 1.0, RI.InputEvent.AllStop).Outcome, "repeated stop");
            Assert.AreEqual(RI.Result.Clear, Run(RI.Exercise.Distracted, 2.0, RI.InputEvent.StopTarget).Outcome, "targeted palm stop");
        }

        [Test] public void Distracted_LastMomentWarning_CannotUndoCommitment()
        {
            var d = Run(RI.Exercise.Distracted, 4.2, RI.InputEvent.Whistle);
            Assert.AreEqual(RI.Result.DistractedCrash, d.Outcome); Assert.IsTrue(d.TooLate); Assert.IsFalse(d.Warned);
        }

        [Test] public void EarlyRelease_Immediate_Crashes_Patient_Clears_NearMiss_Continues()
        {
            Assert.AreEqual(RI.Result.EarlyReleaseCrash, Run(RI.Exercise.EarlyRelease, 0, RI.InputEvent.Release).Outcome);
            Assert.AreEqual(RI.Result.Clear, Run(RI.Exercise.EarlyRelease, 11, RI.InputEvent.Release).Outcome);
            var near = Run(RI.Exercise.EarlyRelease, 4.5, RI.InputEvent.Release);
            Assert.IsTrue(near.Premature, "released before the truck's rear cleared"); Assert.AreEqual(RI.Result.Clear, near.Outcome, "a near miss continues");
        }

        [Test] public void Emergency_Blocked_Unless_StopThenRelease_WhistleNeverReleases()
        {
            Assert.AreEqual(RI.Result.EmergencyBlocked, Run(RI.Exercise.Emergency, 0, RI.InputEvent.None).Outcome);
            Assert.AreEqual(RI.Result.EmergencyBlocked, Run(RI.Exercise.Emergency, 1, RI.InputEvent.AllStop).Outcome, "holding everyone still blocks it");
            Assert.AreEqual(RI.Result.EmergencyBlocked, Run(RI.Exercise.Emergency, 1, RI.InputEvent.Whistle).Outcome, "whistling alone never releases it");
            Assert.AreEqual(RI.Result.Clear, Run(RI.Exercise.Emergency, 2, RI.InputEvent.DirectPriority).Outcome);
            var d = new RI.Drill(RI.Exercise.Emergency); d.Advance(2); d.Act(RI.InputEvent.AllStop); d.Advance(2); d.Act(RI.InputEvent.Release); d.Advance(12);
            Assert.AreEqual(RI.Result.Clear, d.Outcome, "stop the other road, then release the ambulance");
        }

        [Test] public void BlockedClock_499_vs_500_PauseAndMotion()
        {
            var c = new RI.BlockedClock();
            Assert.IsFalse(c.Tick(4.99, true, true), "4.99 s still playable");
            c.Tick(60, false, true); Assert.IsFalse(c.Expired, "pause freezes the clock");
            c.Tick(0.1, true, false); Assert.AreEqual(0, c.Seconds, "real progress resets it");
            for (int i = 0; i < 499; i++) c.Tick(0.01, true, true);
            Assert.IsFalse(c.Expired); Assert.IsTrue(c.Tick(0.01, true, true)); Assert.AreEqual(5.0, c.Seconds);
            var d = new RI.Drill(RI.Exercise.Emergency); d.Advance(0.5); d.Advance(30, true);
            Assert.AreEqual(0, d.Wait.Seconds); Assert.Less(d.Elapsed, 0.51, "approach and menu time excluded");
        }

        // ---------------- the same rules in ordinary play ----------------
        static SimConfig Game() { var c = SimConfig.City(); c.turnShare = 0.45f; c.releaseTrustsOfficer = true; return c; }
        static void Step(DemoPipeline p, float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) p.Step(0.02f, p.Synth.Frame(p.Sim.Time + 0.02), false); }

        [Test] public void Sim_Ambulance_BlockedFiveSeconds_EndsTimedRun_ReleaseInTimeScores()
        {
            var p = new DemoPipeline(Game(), new GestureConfig()); var g = new GameSession(); g.Start(GameMode.Timed, Difficulty.Easy, p.Sim);
            p.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), 0, p.Sim);
            var amb = p.Sim.Spawn(Approach.South, VehicleProfile.FromClass(RI.VehicleClass.Ambulance, 0.5), -1, p.Sim.StopLineS, 0f); // at the line: stationary from the start
            Assert.IsTrue(amb.Emergency); Assert.IsNotNull(amb.Clock); Assert.IsTrue(amb.Id.StartsWith("A"));
            void Tick(float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) { p.Step(0.02f, p.Synth.Frame(p.Sim.Time + 0.02), false); g.Tick(p.Sim, 0.02f); } }
            Tick(4.96f);
            Assert.AreEqual(GameState.Playing, g.State, "4.96 s blocked: still playing"); Assert.AreEqual("warn_emergency_blocked", g.WarningKey);
            Tick(0.1f);
            Assert.AreEqual(GameState.Results, g.State); Assert.AreEqual("end_emergency", g.EndKey); Assert.AreEqual(RI.Result.EmergencyBlocked, g.EndCause);
            Assert.That(g.EndVehicles, Does.Contain("Ambulance"));

            p = new DemoPipeline(Game(), new GestureConfig()); g = new GameSession(); g.Start(GameMode.Timed, Difficulty.Easy, p.Sim);
            p.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), 0, p.Sim);
            amb = p.Sim.Spawn(Approach.South, VehicleProfile.FromClass(RI.VehicleClass.Ambulance, 0.5), -1, p.Sim.StopLineS - 0.3f, 0f);
            Tick(2f);
            Assert.IsTrue(p.Control.Apply(Order.Of(OrderKind.Select, "test", id: amb.Id), p.Sim.Time, p.Sim));
            Assert.IsTrue(p.Control.Apply(Order.Of(OrderKind.Beckon, "test"), p.Sim.Time, p.Sim));
            Tick(12f);
            Assert.AreEqual(GameState.Playing, g.State, "released in time"); Assert.IsNull(p.Sim.Find(amb.Id) is Vehicle v && v.Phase == VehiclePhase.Approaching ? v : null);
            Assert.GreaterOrEqual(g.Score, g.Rules.emergencyPoints);
            Assert.AreEqual(0, amb.Clock.Seconds, "clock reset once it moved and cleared");
        }

        [Test] public void Timer_LastTick_SingleTerminalResult()
        {
            var p = new DemoPipeline(Game(), new GestureConfig()); var g = new GameSession(); g.Start(GameMode.Timed, Difficulty.Easy, p.Sim);
            int ended = 0; g.Ended += _ => ended++;
            g.TimeLeft = 0.01;
            p.Sim.Log("emergency_blocked", "ES1", "approach=South;seconds=5.00");
            g.Tick(p.Sim, 0.02f);
            Assert.AreEqual(1, ended); Assert.AreEqual("end_emergency", g.EndKey, "the incident on the last tick wins; one result only");
            g.Tick(p.Sim, 0.02f); g.End(true, "end_time", ""); Assert.AreEqual(1, ended);
        }

        [Test] public void Sim_EarlyRelease_IntoCrossingTruck_IsEarlyReleaseCrash_PatientReleaseIsSafe()
        {
            for (int patient = 0; patient < 2; patient++)
            {
                var p = new DemoPipeline(Game(), new GestureConfig());
                p.Control.Apply(Order.Of(OrderKind.Directional, "test", Axis.NorthSouth), 0, p.Sim); // N/S held, E/W go
                var car = p.Sim.Spawn(Approach.South, VehicleProfile.FromClass(RI.VehicleClass.Hatchback, 0.5), 0, p.Sim.StopLineS - 0.3f, 0f);
                var truck = p.Sim.Spawn(Approach.West, VehicleProfile.BoxTruck, -1, p.Sim.BoxEntryS - 6f, 5f);
                Step(p, 0.5f);
                if (patient == 1) { for (int i = 0; i < 1500 && truck.Phase != VehiclePhase.Cleared; i++) Step(p, 0.02f); }
                else for (int i = 0; i < 500 && truck.Phase != VehiclePhase.Entered; i++) Step(p, 0.02f);
                Assert.IsTrue(p.Control.Apply(Order.Of(OrderKind.Select, "test", id: car.Id), p.Sim.Time, p.Sim));
                Assert.IsTrue(p.Control.Apply(Order.Of(OrderKind.Beckon, "test"), p.Sim.Time, p.Sim));
                Step(p, 8f);
                if (patient == 0)
                {
                    Assert.AreEqual(1, p.Sim.CollisionLog.Count, "released into the crossing truck: they collide");
                    Assert.AreEqual(RI.Result.EarlyReleaseCrash, p.Sim.CollisionLog[0].Cause); Assert.IsTrue(car.PrematureRelease);
                }
                else { Assert.AreEqual(0, p.Sim.CollisionLog.Count, "released after the truck's rear cleared"); Assert.IsFalse(car.PrematureRelease); }
            }
        }

        [Test] public void Sim_Truck12m_OccupiesTheBoxUntilItsRearClears_CrossCarWaits()
        {
            var p = new DemoPipeline(Game(), new GestureConfig());
            var truck = p.Sim.Spawn(Approach.West, VehicleProfile.BoxTruck, -1, p.Sim.BoxEntryS - 1f, 4f);
            Assert.AreEqual(12f, truck.Length); Assert.AreEqual(p.Sim.Cfg.spawnDistance + p.Sim.Cfg.boxHalf + 12f, p.Sim.BoxExitS(truck), 1e-3f);
            var car = p.Sim.Spawn(Approach.South, VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5), -1, p.Sim.StopLineS - 0.2f, 0f);
            bool carEnteredWhileTruckInside = false;
            for (int i = 0; i < 2000 && car.Phase == VehiclePhase.Approaching; i++)
            {
                Step(p, 0.02f);
                if (car.Phase != VehiclePhase.Approaching && truck.Phase == VehiclePhase.Entered) carEnteredWhileTruckInside = true;
            }
            Assert.IsFalse(carEnteredWhileTruckInside, "occupancy is released only when the truck's rear has passed");
            Assert.AreEqual(0, p.Sim.CollisionLog.Count);
        }

        static float OffRoad(double x, double z)
        {
            double ax = Math.Abs(x), az = Math.Abs(z);
            if (ax <= 7.01 || az <= 7.01) return 0f;                                   // inside the 14 m roads (kerb at 7 m)
            if (ax <= 11 && az <= 11) return (float)Math.Max(0, 4 - Math.Sqrt((ax - 11) * (ax - 11) + (az - 11) * (az - 11))); // 4 m kerb rounding
            return (float)Math.Min(ax - 7, az - 7);
        }

        [Test] public void Routes_AllTwelve_StayOnTheRealRoad_AndClearTheOfficer()
        {
            foreach (RI.Approach a in Enum.GetValues(typeof(RI.Approach)))
                foreach (RI.Turn t in Enum.GetValues(typeof(RI.Turn)))
                    foreach (var k in new[] { RI.VehicleClass.Hatchback, RI.VehicleClass.SUV, RI.VehicleClass.Van, RI.VehicleClass.BoxTruck, RI.VehicleClass.Ambulance })
                    {
                        var spec = RI.VehicleSpec.Get(k); var r = new RI.Route(a, t, 5.25, k == RI.VehicleClass.BoxTruck);
                        float worst = 0, nearest = 99;
                        for (double s = -40; s < r.ExitS(40); s += 0.1)
                        {
                            var p = r.At(s);
                            for (int i = -2; i <= 2; i++) for (int j = -1; j <= 1; j += 2) // corners and points along both sides
                            {
                                double cx = p.X + p.Fx * i * spec.Length / 4 + p.Fz * j * spec.Width / 2, cz = p.Z + p.Fz * i * spec.Length / 4 - p.Fx * j * spec.Width / 2;
                                worst = Mathf.Max(worst, OffRoad(cx, cz)); nearest = Mathf.Min(nearest, (float)Math.Sqrt(cx * cx + cz * cz));
                            }
                        }
                        Assert.LessOrEqual(worst, 0.06f, $"{k} {a} {t}: footprint over the kerb");
                        Assert.Greater(nearest, 1.8f, $"{k} {a} {t}: too close to the officer at the centre");
                    }
        }

        [Test] public void Sim_TurningTraffic_CompliantDrivers_NoCollisions_CurvesSmoothly()
        {
            var p = new DemoPipeline(Game(), new GestureConfig());
            var rules = new GameRules(); var s = new SpawnScheduler(11, rules, GameMode.Timed, Difficulty.Easy);
            var kinds = new HashSet<RI.VehicleClass>(); var turnsCleared = new Dictionary<RI.Turn, int> { [RI.Turn.Straight] = 0, [RI.Turn.Left] = 0, [RI.Turn.Right] = 0 };
            var lastYaw = new Dictionary<string, float>(); float maxYawStep = 0; var seen = new HashSet<string>();
            for (int i = 0; i < 240 * 50; i++)
            {
                var v = s.Tick(p.Sim, p.Sim.Time, r => (0, 4.25f)); if (v != null) kinds.Add(v.Kind);
                p.Step(0.02f, p.Synth.Frame(p.Sim.Time + 0.02), false);
                foreach (var x in p.Sim.Vehicles)
                {
                    float y = p.Sim.YawOf(x);
                    if (lastYaw.TryGetValue(x.Id, out var ly)) maxYawStep = Mathf.Max(maxYawStep, Mathf.Abs(Mathf.DeltaAngle(ly, y)));
                    lastYaw[x.Id] = y;
                    if (x.Phase == VehiclePhase.Cleared && seen.Add(x.Id)) turnsCleared[x.Turn]++;
                }
            }
            Assert.AreEqual(0, p.Sim.CollisionLog.Count, "compliant traffic under priority to the right never collides: " + string.Join(", ", p.Sim.CollisionLog.Select(c => c.A + "/" + c.B)));
            Assert.Greater(turnsCleared[RI.Turn.Left], 3); Assert.Greater(turnsCleared[RI.Turn.Right], 3); Assert.Greater(turnsCleared[RI.Turn.Straight], 8);
            Assert.That(kinds, Is.SupersetOf(new[] { RI.VehicleClass.Hatchback, RI.VehicleClass.Sedan, RI.VehicleClass.SUV, RI.VehicleClass.Van }));
            Assert.Less(maxYawStep, 3f, "heading changes gradually through the curve (no snapping)");
        }

        [Test] public void Indicators_BlinkBeforeTheTurn_OnTheRightSide_OffAfterExit()
        {
            var p = new DemoPipeline(Game(), new GestureConfig());
            var l = p.Sim.Spawn(Approach.North, VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5), -1, 5f, -1f, false, RI.Turn.Left);
            var st = p.Sim.Spawn(Approach.East, VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5), -1, 5f, -1f, false, RI.Turn.Straight);
            bool blinkedFar = false, blinkedNear = false, blinkedAfter = false, straightBlinked = false;
            for (int i = 0; i < 2500 && p.Sim.Find(l.Id) != null; i++)
            {
                Step(p, 0.02f);
                float s = p.Sim.RouteS(l, -l.Length / 2);
                bool b = p.Sim.Blinking(l);
                if (s < -36.5f) blinkedFar |= b; else if (s < (float)(l.Path.Arc - l.Path.Entry) - 0.5f) blinkedNear |= b; else if (s > (float)(l.Path.Arc - l.Path.Entry) + 0.5f) blinkedAfter |= b;
                straightBlinked |= p.Sim.Find(st.Id) != null && p.Sim.Blinking(st);
            }
            Assert.IsFalse(blinkedFar); Assert.IsTrue(blinkedNear, "flashing well before entry and through the turn"); Assert.IsFalse(blinkedAfter, "off on exit"); Assert.IsFalse(straightBlinked);
        }

        [Test] public void VehicleClasses_Sizes_SpeedSampledPerTrip_TrucksSlower()
        {
            foreach (RI.VehicleClass k in Enum.GetValues(typeof(RI.VehicleClass)))
            {
                var spec = RI.VehicleSpec.Get(k); var lo = VehicleProfile.FromClass(k, 0); var hi = VehicleProfile.FromClass(k, 1);
                Assert.AreEqual((float)spec.Length, lo.Length, 1e-4f); Assert.AreEqual((float)spec.Width, lo.Width, 1e-4f);
                Assert.AreEqual(spec.MaxSpeed * 0.72, lo.Cruise, 1e-3); Assert.AreEqual(spec.MaxSpeed, hi.Cruise, 1e-3);
                Assert.AreEqual(k == RI.VehicleClass.Ambulance, lo.Emergency); Assert.AreEqual(k == RI.VehicleClass.BoxTruck, lo.Truck);
            }
            var car = VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5); var truck = VehicleProfile.BoxTruck;
            Assert.AreEqual(12f, truck.Length); Assert.Less(truck.Accel, car.Accel); Assert.Less(truck.MaxDecel, car.MaxDecel);
            var cfg = SimConfig.City(); Assert.AreEqual(0.4f, cfg.reactionDelayMin); Assert.AreEqual(0.9f, cfg.reactionDelayMax);
        }

        [Test] public void Scheduler_AmbulanceOnDemand_OneAtATime_DifficultySetsFrequency()
        {
            var p = new DemoPipeline(Game(), new GestureConfig()); var rules = new GameRules();
            var s = new SpawnScheduler(3, rules, GameMode.Timed, Difficulty.Easy);
            s.Tick(p.Sim, 0, r => (0, 4.25f));
            s.RequestEmergency(); var v = s.Tick(p.Sim, 0.1, r => (0, 4.25f));
            Assert.IsNotNull(v); Assert.IsTrue(v.Emergency);
            s.RequestEmergency(); var w = s.Tick(p.Sim, 0.2, r => (0, 4.25f));
            Assert.IsTrue(w == null || !w.Emergency, "never two ambulances at once");
            Assert.Greater(rules.EmergencyEvery(Difficulty.Easy), rules.EmergencyEvery(Difficulty.Hard));
        }

        // ---------------- body: torso heading rotates the whole visual body; a head look does not ----------------
        [Test] public void Body_HeadLookKeepsTorso_QuarterTurnRotatesWholeBody_AxisSwapsOnce()
        {
            var go = LiveTrackingTests.Rig();
            try
            {
                var av = go.AddComponent<OfficerAvatar>(); av.autoScale = false; av.Bind();
                var p = new DemoPipeline(new SimConfig(), new GestureConfig()); p.Recognizer.Cal.calibrated = true; p.Recognizer.ResetState(0);
                int bodyAxisOrders = 0;
                void Go(float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) { foreach (var (o, ok) in p.Step(0.02f, p.Synth.Frame(p.Sim.Time + 0.02), true)) if (ok && o.Kind == OrderKind.BodyAxis) bodyAxisOrders++; av.Apply(OfficerAvatar.PoseFrom(p.Synth.Frame(p.Sim.Time), p.Recognizer), 0.02f); } }
                Go(0.5f);
                p.Synth.Left = p.Synth.Right = SynthArm.Side; Go(1.0f); p.Synth.Left = p.Synth.Right = SynthArm.Down; Go(1.0f);
                Assert.AreEqual(PolicyMode.Directional, p.Control.Policy.Mode); var axis0 = p.Control.Policy.StopAxis;
                p.Synth.HeadYawOffset = 60f; Go(1.5f);
                Assert.AreEqual(0f, Mathf.DeltaAngle(0f, p.Recognizer.BodyYaw), 2f, "head-only look leaves the torso"); Assert.AreEqual(0f, Mathf.DeltaAngle(0f, av.VisualYaw), 2f);
                Assert.AreEqual(axis0, p.Control.Policy.StopAxis, "head look: no traffic change");
                p.Synth.HeadYawOffset = 0f; p.Synth.BodyYaw = 90f; Go(2.5f);
                Assert.AreEqual(90f, Mathf.Repeat(p.Recognizer.BodyYaw, 360f), 6f); Assert.AreEqual(90f, Mathf.Repeat(av.VisualYaw, 360f), 6f, "feet, pelvis and shoulders turned");
                Assert.AreEqual(Mathf.Repeat(p.Recognizer.BodyYaw, 360f), Mathf.Repeat(go.transform.eulerAngles.y, 360f), 6f, "the model root carries the whole body");
                Assert.AreEqual(1, bodyAxisOrders, "the traffic axis swapped exactly once"); Assert.AreNotEqual(axis0, p.Control.Policy.StopAxis);
            }
            finally { UnityEngine.Object.DestroyImmediate(go); }
        }

        [Test] public void Texts_AllLanguages_ForIncidentsWeatherAndDebrief()
        {
            foreach (var key in new[] { "menu_training", "menu_weather", "inc_distracted", "inc_early", "inc_emergency", "inc_hint_distracted", "inc_hint_early", "inc_hint_emergency",
                                        "warn_emergency", "warn_emergency_blocked", "warn_distracted", "end_emergency", "res_elapsed", "res_vehicles", "res_weather", "mode_training", "menu_emergency_now" })
                foreach (Loc.Lang l in Enum.GetValues(typeof(Loc.Lang)))
                {
                    Loc.Current = l; Assert.IsTrue(Loc.Has(key), key); Assert.IsNotEmpty(Loc.T(key), key);
                }
            foreach (RI.Language l in Enum.GetValues(typeof(RI.Language)))
            {
                foreach (RI.Weather w in Enum.GetValues(typeof(RI.Weather))) Assert.IsNotEmpty(RI.Debrief.WeatherName(w, l));
                foreach (var r in new[] { RI.Result.DistractedCrash, RI.Result.EarlyReleaseCrash, RI.Result.EmergencyBlocked, RI.Result.Collision, RI.Result.Clear })
                { Assert.IsNotEmpty(RI.Debrief.Title(r, l)); Assert.IsNotEmpty(RI.Debrief.Advice(r, l)); }
            }
            Loc.Current = Loc.Lang.FR; Assert.AreEqual(RI.Language.French, Loc.Kit); Loc.Current = Loc.Lang.NL; Assert.AreEqual(RI.Language.Dutch, Loc.Kit); Loc.Current = Loc.Lang.EN;
        }
    }
}
