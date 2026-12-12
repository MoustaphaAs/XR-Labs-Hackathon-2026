using System;
using System.Collections.Generic;
using UnityEngine;

namespace TrafficDemo
{
    public struct TrackedPose
    {
        public bool Valid; public Vector3 Position; public Quaternion Rotation;
        public float Age; // seconds since the runtime last updated this pose; negative = source gives no timestamp
        public static TrackedPose At(Vector3 p, Quaternion r, float age = 0f) => new TrackedPose { Valid = true, Position = p, Rotation = r, Age = age };
    }

    // The 26 XR Hands joints, in XRHandJointID order (XRHandJointID.ToIndex()).
    public static class HandJoint
    {
        public const int Wrist = 0, Palm = 1, ThumbMetacarpal = 2, ThumbProximal = 3, ThumbDistal = 4, ThumbTip = 5,
            IndexMetacarpal = 6, IndexProximal = 7, IndexIntermediate = 8, IndexDistal = 9, IndexTip = 10,
            MiddleMetacarpal = 11, MiddleProximal = 12, MiddleIntermediate = 13, MiddleDistal = 14, MiddleTip = 15,
            RingMetacarpal = 16, RingProximal = 17, RingIntermediate = 18, RingDistal = 19, RingTip = 20,
            LittleMetacarpal = 21, LittleProximal = 22, LittleIntermediate = 23, LittleDistal = 24, LittleTip = 25, Count = 26;
    }

    // Finger joints in the same XR-origin space as the trackers.
    public struct HandJoints
    {
        public bool Valid; public float Age;
        public Vector3 Wrist, Palm, IndexProximal, IndexTip, MiddleProximal, MiddleTip, RingProximal, RingTip, LittleProximal, LittleTip;
        public Vector3 ThumbTip; public bool HasThumb; // menu pinch only
        // All 26 joints when the source provides them (live XR Hands, synthetic rehearsal hand); null otherwise.
        // A joint whose bit is clear in ValidMask was not reported by the runtime this frame: its value is meaningless.
        public Vector3[] P; public Quaternion[] R; public int ValidMask; public int ValidCount;
        public bool Has(int joint) => P != null && (ValidMask & (1 << joint)) != 0;
        public bool Full => P != null && ValidCount == HandJoint.Count;

        // Named fields from the joint arrays; Valid needs the ten joints the recognizer uses.
        public void FillNamedFromArrays()
        {
            if (P == null) { Valid = false; return; }
            int[] need = { HandJoint.Wrist, HandJoint.Palm, HandJoint.IndexProximal, HandJoint.IndexTip, HandJoint.MiddleProximal, HandJoint.MiddleTip,
                           HandJoint.RingProximal, HandJoint.RingTip, HandJoint.LittleProximal, HandJoint.LittleTip };
            bool ok = true; foreach (int n in need) ok &= Has(n);
            Wrist = P[HandJoint.Wrist]; Palm = P[HandJoint.Palm]; IndexProximal = P[HandJoint.IndexProximal]; IndexTip = P[HandJoint.IndexTip];
            MiddleProximal = P[HandJoint.MiddleProximal]; MiddleTip = P[HandJoint.MiddleTip]; RingProximal = P[HandJoint.RingProximal]; RingTip = P[HandJoint.RingTip];
            LittleProximal = P[HandJoint.LittleProximal]; LittleTip = P[HandJoint.LittleTip];
            HasThumb = Has(HandJoint.ThumbTip); ThumbTip = P[HandJoint.ThumbTip];
            Valid = ok;
        }
    }

    public sealed class BodyFrame
    {
        public double Time;
        public string Source = "?";
        public TrackedPose Head, LeftTracker, RightTracker, Chest;
        public HandJoints LeftJoints, RightJoints;
    }

    [Serializable]
    public class Calibration
    {
        public float shoulderDrop = 0.24f;      // head -> shoulder height
        public float shoulderHalfWidth = 0.19f;
        public float armReach = 0.62f;          // shoulder -> hand at full extension
        public float forwardYaw = 0f;           // named road at calibration: 0 = north
        public Vector3 leftTrackerToHand = new Vector3(0, -0.03f, 0);  // tracker local frame
        public Vector3 rightTrackerToHand = new Vector3(0, -0.03f, 0);
        public float chestYawOffset = 0f;       // chest tracker yaw minus body yaw
        public float mouthDrop = 0.09f, mouthForward = 0.09f; // mouth anchor from the head pose (whistle)
        public bool calibrated;
        // Live calibration results (LiveCalibration). Zero / identity = not measured yet.
        public float eyeHeight;                 // headset height standing straight (m)
        public Vector3 leftTrackerToWrist = new Vector3(0, -0.03f, 0), rightTrackerToWrist = new Vector3(0, -0.03f, 0); // tracker frame -> wrist joint (measured in calibration step 4)
        public Quaternion leftTrackerToHandRot = Quaternion.identity, rightTrackerToHandRot = Quaternion.identity; // tracker frame -> hand frame
        public bool trackerHandRotMeasuredL, trackerHandRotMeasuredR;
        public bool trackersIdentified, fingersVerifiedL, fingersVerifiedR;
    }

    [Serializable]
    public class GestureConfig
    {
        public float holdTime = 0.35f, rearmTime = 0.25f;
        public float extendEnter = 0.75f, extendStay = 0.65f;      // fraction of reach
        public float verticalEnter = 0.88f, verticalStay = 0.80f;  // dir.y
        public float lateralEnter = 0.85f, lateralStay = 0.75f;    // dot with body side axis
        public float lateralMaxY = 0.42f, lateralStayMaxY = 0.55f;
        public float nearHead = 0.28f;
        public float staleAfter = 0.3f;          // no runtime update for this long = lost (a stationary, updating pose stays valid)
        public float torsoStableTime = 0.6f, torsoStableDeg = 8f, axisSwitchDeg = 55f;
        public float baselineMin = 0.25f, baselineMax = 2.0f, baselineMaxDy = 0.4f;
        public float pointStableTime = 0.3f;
        public float fingerLossGrace = 0.25f;
        public float beckonToward = 0.10f, beckonSweep = 0.15f, beckonWindow = 0.7f;
        public float whistleRadius = 0.12f, whistleHold = 0.25f, whistleRearm = 0.20f;
        public float palmHold = 0.4f, palmFingersUp = 0.6f, palmMaxDy = 0.5f;
        public float headYawFree = 65f;          // head may turn this far from the torso without lowering torso confidence
        public float asymmetricReach = 0.30f;    // wrist-to-neck distance difference that marks a one-sided reach (no torso update)
        // General stop from the wrist tracker alone: a hand this far above the headset (m) is a raised arm.
        public float aboveHeadEnter = 0.15f, aboveHeadStay = 0.08f;
        // Torso heading continuity: per-step change accepted from the wrist baseline, or any change the headset agrees with.
        public float torsoMaxStepDeg = 25f, torsoHeadAgreeDeg = 50f;
        // A larger baseline change the head does not confirm is still accepted once it has held for this long and points within
        // this angle of the head (a real turn made while the arms were in a held pose); a crossed-wrist baseline points behind.
        public float baselinePersistTime = 0.5f, baselinePersistHeadDeg = 100f, baselinePersistDeg = 12f;
        // Visual body (avatar) when no wrist baseline is usable (trackers lost, one-arm pose, pointing): it follows the headset
        // once the head turns further than this from the body, like a real person whose shoulders follow the gaze.
        public float bodyFollowHeadDeg = 65f;
        public float bodySettleAfter = 1.0f, bodySettleRate = 45f;  // s without a baseline, then deg/s toward the gaze
        // Per-finger classification (sum of the three flexion angles, degrees) with hysteresis, and frames to confirm a hand pose.
        public float fingerExtendEnter = 44f, fingerExtendExit = 70f, fingerCurlEnter = 120f, fingerCurlExit = 100f;
        public int poseConfirmFrames = 3;
    }

    public enum ArmPose { None, Down, Vertical, Lateral }
    public enum TorsoSource { Calibration, ChestTracker, HandsBaseline, Held }

    // Turns a stream of BodyFrames into orders. Stateless about traffic: it only queries targets.
    public sealed class GestureRecognizer
    {
        public Calibration Cal = new Calibration();
        public GestureConfig Cfg = new GestureConfig();

        // Inspectable state (shown in HUD / log)
        public ArmPose LeftArm, RightArm;
        public string RawPose = "neutral", AcceptedPose = "neutral";
        public TorsoSource TorsoSrc = TorsoSource.Calibration;
        public float BodyYaw; public Axis BodyAxis = Axis.NorthSouth; public double TorsoHeldSince;
        public bool HeadValid, LeftTrackerValid, RightTrackerValid, LeftJointsValid, RightJointsValid, ChestValid;
        public string FingerPoseL = "-", FingerPoseR = "-", PointCandidate = "", LastNote = "";
        public bool TorsoConfident = true; public float HeadYawFromTorso; public bool WhistleHand; public string PalmCandidate = "";
        public float RawBaselineYaw = float.NaN;   // this step's wrist-baseline heading (NaN = not usable), for the rotation diagnostics
        // Avatar body heading: the torso heading whenever the wrists give one, otherwise dragged by the headset beyond bodyFollowHeadDeg.
        // Visual only: traffic orders use BodyYaw / BodyAxis, which a head turn never changes.
        public float AvatarYaw; public bool AvatarFromHead; public bool BaselineOptical;
        float baseCandYaw = float.NaN; double baseCandSince = -1, noBaselineSince = -1, lastTorsoT = -1;
        public readonly HandPoseClassifier HandL = new HandPoseClassifier(true), HandR = new HandPoseClassifier(false);

        string candidate = "neutral"; double candidateSince; double leftPoseAt = -1; string emittedFor = null; bool rearmedFlag;
        float torsoCandYaw; double torsoCandSince = -1;
        string pointId; double pointSince; double fingersLostSince = -1;
        readonly List<(double t, Vector3 p)> palmHist = new List<(double, Vector3)>();
        double beckonCooldownUntil;
        double whistleSince = -1; bool whistleArmed = true; double palmSince = -1; string palmId; bool palmArmed = true;

        public void ResetState(float yaw)
        {
            BodyYaw = yaw; AvatarYaw = yaw; AvatarFromHead = false; baseCandYaw = float.NaN; baseCandSince = -1; noBaselineSince = -1; lastTorsoT = -1; BodyAxis = Compass.AxisOfYaw(yaw); TorsoSrc = TorsoSource.Calibration;
            candidate = AcceptedPose = RawPose = "neutral"; emittedFor = null; leftPoseAt = -1; torsoCandSince = -1;
            pointId = null; palmHist.Clear(); fingersLostSince = -1; HandL.Reset(); HandR.Reset();
            whistleSince = -1; whistleArmed = true; palmSince = -1; palmId = null; palmArmed = true;
        }

        public Vector3 Mouth(BodyFrame f) => f.Head.Position + Vector3.down * Cal.mouthDrop + Flat(f.Head.Rotation * Vector3.forward).normalized * Cal.mouthForward;

        public Vector3 BodyForward => Quaternion.Euler(0, BodyYaw, 0) * Vector3.forward;
        public Vector3 BodyRight => Quaternion.Euler(0, BodyYaw, 0) * Vector3.right;
        public Vector3 Neck(BodyFrame f) { var hf = Flat(f.Head.Rotation * Vector3.forward); return f.Head.Position + Vector3.down * Cal.shoulderDrop - hf * 0.06f; }
        public Vector3 Shoulder(BodyFrame f, bool left) => Neck(f) + BodyRight * (left ? -Cal.shoulderHalfWidth : Cal.shoulderHalfWidth);
        static Vector3 OpticalWrist(HandJoints j) => j.P != null && j.Has(HandJoint.Wrist) ? j.P[HandJoint.Wrist] : j.Wrist;
        public Vector3 Hand(BodyFrame f, bool left)
        {
            var t = left ? f.LeftTracker : f.RightTracker;
            return t.Position + t.Rotation * (left ? Cal.leftTrackerToHand : Cal.rightTrackerToHand);
        }
        // Wrist joint position and hand orientation from the wrist tracker and its calibrated mounting offsets (avatar IK).
        public Vector3 TrackerWrist(BodyFrame f, bool left)
        {
            var t = left ? f.LeftTracker : f.RightTracker;
            return t.Position + t.Rotation * (left ? Cal.leftTrackerToWrist : Cal.rightTrackerToWrist);
        }
        public bool TrackerHandRotation(BodyFrame f, bool left, out Quaternion rot)
        {
            var t = left ? f.LeftTracker : f.RightTracker;
            bool measured = left ? Cal.trackerHandRotMeasuredL : Cal.trackerHandRotMeasuredR;
            rot = t.Rotation * (left ? Cal.leftTrackerToHandRot : Cal.rightTrackerToHandRot);
            return t.Valid && measured;
        }

        // targetQuery: (origin, dir) -> vehicle ids hit (sorted). travelDir: id -> travel direction of that car or null.
        public List<Order> Update(BodyFrame f, Func<Vector3, Vector3, List<string>> targetQuery, Func<string, Vector3?> travelDir, string selectedId)
        {
            var orders = new List<Order>();
            double t = f.Time;
            HeadValid = Fresh(f.Head.Valid, f.Head.Age);
            LeftTrackerValid = Fresh(f.LeftTracker.Valid, f.LeftTracker.Age);
            RightTrackerValid = Fresh(f.RightTracker.Valid, f.RightTracker.Age);
            ChestValid = Fresh(f.Chest.Valid, f.Chest.Age);
            LeftJointsValid = Fresh(f.LeftJoints.Valid, f.LeftJoints.Age);
            RightJointsValid = Fresh(f.RightJoints.Valid, f.RightJoints.Age);
            string src = f.Source;

            if (!HeadValid) { RawPose = "no head tracking"; LeftArm = RightArm = ArmPose.None; ExpireIfNeeded(orders, selectedId, src, t, false); return orders; }

            // per-finger classification with hysteresis and a short confirmation window; missing joints are never a pose
            FingerPoseL = HandL.Update(LeftJointsValid ? f.LeftJoints : default, Cfg);
            FingerPoseR = HandR.Update(RightJointsValid ? f.RightJoints : default, Cfg);

            // --- Torso heading ---
            UpdateTorso(f, t, orders, src);

            // --- Arm poses ---
            // A visible pointing hand, or an open hand while a car is selected (beckon), never counts as a lateral stop arm.
            bool sel = selectedId != null;
            // A palm-stop hand (open, fingers up, aimed at a car) is not a lateral arm either.
            LeftArm = LeftTrackerValid ? ClassifyArm(f, true, LeftArm, FingerPoseL == "point" || FingerPoseL == "palm" || (sel && FingerPoseL == "open")) : ArmPose.None;
            RightArm = RightTrackerValid ? ClassifyArm(f, false, RightArm, FingerPoseR == "point" || FingerPoseR == "palm" || (sel && FingerPoseR == "open")) : ArmPose.None;

            // Priority: vertical > lateral > finger gestures.
            string raw;
            if (LeftArm == ArmPose.Vertical || RightArm == ArmPose.Vertical) raw = "vertical";
            else if (LeftArm == ArmPose.Lateral && RightArm == ArmPose.Lateral) raw = "horizontal-both";
            else if (LeftArm == ArmPose.Lateral) raw = "horizontal-left";
            else if (RightArm == ArmPose.Lateral) raw = "horizontal-right";
            else raw = "neutral";
            RawPose = raw;

            // Rearm: the pose family that produced the last order must be left for rearmTime.
            if (emittedFor != null)
            {
                if (Family(raw) != Family(emittedFor)) { if (leftPoseAt < 0) leftPoseAt = t; if (t - leftPoseAt >= Cfg.rearmTime) rearmedFlag = true; }
                else leftPoseAt = -1;
            }
            if (raw != candidate) { candidate = raw; candidateSince = t; }
            if (t - candidateSince >= Cfg.holdTime && AcceptedPose != candidate)
            {
                AcceptedPose = candidate;
                bool rearmed = emittedFor == null || Family(candidate) != Family(emittedFor) || rearmedFlag;
                if (candidate != "neutral" && rearmed)
                {
                    if (candidate == "vertical") orders.Add(Order.Of(OrderKind.GeneralStop, src));
                    else orders.Add(Order.Of(OrderKind.Directional, src, BodyAxis));
                    emittedFor = candidate; leftPoseAt = -1; rearmedFlag = false;
                }
            }

            Whistle(f, t, orders, src);

            // --- Finger gestures (only while no arm order pose is active) ---
            bool armBusy = raw != "neutral";
            ExpireIfNeeded(orders, selectedId, src, t, armBusy);
            if (!armBusy) FingerGestures(f, t, orders, targetQuery, travelDir, selectedId, src);
            return orders;
        }

        static string Family(string pose) => pose.StartsWith("horizontal") ? "horizontal" : pose;

        ArmPose ClassifyArm(BodyFrame f, bool left, ArmPose prev, bool pointing)
        {
            Vector3 hand = Hand(f, left), sh = Shoulder(f, left);
            Vector3 v = hand - sh; float r = v.magnitude; if (r < 1e-4f) return ArmPose.Down;
            Vector3 d = v / r;
            if ((hand - f.Head.Position).magnitude < Cfg.nearHead) return ArmPose.Down; // head scratching, adjusting the headset
            bool stay = prev == ArmPose.Vertical;
            // Hand clearly above the head: general stop, whatever the elbow bend or the shoulder estimate (tracker only).
            if (hand.y - f.Head.Position.y > (stay ? Cfg.aboveHeadStay : Cfg.aboveHeadEnter) && Flat(hand - f.Head.Position).magnitude < 0.7f) return ArmPose.Vertical;
            if (r > Cal.armReach * (stay ? Cfg.extendStay : Cfg.extendEnter) && d.y > (stay ? Cfg.verticalStay : Cfg.verticalEnter)) return ArmPose.Vertical;
            stay = prev == ArmPose.Lateral;
            Vector3 side = left ? -BodyRight : BodyRight;
            Vector3 dh = Flat(d);
            float lat = Vector3.Dot(dh, side) * Flat(v).magnitude / r; // cosine to side axis, in 3D
            if (!pointing && r > Cal.armReach * (stay ? Cfg.extendStay : Cfg.extendEnter)
                && Mathf.Abs(d.y) < (stay ? Cfg.lateralStayMaxY : Cfg.lateralMaxY) && lat > (stay ? Cfg.lateralStay : Cfg.lateralEnter)) return ArmPose.Lateral;
            return ArmPose.Down;
        }

        // Torso heading from the wrist baseline (left -> right tracker identities from calibration, never from world X).
        // Continuous: every step that moves less than torsoMaxStepDeg is followed, so a real turn of any size is tracked; a larger jump
        // is accepted only when the headset agrees (recovery after an arm pose or tracking loss), so crossed wrists never flip it.
        // Held during pointing, palm stops, one-arm poses and one-sided reaches. The traffic axis changes only from a steady heading.
        void UpdateTorso(BodyFrame f, double t, List<Order> orders, string src)
        {
            float? yaw = null; TorsoSource s = TorsoSource.Held;
            bool aimed = FingerPoseL == "point" || FingerPoseL == "palm" || FingerPoseR == "point" || FingerPoseR == "palm";
            bool oneArm = (LeftArm == ArmPose.Vertical || LeftArm == ArmPose.Lateral) != (RightArm == ArmPose.Vertical || RightArm == ArmPose.Lateral);
            float headYaw = Compass.YawOf(Flat(f.Head.Rotation * Vector3.forward));
            HeadYawFromTorso = Mathf.DeltaAngle(BodyYaw, headYaw);
            TorsoConfident = Mathf.Abs(HeadYawFromTorso) <= Cfg.headYawFree || TorsoSrc == TorsoSource.HandsBaseline || TorsoSrc == TorsoSource.ChestTracker;
            RawBaselineYaw = float.NaN;
            if (ChestValid)
            {
                yaw = Compass.YawOf(Flat(f.Chest.Rotation * Vector3.forward)) - Cal.chestYawOffset; s = TorsoSource.ChestTracker;
            }
            else if (!aimed && !oneArm && ((LeftTrackerValid && RightTrackerValid) || (LeftJointsValid && RightJointsValid)))
            {
                // wrist trackers first; bare hands (no trackers) use the optical wrists while both hands are seen
                BaselineOptical = !(LeftTrackerValid && RightTrackerValid);
                Vector3 hl = BaselineOptical ? OpticalWrist(f.LeftJoints) : Hand(f, true), hr = BaselineOptical ? OpticalWrist(f.RightJoints) : Hand(f, false);
                Vector3 nk = Neck(f);
                if (Mathf.Abs((hl - nk).magnitude - (hr - nk).magnitude) > Cfg.asymmetricReach) { LastNote = "torso: one-sided reach ignored"; hl = hr; } // forces the baseline check to fail
                Vector3 b = Flat(hr - hl);
                if (b.magnitude >= Cfg.baselineMin && b.magnitude <= Cfg.baselineMax && Mathf.Abs(hr.y - hl.y) <= Cfg.baselineMaxDy)
                {
                    float y = Compass.YawOf(Vector3.Cross(b.normalized, Vector3.up));
                    RawBaselineYaw = y;
                    bool continuous = Mathf.Abs(Mathf.DeltaAngle(y, BodyYaw)) <= Cfg.torsoMaxStepDeg;
                    bool headAgrees = Mathf.Abs(Mathf.DeltaAngle(y, headYaw)) <= Cfg.torsoHeadAgreeDeg;
                    if (continuous || headAgrees) { yaw = y; s = TorsoSource.HandsBaseline; baseCandYaw = float.NaN; }
                    else
                    {
                        if (float.IsNaN(baseCandYaw) || Mathf.Abs(Mathf.DeltaAngle(y, baseCandYaw)) > Cfg.baselinePersistDeg) { baseCandYaw = y; baseCandSince = t; }
                        if (t - baseCandSince >= Cfg.baselinePersistTime && Mathf.Abs(Mathf.DeltaAngle(y, headYaw)) <= Cfg.baselinePersistHeadDeg)
                        { yaw = y; s = TorsoSource.HandsBaseline; baseCandYaw = float.NaN; LastNote = "torso: new heading held, accepted"; }
                        else LastNote = "torso: crossed/swapped hands rejected";
                    }
                }
            }
            if (yaw != null) { BodyYaw = Mathf.Repeat(yaw.Value, 360f); TorsoSrc = s; }
            else if (TorsoSrc == TorsoSource.ChestTracker || TorsoSrc == TorsoSource.HandsBaseline) { TorsoSrc = TorsoSource.Held; TorsoHeldSince = t; }
            float stepDt = lastTorsoT < 0 ? 0f : Mathf.Clamp((float)(t - lastTorsoT), 0f, 0.1f); lastTorsoT = t;
            if (yaw != null) { AvatarYaw = BodyYaw; AvatarFromHead = false; noBaselineSince = -1; }
            else
            {   // no usable baseline this step: the shoulders follow the gaze once the head turns past the free range,
                // and after a while without any baseline they settle behind the gaze (trackers lost, a long one-arm pose)
                if (noBaselineSince < 0) noBaselineSince = t;
                float d = Mathf.DeltaAngle(AvatarYaw, headYaw);
                if (Mathf.Abs(d) > Cfg.bodyFollowHeadDeg) { AvatarYaw = Mathf.Repeat(AvatarYaw + d - Mathf.Sign(d) * Cfg.bodyFollowHeadDeg, 360f); AvatarFromHead = true; }
                else if (t - noBaselineSince > Cfg.bodySettleAfter && Mathf.Abs(d) > 1f) { AvatarYaw = Mathf.Repeat(Mathf.MoveTowardsAngle(AvatarYaw, headYaw, Cfg.bodySettleRate * stepDt), 360f); AvatarFromHead = true; }
            }

            // traffic axis: only from a heading held within torsoStableDeg for torsoStableTime (a turn in progress changes nothing)
            bool stable = false;
            if (yaw != null)
            {
                if (torsoCandSince < 0 || Mathf.Abs(Mathf.DeltaAngle(BodyYaw, torsoCandYaw)) > Cfg.torsoStableDeg) { torsoCandYaw = BodyYaw; torsoCandSince = t; }
                stable = s == TorsoSource.ChestTracker || t - torsoCandSince >= Cfg.torsoStableTime;
            }
            else torsoCandSince = -1;
            if (stable && Compass.AngleToAxis(BodyYaw, BodyAxis) > Cfg.axisSwitchDeg)
            {
                BodyAxis = Compass.AxisOfYaw(BodyYaw);
                orders.Add(Order.Of(OrderKind.BodyAxis, src, BodyAxis));
            }
        }

        public string FingerPoseWithPalm(HandJoints j) => FingerPose(j, Cfg.palmFingersUp);

        public static string FingerPose(HandJoints j) => FingerPose(j, 2f);
        // "palm": open hand with the fingers pointing up (traffic stop palm). fingersUp > 1 disables it.
        public static string FingerPose(HandJoints j, float fingersUp)
        {
            bool Ext(Vector3 prox, Vector3 tip) => (tip - j.Wrist).magnitude - (prox - j.Wrist).magnitude > 0.045f;
            bool Curl(Vector3 prox, Vector3 tip) => (tip - j.Wrist).magnitude - (prox - j.Wrist).magnitude < 0.025f;
            bool ie = Ext(j.IndexProximal, j.IndexTip), me = Ext(j.MiddleProximal, j.MiddleTip), re = Ext(j.RingProximal, j.RingTip), le = Ext(j.LittleProximal, j.LittleTip);
            if (ie && Curl(j.MiddleProximal, j.MiddleTip) && Curl(j.RingProximal, j.RingTip) && Curl(j.LittleProximal, j.LittleTip)) return "point";
            if (ie && me && re && le) return (j.MiddleTip - j.Wrist).normalized.y > fingersUp ? "palm" : "open";
            return "other";
        }

        void ExpireIfNeeded(List<Order> orders, string selectedId, string src, double t, bool armBusy)
        {
            bool fingers = LeftJointsValid || RightJointsValid;
            if (fingers) { fingersLostSince = -1; return; }
            if (fingersLostSince < 0) fingersLostSince = t;
            pointId = null; palmHist.Clear(); PointCandidate = "";
            if (selectedId != null && t - fingersLostSince >= Cfg.fingerLossGrace)
                orders.Add(new Order { Kind = OrderKind.Expire, Source = src, Detail = "finger tracking lost" });
        }

        // Whistle: either hand held at the mouth. Attention only; re-arms once the hand leaves the mouth.
        void Whistle(BodyFrame f, double t, List<Order> orders, string src)
        {
            Vector3 mouth = Mouth(f); float best = float.MaxValue;
            if (LeftTrackerValid) best = Mathf.Min(best, (Hand(f, true) - mouth).magnitude);
            if (RightTrackerValid) best = Mathf.Min(best, (Hand(f, false) - mouth).magnitude);
            if (LeftJointsValid) best = Mathf.Min(best, Mathf.Min((f.LeftJoints.IndexTip - mouth).magnitude, (f.LeftJoints.Palm - mouth).magnitude));
            if (RightJointsValid) best = Mathf.Min(best, Mathf.Min((f.RightJoints.IndexTip - mouth).magnitude, (f.RightJoints.Palm - mouth).magnitude));
            WhistleHand = best <= Cfg.whistleRadius;
            if (best > Cfg.whistleRearm) { whistleArmed = true; whistleSince = -1; return; }
            if (!WhistleHand) { whistleSince = -1; return; }
            if (whistleSince < 0) whistleSince = t;
            if (whistleArmed && t - whistleSince >= Cfg.whistleHold) { orders.Add(Order.Of(OrderKind.Whistle, src)); whistleArmed = false; }
        }

        // Palm stop: arm out toward one car, open hand with fingers up, held still: targeted stop for that car.
        void PalmStop(BodyFrame f, double t, List<Order> orders, Func<Vector3, Vector3, List<string>> query, string src)
        {
            bool left = LeftJointsValid && FingerPoseL == "palm", right = RightJointsValid && FingerPoseR == "palm";
            if (!left && !right || query == null) { palmSince = -1; palmId = null; palmArmed = true; PalmCandidate = ""; return; }
            bool useLeft = !right;
            Vector3 sh = Shoulder(f, useLeft), hand = (useLeft ? f.LeftJoints : f.RightJoints).Palm, v = hand - sh;
            if (v.magnitude < Cal.armReach * Cfg.extendStay || Mathf.Abs(v.normalized.y) > Cfg.palmMaxDy) { palmSince = -1; PalmCandidate = "palm: extend the arm toward the car"; return; }
            var hits = query(sh, Flat(v).normalized);
            if (hits.Count != 1) { palmSince = -1; palmId = null; PalmCandidate = hits.Count == 0 ? "palm: no car" : "palm: ambiguous"; return; }
            if (palmId != hits[0]) { palmId = hits[0]; palmSince = t; palmArmed = true; }
            PalmCandidate = "palm -> " + palmId;
            if (palmArmed && t - palmSince >= Cfg.palmHold) { orders.Add(Order.Of(OrderKind.PalmStop, src, id: palmId)); palmArmed = false; }
        }

        void FingerGestures(BodyFrame f, double t, List<Order> orders, Func<Vector3, Vector3, List<string>> query, Func<string, Vector3?> travelDir, string selectedId, string src)
        {
            PalmStop(f, t, orders, query, src);
            // Pointing: either hand with valid joints.
            HandJoints? pj = null;
            if (LeftJointsValid && FingerPoseL == "point") pj = f.LeftJoints; else if (RightJointsValid && FingerPoseR == "point") pj = f.RightJoints;
            if (pj.HasValue && query != null)
            {
                var j = pj.Value;
                var hits = query(j.IndexTip, (j.IndexTip - j.IndexProximal).normalized);
                if (hits.Count > 1) { PointCandidate = "ambiguous: " + string.Join(",", hits); pointId = null; orders.Add(new Order { Kind = OrderKind.Expire, Source = src, Detail = "ambiguous hit" }); }
                else if (hits.Count == 1)
                {
                    if (pointId != hits[0]) { pointId = hits[0]; pointSince = t; }
                    PointCandidate = pointId;
                    if (t - pointSince >= Cfg.pointStableTime && selectedId != pointId) { orders.Add(Order.Of(OrderKind.Select, src, id: pointId)); pointSince = double.MaxValue; }
                }
                else { pointId = null; PointCandidate = "no target"; }
            }
            else { pointId = null; if (PointCandidate != "") PointCandidate = ""; }

            // Beckon: open hand comes toward the wearer, then sweeps toward the selected car's travel direction.
            HandJoints? oj = null;
            if (RightJointsValid && FingerPoseR == "open") oj = f.RightJoints; else if (LeftJointsValid && FingerPoseL == "open") oj = f.LeftJoints;
            if (oj == null || selectedId == null || t < beckonCooldownUntil) { palmHist.Clear(); return; }
            var travel = travelDir?.Invoke(selectedId);
            if (travel == null) { palmHist.Clear(); return; }
            palmHist.Add((t, oj.Value.Palm));
            while (palmHist.Count > 0 && t - palmHist[0].t > Cfg.beckonWindow * 2) palmHist.RemoveAt(0);
            Vector3 neck = Neck(f);
            // find a toward-body phase followed by a sweep phase
            for (int a = 0; a < palmHist.Count; a++)
            {
                float da = Flat(palmHist[a].p - neck).magnitude;
                for (int b = a + 1; b < palmHist.Count; b++)
                {
                    if (palmHist[b].t - palmHist[a].t > Cfg.beckonWindow) break;
                    if (da - Flat(palmHist[b].p - neck).magnitude < Cfg.beckonToward) continue;
                    for (int c = b + 1; c < palmHist.Count; c++)
                    {
                        if (palmHist[c].t - palmHist[b].t > Cfg.beckonWindow) break;
                        if (Vector3.Dot(Flat(palmHist[c].p - palmHist[b].p), Flat(travel.Value).normalized) >= Cfg.beckonSweep)
                        {
                            orders.Add(Order.Of(OrderKind.Beckon, src, id: selectedId));
                            palmHist.Clear(); beckonCooldownUntil = t + 1.0; return;
                        }
                    }
                }
            }
        }

        public static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0, v.z);

        // Valid = reported valid by the runtime AND updated recently. A pose the runtime stopped updating
        // (frozen at its old position) is lost; a stationary pose that keeps updating is valid.
        bool Fresh(bool valid, float age) => valid && age < Cfg.staleAfter;
    }
}

namespace TrafficDemo
{
    // Index-thumb pinch for the world-space menu: separate close / release distances, one click per pinch,
    // must release before the next click, cancelled (no click) when the hand stops being tracked.
    public sealed class PinchDetector
    {
        public float Close = 0.02f, Release = 0.04f;
        public bool Pinching { get; private set; }
        public float Distance { get; private set; } = 1f;
        public bool Update(HandJoints j)
        {
            if (!j.Valid || !j.HasThumb) { Pinching = false; Distance = 1f; return false; }
            Distance = (j.ThumbTip - j.IndexTip).magnitude;
            if (!Pinching && Distance < Close) { Pinching = true; return true; }
            if (Pinching && Distance > Release) Pinching = false;
            return false;
        }
    }
}
