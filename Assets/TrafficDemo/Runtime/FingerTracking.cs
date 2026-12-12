using UnityEngine;

namespace TrafficDemo
{
    public enum FingerState { Unknown, Curled, Partial, Extended }

    // One hand's pose from its own joints: each finger classified independently from the sum of its three flexion angles
    // (all 26 joints, HandPoseMath) with enter/exit hysteresis, then the hand pose confirmed over a few frames.
    // One-finger point = index extended, middle + ring + little curled (the thumb is judged separately and never counts as a
    // pointing finger). Missing joints are never a pose: the result is "lost". With only the ten named joints (no 26-joint data)
    // the earlier tip-distance test is used.
    public sealed class HandPoseClassifier
    {
        public readonly bool Left;
        public readonly FingerState[] State = new FingerState[5];   // thumb, index, middle, ring, little
        public readonly float[] Extension = new float[5];           // 0 curled .. 1 straight
        public readonly float[] Confidence = new float[5];          // distance from the nearest decision threshold, 0..1
        public string Pose { get; private set; } = "lost";
        public string Candidate { get; private set; } = "lost";
        public float PoseConfidence { get; private set; }
        public int ValidJoints { get; private set; }
        public bool UsingAngles { get; private set; }
        int candFrames; readonly float[] deg = new float[HandPoseMath.Values];

        public HandPoseClassifier(bool left) { Left = left; }

        public void Reset()
        {
            for (int i = 0; i < 5; i++) { State[i] = FingerState.Unknown; Extension[i] = 0; Confidence[i] = 0; }
            Pose = Candidate = "lost"; candFrames = 0; PoseConfidence = 0; ValidJoints = 0;
        }

        static FingerState Hyst(FingerState prev, float flex, GestureConfig c)
        {
            if (flex <= c.fingerExtendEnter || (prev == FingerState.Extended && flex <= c.fingerExtendExit)) return FingerState.Extended;
            if (flex >= c.fingerCurlEnter || (prev == FingerState.Curled && flex >= c.fingerCurlExit)) return FingerState.Curled;
            return FingerState.Partial;
        }
        static float Conf(FingerState s, float flex, GestureConfig c) => s switch
        {
            FingerState.Extended => Mathf.Clamp01((c.fingerExtendExit - flex) / 30f),
            FingerState.Curled => Mathf.Clamp01((flex - c.fingerCurlExit) / 30f),
            _ => Mathf.Clamp01(Mathf.Min(flex - c.fingerExtendEnter, c.fingerCurlEnter - flex) / 30f)
        };

        public string Update(in HandJoints j, GestureConfig cfg)
        {
            if (!j.Valid) { Reset(); ValidJoints = j.P != null ? j.ValidCount : 0; return Pose; }
            ValidJoints = j.P != null ? j.ValidCount : 10;
            if (j.Full && HandPoseMath.FingerAngles(j, Left, deg))
            {
                UsingAngles = true;
                for (int f = 1; f < 5; f++)
                {
                    float flex = deg[f * 3] + deg[f * 3 + 1] + deg[f * 3 + 2];
                    State[f] = Hyst(State[f], flex, cfg); Extension[f] = Mathf.Clamp01(1f - flex / 220f); Confidence[f] = Conf(State[f], flex, cfg);
                }
                float tflex = deg[1] + deg[2];
                State[0] = tflex <= 35f ? FingerState.Extended : tflex >= 80f ? FingerState.Curled : FingerState.Partial;
                Extension[0] = Mathf.Clamp01(1f - tflex / 140f); Confidence[0] = Mathf.Clamp01(Mathf.Abs(tflex - 57f) / 30f);
            }
            else
            {
                UsingAngles = false; // ten named joints only: tip beyond knuckle, relative to the wrist (m)
                Vector3[] prox = { j.IndexProximal, j.MiddleProximal, j.RingProximal, j.LittleProximal }, tip = { j.IndexTip, j.MiddleTip, j.RingTip, j.LittleTip };
                for (int f = 1; f < 5; f++)
                {
                    float d = (tip[f - 1] - j.Wrist).magnitude - (prox[f - 1] - j.Wrist).magnitude;
                    var prev = State[f];
                    State[f] = d > (prev == FingerState.Extended ? 0.040f : 0.045f) ? FingerState.Extended : d < (prev == FingerState.Curled ? 0.030f : 0.025f) ? FingerState.Curled : FingerState.Partial;
                    Extension[f] = Mathf.InverseLerp(0.01f, 0.07f, d); Confidence[f] = Mathf.Clamp01(Mathf.Abs(d - 0.035f) / 0.02f);
                }
                State[0] = FingerState.Unknown; Extension[0] = 0; Confidence[0] = 0;
            }
            FingerState I = State[1], M = State[2], R = State[3], L = State[4];
            string raw;
            if (I == FingerState.Extended && M == FingerState.Curled && R == FingerState.Curled && L == FingerState.Curled) raw = "point";
            else if (I == FingerState.Extended && M == FingerState.Extended && R == FingerState.Curled && L == FingerState.Curled) raw = "two";
            else if (I == FingerState.Extended && M == FingerState.Extended && R == FingerState.Extended && L == FingerState.Extended)
            {
                Vector3 mid = j.Full ? j.P[HandJoint.MiddleTip] : j.MiddleTip, w = j.Full ? j.P[HandJoint.Wrist] : j.Wrist;
                raw = (mid - w).normalized.y > cfg.palmFingersUp ? "palm" : "open";
            }
            else if (I == FingerState.Curled && M == FingerState.Curled && R == FingerState.Curled && L == FingerState.Curled) raw = "fist";
            else raw = "other";
            if (raw == Candidate) candFrames++; else { Candidate = raw; candFrames = 1; }
            if (candFrames >= Mathf.Max(1, cfg.poseConfirmFrames)) Pose = Candidate;
            PoseConfidence = Mathf.Min(Mathf.Min(Confidence[1], Confidence[2]), Mathf.Min(Confidence[3], Confidence[4]));
            return Pose;
        }

        public static string Short(FingerState s) => s switch { FingerState.Extended => "EXT", FingerState.Curled => "curl", FingerState.Partial => "half", _ => "--" };
    }
}
