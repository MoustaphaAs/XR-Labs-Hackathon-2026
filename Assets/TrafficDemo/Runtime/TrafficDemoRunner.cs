using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using RI = RoadIncidents;

namespace TrafficDemo
{
    public enum Scenario { FullDemo, SingleCarMilestone }

    // Scene entry point: owns the traffic model, recognizer, input selection, visuals, HUD and log.
    public sealed class TrafficDemoRunner : MonoBehaviour
    {
        [Header("Scene")]
        public Scenario scenario = Scenario.FullDemo;
        public int seed = 7;
        public bool autoSpawn = true;
        public SimConfig sim = new SimConfig();
        public GestureConfig gestures = new GestureConfig();

        [Header("Vehicle models (Golf, Van, Land Cruiser)")]
        public GameObject[] carModels = new GameObject[0];
        public static readonly float[] DefaultModelLengths = { 4.25f, 4.9f, 4.95f };
        public float[] modelLengths = (float[])DefaultModelLengths.Clone();
        // Verified with XR Labs > Traffic Demo > Report Model Bounds (Logs/TrafficDemo/model_preview.png): red marker = travel direction.
        public static readonly float[] DefaultModelYawOffsets = { 0f, 180f, 180f };
        public float[] modelYawOffsets = (float[])DefaultModelYawOffsets.Clone();
        public Material baseMaterial, lineMaterial;

        [Header("Rig")]
        public Transform officer;          // avatar root at the junction centre
        public Camera rigCamera;           // headset camera, driven by the live source
        public Camera spectatorCamera;
        public MonoBehaviour liveSource;   // IBodyInputSource (TrafficDemo.XR.LiveXRInputSource), optional

        public DemoPipeline Pipeline { get; private set; }
        public TrafficSim Sim => Pipeline.Sim;
        public TrafficController Control => Pipeline.Control;
        public GestureRecognizer Recognizer => Pipeline.Recognizer;
        public SyntheticBody Synth => Pipeline.Synth;
        public string ActiveSource { get; private set; } = "";
        public string LogPath => log?.Path;
        public BodyFrame LastFrame { get; private set; }

        string lastNoteSent = "";
        SessionLog log; System.Random rng; StreamWriter diag; double nextDiag; bool[] lastValid = new bool[6]; float acc; double nextSample; readonly double[] nextSpawn = new double[4];
        int simEventsSeen, ctlEventsSeen; double beckonEndAt = -1; int pointCycle;
        bool showHelp = true, showDiag; string note = ""; float noteAt = -10f; string lastNote = "";
        SpectatorView SpecView => spectatorCamera ? spectatorCamera.GetComponent<SpectatorView>() : null;
        readonly Dictionary<string, CarView> views = new Dictionary<string, CarView>();
        readonly TextMesh[] boards = new TextMesh[4]; TextMesh hmdHud;
        LineRenderer armL, armR, pointRay; Transform torsoVis, headVis;
        Font font; const float Step = 0.02f;

        public IBodyInputSource Live => liveSource as IBodyInputSource;
        public bool LiveActive => Live != null && Live.IsAvailable;

        [Header("Game (city scene; unused by the rehearsal scene)")]
        public bool monochrome;               // game presentation (icons, plates, boards); colours come from fullColour
        public bool fullColour = true;        // the current design: real colours everywhere (false = the earlier grey style)
        public Material monoMaterial, glowMaterial;
        public Material paintTemplate;        // lit colour template for generated vehicles, lamps and debris (expansion VehicleView)
        public VehicleLibrary vehicleLibrary; // part-split meshes and saved part / paint materials (Config/VehicleLibrary.asset)
        Material rtHeadlight, rtTaillight, rtIndicator; float headlightBoost = 1f;
        public GameObject truckPrefab;
        public event System.Action<float> SimStepped;   // once per active simulation step (incident training advances here)
        RI.ImpactBlocks impact; int collisionsShown;
        public RI.ImpactBlocks Impact => impact;
        [HideInInspector] public bool Paused;                 // menus: traffic frozen, tracking still read
        [HideInInspector] public bool gameKeysExternal;       // a GameDirector owns R / M / N / Esc
        public SpawnScheduler Scheduler { get; set; }
        public GameSession Session { get; set; }
        public event System.Action<Order, bool> OrderProcessed;
        public event System.Action<string> Noted;
        double synthResetAt = -1; bool wasPaused;
        public readonly List<string> RecentEvents = new List<string>(); public int EventCount { get; private set; }
        void Remember(double t, string e) { EventCount++; RecentEvents.Add($"{t:0.0}s {e}"); if (RecentEvents.Count > 8) RecentEvents.RemoveAt(0); }

        void Awake()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (spectatorCamera && !spectatorCamera.GetComponent<SpectatorView>()) spectatorCamera.gameObject.AddComponent<SpectatorView>().officer = officer;
            BuildStaticVisuals();
            var fx = new GameObject("Impact pool"); impact = fx.AddComponent<RI.ImpactBlocks>();
            if (vehicleLibrary)
            {
                // runtime copies of the lamp materials: weather can brighten them without touching the saved assets
                rtHeadlight = new Material(vehicleLibrary.headlight); rtTaillight = new Material(vehicleLibrary.taillight); rtIndicator = new Material(vehicleLibrary.indicator);
                RI.VehicleView.PartMaterial = GeneratedPart;
            }
            ResetDemo();
        }

        void OnDestroy() { CloseLogs(); if (RI.VehicleView.PartMaterial == (System.Func<RI.VehicleView, string, bool, Color, Material>)GeneratedPart) RI.VehicleView.PartMaterial = null; }
        public void CloseLogs() { log?.Dispose(); log = null; diag?.Dispose(); diag = null; }
        void OnApplicationPause(bool p) { if (p) log?.Flush(); }

        public void ResetDemo() => ResetDemo(true);
        public void ResetDemo(bool stage)
        {
            if (impact) impact.ResetFx();
            chargeId = null; inactionStage = 0;
            foreach (var v in views.Values) { if (v.view) v.view.StopSounds(); if (v.badge) Destroy(v.badge.gameObject); Destroy(v.root); }
            views.Clear(); collisionsShown = 0;
            var keepYaw = Pipeline != null ? Synth.BodyYaw : 0f;
            Pipeline = new DemoPipeline(sim, gestures, Pipeline?.Recognizer.Cal);
            if (Pipeline.Recognizer.Cal.calibrated) { Synth.BodyYaw = keepYaw; Recognizer.ResetState(keepYaw); }
            rng = new System.Random(seed);
            simEventsSeen = ctlEventsSeen = 0; acc = 0; nextSample = 0; beckonEndAt = -1; synthResetAt = -1;
            if (stage) Stage();
            OpenLog();
        }

        // City scene: swap in a configuration (game mode) and start from an empty or staged junction.
        public void Configure(SimConfig cfg, int newSeed, bool stage) { sim = cfg; seed = newSeed; cfg.seed = newSeed; ResetDemo(stage); }

        public (int model, float length) PickCar(System.Random r)
        {
            int m = carModels.Length > 0 ? r.Next(carModels.Length) : r.Next(3);
            return (m, m < modelLengths.Length ? modelLengths[m] : 4.3f);
        }

        void OpenLog()
        {
            log?.Dispose();
            bool live = Live != null && Live.IsAvailable;
            ActiveSource = live ? "LIVE_XR" : "EDITOR_REHEARSAL";
            string dir = Application.isEditor ? Path.GetFullPath(Path.Combine(Application.dataPath, "../Logs/TrafficDemo")) : Path.Combine(Application.persistentDataPath, "TrafficDemoLogs");
            string build = $"{Application.version}|{Application.buildGUID}|{Application.platform}|{(Application.isEditor ? "editor" : "player")}|{Application.unityVersion}";
            log = new SessionLog(dir, ActiveSource, build);
            log.Row(0, "session_start", Recognizer, Control, "", "", $"scenario={scenario};seed={seed};source={ActiveSource}");
            diag?.Dispose();
            diag = new StreamWriter(new FileStream(Path.Combine(dir, $"DIAG_{ActiveSource}_{log.SessionId}.txt"), FileMode.Create, FileAccess.Write, FileShare.ReadWrite));
            nextDiag = 0;
            Diag(0, $"build={build} source={ActiveSource} xrDeviceActive={UnityEngine.XR.XRSettings.isDeviceActive} xrDevice='{UnityEngine.XR.XRSettings.loadedDeviceName}' device='{SystemInfo.deviceModel}' os/firmware='{SystemInfo.operatingSystem}' csv={log.Path}");
            Diag(0, live ? "Editor simulation keys: DISABLED (live input)" : "Editor simulation: ACTIVE (synthetic body, keyboard) - not headset data");
        }

        void Stage()
        {
            for (int i = 0; i < 4; i++) nextSpawn[i] = 8 + i * 1.7;
            if (scenario == Scenario.SingleCarMilestone) { SpawnCar(Approach.North, 0); return; }
            // Beat 1: South is already at its line when East (on South's right) approaches: South yields until East has passed.
            // North and West join from t=8 s via auto-spawn.
            Sim.Spawn(Approach.South, 0, modelLengths[0], Sim.StopLineS - 2f, 0f); SpawnCar(Approach.East, 16f);
        }

        Vehicle SpawnCar(Approach a, float s)
        {
            int m = carModels.Length > 0 ? rng.Next(carModels.Length) : rng.Next(3);
            float len = m < modelLengths.Length ? modelLengths[m] : 4.3f;
            return Sim.Spawn(a, m, len, s);
        }

        void AutoSpawn(double t)
        {
            if (!autoSpawn) return;
            if (scenario == Scenario.SingleCarMilestone)
            {
                if (Sim.Vehicles.All(v => v.Phase == VehiclePhase.Cleared) && t > nextSpawn[0]) { SpawnCar(Approach.North, 0); nextSpawn[0] = t + 3; }
                else if (Sim.Vehicles.Any(v => v.Phase != VehiclePhase.Cleared)) nextSpawn[0] = t + 3;
                return;
            }
            for (int i = 0; i < 4; i++)
            {
                if (t < nextSpawn[i]) continue;
                var a = (Approach)i;
                var queue = Sim.Vehicles.Where(v => v.From == a && v.Phase == VehiclePhase.Approaching).ToList();
                float lastRear = queue.Count == 0 ? float.MaxValue : queue.Min(v => v.S - v.Length);
                if (queue.Count < 3 && lastRear > 8f) SpawnCar(a, 0f);
                nextSpawn[i] = t + 6 + rng.NextDouble() * 3;
            }
        }

        void Update()
        {
            // A script recompile during Play (Unity's default for script changes) drops the non-serialized simulation state.
            if (Pipeline == null) { Debug.LogWarning("[TrafficDemo] Scripts were recompiled during Play mode: stop and press Play again."); enabled = false; return; }
            bool live = Live != null && Live.IsAvailable;
            if ((live ? "LIVE_XR" : "EDITOR_REHEARSAL") != ActiveSource) OpenLog();
            if (rigCamera) rigCamera.enabled = live;
            if (spectatorCamera) spectatorCamera.enabled = !live || !Application.isMobilePlatform;
            if (note != lastNoteSent) { lastNoteSent = note; Noted?.Invoke(note); }
            HandleKeys(live);
            acc += Mathf.Min(Time.deltaTime, 0.1f);
            while (acc >= Step) { acc -= Step; StepOnce(Step, live); }
            UpdateVisuals();
        }

        public void StepOnce(float dt, bool live)
        {
            double t = Sim.Time + dt;
            var f = new BodyFrame { Time = t };
            if (live) { if (!Live.Fill(f, Recognizer.Cal)) f.Source = "LIVE_XR(no frame)"; else f.Source = "LIVE_XR"; }
            else
            {
                f = Synth.Frame(t);
                if (beckonEndAt > 0 && t > beckonEndAt) { Synth.Right = SynthArm.Down; Synth.HeadYawOffset = 0; beckonEndAt = -1; }
                if (synthResetAt > 0 && t > synthResetAt) { Synth.Neutral(); synthResetAt = -1; }
            }
            LastFrame = f;
            if (Paused)
            {
                // menus: tracking state stays current for the hand ray and pinch; any gesture output is discarded, never an order
                Recognizer.Update(f, null, null, null); // output discarded: nothing can order traffic from a menu
                if (live) for (string e = Live.DequeueEvent(); e != null; e = Live.DequeueEvent()) { Remember(t, e); Diag(t, "EVENT " + e); }
                wasPaused = true; return;
            }
            if (wasPaused) { wasPaused = false; if (live) Recognizer.ResetState(Recognizer.BodyYaw); } // a pose held in the menu must not fire on resume
            if (live) for (string e = Live.DequeueEvent(); e != null; e = Live.DequeueEvent()) { Remember(t, e); log.Row(t, "xr_event", Recognizer, Control, "", "", e); Diag(t, "EVENT " + e); }
            if (Scheduler != null) Scheduler.Tick(Sim, t, PickCar); else AutoSpawn(t);
            foreach (var (o, ok) in Pipeline.Step(dt, f, !(live && Live.CalibrationRunning)))
            {
                if (o.Kind != OrderKind.Expire) log.Row(t, ok ? "order_accepted" : "order_rejected", Recognizer, Control, o.ToString(), o.VehicleId, Control.LastRejection);
                OrderProcessed?.Invoke(o, ok);
            }
            SimStepped?.Invoke(dt);
            Session?.Tick(Sim, dt);
            DrainEvents();
            if (t >= nextSample) { nextSample = t + 0.2; log.Row(t, "sample", Recognizer, Control, "", "", Recognizer.LastNote); }
            if (t >= nextDiag) { nextDiag = t + 1.0; Diag(t, "SNAPSHOT\n" + HudText(true)); }
            TrackValidity(t);
        }

        void DrainEvents()
        {
            for (; simEventsSeen < Sim.Events.Count; simEventsSeen++) { var e = Sim.Events[simEventsSeen]; log.Row(e.Time, e.Kind, Recognizer, Control, "", e.VehicleId, e.Detail); }
            for (; ctlEventsSeen < Control.Events.Count; ctlEventsSeen++) { var e = Control.Events[ctlEventsSeen]; log.Row(e.Time, e.Kind, Recognizer, Control, "", e.VehicleId, e.Detail); }
        }

        // Editor keys only move the synthetic body; orders still come from the recognizer.
        void HandleKeys(bool live)
        {
            if (DeskInput.Down(KeyCode.F1)) showHelp = !showHelp;
            if (!gameKeysExternal)
            {
                if (DeskInput.Down(KeyCode.R)) { ResetDemo(); note = "reset"; return; }
                if (DeskInput.Down(KeyCode.M)) { scenario = scenario == Scenario.FullDemo ? Scenario.SingleCarMilestone : Scenario.FullDemo; ResetDemo(); return; }
            }
            if (DeskInput.Down(KeyCode.E)) { log.Flush(); note = "log flushed: " + log.Path; }
            if (DeskInput.Down(KeyCode.C))
            {
                if (live) Live.BeginCalibration(Recognizer);
                else { Recognizer.Cal.forwardYaw = 0; Recognizer.Cal.calibrated = true; Recognizer.ResetState(0); Synth.BodyYaw = 0; Synth.Neutral(); note = "rehearsal calibrated: facing north"; }
                log.Row(Sim.Time, "calibration_start", Recognizer, Control, "", "", ActiveSource);
            }
            // View-only keys (no orders): camera and diagnostics, allowed in live mode too.
            if (DeskInput.Down(KeyCode.V) && SpecView) { SpecView.Next(); note = "camera: " + SpecView.Name; }
            if (DeskInput.Down(KeyCode.F2)) showDiag = !showDiag;
            if (live)
            {
                if (DeskInput.AnyDown && !DeskInput.Down(KeyCode.C) && !DeskInput.Down(KeyCode.F1) && !DeskInput.Down(KeyCode.E) && !DeskInput.Down(KeyCode.V) && !DeskInput.Down(KeyCode.F2)) note = "LIVE_XR active: rehearsal keys disabled (no keyboard substitution)";
                return;
            }
            var s = Synth;
            if (DeskInput.Down(KeyCode.Alpha1)) { s.Neutral(); note = "neutral"; }
            if (DeskInput.Down(KeyCode.Alpha2)) { s.Right = SynthArm.Up; note = "raise right arm"; }
            if (DeskInput.Down(KeyCode.Alpha3)) { s.Left = s.Right = SynthArm.Side; note = "both arms horizontal"; }
            if (DeskInput.Down(KeyCode.Alpha4)) { s.Left = SynthArm.Side; s.Right = SynthArm.Down; note = "left arm horizontal"; }
            if (DeskInput.Down(KeyCode.Alpha5)) { s.Left = s.Right = SynthArm.Down; note = "lower arms"; }
            if (DeskInput.Down(KeyCode.H)) { s.HeadYawOffset = s.HeadYawOffset == 0 ? 70 : 0; note = "head turn " + s.HeadYawOffset; }
            if (DeskInput.Down(KeyCode.B)) { s.BodyYaw = Mathf.Repeat(s.BodyYaw + 90, 360); s.Left = s.Right = SynthArm.Down; note = "body quarter turn -> yaw " + s.BodyYaw; }
            if (DeskInput.Down(KeyCode.S)) { s.Right = SynthArm.Scratch; note = "head scratch (should not trigger)"; }
            if (DeskInput.Down(KeyCode.X)) { s.Right = SynthArm.Reach; note = "ordinary reach (should not trigger)"; }
            if (DeskInput.Down(KeyCode.F)) { s.FingersLost = !s.FingersLost; note = "finger tracking " + (s.FingersLost ? "LOST" : "restored"); }
            if (DeskInput.Down(KeyCode.T)) { s.TrackersLost = !s.TrackersLost; note = "hand trackers " + (s.TrackersLost ? "LOST" : "restored"); }
            if (DeskInput.Down(KeyCode.P)) PointAtNext();
            if (DeskInput.Down(KeyCode.N)) { if (Session != null && (Session.Scored || Session.Mode == GameMode.Tutorial)) note = "N (operator reset) is rehearsal-only: not available in scored or training modes"; else ReturnToNormal(); }
            if (DeskInput.Down(KeyCode.W)) { s.Right = SynthArm.Whistle; synthResetAt = Sim.Time + 0.7; note = "whistle (hand to mouth)"; }
            if (DeskInput.Down(KeyCode.G)) PalmAtNearest();
            if (DeskInput.Down(KeyCode.K))
            {
                string id = Control.SelectedId;
                Pipeline.Beckon(); beckonEndAt = Sim.Time + 1.3; note = "beckon" + (id == null ? " (no target selected)" : " " + id);
            }
        }

        // Rehearsal: open palm toward the nearest approaching lead car that can still stop.
        public bool PalmAtNearest()
        {
            Vehicle best = null;
            for (int i = 0; i < 4; i++) { var l = Sim.LeadOf((Approach)i); if (l != null && !l.Waiting && Sim.CanStillStop(l) && !Control.Policy.IsHeld(l.Id) && (best == null || l.S > best.S)) best = l; }
            if (best == null) { note = "no approaching car that can still stop"; return false; }
            Pipeline.PalmAt(best); synthResetAt = Sim.Time + 0.9; note = "palm stop toward " + best.Id; return true;
        }

        public bool PointAtNext()
        {
            var leads = new List<Vehicle>();
            for (int i = 0; i < 4; i++) { var l = Sim.LeadOf((Approach)((i + pointCycle) % 4)); if (l != null && l.Waiting) leads.Add(l); }
            if (leads.Count == 0) { note = "no waiting lead car to point at"; return false; }
            var target = leads[0]; pointCycle = ((int)target.From + 1) % 4;
            PointAt(target);
            return true;
        }

        // Operator command (rehearsal only): lanes back to priority to the right. Not a gesture; logged with source "operator".
        public void ReturnToNormal()
        {
            var o = new Order { Kind = OrderKind.Normal, Source = "operator", Detail = "N key" };
            bool ok = Control.Apply(o, Sim.Time, Sim);
            log.Row(Sim.Time, ok ? "order_accepted" : "order_rejected", Recognizer, Control, o.ToString(), "", "operator: return to normal");
            note = "operator: lanes back to priority to the right";
        }

        public void PointAt(Vehicle target) { Pipeline.PointAt(target); note = "point at " + target.Id; }

        // ---------------- visuals ----------------
        sealed class CarView { public GameObject root; public TextMesh label; public Renderer roof; public LineRenderer outline; public float length; public Renderer[] brake; public Transform plate; public bool lastBrake; public RI.VehicleView view; public float lastSpeed; public float height; public EmergencyBadge badge; }
        // GENERAL STOP banner second part: only "all stopped" once nothing near the lines is still braking or clearing.
        public string GeneralStopStatus()
        {
            Sim.StopStatus(Session != null ? Session.Rules.inactionRelevantRange : 40f, out int braking, out int clearing, out _);
            return braking == 0 && clearing == 0 ? Loc.T("order_all_stopped") : Loc.T("order_stopping", braking, clearing);
        }
        // Officer inaction presentation: horns from 2 s, more from 3 s, the lead car restless from 4 s; at the end it charges the officer.
        int inactionStage; string chargeId; float chargeT; Vector3 chargeFrom, chargeTo; Quaternion chargeRot;
        public bool Charging => chargeId != null;
        public void StartCharge(string id)
        {
            var v = id != null ? Sim.Find(id) : null; if (v == null) return;
            chargeId = id; chargeT = 0; chargeFrom = Sim.CenterPosition(v);
            Vector3 travel = Compass.TravelDir(v.From); chargeTo = officer ? officer.position - travel * 2.4f : -travel * 2.4f; chargeTo.y = 0;
            chargeRot = Quaternion.LookRotation(travel);
            if (views.TryGetValue(id, out var cv) && cv.view) cv.view.Horn(id.GetHashCode() + 3, Sim.Time + 100);
        }
        public void StopCharge() { chargeId = null; }
        readonly Dictionary<string, Material> monoCache = new Dictionary<string, Material>();
        public Material Mono(float gray, float emission = 0f)
        {
            string k = $"{gray:0.00}|{emission:0.00}";
            if (monoCache.TryGetValue(k, out var m) && m) return m;
            m = monoMaterial ? new Material(monoMaterial) : new Material(Shader.Find("TrafficDemo/Mono") ?? Shader.Find("Standard"));
            m.SetColor("_Color", new Color(gray, gray, gray)); m.color = new Color(gray, gray, gray); if (m.HasProperty("_Emission")) m.SetFloat("_Emission", emission); m.mainTexture = null;
            m.enableInstancing = true; monoCache[k] = m; return m;
        }
        // Monochrome identities: Golf light grey, Van white, Land Cruiser dark grey, truck mid grey.
        static readonly float[] ModelGray = { 0.72f, 0.95f, 0.28f };
        // Full colour: lit colour material through the same city shader (TrafficDemo/Mono with saturation 1).
        public Material Col(Color c, float emission = 0f)
        {
            string k = $"c{ColorUtility.ToHtmlStringRGB(c)}|{emission:0.00}";
            if (monoCache.TryGetValue(k, out var m) && m) return m;
            m = monoMaterial ? new Material(monoMaterial) : new Material(Shader.Find("TrafficDemo/Mono") ?? Shader.Find("Standard"));
            m.SetColor("_Color", c); m.color = c; if (m.HasProperty("_Emission")) m.SetFloat("_Emission", emission); if (m.HasProperty("_Saturation")) m.SetFloat("_Saturation", 1f); m.mainTexture = null;
            m.enableInstancing = true; monoCache[k] = m; return m;
        }
        Material State(Color c, float grey, float emission = 0f) => fullColour ? Col(c, emission) : Mono(grey, emission);
        static readonly Color[] Paints = { new Color(0.75f, 0.08f, 0.08f), new Color(0.10f, 0.28f, 0.72f), new Color(0.92f, 0.92f, 0.90f), new Color(0.62f, 0.64f, 0.67f),
                                           new Color(0.08f, 0.08f, 0.09f), new Color(0.10f, 0.36f, 0.20f), new Color(0.95f, 0.62f, 0.10f), new Color(0.35f, 0.18f, 0.12f) };
        static Color PaintFor(string id) { int h = 17; foreach (char ch in id) h = h * 31 + ch; return Paints[(h & int.MaxValue) % Paints.Length]; }

        // Paint finish per trip: random at spawn (seeded by the run and the trip id), weighted to what each type usually wears.
        static readonly int[][] PaintChoices =
        {
            new[] { 0, 1, 2, 3, 4, 5, 6, 7 },        // hatchback / sedan: all eight
            new[] { 1, 1, 1, 0, 0, 5, 2, 3 },        // van: mostly white and silver
            new[] { 2, 2, 1, 0, 6, 7, 5, 3 },        // SUV: black, white, silver, green, champagne
        };
        public int PaintIndex(Vehicle v)
        {
            int h = seed * 7919 + 17; foreach (char ch in v.Id) h = h * 31 + ch; h &= int.MaxValue;
            var set = v.Kind == RI.VehicleClass.Van || v.Model == 1 ? PaintChoices[1] : v.Kind == RI.VehicleClass.SUV || v.Model == 2 ? PaintChoices[2] : PaintChoices[0];
            return set[h % set.Length];
        }
        public Material PaintOf(Vehicle v) => vehicleLibrary && vehicleLibrary.paints.Length > 0 ? vehicleLibrary.paints[PaintIndex(v) % vehicleLibrary.paints.Length] : null;
        Material ResolvePart(VehiclePart p, Material paint) => p switch
        {
            VehiclePart.Headlight => rtHeadlight, VehiclePart.Taillight => rtTaillight, VehiclePart.Indicator => rtIndicator, _ => vehicleLibrary.Part(p, paint)
        };
        // Parts of the expansion's generated bodies (sedan, 12 m truck, ambulance) mapped to the same library materials.
        Material GeneratedPart(RI.VehicleView view, string label, bool isPaint, Color c)
        {
            if (!vehicleLibrary) return null;
            if (isPaint) return view.paintMaterial;
            switch (label)
            {
                case "Wheel": case "Tyre": return vehicleLibrary.tyre;
                case "Hub": return vehicleLibrary.rim;
                case "Glass": case "Windows": return vehicleLibrary.glass;
                case "Headlamp": return rtHeadlight;
                case "Tail": return rtTaillight;
                case "Chassis": return vehicleLibrary.trim;
                case "Indicator": return rtIndicator;
                case "Box": return view.kind == RI.VehicleClass.BoxTruck ? vehicleLibrary.paints[1] : null; // white cargo box
                default: return null; // stripes, medical symbols, blue lamps keep the kit's colours
            }
        }
        // Fog and rain: lamps glow brighter so approaching vehicles stand out.
        public void SetLampBoost(float k)
        {
            headlightBoost = k; if (!vehicleLibrary || !rtHeadlight) return;
            rtHeadlight.SetColor("_EmissionColor", vehicleLibrary.headlight.GetColor("_EmissionColor") * k);
            rtTaillight.SetColor("_EmissionColor", vehicleLibrary.taillight.GetColor("_EmissionColor") * Mathf.Lerp(1f, k, 0.6f));
        }

        Material Mat(Color c) { var m = baseMaterial ? new Material(baseMaterial) : new Material(Shader.Find("Standard")); m.color = c; return m; }
        LineRenderer Line(Transform parent, Color c, float w)
        {
            var go = new GameObject("line"); go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>(); lr.material = lineMaterial ? lineMaterial : new Material(Shader.Find("Sprites/Default"));
            lr.startColor = lr.endColor = c; lr.startWidth = lr.endWidth = w; lr.useWorldSpace = true; lr.positionCount = 2; return lr;
        }
        TextMesh Text(Transform parent, Vector3 localPos, float size, Color c)
        {
            var go = new GameObject("text"); go.transform.SetParent(parent, false); go.transform.localPosition = localPos;
            var tm = go.AddComponent<TextMesh>(); tm.font = font; tm.GetComponent<MeshRenderer>().sharedMaterial = font.material;
            tm.fontSize = 48; tm.characterSize = size; tm.anchor = TextAnchor.MiddleCenter; tm.color = c; return tm;
        }

        void BuildStaticVisuals()
        {
            for (int i = 0; i < 4; i++)
            {
                var a = (Approach)i;
                var go = new GameObject("Board_" + a);
                float bd = monochrome ? sim.boxHalf + sim.crosswalkWidth + sim.stopLineGap + 2f : 15f, side = monochrome ? -8.5f : -7f; // city: just behind the stop bar, over the kerb
                go.transform.position = Compass.FromDir(a) * bd + Vector3.up * 6f + Vector3.Cross(Vector3.up, Compass.FromDir(a)) * side;
                go.transform.rotation = Quaternion.LookRotation(Compass.FromDir(a));
                boards[i] = Text(go.transform, Vector3.zero, 0.14f, Color.white);
            }
            var avatar = officer ? officer : new GameObject("Officer").transform;
            torsoVis = GameObject.CreatePrimitive(PrimitiveType.Capsule).transform; torsoVis.SetParent(avatar, false);
            torsoVis.localScale = new Vector3(0.45f, 0.65f, 0.3f); torsoVis.localPosition = Vector3.up * 1.05f; Destroy(torsoVis.GetComponent<Collider>());
            torsoVis.GetComponent<Renderer>().sharedMaterial = Mat(new Color(0.1f, 0.2f, 0.55f));
            var chest = GameObject.CreatePrimitive(PrimitiveType.Cube).transform; chest.SetParent(torsoVis, false); // chest badge shows body front
            chest.localScale = new Vector3(0.5f, 0.25f, 0.2f); chest.localPosition = new Vector3(0, 0.25f, 0.45f); Destroy(chest.GetComponent<Collider>());
            chest.GetComponent<Renderer>().sharedMaterial = Mat(new Color(1f, 0.85f, 0.1f));
            headVis = GameObject.CreatePrimitive(PrimitiveType.Sphere).transform; headVis.SetParent(avatar, false);
            headVis.localScale = Vector3.one * 0.25f; Destroy(headVis.GetComponent<Collider>());
            headVis.GetComponent<Renderer>().sharedMaterial = Mat(new Color(0.9f, 0.75f, 0.6f));
            var visor = GameObject.CreatePrimitive(PrimitiveType.Cube).transform; visor.SetParent(headVis, false);
            visor.localScale = new Vector3(0.8f, 0.35f, 0.4f); visor.localPosition = new Vector3(0, 0.05f, 0.4f); Destroy(visor.GetComponent<Collider>());
            visor.GetComponent<Renderer>().sharedMaterial = Mat(Color.black);
            armL = Line(avatar, new Color(0.3f, 0.6f, 1f), 0.07f); armR = Line(avatar, new Color(1f, 0.4f, 0.3f), 0.07f);
            pointRay = Line(avatar, monochrome && !fullColour ? Color.white : Color.yellow, monochrome ? 0.006f : 0.02f);
            if (rigCamera) { hmdHud = Text(rigCamera.transform, new Vector3(0, -0.05f, 1.6f), 0.0055f, Color.white); hmdHud.anchor = TextAnchor.MiddleCenter; }
        }

        static readonly Color[] ModelTints = { new Color(0.2f, 0.4f, 0.85f), new Color(0.92f, 0.92f, 0.88f), new Color(0.25f, 0.4f, 0.25f) };
        CarView MakeCar(Vehicle v)
        {
            var cv = new CarView { root = new GameObject("Car_" + v.Id), length = v.Length };
            GameObject body = null;
            Color paint = PaintFor(v.Id);
            bool realModel = !v.Truck && !v.Emergency && v.Model >= 0 && v.Model < carModels.Length && carModels[v.Model] != null;
            var kind = v.Kind;
            if (!v.Truck && !v.Emergency && kind == RI.VehicleClass.BoxTruck) kind = RI.VehicleClass.Hatchback;
            if (v.External) { } // incident training: the incident session draws the body; only markers here
            else if (realModel)
            {
                body = Instantiate(carModels[v.Model]);
                foreach (var c in body.GetComponentsInChildren<Collider>()) Destroy(c);
                NormalizeModel(body, v.Length, v.Model < modelYawOffsets.Length ? modelYawOffsets[v.Model] : 0);
                if (fullColour && vehicleLibrary && vehicleLibrary.Apply(body, v.Model, PaintOf(v), ResolvePart) > 0) { } // part-split meshes, one material per part
                else
                {
                    var tint = fullColour ? Col(paint) : monochrome ? Mono(ModelGray[v.Model % ModelGray.Length]) : Mat(ModelTints[v.Model % ModelTints.Length]);
                    foreach (var r in body.GetComponentsInChildren<Renderer>()) r.sharedMaterials = Enumerable.Repeat(tint, r.sharedMaterials.Length).ToArray();
                }
            }
            else if (v.Truck && truckPrefab)
            {
                body = Instantiate(truckPrefab);
                foreach (var c in body.GetComponentsInChildren<Collider>()) Destroy(c);
            }
            else if (!fullColour && v.Truck) { body = VehicleFactory.BuildTruck(g => Mono(g), v.Length, v.Width); foreach (var c in body.GetComponentsInChildren<Collider>()) Destroy(c); }
            if (body) body.transform.SetParent(cv.root.transform, true);
            if (!v.External)
            {
                // expansion vehicle view on the centred pivot (+Z = nose): indicators, ambulance lamps and siren, horn; generated body for
                // the sedan, the 12 m truck and the ambulance (and any car without a model)
                var vgo = new GameObject("Vehicle view"); vgo.transform.SetParent(cv.root.transform, false);
                cv.view = vgo.AddComponent<RI.VehicleView>(); cv.view.litTemplate = paintTemplate;
                cv.view.paintMaterial = v.Emergency ? null : PaintOf(v); // ambulances keep their yellow
                if (cv.view.paintMaterial && cv.view.paintMaterial.HasProperty("_Color")) paint = cv.view.paintMaterial.color;
                cv.view.Build(kind, paint, body == null);
            }
            var roof = GameObject.CreatePrimitive(PrimitiveType.Sphere); Destroy(roof.GetComponent<Collider>());
            roof.transform.SetParent(cv.root.transform, false); roof.transform.localPosition = Vector3.up * 2.3f; roof.transform.localScale = Vector3.one * 0.45f;
            cv.roof = roof.GetComponent<Renderer>(); cv.roof.material = monochrome ? State(Color.green, 1f) : Mat(Color.green);
            float height = v.Truck || v.Emergency || v.External ? (float)RI.VehicleSpec.Get(v.Kind).Height : 1.9f;
            if (v.Truck || v.Emergency || v.External) roof.transform.localPosition = Vector3.up * (height + 0.5f);
            cv.height = height;
            cv.label = Text(cv.root.transform, Vector3.up * (height + 1.3f), 0.14f, Color.white);
            if (monochrome)
            {
                // dark plate behind the label for contrast in a grey world; brake lights at the rear
                var plate = GameObject.CreatePrimitive(PrimitiveType.Quad); Destroy(plate.GetComponent<Collider>());
                plate.transform.SetParent(cv.label.transform, false); plate.transform.localPosition = new Vector3(0, 0, 0.02f); plate.transform.localScale = new Vector3(2.6f, 0.62f, 1f);
                plate.GetComponent<Renderer>().sharedMaterial = State(new Color(0.05f, 0.07f, 0.10f), 0.06f); cv.plate = plate.transform;
                cv.brake = new Renderer[2];
                for (int k = 0; k < 2; k++)
                {
                    var bl = GameObject.CreatePrimitive(PrimitiveType.Cube); Destroy(bl.GetComponent<Collider>());
                    bl.transform.SetParent(cv.root.transform, false); bl.transform.localScale = new Vector3(0.32f, 0.14f, 0.06f);
                    bl.transform.localPosition = new Vector3((k == 0 ? -1 : 1) * (v.Width * 0.5f - 0.2f), v.Truck ? 1.0f : 0.85f, -v.Length * 0.5f - 0.02f);
                    cv.brake[k] = bl.GetComponent<Renderer>(); cv.brake[k].sharedMaterial = State(new Color(0.35f, 0.03f, 0.03f), 0.18f);
                    if (v.External) bl.SetActive(false);
                }
            }
            cv.outline = Line(cv.root.transform, monochrome && !fullColour ? Color.white : Color.yellow, monochrome ? 0.12f : 0.08f); cv.outline.useWorldSpace = false; cv.outline.loop = false;
            Vector3 h = new Vector3(v.Width * 0.6f, 0, v.Length * 0.6f); float top = height;
            var pts = new[] { new Vector3(-h.x, 0.05f, -h.z), new Vector3(h.x, 0.05f, -h.z), new Vector3(h.x, 0.05f, h.z), new Vector3(-h.x, 0.05f, h.z), new Vector3(-h.x, 0.05f, -h.z),
                              new Vector3(-h.x, top, -h.z), new Vector3(h.x, top, -h.z), new Vector3(h.x, top, h.z), new Vector3(-h.x, top, h.z), new Vector3(-h.x, top, -h.z) };
            cv.outline.positionCount = pts.Length; cv.outline.SetPositions(pts); cv.outline.enabled = false;
            return cv;
        }

        // Scale to real length, put wheels on the ground, align the long axis with travel (+Z).
        public static void NormalizeModel(GameObject body, float targetLength, float yawOffset)
        {
            body.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            var b = Bounds(body);
            if (b.size.x > b.size.z) body.transform.rotation = Quaternion.Euler(0, 90, 0);
            body.transform.rotation = Quaternion.Euler(0, yawOffset, 0) * body.transform.rotation;
            b = Bounds(body);
            float len = Mathf.Max(b.size.z, 0.01f);
            body.transform.localScale *= targetLength / len;
            b = Bounds(body);
            body.transform.position -= new Vector3(b.center.x, b.min.y, b.center.z);
        }
        public static Bounds Bounds(GameObject go)
        {
            var rs = go.GetComponentsInChildren<Renderer>(); if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.one);
            var b = rs[0].bounds; foreach (var r in rs) b.Encapsulate(r.bounds); return b;
        }

        public void RefreshVisuals() => UpdateVisuals(); // tests and captures that step the simulation themselves

        void UpdateVisuals()
        {
            foreach (var v in Sim.Vehicles)
            {
                if (!views.TryGetValue(v.Id, out var cv)) views[v.Id] = cv = MakeCar(v);
                cv.root.transform.SetPositionAndRotation(Sim.CenterPosition(v), Quaternion.Euler(0f, Sim.YawOf(v), 0f)); // route tangent: curves through turns
                if (v.Id == chargeId)
                {   // controlled, non-graphic charge toward the officer (the camera is never moved)
                    chargeT += Time.unscaledDeltaTime; float u = Mathf.SmoothStep(0, 1, Mathf.Clamp01(chargeT / 1.1f));
                    cv.root.transform.SetPositionAndRotation(Vector3.Lerp(chargeFrom, chargeTo, u) + Vector3.up * 0.04f * Mathf.Sin(chargeT * 40f) * (1 - u), chargeRot);
                }
                else if (Session != null && Session.InactionRunning && v.Id == Session.InactionLeaderId && Session.InactionSeconds >= 4.0)
                    cv.root.transform.position += cv.root.transform.right * 0.05f * Mathf.Sin(Time.time * 31f) + Vector3.up * 0.03f * Mathf.Abs(Mathf.Sin(Time.time * 23f)); // restless
                if (v.Emergency && v.Clock != null)
                {
                    if (v.Phase == VehiclePhase.Approaching && v.Clock.Seconds > 0)
                    {
                        if (!cv.badge) cv.badge = EmergencyBadge.Create(font, lineMaterial ? lineMaterial : new Material(Shader.Find("Sprites/Default")));
                        Camera bc = spectatorCamera && spectatorCamera.enabled ? spectatorCamera : rigCamera;
                        cv.badge.Show(cv.root.transform.position + Vector3.up * (cv.height + 2.4f), v.Clock.Seconds, RI.BlockedClock.Limit, bc);
                    }
                    else if (cv.badge) cv.badge.Hide();
                }
                if (cv.view)
                {
                    cv.view.PauseSound(Paused);
                    cv.view.Signals(v.Turn, !Paused && Sim.Blinking(v), v.Emergency && v.Phase != VehiclePhase.Cleared && !Paused, Sim.Time);
                    // hard braking (near miss, sudden stop): horn, at most once per 4 s per vehicle
                    if (!Paused && cv.lastSpeed - v.Speed > Sim.MaxDecelOf(v) * Time.deltaTime * 0.8f && cv.lastSpeed > 5f && v.Phase == VehiclePhase.Approaching) cv.view.Horn(v.Id.GetHashCode(), Sim.Time);
                    cv.lastSpeed = v.Speed;
                }
                bool sel = v.Id == Control.SelectedId, released = v.Id == Control.Policy.ReleasedVehicle;
                if (monochrome) MonoCarState(v, cv, sel, released);
                else
                {
                    Color c = v.Waiting ? Color.red : v.Braking ? new Color(1f, 0.5f, 0f) : Color.green;
                    cv.roof.material.color = c;
                    cv.outline.enabled = sel;
                    cv.label.text = v.Id + (sel ? "\nSELECTED" : released ? "\nRELEASED" : v.NoReturn ? "\nclearing" : v.Waiting ? "\nSTOP" : "");
                    cv.label.color = sel ? Color.yellow : released ? Color.cyan : Color.white;
                }
                if (spectatorCamera && spectatorCamera.enabled) cv.label.transform.rotation = Quaternion.LookRotation(cv.label.transform.position - spectatorCamera.transform.position);
                else if (rigCamera) cv.label.transform.rotation = Quaternion.LookRotation(cv.label.transform.position - rigCamera.transform.position);
            }
            foreach (var id in views.Keys.ToList()) if (Sim.Find(id) == null) { if (views[id].view) views[id].view.StopSounds(); if (views[id].badge) Destroy(views[id].badge.gameObject); Destroy(views[id].root); views.Remove(id); }
            // inaction horns: one driver at 2 s, the others from 3 s, the leader again at 4 s
            int stage = Session != null && Session.InactionRunning ? (Session.InactionSeconds >= 4 ? 3 : Session.InactionSeconds >= 3 ? 2 : Session.InactionSeconds >= 2 ? 1 : 0) : 0;
            if (stage > inactionStage && !Paused)
                foreach (var v in Sim.Vehicles)
                {
                    if (!v.Waiting || !views.TryGetValue(v.Id, out var hv) || !hv.view) continue;
                    bool lead = v.Id == Session.InactionLeaderId;
                    if ((stage == 1 && lead) || (stage == 2 && !lead) || (stage == 3 && lead)) hv.view.Horn(v.Id.GetHashCode() + stage, Sim.Time + 100 * stage);
                }
            inactionStage = stage;
            // A real contact that ends a scored run: the two vehicles break apart (render-only pieces on unscaled time; no colliders).
            while (collisionsShown < Sim.CollisionLog.Count)
            {
                var c = Sim.CollisionLog[collisionsShown++];
                if (Session == null || !Session.HasLosses || !impact || impact.Playing) continue;
                if (views.TryGetValue(c.A, out var va) && views.TryGetValue(c.B, out var vb) && va.view && vb.view) impact.Play(va.view, vb.view, c.Point + Vector3.up * 0.5f);
            }

            for (int i = 0; i < 4; i++)
            {
                var a = (Approach)i; var st = Control.Policy.StateFor(a);
                // Lane state only; per-car reasons are on each car label and in the F2 diagnostics.
                int queued = Sim.Vehicles.Count(v => v.From == a && v.Waiting);
                if (monochrome)
                {
                    float stall = Session != null ? Session.StalledFor[i] : 0f;
                    string warn = Session != null && Session.HasLosses && stall >= Session.Rules.gridlockWarnSeconds ? $"\n! {Mathf.CeilToInt(Session.Rules.gridlockSeconds - stall)} s" : "";
                    boards[i].text = $"{Loc.Road(a.ToString())}\n{(st == ApproachState.Stop ? "■ " + Loc.T("label_stop") : st == ApproachState.MayDrive ? "▲ " + Loc.T("label_go") : "◊ " + Loc.T("order_normal"))}" + (queued > 0 ? $"  ·  {queued}" : "") + warn;
                    float pulse = warn != "" ? 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.time * 6f)) : 1f;
                    Color bc = !fullColour ? (st == ApproachState.Yield ? new Color(0.7f, 0.7f, 0.7f) : Color.white)
                             : st == ApproachState.Stop ? new Color(1f, 0.32f, 0.28f) : st == ApproachState.MayDrive ? new Color(0.35f, 1f, 0.45f) : new Color(1f, 0.92f, 0.70f);
                    boards[i].color = bc * pulse; boards[i].color = new Color(boards[i].color.r, boards[i].color.g, boards[i].color.b, 1f);
                }
                else
                {
                    boards[i].text = $"{a.ToString().ToUpper()}  {StateLabel(st)}" + (queued > 0 ? $"\n{queued} waiting" : "");
                    boards[i].color = st == ApproachState.Stop ? new Color(1f, 0.35f, 0.3f) : st == ApproachState.MayDrive ? new Color(0.4f, 1f, 0.4f) : Color.white;
                }
                Camera cam = spectatorCamera && spectatorCamera.enabled ? spectatorCamera : rigCamera;
                if (cam) boards[i].transform.rotation = Quaternion.LookRotation(boards[i].transform.position - cam.transform.position);
            }

            var f = LastFrame; var g = Recognizer;
            if (monochrome && torsoVis.gameObject.activeSelf) { torsoVis.gameObject.SetActive(false); headVis.gameObject.SetActive(false); armL.enabled = armR.enabled = false; }
            if (f != null && f.Head.Valid)
            {
                if (!monochrome) {
                headVis.position = f.Head.Position; headVis.rotation = f.Head.Rotation;
                torsoVis.rotation = Quaternion.Euler(0, g.BodyYaw, 0);
                torsoVis.position = new Vector3(f.Head.Position.x, 1.05f, f.Head.Position.z);
                SetArm(armL, g.LeftTrackerValid, g.Shoulder(f, true), g.Hand(f, true));
                SetArm(armR, g.RightTrackerValid, g.Shoulder(f, false), g.Hand(f, false)); }
                HandJoints? pj = g.FingerPoseR == "point" ? f.RightJoints : g.FingerPoseL == "point" ? f.LeftJoints : (HandJoints?)null;
                pointRay.enabled = pj.HasValue;
                if (pj.HasValue) { pointRay.SetPosition(0, pj.Value.IndexTip); pointRay.SetPosition(1, pj.Value.IndexTip + (pj.Value.IndexTip - pj.Value.IndexProximal).normalized * 40f); }
            }
            if (hmdHud) { hmdHud.gameObject.SetActive(rigCamera && rigCamera.enabled && (!monochrome || showDiag)); hmdHud.text = HudText(false); } // game: world panels replace it, F2 shows it
        }

        // Grey-scale feedback: value, outline, icon and text distinguish every state.
        void MonoCarState(Vehicle v, CarView cv, bool sel, bool released)
        {
            var st = v.Perceived.StateFor(v.From, v.Id);
            bool held = Control.Policy.IsHeld(v.Id);
            string icon, text; float roof; Color hue;
            bool impatient = Session != null && Session.InactionRunning && v.Id == Session.InactionLeaderId && Session.InactionSeconds >= 3.0;
            if (sel) { icon = "●"; text = Loc.T("label_selected") + "\n<size=30>" + Loc.T("label_waiting_cmd") + "</size>"; roof = 1f; hue = new Color(1f, 0.86f, 0.10f); }
            else if (impatient) { icon = "!!"; text = Loc.T("label_impatient"); roof = Mathf.Repeat(Time.time, 0.4f) < 0.2f ? 1f : 0.3f; hue = new Color(1f, 0.15f, 0.1f) * roof; }
            else if (v.Distracted) { icon = "(!)"; text = Loc.T("label_distracted"); roof = 0.5f + 0.5f * Mathf.Abs(Mathf.Sin(Time.time * 7f)); hue = new Color(1f, 0.20f, 0.85f) * roof; }
            else if (released) { icon = "▲"; text = Loc.T("label_released"); roof = 1f; hue = new Color(0.25f, 0.85f, 1f); }
            else if (v.Emergency && v.Phase == VehiclePhase.Approaching) { icon = "+"; text = Loc.T("label_emergency"); roof = 1f; hue = new Color(0.15f, 0.45f, 1f); }
            else if (held) { icon = "■"; text = Loc.T("label_held"); roof = 0.05f; hue = new Color(0.95f, 0.15f, 0.12f); }
            else if (v.NoReturn) { icon = "»"; text = Loc.T("label_clearing"); roof = 0.8f; hue = new Color(1f, 0.55f, 0.10f); }
            else if (v.Waiting && st == ApproachState.Stop) { icon = "■"; text = Loc.T("label_stop"); roof = 0.05f; hue = new Color(0.95f, 0.15f, 0.12f); }
            else if (v.Waiting) { icon = "◊"; text = ""; roof = 0.35f; hue = new Color(0.85f, 0.85f, 0.85f); }
            else if (v.Phase == VehiclePhase.Approaching && st == ApproachState.MayDrive) { icon = "▲"; text = Loc.T("label_go"); roof = 1f; hue = new Color(0.20f, 0.90f, 0.30f); }
            else { icon = ""; text = ""; roof = v.Braking ? 0.4f : 0.85f; hue = v.Braking ? new Color(1f, 0.6f, 0.1f) : new Color(0.20f, 0.90f, 0.30f); }
            cv.roof.sharedMaterial = fullColour ? Col(new Color(Mathf.Round(hue.r * 10f) / 10f, Mathf.Round(hue.g * 10f) / 10f, Mathf.Round(hue.b * 10f) / 10f), roof > 0.9f ? 0.6f : 0f)
                                                : Mono(Mathf.Round(roof * 10f) / 10f, roof > 0.9f ? 0.6f : 0f);
            cv.roof.enabled = v.Phase == VehiclePhase.Approaching;
            cv.label.text = Paused || icon == "" && text == "" ? "" : $"{icon} {text}".Trim() + $"\n<size=34>{v.Id}</size>"; // labels draw on top: hidden behind menus
            cv.label.richText = true;
            cv.label.color = fullColour && icon != "" ? Color.Lerp(hue, Color.white, 0.35f) : sel || released || v.Distracted ? Color.white : new Color(0.85f, 0.85f, 0.85f);
            if (cv.plate) { cv.plate.gameObject.SetActive(cv.label.text != ""); cv.plate.localScale = new Vector3(Mathf.Max(1.6f, 0.36f * Mathf.Max(text.Length + 2, v.Id.Length)), 1.05f, 1f); cv.plate.localPosition = new Vector3(0, -0.12f, 0.02f); }
            cv.outline.enabled = sel || v.Distracted && Mathf.Repeat(Time.time, 0.6f) < 0.3f;
            cv.outline.widthMultiplier = sel ? 1f + 0.4f * Mathf.Sin(Time.time * 5f) : 0.5f;
            if (cv.brake != null && cv.lastBrake != v.Braking) { cv.lastBrake = v.Braking; foreach (var b in cv.brake) b.sharedMaterial = v.Braking ? State(new Color(1f, 0.1f, 0.08f), 1f, 1f) : State(new Color(0.35f, 0.03f, 0.03f), 0.18f); }
        }

        void Diag(double t, string text) { if (diag == null) return; diag.WriteLine($"[{t:0.00}s {System.DateTime.UtcNow:HH:mm:ss.fff}Z] {text}"); diag.Flush(); }

        // Dropouts of each stream as the recognizer sees it (both modes).
        void TrackValidity(double t)
        {
            var g = Recognizer;
            bool[] now = { g.HeadValid, g.LeftTrackerValid, g.RightTrackerValid, g.LeftJointsValid, g.RightJointsValid, g.ChestValid };
            string[] names = { "head", "left_tracker", "right_tracker", "left_joints", "right_joints", "chest" };
            for (int i = 0; i < now.Length; i++)
                if (now[i] != lastValid[i]) { lastValid[i] = now[i]; string e = $"{names[i]} {(now[i] ? "valid" : "LOST")}"; log.Row(t, "validity", g, Control, "", "", e); Diag(t, e); }
        }

        static string StateLabel(ApproachState s) => s == ApproachState.Stop ? "STOP" : s == ApproachState.MayDrive ? "MAY DRIVE" : "PRIORITY TO RIGHT";
        static void SetArm(LineRenderer lr, bool ok, Vector3 a, Vector3 b) { lr.enabled = ok; lr.SetPosition(0, a); lr.SetPosition(1, b); }

        public string HudText(bool full)
        {
            var g = Recognizer; var c = Control; var sb = new StringBuilder();
            sb.AppendLine($"INPUT: {ActiveSource}   scenario: {scenario}   t={Sim.Time:0.0}s");
            sb.AppendLine($"Order: {c.LastOrder}  [{c.LastOrderSource}]   Pose now: {g.RawPose}");
            sb.AppendLine($"Lane policy: {c.Policy.Describe()}");
            string held = g.TorsoSrc == TorsoSource.Held ? $" (held {Sim.Time - g.TorsoHeldSince:0.0}s)" : "";
            sb.AppendLine($"Body: {g.BodyYaw:0}deg axis {(g.BodyAxis == Axis.NorthSouth ? "N/S" : "E/W")}  source {g.TorsoSrc}{held}");
            sb.AppendLine($"Selected: {c.SelectedId ?? "-"}   pointing: {g.PointCandidate}");
            sb.AppendLine($"Valid  head:{Y(g.HeadValid)} trkL:{Y(g.LeftTrackerValid)} trkR:{Y(g.RightTrackerValid)} jointsL:{Y(g.LeftJointsValid)}({g.FingerPoseL}) jointsR:{Y(g.RightJointsValid)}({g.FingerPoseR}) chest:{Y(g.ChestValid)}");
            if (!string.IsNullOrEmpty(c.LastRejection)) sb.AppendLine(c.LastRejection);
            if (Live != null && (Live.IsAvailable || full)) { sb.AppendLine(Live.StatusText); if (Live.CalibrationRunning) sb.AppendLine(">> " + Live.CalibrationPrompt); }
            if (full)
            {
                if (note != "") sb.AppendLine("> " + note);
                sb.AppendLine($"Log: {log?.Path}");
            }
            return sb.ToString();
        }
        static string Y(bool b) => b ? "OK" : "--";

        // ---------------- spectator HUD (jury view) ----------------
        GUIStyle sTitle, sBig, sSmall, sBody, sChip, sBadge; Texture2D white;
        static readonly Color Panel = new Color(0.06f, 0.07f, 0.09f, 0.82f);
        // the city game is monochrome: states differ by value, text and icon instead of hue
        bool Grey1 => monochrome && !fullColour;
        Color Red => Grey1 ? new Color(0.20f, 0.20f, 0.20f) : new Color(0.92f, 0.26f, 0.24f);
        Color Green => Grey1 ? new Color(0.58f, 0.58f, 0.58f) : new Color(0.27f, 0.78f, 0.38f);
        Color Amber => Grey1 ? new Color(0.40f, 0.40f, 0.40f) : new Color(0.98f, 0.70f, 0.18f);
        Color Grey => Grey1 ? new Color(0.65f, 0.65f, 0.65f) : new Color(0.62f, 0.66f, 0.72f);
        Color Cyan => Grey1 ? new Color(0.85f, 0.85f, 0.85f) : new Color(0.30f, 0.80f, 0.95f);
        string C(string hex) { if (!Grey1 || !ColorUtility.TryParseHtmlString(hex, out var c)) return hex; float l = c.r * 0.299f + c.g * 0.587f + c.b * 0.114f; return Hex(new Color(l, l, l)); }

        void Styles(float k)
        {
            if (white == null) { white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply(); }
            GUIStyle S(int size, FontStyle fs, TextAnchor an) => new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(size * k), fontStyle = fs, alignment = an, richText = true, wordWrap = false, normal = { textColor = Color.white } };
            sTitle = S(20, FontStyle.Bold, TextAnchor.MiddleLeft); sBig = S(30, FontStyle.Bold, TextAnchor.MiddleCenter);
            sSmall = S(13, FontStyle.Normal, TextAnchor.UpperLeft); sBody = S(15, FontStyle.Normal, TextAnchor.UpperLeft);
            sChip = S(14, FontStyle.Bold, TextAnchor.MiddleCenter); sBadge = S(13, FontStyle.Bold, TextAnchor.MiddleCenter);
            sSmall.wordWrap = sBody.wordWrap = true;
        }
        void Fill(Rect r, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = o; }
        static string Hex(Color c) => "#" + ColorUtility.ToHtmlStringRGB(c);

        void OnGUI()
        {
            if (spectatorCamera == null || !spectatorCamera.enabled || Pipeline == null) return;
            float k = Mathf.Clamp(Screen.height / 1080f, 0.6f, 2f); Styles(k);
            float m = 16 * k, W = Screen.width, H = Screen.height;
            var g = Recognizer; var c = Control; var pol = c.Policy;

            // title + input badge
            var title = new Rect(m, m, 360 * k, 64 * k); Fill(title, Panel);
            GUI.Label(new Rect(title.x + 14 * k, title.y + 6 * k, 340 * k, 30 * k), $"{(monochrome ? "ROAD POLICE" : "TRAFFIC OFFICER")}  <color={C("#8fa3b8")}>{(monochrome ? "XR" : "VR")}</color>", sTitle);
            bool liveSrc = ActiveSource == "LIVE_XR";
            var badge = new Rect(title.x + 14 * k, title.y + 36 * k, 150 * k, 20 * k); Fill(badge, liveSrc ? Green : Amber);
            GUI.Label(badge, liveSrc ? "LIVE  VIVE FOCUS 3" : "EDITOR REHEARSAL", sBadge);
            GUI.Label(new Rect(badge.xMax + 10 * k, badge.y, 180 * k, 20 * k), $"<color={C("#8fa3b8")}>t = {Sim.Time:0.0} s   cam: {(SpecView ? SpecView.Name : "-")}</color>", sSmall);

            // current lane order (centre)
            string order; Color oc;
            if (pol.Mode == PolicyMode.GeneralStop) { order = Loc.T("order_general_line") + "  —  " + GeneralStopStatus(); oc = Red; }
            else if (pol.Mode == PolicyMode.Directional) { order = pol.StopAxis == Axis.NorthSouth ? "NORTH–SOUTH STOP   ·   EAST–WEST GO" : "EAST–WEST STOP   ·   NORTH–SOUTH GO"; oc = Amber; }
            else { order = "PRIORITY TO THE RIGHT"; oc = Grey; }
            var ob = new Rect(W * 0.5f - 330 * k, m, 660 * k, 84 * k); Fill(ob, Panel); Fill(new Rect(ob.x, ob.yMax - 4 * k, ob.width, 4 * k), oc);
            GUI.Label(new Rect(ob.x, ob.y + 4 * k, ob.width, 46 * k), $"<color={Hex(oc)}>{order}</color>", sBig);
            string rel = pol.ReleasedVehicle != null ? $"   ·   released: <color={Hex(Cyan)}>{pol.ReleasedVehicle}</color>" : c.SelectedId != null ? $"   ·   selected: <color={C("#ffe14d")}>{c.SelectedId}</color>" : "";
            GUI.Label(new Rect(ob.x, ob.y + 50 * k, ob.width, 24 * k), $"<color={C("#b9c4d0")}>last order: {c.LastOrder}  [{c.LastOrderSource}]{rel}</color>", new GUIStyle(sSmall) { alignment = TextAnchor.MiddleCenter });

            // lane chips (compass)
            float cs = 64 * k; var cb = new Rect(W - m - cs * 3 - 20 * k, m, cs * 3 + 20 * k, cs * 3 + 52 * k); Fill(cb, Panel);
            Vector2 ctr = new Vector2(cb.x + cb.width / 2, cb.y + 10 * k + cs * 1.5f);
            Fill(new Rect(ctr.x - cs * 0.5f, ctr.y - cs * 0.5f, cs, cs), new Color(1, 1, 1, 0.06f));
            GUI.Label(new Rect(ctr.x - cs * 0.5f, ctr.y - cs * 0.5f, cs, cs), $"<color={C("#8fa3b8")}>{(g.BodyAxis == Axis.NorthSouth ? "faces\nN/S" : "faces\nE/W")}</color>", new GUIStyle(sSmall) { alignment = TextAnchor.MiddleCenter });
            Vector2[] off = { new Vector2(0, -1), new Vector2(1, 0), new Vector2(0, 1), new Vector2(-1, 0) };
            for (int i = 0; i < 4; i++)
            {
                var a = (Approach)i; var st = pol.StateFor(a);
                Color col = st == ApproachState.Stop ? Red : st == ApproachState.MayDrive ? Green : new Color(0.35f, 0.39f, 0.45f);
                var r = new Rect(ctr.x + off[i].x * cs - cs * 0.5f + 2 * k, ctr.y + off[i].y * cs - cs * 0.5f + 2 * k, cs - 4 * k, cs - 4 * k);
                Fill(r, col);
                int q = Sim.Vehicles.Count(v => v.From == a && v.Phase == VehiclePhase.Approaching);
                GUI.Label(r, $"{a.ToString()[0]}\n<size={Mathf.RoundToInt(11 * k)}>{(st == ApproachState.Stop ? "STOP" : st == ApproachState.MayDrive ? "GO" : "YIELD")} · {q}</size>", sChip);
            }
            int passed = Sim.Events.Count(e => e.Kind == "clear");
            GUI.Label(new Rect(cb.x + 10 * k, cb.yMax - 36 * k, cb.width - 20 * k, 30 * k), $"<color={C("#b9c4d0")}>cars through: {passed}   on screen: {Sim.Vehicles.Count}</color>", new GUIStyle(sSmall) { alignment = TextAnchor.MiddleCenter });

            // officer status (bottom-left)
            var sb = new Rect(m, H - m - 128 * k, 420 * k, 128 * k); Fill(sb, Panel);
            string Dot(bool ok, string n) => $"<color={Hex(ok ? Green : Red)}>●</color> {n}";
            string torso = g.TorsoSrc == TorsoSource.Held ? $"held {Sim.Time - g.TorsoHeldSince:0.0}s" : g.TorsoSrc.ToString();
            GUI.Label(new Rect(sb.x + 14 * k, sb.y + 8 * k, sb.width - 28 * k, sb.height - 12 * k),
                $"<b>OFFICER</b>   pose: <b>{g.RawPose}</b>\n" +
                $"body {g.BodyYaw:0}° ({(g.BodyAxis == Axis.NorthSouth ? "N/S" : "E/W")}, {torso})   pointing: {(string.IsNullOrEmpty(g.PointCandidate) ? "-" : g.PointCandidate)}\n" +
                $"{Dot(g.HeadValid, "head")}   {Dot(g.LeftTrackerValid, "tracker L")}   {Dot(g.RightTrackerValid, "tracker R")}\n" +
                $"{Dot(g.LeftJointsValid, "fingers L")} ({g.FingerPoseL})   {Dot(g.RightJointsValid, "fingers R")} ({g.FingerPoseR})" +
                (Live != null && Live.CalibrationRunning ? $"\n<color={Hex(Amber)}>{Live.CalibrationPrompt}</color>" : ""), sBody);

            // toast for the latest action / rejection
            if (note != lastNote) { lastNote = note; noteAt = Time.unscaledTime; }
            string toast = !string.IsNullOrEmpty(c.LastRejection) && Time.unscaledTime - noteAt > 2.5f ? "" : note;
            if (!string.IsNullOrEmpty(toast) && Time.unscaledTime - noteAt < 2.5f)
            {
                var tr = new Rect(W * 0.5f - 260 * k, H - m - 44 * k, 520 * k, 36 * k); Fill(tr, Panel);
                GUI.Label(tr, toast, new GUIStyle(sBody) { alignment = TextAnchor.MiddleCenter, wordWrap = false });
            }

            // key help (bottom-right)
            if (showHelp)
            {
                var hb = new Rect(W - m - 380 * k, H - m - 330 * k, 380 * k, 330 * k); Fill(hb, Panel);
                GUI.Label(new Rect(hb.x + 14 * k, hb.y + 8 * k, hb.width - 28 * k, hb.height - 12 * k),
                    (liveSrc ? "<b>LIVE</b>: orders come only from the headset.\nC calibrate   V camera   F2 diagnostics   F1 help\n" :
                    $"<b>REHEARSAL KEYS</b> <color={C("#8fa3b8")}>(drive a synthetic officer)</color>\n" +
                    "<b>1</b> neutral   <b>2</b> raise right arm (general stop)\n" +
                    "<b>3</b> both arms horizontal   <b>4</b> left arm horizontal\n" +
                    "<b>5</b> lower arms   <b>H</b> head turn (view only)\n" +
                    "<b>B</b> body quarter turn   <b>P</b> point at waiting car\n" +
                    "<b>K</b> beckon   <b>S</b> head scratch   <b>X</b> reach\n" +
                    "<b>F</b> finger loss   <b>T</b> tracker loss   <b>C</b> calibrate\n" +
                    "<b>W</b> whistle   <b>G</b> palm stop (nearest car)\n" +
                    (Session != null ? "<b>Esc</b> pause / menu   <b>Tab</b> skip lesson\n" : "<b>N</b> operator: back to priority to the right\n") +
                    "<b>R</b> reset   <b>M</b> milestone/full   <b>E</b> flush log\n" +
                    "<b>V</b> camera view   <b>F2</b> diagnostics   <b>F1</b> hide help"), sSmall);
            }

            // full diagnostics (F2)
            if (showDiag)
            {
                var db = new Rect(m, title.yMax + 8 * k, Mathf.Min(820 * k, W - 2 * m), H - title.yMax - 150 * k - m); Fill(db, new Color(0, 0, 0, 0.85f));
                GUI.Label(new Rect(db.x + 10 * k, db.y + 6 * k, db.width - 20 * k, db.height - 12 * k), HudText(true), sSmall);
            }
        }
    }
}
