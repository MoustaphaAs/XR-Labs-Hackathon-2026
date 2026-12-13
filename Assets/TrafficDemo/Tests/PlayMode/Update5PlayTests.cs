using System.Collections;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using RI = RoadIncidents;

namespace TrafficDemo.Tests
{
    // Update 5 in the real city scene: result / tutorial sounds, the timer, guided tutorial lessons with arrows, no compass labels.
    // Desktop simulation with the synthetic (rehearsal) body, not the headset.
    public class Update5PlayTests
    {
        TrafficDemoRunner r; GameDirector d;
        IEnumerator Load()
        {
            Loc.Current = Loc.Lang.EN;
            SceneManager.LoadScene("RoadPoliceCity");
            yield return null; yield return null; yield return null;
            r = Object.FindFirstObjectByType<TrafficDemoRunner>(); d = Object.FindFirstObjectByType<GameDirector>();
            Assert.IsNotNull(r); Assert.IsNotNull(d); r.enabled = false;
            d.SetWeather(RI.Weather.Sunny);
        }
        void Run(float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) r.StepOnce(0.02f, false); }
        void Press(string id) { var b = d.menu.Buttons.FirstOrDefault(x => x.Id == id); Assert.IsNotNull(b, $"menu button '{id}' on page '{d.Page}'"); b.OnClick(); }
        IEnumerator Frames(int n = 2) { for (int i = 0; i < n; i++) yield return null; }
        // advance simulation and let the director's per-frame logic (tutorial staging, guide, timer, sounds) run in between
        IEnumerator Play(float s) { for (float t = 0; t < s; t += 0.1f) { Run(0.1f); yield return null; } }

        [UnityTest] public IEnumerator Sounds_GameOverOnce_NoVictoryAfterFailure_ResetOnRestart_AmbienceDucked()
        {
            yield return Load();
            Assert.IsNotNull(d.gameOverClip); Assert.IsNotNull(d.victoryClip); Assert.IsNotNull(d.repClip); Assert.IsNotNull(d.lessonClip); Assert.IsNotNull(d.tickClip);
            Press("timer"); Press("Easy"); yield return Frames();
            int over = d.GameOverSoundsPlayed, win = d.VictorySoundsPlayed;
            d.Session.End(false, "end_gridlock", "North");
            d.Session.End(false, "end_spawn", "North");          // a second loss in the same run
            d.Session.TimeLeft = 0; Run(0.1f);                    // and the clock running out after it
            d.Session.End(true, "end_time", "");
            yield return Frames();
            Assert.AreEqual(over + 1, d.GameOverSoundsPlayed, "exactly one game-over sound");
            Assert.AreEqual(win, d.VictorySoundsPlayed, "no victory after a failure");
            Assert.AreEqual("results", d.Page);
            Assert.AreEqual(d.resultAmbienceLevel, d.weather.Duck, 1e-4f, "street ambience lowered under the result screen");
            Time.timeScale = 0f; d.Restart(); yield return Frames(); Time.timeScale = 1f;
            Assert.AreEqual(1f, d.weather.Duck, 1e-4f, "restart restores the ambience");
            d.Session.End(false, "end_gridlock", "East"); yield return Frames();
            Assert.AreEqual(over + 2, d.GameOverSoundsPlayed, "a new run plays its own result sound");
            d.ReturnToMenu(); yield return Frames(); Assert.AreEqual(1f, d.weather.Duck, 1e-4f);
            r.CloseLogs();
        }

        [UnityTest] public IEnumerator Timer_BigMmSs_ColoursTicksPauseVictoryOnce()
        {
            yield return Load();
            Press("timer"); Press("Medium"); yield return Frames();
            Assert.IsTrue(d.Timer.gameObject.activeSelf, "timer shown in Timer mode");
            Assert.AreEqual("03:00", d.Timer.Text);
            Assert.AreEqual(8, d.Timer.gameObject.layer, "first-person view layer");
            d.Session.TimeLeft = 165; yield return Frames();
            Assert.AreEqual("02:45", d.Timer.Text); Assert.AreEqual(TimerDisplay.White, d.Timer.Colour);
            d.Session.TimeLeft = 25; yield return Frames(); Assert.AreEqual(TimerDisplay.Amber, d.Timer.Colour);
            // above head height, in front of the view, not on the road
            Assert.Greater(d.Timer.transform.position.y, 1.9f, "sits above eye level, clear of the road");
            int ticks = d.TicksPlayed;
            d.Session.TimeLeft = 10.3; yield return Frames(); Assert.AreEqual(ticks, d.TicksPlayed, "no tick above 10 s");
            Run(0.4f); yield return Frames(); Assert.AreEqual(ticks + 1, d.TicksPlayed, "tick at 10");
            Assert.AreEqual("00:10", d.Timer.Text); Assert.AreEqual(TimerDisplay.Red, d.Timer.Colour);
            Run(1.0f); yield return Frames(); Assert.AreEqual(ticks + 2, d.TicksPlayed, "tick at 9");
            double left = d.Session.TimeLeft;
            d.Pause(); yield return Frames(3);
            Assert.IsFalse(d.Timer.gameObject.activeSelf, "hidden behind the pause menu");
            Assert.AreEqual(left, d.Session.TimeLeft, 1e-6, "paused: the clock does not run");
            d.Resume(); yield return Frames(); Assert.AreEqual(ticks + 2, d.TicksPlayed, "resume does not repeat a second");
            int win = d.VictorySoundsPlayed, over = d.GameOverSoundsPlayed;
            d.Session.TimeLeft = 0.05; Run(0.1f); yield return Frames();
            Assert.AreEqual(GameState.Results, d.State); Assert.IsTrue(d.Session.Won);
            Assert.AreEqual(win + 1, d.VictorySoundsPlayed, "victory at 00:00"); Assert.AreEqual(over, d.GameOverSoundsPlayed);
            Assert.IsFalse(d.Timer.gameObject.activeSelf);
            d.Restart(); yield return Frames(); Assert.AreEqual("03:00", d.Timer.Text, "restart resets the clock");
            r.CloseLogs();
        }

        [UnityTest] public IEnumerator Tutorial_RepAndLessonSounds_GuidedDistracted_ArrowFollowsTheHead()
        {
            yield return Load();
            Press("tutorial"); yield return Frames();
            int rep = d.RepSoundsPlayed, lesson = d.LessonSoundsPlayed;
            for (int i = 0; i < 3; i++) d.Tutorial.OnOrder(Order.Of(OrderKind.Whistle, "test"), true);
            Assert.AreEqual(rep + 2, d.RepSoundsPlayed, "one subtle sound per repetition");
            Assert.AreEqual(lesson + 1, d.LessonSoundsPlayed, "a stronger sound for the completed lesson");
            Assert.IsFalse(d.Guide.Active, "no arrows in the ordinary lessons");
            while (d.Tutorial.Current != TutorialController.Lesson.DistractedGuided) d.Tutorial.Skip();
            r.Synth.Neutral(); r.Synth.BodyYaw = 0; Run(0.2f);
            yield return Play(2.0f);
            var car = d.GuidedTarget;
            Assert.IsNotNull(car, "a distracted car was sent"); Assert.IsTrue(car.Distracted);
            Assert.AreEqual(Approach.South, car.From, "it comes from the road behind the officer");
            Assert.IsTrue(car.RunningStop, "it missed the general stop");
            Assert.AreEqual(car.Id, d.Guide.TargetId, "the arrow targets the actual distracted car");
            Assert.That(d.Guide.LastCue, Is.EqualTo(TutorialGuide.Cue.Left).Or.EqualTo(TutorialGuide.Cue.Right), "behind: turn left or right");
            Assert.IsTrue(d.Guide.EdgeArrowShown); Assert.IsFalse(d.Guide.AboveArrowShown);
            Assert.That(d.Guide.InstructionText.Replace("\n", " "), Does.Contain("Bring your hand to your mouth to whistle."));
            r.Synth.HeadYawOffset = 90; Run(0.06f); yield return Frames();
            Assert.AreEqual(TutorialGuide.Cue.Right, d.Guide.LastCue, "looking east: turn right");
            r.Synth.HeadYawOffset = 180; Run(0.06f); yield return Frames();
            Assert.AreEqual(TutorialGuide.Cue.Visible, d.Guide.LastCue, "looking at it");
            Assert.IsTrue(d.Guide.AboveArrowShown, "arrow above the car once visible"); Assert.IsFalse(d.Guide.EdgeArrowShown);
            r.Synth.HeadYawOffset = 270; Run(0.06f); yield return Frames();
            Assert.AreEqual(TutorialGuide.Cue.Left, d.Guide.LastCue);
            r.Synth.HeadYawOffset = 360; Run(0.06f); yield return Frames();
            Assert.That(d.Guide.LastCue, Is.EqualTo(TutorialGuide.Cue.Left).Or.EqualTo(TutorialGuide.Cue.Right));
            r.Synth.HeadYawOffset = 180; Run(0.06f); yield return Frames();
            lesson = d.LessonSoundsPlayed;
            r.Synth.Right = SynthArm.Whistle; Run(0.6f); r.Synth.Neutral(); yield return Frames();
            Assert.IsFalse(car.Distracted, "the whistle woke the driver");
            Assert.AreEqual(TutorialController.Lesson.AmbulanceGuided, d.Tutorial.Current);
            Assert.AreEqual(lesson + 1, d.LessonSoundsPlayed);
            Assert.AreNotEqual(car.Id, d.Guide.TargetId ?? "", "the distracted-car guidance is gone");
            r.CloseLogs();
        }

        [UnityTest] public IEnumerator Tutorial_GuidedAmbulance_ArrowAndSiren_VictoryWhenItPasses()
        {
            yield return Load();
            Press("tutorial"); yield return Frames();
            while (d.Tutorial.Current != TutorialController.Lesson.AmbulanceGuided) d.Tutorial.Skip();
            r.Synth.Neutral(); r.Synth.BodyYaw = 0; r.Synth.HeadYawOffset = 90; Run(0.2f);
            yield return Play(1.5f);
            var amb = d.GuidedTarget;
            Assert.IsNotNull(amb); Assert.IsTrue(amb.Emergency, "the guided target is the ambulance");
            Assert.AreEqual(Approach.West, amb.From, "looking east: it comes from behind");
            Assert.AreEqual(amb.Id, d.Guide.TargetId);
            Assert.That(d.Guide.InstructionText.Replace("\n", " "), Does.Contain("Stop the other vehicles and give the ambulance priority."));
            yield return Play(3f);
            Assert.AreEqual(ApproachState.Stop, r.Control.Policy.StateFor(Approach.West, amb.Id), "its road is held");
            Assert.IsTrue(r.Sim.Vehicles.Contains(amb), "waiting at the line");
            r.Synth.HeadYawOffset = 180 + 90; Run(0.06f); yield return Frames();   // look west, at it
            Assert.AreEqual(TutorialGuide.Cue.Visible, d.Guide.LastCue); Assert.IsTrue(d.Guide.AboveArrowShown);
            int win = d.VictorySoundsPlayed;
            r.Control.Apply(Order.Of(OrderKind.Directional, "test", Axis.NorthSouth), r.Sim.Time, r.Sim);   // stop the others, open its road
            for (int i = 0; i < 300 && !d.Tutorial.Complete; i++) { Run(0.1f); yield return null; }
            Assert.IsTrue(d.Tutorial.Complete, "complete once the ambulance has passed");
            Assert.AreEqual(win + 1, d.VictorySoundsPlayed, "final tutorial victory, once");
            yield return Frames(); Assert.IsFalse(d.Guide.Active, "guidance removed");
            r.CloseLogs();
        }

        [UnityTest] public IEnumerator NoGuidanceArrows_InTimerEndlessOrIncidentTraining()
        {
            yield return Load();
            Press("timer"); Press("Hard"); yield return Frames();
            var sim = r.Sim;
            var car = sim.Spawn(Approach.South, VehicleProfile.Car(4.3f), 0, 0f, -1f, true);
            r.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), sim.Time, sim);
            yield return Play(1f); Assert.IsTrue(car.RunningStop);
            Assert.IsFalse(d.Guide.Active, "timer mode: no arrows");
            d.Pause(); Press("menu"); yield return Frames(); Press("endless"); yield return Frames();
            sim = r.Sim; var amb = sim.Spawn(Approach.South, VehicleProfile.FromClass(RI.VehicleClass.Ambulance, 0.5), -1, 0f, -1f);
            yield return Play(1f); Assert.IsFalse(d.Guide.Active, "endless: no arrows");
            d.Pause(); Press("menu"); yield return Frames();
            d.StartTraining(RI.Exercise.Distracted); yield return Play(4f);
            Assert.IsFalse(d.Guide.Active, "scored incident training: no arrows");
            d.ReturnToMenu(); d.StartTraining(RI.Exercise.Emergency); yield return Play(4f);
            Assert.IsFalse(d.Guide.Active);
            r.CloseLogs();
        }

        static readonly Regex Compass = new Regex(@"\b(NORTH|SOUTH|EAST|WEST|North|South|East|West|NORD|SUD|OUEST|NOORD|ZUID|OOST|N/S|E/W|[NESW]\d+)\b");

        [UnityTest] public IEnumerator Junction_HasNoCompassLabels_InGame()
        {
            yield return Load();
            Press("timer"); Press("Medium"); yield return Play(6f);
            var sim = r.Sim;
            sim.Spawn(Approach.North, VehicleProfile.FromClass(RI.VehicleClass.Ambulance, 0.5), -1, sim.StopLineS - 8f, 0f);
            r.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), sim.Time, sim);
            yield return Play(2f); r.RefreshVisuals(); yield return Frames();
            Assert.Greater(sim.Vehicles.Count, 2, "traffic on screen");
            var shown = Object.FindObjectsByType<TextMesh>(FindObjectsSortMode.None).Where(t => t.gameObject.activeInHierarchy && t.GetComponent<MeshRenderer>() && t.GetComponent<MeshRenderer>().enabled && t.text.Trim() != "").ToList();
            Assert.Greater(shown.Count, 3, "boards, labels and HUD are visible");
            foreach (var t in shown) Assert.IsFalse(Compass.IsMatch(t.text), $"'{t.name}' shows '{t.text}'");
            Assert.IsFalse(Compass.IsMatch(d.CurrentWarning()), d.CurrentWarning());
            r.CloseLogs();
        }

        [UnityTest] public IEnumerator EmergencyCountdown_ShowsRemainingSeconds_YellowThenRed()
        {
            yield return Load();
            Press("timer"); Press("Easy"); var sim = r.Sim;
            r.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), sim.Time, sim);
            var amb = sim.Spawn(Approach.South, VehicleProfile.FromClass(RI.VehicleClass.Ambulance, 0.5), -1, sim.StopLineS, 0f);
            Run(0.6f); r.RefreshVisuals(); yield return null;
            var badge = Object.FindObjectsByType<EmergencyBadge>(FindObjectsSortMode.None).First(b => b.gameObject.activeSelf && b.name == "Emergency countdown" && b.Text.Contains("EMERGENCY"));
            double remaining = RI.BlockedClock.Limit - amb.Clock.Seconds;
            Assert.AreEqual(remaining, badge.Remaining, 0.05);
            Assert.That(badge.Text, Does.Contain($"{badge.Remaining:0.0} s"), "shows the time left, not the time blocked");
            Assert.That(badge.Text, Does.Contain(ColorUtility.ToHtmlStringRGB(EmergencyBadge.Yellow)), "starts yellow");
            Run(3.6f); r.RefreshVisuals(); yield return null;
            Assert.That(badge.Text, Does.Contain(ColorUtility.ToHtmlStringRGB(EmergencyBadge.Red)), "red in the final seconds");
            Run(1.0f); yield return Frames();
            Assert.AreEqual("end_emergency", d.Session.EndKey, "the five-second rule is unchanged");
            r.CloseLogs();
        }

        // -testFilter CaptureUpdate5 (needs a GPU): screenshots for the report.
        [UnityTest, Explicit, Category("Capture")] public IEnumerator CaptureUpdate5()
        {
            yield return Load();
            var spec = r.spectatorCamera.GetComponent<SpectatorView>(); var cam = r.spectatorCamera;
            string dir = System.IO.Path.GetFullPath("Logs/TrafficDemo/photos"); System.IO.Directory.CreateDirectory(dir);
            void Png(string name)
            {
                var rt = new RenderTexture(1600, 900, 24); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
                var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".png"), tex.EncodeToPNG()); RenderTexture.active = null; cam.targetTexture = null;
            }
            IEnumerator View(string name, SpectatorView.View v) { spec.enabled = true; spec.Set(v); for (int i = 0; i < 3; i++) yield return null; spec.Snap(); yield return null; Png(name); }
            // timer
            Press("timer"); Press("Medium"); yield return Play(5f);
            d.Session.TimeLeft = 165; yield return Frames(3);
            yield return View("u5_timer", SpectatorView.View.Eyes);
            d.Session.TimeLeft = 8.4; yield return Frames(3);
            yield return View("u5_timer_final10", SpectatorView.View.Eyes);
            // junction without compass labels
            yield return View("u5_junction_no_labels", SpectatorView.View.Officer);
            yield return View("u5_junction_overview", SpectatorView.View.Overview);
            // emergency countdown
            var sim = r.Sim; r.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), sim.Time, sim);
            sim.Spawn(Approach.North, VehicleProfile.FromClass(RI.VehicleClass.Ambulance, 0.5), -1, sim.StopLineS - 2f, 0f);
            yield return Play(1.6f); r.RefreshVisuals();
            yield return View("u5_emergency_countdown", SpectatorView.View.Eyes);
            yield return View("u5_emergency_countdown_officer", SpectatorView.View.Officer);
            // tutorial UI and guided lessons
            d.Pause(); Press("menu"); yield return Frames(); Press("tutorial"); yield return Play(3f);
            yield return View("u5_tutorial_ui", SpectatorView.View.Eyes);
            while (d.Tutorial.Current != TutorialController.Lesson.DistractedGuided) d.Tutorial.Skip();
            r.Synth.Neutral(); r.Synth.BodyYaw = 0; r.Synth.HeadYawOffset = 0; yield return Play(2.2f);
            yield return View("u5_guide_distracted_turn", SpectatorView.View.Eyes);
            r.Synth.HeadYawOffset = 150; yield return Play(0.3f);
            yield return View("u5_guide_distracted_side", SpectatorView.View.Eyes);
            r.Synth.HeadYawOffset = 180; yield return Play(0.3f);
            yield return View("u5_guide_distracted_above", SpectatorView.View.Eyes);
            yield return View("u5_guide_distracted_officer", SpectatorView.View.Officer);
            d.Tutorial.Skip(); r.Synth.HeadYawOffset = 0; yield return Play(1.5f);
            yield return View("u5_guide_ambulance_turn", SpectatorView.View.Eyes);
            r.Synth.HeadYawOffset = 180; yield return Play(2.5f);
            yield return View("u5_guide_ambulance_above", SpectatorView.View.Eyes);
            r.enabled = false; r.CloseLogs();
        }
    }
}
