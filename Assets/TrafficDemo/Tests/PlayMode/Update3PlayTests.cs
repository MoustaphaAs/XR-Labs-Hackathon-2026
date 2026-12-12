using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using RI = RoadIncidents;

namespace TrafficDemo.Tests
{
    // Update 3 in the real city scene, driven through menus and the desktop rehearsal body. Synthetic input, not the headset.
    public class Update3PlayTests
    {
        TrafficDemoRunner r; GameDirector d;
        IEnumerator Load()
        {
            Loc.Current = Loc.Lang.EN;
            SceneManager.LoadScene("RoadPoliceCity");
            yield return null; yield return null; yield return null;
            r = Object.FindFirstObjectByType<TrafficDemoRunner>(); d = Object.FindFirstObjectByType<GameDirector>();
            Assert.IsNotNull(r); Assert.IsNotNull(d); r.enabled = false;
        }
        void Run(float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) r.StepOnce(0.02f, false); }
        void Press(string id) { var b = d.menu.Buttons.FirstOrDefault(x => x.Id == id); Assert.IsNotNull(b, $"menu button '{id}' on page '{d.Page}'"); b.OnClick(); }
        IEnumerator Wait(float s) { float t0 = Time.realtimeSinceStartup; while (Time.realtimeSinceStartup - t0 < s) yield return null; }
        bool MenuShows(string text) => d.menu.GetComponentsInChildren<TextMesh>().Any(t => t.text.Contains(text));

        [UnityTest] public IEnumerator Inaction_WarningThenWasted_RetryAndPractice()
        {
            yield return Load();
            Press("timer"); Press("Easy");
            var sim = r.Sim;
            sim.Spawn(Approach.North, VehicleProfile.FromClass(RI.VehicleClass.Sedan, 0.5), -1, sim.StopLineS - 25f, 0f);
            sim.Spawn(Approach.West, VehicleProfile.FromClass(RI.VehicleClass.Van, 0.5), 1, sim.StopLineS - 25f, 0f);
            r.Synth.Right = SynthArm.Up; Run(1.0f); r.Synth.Neutral();
            Assert.AreEqual(PolicyMode.GeneralStop, r.Control.Policy.Mode);
            for (int i = 0; i < 2000 && !d.Session.InactionRunning; i++) Run(0.02f);
            Assert.IsTrue(d.Session.InactionRunning, "everyone stopped: the inaction timer runs. " + $"policy={r.Control.Policy.Describe()} tracking={d.Session.TrackingOk} suppress={d.Session.SuppressInaction} state={d.State} " + string.Join("; ", r.Sim.Vehicles.Select(v => $"{v.Id} {v.Phase} s={v.S:0.0} v={v.Speed:0.0} wait={v.Waiting} nr={v.NoReturn} lead={r.Sim.LeadOf(v.From) == v} d={r.Sim.DistToStopLine(v):0.0}")));
            Run(3.1f); r.RefreshVisuals();
            Assert.That(d.CurrentWarning(), Does.Contain("IMPATIENT"), $"impatience warning from 3 s: running={d.Session.InactionRunning} t={d.Session.InactionSeconds:0.00} key='{d.Session.WarningKey}' state={d.State} end={d.Session.EndKey} policy={r.Control.Policy.Describe()} " + string.Join("; ", r.Sim.Vehicles.Select(v => $"{v.Id} {v.Phase} v={v.Speed:0.0} wait={v.Waiting} d={r.Sim.DistToStopLine(v):0.0}")));
            Run(1.0f); Assert.AreEqual(GameState.Playing, d.State, "before 5 s still playing");
            for (int i = 0; i < 100 && d.State == GameState.Playing; i++) Run(0.02f);
            Assert.AreEqual("end_inaction", d.Session.EndKey);
            Assert.IsTrue(r.Charging, "the impatient car charges (the camera is not moved)");
            Vector3 cam0 = r.rigCamera.transform.position;
            yield return Wait(2.8f);
            Assert.IsTrue(d.WastedShown); Assert.AreEqual("results", d.Page); Assert.IsTrue(MenuShows("WASTED"));
            Assert.IsTrue(MenuShows("impatient driver ignored your order"));
            Assert.AreEqual(cam0, r.rigCamera.transform.position, "VR camera untouched");
            Assert.That(d.menu.Buttons.Select(b => b.Id), Is.SupersetOf(new[] { "retry", "menu", "practice" }));
            Loc.Current = Loc.Lang.FR; yield return null; Assert.IsTrue(MenuShows("conducteur impatient")); Loc.Current = Loc.Lang.EN; yield return null;
            Press("retry"); Assert.AreEqual(GameState.Playing, d.State); Assert.IsFalse(d.WastedShown); Assert.IsFalse(r.Charging);
            d.Pause(); Press("menu");
            Press("training"); Press("inc_Inaction");
            Assert.IsTrue(d.InactionExercise); Assert.That(d.CurrentWarning(), Does.Contain("GET READY"));
            Run(GameDirector.IncidentReadySeconds + 1.5f);
            Assert.IsTrue(d.Session.InactionRunning); Assert.That(d.CurrentWarning(), Does.Contain("GIVE A COMMAND"));
            r.Synth.Left = r.Synth.Right = SynthArm.Side; Run(0.8f); r.Synth.Neutral(); Run(0.2f);
            Assert.AreEqual(GameState.Results, d.State); Assert.AreEqual("inc_inaction_clear", d.Session.EndKey, "a directional release in time clears the exercise");
            Press("retry"); Run(GameDirector.IncidentReadySeconds + 5.2f);
            Assert.AreEqual("end_inaction", d.Session.EndKey, "doing nothing fails the exercise");
            yield return Wait(2.8f); Assert.IsTrue(MenuShows("WASTED"));
            Press("menu"); Assert.IsFalse(d.WastedShown);
            r.CloseLogs();
        }

        [UnityTest] public IEnumerator Whistle_OneSoundPerGesture_HeldHandDoesNotRepeat()
        {
            yield return Load();
            Press("timer"); Press("Easy");
            int n0 = d.WhistlesPlayed;
            r.Synth.Right = SynthArm.Whistle; Run(2.5f); r.Synth.Neutral(); Run(0.6f);
            yield return Wait(1.0f);
            Assert.AreEqual(n0 + 1, d.WhistlesPlayed, "held at the mouth for 2.5 s: one whistle");
            r.Synth.Right = SynthArm.Whistle; Run(0.8f); r.Synth.Neutral(); Run(0.4f);
            Assert.AreEqual(n0 + 2, d.WhistlesPlayed, "hand left the mouth and came back: a second whistle");
            Assert.IsNotNull(d.whistleClip); Assert.Less(d.whistleClip.length, 0.8f, "short and sharp");
            r.CloseLogs();
        }

        [UnityTest] public IEnumerator AmbulanceCountdown_FollowsTheVehicle_SameClockAsHud_HiddenAfterClearing()
        {
            yield return Load();
            Press("timer"); Press("Easy"); var sim = r.Sim;
            r.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), sim.Time, sim);
            var amb = sim.Spawn(Approach.South, VehicleProfile.FromClass(RI.VehicleClass.Ambulance, 0.5), -1, sim.StopLineS, 0f);
            Run(1.2f); r.RefreshVisuals(); yield return null;
            var badge = Object.FindObjectsByType<EmergencyBadge>(FindObjectsSortMode.None).FirstOrDefault(b => b.gameObject.activeSelf && b.name == "Emergency countdown" && b.Text.Contains("EMERGENCY"));
            Assert.IsNotNull(badge, "floating countdown above the blocked ambulance");
            Assert.AreEqual(RI.BlockedClock.Limit - amb.Clock.Seconds, badge.Remaining, 0.05, "same clock as the HUD");
            Assert.That(d.CurrentWarning(), Does.Contain("BLOCKED"));
            Assert.Less(Vector3.Distance(new Vector3(badge.transform.position.x, 0, badge.transform.position.z), sim.CenterPosition(amb)), 0.5f, "follows the vehicle");
            r.Control.Apply(Order.Of(OrderKind.Select, "test", id: amb.Id), sim.Time, sim); r.Control.Apply(Order.Of(OrderKind.Beckon, "test"), sim.Time, sim);
            r.Control.Apply(Order.Of(OrderKind.Directional, "test", Axis.EastWest), sim.Time, sim);
            Run(6f); r.RefreshVisuals(); yield return null;
            Assert.IsFalse(badge && badge.gameObject.activeSelf, "gone after the ambulance moved on");
            r.CloseLogs();
        }

        [UnityTest] public IEnumerator Vehicles_PartMaterials_PaintVariety_Fog_FirstPersonArmsOnly()
        {
            yield return Load();
            Assert.Greater(d.firstPerson.ArmTriangles, 500, "first person shows arms and hands only");
            Assert.IsTrue(d.thirdPerson.GetComponentsInChildren<SkinnedMeshRenderer>().Where(x => x.name.Contains("Vest") || x.name.Contains("Pants")).All(x => x.enabled), "spectator body complete");
            Press("timer"); Press("Medium"); Run(40f); r.RefreshVisuals(); yield return null;
            var lib = r.vehicleLibrary; Assert.IsNotNull(lib);
            var paints = new System.Collections.Generic.HashSet<Material>();
            int checkedCars = 0;
            foreach (var root in Object.FindObjectsByType<Transform>(FindObjectsSortMode.None).Where(t => t.name.StartsWith("Car_") && t.parent == null))
            {
                var mats = root.GetComponentsInChildren<MeshRenderer>().SelectMany(m => m.sharedMaterials).Where(m => m).Distinct().ToList();
                if (!mats.Any(m => lib.paints.Contains(m))) continue;
                Assert.GreaterOrEqual(mats.Count(m => m == lib.glass || m == lib.tyre || m == lib.rim || m.name.StartsWith("Headlight") || m.name.StartsWith("Taillight")), 3, root.name + ": glass, tyres, lamps are separate materials");
                paints.UnionWith(mats.Where(m => lib.paints.Contains(m))); checkedCars++;
            }
            Assert.Greater(checkedCars, 3); Assert.Greater(paints.Count, 1, "different paint finishes on the road");
            d.SetWeather(RI.Weather.Fog);
            yield return Wait(4f);
            float k = RenderSettings.fogDensity;
            float Vis(float m) => Mathf.Exp(-(k * m) * (k * m));
            // Update 4 supersedes the Update 3 target (80 % clear at 10 m): dense smoky fog, cars at the stop line still recognisable
            Assert.Greater(Vis(10f), 0.65f, "vehicles at the stop line stay recognisable");
            Assert.Less(Vis(25f), 0.25f, "25 m is dense fog");
            Assert.That(Vis(35f), Is.InRange(0.005f, 0.3f), "35 m mostly hidden");
            Assert.Less(Vis(70f), 0.02f, "distant buildings fade out");
            Assert.IsNotNull(r.spectatorCamera.GetComponent<FogScale>());
            r.CloseLogs();
        }

        // -testFilter CaptureUpdate3 (needs a GPU): close-ups and screens for the report. Desktop render, synthetic input.
        [UnityTest, Explicit, Category("Capture")] public IEnumerator CaptureUpdate3()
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
            IEnumerator View(string name, SpectatorView.View v) { r.RefreshVisuals(); spec.enabled = true; spec.Set(v); for (int i = 0; i < 3; i++) yield return null; spec.Snap(); yield return null; Png(name); }
            IEnumerator Close(string name, Vector3 at, Vector3 from) { spec.enabled = false; yield return null; cam.transform.position = at + from; cam.transform.LookAt(at + Vector3.up * 0.7f); r.RefreshVisuals(); Png(name); spec.enabled = true; } // labels and badges face this camera
            d.SetWeather(RI.Weather.Sunny); yield return Wait(2f);
            Press("timer"); Press("Easy"); var sim = r.Sim;
            d.Session.SuppressInaction = true; // the close-ups hold everyone for a while: inaction is captured in its own segment below
            r.Control.Apply(Order.Of(OrderKind.GeneralStop, "capture"), sim.Time, sim);
            var golf = sim.Spawn(Approach.South, VehicleProfile.FromClass(RI.VehicleClass.Hatchback, 0.5), 0, sim.StopLineS, 0f);
            var lc = sim.Spawn(Approach.North, VehicleProfile.FromClass(RI.VehicleClass.SUV, 0.5), 2, sim.StopLineS, 0f);
            var van = sim.Spawn(Approach.East, VehicleProfile.FromClass(RI.VehicleClass.Van, 0.5), 1, sim.StopLineS, 0f);
            var queue = new[] { RI.VehicleClass.Hatchback, RI.VehicleClass.Sedan, RI.VehicleClass.SUV, RI.VehicleClass.Hatchback, RI.VehicleClass.Van }
                .Select((k, i) => sim.Spawn(Approach.West, VehicleProfile.FromClass(k, 0.5), RoadPoliceModel(k), sim.StopLineS - i * 7.2f, 0f)).ToArray();
            Run(0.5f); yield return Wait(1.5f);
            Vector3 G = sim.CenterPosition(golf), L = sim.CenterPosition(lc);
            yield return Close("u3_golf_front", G, new Vector3(3.2f, 1.4f, 4.2f));
            yield return Close("u3_golf_rear", G, new Vector3(-3.0f, 1.5f, -4.4f));
            yield return Close("u3_landcruiser", L, new Vector3(-3.6f, 1.6f, -4.8f));
            yield return Close("u3_colours_queue", sim.CenterPosition(queue[2]), new Vector3(0f, 6f, 13f));
            yield return Close("u3_van_and_truck", sim.CenterPosition(van), new Vector3(-4f, 2f, 5f));
            // first person: look down at the arms, then after a full turn to the back
            r.Synth.HeadPitch = 40f; r.Synth.Left = r.Synth.Right = SynthArm.Reach; Run(1f); yield return Wait(0.5f);
            yield return View("u3_first_person_arms", SpectatorView.View.Eyes);
            for (int i = 0; i < 100; i++) { r.Synth.BodyYaw += 1.8f; Run(0.02f); } Run(1f); yield return Wait(0.4f);
            yield return View("u3_first_person_after_180", SpectatorView.View.Eyes);
            for (int i = 0; i < 100; i++) { r.Synth.BodyYaw += 1.8f; Run(0.02f); } r.Synth.HeadPitch = 0; r.Synth.Neutral(); Run(1f);
            // single-finger selection and beckon release of the leading west car
            r.PointAt(queue[0]); Run(1.0f); yield return Wait(0.3f);
            yield return Close("u3_point_selected", sim.CenterPosition(queue[0]), new Vector3(-6f, 5f, 9f));
            r.Pipeline.Beckon(); Run(1.3f); r.Synth.Neutral(); Run(1.0f); yield return Wait(0.3f);
            yield return Close("u3_beckon_release", sim.CenterPosition(queue[1]), new Vector3(-7f, 7f, 12f));
            r.Control.Apply(Order.Of(OrderKind.Directional, "capture", Axis.NorthSouth), sim.Time, sim); Run(0.5f);
            // ambulance countdown (general stop holds it)
            r.Control.Apply(Order.Of(OrderKind.GeneralStop, "capture"), sim.Time, sim);
            var amb = sim.Spawn(Approach.South, VehicleProfile.FromClass(RI.VehicleClass.Ambulance, 0.5), -1, sim.StopLineS - 9f, 0f);
            for (int i = 0; i < 400 && (amb.Clock.Seconds < 1.8 && d.State == GameState.Playing); i++) Run(0.02f);
            yield return Wait(0.3f);
            yield return Close("u3_ambulance_countdown", sim.CenterPosition(amb), new Vector3(7f, 6f, -13f));
            r.Control.Apply(Order.Of(OrderKind.Select, "capture", id: amb.Id), sim.Time, sim); r.Control.Apply(Order.Of(OrderKind.Beckon, "capture"), sim.Time, sim);
            r.Control.Apply(Order.Of(OrderKind.Directional, "capture", Axis.EastWest), sim.Time, sim); Run(6f);
            // inaction: everyone held again, warning, then the arcade failure and WASTED
            d.Session.SuppressInaction = false;
            r.Control.Apply(Order.Of(OrderKind.GeneralStop, "capture"), sim.Time, sim);
            for (int i = 0; i < 2500 && d.State == GameState.Playing && !(d.Session.InactionRunning && d.Session.InactionSeconds > 3.7); i++) Run(0.02f);
            yield return View("u3_inaction_warning", SpectatorView.View.Eyes);
            yield return View("u3_inaction_restless", SpectatorView.View.Officer);
            for (int i = 0; i < 200 && d.State == GameState.Playing; i++) Run(0.02f);
            yield return Wait(0.7f); yield return View("u3_inaction_charge", SpectatorView.View.Officer);
            yield return Wait(2.4f); yield return View("u3_wasted", SpectatorView.View.Eyes);
            Press("menu");
            d.SetWeather(RI.Weather.Fog); Press("timer"); Press("Medium"); Run(30f); yield return Wait(4f);
            yield return View("u3_fog_eyes", SpectatorView.View.Eyes);
            yield return View("u3_fog_officer", SpectatorView.View.Officer);
            d.SetWeather(RI.Weather.Sunny); r.CloseLogs();
        }
        static int RoadPoliceModel(RI.VehicleClass k) => SpawnScheduler.ModelFor(k);
    }
}
