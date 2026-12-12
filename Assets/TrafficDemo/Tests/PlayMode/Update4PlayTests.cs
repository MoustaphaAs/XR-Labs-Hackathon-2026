using System.Collections;
using System.Linq;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using RI = RoadIncidents;

namespace TrafficDemo.Tests
{
    // Update 4 in the real city scene: icon menu, time-of-day shifts, dense fog with ground mist. Desktop render, synthetic input.
    public class Update4PlayTests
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
        void Press(string id) { var b = d.menu.Buttons.FirstOrDefault(x => x.Id == id); Assert.IsNotNull(b, $"menu button '{id}' on page '{d.Page}'"); b.OnClick(); }
        IEnumerator Wait(float s) { float t0 = Time.realtimeSinceStartup; while (Time.realtimeSinceStartup - t0 < s) yield return null; }
        string IconOf(string id) { var b = d.menu.Buttons.First(x => x.Id == id); return b.IconQuad && b.IconQuad.enabled && b.IconQuad.sharedMaterial ? b.IconQuad.sharedMaterial.mainTexture.name : ""; }

        [UnityTest] public IEnumerator Menu_IconTiles_FlagsAndWeatherIcons_LittleText()
        {
            yield return Load();
            Assert.AreEqual("main", d.Page);
            foreach (var (id, icon) in new[] { ("en", "flag_en"), ("fr", "flag_fr"), ("nl", "flag_nl"), ("w_Sunny", "w_sunny"), ("w_Cloudy", "w_cloudy"), ("w_Fog", "w_fog"), ("w_Rain", "w_rain"), ("w_Snow", "w_snow"),
                                                   ("tutorial", "m_tutorial"), ("training", "m_training"), ("endless", "m_endless"), ("timer", "m_timer"), ("demo", "m_demo") })
                Assert.AreEqual(icon, IconOf(id), id);
            Assert.IsTrue(d.menu.Buttons.Where(b => b.Id == "en" || b.Id.StartsWith("w_")).All(b => b.Text.text == ""), "flags and weather are icons only");
            int chars = d.menu.GetComponentsInChildren<TextMesh>().Sum(t => System.Text.RegularExpressions.Regex.Replace(t.text, "<[^>]+>", "").Length);
            Assert.Less(chars, 110, $"main menu text: {chars} characters");
            Press("fr"); yield return null; Assert.IsTrue(d.menu.Buttons.First(b => b.Id == "fr").Selected); Press("en"); yield return null;
            r.enabled = false; r.CloseLogs();
        }

        [UnityTest] public IEnumerator Shifts_PageShowsTimesOfDay_HoverPreviews_StartSetsTheLight()
        {
            yield return Load();
            Press("timer"); Assert.AreEqual("difficulty", d.Page);
            Assert.AreEqual("tod_morning", IconOf("Easy")); Assert.AreEqual("tod_midday", IconOf("Medium")); Assert.AreEqual("tod_evening", IconOf("Hard"));
            Assert.That(d.menu.Buttons.First(b => b.Id == "Easy").Text.text, Does.StartWith("Morning shift"));
            d.menu.SetHover(d.menu.Buttons.First(b => b.Id == "Hard")); yield return null; yield return null;
            Assert.AreEqual(DayTime.Evening, d.CurrentDay, "hovering a shift previews its light");
            d.menu.SetHover(d.menu.Buttons.First(b => b.Id == "Easy")); yield return null; yield return null;
            Assert.AreEqual(DayTime.Morning, d.CurrentDay);
            Press("Medium"); yield return Wait(2.5f);
            var noonAmbient = RenderSettings.ambientLight.grayscale; float noonPitch = d.weather.sun.transform.eulerAngles.x;
            d.Pause(); Press("menu"); yield return null; // back to the menu (midday)
            Press("timer"); Press("Hard"); yield return Wait(3f);
            Assert.AreEqual(DayTime.Evening, d.CurrentDay); Assert.AreEqual(Difficulty.Hard, d.Diff);
            Assert.Less(RenderSettings.ambientLight.grayscale, noonAmbient * 0.75f, "dusk is darker");
            Assert.Less(d.weather.sun.transform.eulerAngles.x, noonPitch - 30f, "low sun");
            Assert.AreEqual(DayTime.Evening, TimeOfDay.For(d.Diff));
            r.enabled = false; r.CloseLogs();
        }

        [UnityTest] public IEnumerator Fog_DenseWithGroundMist_ClearlyDifferentFromCloudy()
        {
            yield return Load();
            d.SetWeather(RI.Weather.Cloudy); yield return Wait(2.5f);
            float cloudy = RenderSettings.fogDensity; Assert.IsFalse(d.mist.On);
            d.SetWeather(RI.Weather.Fog); yield return Wait(3.5f);
            Assert.Greater(RenderSettings.fogDensity, 0.05f); Assert.Greater(RenderSettings.fogDensity, cloudy * 5f, "fog is far denser than cloudy");
            Assert.AreEqual(FogMode.ExponentialSquared, RenderSettings.fogMode);
            Assert.IsTrue(d.mist.On); Assert.Greater(d.mist.Level, 0.95f); Assert.Greater(d.mist.AliveCount, 0, "mist puffs alive: " + d.mist.State);
            d.SetWeather(RI.Weather.Cloudy); yield return Wait(3f);
            Assert.IsFalse(d.mist.On); Assert.AreEqual(0f, d.mist.Level, 1e-3f); Assert.AreEqual(0, d.mist.AliveCount, "mist cleared after the fade");
            d.SetWeather(RI.Weather.Sunny);
            r.enabled = false; r.CloseLogs();
        }

        // -testFilter CaptureUpdate4 (needs a GPU): the new menu, shifts and fog for the report.
        [UnityTest, Explicit, Category("Capture")] public IEnumerator CaptureUpdate4()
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
            yield return Wait(2f);
            yield return View("u4_menu_main", SpectatorView.View.Eyes);
            Press("timer"); d.menu.SetHover(d.menu.Buttons.First(b => b.Id == "Hard")); yield return Wait(3f);
            yield return View("u4_menu_shift_evening_preview", SpectatorView.View.Eyes);
            Press("Easy"); yield return Wait(3f); for (int i = 0; i < 400; i++) r.StepOnce(0.02f, false);
            yield return View("u4_morning_shift", SpectatorView.View.Officer);
            d.Pause(); yield return null; yield return View("u4_menu_pause", SpectatorView.View.Eyes); Press("menu"); yield return null;
            Press("timer"); Press("Medium"); yield return Wait(3f); for (int i = 0; i < 400; i++) r.StepOnce(0.02f, false);
            yield return View("u4_midday_traffic", SpectatorView.View.Officer);
            yield return View("u4_hud", SpectatorView.View.Eyes);
            d.Pause(); Press("menu"); Press("timer"); Press("Hard"); yield return Wait(3.5f); for (int i = 0; i < 500; i++) r.StepOnce(0.02f, false);
            yield return View("u4_evening_rush", SpectatorView.View.Officer);
            yield return View("u4_evening_rush_eyes", SpectatorView.View.Eyes);
            d.Pause(); Press("menu"); d.SetWeather(RI.Weather.Fog); Press("timer"); Press("Medium"); yield return Wait(4f); for (int i = 0; i < 400; i++) r.StepOnce(0.02f, false);
            yield return View("u4_fog_eyes", SpectatorView.View.Eyes);
            yield return View("u4_fog_officer", SpectatorView.View.Officer);
            d.SetWeather(RI.Weather.Cloudy); yield return Wait(4f);
            yield return View("u4_cloudy_compare", SpectatorView.View.Officer);
            d.SetWeather(RI.Weather.Sunny);
            r.enabled = false; r.CloseLogs();
        }
    }
}
