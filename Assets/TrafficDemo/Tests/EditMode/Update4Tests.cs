using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using RI = RoadIncidents;

namespace TrafficDemo.Tests
{
    // Update 4: body pivot without (or with held) wrist baselines, time-of-day shifts, impatient evening drivers, generated icons.
    // Synthetic data only: none of this is a headset measurement.
    public class Update4Tests
    {
        static DemoPipeline Calibrated() { var p = new DemoPipeline(new SimConfig(), new GestureConfig()); p.Recognizer.Cal.calibrated = true; p.Recognizer.ResetState(0); return p; }
        static void Step(DemoPipeline p, float s, List<Order> acc = null)
        {
            for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++)
                foreach (var (o, ok) in p.Step(0.02f, p.Synth.Frame(p.Sim.Time + 0.02), true)) if (ok) acc?.Add(o);
        }
        static void Turn(DemoPipeline p, float to, List<Order> acc, float degPerSec = 90f)
        {
            while (Mathf.Abs(p.Synth.BodyYaw - to) > 0.01f) { p.Synth.BodyYaw = Mathf.MoveTowards(p.Synth.BodyYaw, to, degPerSec * 0.02f); Step(p, 0.02f, acc); }
        }
        static float Off(float a, float b) => Mathf.Abs(Mathf.DeltaAngle(a, b));

        [Test] public void Pivot_TrackersAndHandsLost_AvatarFollowsTheHeadset_TrafficAxisUnchanged()
        {
            var p = Calibrated(); var acc = new List<Order>();
            p.Synth.TrackersLost = true; p.Synth.FingersLost = true; Step(p, 0.3f, acc);
            Turn(p, 180f, acc);
            Assert.LessOrEqual(Off(p.Recognizer.AvatarYaw, 180f), p.Recognizer.Cfg.bodyFollowHeadDeg + 1f, "the body is dragged along while turning");
            Step(p, 4f, acc);
            Assert.Less(Off(p.Recognizer.AvatarYaw, 180f), 10f, "and settles behind the gaze");
            Assert.IsTrue(p.Recognizer.AvatarFromHead);
            Assert.AreEqual(0, acc.Count(o => o.Kind == OrderKind.BodyAxis), "the headset never changes the traffic axis");
            Assert.Less(Off(p.Recognizer.BodyYaw, 0f), 0.01f, "traffic torso heading untouched without a wrist baseline");
        }

        [Test] public void Pivot_HeadOnlyTurn_Within65_BodyStaysPut()
        {
            var p = Calibrated(); Step(p, 0.3f);
            p.Synth.HeadYawOffset = 60f; Step(p, 3f);
            Assert.Less(Off(p.Recognizer.AvatarYaw, 0f), 1f); Assert.Less(Off(p.Recognizer.BodyYaw, 0f), 1f);
            p.Synth.TrackersLost = true; p.Synth.FingersLost = true; p.Synth.HeadYawOffset = 40f; Step(p, 0.5f);
            Assert.Less(Off(p.Recognizer.AvatarYaw, 0f), 1f, "no settling in the first second without trackers");
        }

        [Test] public void Pivot_TurnWhilePointing_ThenLookBack_NewHeadingAcceptedAndAxisSwaps()
        {
            var p = Calibrated(); var acc = new List<Order>(); Step(p, 0.5f, acc);
            p.Synth.PointTarget = new Vector3(20, 1, 0); p.Synth.Right = SynthArm.Point; Step(p, 0.5f, acc);
            Turn(p, 90f, acc);                                            // turns with the arm held out: torso held
            Assert.Less(Off(p.Recognizer.BodyYaw, 0f), 1f, "held while pointing");
            Assert.Greater(Off(p.Recognizer.AvatarYaw, 0f), 20f, "the visible body still turns with the player");
            p.Synth.Neutral(); p.Synth.HeadYawOffset = -80f;             // arm down, looking back over the shoulder
            Step(p, 1.2f, acc);
            Assert.Less(Off(p.Recognizer.BodyYaw, 90f), 5f, "a real turn is recovered from the persistent wrist baseline");
            Assert.Less(Off(p.Recognizer.AvatarYaw, 90f), 5f);
            Step(p, 1f, acc);
            Assert.AreEqual(1, acc.Count(o => o.Kind == OrderKind.BodyAxis), "one axis swap from the steady heading");
        }

        [Test] public void Pivot_CrossedWristsHeld_NeverAccepted()
        {
            var p = Calibrated(); Step(p, 0.5f);
            for (int i = 0; i < 150; i++)
            {
                var f = p.Synth.Frame(p.Sim.Time + 0.02 * (i + 1)); var l = f.LeftTracker; f.LeftTracker = f.RightTracker; f.RightTracker = l;
                p.Recognizer.Update(f, null, null, null);
            }
            Assert.Less(Off(p.Recognizer.BodyYaw, 0f), 2f, "3 s of crossed wrists (baseline behind the gaze) never flips the torso");
        }

        [Test] public void Pivot_BareHands_OpticalWristBaselineFollowsTheTurn()
        {
            // the cameras only see hands in front of the headset: both hands held forward (not pointing), no trackers
            var p = Calibrated(); p.Synth.TrackersLost = true; p.Synth.Left = p.Synth.Right = SynthArm.Reach; Step(p, 0.3f);
            Turn(p, 90f, null);
            Step(p, 0.5f);
            Assert.Less(Off(p.Recognizer.BodyYaw, 90f), 15f); Assert.IsTrue(p.Recognizer.BaselineOptical);
        }

        [Test] public void Avatar_PivotsSmoothly_ArmsOnTheirSidesAfterATrackerlessTurn()
        {
            var go = LiveTrackingTests.Rig();
            try
            {
                var av = go.AddComponent<OfficerAvatar>(); av.autoScale = false; av.Bind();
                var p = Calibrated();
                void Frame() { p.Step(0.02f, p.Synth.Frame(p.Sim.Time + 0.02), true); av.Apply(OfficerAvatar.PoseFrom(p.Synth.Frame(p.Sim.Time), p.Recognizer), 0.02f); }
                for (int i = 0; i < 20; i++) Frame();
                p.Synth.BodyYaw = 90f; Frame();                           // instant quarter turn (head agrees): accepted at once
                Assert.Less(Off(av.VisualYaw, 0f), 60f, "eases into the turn, no snap");
                for (int i = 0; i < 20; i++) Frame();
                Assert.Less(Off(av.VisualYaw, 90f), 4f, "reaches the new heading within 0.4 s");
                Vector3 right = Quaternion.Euler(0, 90f, 0) * Vector3.right;
                Assert.Less(Vector3.Dot(av.HandBone(true).position - go.transform.position, right), -0.05f);
                Assert.Greater(Vector3.Dot(av.HandBone(false).position - go.transform.position, right), 0.05f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test] public void TimeOfDay_ShiftsMapToDifficulty_EndlessMovesThroughTheDay()
        {
            Assert.AreEqual(DayTime.Morning, TimeOfDay.For(Difficulty.Easy)); Assert.AreEqual(DayTime.Midday, TimeOfDay.For(Difficulty.Medium)); Assert.AreEqual(DayTime.Evening, TimeOfDay.For(Difficulty.Hard));
            Assert.AreEqual(DayTime.Morning, TimeOfDay.ForEndless(0f)); Assert.AreEqual(DayTime.Midday, TimeOfDay.ForEndless(2.5f)); Assert.AreEqual(DayTime.Evening, TimeOfDay.ForEndless(4.1f));
            var m = TimeOfDay.Light(DayTime.Morning); var n = TimeOfDay.Light(DayTime.Midday); var e = TimeOfDay.Light(DayTime.Evening);
            Assert.Less(m.Pitch, n.Pitch); Assert.Less(e.Pitch, m.Pitch); Assert.Less(e.Power, n.Power); Assert.Less(e.Ambient, n.Ambient);
            Assert.Greater(m.Light.r - m.Light.b, 0.3f, "warm sunrise"); Assert.Greater(TimeOfDay.LampBoost(DayTime.Evening), TimeOfDay.LampBoost(DayTime.Midday) * 3f, "headlights at dusk");
            foreach (DayTime t in System.Enum.GetValues(typeof(DayTime))) { Assert.IsTrue(Loc.Has(TimeOfDay.NameKey(t))); Assert.IsTrue(TimeOfDay.Icon(t).StartsWith("tod_")); }
            var keep = Loc.Current; Loc.Current = Loc.Lang.EN;
            try { Assert.AreEqual("Morning shift", Loc.T("menu_easy")); Assert.AreEqual("Evening rush", Loc.T("menu_hard")); } finally { Loc.Current = keep; }
        }

        [Test] public void Impatient_OnlyInTheEveningRush_SameSeededTrafficOtherwise_ReactFastNeverRun()
        {
            var rules = new GameRules();
            (int ordinary, int impatient, string seq) Run(Difficulty d, GameMode m = GameMode.Timed, float seconds = 400f)
            {
                var sim = new DemoPipeline(SimConfig.City(), new GestureConfig()).Sim; var sch = new SpawnScheduler(11, rules, m, d); var ids = new System.Text.StringBuilder();
                for (double t = 0; t < seconds; t += 0.1)
                {
                    var v = sch.Tick(sim, t, rng => (0, 4.3f)); if (v != null) ids.Append(v.From).Append(v.Kind).Append(v.Turn).Append(';');
                    foreach (var x in sim.Vehicles) x.Phase = VehiclePhase.Cleared; sim.Vehicles.Clear(); // keep every approach open
                }
                return (sch.OrdinarySpawned, sch.ImpatientSpawned, ids.ToString());
            }
            var easy = Run(Difficulty.Easy); var med = Run(Difficulty.Medium); var hard = Run(Difficulty.Hard);
            Assert.AreEqual(0, easy.impatient); Assert.AreEqual(0, med.impatient);
            Assert.That(hard.impatient / (float)hard.ordinary, Is.InRange(0.18f, 0.40f), $"hard: {hard.impatient}/{hard.ordinary}");
            Assert.AreEqual(Run(Difficulty.Hard).seq, hard.seq, "deterministic");
            var endless = Run(Difficulty.Easy, GameMode.Endless, 230f); Assert.AreEqual(0, endless.impatient, "endless: none before the evening");

            // an impatient driver reacts at the fastest delay when released and still stops for a stop order
            var s = new DemoPipeline(SimConfig.City(), new GestureConfig()).Sim; s.Control.Apply(Order.Of(OrderKind.GeneralStop, "t"), 0, s);
            var car = s.Spawn(Approach.North, VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5), -1, s.StopLineS - 0.5f, 0f); car.Impatient = true;
            for (int i = 0; i < 100; i++) s.Step(0.02f);
            Assert.Less(car.Speed, 0.1f, "held by the stop");
            s.Control.Apply(Order.Of(OrderKind.Normal, "t"), s.Time, s); s.Step(0.02f);
            Assert.AreEqual(s.Cfg.reactionDelayMin >= 0 ? s.Cfg.reactionDelayMin : s.Cfg.reactionDelay * 0.5f, car.Delay, 1e-4f);
        }

        [Test] public void Icons_AllGenerated_SquareTransparentEdges_InTheAsset()
        {
            var asset = AssetDatabase.LoadAssetAtPath<UiIcons>("Assets/TrafficDemo/Config/UiIcons.asset");
            Assert.IsNotNull(asset, "built by XR Labs > Road Police > Build UI Icons (also by Build Game Scenes)");
            foreach (var n in new[] { "flag_en", "flag_fr", "flag_nl", "w_sunny", "w_cloudy", "w_fog", "w_rain", "w_snow", "tod_morning", "tod_midday", "tod_evening",
                                       "m_tutorial", "m_training", "m_endless", "m_timer", "m_demo", "a_play", "a_restart", "a_home", "a_back" })
            {
                var t = asset.Get(n); Assert.IsNotNull(t, n); Assert.AreEqual(t.width, t.height, n);
                var png = new Texture2D(2, 2); png.LoadImage(System.IO.File.ReadAllBytes(AssetDatabase.GetAssetPath(t)));
                Assert.Less(png.GetPixel(0, 0).a, 0.05f, n + ": transparent corner");
                int opaque = png.GetPixels().Count(c => c.a > 0.5f); Assert.Greater(opaque, png.width * png.height / 20, n + ": has artwork");
                Object.DestroyImmediate(png);
            }
            var fr = asset.Get("flag_fr"); var img = new Texture2D(2, 2); img.LoadImage(System.IO.File.ReadAllBytes(AssetDatabase.GetAssetPath(fr)));
            Assert.Greater(img.GetPixelBilinear(0.2f, 0.5f).b, 0.5f, "French flag: blue left"); Assert.Greater(img.GetPixelBilinear(0.8f, 0.5f).r, 0.8f, "red right");
            Object.DestroyImmediate(img);
        }
    }
}
