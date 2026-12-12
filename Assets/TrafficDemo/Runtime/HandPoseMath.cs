using UnityEngine;

namespace TrafficDemo
{
    // Measured hand pose from the 26 tracked joint POSITIONS only (no dependence on the runtime's joint-axis convention).
    // Angles are flexion toward the palm in degrees, clamped to anatomical ranges. 15 values: thumb, index, middle, ring,
    // little; per finger: base joint, middle joint, end joint (avatar bones 1, 2, 3).
    public static class HandPoseMath
    {
        public const int Values = 15;
        // Flexion ranges (deg). Thumb: CMC opposition, MCP, IP. Fingers: MCP, PIP, DIP.
        public static readonly float[] MaxFlex = { 50f, 60f, 80f, 90f, 105f, 80f, 90f, 105f, 80f, 90f, 105f, 80f, 90f, 105f, 80f };
        public const float MaxHyperextension = 10f;

        static readonly int[][] FingerChains =
        {
            new[] { HandJoint.IndexMetacarpal, HandJoint.IndexProximal, HandJoint.IndexIntermediate, HandJoint.IndexDistal, HandJoint.IndexTip },
            new[] { HandJoint.MiddleMetacarpal, HandJoint.MiddleProximal, HandJoint.MiddleIntermediate, HandJoint.MiddleDistal, HandJoint.MiddleTip },
            new[] { HandJoint.RingMetacarpal, HandJoint.RingProximal, HandJoint.RingIntermediate, HandJoint.RingDistal, HandJoint.RingTip },
            new[] { HandJoint.LittleMetacarpal, HandJoint.LittleProximal, HandJoint.LittleIntermediate, HandJoint.LittleDistal, HandJoint.LittleTip },
        };

        // Bones for the debug skeleton overlay: pairs of joint indices.
        public static readonly int[] Bones =
        {
            HandJoint.Wrist, HandJoint.ThumbMetacarpal, HandJoint.ThumbMetacarpal, HandJoint.ThumbProximal, HandJoint.ThumbProximal, HandJoint.ThumbDistal, HandJoint.ThumbDistal, HandJoint.ThumbTip,
            HandJoint.Wrist, HandJoint.IndexMetacarpal, HandJoint.IndexMetacarpal, HandJoint.IndexProximal, HandJoint.IndexProximal, HandJoint.IndexIntermediate, HandJoint.IndexIntermediate, HandJoint.IndexDistal, HandJoint.IndexDistal, HandJoint.IndexTip,
            HandJoint.Wrist, HandJoint.MiddleMetacarpal, HandJoint.MiddleMetacarpal, HandJoint.MiddleProximal, HandJoint.MiddleProximal, HandJoint.MiddleIntermediate, HandJoint.MiddleIntermediate, HandJoint.MiddleDistal, HandJoint.MiddleDistal, HandJoint.MiddleTip,
            HandJoint.Wrist, HandJoint.RingMetacarpal, HandJoint.RingMetacarpal, HandJoint.RingProximal, HandJoint.RingProximal, HandJoint.RingIntermediate, HandJoint.RingIntermediate, HandJoint.RingDistal, HandJoint.RingDistal, HandJoint.RingTip,
            HandJoint.Wrist, HandJoint.LittleMetacarpal, HandJoint.LittleMetacarpal, HandJoint.LittleProximal, HandJoint.LittleProximal, HandJoint.LittleIntermediate, HandJoint.LittleIntermediate, HandJoint.LittleDistal, HandJoint.LittleDistal, HandJoint.LittleTip,
            HandJoint.IndexProximal, HandJoint.MiddleProximal, HandJoint.MiddleProximal, HandJoint.RingProximal, HandJoint.RingProximal, HandJoint.LittleProximal,
        };

        // Palm normal (out of the palm), from wrist, index and little knuckles. Works for both hands in Unity's left-handed space.
        public static bool PalmNormal(in HandJoints j, bool left, out Vector3 n)
        {
            Vector3 w, ip, lp;
            if (j.P != null && j.Has(HandJoint.Wrist) && j.Has(HandJoint.IndexProximal) && j.Has(HandJoint.LittleProximal)) { w = j.P[HandJoint.Wrist]; ip = j.P[HandJoint.IndexProximal]; lp = j.P[HandJoint.LittleProximal]; }
            else if (j.Valid) { w = j.Wrist; ip = j.IndexProximal; lp = j.LittleProximal; }
            else { n = Vector3.zero; return false; }
            n = Vector3.Cross(ip - w, lp - w) * (left ? 1f : -1f);
            if (n.sqrMagnitude < 1e-8f) return false;
            n.Normalize(); return true;
        }

        // Hand frame: forward = wrist toward the middle knuckle, up = back of the hand.
        public static bool HandRotation(in HandJoints j, bool left, out Quaternion rot)
        {
            rot = Quaternion.identity;
            if (!PalmNormal(j, left, out var n)) return false;
            Vector3 w = j.P != null && j.Has(HandJoint.Wrist) ? j.P[HandJoint.Wrist] : j.Wrist;
            Vector3 mid = j.P != null && j.Has(HandJoint.MiddleProximal) ? j.P[HandJoint.MiddleProximal] : j.MiddleProximal;
            Vector3 fwd = mid - w; if (fwd.sqrMagnitude < 1e-8f) return false;
            rot = Quaternion.LookRotation(fwd.normalized, -n); return true;
        }

        // Flexion between two consecutive bone directions; positive = rotation about `axis` the way fingers close.
        // axis = Cross(finger base direction, palm normal), fixed per finger, so the sign stays right past 90 deg (a fist).
        public static float Bend(Vector3 a, Vector3 b, Vector3 axis)
        {
            if (a.sqrMagnitude < 1e-10f || b.sqrMagnitude < 1e-10f || axis.sqrMagnitude < 1e-12f) return 0f;
            axis.Normalize();
            a -= Vector3.Dot(a, axis) * axis; b -= Vector3.Dot(b, axis) * axis; // flexion plane only: sideways spread is not flexion
            if (a.sqrMagnitude < 1e-10f || b.sqrMagnitude < 1e-10f) return 0f;
            a.Normalize(); b.Normalize();
            float ang = Vector3.Angle(a, b);
            return Vector3.Dot(Vector3.Cross(a, b), axis) >= 0f ? ang : -ang;
        }

        static float Clamp(int i, float v) => Mathf.Clamp(v, -MaxHyperextension, MaxFlex[i]);

        // Measured flexion from all 26 joints. False (and the array untouched) when any needed joint is missing.
        public static bool FingerAngles(in HandJoints j, bool left, float[] deg)
        {
            if (!j.Full || !PalmNormal(j, left, out var n)) return false;
            var P = j.P;
            // thumb: opposition = elevation of the metacarpal toward the palm; then MCP and IP flexion
            Vector3 tm = P[HandJoint.ThumbProximal] - P[HandJoint.ThumbMetacarpal], tp = P[HandJoint.ThumbDistal] - P[HandJoint.ThumbProximal], td = P[HandJoint.ThumbTip] - P[HandJoint.ThumbDistal];
            float elev = tm.sqrMagnitude > 1e-10f ? Mathf.Asin(Mathf.Clamp(Vector3.Dot(tm.normalized, n), -1f, 1f)) * Mathf.Rad2Deg : 0f;
            Vector3 ta = Vector3.Cross(tm, n);
            deg[0] = Clamp(0, elev + 10f); deg[1] = Clamp(1, Bend(tm, tp, ta)); deg[2] = Clamp(2, Bend(tp, td, ta));
            for (int f = 0; f < 4; f++)
            {
                var c = FingerChains[f];
                Vector3 meta = P[c[1]] - P[c[0]], prox = P[c[2]] - P[c[1]], mid = P[c[3]] - P[c[2]], dist = P[c[4]] - P[c[3]];
                Vector3 axis = Vector3.Cross(meta, n);
                int b = 3 + f * 3;
                deg[b] = Clamp(b, Bend(meta, prox, axis)); deg[b + 1] = Clamp(b + 1, Bend(prox, mid, axis)); deg[b + 2] = Clamp(b + 2, Bend(mid, dist, axis));
            }
            return true;
        }

        // Mean finger flexion (index..little), 0 = open, ~90+ = fist. Used by calibration and diagnostics.
        public static float MeanFlex(float[] deg) { float s = 0; for (int i = 3; i < Values; i++) s += deg[i]; return s / 12f; }

        // Five 0..1 curl values (the older estimate from tips only) to per-joint degrees, for sources without all 26 joints.
        public static void CurlToDegrees(float[] curl, float[] deg)
        {
            for (int f = 0; f < 5; f++)
            {
                float c = Mathf.Clamp01(curl[f]);
                float[] share = f == 0 ? new[] { 0.25f, 0.6f, 0.75f } : new[] { 0.9f, 1.1f, 0.85f };
                for (int k = 0; k < 3; k++) deg[f * 3 + k] = Mathf.Min(MaxFlex[f * 3 + k], c * 80f * share[k]);
            }
        }

        // Synthetic hand from flexion angles (rehearsal body and tests; never used for live input).
        // fwd: wrist toward the knuckles; palm: palm normal (perpendicular to fwd).
        public static HandJoints BuildHand(Vector3 wrist, Vector3 fwd, Vector3 palm, bool left, float[] deg)
        {
            fwd.Normalize(); palm = (palm - Vector3.Dot(palm, fwd) * fwd).normalized;
            Vector3 thumbSide = Vector3.Cross(fwd, palm) * (left ? 1f : -1f);
            var P = new Vector3[HandJoint.Count]; var Rt = new Quaternion[HandJoint.Count];
            P[HandJoint.Wrist] = wrist; P[HandJoint.Palm] = wrist + fwd * 0.045f;
            float[] across = { 0.022f, 0f, -0.018f, -0.034f }, metaLen = { 0.068f, 0.066f, 0.062f, 0.058f };
            float[][] len = { new[] { 0.040f, 0.025f, 0.022f }, new[] { 0.045f, 0.028f, 0.023f }, new[] { 0.042f, 0.027f, 0.022f }, new[] { 0.033f, 0.020f, 0.020f } };
            for (int f = 0; f < 4; f++)
            {
                var c = FingerChains[f];
                Vector3 baseP = wrist + thumbSide * across[f] * 0.3f;
                P[c[0]] = baseP; P[c[1]] = wrist + fwd * metaLen[f] + thumbSide * across[f];
                Vector3 u = (P[c[1]] - P[c[0]]).normalized; // each finger flexes in the plane of its metacarpal and the palm normal
                float acc = 0f; Vector3 at = P[c[1]];
                for (int k = 0; k < 3; k++)
                {
                    acc += deg[3 + f * 3 + k];
                    Vector3 dir = Mathf.Cos(acc * Mathf.Deg2Rad) * u + Mathf.Sin(acc * Mathf.Deg2Rad) * palm;
                    at += dir * len[f][k]; P[c[k + 2]] = at;
                }
            }
            // thumb
            float elev = (deg[0] - 10f) * Mathf.Deg2Rad;
            Vector3 d0 = (fwd * 0.55f + thumbSide * 0.83f).normalized;
            d0 = (Mathf.Cos(elev) * d0 + Mathf.Sin(elev) * palm).normalized;
            Vector3 v = (palm - Vector3.Dot(palm, d0) * d0).normalized;
            P[HandJoint.ThumbMetacarpal] = wrist + fwd * 0.02f + thumbSide * 0.02f;
            P[HandJoint.ThumbProximal] = P[HandJoint.ThumbMetacarpal] + d0 * 0.045f;
            float ta = 0f; Vector3 tp = P[HandJoint.ThumbProximal]; float[] tl = { 0.032f, 0.026f };
            for (int k = 0; k < 2; k++)
            {
                ta += deg[1 + k];
                Vector3 dir = Mathf.Cos(ta * Mathf.Deg2Rad) * d0 + Mathf.Sin(ta * Mathf.Deg2Rad) * v;
                tp += dir * tl[k]; P[HandJoint.ThumbDistal + k] = tp;
            }
            for (int i = 0; i < HandJoint.Count; i++) Rt[i] = Quaternion.LookRotation(fwd, -palm);
            var h = new HandJoints { P = P, R = Rt, ValidMask = (1 << HandJoint.Count) - 1, ValidCount = HandJoint.Count };
            h.FillNamedFromArrays();
            return h;
        }

        public static readonly float[] RelaxedDeg = { 15f, 15f, 15f, 20f, 25f, 15f, 25f, 30f, 18f, 28f, 32f, 20f, 32f, 35f, 22f };
        public static readonly float[] PointDeg = { 35f, 45f, 40f, 0f, 0f, 0f, 85f, 100f, 70f, 85f, 100f, 70f, 85f, 100f, 70f };
        public static readonly float[] OpenDeg = new float[Values];
    }
}
