using System;
using UnityEngine;

namespace TrafficDemo
{
    // Drives a skinned officer from tracked data: body yaw from the torso estimate (never the head), feet under the neck,
    // two-bone arm IK to the tracked wrists with natural elbows, wrist rotation from the optical hand (or the wrist tracker
    // and its calibrated mounting rotation), measured per-joint finger flexion, height and arm-length calibration.
    // Visual only: nothing here is fed back into gesture recognition.
    public sealed class OfficerAvatar : MonoBehaviour
    {
        public enum RigKind { CCBase, Mixamo }
        public RigKind rig = RigKind.CCBase;
        public bool firstPerson;              // body under the headset camera (head geometry hidden by the scene builder)
        [Tooltip("First person: show only arms, hands, fingers and sleeves; the rest of the rig stays for the IK but is not drawn.")]
        public bool armsOnly;
        public int ArmTriangles { get; private set; }
        [Tooltip("Scale so the model's shoulders sit at the calibrated eye height minus the shoulder drop.")]
        public bool autoScale = true;
        [Tooltip("Stretch the model's arm bones to the calibrated arm length (0.85 .. 1.2), so hands meet the real hands.")]
        public bool fitArmLength = true;
        [Range(0.005f, 0.1f)] public float wristSmoothing = 0.012f;   // s; trackers are already smooth
        [Range(0.01f, 0.2f)] public float fingerSmoothing = 0.04f;    // s; optical joints jitter a little
        public float neutralReturnTime = 0.3f;                         // s; fingers relax when tracking is lost
        public float wristLimitDeg = 85f;
        [Tooltip("Whole-body turn rate toward the torso heading (deg/s): pelvis, torso, feet and shoulders rotate together, before arm IK.")]
        public float bodyTurnRate = 330f;
        float visYaw; bool hasYaw;
        public float VisualYaw => visYaw;

        sealed class Arm
        {
            public Transform upper, fore, hand; public Transform[][] fingers; public Transform[] all; public bool left;
            public Vector3 bindForeLocal, bindHandLocal, bindUpperLocal; public float modelLen; public Quaternion frameInHand;
            public Vector3 smPos; public bool hasPos, lastSrcTracker; public float srcChangeT = 99f;
            public Quaternion smRot = Quaternion.identity; public float rotWeight;
            public readonly float[] smDeg = (float[])HandPoseMath.RelaxedDeg.Clone();
        }
        Arm left, right; Transform head, spine; float modelShoulderY = 1.5f, appliedArmK = 1f;
        Transform[] resetBones; Quaternion[] resetLocal;
        public bool Ready { get; private set; }
        public int MappedFingerBones { get; private set; }

        static string[] Names(RigKind r, bool l) => r == RigKind.CCBase
            ? new[] { $"CC_Base_{(l ? "L" : "R")}_Upperarm", $"CC_Base_{(l ? "L" : "R")}_Forearm", $"CC_Base_{(l ? "L" : "R")}_Hand" }
            : new[] { $"mixamorig:{(l ? "Left" : "Right")}Arm", $"mixamorig:{(l ? "Left" : "Right")}ForeArm", $"mixamorig:{(l ? "Left" : "Right")}Hand" };
        static string[] FingerRoots(RigKind r) => r == RigKind.CCBase
            ? new[] { "Thumb", "Index", "Mid", "Ring", "Pinky" }
            : new[] { "Thumb", "Index", "Middle", "Ring", "Pinky" };
        static string Finger(RigKind r, bool l, string f, int i) => r == RigKind.CCBase ? $"CC_Base_{(l ? "L" : "R")}_{f}{i}" : $"mixamorig:{(l ? "Left" : "Right")}Hand{f}{i}";

        Transform Find(string n) { foreach (var t in GetComponentsInChildren<Transform>(true)) if (t.name == n) return t; return null; }

        // The arms-only meshes are made and saved by the scene builder (the source meshes are not CPU-readable at run time).
        void Awake() { Bind(); if (armsOnly) ArmTriangles = CountTriangles(gameObject); }
        public static int CountTriangles(GameObject root)
        {
            int n = 0;
            foreach (var r in root.GetComponentsInChildren<SkinnedMeshRenderer>(true)) if (r.enabled && r.sharedMesh) for (int s = 0; s < r.sharedMesh.subMeshCount; s++) n += (int)r.sharedMesh.GetIndexCount(s) / 3;
            return n;
        }

        public static bool IsArmBone(string n) => (n.Contains("_L_") || n.Contains("_R_") || n.Contains("Left") || n.Contains("Right"))
            && (n.Contains("Upperarm") || n.Contains("UpperArm") || n.Contains("Forearm") || n.Contains("ForeArm") || n.Contains("Elbow") || n.Contains("Hand")
                || n.Contains("Thumb") || n.Contains("Index") || n.Contains("Mid") || n.Contains("Ring") || n.Contains("Pinky"));
        // Skin and shirt keep only triangles whose three vertices are mainly skinned to arm, hand or finger bones (sleeves included);
        // every other mesh (head, hair, eyes, vest, trousers, boots) is not drawn. Bones and skinning stay untouched for the IK.
        public static int FilterArmsOnly(GameObject root, System.Func<Mesh, Mesh> save = null)
        {
            int kept = 0;
            foreach (var smr in root.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mesh = smr.sharedMesh; string n = smr.name;
                bool candidate = n == "CC_Base_Body" || n.StartsWith("Bezier") || n.Contains("Shirt") || n.Contains("mixamorig") || n.Contains("Body_") || n == "Body";
                if (!candidate || mesh == null) { smr.enabled = false; continue; }
                var bones = smr.bones; var bw = mesh.boneWeights;
                if (bw.Length != mesh.vertexCount) { smr.enabled = false; continue; }
                var arm = new bool[bones.Length]; for (int i = 0; i < bones.Length; i++) arm[i] = bones[i] && IsArmBone(bones[i].name);
                bool A(int v) { int b = bw[v].boneIndex0; return b >= 0 && b < arm.Length && arm[b]; }
                var copy = Instantiate(mesh); copy.name = mesh.name + "_arms"; int total = 0;
                for (int s = 0; s < mesh.subMeshCount; s++)
                {
                    var tri = mesh.GetTriangles(s); var keep = new System.Collections.Generic.List<int>(tri.Length / 4);
                    for (int i = 0; i < tri.Length; i += 3) if (A(tri[i]) && A(tri[i + 1]) && A(tri[i + 2])) { keep.Add(tri[i]); keep.Add(tri[i + 1]); keep.Add(tri[i + 2]); }
                    copy.SetTriangles(keep, s, false); total += keep.Count / 3;
                }
                if (total == 0) { smr.enabled = false; if (Application.isPlaying) Destroy(copy); else DestroyImmediate(copy); continue; }
                smr.sharedMesh = save != null ? save(copy) : copy; smr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On; kept += total;
            }
            return kept;
        }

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
            foreach (var a in new[] { left, right })
            {
                a.modelLen = (a.fore.position - a.upper.position).magnitude + (a.hand.position - a.fore.position).magnitude;
                a.frameInHand = Quaternion.Inverse(a.hand.rotation) * ModelHandFrame(a);
            }
            transform.SetPositionAndRotation(savedPos, savedRot); transform.localScale = saved;
            var list = new System.Collections.Generic.List<Transform>();
            foreach (var a in new[] { left, right }) list.AddRange(a.all);
            if (head) list.Add(head); if (spine) list.Add(spine);
            resetBones = list.ToArray(); resetLocal = Array.ConvertAll(resetBones, b => b.localRotation);
            Ready = true;
        }

        Arm MakeArm(bool l)
        {
            var n = Names(rig, l); var a = new Arm { upper = Find(n[0]), fore = Find(n[1]), hand = Find(n[2]), left = l };
            if (!a.upper || !a.fore || !a.hand) return null;
            a.bindForeLocal = a.fore.localPosition; a.bindHandLocal = a.hand.localPosition; a.bindUpperLocal = a.upper.localPosition;
            var roots = FingerRoots(rig); a.fingers = new Transform[5][];
            var all = new System.Collections.Generic.List<Transform> { a.upper, a.fore, a.hand };
            for (int f = 0; f < 5; f++)
            {
                a.fingers[f] = new Transform[3];
                for (int i = 0; i < 3; i++) { a.fingers[f][i] = Find(Finger(rig, l, roots[f], i + 1)); if (a.fingers[f][i]) { all.Add(a.fingers[f][i]); MappedFingerBones++; } }
            }
            a.all = all.ToArray();
            return a;
        }

        public struct Pose
        {
            public Vector3 neck; public float bodyYaw; public Quaternion headRot; public float headHeight; public float shoulderDrop;
            public float eyeHeight, armReach;               // calibrated; 0 = unknown (desktop): current head height is used
            public bool leftValid, rightValid; public Vector3 leftHand, rightHand;        // wrist targets
            public bool leftFromTracker, rightFromTracker;                               // which source (crossfade on change)
            public bool leftRotValid, rightRotValid; public Quaternion leftRot, rightRot; // hand frame: forward to knuckles, up = back of hand
            public float[] leftFingers, rightFingers;      // 15 flexion angles (deg); null = not tracked -> relax to neutral
            public float[] leftCurl, rightCurl;            // older 5-value curl (demonstration ghost); used when fingers are null
        }

        // Apply after the frame's tracking update (LateUpdate of the caller). dt <= 0 snaps (no smoothing).
        public void Apply(in Pose p) => Apply(p, Time.unscaledDeltaTime);
        public void Apply(in Pose p, float dt)
        {
            if (!Ready) return;
            dt = Mathf.Min(dt, 0.1f);
            for (int i = 0; i < resetBones.Length; i++) resetBones[i].localRotation = resetLocal[i];
            // The torso heading comes from the calibrated wrist trackers (never the headset), held through pointing and one-arm
            // poses by the recognizer; the visual body follows it smoothly so a real quarter turn rotates feet, pelvis and shoulders.
            if (!hasYaw || dt <= 0f) { visYaw = p.bodyYaw; hasYaw = true; }
            else visYaw = Mathf.MoveTowardsAngle(visYaw, p.bodyYaw, bodyTurnRate * dt);
            var bodyRot = Quaternion.Euler(0, visYaw, 0);
            float eye = p.eyeHeight > 0.5f ? p.eyeHeight : p.headHeight;
            float scale = autoScale ? Mathf.Clamp((eye - p.shoulderDrop) / Mathf.Max(0.5f, modelShoulderY), 0.7f, 1.3f) : transform.localScale.y;
            transform.localScale = Vector3.one * scale;
            // crouching or leaning down: lower the whole body rather than push the shoulders through the camera
            float sink = p.eyeHeight > 0.5f ? Mathf.Min(0f, p.headHeight - p.eyeHeight) : 0f;
            transform.SetPositionAndRotation(new Vector3(p.neck.x, sink, p.neck.z) + bodyRot * Vector3.forward * (firstPerson ? -0.05f : 0.02f), bodyRot);
            left.upper.localPosition = left.bindUpperLocal; right.upper.localPosition = right.bindUpperLocal;

            if (fitArmLength && p.armReach > 0.3f) SetArmLength(Mathf.Clamp((p.armReach - 0.06f) / (left.modelLen * scale), 0.85f, 1.2f));
            if (head && !firstPerson) head.rotation = p.headRot * Quaternion.Inverse(bodyRot) * head.rotation;
            Vector3 bodyFwd = bodyRot * Vector3.forward, bodyRight = bodyRot * Vector3.right;
            float[] lc = p.leftFingers ?? FromCurl(p.leftCurl), rc = p.rightFingers ?? FromCurl(p.rightCurl);
            DoArm(left, p.leftValid, p.leftHand, p.leftFromTracker, p.leftRotValid, p.leftRot, lc, -bodyRight, bodyFwd, dt);
            DoArm(right, p.rightValid, p.rightHand, p.rightFromTracker, p.rightRotValid, p.rightRot, rc, bodyRight, bodyFwd, dt);
        }

        static float[] FromCurl(float[] curl) { if (curl == null) return null; var d = new float[HandPoseMath.Values]; HandPoseMath.CurlToDegrees(curl, d); return d; }

        void SetArmLength(float k)
        {
            if (Mathf.Abs(k - appliedArmK) < 0.002f) return;
            appliedArmK = k;
            foreach (var a in new[] { left, right }) { a.fore.localPosition = a.bindForeLocal * k; a.hand.localPosition = a.bindHandLocal * k; }
        }

        static float K(float dt, float tau) => dt <= 0f ? 1f : 1f - Mathf.Exp(-dt / Mathf.Max(1e-4f, tau));

        void DoArm(Arm a, bool valid, Vector3 target, bool fromTracker, bool rotValid, Quaternion rot, float[] fingers, Vector3 outward, Vector3 fwd, float dt)
        {
            Vector3 s = a.upper.position;
            float tau = wristSmoothing;
            if (!valid) { target = s + Vector3.down * 0.55f * transform.localScale.y + outward * 0.08f; tau = 0.2f; } // relaxed at the side
            else
            {
                if (a.hasPos && fromTracker != a.lastSrcTracker) a.srcChangeT = 0f; // tracker <-> optical wrist: crossfade, no jump
                a.lastSrcTracker = fromTracker; a.srcChangeT += Mathf.Max(dt, 0f);
                if (a.srcChangeT < 0.25f) tau = 0.12f;
            }
            if (!a.hasPos || dt <= 0f) { a.smPos = target; a.hasPos = true; } else a.smPos = Vector3.Lerp(a.smPos, target, K(dt, tau));
            SolveArm(a, a.smPos, outward, fwd);

            // wrist rotation (fades in / out with tracking)
            a.rotWeight = Mathf.MoveTowards(a.rotWeight, valid && rotValid ? 1f : 0f, dt <= 0 ? 1f : dt / 0.25f);
            if (valid && rotValid) a.smRot = a.rotWeight <= 0.001f || dt <= 0 ? rot : Quaternion.Slerp(a.smRot, rot, K(dt, 0.03f));
            if (a.rotWeight > 0.001f) OrientHand(a, a.smRot, a.rotWeight);

            // fingers: measured angles, or back to neutral when not tracked (never invented)
            var goal = fingers ?? HandPoseMath.RelaxedDeg;
            float k = K(dt, fingers != null ? fingerSmoothing : neutralReturnTime);
            for (int i = 0; i < HandPoseMath.Values; i++) a.smDeg[i] = Mathf.Lerp(a.smDeg[i], Mathf.Clamp(goal[i], -HandPoseMath.MaxHyperextension, HandPoseMath.MaxFlex[i]), k);
            ApplyFingers(a, a.smDeg);
        }

        public float maxShoulderShift = 0.08f; // m: real shoulders move forward/up when reaching; keeps the hand on the tracked wrist

        void SolveArm(Arm a, Vector3 target, Vector3 outward, Vector3 fwd)
        {
            Vector3 s = a.upper.position;
            float la = (a.fore.position - s).magnitude, lb = (a.hand.position - a.fore.position).magnitude;
            float gap = (target - s).magnitude - (la + lb) * 0.995f;
            if (gap > 0f) { a.upper.position = s + (target - s).normalized * Mathf.Min(gap, maxShoulderShift * transform.localScale.y); s = a.upper.position; }
            Vector3 toT = target - s; float d = Mathf.Clamp(toT.magnitude, 0.05f * (la + lb), (la + lb) * 0.999f);
            Vector3 dir = toT.sqrMagnitude > 1e-8f ? toT.normalized : Vector3.down;
            // Elbow hint: down, back and out for hanging and horizontal arms; out and back when the hand is above the shoulder.
            float raise = Mathf.Clamp01((target.y - s.y) / Mathf.Max(0.1f, la));
            Vector3 hint = Vector3.down * 0.6f * (1f - raise) - fwd * 0.5f + outward * (0.6f + 0.4f * raise);
            Vector3 bend = hint - dir * Vector3.Dot(hint, dir); if (bend.sqrMagnitude < 1e-6f) bend = -fwd; bend.Normalize();
            float cosA = Mathf.Clamp((la * la + d * d - lb * lb) / (2f * la * d), -1f, 1f);
            Vector3 elbow = s + dir * (la * cosA) + bend * (la * Mathf.Sqrt(1f - cosA * cosA));
            a.upper.rotation = Quaternion.FromToRotation(a.fore.position - s, elbow - s) * a.upper.rotation;
            Vector3 handGoal = s + dir * d;
            a.fore.rotation = Quaternion.FromToRotation(a.hand.position - a.fore.position, handGoal - a.fore.position) * a.fore.rotation;
        }

        // Model hand frame from its bones, with the same convention as HandPoseMath.HandRotation (forward to the knuckles, up = back).
        Quaternion ModelHandFrame(Arm a)
        {
            Vector3 h = a.hand.position;
            Vector3 idx = a.fingers[1][0] ? a.fingers[1][0].position : h + a.hand.up * 0.09f;
            Vector3 mid = a.fingers[2][0] ? a.fingers[2][0].position : idx;
            Vector3 lit = a.fingers[4][0] ? a.fingers[4][0].position : a.fingers[3][0] ? a.fingers[3][0].position : Vector3.zero;
            Vector3 fwd = (mid - h).normalized, palm;
            if (lit != Vector3.zero) palm = Vector3.Cross(idx - h, lit - h) * (a.left ? 1f : -1f);
            else
            {
                // thumb + index only (Start Plank): thumb side across the hand -> palm normal
                Vector3 th = a.fingers[0][0] ? a.fingers[0][0].position - h : a.hand.right;
                Vector3 side = th - Vector3.Dot(th, fwd) * fwd;
                palm = Vector3.Cross(side, fwd) * (a.left ? 1f : -1f);
            }
            if (palm.sqrMagnitude < 1e-10f || fwd.sqrMagnitude < 1e-10f) return a.hand.rotation;
            return Quaternion.LookRotation(fwd, -palm.normalized);
        }

        void OrientHand(Arm a, Quaternion targetFrame, float weight)
        {
            Quaternion current = a.hand.rotation;
            Quaternion desired = targetFrame * Quaternion.Inverse(a.frameInHand);
            // anatomical limit: fingers at most wristLimitDeg away from the forearm direction
            Vector3 forearm = (a.hand.position - a.fore.position).normalized;
            float Ang(Quaternion q) => Vector3.Angle(forearm, q * a.frameInHand * Vector3.forward);
            if (Ang(desired) > wristLimitDeg)
            {
                // largest blend from the current (IK) hand toward the target that stays inside the limit
                float lo = 0f, hi = 1f;
                for (int i = 0; i < 8; i++) { float mid = (lo + hi) * 0.5f; if (Ang(Quaternion.Slerp(current, desired, mid)) > wristLimitDeg) hi = mid; else lo = mid; }
                desired = Quaternion.Slerp(current, desired, lo);
            }
            desired = Quaternion.Slerp(current, desired, weight);
            // half of the twist about the forearm goes to the forearm bone: no candy-wrapper wrist
            Quaternion delta = desired * Quaternion.Inverse(current);
            Vector3 r = new Vector3(delta.x, delta.y, delta.z); Vector3 proj = Vector3.Dot(r, forearm) * forearm;
            var twist = new Quaternion(proj.x, proj.y, proj.z, delta.w);
            if (twist.x * twist.x + twist.y * twist.y + twist.z * twist.z + twist.w * twist.w > 1e-8f)
            {
                twist = Normalize(twist);
                a.fore.rotation = Quaternion.Slerp(Quaternion.identity, twist, 0.5f) * a.fore.rotation; // keeps the wrist position
            }
            a.hand.rotation = desired;
        }

        static Quaternion Normalize(Quaternion q) { float m = Mathf.Sqrt(q.x * q.x + q.y * q.y + q.z * q.z + q.w * q.w); return new Quaternion(q.x / m, q.y / m, q.z / m, q.w / m); }

        // Each finger bone flexes toward the palm by its measured angle (base, middle, end joint).
        void ApplyFingers(Arm a, float[] deg)
        {
            Vector3 palm = ModelHandFrame(a) * Vector3.down;
            for (int f = 0; f < 5; f++)
            {
                var chain = a.fingers[f]; if (chain[0] == null) continue;
                // one flexion axis per finger, from its unbent base bone: stays defined when the finger curls past 90 deg
                Vector3 along = chain[0].childCount > 0 ? (chain[0].GetChild(0).position - chain[0].position) : chain[0].up;
                Vector3 axis = Vector3.Cross(along.normalized, palm);
                if (axis.sqrMagnitude < 1e-8f) continue;
                axis.Normalize();
                for (int i = 0; i < 3; i++)
                {
                    var b = chain[i]; if (b == null) continue;
                    b.rotation = Quaternion.AngleAxis(deg[f * 3 + i], axis) * b.rotation; // parent rotations about the same axis leave it unchanged
                }
            }
        }

        // ---- inspection (tests, diagnostics) ----
        public Transform HandBone(bool l) => (l ? left : right)?.hand;
        public Transform FingerBone(bool l, int finger, int joint) => (l ? left : right)?.fingers[finger][joint];
        public Quaternion HandFrame(bool l) => ModelHandFrame(l ? left : right);

        public static readonly float[] Relaxed = { 0.25f, 0.30f, 0.35f, 0.40f, 0.45f };
        public static readonly float[] PointCurl = { 0.7f, 0f, 1f, 1f, 1f };
        public static readonly float[] OpenCurl = { 0f, 0f, 0f, 0f, 0f };

        // Pose for this frame. Wrists from the trackers (calibrated mounting offset), or the optical wrist when a tracker is
        // missing; hand rotation from the optical hand, or the tracker's calibrated mounting rotation; fingers only when
        // all 26 joints are tracked this frame.
        public static Pose PoseFrom(BodyFrame f, GestureRecognizer g)
        {
            var c = g.Cal;
            var p = new Pose
            {
                neck = g.Neck(f), bodyYaw = g.BodyYaw, headRot = f.Head.Rotation, headHeight = f.Head.Position.y, shoulderDrop = c.shoulderDrop,
                eyeHeight = c.eyeHeight, armReach = c.calibrated || c.eyeHeight > 0 ? c.armReach : 0f,
            };
            Side(f, g, true, out p.leftValid, out p.leftHand, out p.leftFromTracker, out p.leftRotValid, out p.leftRot, out p.leftFingers);
            Side(f, g, false, out p.rightValid, out p.rightHand, out p.rightFromTracker, out p.rightRotValid, out p.rightRot, out p.rightFingers);
            return p;
        }

        static void Side(BodyFrame f, GestureRecognizer g, bool left, out bool valid, out Vector3 wrist, out bool fromTracker, out bool rotValid, out Quaternion rot, out float[] fingers)
        {
            var t = left ? f.LeftTracker : f.RightTracker; var j = left ? f.LeftJoints : f.RightJoints;
            bool tv = t.Valid && (t.Age < 0 || t.Age < g.Cfg.staleAfter);
            bool jv = j.Valid && j.Age < g.Cfg.staleAfter;
            fromTracker = tv; valid = tv || jv;
            wrist = tv ? g.TrackerWrist(f, left) : jv ? (j.P != null && j.Has(HandJoint.Wrist) ? j.P[HandJoint.Wrist] : j.Wrist) : default;
            rotValid = false; rot = Quaternion.identity;
            if (jv && HandPoseMath.HandRotation(j, left, out var hr)) { rot = hr; rotValid = true; }
            else if (tv && g.TrackerHandRotation(f, left, out var tr)) { rot = tr; rotValid = true; }
            fingers = null;
            if (jv && j.Full) { var d = new float[HandPoseMath.Values]; if (HandPoseMath.FingerAngles(j, left, d)) fingers = d; }
        }
    }
}
