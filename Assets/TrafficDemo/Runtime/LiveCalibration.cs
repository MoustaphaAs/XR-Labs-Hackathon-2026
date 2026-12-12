using System.Collections.Generic;
using System.Text;
using UnityEngine;

namespace TrafficDemo
{
    public struct TrackerSample { public string Key, Name; public bool Valid; public Vector3 Pos; public Quaternion Rot; }

    // Guided calibration when entering VR. Pure logic: LiveXRInputSource feeds it raw poses every tick; tests feed synthetic ones.
    // Every step advances on a measured condition held for a moment, never on a timer alone; a step that cannot be met
    // times out with a warning (e.g. no trackers -> bare-hand mode), and Skip() moves on by hand.
    // All inputs share one tracking space (alignment identity while calibrating). Offsets are stored in the tracker's own frame,
    // so the final re-alignment does not change them.
    public sealed class LiveCalibration
    {
        public const int Steps = 8;
        public enum S { Headset, Trackers, Identify, HandsFront, OpenClose, Stretch, Lower, Confirm }
        public int Step { get; private set; } = -1;
        public bool Running => Step >= 0;
        public string LeftKey { get; private set; }
        public string RightKey { get; private set; }
        public float AlignYaw { get; private set; }
        public Vector3 AlignPos { get; private set; }
        public bool AlignReady { get; private set; }
        public float HoldProgress { get; private set; }
        public float MeasuredSpan { get; private set; }
        public float TorsoYaw { get; private set; } = float.NaN;
        public readonly List<string> Events = new List<string>();
        public readonly List<string> Warnings = new List<string>();   // Loc keys, optional "|arg"
        public readonly bool[] Done = new bool[Steps];

        // timeouts (s) per step; Headset waits forever
        public static readonly float[] Timeout = { float.PositiveInfinity, 25f, 30f, 25f, 20f, 25f, 15f, 30f };
        public const float TrackerMaxDistance = 1.5f; // devices farther than this from the headset are not on the player

        double stepStart, holdSince = -1;
        Vector3 holdHeadStart;
        Vector3 offPosL, offPosR, offPalmL, offPalmR; Vector4 offRotL, offRotR; int offNL, offNR;
        bool openL, closedL, openR, closedR, everFullL, everFullR;
        float spanSum; int spanN; Vector3 wristVecSum;
        readonly float[] deg = new float[HandPoseMath.Values];
        // last inputs, for the status display
        bool lastHead; int lastTrackers; int lastJointsL, lastJointsR; float lastFlexL = -1, lastFlexR = -1;

        public void Begin(double now)
        {
            Step = 0; stepStart = now; holdSince = -1; HoldProgress = 0;
            LeftKey = RightKey = null; AlignReady = false; AlignYaw = 0; AlignPos = Vector3.zero; TorsoYaw = float.NaN; MeasuredSpan = 0;
            Warnings.Clear(); for (int i = 0; i < Steps; i++) Done[i] = false;
            offPosL = offPosR = offPalmL = offPalmR = Vector3.zero; offRotL = offRotR = Vector4.zero; offNL = offNR = 0;
            openL = closedL = openR = closedR = everFullL = everFullR = false; spanSum = 0; spanN = 0; wristVecSum = Vector3.zero;
            Events.Add("calibration_start");
        }

        public void Skip(double now) { if (!Running) return; Warnings.Add("w_skipped|" + (Step + 1)); Events.Add("calibration_skip " + (Step + 1)); Next(now, false); }

        void Next(double now, bool ok)
        {
            Done[Step] = ok; Step++; stepStart = now; holdSince = -1; HoldProgress = 0;
        }

        bool Hold(bool cond, double now, double secs)
        {
            if (!cond) { holdSince = -1; HoldProgress = 0; return false; }
            if (holdSince < 0) holdSince = now;
            HoldProgress = Mathf.Clamp01((float)((now - holdSince) / secs));
            return now - holdSince >= secs;
        }

        static float Yaw(Vector3 v) => Mathf.Atan2(v.x, v.z) * Mathf.Rad2Deg;

        List<TrackerSample> Near(TrackedPose head, IList<TrackerSample> trk)
        {
            var l = new List<TrackerSample>();
            foreach (var t in trk) if (t.Valid && (!head.Valid || (t.Pos - head.Position).magnitude < TrackerMaxDistance)) l.Add(t);
            return l;
        }
        static bool Find(IList<TrackerSample> trk, string key, out TrackerSample s)
        {
            foreach (var t in trk) if (t.Key == key && t.Valid) { s = t; return true; }
            s = default; return false;
        }

        public void Tick(double now, TrackedPose head, IList<TrackerSample> trk, in HandJoints L, in HandJoints R, Calibration cal)
        {
            var near = Near(head, trk);
            lastHead = head.Valid; lastTrackers = near.Count; lastJointsL = L.P != null ? L.ValidCount : 0; lastJointsR = R.P != null ? R.ValidCount : 0;
            lastFlexL = HandPoseMath.FingerAngles(L, true, deg) ? HandPoseMath.MeanFlex(deg) : -1;
            lastFlexR = HandPoseMath.FingerAngles(R, false, deg) ? HandPoseMath.MeanFlex(deg) : -1;
            everFullL |= L.Full; everFullR |= R.Full;
            if (!Running) return;
            bool timedOut = now - stepStart > Timeout[Step];
            float eye = head.Valid ? head.Position.y : 1.65f, shoulderY = eye * (1f - 0.126f);
            bool haveL = Find(trk, LeftKey, out var tl), haveR = Find(trk, RightKey, out var tr);

            switch ((S)Step)
            {
                case S.Headset:
                    if (Hold(head.Valid, now, 0.5)) Next(now, true);
                    break;

                case S.Trackers:
                    if (Hold(near.Count >= 2, now, 1.0)) { Events.Add($"trackers_found {near.Count}"); Next(now, true); }
                    else if (timedOut)
                    {
                        Warnings.Add(near.Count == 0 ? "w_no_trackers" : "w_one_tracker");
                        cal.trackersIdentified = false; Events.Add($"trackers_missing {near.Count}");
                        Next(now, false); Next(now, false); // nothing to identify
                    }
                    break;

                case S.Identify:
                {
                    string l = null, r = null;
                    if (L.Valid && R.Valid && near.Count >= 2)
                    {
                        // both hands visible: the tracker nearest each optical wrist
                        l = Nearest(near, L.Wrist, null, 0.22f); r = Nearest(near, R.Wrist, l, 0.22f);
                        if (l == r) r = null;
                    }
                    if ((l == null || r == null) && head.Valid && near.Count >= 2)
                    {
                        // or: the one tracker raised above the head is the LEFT wrist
                        TrackerSample up = default; int ups = 0; bool othersLow = true;
                        foreach (var t in near) { if (t.Pos.y > eye - 0.05f) { up = t; ups++; } }
                        foreach (var t in near) if (t.Key != up.Key && t.Pos.y > eye - 0.35f) othersLow = false;
                        if (ups == 1 && othersLow) { l = up.Key; r = Nearest(near, head.Position, l, TrackerMaxDistance); }
                    }
                    if (Hold(l != null && r != null, now, 0.6))
                    {
                        LeftKey = l; RightKey = r; cal.trackersIdentified = true;
                        Events.Add($"role LEFT={Name(trk, l)} RIGHT={Name(trk, r)}"); Next(now, true);
                    }
                    else if (timedOut) { cal.trackersIdentified = false; Warnings.Add("w_roles"); Events.Add("roles_unidentified"); Next(now, false); }
                    break;
                }

                case S.HandsFront:
                {
                    bool both = L.Full && R.Full;
                    if (both && head.Valid)
                    {
                        if (haveL) Accumulate(tl, L, true); if (haveR) Accumulate(tr, R, false);
                    }
                    if (Hold(both, now, 1.0)) { Commit(cal); Next(now, true); }
                    else if (timedOut)
                    {
                        Commit(cal);
                        Warnings.Add(!everFullL && !everFullR ? "w_hands_none" : "w_hands_one");
                        Next(now, false);
                    }
                    break;
                }

                case S.OpenClose:
                {
                    if (lastFlexL >= 0) { openL |= lastFlexL < 25f; closedL |= lastFlexL > 55f; }
                    if (lastFlexR >= 0) { openR |= lastFlexR < 25f; closedR |= lastFlexR > 55f; }
                    bool needL = everFullL, needR = everFullR;
                    bool ok = (needL || needR) && (!needL || (openL && closedL)) && (!needR || (openR && closedR));
                    if (Hold(ok, now, 0.3)) { cal.fingersVerifiedL = openL && closedL; cal.fingersVerifiedR = openR && closedR; Next(now, true); }
                    else if (timedOut || (!needL && !needR && now - stepStart > 2.0))
                    {
                        cal.fingersVerifiedL = openL && closedL; cal.fingersVerifiedR = openR && closedR;
                        Warnings.Add("w_openclose");
                        Next(now, false);
                    }
                    break;
                }

                case S.Stretch:
                {
                    if (!cal.trackersIdentified) { Next(now, false); break; }
                    Vector3 wl = haveL ? tl.Pos + tl.Rot * cal.leftTrackerToWrist : default, wr = haveR ? tr.Pos + tr.Rot * cal.rightTrackerToWrist : default;
                    Vector3 v = wr - wl; v.y = 0;
                    bool cond = haveL && haveR && Mathf.Abs(wl.y - shoulderY) < 0.22f && Mathf.Abs(wr.y - shoulderY) < 0.22f && v.magnitude > 1.1f;
                    if (cond) { spanSum += (wr - wl).magnitude; spanN++; wristVecSum += v; } else { spanSum = 0; spanN = 0; wristVecSum = Vector3.zero; }
                    if (Hold(cond, now, 1.0))
                    {
                        MeasuredSpan = spanSum / Mathf.Max(1, spanN);
                        float stature = eye / 0.936f, half = Mathf.Clamp(0.108f * stature, 0.15f, 0.24f);
                        cal.shoulderHalfWidth = half;
                        cal.armReach = Mathf.Clamp(MeasuredSpan * 0.5f - half + 0.06f, 0.45f, 0.85f); // shoulder -> palm
                        TorsoYaw = Yaw(Vector3.Cross(wristVecSum.normalized, Vector3.up));
                        Events.Add($"stretch span={MeasuredSpan:0.00} reach={cal.armReach:0.00} torsoYaw={TorsoYaw:0}");
                        Next(now, true);
                    }
                    else if (timedOut) { Warnings.Add("w_stretch"); Next(now, false); }
                    break;
                }

                case S.Lower:
                {
                    if (!cal.trackersIdentified) { Next(now, false); break; }
                    bool cond = haveL && haveR && tl.Pos.y < eye - 0.55f && tr.Pos.y < eye - 0.55f;
                    if (Hold(cond, now, 1.0)) Next(now, true);
                    else if (timedOut) { Warnings.Add("w_lower"); Next(now, false); }
                    break;
                }

                case S.Confirm:
                {
                    Vector3 fwd = head.Valid ? head.Rotation * Vector3.forward : Vector3.forward;
                    if (holdSince < 0) holdHeadStart = head.Position;
                    bool still = head.Valid && (head.Position - holdHeadStart).magnitude < 0.04f && Mathf.Abs(fwd.y) < 0.4f;
                    if (!still) holdHeadStart = head.Position;
                    if (Hold(still, now, 1.5))
                    {
                        cal.eyeHeight = head.Position.y;
                        cal.shoulderDrop = 0.126f * cal.eyeHeight;
                        float headYaw = Yaw(new Vector3(fwd.x, 0, fwd.z));
                        float bodyYaw = headYaw;
                        if (!float.IsNaN(TorsoYaw) && Mathf.Abs(Mathf.DeltaAngle(headYaw, TorsoYaw)) < 35f) bodyYaw = TorsoYaw;
                        else if (!float.IsNaN(TorsoYaw)) Warnings.Add("w_turned");
                        AlignYaw = -bodyYaw; var q = Quaternion.Euler(0, AlignYaw, 0);
                        AlignPos = -(q * new Vector3(head.Position.x, 0, head.Position.z));
                        AlignReady = true; cal.forwardYaw = 0;
                        cal.calibrated = cal.trackersIdentified;
                        Done[Step] = true; Step = -1; HoldProgress = 0;
                        Events.Add($"calibration_end calibrated={cal.calibrated} eye={cal.eyeHeight:0.00} reach={cal.armReach:0.00} fingersL={cal.fingersVerifiedL} fingersR={cal.fingersVerifiedR}");
                    }
                    break;
                }
            }
        }

        void Accumulate(TrackerSample t, in HandJoints h, bool left)
        {
            var inv = Quaternion.Inverse(t.Rot);
            Vector3 pw = inv * (h.P[HandJoint.Wrist] - t.Pos), pp = inv * (h.P[HandJoint.Palm] - t.Pos);
            if (!HandPoseMath.HandRotation(h, left, out var hr)) return;
            var q = inv * hr; var v = new Vector4(q.x, q.y, q.z, q.w);
            ref Vector4 acc = ref left ? ref offRotL : ref offRotR;
            if (Vector4.Dot(acc, v) < 0) v = -v; // same hemisphere before averaging
            acc += v;
            if (left) { offPosL += pw; offPalmL += pp; offNL++; } else { offPosR += pw; offPalmR += pp; offNR++; }
        }

        void Commit(Calibration cal)
        {
            const float maxOffset = 0.15f; // the tracker sits on the wrist or the back of the hand
            if (offNL > 5)
            {
                Vector3 w = offPosL / offNL, p = offPalmL / offNL;
                if (w.magnitude < maxOffset) { cal.leftTrackerToWrist = w; cal.leftTrackerToHand = p.magnitude < maxOffset ? p : cal.leftTrackerToHand; }
                var q = offRotL.normalized; cal.leftTrackerToHandRot = new Quaternion(q.x, q.y, q.z, q.w); cal.trackerHandRotMeasuredL = true;
                Events.Add($"mount LEFT wrist={w.x:0.000},{w.y:0.000},{w.z:0.000}");
            }
            if (offNR > 5)
            {
                Vector3 w = offPosR / offNR, p = offPalmR / offNR;
                if (w.magnitude < maxOffset) { cal.rightTrackerToWrist = w; cal.rightTrackerToHand = p.magnitude < maxOffset ? p : cal.rightTrackerToHand; }
                var q = offRotR.normalized; cal.rightTrackerToHandRot = new Quaternion(q.x, q.y, q.z, q.w); cal.trackerHandRotMeasuredR = true;
                Events.Add($"mount RIGHT wrist={w.x:0.000},{w.y:0.000},{w.z:0.000}");
            }
        }

        static string Nearest(List<TrackerSample> near, Vector3 p, string exclude, float maxDist)
        {
            string best = null; float bd = maxDist;
            foreach (var t in near) { if (t.Key == exclude) continue; float d = (t.Pos - p).magnitude; if (d < bd) { bd = d; best = t.Key; } }
            return best;
        }
        static string Name(IList<TrackerSample> trk, string key) { foreach (var t in trk) if (t.Key == key) return t.Name ?? key; return key; }

        public string PromptKey => Step < 0 ? "cal_done" : "cal_s" + (Step + 1);

        // Live status for the calibration panel (localized).
        public string Status(Calibration cal)
        {
            var sb = new StringBuilder();
            string Mark(bool ok) => ok ? "●" : "○";
            sb.Append($"{Mark(lastHead)} {Loc.T("cal_headset")}    {Mark(lastTrackers >= 2)} {Loc.T("cal_trackers", lastTrackers)}");
            if (LeftKey != null) sb.Append("  L/R ●");
            sb.Append('\n');
            sb.Append($"{Mark(lastJointsL == HandJoint.Count)} {Loc.T("cal_hand_l", lastJointsL)}    {Mark(lastJointsR == HandJoint.Count)} {Loc.T("cal_hand_r", lastJointsR)}");
            if (lastFlexL >= 0 || lastFlexR >= 0) sb.Append($"    {Loc.T("cal_grip", lastFlexL < 0 ? "-" : lastFlexL.ToString("0"), lastFlexR < 0 ? "-" : lastFlexR.ToString("0"))}");
            sb.Append('\n');
            for (int i = 0; i < Steps; i++) sb.Append(i == Step ? "► " : Done[i] ? "● " : "○ ");
            if (Running && HoldProgress > 0) sb.Append($"   {Mathf.RoundToInt(HoldProgress * 100)}%");
            if (Step == (int)S.OpenClose) sb.Append($"\nL {(openL ? "●" : "○")}{(closedL ? "●" : "○")}   R {(openR ? "●" : "○")}{(closedR ? "●" : "○")}");
            if (Step == (int)S.Confirm || !Running) sb.Append('\n').Append(Loc.T("cal_height", (cal.eyeHeight > 0 ? cal.eyeHeight : 0f).ToString("0.00"), cal.armReach.ToString("0.00")));
            foreach (var w in Warnings) { var k = w.Split('|'); sb.Append("\n! ").Append(k.Length > 1 ? Loc.T(k[0], k[1]) : Loc.T(k[0])); }
            return sb.ToString();
        }
    }
}
