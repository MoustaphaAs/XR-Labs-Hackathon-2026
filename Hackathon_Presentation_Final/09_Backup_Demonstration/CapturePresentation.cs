using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using RI = RoadIncidents;

namespace TrafficDemo.Tests
{
    // Presentation captures (test copy only, never part of the game): the six official demo beats in the real city through the
    // desktop rehearsal body (simulated input), as video frames (behind-officer view + top-down inset) and stills.
    public class CapturePresentation
    {
        TrafficDemoRunner r; GameDirector d; SpectatorView spec; Camera cam;
        string dir, frames; int frame; readonly StringBuilder captions = new StringBuilder(); string beat = "";
        void Step(float s) { for (int i = 0; i < Mathf.RoundToInt(s / 0.02f); i++) r.StepOnce(0.02f, false); }
        void Press(string id) { var b = d.menu.Buttons.FirstOrDefault(x => x.Id == id); Assert.IsNotNull(b, id); b.OnClick(); }
        IEnumerator Wait(float s) { float t0 = Time.realtimeSinceStartup; while (Time.realtimeSinceStartup - t0 < s) yield return null; }

        Texture2D Render(SpectatorView.View v, int w, int h)
        {
            spec.Set(v); spec.Snap();
            var rt = RenderTexture.GetTemporary(w, h, 24); cam.targetTexture = rt; cam.Render(); RenderTexture.active = rt;
            var tex = new Texture2D(w, h, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, w, h), 0, 0); tex.Apply();
            RenderTexture.active = null; cam.targetTexture = null; RenderTexture.ReleaseTemporary(rt); return tex;
        }
        void Still(string name, SpectatorView.View v)
        {
            r.RefreshVisuals(); var t = Render(v, 1920, 1080);
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), t.EncodeToPNG()); Object.Destroy(t);
        }
        // one video frame: behind-officer main view + top-down inset, composed here (no external tools needed)
        void Frame()
        {
            r.RefreshVisuals();
            var main = Render(SpectatorView.View.Officer, 1280, 720); var inset = Render(SpectatorView.View.TopDown, 384, 216);
            var px = inset.GetPixels32(); int x0 = 1280 - 384 - 16, y0 = 720 - 216 - 16;
            for (int y = 0; y < 216; y++) for (int x = 0; x < 384; x++) main.SetPixel(x0 + x, y0 + y, px[y * 384 + x]);
            for (int y = -2; y < 218; y++) for (int x = -2; x < 386; x++) if (x < 0 || y < 0 || x >= 384 || y >= 216) main.SetPixel(x0 + x, y0 + y, Color.white);
            main.Apply();
            File.WriteAllBytes(Path.Combine(frames, $"f{frame:00000}.jpg"), main.EncodeToJPG(88));
            captions.AppendLine($"{frame}\t{beat}"); frame++;
            Object.Destroy(main); Object.Destroy(inset);
        }
        IEnumerator Record(float seconds)
        {
            for (int i = 0; i < Mathf.RoundToInt(seconds / 0.1f); i++) { Step(0.1f); yield return null; Frame(); }
        }

        [UnityTest, Explicit, Category("Capture")] public IEnumerator CapturePresentationSet()
        {
            Loc.Current = Loc.Lang.EN;
            SceneManager.LoadScene("RoadPoliceCity");
            yield return null; yield return null; yield return null;
            r = Object.FindFirstObjectByType<TrafficDemoRunner>(); d = Object.FindFirstObjectByType<GameDirector>();
            r.enabled = false; spec = r.spectatorCamera.GetComponent<SpectatorView>(); cam = r.spectatorCamera; spec.enabled = false;
            dir = Path.GetFullPath("Logs/TrafficDemo/presentation"); frames = Path.Combine(dir, "frames"); Directory.CreateDirectory(frames);
            foreach (var f in Directory.GetFiles(frames)) File.Delete(f);
            d.SetWeather(RI.Weather.Sunny); yield return Wait(2f);

            // ---- the six official beats (sponsor demo staging, desktop rehearsal body) ----
            Press("demo"); yield return Wait(1f);
            Assert.AreEqual("EDITOR_REHEARSAL", r.ActiveSource);
            beat = "1  Normal traffic: priority to the right"; yield return Record(8f);
            Still("p_beat1_overview", SpectatorView.View.Overview);
            beat = "2  One arm up: GENERAL STOP"; yield return Record(3f);
            r.Synth.Right = SynthArm.Up; yield return Record(2f);
            Still("p_beat2_general_stop_officer", SpectatorView.View.Officer); Still("p_beat2_general_stop_eyes", SpectatorView.View.Eyes);
            yield return Record(4f);
            Still("p_beat2_general_stop_topdown", SpectatorView.View.TopDown);
            beat = "3  Arms horizontal: chest and back stop, profile drives"; r.Synth.Left = r.Synth.Right = SynthArm.Side; yield return Record(3f);
            Still("p_beat3_arms_out_officer", SpectatorView.View.Officer); Still("p_beat3_arms_out_topdown", SpectatorView.View.TopDown);
            yield return Record(2f);
            beat = "4  Arms down: the order stays"; r.Synth.Left = r.Synth.Right = SynthArm.Down; yield return Record(2.5f);
            beat = "4  Head turned 70 degrees: nothing changes"; r.Synth.HeadYawOffset = 70; yield return Record(1.5f);
            Still("p_beat4_head_turn_eyes", SpectatorView.View.Eyes); Still("p_beat4_head_turn_officer", SpectatorView.View.Officer);
            yield return Record(1.5f); r.Synth.HeadYawOffset = 0; yield return Record(1f);
            beat = "5  Quarter turn of the body: the roads swap"; r.Synth.BodyYaw = 90; yield return Record(3f);
            Still("p_beat5_quarter_turn_topdown", SpectatorView.View.TopDown);
            yield return Record(5f);
            Still("p_beat5_quarter_turn_officer", SpectatorView.View.Officer);
            beat = "6  Point at one waiting car: SELECTED"; Assert.IsTrue(r.PointAtNext(), "no held lead car to point at");
            yield return Record(1.5f);
            string sel = r.Control.SelectedId; Assert.IsNotNull(sel, r.Recognizer.PointCandidate + " " + r.Control.LastRejection);
            Still("p_beat6_selected_officer", SpectatorView.View.Officer); Still("p_beat6_selected_eyes", SpectatorView.View.Eyes);
            beat = "6  Beckon: only that car drives, the next one waits"; r.Pipeline.Beckon(); yield return Record(1.3f);
            r.Synth.Right = SynthArm.Down; r.Synth.HeadYawOffset = 0; yield return Record(2.5f);
            Still("p_beat6_released_officer", SpectatorView.View.Officer); Still("p_beat6_released_topdown", SpectatorView.View.TopDown);
            yield return Record(4f);
            File.WriteAllText(Path.Combine(dir, "captions.tsv"), captions.ToString());

            // ---- extra stills: tutorial ghost, evening rush with headlights, fog, ambulance in a scored run ----
            d.Pause(); Press("menu"); yield return null;
            Press("tutorial"); yield return Wait(1f); Step(6f); yield return null;
            Still("p_tutorial_ghost_officer", SpectatorView.View.Officer); Still("p_tutorial_ghost_eyes", SpectatorView.View.Eyes);
            d.Pause(); Press("menu"); yield return null;
            Press("timer"); Press("Hard"); yield return Wait(3.5f); Step(25f); yield return null;
            Still("p_evening_rush_overview", SpectatorView.View.Overview); Still("p_evening_rush_officer", SpectatorView.View.Officer);
            r.Control.Apply(Order.Of(OrderKind.GeneralStop, "capture"), r.Sim.Time, r.Sim); d.Session.SuppressInaction = true;
            r.Scheduler.RequestEmergency(); Step(9f); yield return null;
            Still("p_evening_ambulance_overview", SpectatorView.View.Overview);
            d.Pause(); Press("menu"); yield return null;
            d.SetWeather(RI.Weather.Fog); Press("timer"); Press("Medium"); yield return Wait(4f); Step(20f); yield return Wait(1f);
            Still("p_fog_officer", SpectatorView.View.Officer); Still("p_fog_eyes", SpectatorView.View.Eyes);
            d.SetWeather(RI.Weather.Sunny);
            r.CloseLogs();
        }
    }
}
