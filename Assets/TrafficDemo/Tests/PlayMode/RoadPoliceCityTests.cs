using System.Collections;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TrafficDemo.Tests
{
    // The game scene in the real city: menu first, traffic frozen; modes start from the world menu; pause/resume/return work.
    public class RoadPoliceCityTests
    {
        TrafficDemoRunner r; GameDirector d;

        IEnumerator Load()
        {
            Loc.Current = Loc.Lang.EN;
            SceneManager.LoadScene("RoadPoliceCity");
            yield return null; yield return null; yield return null;
            r = Object.FindFirstObjectByType<TrafficDemoRunner>(); d = Object.FindFirstObjectByType<GameDirector>();
            Assert.IsNotNull(r); Assert.IsNotNull(d);
        }
        void Run(float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) r.StepOnce(0.02f, false); }
        void Press(string id) { var b = d.menu.Buttons.FirstOrDefault(x => x.Id == id); Assert.IsNotNull(b, $"menu button '{id}' on page '{d.Page}'"); b.OnClick(); }

        [UnityTest] public IEnumerator Menu_IsShown_TrafficFrozen_ThenTimedRunScoresAndPauses()
        {
            yield return Load();
            Assert.AreEqual(GameState.Menu, d.State); Assert.AreEqual("main", d.Page); Assert.IsTrue(d.menu.gameObject.activeSelf);
            Assert.IsTrue(r.Paused); Assert.IsTrue(r.monochrome);
            Assert.That(d.menu.Buttons.Select(b => b.Id), Is.SupersetOf(new[] { "tutorial", "endless", "timer", "demo", "en", "fr", "nl" }));
            double t0 = r.Sim.Time; var pos = r.Sim.Vehicles.Select(v => v.S).ToArray();
            Run(2f);
            Assert.AreEqual(t0, r.Sim.Time, "traffic must be frozen in the menu");
            CollectionAssert.AreEqual(pos, r.Sim.Vehicles.Select(v => v.S).ToArray());
            Assert.AreEqual(16.6f, r.Sim.Cfg.spawnDistance - r.Sim.StopLineS, 0.01f, "city stop bar 16.6 m from the centre, before the zebra");

            Press("timer"); Assert.AreEqual("difficulty", d.Page);
            Press("Easy");
            Assert.AreEqual(GameState.Playing, d.State); Assert.AreEqual(GameMode.Timed, d.Mode); Assert.IsFalse(r.Paused);
            Assert.IsFalse(d.menu.gameObject.activeSelf);
            Assert.IsFalse(r.sim.courtesyEnabled, "the 10 s courtesy rule is rehearsal-only");
            Run(45f);
            Assert.That(d.Session.Cleared, Is.GreaterThan(3), "cars must spawn, cross and score");
            Assert.That(d.Session.Score, Is.EqualTo(d.Session.Cleared * 100 + d.Session.Trucks * 50));
            Assert.That(d.Session.TimeLeft, Is.EqualTo(180 - 45).Within(0.2));

            r.Synth.Right = SynthArm.Up; Run(1.5f); r.Synth.Right = SynthArm.Down; Run(0.2f);
            Assert.AreEqual(PolicyMode.GeneralStop, r.Control.Policy.Mode);

            d.Pause();
            Assert.AreEqual(GameState.Paused, d.State); Assert.AreEqual("pause", d.Page); Assert.IsTrue(r.Paused);
            double tp = r.Sim.Time; double left = d.Session.TimeLeft; Run(3f);
            Assert.AreEqual(tp, r.Sim.Time); Assert.AreEqual(left, d.Session.TimeLeft);
            Press("resume"); Assert.AreEqual(GameState.Playing, d.State); Run(1f);
            Assert.That(d.Session.TimeLeft, Is.LessThan(left));

            d.Pause(); Press("menu");
            Assert.AreEqual(GameState.Menu, d.State); Assert.AreEqual("main", d.Page); Assert.IsTrue(r.Paused); Assert.AreEqual(GameMode.None, d.Mode);
            r.enabled = false; r.CloseLogs();
        }

        [UnityTest] public IEnumerator Language_SwitchesMenuText_EN_FR_NL()
        {
            yield return Load();
            string title() => d.menu.Buttons.First(b => b.Id == "tutorial").Text.text;
            Assert.AreEqual(Loc.T("menu_tutorial"), title());
            Press("fr"); yield return null; string fr = title();
            Press("nl"); yield return null; string nl = title();
            Press("en"); yield return null;
            Assert.AreNotEqual(fr, nl); Assert.AreNotEqual(fr, title());
            Assert.IsTrue(d.menu.Buttons.First(b => b.Id == "en").Selected);
            r.enabled = false; r.CloseLogs();
        }

        [UnityTest] public IEnumerator Tutorial_WhistleLesson_CountsThreeReps_ThenAdvances()
        {
            yield return Load();
            Press("tutorial");
            Assert.AreEqual(GameMode.Tutorial, d.Mode); Assert.AreEqual(TutorialController.Lesson.Whistle, d.Tutorial.Current);
            Assert.IsTrue(d.ghost.gameObject.activeSelf, "ghost officer demonstrates the lesson");
            for (int i = 0; i < 3; i++) { r.Synth.Right = SynthArm.Whistle; Run(0.6f); r.Synth.Right = SynthArm.Down; Run(0.6f); }
            Assert.AreEqual(TutorialController.Lesson.VerticalStop, d.Tutorial.Current);
            Assert.That(d.TutorialText(), Does.Contain("2"));
            for (int i = 0; i < 3; i++) { r.Synth.Right = SynthArm.Up; Run(1.3f); r.Synth.Right = SynthArm.Down; Run(0.3f); r.ReturnToNormal(); Run(0.3f); }
            Assert.AreEqual(TutorialController.Lesson.Horizontal, d.Tutorial.Current);
            r.enabled = false; r.CloseLogs();
        }

        [UnityTest] public IEnumerator SponsorDemo_KeepsRehearsalBehaviour()
        {
            yield return Load();
            Press("demo");
            Assert.AreEqual(GameMode.SponsorDemo, d.Mode);
            Assert.IsTrue(r.sim.courtesyEnabled);
            Assert.IsFalse(d.Session.HasLosses, "the sponsor demo has no game over");
            Assert.That(r.Sim.Vehicles.Count, Is.GreaterThan(0), "six-beat staging spawns its cars");
            Run(5f);
            r.enabled = false; r.CloseLogs();
        }

        [UnityTest] public IEnumerator LightScene_Loads_ForTheHeadset()
        {
            SceneManager.LoadScene("RoadPoliceCity_Light");
            yield return null; yield return null;
            Assert.IsNotNull(Object.FindFirstObjectByType<GameDirector>());
            Assert.IsNotNull(GameObject.Find("City (light)"));
            var lr = Object.FindFirstObjectByType<TrafficDemoRunner>(); lr.enabled = false; lr.CloseLogs();
        }

        // Screenshots for visual inspection: -testFilter RoadPoliceCityCapture (needs a GPU; not part of the normal run).
        [UnityTest, Explicit, Category("Capture")] public IEnumerator RoadPoliceCityCapture()
        {
            yield return Load();
            var spec = r.spectatorCamera.GetComponent<SpectatorView>();
            string dir = Path.GetFullPath("Logs/TrafficDemo/photos"); Directory.CreateDirectory(dir);
            IEnumerator Shot(string name, SpectatorView.View v)
            {
                spec.Set(v); yield return null; spec.Snap(); yield return null; // no WaitForEndOfFrame: it never fires in -batchmode
                var cam = r.spectatorCamera; var rt = new RenderTexture(1600, 900, 24); cam.targetTexture = rt; cam.Render();
                RenderTexture.active = rt; var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply();
                File.WriteAllBytes(Path.Combine(dir, name + ".png"), tex.EncodeToPNG()); RenderTexture.active = null; cam.targetTexture = null;
            }
            yield return Shot("game_menu_eyes", SpectatorView.View.Eyes);
            Press("timer"); yield return Shot("game_menu_difficulty", SpectatorView.View.Eyes);
            Press("Hard"); r.enabled = false;
            for (int k = 0; k < 60; k++) { Run(0.5f); yield return null; }
            r.enabled = true; yield return null;
            yield return Shot("game_play_overview", SpectatorView.View.Overview);
            yield return Shot("game_play_behind", SpectatorView.View.Officer);
            yield return Shot("game_play_topdown", SpectatorView.View.TopDown);
            yield return Shot("game_play_eyes", SpectatorView.View.Eyes);
            r.Synth.Right = SynthArm.Up; r.enabled = false; Run(1.5f); r.Synth.Right = SynthArm.Down; Run(6f); r.enabled = true; yield return null;
            yield return Shot("game_play_stop", SpectatorView.View.Overview);
            d.Pause(); Press("menu"); Press("tutorial"); r.enabled = false; Run(4f); r.enabled = true;
            for (int k = 0; k < 40; k++) yield return null;
            yield return Shot("game_tutorial_eyes", SpectatorView.View.Eyes);
            yield return Shot("game_tutorial_behind", SpectatorView.View.Officer);
            d.Session.End(false, "end_gridlock", "North");
            yield return Shot("game_results", SpectatorView.View.Eyes);
            r.enabled = false; r.CloseLogs();
        }
    }
}
