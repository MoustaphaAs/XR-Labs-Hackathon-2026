#if TRAFFIC_XR_HANDS
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.XR;
using UnityEngine.XR.Hands;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using ISDevice = UnityEngine.InputSystem.InputDevice;
using XRDev = UnityEngine.XR.InputDevice;
using XRUsages = UnityEngine.XR.CommonUsages;

namespace TrafficDemo.XR
{
    // Live adapter for VIVE Focus 3.
    //  * Head: UnityEngine.XR head node.
    //  * Ultimate Trackers (standalone, XR_HTC_vive_xr_tracker_interaction): Input System actions bound exactly as
    //    HTC's VIVE OpenXR 2.5.1 sample action map: <ViveXRTracker>{Ultimate Tracker N}/devicePosition|deviceRotation|isTracked|trackingState.
    //    The VIVE layout (XrTrackerDevice) derives from OpenXRDevice, NOT TrackedDevice, so devices are matched by control names.
    //  * PC streaming (XR_HTCX_vive_tracker_interaction): <XRViveTracker>{role}/devicePosition etc.
    //  * Fingers: XR Hands subsystem (VIVE XR Hand Tracking provider id vive.openxr.feature.xrhandsubsystem).
    // Hand roles come from calibration (move one hand at a time), never from slot order. Buttons never gate readiness.
    public sealed class LiveXRInputSource : MonoBehaviour, IBodyInputSource
    {
        public Camera rigCamera;
        public float trackerStaleSeconds = 0.25f;
        public int ultimateTrackerSlots = 5;   // Focus 3 standalone exposes slots 0..4
        static readonly string[] StreamingRoles = { "Chest", "Waist", "Left Foot", "Right Foot", "Left Shoulder", "Right Shoulder", "Left Elbow", "Right Elbow", "Left Knee", "Right Knee", "Camera", "Keyboard" };

        public string SourceName => "LIVE_XR";
        public bool IsAvailable => XRSettings.isDeviceActive;
        public bool CalibrationRunning => calStep >= 0;
        public string CalibrationPrompt { get; private set; } = "";
        public string StatusText { get; private set; } = "";
        public readonly Queue<string> DropoutEvents = new Queue<string>();
        public string DequeueEvent() => DropoutEvents.Count > 0 ? DropoutEvents.Dequeue() : null;

        sealed class Candidate
        {
            public string Key, Name, Binding = ""; public ISDevice Is; public XRDev Xr;
            public bool Valid, WasValid, IsTrackedFlag; public int TrackingState; public Vector3 Pos, Raw; public Quaternion Rot;
            public float Age = -1; public float Path; public Vector3 LastRaw; public int Dropouts;
        }
        sealed class Slot { public string Label, Prefix; public InputAction Pos, Rot, Tracked, State; }

        readonly Dictionary<string, Candidate> cands = new Dictionary<string, Candidate>();
        readonly List<Slot> slots = new List<Slot>();
        string leftKey, rightKey, chestKey;
        Quaternion align = Quaternion.identity; Vector3 alignPos;   // tracking space -> world (officer at junction centre facing north)
        XRHandSubsystem hands; double leftJointsAt = -1, rightJointsAt = -1;
        bool leftJointsWas, rightJointsWas; int leftJointDrops, rightJointDrops; int leftJointsValidCount, rightJointsValidCount;
        readonly List<XRHandSubsystem> tmp = new List<XRHandSubsystem>();
        readonly List<XRDev> xrTmp = new List<XRDev>();
        bool autoCalStarted; string staticInfo;

        // calibration
        int calStep = -1; double calStepStart; GestureRecognizer calRec;
        readonly List<float> reachSamples = new List<float>();

        void OnEnable()
        {
            Application.onBeforeRender += DriveCamera;
            if (slots.Count == 0) CreateActions();
            foreach (var s in slots) { s.Pos.Enable(); s.Rot.Enable(); s.Tracked.Enable(); s.State.Enable(); }
        }
        void OnDisable()
        {
            Application.onBeforeRender -= DriveCamera;
            if (hands != null) hands.updatedHands -= OnHands;
            foreach (var s in slots) { s.Pos.Disable(); s.Rot.Disable(); s.Tracked.Disable(); s.State.Disable(); }
        }

        void CreateActions()
        {
            for (int i = 0; i < ultimateTrackerSlots; i++) slots.Add(MakeSlot($"UT{i}", $"<ViveXRTracker>{{Ultimate Tracker {i}}}"));
            foreach (var r in StreamingRoles) slots.Add(MakeSlot("PC:" + r, $"<XRViveTracker>{{{r}}}"));
        }
        static Slot MakeSlot(string label, string prefix) => new Slot
        {
            Label = label, Prefix = prefix,
            Pos = new InputAction(label + "Pos", InputActionType.Value, prefix + "/devicePosition", expectedControlType: "Vector3"),
            Rot = new InputAction(label + "Rot", InputActionType.Value, prefix + "/deviceRotation", expectedControlType: "Quaternion"),
            Tracked = new InputAction(label + "Trk", InputActionType.PassThrough, prefix + "/isTracked"),
            State = new InputAction(label + "State", InputActionType.PassThrough, prefix + "/trackingState"),
        };

        void OnHands(XRHandSubsystem s, XRHandSubsystem.UpdateSuccessFlags flags, XRHandSubsystem.UpdateType type)
        {
            double now = Time.realtimeSinceStartupAsDouble;
            if ((flags & XRHandSubsystem.UpdateSuccessFlags.LeftHandJoints) != 0) leftJointsAt = now;
            if ((flags & XRHandSubsystem.UpdateSuccessFlags.RightHandJoints) != 0) rightJointsAt = now;
        }

        void EnsureHands()
        {
            if (hands != null && hands.running) return;
            SubsystemManager.GetSubsystems(tmp);
            var h = tmp.FirstOrDefault(x => x.running);
            if (h != null && h != hands) { if (hands != null) hands.updatedHands -= OnHands; hands = h; hands.updatedHands += OnHands; }
        }

        Vector3 W(Vector3 p) => align * p + alignPos;
        Quaternion W(Quaternion r) => align * r;

        bool Head(out Vector3 p, out Quaternion r)
        {
            var d = InputDevices.GetDeviceAtXRNode(XRNode.Head); p = default; r = Quaternion.identity;
            return d.isValid && d.TryGetFeatureValue(XRUsages.isTracked, out bool tr) && tr
                && d.TryGetFeatureValue(XRUsages.devicePosition, out p) && d.TryGetFeatureValue(XRUsages.deviceRotation, out r);
        }

        static bool IsExcluded(ISDevice dev) =>
            dev is UnityEngine.InputSystem.XR.XRHMD || dev is UnityEngine.InputSystem.XR.XRController
            || dev.layout.Contains("Hand") || dev.name.Contains("Hand")
            || dev.usages.Any(u => u == UnityEngine.InputSystem.CommonUsages.LeftHand || u == UnityEngine.InputSystem.CommonUsages.RightHand);

        Candidate FromDevice(ISDevice dev, string binding)
        {
            string key = "IS:" + dev.deviceId;
            if (!cands.TryGetValue(key, out var c))
                cands[key] = c = new Candidate { Key = key, Is = dev, Name = $"{dev.layout} '{dev.description.product}' [{string.Join("|", dev.usages)}]" };
            if (!string.IsNullOrEmpty(binding)) c.Binding = binding;
            return c;
        }

        void ReadDevice(Candidate c, double now)
        {
            var dev = c.Is;
            var pos = dev.TryGetChildControl<Vector3Control>("devicePosition");
            var rot = dev.TryGetChildControl<QuaternionControl>("deviceRotation");
            var trk = dev.TryGetChildControl<ButtonControl>("isTracked");
            var st = dev.TryGetChildControl<IntegerControl>("trackingState");
            c.IsTrackedFlag = trk != null && trk.isPressed;
            c.TrackingState = st != null ? st.ReadValue() : -1;
            c.Age = (float)(now - dev.lastUpdateTime);
            bool posOk = c.IsTrackedFlag || (c.TrackingState >= 0 && (c.TrackingState & (int)InputTrackingState.Position) != 0);
            c.Valid = dev.added && pos != null && posOk && c.Age < trackerStaleSeconds;
            if (pos != null) { c.Raw = pos.ReadValue(); c.Pos = W(c.Raw); }
            if (rot != null) c.Rot = W(rot.ReadValue());
        }

        void PollCandidates()
        {
            double now = InputState.currentTime;
            // 1) devices resolved by the sample-equivalent bindings
            foreach (var s in slots)
                foreach (var ctl in s.Pos.controls) if (!IsExcluded(ctl.device)) FromDevice(ctl.device, s.Prefix);
            // 2) any other device that exposes a device pose (layouts that are not TrackedDevice)
            foreach (var dev in InputSystem.devices)
                if (!IsExcluded(dev) && dev.TryGetChildControl<Vector3Control>("devicePosition") != null) FromDevice(dev, null);
            foreach (var c in cands.Values) if (c.Is != null) ReadDevice(c, now);
            // 3) UnityEngine.XR generic trackers not already seen through the Input System
            var isProducts = new HashSet<string>(cands.Values.Where(c => c.Is != null).Select(c => c.Is.description.product ?? ""));
            InputDevices.GetDevicesWithCharacteristics(InputDeviceCharacteristics.TrackedDevice, xrTmp);
            foreach (var d in xrTmp)
            {
                var ch = d.characteristics;
                if ((ch & (InputDeviceCharacteristics.HeadMounted | InputDeviceCharacteristics.HandTracking | InputDeviceCharacteristics.EyeTracking
                           | InputDeviceCharacteristics.Controller | InputDeviceCharacteristics.Left | InputDeviceCharacteristics.Right)) != 0) continue;
                if (isProducts.Contains(d.name)) continue;
                string key = "XR:" + d.name + ":" + d.serialNumber;
                if (!cands.TryGetValue(key, out var c)) cands[key] = c = new Candidate { Key = key, Name = $"XR '{d.name}' ({ch})", Xr = d };
                c.IsTrackedFlag = d.TryGetFeatureValue(XRUsages.isTracked, out bool t) && t;
                c.TrackingState = d.TryGetFeatureValue(XRUsages.trackingState, out InputTrackingState ts) ? (int)ts : -1;
                bool ok = d.TryGetFeatureValue(XRUsages.devicePosition, out Vector3 p) & d.TryGetFeatureValue(XRUsages.deviceRotation, out Quaternion r);
                c.Valid = d.isValid && ok && (c.IsTrackedFlag || (c.TrackingState > 0 && (c.TrackingState & (int)InputTrackingState.Position) != 0));
                c.Age = -1; // no timestamp on this API
                if (ok) { c.Raw = p; c.Pos = W(p); c.Rot = W(r); }
            }
            foreach (var c in cands.Values)
            {
                if (c.Valid) c.Path += (c.Raw - c.LastRaw).magnitude; // tracking space: unaffected by re-alignment
                c.LastRaw = c.Raw;
                if (c.WasValid && !c.Valid) { c.Dropouts++; DropoutEvents.Enqueue($"tracker_dropout {Role(c)} {c.Name} age={c.Age:0.000}"); }
                if (!c.WasValid && c.Valid && c.Dropouts > 0) DropoutEvents.Enqueue($"tracker_recovered {Role(c)} {c.Name}");
                c.WasValid = c.Valid;
            }
        }

        string Role(Candidate c) => c.Key == leftKey ? "LEFT" : c.Key == rightKey ? "RIGHT" : c.Key == chestKey ? "CHEST" : "-";

        TrackedPose Pose(string key) => key != null && cands.TryGetValue(key, out var c) && c.Valid ? TrackedPose.At(c.Pos, c.Rot, c.Age) : default;

        HandJoints Joints(XRHand h, double at, out int validCount)
        {
            var j = new HandJoints(); validCount = 0;
            if (hands == null || !h.isTracked || at < 0) return j;
            j.Age = (float)(Time.realtimeSinceStartupAsDouble - at);
            int ok = 0;
            Vector3 P(XRHandJointID id)
            {
                var jt = h.GetJoint(id);
                if ((jt.trackingState & XRHandJointTrackingState.Pose) == 0 || !jt.TryGetPose(out var pose)) return default;
                ok++; return W(pose.position);
            }
            j.Wrist = P(XRHandJointID.Wrist); j.Palm = P(XRHandJointID.Palm);
            j.IndexProximal = P(XRHandJointID.IndexProximal); j.IndexTip = P(XRHandJointID.IndexTip);
            j.MiddleProximal = P(XRHandJointID.MiddleProximal); j.MiddleTip = P(XRHandJointID.MiddleTip);
            j.RingProximal = P(XRHandJointID.RingProximal); j.RingTip = P(XRHandJointID.RingTip);
            j.LittleProximal = P(XRHandJointID.LittleProximal); j.LittleTip = P(XRHandJointID.LittleTip);
            validCount = ok;
            j.Valid = ok == 10; // all ten required joints, this frame
            int before = ok; j.ThumbTip = P(XRHandJointID.ThumbTip); j.HasThumb = ok > before; // optional: menu pinch only
            return j;
        }

        public bool Fill(BodyFrame f, Calibration cal)
        {
            if (!autoCalStarted && calStep < 0) { autoCalStarted = true; BeginCalibration(null); }
            EnsureHands(); PollCandidates();
            if (Head(out var hp, out var hr)) f.Head = TrackedPose.At(W(hp), W(hr), -1f);
            f.LeftTracker = Pose(leftKey); f.RightTracker = Pose(rightKey); f.Chest = Pose(chestKey);
            if (hands != null)
            {
                f.LeftJoints = Joints(hands.leftHand, leftJointsAt, out leftJointsValidCount);
                f.RightJoints = Joints(hands.rightHand, rightJointsAt, out rightJointsValidCount);
                bool lv = f.LeftJoints.Valid && f.LeftJoints.Age < 0.2f, rv = f.RightJoints.Valid && f.RightJoints.Age < 0.2f;
                if (leftJointsWas && !lv) { leftJointDrops++; DropoutEvents.Enqueue($"finger_dropout LEFT joints={leftJointsValidCount}/10"); }
                if (rightJointsWas && !rv) { rightJointDrops++; DropoutEvents.Enqueue($"finger_dropout RIGHT joints={rightJointsValidCount}/10"); }
                leftJointsWas = lv; rightJointsWas = rv;
            }
            if (calStep >= 0) StepCalibration(f, cal);
            UpdateStatus(f);
            return f.Head.Valid;
        }

        void DriveCamera()
        {
            if (!rigCamera || !IsAvailable || !Head(out var p, out var r)) return;
            rigCamera.transform.SetPositionAndRotation(W(p), W(r));
        }
        void LateUpdate() => DriveCamera();

        public void BeginCalibration(GestureRecognizer rec)
        {
            calRec = rec ?? calRec; calStep = 0; calStepStart = Time.realtimeSinceStartupAsDouble;
            align = Quaternion.identity; alignPos = Vector3.zero; leftKey = rightKey = chestKey = null; reachSamples.Clear();
            DropoutEvents.Enqueue("calibration_start");
        }

        static readonly string[] prompts = {
            "Stand at the centre, face the NORTH road, arms relaxed at your sides. Hold still.",
            "Move only your LEFT hand (wave it).",
            "Move only your RIGHT hand (wave it).",
            "Stretch BOTH arms out sideways at shoulder height and hold.",
            "Hold both hands in front of you, fingers spread, where you can see them.",
        };
        const double StepSeconds = 3.0;

        void StepCalibration(BodyFrame f, Calibration cal)
        {
            double el = Time.realtimeSinceStartupAsDouble - calStepStart;
            CalibrationPrompt = $"CALIBRATION {calStep + 1}/{prompts.Length}: {prompts[calStep]} ({StepSeconds - el:0.0}s)";
            if (calStep == 3 && el > 1.5 && f.LeftTracker.Valid && f.RightTracker.Valid && calRec != null)
                reachSamples.Add(((calRec.Hand(f, true) - calRec.Shoulder(f, true)).magnitude + (calRec.Hand(f, false) - calRec.Shoulder(f, false)).magnitude) * 0.5f);
            if (el < StepSeconds) return;
            switch (calStep)
            {
                case 0:
                    if (!Head(out var hp, out var hr)) { calStepStart = Time.realtimeSinceStartupAsDouble; return; } // wait for head
                    float yaw = Compass.YawOf(GestureRecognizer.Flat(hr * Vector3.forward));
                    align = Quaternion.Euler(0, -yaw, 0);
                    alignPos = -(align * new Vector3(hp.x, 0, hp.z));      // officer stands at the junction centre
                    cal.shoulderDrop = 0.14f * Mathf.Max(1.2f, hp.y);
                    cal.forwardYaw = 0;
                    break;
                case 1: leftKey = MostMoved(null); DropoutEvents.Enqueue("role LEFT=" + Describe(leftKey)); break;
                case 2: rightKey = MostMoved(leftKey); DropoutEvents.Enqueue("role RIGHT=" + Describe(rightKey)); break;
                case 3:
                    if (reachSamples.Count > 10) cal.armReach = Mathf.Clamp(reachSamples.OrderBy(x => x).ElementAt(reachSamples.Count / 2), 0.45f, 0.85f);
                    chestKey = cands.Values.Where(c => c.Valid && c.Key != leftKey && c.Key != rightKey && c.Path < 0.15f).Select(c => c.Key).FirstOrDefault();
                    if (chestKey != null) { cal.chestYawOffset = Compass.YawOf(GestureRecognizer.Flat(cands[chestKey].Rot * Vector3.forward)); DropoutEvents.Enqueue("role CHEST=" + Describe(chestKey)); }
                    break;
                case 4:
                    // tracker-to-hand offset from the optical palm joint, only if both are seen together
                    if (f.LeftJoints.Valid && f.LeftTracker.Valid) cal.leftTrackerToHand = ClampOffset(Quaternion.Inverse(f.LeftTracker.Rotation) * (f.LeftJoints.Palm - f.LeftTracker.Position), cal.leftTrackerToHand);
                    if (f.RightJoints.Valid && f.RightTracker.Valid) cal.rightTrackerToHand = ClampOffset(Quaternion.Inverse(f.RightTracker.Rotation) * (f.RightJoints.Palm - f.RightTracker.Position), cal.rightTrackerToHand);
                    cal.calibrated = leftKey != null && rightKey != null && leftKey != rightKey;
                    calRec?.ResetState(0);
                    CalibrationPrompt = cal.calibrated ? "Calibration done." : "Calibration incomplete: hand trackers not identified. Bare-hand pointing still works. Press C or restart to retry.";
                    DropoutEvents.Enqueue("calibration_end calibrated=" + cal.calibrated + $" reach={cal.armReach:0.00}");
                    calStep = -1; return;
            }
            foreach (var c in cands.Values) c.Path = 0;
            calStep++; calStepStart = Time.realtimeSinceStartupAsDouble;
        }

        string Describe(string key) => key != null && cands.TryGetValue(key, out var c) ? c.Name : "none (no device moved > 0.3 m)";
        static Vector3 ClampOffset(Vector3 o, Vector3 fallback) => o.magnitude < 0.12f ? o : fallback;
        string MostMoved(string exclude) => cands.Values.Where(c => c.Key != exclude && c.Path > 0.3f).OrderByDescending(c => c.Path).Select(c => c.Key).FirstOrDefault();

        string StaticInfo()
        {
            if (staticInfo != null) return staticInfo;
            var loader = XRGeneralSettings.Instance?.Manager?.activeLoader;
            var feats = OpenXRSettings.Instance != null ? OpenXRSettings.Instance.GetFeatures<OpenXRFeature>().Where(x => x.enabled).Select(x => x.GetType().Name) : Enumerable.Empty<string>();
            staticInfo = $"Loader: {(loader ? loader.name : "NONE")}  OpenXR runtime: {OpenXRRuntime.name} {OpenXRRuntime.version}  api {OpenXRRuntime.apiVersion}\n" +
                         $"Ext tracker: {OpenXRRuntime.IsExtensionEnabled("XR_HTC_vive_xr_tracker_interaction")}  hand: {OpenXRRuntime.IsExtensionEnabled("XR_EXT_hand_tracking")}  pc-tracker: {OpenXRRuntime.IsExtensionEnabled("XR_HTCX_vive_tracker_interaction")}\n" +
                         $"Features: {string.Join(", ", feats)}";
            return staticInfo;
        }

        void UpdateStatus(BodyFrame f)
        {
            if (Time.frameCount % 10 != 0 && StatusText.Length > 0) return; // ~7 Hz is enough to read
            var sb = new StringBuilder();
            sb.AppendLine(StaticInfo());
            sb.AppendLine(f.Head.Valid ? $"Head: OK pos {f.Head.Position:F2}" : "Head: NOT TRACKED");
            var bound = slots.Where(s => s.Pos.controls.Count > 0).Select(s => s.Label).ToList();
            sb.AppendLine($"Tracker bindings resolved: {(bound.Count == 0 ? "NONE" : string.Join(",", bound))}  devices seen: {cands.Count}");
            foreach (var c in cands.Values)
                sb.AppendLine($"  [{Role(c)}] {c.Name} valid:{(c.Valid ? "OK" : "--")} isTracked:{(c.IsTrackedFlag ? 1 : 0)} state:{c.TrackingState} age:{(c.Age < 0 ? "n/a" : (c.Age * 1000).ToString("0") + "ms")} drops:{c.Dropouts}");
            string hs = hands == null ? "NONE (no running XRHandSubsystem)" : $"{hands.subsystemDescriptor.id} running:{hands.running}";
            sb.AppendLine($"Hands: {hs}");
            if (hands != null)
                sb.AppendLine($"  L tracked:{(hands.leftHand.isTracked ? 1 : 0)} joints {leftJointsValidCount}/10 drops:{leftJointDrops}   R tracked:{(hands.rightHand.isTracked ? 1 : 0)} joints {rightJointsValidCount}/10 drops:{rightJointDrops}");
            StatusText = sb.ToString().TrimEnd();
        }
    }
}
#endif
