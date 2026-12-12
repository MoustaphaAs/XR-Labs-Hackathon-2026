using System;
using UnityEngine;

namespace TrafficDemo
{
    // Drives a skinned officer from the recognizer's view of the body: torso yaw (never head yaw), two-bone arm IK to the
    // tracked wrists, head rotation from the headset, finger curl from hand-tracking joints. Read-only with respect to
    // gestures: nothing here is ever fed back into the recognizer.
    public sealed class OfficerAvatar : MonoBehaviour
    {
        public enum RigKind { CCBase, Mixamo }
        public RigKind rig = RigKind.CCBase;
        public bool firstPerson;              // headless body under the headset camera
        [Tooltip("Scale so the model's shoulders sit at head height minus the calibrated shoulder drop.")]
        public bool autoScale = true;

        sealed class Arm { public Transform upper, fore, hand; public Transform[][] fingers; public Quaternion[] bindLocal; public Transform[] all; public float sign; }
        Arm left, right; Transform head, spine; Quaternion headBind, spineBind; float modelShoulderY = 1.5f;
        Transform[] resetBones; Quaternion[] resetLocal;
        public bool Ready { get; private set; }

        static string[] Names(RigKind r, bool l) => r == RigKind.CCBase
            ? new[] { $"CC_Base_{(l ? "L" : "R")}_Upperarm", $"CC_Base_{(l ? "L" : "R")}_Forearm", $"CC_Base_{(l ? "L" : "R")}_Hand" }
            : new[] { $"mixamorig:{(l ? "Left" : "Right")}Arm", $"mixamorig:{(l ? "Left" : "Right")}ForeArm", $"mixamorig:{(l ? "Left" : "Right")}Hand" };
        static string[] FingerRoots(RigKind r, bool l) => r == RigKind.CCBase
            ? new[] { "Thumb", "Index", "Mid", "Ring", "Pinky" }
            : new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" };
        static string Finger(RigKind r, bool l, string f, int i) => r == RigKind.CCBase ? $"CC_Base_{(l ? "L" : "R")}_{f}{i}" : $"mixamorig:{(l ? "Left" : "Right")}Hand{f}{i}";

        Transform Find(string n) { foreach (var t in GetComponentsInChildren<Transform>(true)) if (t.name == n) return t; return null; }

        void Awake() => Bind();

        public void Bind()
        {
            if (Ready) return;
            left = MakeArm(true); right = MakeArm(false);
            head = Find(rig == RigKind.CCBase ? "CC_Base_Head" : "mixamorig:Head");
            spine = Find(rig == RigKind.CCBase ? "CC_Base_Spine02" : "mixamorig:Spine2");
            if (left == null || right == null) { Debug.LogWarning($"[TrafficDemo] {name}: arm bones not found for rig {rig}"); return; }
            var saved = transform.localScale; var savedRot = transform.rotation; var savedPos = transform.position;
            transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity); transform.localScale = Vector3.one;
            modelShoulderY = (left.upper.position.y + right.upper.position.y) * 0.5f;
            transform.SetPositionAndRotation(savedPos, savedRot); transform.localScale = saved;
            var list = new System.Collections.Generic.List<Transform>();
            foreach (var a in new[] { left, right }) list.AddRange(a.all);
            if (head) list.Add(head); if (spine) list.Add(spine);
            resetBones = list.ToArray(); resetLocal = Array.ConvertAll(resetBones, b => b.localRotation);
            Ready = true;
        }

        Arm MakeArm(bool l)
        {
            var n = Names(rig, l); var a = new Arm { upper = Find(n[0]), fore = Find(n[1]), hand = Find(n[2]), sign = l ? 1f : -1f };
            if (!a.upper || !a.fore || !a.hand) return null;
            var roots = FingerRoots(rig, l); a.fingers = new Transform[5][];
            var all = new System.Collections.Generic.List<Transform> { a.upper, a.fore, a.hand };
            for (int f = 0; f < 5; f++) { a.fingers[f] = new Transform[3]; for (int i = 0; i < 3; i++) { a.fingers[f][i] = Find(Finger(rig, l, roots[f], i + 1)); if (a.fingers[f][i]) all.Add(a.fingers[f][i]); } }
            a.all = all.ToArray();
            return a;
        }

        public struct Pose
        {
            public Vector3 neck; public float bodyYaw; public Quaternion headRot; public float headHeight; public float shoulderDrop;
            public bool leftValid, rightValid; public Vector3 leftHand, rightHand;
            public float[] leftCurl, rightCurl; // thumb, index, middle, ring, little: 0 straight .. 1 curled
        }

        // Apply after the frame's tracking update (LateUpdate of the caller).
        public void Apply(in Pose p)
        {
            if (!Ready) return;
            for (int i = 0; i < resetBones.Length; i++) resetBones[i].localRotation = resetLocal[i];
            var bodyRot = Quaternion.Euler(0, p.bodyYaw, 0);
            if (autoScale) transform.localScale = Vector3.one * Mathf.Clamp((p.headHeight - p.shoulderDrop) / Mathf.Max(0.5f, modelShoulderY), 0.7f, 1.3f);
            // feet on the road under the neck; upper arms sit a few cm behind the neck point in both models
            transform.SetPositionAndRotation(new Vector3(p.neck.x, 0f, p.neck.z) + bodyRot * Vector3.forward * (firstPerson ? -0.10f : 0.02f), bodyRot);

            if (head && !firstPerson) head.rotation = p.headRot * Quaternion.Inverse(bodyRot) * head.rotation;
            Vector3 bodyFwd = bodyRot * Vector3.forward, bodyRight = bodyRot * Vector3.right;
            SolveArm(left, p.leftValid, p.leftHand, -bodyRight, bodyFwd);
            SolveArm(right, p.rightValid, p.rightHand, bodyRight, bodyFwd);
            Curl(left, p.leftCurl); Curl(right, p.rightCurl);
        }

        void SolveArm(Arm a, bool valid, Vector3 target, Vector3 outward, Vector3 fwd)
        {
            Vector3 s = a.upper.position;
            if (!valid) target = s + Vector3.down * 0.55f * transform.localScale.y + outward * 0.08f; // relaxed at the side
            float la = (a.fore.position - s).magnitude, lb = (a.hand.position - a.fore.position).magnitude;
            Vector3 toT = target - s; float d = Mathf.Clamp(toT.magnitude, 0.01f, (la + lb) * 0.999f);
            Vector3 dir = toT.sqrMagnitude > 1e-8f ? toT.normalized : Vector3.down;
            // Elbow hint: down, slightly back and out (natural for traffic gestures and hanging arms).
            Vector3 hint = Vector3.down * 0.6f - fwd * 0.5f + outward * 0.6f;
            Vector3 bend = hint - dir * Vector3.Dot(hint, dir); if (bend.sqrMagnitude < 1e-6f) bend = -fwd; bend.Normalize();
            float cosA = Mathf.Clamp((la * la + d * d - lb * lb) / (2f * la * d), -1f, 1f);
            Vector3 elbow = s + dir * (la * cosA) + bend * (la * Mathf.Sqrt(1f - cosA * cosA));
            a.upper.rotation = Quaternion.FromToRotation(a.fore.position - s, elbow - s) * a.upper.rotation;
            Vector3 handGoal = s + dir * d;
            a.fore.rotation = Quaternion.FromToRotation(a.hand.position - a.fore.position, handGoal - a.fore.position) * a.fore.rotation;
        }

        // Finger bend axis: perpendicular to the finger and to the palm normal of the bind pose (CC_Base: palm down in T-pose;
        // Mixamo body: palms toward the thighs). Verified visually with XR Labs > Traffic Demo > Diagnostics > Report Officer Pose.
        void Curl(Arm a, float[] curl)
        {
            if (curl == null) curl = Relaxed;
            for (int f = 0; f < 5; f++)
            {
                var chain = a.fingers[f]; if (chain[0] == null) continue;
                float c = Mathf.Clamp01(curl[f]); float[] perJoint = f == 0 ? new[] { 0.15f, 0.35f, 0.45f } : new[] { 0.55f, 0.75f, 0.55f };
                for (int i = 0; i < 3; i++)
                {
                    var b = chain[i]; if (b == null) continue;
                    Vector3 axis = BendAxis(a, b);
                    b.rotation = Quaternion.AngleAxis(c * 90f * perJoint[i] / 0.6f, axis) * b.rotation;
                }
            }
        }

        Vector3 BendAxis(Arm a, Transform bone)
        {
            Vector3 along = bone.childCount > 0 ? (bone.GetChild(0).position - bone.position).normalized : bone.up;
            // palm normal in world space from the hand: across-the-knuckles axis x finger direction
            Vector3 index = a.fingers[1][0] ? a.fingers[1][0].position : a.hand.position, little = a.fingers[4][0] ? a.fingers[4][0].position : a.hand.position;
            Vector3 knuckles = (little - index).normalized, fingerDir = ((index + little) * 0.5f - a.hand.position).normalized;
            Vector3 palm = Vector3.Cross(knuckles, fingerDir) * a.sign * (rig == RigKind.CCBase ? 1f : -1f);
            Vector3 axis = Vector3.Cross(along, palm);
            return axis.sqrMagnitude > 1e-6f ? axis.normalized : bone.right;
        }

        public static readonly float[] Relaxed = { 0.25f, 0.30f, 0.35f, 0.40f, 0.45f };
        public static readonly float[] PointCurl = { 0.7f, 0f, 1f, 1f, 1f };
        public static readonly float[] OpenCurl = { 0f, 0f, 0f, 0f, 0f };

        // From tracked joints: tip-to-wrist minus knuckle-to-wrist, as in the recognizer's own finger test.
        public static float[] CurlFrom(HandJoints j)
        {
            if (!j.Valid) return Relaxed;
            float C(Vector3 prox, Vector3 tip) => 1f - Mathf.InverseLerp(0.01f, 0.07f, (tip - j.Wrist).magnitude - (prox - j.Wrist).magnitude);
            float thumb = j.HasThumb ? 1f - Mathf.InverseLerp(0.02f, 0.08f, (j.ThumbTip - j.IndexProximal).magnitude) : 0.3f;
            return new[] { thumb, C(j.IndexProximal, j.IndexTip), C(j.MiddleProximal, j.MiddleTip), C(j.RingProximal, j.RingTip), C(j.LittleProximal, j.LittleTip) };
        }

        // Builds the pose for this frame from the recognizer state. Hands without a tracker fall back to the camera wrist.
        public static Pose PoseFrom(BodyFrame f, GestureRecognizer g)
        {
            var p = new Pose
            {
                neck = g.Neck(f), bodyYaw = g.BodyYaw, headRot = f.Head.Rotation, headHeight = f.Head.Position.y, shoulderDrop = g.Cal.shoulderDrop,
                leftValid = g.LeftTrackerValid || g.LeftJointsValid, rightValid = g.RightTrackerValid || g.RightJointsValid,
                leftCurl = CurlFrom(f.LeftJoints), rightCurl = CurlFrom(f.RightJoints)
            };
            p.leftHand = g.LeftTrackerValid ? g.Hand(f, true) : f.LeftJoints.Wrist;
            p.rightHand = g.RightTrackerValid ? g.Hand(f, false) : f.RightJoints.Wrist;
            if (!g.LeftJointsValid) p.leftCurl = g.FingerPoseL == "point" ? PointCurl : Relaxed;
            if (!g.RightJointsValid) p.rightCurl = g.FingerPoseR == "point" ? PointCurl : Relaxed;
            return p;
        }
    }
}
