using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace TrafficDemo
{
    // Any pose provider (synthetic rehearsal or live XR). Implemented by MonoBehaviours.
    public interface IBodyInputSource
    {
        string SourceName { get; }      // shown in HUD and log: EDITOR_REHEARSAL or LIVE_XR
        bool IsAvailable { get; }
        bool Fill(BodyFrame frame, Calibration cal);  // false = no frame this tick
        string StatusText { get; }      // device identities, freshness ages
        void BeginCalibration(GestureRecognizer rec);
        bool CalibrationRunning { get; }
        string CalibrationPrompt { get; }
        string DequeueEvent();          // diagnostics events (dropouts, roles, calibration); null when empty
    }

    // Optional extras of a live source: structured diagnostics, guided calibration control, and a fresh pose sample every
    // rendered frame for the avatar (the recognizer keeps its fixed 50 Hz step). FillVisual has no side effects.
    public interface ILiveBodyExtras
    {
        TrackingStatus Status { get; }
        LiveCalibration Calibrator { get; }
        bool FillVisual(BodyFrame frame);
        void SkipCalibrationStep();
    }

    public struct TrackingStatus
    {
        public bool HeadsetConnected, HeadTracked;
        public bool LeftTrackerConnected, RightTrackerConnected, LeftTrackerTracked, RightTrackerTracked;
        public float LeftTrackerAgeMs, RightTrackerAgeMs; public int LeftTrackerDrops, RightTrackerDrops, TrackersSeen;
        public bool HandSubsystemRunning, LeftHandTracked, RightHandTracked;
        public int LeftJointsValid, RightJointsValid; public float LeftHandAgeMs, RightHandAgeMs; public int LeftHandDrops, RightHandDrops;
        public float CameraHeadOffsetM;   // rig camera vs head pose: must stay ~0 (a pose applied twice would show here)
        public string Runtime;            // loader, runtime, extensions
        public string LeftTrackerName, RightTrackerName; // device identities fixed at calibration
    }

    public enum SynthArm { Down, Up, Side, Reach, Point, Beckon, Scratch, Whistle, Palm }

    // Synthetic skeleton driven by editor keys. It produces the same BodyFrame a headset would,
    // so keys exercise the real recognizer and traffic logic. Labelled EDITOR_REHEARSAL everywhere.
    public sealed class SyntheticBody
    {
        public float BodyYaw, HeadYawOffset, HeadPitch; // HeadPitch: looking down (+) for first-person views
        public SynthArm Left = SynthArm.Down, Right = SynthArm.Down;
        public Vector3 PointTarget = new Vector3(0, 1, 20);
        public Vector3 BeckonTravel = Vector3.back; public double BeckonStart;
        public bool TrackersLost, FingersLost;
        public bool PinchLeft, PinchRight;   // thumb on index tip (menu pinch)
        public Vector3 PalmTarget = new Vector3(0, 1, 20);
        public float HeadHeight = 1.70f;
        public Calibration Cal = new Calibration();

        Quaternion BodyRot => Quaternion.Euler(0, BodyYaw, 0);
        Vector3 HeadPos => new Vector3(0, HeadHeight, 0);

        public void Neutral() { Left = Right = SynthArm.Down; HeadYawOffset = 0; }

        public BodyFrame Frame(double t)
        {
            var f = new BodyFrame { Time = t, Source = "EDITOR_REHEARSAL" };
            Vector3 J(int k) => new Vector3(Mathf.Sin((float)t * 13f + k), Mathf.Sin((float)t * 17f + 2 * k), Mathf.Sin((float)t * 11f + 3 * k)) * 0.0004f;
            Quaternion headRot = Quaternion.Euler(HeadPitch, BodyYaw + HeadYawOffset, 0);
            f.Head = TrackedPose.At(HeadPos + J(1), headRot);
            Vector3 l = HandPos(true, t), r = HandPos(false, t);
            if (!TrackersLost)
            {
                f.LeftTracker = TrackedPose.At(l - Cal.leftTrackerToHand + J(2), Quaternion.identity);
                f.RightTracker = TrackedPose.At(r - Cal.rightTrackerToHand + J(3), Quaternion.identity);
            }
            f.LeftJoints = Joints(true, l, t, headRot);
            f.RightJoints = Joints(false, r, t, headRot);
            return f;
        }

        Vector3 Shoulder(bool left)
        {
            Vector3 neck = HeadPos + Vector3.down * Cal.shoulderDrop - (Quaternion.Euler(0, BodyYaw + HeadYawOffset, 0) * Vector3.forward) * 0.06f;
            return neck + BodyRot * Vector3.right * (left ? -Cal.shoulderHalfWidth : Cal.shoulderHalfWidth);
        }

        Vector3 Side(bool left) => BodyRot * (left ? Vector3.left : Vector3.right);

        public Vector3 HandPos(bool left, double t)
        {
            Vector3 sh = Shoulder(left); float reach = Cal.armReach;
            switch (left ? Left : Right)
            {
                case SynthArm.Up: return sh + Vector3.up * reach;
                case SynthArm.Side: return sh + Side(left) * reach;
                case SynthArm.Reach: return sh + (BodyRot * Vector3.forward) * 0.5f + Vector3.down * 0.1f;
                case SynthArm.Point: return sh + (PointTarget - sh).normalized * 0.55f;
                case SynthArm.Scratch: return HeadPos + Vector3.up * 0.06f + Side(left) * 0.08f;
                case SynthArm.Whistle: return HeadPos + Vector3.down * Cal.mouthDrop + (Quaternion.Euler(0, BodyYaw + HeadYawOffset, 0) * Vector3.forward) * (Cal.mouthForward + 0.03f);
                case SynthArm.Palm: return sh + GestureRecognizer.Flat(PalmTarget - sh).normalized * (reach * 0.85f);
                case SynthArm.Beckon:
                {
                    // hand out toward the car, pull toward the body, then sweep along the car's travel direction
                    Vector3 toCar = GestureRecognizer.Flat(PointTarget - sh).normalized;
                    float u = Mathf.Clamp01((float)(t - BeckonStart) / 0.9f);
                    Vector3 far = sh + toCar * 0.60f + Vector3.down * 0.05f, near = sh + toCar * 0.45f + Vector3.down * 0.05f;
                    if (u < 0.45f) return Vector3.Lerp(far, near, u / 0.45f);
                    return near + GestureRecognizer.Flat(BeckonTravel).normalized * 0.25f * ((u - 0.45f) / 0.55f);
                }
                default: return sh + Vector3.down * 0.58f + Side(left) * 0.06f;
            }
        }

        HandJoints Joints(bool left, Vector3 wrist, double t, Quaternion headRot)
        {
            // Camera hand tracking only sees hands in front of the head.
            Vector3 toHand = wrist - HeadPos;
            bool inView = Vector3.Dot(toHand.normalized, headRot * Vector3.forward) > Mathf.Cos(65f * Mathf.Deg2Rad) && toHand.magnitude < 0.9f;
            if (FingersLost || !inView) return default;
            var arm = left ? Left : Right;
            Vector3 d = arm == SynthArm.Palm ? Vector3.up
                      : arm == SynthArm.Point ? (PointTarget - wrist).normalized
                      : arm == SynthArm.Beckon ? GestureRecognizer.Flat(PointTarget - wrist).normalized
                      : (wrist - Shoulder(left)).normalized;
            Vector3 lat = Vector3.Cross(Vector3.up, d).normalized; if (lat.sqrMagnitude < 0.01f) lat = BodyRot * Vector3.right;
            float ext = 0.08f, curl = 0.005f, relaxed = 0.035f;
            bool open = arm == SynthArm.Beckon || arm == SynthArm.Palm;
            float idx = arm == SynthArm.Point || open ? ext : relaxed;
            float oth = open ? ext : arm == SynthArm.Point ? curl : relaxed;
            Vector3 jit = new Vector3(Mathf.Sin((float)t * 19f), Mathf.Sin((float)t * 23f), 0) * 0.0004f;
            Vector3 P(float spread) => wrist + d * 0.09f + lat * spread;
            bool pinch = left ? PinchLeft : PinchRight;
            Vector3 idxTip = P(0.03f) + d * idx + jit;
            var named = new HandJoints
            {
                Valid = true, Wrist = wrist, Palm = wrist + d * 0.05f + jit, HasThumb = true,
                ThumbTip = pinch ? idxTip + lat * 0.008f : wrist + d * 0.06f + lat * 0.07f,
                IndexProximal = P(0.03f), IndexTip = P(0.03f) + d * idx + jit,
                MiddleProximal = P(0.01f), MiddleTip = P(0.01f) + d * oth,
                RingProximal = P(-0.01f), RingTip = P(-0.01f) + d * oth,
                LittleProximal = P(-0.03f), LittleTip = P(-0.03f) + d * oth,
            };
            // All 26 joints for the avatar's fingers (rehearsal only). The ten named joints above stay as the recognizer was tuned.
            float[] pose = pinch ? PinchDeg : arm == SynthArm.Point ? HandPoseMath.PointDeg : open ? HandPoseMath.OpenDeg : HandPoseMath.RelaxedDeg;
            Vector3 palmN = arm == SynthArm.Palm ? GestureRecognizer.Flat(PalmTarget - wrist).normalized : Vector3.down - Vector3.Dot(Vector3.down, d) * d;
            if (palmN.sqrMagnitude < 1e-4f) palmN = BodyRot * Vector3.forward;
            var full = HandPoseMath.BuildHand(wrist, d, palmN, left, pose);
            named.P = full.P; named.R = full.R; named.ValidMask = full.ValidMask; named.ValidCount = full.ValidCount;
            return named;
        }
        static readonly float[] PinchDeg = { 45f, 30f, 25f, 30f, 25f, 20f, 40f, 50f, 30f, 50f, 60f, 40f, 55f, 65f, 45f };
    }

    // CSV session log. Editor rehearsal and physical trials go to differently named files.
    public sealed class SessionLog : IDisposable
    {
        public readonly string SessionId, Path, Mode;
        readonly StreamWriter w; int rows;
        public const string Header = "session_id,build,input_mode,t_sim,utc,event,headset_valid,left_tracker_valid,right_tracker_valid,left_joints_valid,right_joints_valid,torso_source,body_yaw,body_axis,recognized_pose,order,selected_id,released_id,lane_policy,policy_version,vehicle_id,detail";

        public SessionLog(string dir, string mode, string build)
        {
            Mode = mode; Build = build;
            SessionId = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N").Substring(0, 4);
            Directory.CreateDirectory(dir);
            Path = System.IO.Path.Combine(dir, $"{mode}_{SessionId}.csv");
            w = new StreamWriter(new FileStream(Path, FileMode.Create, FileAccess.Write, FileShare.ReadWrite), new UTF8Encoding(false)); // readable while running
            w.WriteLine(Header);
        }
        public readonly string Build;

        public void Row(double t, string evt, GestureRecognizer g, TrafficController c, string order, string vehicle, string detail)
        {
            var p = c.Policy;
            w.WriteLine(string.Join(",", SessionId, Esc(Build), Mode, t.ToString("0.000"), DateTime.UtcNow.ToString("o"), evt,
                B(g.HeadValid), B(g.LeftTrackerValid), B(g.RightTrackerValid), B(g.LeftJointsValid), B(g.RightJointsValid),
                g.TorsoSrc, g.BodyYaw.ToString("0.0"), g.BodyAxis, Esc(g.RawPose), Esc(order), c.SelectedId ?? "", p.ReleasedVehicle ?? "",
                Esc(p.Describe()), p.Version, vehicle ?? "", Esc(detail)));
            if (evt != "sample" || ++rows % 25 == 0) w.Flush(); // events survive the app being killed
        }
        static string B(bool b) => b ? "1" : "0";
        static string Esc(string s) => s == null ? "" : (s.IndexOfAny(new[] { ',', '"', '\n' }) >= 0 ? "\"" + s.Replace("\"", "\"\"") + "\"" : s);
        public void Flush() => w.Flush();
        public void Dispose() { w.Flush(); w.Dispose(); }
    }
}
