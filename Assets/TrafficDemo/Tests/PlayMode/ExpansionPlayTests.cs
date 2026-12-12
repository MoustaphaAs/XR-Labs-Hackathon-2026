using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using RI = RoadIncidents;

namespace TrafficDemo.Tests
{
    // The expansion inside the real city scene, driven through the in-world menu and the desktop rehearsal body (the same
    // gesture recognizer as live input). Synthetic input: nothing here says anything about the headset or the trackers.
    public class ExpansionPlayTests
    {
        TrafficDemoRunner r; GameDirector d;

        IEnumerator Load()
        {
            Loc.Current = Loc.Lang.EN;
            SceneManager.LoadScene("RoadPoliceCity");
            yield return null; yield return null; yield return null;
            r = Object.FindFirstObjectByType<TrafficDemoRunner>(); d = Object.FindFirstObjectByType<GameDirector>();
            Assert.IsNotNull(r); Assert.IsNotNull(d); Assert.IsNotNull(d.incidents, "incident session wired"); Assert.IsNotNull(d.weather, "weather wired");
            r.enabled = false; // the test advances the simulation itself, one 20 ms step at a time
        }
        void Run(float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) r.StepOnce(0.02f, false); }
        IEnumerator RunUntilResult(float max) { for (float t = 0; t < max && d.State == GameState.Playing; t += 0.5f) { Run(0.5f); yield return null; } }
        void Press(string id) { var b = d.menu.Buttons.FirstOrDefault(x => x.Id == id); Assert.IsNotNull(b, $"menu button '{id}' on page '{d.Page}'"); b.OnClick(); }
        void Teardown() { r.CloseLogs(); }
        int ActivePieces() => Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Count(t => t.name == "Breakaway" && t.gameObject.activeInHierarchy);
        int PlayingSirens() => Object.FindObjectsByType<AudioSource>(FindObjectsSortMode.None).Count(a => a.isPlaying && a.clip && a.clip.name == "Siren");

        IEnumerator Gesture(System.Action pose, float hold, float after = 0.4f) { pose(); Run(hold); r.Synth.Neutral(); Run(after); yield return null; }

        [UnityTest] public IEnumerator Training_Distracted_FailsWithoutAction_ClearsWithWhistle_RetryLeavesNothing()
        {
            yield return Load();
            Press("training"); Assert.AreEqual("training", d.Page);
            Press("inc_Distracted");
            Assert.AreEqual(GameMode.Training, d.Mode); Assert.AreEqual(GameState.Playing, d.State); Assert.IsNotNull(d.Proxy); Assert.IsTrue(d.Proxy.External);
            Assert.AreEqual(0, r.Sim.Vehicles.Count(v => !v.External), "ordinary spawning suspended");
            Assert.That(d.CurrentWarning(), Does.Contain("GET READY"));
            Run(GameDirector.IncidentReadySeconds + 0.1f);
            Assert.That(d.CurrentWarning(), Does.Contain("DISTRACTED"), "approach warning (HUD and jury screen)");
            int finished0 = d.IncidentFinishedCount;
            yield return RunUntilResult(15f);
            Assert.AreEqual(GameState.Results, d.State); Assert.AreEqual(RI.Result.DistractedCrash, d.Session.EndCause); Assert.AreEqual("results", d.Page);
            Assert.AreEqual(finished0 + 1, d.IncidentFinishedCount, "one terminal event");
            Assert.IsTrue(r.Paused, "simulation frozen on the result");
            Assert.Greater(ActivePieces(), 0, "the two vehicles broke apart");
            Assert.That(d.menu.Buttons.Select(b => b.Id), Is.SupersetOf(new[] { "retry", "menu" }));
            double frozen = d.incidents.Model.Elapsed; Run(2f); Assert.AreEqual(frozen, d.incidents.Model.Elapsed);
            for (int i = 0; i < 60; i++) yield return null; // pieces animate on unscaled time

            for (int retry = 0; retry < 3; retry++)
            {
                Press("retry");
                Assert.AreEqual(0, ActivePieces(), "retry clears the fragments"); Assert.AreEqual(GameState.Playing, d.State); Assert.IsNull(r.Control.SelectedId);
                Assert.AreEqual(1, r.Sim.Vehicles.Count(v => v.External), "one stand-in, no leftovers");
                if (retry < 2) yield return RunUntilResult(15f);
            }
            Run(GameDirector.IncidentReadySeconds + 1.0f);
            yield return Gesture(() => r.Synth.Right = SynthArm.Whistle, 0.6f);
            yield return RunUntilResult(25f);
            Assert.AreEqual(RI.Result.Clear, d.Session.EndCause, "whistle in time: the driver brakes"); Assert.IsTrue(d.Session.Won);
            Assert.AreEqual(0, ActivePieces());
            Press("menu");
            Assert.IsNull(d.incidents.Model); Assert.IsNull(d.Proxy); Assert.AreEqual(GameState.Menu, d.State);
            Teardown();
        }

        [UnityTest] public IEnumerator Training_EarlyRelease_BeckonWhileTruckCrosses_Crashes_PatientBeckon_Clears()
        {
            yield return Load();
            d.StartTraining(RI.Exercise.EarlyRelease);
            Assert.That(d.CurrentWarning(), Does.Contain("GET READY"));
            r.PointAt(d.Proxy); Run(0.9f);                 // during the get-ready phase: counts from time zero
            Assert.AreEqual(d.Proxy.Id, r.Control.SelectedId, "pointing selected the blue car");
            r.Pipeline.Beckon(); Run(1.3f); r.Synth.Neutral();
            yield return RunUntilResult(15f);
            Assert.AreEqual(RI.Result.EarlyReleaseCrash, d.Session.EndCause); Assert.Greater(ActivePieces(), 0);
            float t0 = Time.realtimeSinceStartup; while (Time.realtimeSinceStartup - t0 < 2f) yield return null; // pieces settle on unscaled time
            var head = r.rigCamera.transform.position; head.y = 0;
            foreach (var t in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(t => t.name == "Breakaway" && t.gameObject.activeInHierarchy))
            { var p = t.position; p.y = 0; Assert.GreaterOrEqual((p - head).magnitude, 3.9f, "debris never reaches the player"); }

            Press("retry");
            Run(GameDirector.IncidentReadySeconds + 11f);
            r.PointAt(d.Proxy); Run(0.9f); Assert.AreEqual(d.Proxy.Id, r.Control.SelectedId);
            r.Pipeline.Beckon(); Run(1.3f); r.Synth.Neutral();
            yield return RunUntilResult(20f);
            Assert.AreEqual(RI.Result.Clear, d.Session.EndCause, "released after the truck's rear cleared");
            Teardown();
        }

        [UnityTest] public IEnumerator Training_Emergency_Blocked5s_NoBreakup_StopThenBeckon_Clears_PauseExcluded()
        {
            yield return Load();
            Press("training"); Press("inc_Emergency");
            Run(GameDirector.IncidentReadySeconds); Assert.AreEqual(0, d.incidents.Model.Elapsed, "the clock starts after get ready");
            Run(1f);
            Assert.That(d.CurrentWarning(), Does.Contain("AMBULANCE"));
            Assert.AreEqual(1, PlayingSirens(), "positional siren on approach");
            for (int i = 0; i < 200 && d.incidents.Model.Wait.Seconds <= 0; i++) Run(0.02f);
            double w0 = d.incidents.Model.Wait.Seconds; Assert.Greater(w0, 0);
            d.Pause(); Run(3f); Assert.AreEqual(w0, d.incidents.Model.Wait.Seconds, "menus and pause never count"); d.Resume();
            Assert.That(d.CurrentWarning(), Does.Contain("BLOCKED"));
            yield return RunUntilResult(10f);
            Assert.AreEqual(RI.Result.EmergencyBlocked, d.Session.EndCause); Assert.AreEqual(5.0, d.incidents.Model.Wait.Seconds, 1e-6);
            Assert.AreEqual(0, ActivePieces(), "a timeout never breaks the ambulance apart"); Assert.AreEqual(0, PlayingSirens(), "siren stopped on loss");

            Press("retry");
            Run(GameDirector.IncidentReadySeconds + 1.2f);
            yield return Gesture(() => r.Synth.Right = SynthArm.Up, 1.0f);          // general stop: holds the conflicting road
            Assert.IsTrue(d.incidents.Model.OthersHeld);
            for (int i = 0; i < 200 && !d.Proxy.Waiting; i++) Run(0.02f);
            r.PointAt(d.Proxy); Run(0.9f); Assert.AreEqual(d.Proxy.Id, r.Control.SelectedId, "the ambulance is selected");
            r.Pipeline.Beckon(); Run(1.3f); r.Synth.Neutral();
            yield return RunUntilResult(20f);
            Assert.AreEqual(RI.Result.Clear, d.Session.EndCause); Assert.Less(d.incidents.Model.Wait.Seconds, 5.0);
            Assert.AreEqual(0, PlayingSirens(), "siren off after clearance");
            Press("menu"); Assert.AreEqual(0, PlayingSirens());
            Teardown();
        }

        [UnityTest] public IEnumerator Weather_AllFive_FromTheMenu_LocalisedResults()
        {
            yield return Load();
            foreach (var w in new[] { RI.Weather.Sunny, RI.Weather.Cloudy, RI.Weather.Fog, RI.Weather.Rain, RI.Weather.Snow })
            {
                Press("w_" + w);
                for (int i = 0; i < 20; i++) yield return null;
                Assert.AreEqual(w, d.weather.Current); Assert.AreEqual(w, d.CurrentWeather);
                Assert.IsTrue(RenderSettings.fog); Assert.GreaterOrEqual(RenderSettings.fogDensity, d.weather.densityFloor * 0.9f, "the cut edge of the city stays hidden");
                var ps = d.weather.GetComponentInChildren<ParticleSystem>();
                Assert.AreEqual(w == RI.Weather.Rain || w == RI.Weather.Snow, ps.isPlaying, $"precipitation for {w}");
                Assert.Less(Vector4.Distance(r.rigCamera.backgroundColor, r.spectatorCamera.backgroundColor), 0.02f, "same sky in both views (one frame apart)");
            }
            var clouds = Object.FindFirstObjectByType<SkyClouds>(); Assert.IsNotNull(clouds);
            Press("w_Cloudy"); float t0 = Time.realtimeSinceStartup; while (Time.realtimeSinceStartup - t0 < 2.5f) yield return null;
            Assert.Greater(clouds.Cover, 0.6f, "visible cloud cover");
            Press("w_Sunny");
            d.StartTraining(RI.Exercise.Emergency); yield return RunUntilResult(12f);
            foreach (var (lang, word) in new[] { (Loc.Lang.FR, "Ambulance bloquée"), (Loc.Lang.NL, "Ambulance 5 seconden"), (Loc.Lang.EN, "Ambulance blocked") })
            {
                Loc.Current = lang; yield return null;
                Assert.IsTrue(d.menu.GetComponentsInChildren<TextMesh>().Any(t => t.text.Contains(word)), $"debrief title in {lang}");
            }
            Teardown();
        }

        // -testFilter CaptureExpansion (needs a GPU): colour scene, incident screens, weather. Synthetic input, desktop render.
        [UnityTest, Explicit, Category("Capture")] public IEnumerator CaptureExpansion()
        {
            yield return Load();
            var spec = r.spectatorCamera.GetComponent<SpectatorView>();
            string dir = System.IO.Path.GetFullPath("Logs/TrafficDemo/photos"); System.IO.Directory.CreateDirectory(dir);
            IEnumerator Shot(string name, SpectatorView.View view)
            {
                r.RefreshVisuals(); spec.Set(view); for (int i = 0; i < 3; i++) yield return null; spec.Snap(); yield return null;
                var cam = r.spectatorCamera; var rt = new RenderTexture(1600, 900, 24); cam.targetTexture = rt; cam.Render();
                RenderTexture.active = rt; var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".png"), tex.EncodeToPNG()); RenderTexture.active = null; cam.targetTexture = null;
            }
            IEnumerator Settle(float s) { float t0 = Time.realtimeSinceStartup; while (Time.realtimeSinceStartup - t0 < s) yield return null; }
            yield return Settle(1f);
            yield return Shot("exp_menu", SpectatorView.View.Eyes);
            Press("training"); yield return Shot("exp_training_menu", SpectatorView.View.Eyes);
            Press("inc_Emergency"); Run(GameDirector.IncidentReadySeconds + 3.6f); yield return Settle(0.3f);
            yield return Shot("exp_emergency_blocked", SpectatorView.View.Overview);
            yield return RunUntilResult(10f); yield return Shot("exp_result_emergency", SpectatorView.View.Eyes);
            d.StartTraining(RI.Exercise.EarlyRelease); Run(0.4f); r.PointAt(d.Proxy); Run(0.9f); r.Pipeline.Beckon(); Run(1.3f); r.Synth.Neutral();
            yield return RunUntilResult(15f); yield return Settle(0.4f);
            yield return Shot("exp_crash_pieces", SpectatorView.View.Overview);
            yield return Shot("exp_result_early_release", SpectatorView.View.Eyes);
            Press("menu"); Press("w_Rain"); Press("timer"); Press("Medium");
            r.Scheduler.RequestEmergency(); Run(40f); yield return Settle(0.5f);
            yield return Shot("exp_timer_rain_overview", SpectatorView.View.Overview);
            yield return Shot("exp_timer_rain_topdown", SpectatorView.View.TopDown);
            d.SetWeather(RI.Weather.Snow); Run(6f); yield return Settle(1.5f);
            yield return Shot("exp_snow_officer", SpectatorView.View.Officer);
            d.SetWeather(RI.Weather.Fog); yield return Settle(1.5f); yield return Shot("exp_fog_eyes", SpectatorView.View.Eyes);
            d.SetWeather(RI.Weather.Cloudy); yield return Settle(2.5f); yield return Shot("exp_cloudy_overview", SpectatorView.View.Overview);
            d.SetWeather(RI.Weather.Sunny); yield return Settle(2f); yield return Shot("exp_sunny_officer", SpectatorView.View.Officer);
            Teardown();
        }

        [UnityTest] public IEnumerator VehicleView_Indicators_AmbulanceLampsAndSiren()
        {
            yield return Load();
            var go = new GameObject("view test"); var v = go.AddComponent<RI.VehicleView>(); v.litTemplate = r.paintTemplate; v.Build(RI.VehicleClass.Ambulance, Color.white);
            var lamps = go.GetComponentsInChildren<Transform>(true).Where(t => t.name == "Indicator").ToArray();
            Assert.AreEqual(4, lamps.Length);
            v.Signals(RI.Turn.Left, true, true, 0.1);
            Assert.AreEqual(2, lamps.Count(t => t.gameObject.activeSelf), "front and rear amber lamps on the left side only");
            Assert.IsTrue(lamps.Where(t => t.gameObject.activeSelf).All(t => t.localPosition.x < 0));
            Assert.AreEqual(1, PlayingSirens());
            v.Signals(RI.Turn.Left, false, false, 0.5); Assert.AreEqual(0, lamps.Count(t => t.gameObject.activeSelf)); Assert.AreEqual(0, PlayingSirens());
            v.Signals(RI.Turn.Right, true, false, 0.1); Assert.IsTrue(lamps.Where(t => t.gameObject.activeSelf).All(t => t.localPosition.x > 0));
            v.StopSounds(); Object.Destroy(go);
            Teardown();
        }

        [UnityTest] public IEnumerator TimerRun_TurningTraffic_AmbulanceOnDemand_LongRun_NoDuplicateSirens_ColourRestored()
        {
            yield return Load();
            // full colour: city materials at saturation 1 and the officer's baked uniform colour
            var cityMat = Object.FindObjectsByType<MeshRenderer>(FindObjectsSortMode.None).Select(m => m.sharedMaterial).First(m => m && m.shader.name == "TrafficDemo/Mono" && m.mainTexture);
            Assert.AreEqual(1f, cityMat.GetFloat("_Saturation"));
            var vest = d.thirdPerson.GetComponentsInChildren<Renderer>().SelectMany(x => x.sharedMaterials).FirstOrDefault(m => m && m.name == "Officer_Vest");
            Assert.IsNotNull(vest); var px = ((Texture2D)vest.mainTexture).GetPixel(0, 0); Assert.Greater(px.r, px.b + 0.3f, "hi-vis yellow vest, not grey");
            Press("timer"); Press("Easy");
            Assert.Greater(r.Sim.Cfg.turnShare, 0f); Assert.IsTrue(r.Sim.Cfg.releaseTrustsOfficer);
            r.Scheduler.RequestEmergency();
            int maxSirens = 0, maxAmb = 0; bool sawTurnBlinking = false, sawCurve = false;
            for (int k = 0; k < 160 && d.State == GameState.Playing; k++)
            {
                Run(0.5f); yield return null;
                maxSirens = Mathf.Max(maxSirens, PlayingSirens()); maxAmb = Mathf.Max(maxAmb, r.Sim.Vehicles.Count(v => v.Emergency && v.Phase != VehiclePhase.Cleared));
                foreach (var v in r.Sim.Vehicles)
                {
                    if (v.Turn != RI.Turn.Straight && r.Sim.Blinking(v)) sawTurnBlinking = true;
                    if (v.Turn != RI.Turn.Straight && v.Phase == VehiclePhase.Entered && Mathf.Abs(Mathf.DeltaAngle(r.Sim.YawOf(v), Compass.YawOf(Compass.TravelDir(v.From)))) > 20f) sawCurve = true;
                }
                if (d.Session.EmergencyId != null && d.Session.EmergencySeconds > 3.5 && d.State == GameState.Playing)
                {   // keep the run going: release the waiting ambulance the way a player would (point + beckon)
                    var a = r.Sim.Find(d.Session.EmergencyId); if (a != null && a.Waiting && r.Sim.LeadOf(a.From) == a) { r.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), r.Sim.Time, r.Sim); Run(0.6f); r.PointAt(a); Run(0.9f); r.Pipeline.Beckon(); Run(1.3f); r.Synth.Neutral();
                        r.Control.Apply(Order.Of(OrderKind.Directional, "test", Axis.NorthSouth), r.Sim.Time, r.Sim); } // Update 3: open a road again (a held general stop now ends the run after 5 s)
                }
                Assert.Less(r.Sim.Vehicles.Count, 60, "no trapped or leaking vehicles");
            }
            Assert.LessOrEqual(maxAmb, 1); Assert.LessOrEqual(maxSirens, 1, "never two sirens");
            Assert.IsTrue(sawTurnBlinking, "turning cars flash their indicators"); Assert.IsTrue(sawCurve, "cars follow curved paths through the junction");
            if (d.State == GameState.Results && d.Session.EndCause == RI.Result.Running) CollectionAssert.Contains(new[] { "end_time", "end_gridlock", "end_spawn" }, d.Session.EndKey);
            if (d.State == GameState.Playing) d.Pause();
            Press("menu");
            Assert.AreEqual(0, PlayingSirens()); Assert.AreEqual(0, ActivePieces(), "fragments cleared on return to the menu");
            Teardown();
        }
    }
}
