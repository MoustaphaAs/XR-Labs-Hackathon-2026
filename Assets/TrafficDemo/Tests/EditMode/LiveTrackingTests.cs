using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace TrafficDemo.Tests
{
    // Hybrid tracking: 26-joint hand math, avatar finger/wrist mapping, guided calibration, pinch, loss and reconnection.
    // All synthetic: these check the logic, not the headset.
    public class LiveTrackingTests
    {
        static readonly float[] Fist = { 40f, 55f, 70f, 85f, 100f, 70f, 85f, 100f, 70f, 85f, 100f, 70f, 85f, 100f, 70f };

        // ---------------- hand math ----------------
        [Test] public void FingerAngles_RoundTrip_BothHands_AnyOrientation()
        {
            var rng = new System.Random(3);
            foreach (bool left in new[] { true, false })
                for (int k = 0; k < 12; k++)
                {
                    var q = Quaternion.Euler(rng.Next(360), rng.Next(360), rng.Next(360));
                    var deg = new float[HandPoseMath.Values];
                    for (int i = 0; i < deg.Length; i++) deg[i] = (float)(rng.NextDouble() * (HandPoseMath.MaxFlex[i] - 5));
                    var h = HandPoseMath.BuildHand(new Vector3(0.2f, 1.3f, 0.4f), q * Vector3.forward, q * Vector3.down, left, deg);
                    var m = new float[HandPoseMath.Values];
                    Assert.IsTrue(HandPoseMath.FingerAngles(h, left, m));
                    for (int i = 3; i < 15; i++) Assert.AreEqual(deg[i], m[i], 2f, $"finger joint {i} left={left}");
                    for (int i = 1; i < 3; i++) Assert.AreEqual(deg[i], m[i], 3f, $"thumb joint {i} left={left}");
                    Assert.AreEqual(deg[0], m[0], 4f, "thumb opposition");
                }
        }

        [Test] public void PalmNormal_AndHandFrame_PointTheRightWay()
        {
            foreach (bool left in new[] { true, false })
            {
                var down = HandPoseMath.BuildHand(Vector3.zero, Vector3.forward, Vector3.down, left, HandPoseMath.OpenDeg);
                Assert.IsTrue(HandPoseMath.PalmNormal(down, left, out var n)); Assert.Greater(Vector3.Dot(n, Vector3.down), 0.95f, $"palm down left={left}");
                var stop = HandPoseMath.BuildHand(Vector3.zero, Vector3.up, Vector3.forward, left, HandPoseMath.OpenDeg);
                Assert.IsTrue(HandPoseMath.HandRotation(stop, left, out var r));
                Assert.Greater(Vector3.Dot(r * Vector3.forward, Vector3.up), 0.95f, "fingers up");
                Assert.Greater(Vector3.Dot(r * Vector3.down, Vector3.forward), 0.95f, "palm toward the car");
            }
        }

        [Test] public void FingerAngles_ClampedToJointLimits_AndNeverInventedForMissingJoints()
        {
            var bad = new float[HandPoseMath.Values]; for (int i = 0; i < bad.Length; i++) bad[i] = i % 2 == 0 ? -40f : 170f;
            var h = HandPoseMath.BuildHand(Vector3.zero, Vector3.forward, Vector3.down, false, bad);
            var m = new float[HandPoseMath.Values];
            Assert.IsTrue(HandPoseMath.FingerAngles(h, false, m));
            for (int i = 0; i < m.Length; i++) { Assert.GreaterOrEqual(m[i], -HandPoseMath.MaxHyperextension - 0.01f); Assert.LessOrEqual(m[i], HandPoseMath.MaxFlex[i] + 0.01f); }

            var partial = HandPoseMath.BuildHand(Vector3.zero, Vector3.forward, Vector3.down, false, Fist);
            partial.ValidMask &= ~(1 << HandJoint.RingDistal); partial.ValidCount--;
            for (int i = 0; i < m.Length; i++) m[i] = 123f;
            Assert.IsFalse(HandPoseMath.FingerAngles(partial, false, m), "25/26 joints: no measurement");
            Assert.AreEqual(123f, m[0], "output untouched");

            var f = new BodyFrame { Head = TrackedPose.At(new Vector3(0, 1.7f, 0), Quaternion.identity), RightJoints = partial };
            f.RightJoints.Age = 0f;
            var pose = OfficerAvatar.PoseFrom(f, new GestureRecognizer());
            Assert.IsNull(pose.rightFingers, "partial hand: fingers relax to neutral, no fake angles");
            Assert.IsNull(pose.leftFingers, "untracked hand: no angles");
        }

        // ---------------- avatar mapping on a procedural CC_Base rig ----------------
        static GameObject Rig()
        {
            var root = new GameObject("rig");
            Transform B(string n, Transform parent, Vector3 world) { var t = new GameObject(n).transform; t.SetParent(parent, true); t.position = world; return t; }
            foreach (bool left in new[] { true, false })
            {
                string s = left ? "L" : "R"; float x = left ? -1f : 1f;
                var up = B($"CC_Base_{s}_Upperarm", root.transform, new Vector3(0.2f * x, 1.51f, 0));
                var fo = B($"CC_Base_{s}_Forearm", up, new Vector3(0.475f * x, 1.51f, 0));
                var ha = B($"CC_Base_{s}_Hand", fo, new Vector3(0.725f * x, 1.51f, 0));
                (string n, float z, float len)[] fingers = { ("Thumb", 0.045f, 0.03f), ("Index", 0.035f, 0.035f), ("Mid", 0.012f, 0.038f), ("Ring", -0.008f, 0.035f), ("Pinky", -0.026f, 0.028f) };
                foreach (var fi in fingers)
                {
                    float x0 = 0.725f + (fi.n == "Thumb" ? 0.03f : 0.095f);
                    var b1 = B($"CC_Base_{s}_{fi.n}1", ha, new Vector3(x0 * x, 1.51f, fi.z));
                    var b2 = B($"CC_Base_{s}_{fi.n}2", b1, new Vector3((x0 + fi.len) * x, 1.51f, fi.z));
                    var b3 = B($"CC_Base_{s}_{fi.n}3", b2, new Vector3((x0 + 2 * fi.len) * x, 1.51f, fi.z));
                    B($"{s}{fi.n}Tip", b3, new Vector3((x0 + 2.8f * fi.len) * x, 1.51f, fi.z));
                }
            }
            B("CC_Base_Head", root.transform, new Vector3(0, 1.65f, 0));
            return root;
        }

        static OfficerAvatar.Pose Neutral() => new OfficerAvatar.Pose { neck = new Vector3(0, 1.46f, 0), headRot = Quaternion.identity, headHeight = 1.7f, shoulderDrop = 0.24f };

        // first phalanx direction toward the palm (1 = straight into the palm)
        static float TipTowardPalm(OfficerAvatar av, bool left, int finger)
        {
            var b1 = av.FingerBone(left, finger, 0); var b2 = av.FingerBone(left, finger, 1);
            return Vector3.Dot((b2.position - b1.position).normalized, av.HandFrame(left) * Vector3.down);
        }
        // fingertip to wrist: short in a fist, long when open
        static float TipToWrist(OfficerAvatar av, bool left, int finger) => (av.FingerBone(left, finger, 2).GetChild(0).position - av.HandBone(left).position).magnitude;

        [Test] public void Avatar_FingersCloseTowardThePalm_AndOpenAgain()
        {
            var go = Rig();
            try
            {
                var av = go.AddComponent<OfficerAvatar>(); av.autoScale = false; av.Bind();
                Assert.AreEqual(30, av.MappedFingerBones, "five fingers x three bones per hand");
                var p = Neutral(); p.leftFingers = HandPoseMath.OpenDeg; p.rightFingers = HandPoseMath.OpenDeg;
                av.Apply(p, 0f);
                var open = new float[5];
                for (int f = 1; f < 5; f++) { Assert.Less(Mathf.Abs(TipTowardPalm(av, true, f)), 0.15f, "open: fingers straight"); open[f] = TipToWrist(av, true, f); }
                p.leftFingers = Fist; p.rightFingers = Fist; av.Apply(p, 0f);
                for (int f = 1; f < 5; f++)
                {
                    Assert.Greater(TipTowardPalm(av, true, f), 0.9f, $"left finger {f} bends toward the palm, not backward"); Assert.Greater(TipTowardPalm(av, false, f), 0.9f, $"right finger {f}");
                    Assert.Less(TipToWrist(av, true, f), open[f] * 0.75f, $"left finger {f} closes");
                }
                p.leftFingers = HandPoseMath.PointDeg; av.Apply(p, 0f);
                Assert.Less(Mathf.Abs(TipTowardPalm(av, true, 1)), 0.15f, "point: index straight");
                Assert.Greater(TipTowardPalm(av, true, 2), 0.5f, "point: middle curled");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test] public void Avatar_FingersRelaxSmoothly_WhenTrackingIsLost_AndRestore()
        {
            var go = Rig();
            try
            {
                var av = go.AddComponent<OfficerAvatar>(); av.autoScale = false; av.Bind();
                var p = Neutral(); p.leftFingers = Fist; av.Apply(p, 0f);
                float fist = TipToWrist(av, true, 1);
                p.leftFingers = null; av.Apply(p, 0.02f);
                Assert.Less(TipToWrist(av, true, 1), fist + 0.02f, "no snap on loss");
                for (int i = 0; i < 100; i++) av.Apply(p, 0.02f);
                float relaxed = TipToWrist(av, true, 1);
                Assert.Greater(relaxed, fist + 0.03f, "back to the neutral (half-open) pose after 2 s");
                p.leftFingers = Fist; for (int i = 0; i < 25; i++) av.Apply(p, 0.02f);
                Assert.AreEqual(fist, TipToWrist(av, true, 1), 0.005f, "restored when tracking returns");
            }
            finally { Object.DestroyImmediate(go); }
        }

        [Test] public void Avatar_WristFollowsTrackedHandRotation_WithinLimits_AndArmFitsCalibratedLength()
        {
            var go = Rig();
            try
            {
                var av = go.AddComponent<OfficerAvatar>(); av.autoScale = false; av.Bind();
                var p = Neutral();
                // right hand reaching forward-down, palm down
                p.rightValid = true; p.rightHand = new Vector3(0.25f, 1.2f, 0.35f);
                var target = Quaternion.LookRotation(new Vector3(0.1f, -0.3f, 1f).normalized, Vector3.up);
                p.rightRotValid = true; p.rightRot = target;
                av.Apply(p, 0f);
                Assert.Less((av.HandBone(false).position - p.rightHand).magnitude, 0.02f, "wrist reaches the target");
                Assert.Less(Quaternion.Angle(av.HandFrame(false), target), 8f, "hand frame follows the tracked hand");
                // impossible wrist bend is limited
                p.rightRot = Quaternion.LookRotation(Vector3.back, Vector3.up); av.Apply(p, 0f);
                Vector3 forearm = (av.HandBone(false).position - av.HandBone(false).parent.position).normalized;
                Assert.LessOrEqual(Vector3.Angle(forearm, av.HandFrame(false) * Vector3.forward), av.wristLimitDeg + 6f);
                // a target slightly beyond the arm: the shoulder moves toward it, the wrist stays on the tracked point
                var sh = av.HandBone(false).parent.parent.position; float arm = 0.525f;
                p.rightRot = target; p.rightHand = sh + new Vector3(0.1f, -0.3f, 1f).normalized * (arm + 0.05f); av.Apply(p, 0f);
                Assert.Less((av.HandBone(false).position - p.rightHand).magnitude, 0.01f, "no floating hand when reaching far");
                // arm length calibration stretches the bones within 0.85..1.2
                float before = (av.HandBone(false).parent.localPosition).magnitude;
                p.armReach = 1.5f; av.Apply(p, 0f);
                Assert.AreEqual(before * 1.2f, av.HandBone(false).parent.localPosition.magnitude, 1e-3f);
            }
            finally { Object.DestroyImmediate(go); }
        }

        // ---------------- guided calibration ----------------
        sealed class World
        {
            public Vector3 headPos = new Vector3(0.3f, 1.65f, 0.2f); public float yaw = 30f;
            public Quaternion Body => Quaternion.Euler(0, yaw, 0);
            public Quaternion trkRotL = Quaternion.Euler(10, 70, -20), trkRotR = Quaternion.Euler(-15, -60, 25);
            public Vector3 mountL = new Vector3(0.01f, -0.03f, -0.05f), mountR = new Vector3(-0.012f, -0.028f, -0.045f);
            public Quaternion handInTrkL = Quaternion.Euler(5, -80, 15), handInTrkR = Quaternion.Euler(-5, 75, -10);
            public bool trackers = true, hands = true, spare = true;
            public double t;
            public Vector3 wristL, wristR; public float[] fingers = HandPoseMath.OpenDeg;

            public TrackedPose Head => TrackedPose.At(headPos, Body);
            // the tracker pose that puts the measured wrist joint where the hand is: tracker = wrist - rot * mount
            public List<TrackerSample> Trackers()
            {
                var l = new List<TrackerSample>();
                if (trackers)
                {
                    var hl = HandFrame(true); var hr = HandFrame(false);
                    var rl = hl * Quaternion.Inverse(handInTrkL); var rr = hr * Quaternion.Inverse(handInTrkR);
                    l.Add(new TrackerSample { Key = "T1", Name = "tracker 1", Valid = true, Rot = rr, Pos = wristR - rr * mountR });
                    l.Add(new TrackerSample { Key = "T0", Name = "tracker 0", Valid = true, Rot = rl, Pos = wristL - rl * mountL });
                }
                if (spare) l.Add(new TrackerSample { Key = "T2", Name = "spare on the desk", Valid = true, Rot = Quaternion.identity, Pos = headPos + new Vector3(3f, -0.9f, 0) });
                return l;
            }
            public Quaternion HandFrame(bool left) => Quaternion.LookRotation(Body * Vector3.forward, Body * Vector3.up);
            public HandJoints Hand(bool left)
            {
                if (!hands) return default;
                var q = HandFrame(left); var w = left ? wristL : wristR;
                var h = HandPoseMath.BuildHand(w, q * Vector3.forward, q * Vector3.down, left, fingers); h.Age = 0f; return h;
            }
            public void Pose(string what)
            {
                Vector3 r = Body * Vector3.right, f = Body * Vector3.forward; float sh = headPos.y * (1 - 0.126f);
                Vector3 c = new Vector3(headPos.x, 0, headPos.z);
                switch (what)
                {
                    case "front": wristL = c + f * 0.35f - r * 0.15f + Vector3.up * (headPos.y - 0.35f); wristR = wristL + r * 0.3f; break;
                    case "tpose": wristL = c - r * 0.80f + Vector3.up * sh; wristR = c + r * 0.80f + Vector3.up * sh; break;
                    case "down": wristL = c - r * 0.22f + Vector3.up * 0.85f; wristR = c + r * 0.22f + Vector3.up * 0.85f; break;
                    case "raiseLeft": wristL = c - r * 0.15f + Vector3.up * (headPos.y + 0.3f); wristR = c + r * 0.22f + Vector3.up * 0.85f; break;
                }
            }
        }

        static void Run(LiveCalibration lc, World w, Calibration cal, double seconds, System.Action<double> each = null)
        {
            for (double e = 0; e < seconds; e += 0.02)
            {
                w.t += 0.02; each?.Invoke(e);
                lc.Tick(w.t, w.Head, w.Trackers(), w.Hand(true), w.Hand(false), cal);
            }
        }

        [Test] public void Calibration_AllEightSteps_MeasuresMounts_ArmLength_Height_AndFacing()
        {
            var w = new World(); var cal = new Calibration(); var lc = new LiveCalibration();
            lc.Begin(0); w.Pose("down");
            w.hands = false; Run(lc, w, cal, 1.8); Assert.AreEqual(2, lc.Step, "headset, then two trackers (the far spare ignored)");
            w.hands = true; w.Pose("front"); Run(lc, w, cal, 0.8);
            Assert.AreEqual("T0", lc.LeftKey); Assert.AreEqual("T1", lc.RightKey); Assert.IsTrue(cal.trackersIdentified);
            Run(lc, w, cal, 1.2); Assert.AreEqual(4, lc.Step, "hands in front seen");
            Assert.Less((cal.leftTrackerToWrist - w.mountL).magnitude, 0.002f, "left mounting offset");
            Assert.Less((cal.rightTrackerToWrist - w.mountR).magnitude, 0.002f, "right mounting offset");
            Assert.Less(Quaternion.Angle(cal.leftTrackerToHandRot, w.handInTrkL), 1f, "left mounting rotation");
            Assert.IsTrue(cal.trackerHandRotMeasuredL && cal.trackerHandRotMeasuredR);
            Run(lc, w, cal, 3.0, e => w.fingers = ((int)(e / 0.5)) % 2 == 0 ? Fist : HandPoseMath.OpenDeg);
            Assert.AreEqual(5, lc.Step, "open and close seen"); Assert.IsTrue(cal.fingersVerifiedL && cal.fingersVerifiedR);
            w.hands = false; w.Pose("tpose"); Run(lc, w, cal, 1.3);
            Assert.AreEqual(6, lc.Step, "arm stretch");
            Assert.AreEqual(30f, lc.TorsoYaw, 2f, "torso facing from the wrist vector");
            Assert.AreEqual(1.6f, lc.MeasuredSpan, 0.02f);
            Assert.AreEqual(Mathf.Clamp(0.8f - cal.shoulderHalfWidth + 0.06f, 0.45f, 0.85f), cal.armReach, 0.01f);
            w.Pose("down"); Run(lc, w, cal, 1.3); Assert.AreEqual(7, lc.Step, "arms lowered");
            Run(lc, w, cal, 2.0);
            Assert.IsFalse(lc.Running); Assert.IsTrue(cal.calibrated); CollectionAssert.IsEmpty(lc.Warnings);
            foreach (var d in lc.Done) Assert.IsTrue(d);
            Assert.AreEqual(1.65f, cal.eyeHeight, 0.01f); Assert.AreEqual(0.126f * 1.65f, cal.shoulderDrop, 0.005f);
            var aligned = Quaternion.Euler(0, lc.AlignYaw, 0) * (w.Body * Vector3.forward);
            Assert.Greater(Vector3.Dot(aligned, Vector3.forward), 0.999f, "body now faces north");
            var c = Quaternion.Euler(0, lc.AlignYaw, 0) * new Vector3(w.headPos.x, 0, w.headPos.z) + lc.AlignPos;
            Assert.Less(c.magnitude, 1e-3f, "player stands at the junction centre");
        }

        [Test] public void Calibration_RaisedLeftHand_IdentifiesWrists_WithoutCameraHands()
        {
            var w = new World { hands = false, spare = false }; var cal = new Calibration(); var lc = new LiveCalibration();
            lc.Begin(0); w.Pose("down"); Run(lc, w, cal, 2.0);
            Assert.AreEqual(2, lc.Step);
            w.Pose("raiseLeft"); Run(lc, w, cal, 1.0);
            Assert.AreEqual("T0", lc.LeftKey); Assert.AreEqual("T1", lc.RightKey);
        }

        [Test] public void Calibration_WithoutTrackers_EndsInBareHandMode_AndRecalibrationRestarts()
        {
            var w = new World { trackers = false, spare = false }; var cal = new Calibration(); var lc = new LiveCalibration();
            lc.Begin(0); w.Pose("front");
            Run(lc, w, cal, 25.6); // tracker step times out
            Assert.Contains("w_no_trackers", lc.Warnings); Assert.IsFalse(cal.trackersIdentified);
            Assert.AreEqual((int)LiveCalibration.S.HandsFront, lc.Step, "wrist identification skipped");
            Run(lc, w, cal, 1.2); // hands seen
            lc.Skip(w.t);            // open/close skipped by the user
            Run(lc, w, cal, 2.0);    // stretch and lower skipped automatically without trackers, then height
            Assert.IsFalse(lc.Running); Assert.IsFalse(cal.calibrated, "no arm orders without trackers");
            Assert.Greater(cal.eyeHeight, 1.5f);
            lc.Begin(w.t);
            Assert.AreEqual(0, lc.Step); CollectionAssert.IsEmpty(lc.Warnings); Assert.IsNull(lc.LeftKey);
        }

        // ---------------- pinch ----------------
        [Test] public void Pinch_HeldForTwoSeconds_ClicksOnce_RepinchClicksAgain()
        {
            var b = new SyntheticBody { Right = SynthArm.Reach };
            var pd = new PinchDetector(); int clicks = 0;
            for (int i = 0; i < 100; i++) { b.PinchRight = i >= 10; if (pd.Update(b.Frame(i * 0.02).RightJoints)) clicks++; }
            Assert.AreEqual(1, clicks, "holding a pinch never repeats the click");
            for (int i = 0; i < 20; i++) { b.PinchRight = false; if (pd.Update(b.Frame(2 + i * 0.02).RightJoints)) clicks++; }
            for (int i = 0; i < 20; i++) { b.PinchRight = true; if (pd.Update(b.Frame(3 + i * 0.02).RightJoints)) clicks++; }
            Assert.AreEqual(2, clicks);
            Assert.IsFalse(pd.Update(default), "lost hand: no click"); Assert.IsFalse(pd.Pinching);
        }

        // ---------------- loss and reconnection through the real pipeline ----------------
        [Test] public void TrackerLoss_BlocksArmOrders_ReconnectionRestoresThem()
        {
            var P = new DemoPipeline(new SimConfig(), new GestureConfig());
            P.Recognizer.Cal.calibrated = true; P.Recognizer.ResetState(0);
            void Step(float s) { for (int i = 0; i < s / 0.02f; i++) P.Step(0.02f, P.Synth.Frame(P.Sim.Time + 0.02), true); }
            Step(0.5f);
            P.Synth.TrackersLost = true; P.Synth.Right = SynthArm.Up; Step(1.5f);
            Assert.AreEqual(PolicyMode.Normal, P.Control.Policy.Mode, "no arm order without the wrist tracker");
            Assert.IsFalse(P.Recognizer.RightTrackerValid);
            P.Synth.Right = SynthArm.Down; Step(0.5f);
            P.Synth.TrackersLost = false; Step(0.5f);
            P.Synth.Right = SynthArm.Up; Step(1.5f);
            Assert.AreEqual(PolicyMode.GeneralStop, P.Control.Policy.Mode, "orders work again after reconnection");
        }

        [Test] public void FingerLoss_CancelsSelection_KeepsArmOrders_AndRecovers()
        {
            var P = new DemoPipeline(new SimConfig(), new GestureConfig());
            P.Recognizer.Cal.calibrated = true; P.Recognizer.ResetState(0);
            void Step(float s) { for (int i = 0; i < s / 0.02f; i++) P.Step(0.02f, P.Synth.Frame(P.Sim.Time + 0.02), true); }
            P.Control.Apply(Order.Of(OrderKind.GeneralStop, "test"), 0, P.Sim);
            var car = P.Sim.Spawn(Approach.North, 0, 4.3f, P.Sim.StopLineS - 0.3f, 0f);
            Step(1f);
            P.PointAt(car); Step(1f);
            Assert.AreEqual(car.Id, P.Control.SelectedId, "selected by pointing");
            P.Synth.Neutral(); P.Synth.FingersLost = true; Step(1f);
            Assert.IsNull(P.Control.SelectedId, "stale selection cancelled when the fingers disappear");
            Assert.AreEqual("lost", P.Recognizer.FingerPoseR);
            P.Synth.Left = P.Synth.Right = SynthArm.Side; Step(1.5f);
            Assert.AreEqual(PolicyMode.Directional, P.Control.Policy.Mode, "arm orders still work from the wrist trackers");
            P.Synth.Left = SynthArm.Down; P.Synth.Right = SynthArm.Reach; P.Synth.FingersLost = false; Step(0.5f); // hand back in the cameras' view
            Assert.AreNotEqual("lost", P.Recognizer.FingerPoseR, "fingers back");
        }
    }
}
