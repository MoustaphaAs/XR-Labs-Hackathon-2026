using System.Collections;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

namespace TrafficDemo.Tests
{
    // A stand-in for the headset adapter: delivers frames marked LIVE_XR from a synthetic skeleton. It exercises the scene's
    // live path (source switch, keyboard lockout, warnings, avatar input) without hardware; it says nothing about the headset.
    public sealed class FakeLiveSource : MonoBehaviour, IBodyInputSource, ILiveBodyExtras
    {
        public readonly SyntheticBody Body = new SyntheticBody();
        public bool Available = true; public int Fills, VisualFills;
        public string SourceName => "LIVE_XR";
        public bool IsAvailable => Available;
        public string StatusText => "fake live source";
        public bool CalibrationRunning => false;
        public string CalibrationPrompt => "";
        public string DequeueEvent() => null;
        public void BeginCalibration(GestureRecognizer rec) { }
        public TrackingStatus Status => new TrackingStatus { HeadsetConnected = true, HeadTracked = true };
        public LiveCalibration Calibrator { get; } = new LiveCalibration();
        public void SkipCalibrationStep() { }
        static void Copy(BodyFrame from, BodyFrame to)
        {
            to.Head = from.Head; to.LeftTracker = from.LeftTracker; to.RightTracker = from.RightTracker; to.Chest = from.Chest;
            to.LeftJoints = from.LeftJoints; to.RightJoints = from.RightJoints; to.Source = "LIVE_XR";
        }
        public bool Fill(BodyFrame f, Calibration cal) { Fills++; Body.Cal = cal; Copy(Body.Frame(f.Time), f); return true; }
        public bool FillVisual(BodyFrame f) { VisualFills++; Copy(Body.Frame(Time.timeAsDouble), f); return true; }
    }

    public class LiveInputRoutingTests
    {
        [UnityTest] public IEnumerator LiveFrames_DriveOrders_KeyboardBodyIgnored_TrackerLossBlocksAndWarns()
        {
            Loc.Current = Loc.Lang.EN;
            SceneManager.LoadScene("RoadPoliceCity");
            yield return null; yield return null;
            var r = Object.FindFirstObjectByType<TrafficDemoRunner>(); var d = Object.FindFirstObjectByType<GameDirector>();
            var fake = new GameObject("fake live").AddComponent<FakeLiveSource>();
            r.liveSource = fake;
            r.Recognizer.Cal.calibrated = true; r.Recognizer.Cal.trackersIdentified = true; r.Recognizer.ResetState(0);
            d.menu.Buttons.Find(b => b.Id == "timer").OnClick(); d.menu.Buttons.Find(b => b.Id == "Easy").OnClick();
            for (int i = 0; i < 5; i++) yield return null;
            Assert.AreEqual("LIVE_XR", r.ActiveSource, "the runner switched to the live source");
            Assert.Greater(fake.Fills, 0); Assert.Greater(fake.VisualFills, 0, "the avatar samples a fresh live pose each frame");
            r.enabled = false;
            void Run(float s) { for (int i = 0; i < s / 0.02f; i++) r.StepOnce(0.02f, true); }

            r.Synth.Right = SynthArm.Up; Run(1.5f); // the keyboard rehearsal body must not reach the recognizer in live mode
            Assert.AreEqual(PolicyMode.Normal, r.Control.Policy.Mode, "no order from the rehearsal body while live");
            r.Synth.Right = SynthArm.Down;

            fake.Body.Right = SynthArm.Up; Run(1.5f);
            Assert.AreEqual(PolicyMode.GeneralStop, r.Control.Policy.Mode, "real (live) arm raise -> general stop");
            fake.Body.Right = SynthArm.Down; Run(0.5f);
            Assert.AreEqual(PolicyMode.GeneralStop, r.Control.Policy.Mode, "lowering the arm keeps the order");

            fake.Body.TrackersLost = true; Run(0.5f);
            Assert.That(d.TrackingWarning(), Does.Contain("TRACKER LOST"));
            fake.Body.Left = fake.Body.Right = SynthArm.Side; Run(1.5f);
            Assert.AreEqual(PolicyMode.GeneralStop, r.Control.Policy.Mode, "no arm order while the trackers are lost");
            fake.Body.Left = fake.Body.Right = SynthArm.Down; fake.Body.TrackersLost = false; Run(0.5f);
            Assert.AreEqual("", d.TrackingWarning());
            fake.Body.Left = fake.Body.Right = SynthArm.Side; Run(1.5f);
            Assert.AreEqual(PolicyMode.Directional, r.Control.Policy.Mode, "reconnected: arm orders work again");

            fake.Body.Neutral(); fake.Body.Right = SynthArm.Reach; Run(0.5f);
            Assert.AreEqual("", d.TrackingWarning(), "hand in view with fingers tracked: no warning");
            fake.Body.FingersLost = true; Run(0.5f);
            Assert.That(d.TrackingWarning(), Does.Contain("Fingers not visible"), "hand in front of the headset but no finger joints");
            Assert.That(d.TrackingText(), Does.Contain("Gesture"));

            r.CloseLogs(); Object.Destroy(fake.gameObject);
        }
    }
}

namespace TrafficDemo.Tests
{
    // Synthetic body that runs the real guided calibration (screenshots only).
    public sealed class FakeCalibratingSource : MonoBehaviour, IBodyInputSource, ILiveBodyExtras
    {
        public readonly SyntheticBody Body = new SyntheticBody();
        readonly LiveCalibration calib = new LiveCalibration();
        public string SourceName => "LIVE_XR";
        public bool IsAvailable => true;
        public string StatusText => "fake calibrating source";
        public bool CalibrationRunning => calib.Running;
        public string CalibrationPrompt => Loc.T(calib.PromptKey);
        public string DequeueEvent() => null;
        public void BeginCalibration(GestureRecognizer rec) => calib.Begin(Time.realtimeSinceStartupAsDouble);
        public TrackingStatus Status => new TrackingStatus { HeadsetConnected = true, HeadTracked = true };
        public LiveCalibration Calibrator => calib;
        public void SkipCalibrationStep() => calib.Skip(Time.realtimeSinceStartupAsDouble);
        public bool Fill(BodyFrame f, Calibration cal)
        {
            Body.Cal = cal; var s = Body.Frame(f.Time);
            f.Head = s.Head; f.LeftTracker = s.LeftTracker; f.RightTracker = s.RightTracker; f.LeftJoints = s.LeftJoints; f.RightJoints = s.RightJoints; f.Source = "LIVE_XR";
            var trk = new System.Collections.Generic.List<TrackerSample>
            {
                new TrackerSample { Key = "T0", Name = "Ultimate Tracker 0", Valid = f.LeftTracker.Valid, Pos = f.LeftTracker.Position, Rot = f.LeftTracker.Rotation },
                new TrackerSample { Key = "T1", Name = "Ultimate Tracker 1", Valid = f.RightTracker.Valid, Pos = f.RightTracker.Position, Rot = f.RightTracker.Rotation },
            };
            if (calib.Running) calib.Tick(Time.realtimeSinceStartupAsDouble, f.Head, trk, f.LeftJoints, f.RightJoints, cal);
            return true;
        }
        public bool FillVisual(BodyFrame f) => false;
    }

    public class LiveTrackingCapture
    {
        // -testFilter LiveTrackingCapture (needs a GPU). Desktop screenshots of the calibration screen, the tracking test page
        // and the first-person view of the hands with the skeleton overlay. Synthetic data, not a headset.
        [UnityTest, Explicit, Category("Capture")] public IEnumerator CaptureVrScreens()
        {
            Loc.Current = Loc.Lang.EN;
            SceneManager.LoadScene("RoadPoliceCity");
            yield return null; yield return null;
            var r = Object.FindFirstObjectByType<TrafficDemoRunner>(); var d = Object.FindFirstObjectByType<GameDirector>();
            var spec = r.spectatorCamera.GetComponent<SpectatorView>();
            string dir = System.IO.Path.GetFullPath("Logs/TrafficDemo/photos"); System.IO.Directory.CreateDirectory(dir);
            IEnumerator Shot(string name)
            {
                spec.Set(SpectatorView.View.Eyes); yield return null; spec.Snap(); yield return null;
                var cam = r.spectatorCamera; var rt = new RenderTexture(1600, 900, 24); cam.targetTexture = rt; cam.Render();
                RenderTexture.active = rt; var tex = new Texture2D(1600, 900, TextureFormat.RGB24, false); tex.ReadPixels(new Rect(0, 0, 1600, 900), 0, 0); tex.Apply();
                System.IO.File.WriteAllBytes(System.IO.Path.Combine(dir, name + ".png"), tex.EncodeToPNG()); RenderTexture.active = null; cam.targetTexture = null;
            }
            // tracking test page (desktop rehearsal body)
            d.ShowPage("tracking"); for (int i = 0; i < 10; i++) yield return null;
            yield return Shot("vr_tracking_page");
            // first-person hands: look down at a reaching right hand and a pinching left hand, skeleton overlay on
            d.ShowPage(""); d.SkeletonOverlay = true;
            r.Synth.HeadPitch = 35f; r.Synth.Right = SynthArm.Reach; r.Synth.Left = SynthArm.Reach; r.Synth.PinchLeft = true;
            for (int i = 0; i < 30; i++) yield return null;
            yield return Shot("vr_first_person_hands");
            r.Synth.Right = SynthArm.Point; r.Synth.PointTarget = new Vector3(1.5f, 1.0f, 12f); r.Synth.PinchLeft = false;
            for (int i = 0; i < 30; i++) yield return null;
            yield return Shot("vr_first_person_point");
            d.SkeletonOverlay = false; r.Synth.HeadPitch = 0; r.Synth.Neutral();
            // calibration screen driven by the real LiveCalibration on synthetic data
            var fake = new GameObject("fake calibrating").AddComponent<FakeCalibratingSource>();
            fake.Body.Left = fake.Body.Right = SynthArm.Reach;
            r.liveSource = fake; d.Recalibrate();
            float until = Time.realtimeSinceStartup + 3.2f; while (Time.realtimeSinceStartup < until) yield return null;
            yield return Shot("vr_calibration");
            r.enabled = false; r.CloseLogs(); Object.Destroy(fake.gameObject);
        }
    }
}
