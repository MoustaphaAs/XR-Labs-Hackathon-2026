using System;
using System.Linq;
using UnityEngine;

namespace TrafficDemo
{
    // Game flow for the city scene: Boot -> Calibration (headset) -> Menu -> Tutorial / Endless / Timed / Sponsor demo
    // -> Paused / Results. Owns the world-space menu and HUD, the tutorial ghost and the officer avatars.
    // Traffic, gestures and orders stay in TrafficDemoRunner / DemoPipeline; this class only configures and observes them.
    public sealed class GameDirector : MonoBehaviour
    {
        public TrafficDemoRunner runner;
        public GameConfig config;
        public OfficerAvatar thirdPerson, firstPerson, ghost;
        public WorldPanel menu, hud;
        public RayCursor cursorL, cursorR;
        public Material lineMaterial;

        public GameSession Session { get; } = new GameSession();
        public TutorialController Tutorial { get; } = new TutorialController();
        public GameState State => Session.State;
        public GameMode Mode { get; private set; } = GameMode.None;
        public Difficulty Diff { get; private set; } = Difficulty.Easy;
        public string Page { get; private set; } = "";
        public int Clicks { get; private set; }

        readonly PinchDetector pinchL = new PinchDetector(), pinchR = new PinchDetector();
        SpectatorView spec; Font font; double nextHud; float clickCooldown; Vector3 menuAnchor; float menuYaw;
        readonly SyntheticBody ghostBody = new SyntheticBody(); float ghostT; double tutorialNormalAt = -1, tutorialSpawnAt;
        bool firstTick = true;

        const int LayerFP = 8, LayerTP = 9;
        bool Live => runner.LiveActive;
        ILiveBodyExtras Extras => runner.liveSource as ILiveBodyExtras;
        readonly BodyFrame visual = new BodyFrame(); BodyFrame frameThisUpdate;
        HandSkeletonOverlay overlay; public bool SkeletonOverlay { get => overlay && overlay.enabled; set { if (overlay) overlay.SetVisible(value); } }
        Vector3 rayDirL = Vector3.forward, rayDirR = Vector3.forward; float fps = 60f; string afterCalibration = "main"; int shownStatusLines = -1;
        public PinchDetector PinchLeft => pinchL; public PinchDetector PinchRight => pinchR;

        void Awake()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (config == null) config = ScriptableObject.CreateInstance<GameConfig>();
            Session.Rules = config.rules;
            runner.gameKeysExternal = true; runner.monochrome = true;
            spec = runner.spectatorCamera ? runner.spectatorCamera.GetComponent<SpectatorView>() : null;
            foreach (var p in new[] { menu, hud }) if (p) { p.font = font; p.mono = (v, e) => runner.Mono(Mathf.Round(v * 50f) / 50f, e); }
            if (cursorL) cursorL.Init(lineMaterial, runner.Mono(1f, 1f)); if (cursorR) cursorR.Init(lineMaterial, runner.Mono(1f, 1f));
            runner.OrderProcessed += OnOrder;
            Session.Ended += _ => { runner.Paused = true; ShowPage("results"); };
            Tutorial.RepDone += (l, n) => { tutorialNormalAt = runner.Sim.Time + (l == TutorialController.Lesson.PalmStop ? 3.0 : 2.0); };
            Tutorial.LessonStarted += l => StageLesson(l);
            Loc.Changed += () => { ShowPage(Page); RefreshHud(true); };
            if (ghost) ghost.gameObject.SetActive(false);
            overlay = new GameObject("Hand Skeleton Overlay").AddComponent<HandSkeletonOverlay>(); overlay.Init(lineMaterial, runner.Mono(1f, 1f)); overlay.SetVisible(false);
        }

        void OnDestroy() { if (runner) runner.OrderProcessed -= OnOrder; }

        void Start()
        {
            // Menu backdrop: the city with a few parked cars, traffic frozen.
            runner.Configure(CityConfig(false), config.seed, false);
            StageMenuTraffic();
            runner.Paused = true;
            Session.State = Live && !runner.Recognizer.Cal.calibrated ? GameState.Calibration : GameState.Menu;
            if (!Live) { runner.Recognizer.Cal.calibrated = true; runner.Recognizer.Cal.forwardYaw = 0; }
            AnchorMenu(0f);
            ShowPage(State == GameState.Calibration ? "calibration" : "main");
        }

        SimConfig CityConfig(bool rehearsalBehaviour)
        {
            var c = JsonUtility.FromJson<SimConfig>(JsonUtility.ToJson(config.city)); // copy: runs never edit the asset
            if (rehearsalBehaviour) { c.courtesyEnabled = true; c.reactionDelayMin = c.reactionDelayMax = -1f; }
            return c;
        }

        void StageMenuTraffic()
        {
            var sim = runner.Sim;
            for (int i = 0; i < 4; i++) { var a = (Approach)i; sim.Spawn(a, 0, runner.modelLengths[i % 3], sim.StopLineS - 0.5f, 0f).Model = i % 3; sim.Spawn(a, 0, runner.modelLengths[(i + 1) % 3], sim.StopLineS - 8f, 0f).Model = (i + 1) % 3; }
            runner.Control.Apply(Order.Of(OrderKind.GeneralStop, "menu backdrop"), 0, sim);
        }

        // ---------------- modes ----------------
        public void StartMode(GameMode m, Difficulty d)
        {
            Mode = m; Diff = d; runner.Scheduler = null; runner.Session = Session;
            switch (m)
            {
                case GameMode.SponsorDemo:
                    runner.scenario = Scenario.FullDemo; runner.autoSpawn = true;
                    runner.Configure(CityConfig(true), 7, true); break;
                case GameMode.Tutorial:
                    runner.autoSpawn = false; runner.Configure(CityConfig(false), config.seed, false); break;
                default:
                    runner.autoSpawn = false; runner.Configure(CityConfig(false), config.seed + (int)d * 101 + (m == GameMode.Endless ? 7 : 0), false);
                    runner.Scheduler = new SpawnScheduler(runner.seed, config.rules, m, d); break;
            }
            Session.Start(m, d, runner.Sim);
            runner.Paused = false;
            if (m == GameMode.Tutorial) Tutorial.Restart();
            if (ghost) ghost.gameObject.SetActive(m == GameMode.Tutorial);
            ShowPage(""); RefreshHud(true);
            if (spec && !Live && spec.current == SpectatorView.View.Eyes) spec.Set(SpectatorView.View.Officer);
        }

        public void Recalibrate()
        {
            afterCalibration = State == GameState.Paused ? "pause" : "main";
            if (Live) { runner.Live.BeginCalibration(runner.Recognizer); Session.State = GameState.Calibration; runner.Paused = true; AnchorMenu(HeadYaw()); ShowPage("calibration"); }
            else { runner.Recognizer.Cal.forwardYaw = 0; runner.Recognizer.Cal.calibrated = true; runner.Recognizer.ResetState(0); runner.Synth.BodyYaw = 0; runner.Synth.Neutral(); ShowPage(Page); }
        }

        void FinishCalibration()
        {
            if (afterCalibration == "pause" && Mode != GameMode.None) { Session.State = GameState.Paused; AnchorMenu(HeadYaw()); ShowPage("pause"); }
            else { Session.State = GameState.Menu; AnchorMenu(HeadYaw()); ShowPage("main"); }
        }

        public void Pause()
        {
            if (State != GameState.Playing) return;
            Session.Pause(); runner.Paused = true; AnchorMenu(HeadYaw()); ShowPage("pause");
        }
        public void Resume() { if (State != GameState.Paused) return; Session.Resume(); runner.Paused = false; ShowPage(""); }
        public void Restart() { if (Mode != GameMode.None) StartMode(Mode, Diff); }
        public void ReturnToMenu()
        {
            Mode = GameMode.None; runner.Scheduler = null; runner.Session = null; Session.State = GameState.Menu;
            runner.Configure(CityConfig(false), config.seed, false); StageMenuTraffic(); runner.Paused = true;
            if (ghost) ghost.gameObject.SetActive(false);
            AnchorMenu(HeadYaw()); ShowPage("main");
        }

        void OnOrder(Order o, bool ok)
        {
            if (Mode == GameMode.Tutorial) Tutorial.OnOrder(o, ok);
        }

        // ---------------- tutorial staging (controlled traffic) ----------------
        void StageLesson(TutorialController.Lesson l)
        {
            var sim = runner.Sim; var ctl = runner.Control;
            foreach (var v in sim.Vehicles.ToList()) if (v.Phase == VehiclePhase.Approaching && v.S < sim.StopLineS - 30f) sim.Vehicles.Remove(v);
            ctl.Apply(Order.Of(l == TutorialController.Lesson.Whistle || l == TutorialController.Lesson.PointBeckon ? OrderKind.GeneralStop : OrderKind.Normal, "tutorial"), sim.Time, sim);
            tutorialSpawnAt = sim.Time + 0.5; tutorialNormalAt = -1; ghostT = 0;
        }

        void TickTutorial()
        {
            var sim = runner.Sim; var ctl = runner.Control; double t = sim.Time;
            Tutorial.Tick(runner.Recognizer, ctl, t);
            if (Tutorial.Complete) return;
            var lesson = Tutorial.Current;
            if (tutorialNormalAt > 0 && t >= tutorialNormalAt)
            {
                tutorialNormalAt = -1;
                if (lesson != TutorialController.Lesson.Whistle && lesson != TutorialController.Lesson.PointBeckon)
                    ctl.Apply(Order.Of(OrderKind.Normal, "tutorial"), t, sim);
            }
            if (t < tutorialSpawnAt) return;
            int approaching = sim.Vehicles.Count(v => v.Phase == VehiclePhase.Approaching);
            bool anyDistracted = sim.Vehicles.Any(v => v.Distracted && v.Phase == VehiclePhase.Approaching);
            var a = (Approach)UnityEngine.Random.Range(0, 4);
            switch (lesson)
            {
                case TutorialController.Lesson.Whistle:
                    if (!anyDistracted && sim.HasRoomToSpawn(a, VehicleProfile.Car(4.5f))) sim.Spawn(a, VehicleProfile.Car(runner.modelLengths[0]), 0, 25f, -1f, true);
                    tutorialSpawnAt = t + 4; break;
                case TutorialController.Lesson.PointBeckon:
                    if (approaching < 4 && sim.HasRoomToSpawn(a, VehicleProfile.Car(4.5f))) { var c = runner.PickCar(new System.Random((int)(t * 10))); sim.Spawn(a, VehicleProfile.Car(c.length), c.model, 20f); }
                    tutorialSpawnAt = t + 2.5; break;
                default:
                    if (approaching < 5 && sim.HasRoomToSpawn(a, VehicleProfile.Car(4.5f))) { var c = runner.PickCar(new System.Random((int)(t * 10))); sim.Spawn(a, VehicleProfile.Car(c.length), c.model, 0f); }
                    tutorialSpawnAt = t + (lesson == TutorialController.Lesson.PalmStop ? 2.5 : 3.5); break;
            }
        }

        // Ghost officer: loops the current lesson's gesture with the same synthetic skeleton the tests use.
        void TickGhost(float dt)
        {
            if (!ghost || !ghost.gameObject.activeSelf || Tutorial.Complete) { if (ghost) ghost.gameObject.SetActive(false); return; }
            ghostT += dt; var g = ghostBody; g.Neutral(); g.BodyYaw = 0;
            float c = ghostT % 4f; bool on = c > 1.2f && c < 3.4f;
            var target = new Vector3(-2.5f, 1.0f, 12f);
            g.PointTarget = g.PalmTarget = target;
            switch (Tutorial.Current)
            {
                case TutorialController.Lesson.Whistle: if (on) g.Right = SynthArm.Whistle; break;
                case TutorialController.Lesson.VerticalStop: if (on) g.Right = SynthArm.Up; break;
                case TutorialController.Lesson.Horizontal:
                {
                    float h = ghostT % 6f;
                    if (h < 2f) { g.Left = g.Right = SynthArm.Side; }
                    else if (h < 3.5f) { }
                    else g.BodyYaw = Mathf.SmoothStep(0, 90, Mathf.Clamp01((h - 3.5f) / 1.2f));
                    break;
                }
                case TutorialController.Lesson.PointBeckon:
                    if (c < 1.8f) g.Right = SynthArm.Point; else if (c < 3.2f) { g.Right = SynthArm.Beckon; g.BeckonTravel = Vector3.back; g.BeckonStart = ghostT - (c - 1.8f); }
                    break;
                case TutorialController.Lesson.PalmStop: if (on) g.Right = SynthArm.Palm; break;
            }
            // Ghost stands 3 m in front of the officer, facing them (mirror image).
            var cam = HeadPose(out var headPos, out var headRot);
            float yaw = runner.Recognizer.BodyYaw;
            var root = Quaternion.Euler(0, yaw + 32f + 180f, 0); Vector3 origin = new Vector3(headPos.x, 0, headPos.z) + Quaternion.Euler(0, yaw + 32f, 0) * Vector3.forward * 3.2f; // front-right: the road ahead stays visible
            Vector3 W(Vector3 local) => origin + root * local;
            double tt = ghostT; Vector3 l = g.HandPos(true, tt), r = g.HandPos(false, tt);
            var neck = new Vector3(0, g.HeadHeight - g.Cal.shoulderDrop, 0) - Quaternion.Euler(0, g.BodyYaw, 0) * Vector3.forward * 0.06f;
            var pose = new OfficerAvatar.Pose
            {
                neck = W(neck), bodyYaw = yaw + 32f + 180f + g.BodyYaw, headRot = root * Quaternion.Euler(0, g.BodyYaw, 0), headHeight = g.HeadHeight, shoulderDrop = g.Cal.shoulderDrop,
                leftValid = true, rightValid = true, leftHand = W(l), rightHand = W(r),
                leftCurl = g.Left == SynthArm.Point ? OfficerAvatar.PointCurl : g.Left == SynthArm.Palm || g.Left == SynthArm.Beckon ? OfficerAvatar.OpenCurl : OfficerAvatar.Relaxed,
                rightCurl = g.Right == SynthArm.Point ? OfficerAvatar.PointCurl : g.Right == SynthArm.Palm || g.Right == SynthArm.Beckon ? OfficerAvatar.OpenCurl : OfficerAvatar.Relaxed
            };
            ghost.Apply(pose);
        }

        // ---------------- per frame ----------------
        void Update()
        {
            if (runner.Pipeline == null) return;
            if (firstTick) { firstTick = false; if (spec) spec.Set(Live ? SpectatorView.View.Overview : SpectatorView.View.Eyes); if (spec) spec.Snap(); }
            clickCooldown -= Time.unscaledDeltaTime;
            fps = Mathf.Lerp(fps, 1f / Mathf.Max(1e-4f, Time.unscaledDeltaTime), 0.05f);
            frameThisUpdate = Live && Extras != null && Extras.FillVisual(visual) ? visual : runner.LastFrame;
            if (State == GameState.Calibration && (!Live || !runner.Live.CalibrationRunning)) FinishCalibration();
            if ((Page == "calibration" || Page == "tracking") && Time.frameCount % 6 == 0 && menu)
            {
                // the status grows (warnings): rebuild the panel when its line count changes, otherwise just refresh the text
                int lines = Page == "calibration" && Extras?.Calibrator != null ? Extras.Calibrator.Status(runner.Recognizer.Cal).Split('\n').Length : 0;
                if (lines != shownStatusLines) { shownStatusLines = lines; ShowPage(Page); } else menu.Refresh();
            }
            if (DeskInput.Down(KeyCode.F3)) SkeletonOverlay = !SkeletonOverlay;
            if (State == GameState.Playing && Mode == GameMode.Tutorial) TickTutorial();
            HandleKeys();
            HandleInteraction();
            if (Time.unscaledTimeAsDouble >= nextHud) { nextHud = Time.unscaledTimeAsDouble + 0.1; RefreshHud(false); }
        }

        void LateUpdate()
        {
            // the avatar follows a pose sampled this rendered frame (live) instead of the last 50 Hz recognizer step
            var f = Live && Extras != null && Extras.FillVisual(visual) ? visual : runner.LastFrame; var g = runner.Recognizer;
            if (f != null && f.Head.Valid && g != null)
            {
                var pose = OfficerAvatar.PoseFrom(f, g);
                if (thirdPerson) thirdPerson.Apply(pose);
                if (firstPerson) firstPerson.Apply(pose);
            }
            if (overlay && overlay.enabled && f != null && g != null) overlay.Show(f, g);
            TickGhost(Time.deltaTime);
            if (spec)
            {
                HeadPose(out var hp, out var hr); spec.eyePos = hp; spec.eyeRot = hr;
                var cam = spec.GetComponent<Camera>();
                bool eyes = spec.current == SpectatorView.View.Eyes;
                int mask = cam.cullingMask; mask |= 1 << (eyes ? LayerFP : LayerTP); mask &= ~(1 << (eyes ? LayerTP : LayerFP)); cam.cullingMask = mask;
            }
        }

        bool HeadPose(out Vector3 pos, out Quaternion rot)
        {
            var f = runner.LastFrame;
            if (f != null && f.Head.Valid) { pos = f.Head.Position; rot = f.Head.Rotation; return true; }
            pos = new Vector3(0, 1.7f, 0); rot = Quaternion.identity; return false;
        }
        float HeadYaw() { HeadPose(out _, out var r); return Compass.YawOf(GestureRecognizer.Flat(r * Vector3.forward)); }

        void HandleKeys()
        {
            if (DeskInput.Down(KeyCode.Escape))
            {
                if (State == GameState.Playing) Pause(); else if (State == GameState.Paused) Resume();
                else if (State == GameState.Menu && Page != "main") ShowPage("main");
            }
            if (DeskInput.Down(KeyCode.R) && !Live) { if (Mode != GameMode.None) Restart(); }
            if (DeskInput.Down(KeyCode.M) && !Live && Mode == GameMode.SponsorDemo)
            { runner.scenario = runner.scenario == Scenario.FullDemo ? Scenario.SingleCarMilestone : Scenario.FullDemo; runner.ResetDemo(); }
            if (menu && menu.gameObject.activeSelf && !Live)
            {
                if (DeskInput.Down(KeyCode.DownArrow)) menu.MoveHover(1);
                if (DeskInput.Down(KeyCode.UpArrow)) menu.MoveHover(-1);
                if ((DeskInput.Down(KeyCode.Return) || DeskInput.Down(KeyCode.KeypadEnter)) && menu.Hover != null) Click(menu.Hover);
            }
            if (Mode == GameMode.Tutorial && State == GameState.Playing && DeskInput.Down(KeyCode.Tab)) Tutorial.Skip();
        }

        // Mouse (desktop) and hand ray + pinch (headset). Menu pinches never reach the traffic pipeline.
        void HandleInteraction()
        {
            WorldPanel.Button hover = null; bool click = false;
            WorldPanel[] panels = { menu, hud };
            if (!Live)
            {
                cursorL?.Hide(); cursorR?.Hide();
                var cam = runner.spectatorCamera; if (cam == null || !cam.enabled) return;
                var ray = cam.ScreenPointToRay(DeskInput.MousePosition);
                foreach (var p in panels) if (p && p.Raycast(ray, out var b, out _)) { hover = b; break; }
                click = DeskInput.MouseDown();
            }
            else
            {
                var f = frameThisUpdate ?? runner.LastFrame; var g = runner.Recognizer;
                bool any = false;
                foreach (bool left in new[] { false, true })
                {
                    var j = f != null ? (left ? f.LeftJoints : f.RightJoints) : default;
                    var pd = left ? pinchL : pinchR; var cur = left ? cursorL : cursorR;
                    bool valid = f != null && f.Head.Valid && j.Valid && j.Age < g.Cfg.staleAfter;
                    // a ray only from a raised hand in front of the body: hanging hands and traffic gestures do not aim at menus
                    bool raised = valid && j.Wrist.y > f.Head.Position.y - 0.75f && Vector3.Dot(GestureRecognizer.Flat(j.Wrist - f.Head.Position), g.BodyForward) > 0.05f;
                    bool clicked = pd.Update(raised ? j : default);
                    if (!raised) { cur?.Hide(); continue; }
                    Vector3 origin = j.IndexProximal, dir = (j.IndexProximal - g.Shoulder(f, left)).normalized;
                    ref Vector3 sm = ref left ? ref rayDirL : ref rayDirR;
                    if (!pd.Pinching) sm = Vector3.Slerp(sm, dir, 1f - Mathf.Exp(-Time.unscaledDeltaTime / 0.06f)); // steady ray; frozen while pinching
                    var ray = new Ray(origin, sm); bool hitAny = false;
                    foreach (var p in panels)
                        if (p && p.Raycast(ray, out var b, out var pt)) { hitAny = true; cur?.Show(origin, pt, pd.Pinching); if (hover == null) { hover = b; click |= clicked; } break; }
                    if (!hitAny) cur?.Hide();
                    any |= hitAny;
                }
            }
            foreach (var p in panels) if (p) p.SetHover(p.Buttons.Contains(hover) ? hover : null);
            if (click && hover != null) Click(hover);
        }

        void Click(WorldPanel.Button b)
        {
            if (clickCooldown > 0 || b == null || !b.Enabled) return; // one click per press, no duplicates across hands
            clickCooldown = 0.25f; Clicks++; b.OnClick?.Invoke();
        }

        // ---------------- menu pages ----------------
        void AnchorMenu(float yaw)
        {
            HeadPose(out var hp, out _); menuYaw = yaw;
            menuAnchor = new Vector3(hp.x, 0, hp.z) + Quaternion.Euler(0, yaw, 0) * Vector3.forward * 1.5f + Vector3.up * (hp.y + 0.28f);
        }

        public void ShowPage(string page)
        {
            Page = page; if (!menu) return;
            if (page == "") { menu.gameObject.SetActive(false); return; }
            menu.gameObject.SetActive(true); menu.Clear();
            menu.transform.SetPositionAndRotation(menuAnchor, Quaternion.Euler(0, menuYaw, 0));
            menu.Label(() => Loc.T("title"), 0.085f, 1f, 0.0f);
            switch (page)
            {
                case "calibration":
                    menu.Label(() => Loc.T("cal_title"), 0.04f, 0.7f);
                    menu.Label(() => TwoLines(Wrap(runner.Live?.CalibrationPrompt ?? "", 58)), 0.036f, 1f, 0.03f);
                    menu.Label(() => Extras?.Calibrator != null ? Extras.Calibrator.Status(runner.Recognizer.Cal) : "\n\n\n", 0.026f, 0.85f, 0.03f, true);
                    menu.RowSized(0.08f, ("calskip", () => Loc.T("cal_skip"), () => Extras?.SkipCalibrationStep()), ("calrestart", () => Loc.T("cal_restart"), Recalibrate));
                    break;
                case "tracking":
                    menu.Label(() => Loc.T("trk_title"), 0.04f, 0.7f, 0.01f);
                    menu.Label(TrackingText, 0.022f, 0.9f, 0.02f, true);
                    menu.RowSized(0.075f, ("skeleton", () => Loc.T(SkeletonOverlay ? "trk_skeleton_on" : "trk_skeleton_off"), () => { SkeletonOverlay = !SkeletonOverlay; menu.Refresh(); }),
                                          ("recalibrate", () => Loc.T("menu_recalibrate"), Recalibrate));
                    menu.Row(("back", () => Loc.T("menu_back"), () => ShowPage("main")));
                    break;
                case "main":
                    menu.Label(() => Loc.T("subtitle"), 0.034f, 0.7f, 0.04f);
                    menu.Row(("tutorial", () => Loc.T("menu_tutorial"), () => StartMode(GameMode.Tutorial, Difficulty.Easy)));
                    menu.Row(("endless", () => Loc.T("menu_endless"), () => StartMode(GameMode.Endless, Difficulty.Easy)));
                    menu.Row(("timer", () => Loc.T("menu_timer") + "  ›", () => ShowPage("difficulty")));
                    menu.Row(("demo", () => Loc.T("menu_demo"), () => StartMode(GameMode.SponsorDemo, Difficulty.Easy)));
                    LanguageRow();
                    menu.RowSized(0.07f, ("tracking", () => Loc.T("menu_tracking"), () => ShowPage("tracking")), ("recalibrate", () => Loc.T("menu_recalibrate"), Recalibrate),
                                         ("recenter", () => Loc.T("menu_recenter"), () => { AnchorMenu(HeadYaw()); ShowPage(Page); }));
                    menu.Label(() => Loc.T(Live ? "menu_hint_xr" : "menu_hint_desktop"), 0.026f, 0.55f);
                    break;
                case "difficulty":
                    menu.Label(() => Loc.T("menu_choose_difficulty"), 0.036f, 0.7f, 0.03f);
                    foreach (var d in new[] { Difficulty.Easy, Difficulty.Medium, Difficulty.Hard })
                    {
                        var dd = d;
                        menu.RowSized(0.12f, (d.ToString(), () => $"{Loc.T("menu_" + dd.ToString().ToLower())}\n<size=40>{Loc.T("diff_" + dd.ToString().ToLower() + "_desc")}</size>", () => StartMode(GameMode.Timed, dd)));
                    }
                    menu.Row(("back", () => Loc.T("menu_back"), () => ShowPage("main")));
                    break;
                case "pause":
                    menu.Label(() => Loc.T("menu_pause"), 0.05f, 0.8f, 0.03f);
                    menu.Row(("resume", () => Loc.T("menu_resume"), Resume));
                    menu.Row(("restart", () => Loc.T("menu_restart"), Restart));
                    menu.Row(("menu", () => Loc.T("menu_main"), ReturnToMenu));
                    menu.RowSized(0.07f, ("recalibrate", () => Loc.T("menu_recalibrate"), Recalibrate));
                    LanguageRow();
                    break;
                case "results":
                {
                    var s = Session;
                    menu.Label(() => Loc.T(s.Won ? "res_victory" : "res_gameover"), 0.06f, 1f, 0.01f);
                    menu.Label(() => Loc.T(s.EndKey, s.EndKey == "end_collision" ? s.EndDetail : Loc.Road(s.EndDetail)), 0.034f, 0.75f, 0.02f);
                    menu.Label(() => Loc.T("res_score", s.Score), 0.07f, 1f, 0.0f);
                    menu.Label(() => Loc.T("res_stats", s.Cleared, s.Trucks, s.Elapsed), 0.03f, 0.7f, 0.03f);
                    menu.Row(("retry", () => Loc.T("menu_retry"), Restart));
                    menu.Row(("menu", () => Loc.T("menu_main"), ReturnToMenu));
                    break;
                }
            }
            if (Live && runner.Recognizer != null && !runner.Recognizer.LeftJointsValid && !runner.Recognizer.RightJointsValid && page != "calibration" && page != "tracking")
                menu.Label(() => Loc.T("tracking_lost"), 0.03f, 1f);
            menu.Finish();
        }

        void LanguageRow()
        {
            menu.RowSized(0.08f,
                ("en", () => (Loc.Current == Loc.Lang.EN ? "● " : "") + "English", () => Loc.Current = Loc.Lang.EN),
                ("fr", () => (Loc.Current == Loc.Lang.FR ? "● " : "") + "Français", () => Loc.Current = Loc.Lang.FR),
                ("nl", () => (Loc.Current == Loc.Lang.NL ? "● " : "") + "Nederlands", () => Loc.Current = Loc.Lang.NL));
            foreach (var b in menu.Buttons.Skip(menu.Buttons.Count - 3)) b.Selected = b.Id == Loc.Current.ToString().ToLower();
        }

        static string TwoLines(string s) => s.Contains("\n") ? s : s + "\n "; // fixed height: the prompt never overlaps the status

        static string Wrap(string s, int width)
        {
            var words = s.Split(' '); var sb = new System.Text.StringBuilder(); int col = 0;
            foreach (var w in words) { if (col + w.Length > width) { sb.Append('\n'); col = 0; } sb.Append(w).Append(' '); col += w.Length + 1; }
            return sb.ToString().TrimEnd();
        }

        // ---------------- world HUD (visible in the headset) ----------------
        bool hudBuilt; TextMesh hudMode, hudScore, hudOrder, hudWarn, hudTut;
        string sMode = "", sScore = "", sOrder = "", sWarn = "", sTut = ""; // panel Refresh() re-reads these, so hover changes keep the text
        void RefreshHud(bool rebuild)
        {
            if (!hud) return;
            bool show = State == GameState.Playing;
            hud.gameObject.SetActive(show);
            if (!show) return;
            if (rebuild || !hudBuilt)
            {
                hud.Clear(); hud.width = 0.9f;
                sTut = Mode == GameMode.Tutorial ? "\n\n" : ""; // reserve three lines for the lesson text
                hudMode = hud.Label(() => sMode, 0.03f, 0.65f, 0.0f);
                hudScore = hud.Label(() => sScore, 0.06f, 1f, 0.0f);
                hudOrder = hud.Label(() => sOrder, 0.032f, 1f, 0.01f);
                hudWarn = hud.Label(() => sWarn, 0.034f, 1f, 0.0f);
                hudTut = hud.Label(() => sTut, 0.03f, 0.9f, 0.01f);
                hud.RowSized(0.065f, ("pause", () => Loc.T("menu_pause_btn") + "  ‖", Pause));
                hud.Finish(); hudBuilt = true;
            }
            // HUD floats low and to the left of the body's forward direction, facing the officer.
            HeadPose(out var hp, out _); float yaw = runner.Recognizer.BodyYaw - 30f;
            Vector3 pos = new Vector3(hp.x, 0, hp.z) + Quaternion.Euler(0, yaw, 0) * Vector3.forward * 1.7f + Vector3.up * (hp.y - 0.25f);
            hud.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - hp));
            var s = Session;
            sMode = $"{Loc.T(ModeKey())}{(Mode == GameMode.Timed ? "  ·  " + Loc.T("menu_" + Diff.ToString().ToLower()) : "")}  ·  {Loc.T(Live ? "input_live" : "input_rehearsal")}";
            sScore = Mode == GameMode.Timed ? $"{s.Score}   <size=48>{Loc.T("hud_time")} {Mathf.CeilToInt((float)s.TimeLeft) / 60}:{Mathf.CeilToInt((float)s.TimeLeft) % 60:00}</size>"
                          : Mode == GameMode.Endless ? $"{s.Score}   <size=48>{Loc.T("hud_survived")} {s.Elapsed:0} s</size>"
                          : $"<size=48>{s.Cleared} {Loc.T("hud_cleared")}</size>";
            sOrder = OrderText();
            sWarn = s.WarningKey != "" ? "!  " + WarningText() : TrackingWarning();
            hudWarn.color = Color.white * (0.6f + 0.4f * Mathf.Abs(Mathf.Sin(Time.time * 6f)));
            sTut = Mode == GameMode.Tutorial ? TutorialText() : "";
            hud.Refresh();
        }

        // Live only: lost wrist trackers block arm orders; hidden fingers pause the finger gestures.
        public string TrackingWarning()
        {
            if (!Live) return "";
            var g = runner.Recognizer; if (g == null || !g.Cal.trackersIdentified) return "";
            if (!g.LeftTrackerValid || !g.RightTrackerValid)
                return "!  " + Loc.T("warn_tracker_lost", !g.LeftTrackerValid && !g.RightTrackerValid ? Loc.T("side_left") + " + " + Loc.T("side_right") : Loc.T(!g.LeftTrackerValid ? "side_left" : "side_right"));
            // hands hanging at the sides are outside the cameras' view: that is normal, not a fault
            var f = runner.LastFrame;
            if (f != null && f.Head.Valid && ((InView(f, f.LeftTracker) && !g.LeftJointsValid) || (InView(f, f.RightTracker) && !g.RightJointsValid))) return Loc.T("warn_fingers_lost");
            return "";
        }

        static bool InView(BodyFrame f, TrackedPose t)
        {
            if (!t.Valid) return false;
            Vector3 d = t.Position - f.Head.Position;
            return d.magnitude < 0.8f && Vector3.Angle(d, f.Head.Rotation * Vector3.forward) < 45f;
        }

        // Live tracking diagnostics (tracking test page).
        public string TrackingText()
        {
            var g = runner.Recognizer; var sb = new System.Text.StringBuilder();
            string A(float ms) => ms < 0 ? "n/a" : $"{ms:0} ms";
            if (Live && Extras != null)
            {
                var st = Extras.Status;
                sb.AppendLine($"Headset: {(st.HeadsetConnected ? "connected" : "NOT connected")}, {(st.HeadTracked ? "tracked" : "NOT tracked")}    camera-head offset {(st.CameraHeadOffsetM < 0 ? "n/a" : (st.CameraHeadOffsetM * 100).ToString("0.0") + " cm")}");
                sb.AppendLine($"Left tracker: {(st.LeftTrackerConnected ? (st.LeftTrackerTracked ? "tracked" : "connected, NOT tracked") : "not assigned")}  age {A(st.LeftTrackerAgeMs)}  drops {st.LeftTrackerDrops}");
                sb.AppendLine($"Right tracker: {(st.RightTrackerConnected ? (st.RightTrackerTracked ? "tracked" : "connected, NOT tracked") : "not assigned")}  age {A(st.RightTrackerAgeMs)}  drops {st.RightTrackerDrops}   (trackers seen: {st.TrackersSeen})");
                sb.AppendLine($"Hand tracking: {(st.HandSubsystemRunning ? "running" : "NOT running")}   L {(st.LeftHandTracked ? "detected" : "--")} {st.LeftJointsValid}/26 joints  age {A(st.LeftHandAgeMs)}  drops {st.LeftHandDrops}");
                sb.AppendLine($"                                 R {(st.RightHandTracked ? "detected" : "--")} {st.RightJointsValid}/26 joints  age {A(st.RightHandAgeMs)}  drops {st.RightHandDrops}");
            }
            else
            {
                var f = runner.LastFrame;
                sb.AppendLine("DESKTOP REHEARSAL: synthetic body (no headset connected)");
                int lj = f != null && f.LeftJoints.P != null ? f.LeftJoints.ValidCount : 0, rj = f != null && f.RightJoints.P != null ? f.RightJoints.ValidCount : 0;
                sb.AppendLine($"Trackers L {(g.LeftTrackerValid ? "OK" : "--")} R {(g.RightTrackerValid ? "OK" : "--")}   hands L {lj}/26 R {rj}/26");
            }
            sb.AppendLine($"Pinch: L {(pinchL.Pinching ? "PINCH" : "-")}  R {(pinchR.Pinching ? "PINCH" : "-")}    clicks {Clicks}");
            sb.AppendLine($"Gesture: {g.RawPose} (accepted {g.AcceptedPose})   fingers L {g.FingerPoseL} R {g.FingerPoseR}   whistle {(g.WhistleHand ? "yes" : "-")}");
            sb.AppendLine($"Torso: {g.BodyYaw:0}° {g.TorsoSrc}  axis {g.BodyAxis}  head {g.HeadYawFromTorso:+0;-0}° from torso  {(g.TorsoConfident ? "confident" : "head turned far")}");
            int conf = (g.HeadValid ? 20 : 0) + (g.LeftTrackerValid ? 20 : 0) + (g.RightTrackerValid ? 20 : 0) + (g.LeftJointsValid ? 20 : 0) + (g.RightJointsValid ? 20 : 0);
            sb.AppendLine($"Tracking confidence: {conf}%    calibrated: {(g.Cal.calibrated ? "yes" : "no")}  eye {g.Cal.eyeHeight:0.00} m  arm {g.Cal.armReach:0.00} m");
            sb.AppendLine($"Frame rate: {fps:0} fps ({1000f / Mathf.Max(1f, fps):0.0} ms)    tracking events: {runner.EventCount}");
            for (int i = Mathf.Max(0, runner.RecentEvents.Count - 3); i < runner.RecentEvents.Count; i++) sb.AppendLine("  " + runner.RecentEvents[i]);
            return sb.ToString().TrimEnd();
        }

        public string ModeKey() => Mode switch { GameMode.Tutorial => "mode_tutorial", GameMode.Endless => "mode_endless", GameMode.Timed => "mode_timed", GameMode.SponsorDemo => "mode_demo", _ => "mode_menu" };
        public string OrderText()
        {
            var p = runner.Control.Policy;
            string o = p.Mode == PolicyMode.GeneralStop ? Loc.T("order_general") : p.Mode == PolicyMode.Directional ? Loc.T(p.StopAxis == Axis.NorthSouth ? "order_ns_stop" : "order_ew_stop") : Loc.T("order_normal");
            return o;
        }
        public string WarningText()
        {
            var s = Session; if (s.WarningKey == "") return "";
            var parts = s.WarningArg.Split('|');
            return s.WarningKey == "warn_gridlock" ? Loc.T("warn_gridlock", Loc.Road(parts[0]), parts.Length > 1 ? parts[1] : "") : Loc.T("warn_queue", Loc.Road(parts[0]));
        }
        public string TutorialText()
        {
            if (Tutorial.Complete) return Loc.T("tut_done");
            string dots = ""; for (int i = 0; i < TutorialController.RepsNeeded; i++) dots += i < Tutorial.Reps ? "● " : "○ ";
            return $"{Loc.T("tut_lesson", Tutorial.LessonNumber)}   {dots.Trim()}  {Loc.T("tut_reps", Tutorial.Reps)}\n{Wrap(Loc.T(Tutorial.HintKey), 44)}";
        }

        // ---------------- spectator overlay (jury screen) ----------------
        GUIStyle sBig, sMid, sSmall; Texture2D white;
        void OnGUI()
        {
            if (runner.spectatorCamera == null || !runner.spectatorCamera.enabled) return;
            if (white == null) { white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply(); }
            float k = Mathf.Clamp(Screen.height / 1080f, 0.6f, 2f);
            GUIStyle S(int size, FontStyle fs) => new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(size * k), fontStyle = fs, alignment = TextAnchor.MiddleCenter, richText = true, normal = { textColor = Color.white } };
            sBig = S(34, FontStyle.Bold); sMid = S(18, FontStyle.Bold); sSmall = S(14, FontStyle.Normal);
            void Fill(Rect r, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = o; }
            float W = Screen.width, m = 16 * k;
            if (State == GameState.Playing || State == GameState.Paused || State == GameState.Results)
            {
                var r = new Rect(W * 0.5f - 230 * k, m + 92 * k, 460 * k, 64 * k); Fill(r, new Color(0.04f, 0.04f, 0.05f, 0.85f));
                var s = Session;
                string main = Mode == GameMode.Timed ? $"{s.Score}    {Mathf.CeilToInt((float)s.TimeLeft) / 60}:{Mathf.CeilToInt((float)s.TimeLeft) % 60:00}" : Mode == GameMode.Endless ? $"{s.Score}    {s.Elapsed:0} s" : $"{s.Cleared}";
                GUI.Label(new Rect(r.x, r.y + 2 * k, r.width, 40 * k), main, sBig);
                GUI.Label(new Rect(r.x, r.y + 40 * k, r.width, 20 * k), $"<color=#9a9a9a>{Loc.T(ModeKey())}{(Mode == GameMode.Timed ? " · " + Loc.T("menu_" + Diff.ToString().ToLower()) : "")}  ·  {Loc.T("hud_score")} / {(Mode == GameMode.Timed ? Loc.T("hud_time") : Loc.T("hud_cleared"))}</color>", sSmall);
                if (s.WarningKey != "")
                {
                    float a = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 6f));
                    var wr = new Rect(W * 0.5f - 300 * k, r.yMax + 8 * k, 600 * k, 40 * k); Fill(wr, new Color(a, a, a, 0.95f));
                    GUI.Label(wr, $"<color=#000000>!  {WarningText()}</color>", sMid);
                }
                if (Mode == GameMode.Tutorial)
                {
                    var tr = new Rect(W * 0.5f - 360 * k, Screen.height - m - 110 * k, 720 * k, 90 * k); Fill(tr, new Color(0.04f, 0.04f, 0.05f, 0.85f));
                    GUI.Label(tr, TutorialText().Replace("\n", "\n<size=" + Mathf.RoundToInt(16 * k) + ">") + "</size>", sMid);
                }
            }
        }
    }
}
