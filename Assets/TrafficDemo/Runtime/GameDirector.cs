using System;
using System.Linq;
using UnityEngine;
using RI = RoadIncidents;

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
        [Header("Expansion")]
        public RI.RoadFx weather;
        public RI.IncidentSession incidents;
        [Header("Update 3")]
        public AudioClip whistleClip, wastedClip;
        [Range(0f, 1f)] public float whistleVolume = 0.9f;
        public float whistleCooldown = 0.8f;   // s: at most one whistle sound per deliberate gesture
        [Header("Update 4")]
        public UiIcons icons;                  // flags, weather, shift, mode and action icons (XR Labs > Road Police > Build UI Icons)
        public GroundMist mist;                // low-lying mist around the junction, on in Fog
        public DayTime CurrentDay { get; private set; } = DayTime.Midday;
        [Header("Update 5: result and tutorial sounds")]
        public AudioClip gameOverClip, victoryClip, repClip, lessonClip, tickClip;
        [Range(0f, 1f)] public float gameOverVolume = 1f, victoryVolume = 0.9f, repVolume = 0.45f, lessonVolume = 0.7f, tickVolume = 0.6f;
        [Range(0f, 1f)] public float resultAmbienceLevel = 0.3f;   // street, rain and wind level under result screens
        public int GameOverSoundsPlayed { get; private set; }
        public int VictorySoundsPlayed { get; private set; }
        public int RepSoundsPlayed { get; private set; }
        public int LessonSoundsPlayed { get; private set; }
        public int TicksPlayed { get; private set; }
        public TimerDisplay Timer { get; private set; }
        public TutorialGuide Guide { get; private set; }
        public Vehicle GuidedTarget { get; private set; }     // guided tutorial lessons: the distracted car / ambulance to find
        bool resultSoundDone; int lastTickSecond = -1; double guidedStopAt = -1;
        Func<Texture> Ic(string name) { var t = icons ? icons.Get(name) : null; return () => t; }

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
        // incident training
        public RI.Exercise Exercise { get; private set; }
        public Vehicle Proxy { get; private set; }     // stand-in for the targeted driver A in the selection system (never moved by the sim)
        public RI.Weather CurrentWeather { get; private set; } = RI.Weather.Sunny;
        bool trackingHold; int incidentFinishedCount;
        public const float IncidentReadySeconds = 3f;   // get ready: vehicles hold still, gestures are live and count from time zero
        public float ReadyLeft { get; private set; }
        public int IncidentFinishedCount => incidentFinishedCount;
        public bool InactionExercise { get; private set; }      // incident training 4: officer inaction (main traffic model)
        public int WhistlesPlayed { get; private set; }
        public bool WastedShown { get; private set; }
        public float WastedFade { get; private set; }
        public string HandCheckStep => hcStep < HandCheckPoses.Length ? HandCheckPoses[hcStep] : "done";
        static readonly string[] HandCheckPoses = { "open", "fist", "point", "two" };
        int hcStep; AudioSource sfx; double lastWhistleAt = -10; EmergencyBadge trainingBadge; GameObject dim; Material dimMat; Coroutine wastedRoutine;
        public const string StartPageKey = "roadpolice.startpage"; // one-shot: open this menu page at start (editor menu item)

        void Awake()
        {
            font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            if (config == null) config = ScriptableObject.CreateInstance<GameConfig>();
            Session.Rules = config.rules;
            runner.gameKeysExternal = true; runner.monochrome = true;
            spec = runner.spectatorCamera ? runner.spectatorCamera.GetComponent<SpectatorView>() : null;
            foreach (var p in new[] { menu, hud }) if (p) { p.font = font; p.mono = (v, e) => runner.Mono(Mathf.Round(v * 50f) / 50f, e); p.colour = c => runner.Col(c, 1f); p.iconMaterial = lineMaterial; }
            if (cursorL) cursorL.Init(lineMaterial, runner.Mono(1f, 1f)); if (cursorR) cursorR.Init(lineMaterial, runner.Mono(1f, 1f));
            runner.OrderProcessed += OnOrder;
            Session.Ended += _ => { runner.Paused = true; PlayResultSound(Session.Won, Session.EndKey == "end_inaction"); if (Session.EndKey == "end_inaction") wastedRoutine = StartCoroutine(InactionSequence()); else ShowPage("results"); };
            Tutorial.RepDone += (l, n) => { tutorialNormalAt = runner.Sim.Time + (l == TutorialController.Lesson.PalmStop ? 3.0 : 2.0); PlayTutorialSound(l, n); };
            Tutorial.LessonStarted += l => StageLesson(l);
            Loc.Changed += () => { ShowPage(Page); RefreshHud(true); };
            if (ghost) ghost.gameObject.SetActive(false);
            overlay = new GameObject("Hand Skeleton Overlay").AddComponent<HandSkeletonOverlay>(); overlay.Init(lineMaterial, runner.Mono(1f, 1f)); overlay.SetVisible(false);
            runner.SimStepped += OnSimStep;
            RI.ImpactBlocks.KeepClearOf = runner.rigCamera ? runner.rigCamera.transform : null; RI.ImpactBlocks.KeepClearRadius = 4f; // crash pieces stay 4 m from the player
            // 2D effects source on the head (whistle, defeat sting): audible over rain, traffic and sirens
            sfx = (runner.rigCamera ? runner.rigCamera.gameObject : gameObject).AddComponent<AudioSource>(); sfx.playOnAwake = false; sfx.spatialBlend = 0f; sfx.priority = 0;
            sfx.ignoreListenerPause = true;   // result sounds also play while the game is paused / timeScale 0
            trainingBadge = EmergencyBadge.Create(font, lineMaterial);
            Timer = TimerDisplay.Create(font, lineMaterial, icons ? icons.Get("m_timer") : null, LayerFP);
            Guide = TutorialGuide.Create(font, lineMaterial, LayerFP);
            Loc.ViewerYaw = HeadYaw;   // road names on screen are relative to where the officer looks
            if (runner.spectatorCamera) runner.spectatorCamera.gameObject.AddComponent<FogScale>().scale = 0.6f; // jury view sees a little further in fog
            if (incidents) { incidents.tickInUpdate = false; incidents.showWorldBoard = false; incidents.Finished += OnIncidentFinished; } // subscribed exactly once
            int saved = 0; try { saved = PlayerPrefs.GetInt("roadpolice.weather", 0); } catch { }
            SetWeather((RI.Weather)Mathf.Clamp(saved, 0, 4));
        }

        void OnDestroy()
        {
            if (runner) { runner.OrderProcessed -= OnOrder; runner.SimStepped -= OnSimStep; }
            if (Loc.ViewerYaw == (Func<float>)HeadYaw) Loc.ViewerYaw = null;
            if (incidents) incidents.Finished -= OnIncidentFinished;
        }

        // ---------------- weather ----------------
        public void SetWeather(RI.Weather w)
        {
            CurrentWeather = w;
            if (weather) weather.SetWeather(w); // visual and audible only: braking and gesture thresholds are unchanged
            if (mist) mist.Set(w == RI.Weather.Fog);
            ApplyLamps();
            try { PlayerPrefs.SetInt("roadpolice.weather", (int)w); } catch { }
            if (runner && runner.Pipeline != null) runner.Sim.Log("weather", null, w.ToString());
        }

        // Time of day (the difficulty's shift): sun angle and colour, ambient, sky and fog tint over the weather; brighter headlights at dusk.
        public void SetDayTime(DayTime t)
        {
            CurrentDay = t;
            if (weather) weather.SetDayLight(TimeOfDay.Light(t));
            ApplyLamps();
            if (runner && runner.Pipeline != null) runner.Sim.Log("daytime", null, t.ToString());
        }

        void ApplyLamps()
        {
            var w = CurrentWeather;
            float wb = w == RI.Weather.Fog ? 3f : w == RI.Weather.Rain || w == RI.Weather.Snow ? 2f : w == RI.Weather.Cloudy ? 1.3f : 1f;
            if (runner) runner.SetLampBoost(Mathf.Max(wb, TimeOfDay.LampBoost(CurrentDay)));
        }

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
            string start = ""; try { start = PlayerPrefs.GetString(StartPageKey, ""); if (start != "") { PlayerPrefs.DeleteKey(StartPageKey); PlayerPrefs.Save(); } } catch { }
            if (start == "training" && State == GameState.Menu) ShowPage("training");
        }

        SimConfig CityConfig(bool rehearsalBehaviour)
        {
            var c = JsonUtility.FromJson<SimConfig>(JsonUtility.ToJson(config.city)); // copy: runs never edit the asset
            if (rehearsalBehaviour) { c.courtesyEnabled = true; c.reactionDelayMin = c.reactionDelayMax = -1f; c.turnShare = 0f; c.releaseTrustsOfficer = false; } // the straight-through sponsor demo
            else { c.turnShare = config.rules.turnShare; c.releaseTrustsOfficer = true; }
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
            if (m == GameMode.Training) { if (InactionExercise) StartInactionDrill(); else StartTraining(Exercise); return; }
            if (incidents) incidents.Exit(); RemoveProxy(); ClearWasted(); InactionExercise = false;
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
            runner.Sim.Log("weather", null, CurrentWeather.ToString());
            SetDayTime(m == GameMode.Timed ? TimeOfDay.For(d) : m == GameMode.Endless ? TimeOfDay.ForEndless(0f) : DayTime.Midday);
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
            Session.Pause(); runner.Paused = true; if (incidents) incidents.Pause(true); AnchorMenu(HeadYaw()); ShowPage("pause");
        }
        public void Resume() { if (State != GameState.Paused) return; Session.Resume(); runner.Paused = false; if (incidents && !trackingHold) incidents.Pause(false); ShowPage(""); }
        public void Restart() { if (Mode != GameMode.None) StartMode(Mode, Diff); }
        public void ReturnToMenu()
        {
            if (incidents) incidents.Exit(); RemoveProxy(); trackingHold = false; ClearWasted(); InactionExercise = false; ReadyLeft = 0;
            Mode = GameMode.None; runner.Scheduler = null; runner.Session = null; Session.State = GameState.Menu;
            runner.Configure(CityConfig(false), config.seed, false); StageMenuTraffic(); runner.Paused = true;
            if (ghost) ghost.gameObject.SetActive(false);
            SetDayTime(DayTime.Midday);
            AnchorMenu(HeadYaw()); ShowPage("main");
        }

        void OnOrder(Order o, bool ok)
        {
            if (ok && o.Kind == OrderKind.Whistle) PlayWhistle();
            if (Mode == GameMode.Training && InactionExercise && ok && State == GameState.Playing && (o.Kind == OrderKind.Directional || o.Kind == OrderKind.BodyAxis || o.Kind == OrderKind.Beckon))
            {   // a meaningful release before the drivers lose patience
                runner.Sim.Log("incident_end", null, $"result=inaction_clear;t={Session.InactionSeconds:0.00}");
                Session.End(true, "inc_inaction_clear", "", RI.Result.Running, ""); return;
            }
            if (Mode == GameMode.Tutorial) Tutorial.OnOrder(o, ok);
            if (Mode == GameMode.Training && ok) { var e = IncidentInput(o); if (e != RI.InputEvent.None) { runner.Sim.Log("incident_input", Proxy?.Id, $"{o};event={e}"); incidents.Command(e); } }
        }

        // ---------------- incident training (the expansion's three deterministic exercises in the real city) ----------------
        // One whistle sound per recognized gesture (the recognizer re-arms only after the hand leaves the mouth) plus a cooldown.
        public bool PlayWhistle()
        {
            if (Time.unscaledTimeAsDouble - lastWhistleAt < whistleCooldown || sfx == null || whistleClip == null) return false;
            lastWhistleAt = Time.unscaledTimeAsDouble; sfx.PlayOneShot(whistleClip, Mathf.Clamp01(whistleVolume)); WhistlesPlayed++; return true;
        }

        // ---------------- Update 5: result and tutorial sounds (one per event; reset with every new run) ----------------
        bool PlaySfx(AudioClip c, float v) { if (!sfx || !c) return false; sfx.PlayOneShot(c, Mathf.Clamp01(v)); return true; }
        void PlayResultSound(bool won, bool inaction)
        {
            if (resultSoundDone) return; resultSoundDone = true;
            if (won) { if (PlaySfx(victoryClip, victoryVolume)) VictorySoundsPlayed++; }
            else if (inaction) GameOverSoundsPlayed++;   // the WASTED sequence plays its own impact and defeat sting, in time with its fade
            else if (PlaySfx(gameOverClip, gameOverVolume)) GameOverSoundsPlayed++;
        }
        void PlayTutorialSound(TutorialController.Lesson l, int reps)
        {
            bool lessonDone = reps >= TutorialController.RepsNeededFor(l);
            if (lessonDone && l == TutorialController.Lesson.AmbulanceGuided) { if (!resultSoundDone) { resultSoundDone = true; if (PlaySfx(victoryClip, victoryVolume)) VictorySoundsPlayed++; } }
            else if (lessonDone) { if (PlaySfx(lessonClip, lessonVolume)) LessonSoundsPlayed++; }
            else if (PlaySfx(repClip, repVolume)) RepSoundsPlayed++;
        }
        void ResetRunAudio() { resultSoundDone = false; lastTickSecond = -1; if (sfx) sfx.Stop(); if (weather) weather.Duck = 1f; }

        // Incident 4: everyone held by a general stop; the player must give a new command within 5 s (arcade failure otherwise).
        public void StartInactionDrill()
        {
            if (incidents) incidents.Exit(); RemoveProxy(); ClearWasted();
            InactionExercise = true; Mode = GameMode.Training; Diff = Difficulty.Easy; trackingHold = false;
            runner.Scheduler = null; runner.Session = Session; runner.autoSpawn = false;
            var cfg = CityConfig(false); cfg.turnShare = 0f; runner.Configure(cfg, config.seed, false);
            if (ghost) ghost.gameObject.SetActive(false);
            Session.Start(GameMode.Training, Difficulty.Easy, runner.Sim);
            var sim = runner.Sim; runner.Control.Apply(Order.Of(OrderKind.GeneralStop, "incident setup"), sim.Time, sim);
            foreach (var a in new[] { Approach.North, Approach.East, Approach.South })
            {
                sim.Spawn(a, VehicleProfile.FromClass(RoadIncidents.VehicleClass.Sedan, 0.5), -1, sim.StopLineS, 0f);
                sim.Spawn(a, VehicleProfile.FromClass(RoadIncidents.VehicleClass.Hatchback, 0.5), 0, sim.StopLineS - 7.5f, 0f).Model = 0;
            }
            Session.InactionDrill = true; ReadyLeft = IncidentReadySeconds; Session.SuppressInaction = true;
            sim.Log("incident_start", null, $"exercise=inaction;weather={CurrentWeather}");
            runner.Paused = false; ShowPage(""); RefreshHud(true);
            if (spec && !Live && spec.current == SpectatorView.View.Eyes) spec.Set(SpectatorView.View.Officer);
        }

        public void StartTraining(RI.Exercise ex)
        {
            if (!incidents) return;
            ClearWasted(); InactionExercise = false;
            Exercise = ex; Mode = GameMode.Training; Diff = Difficulty.Easy; trackingHold = false;
            runner.Scheduler = null; runner.Session = Session; runner.autoSpawn = false;
            var cfg = CityConfig(false); cfg.turnShare = 0f;
            runner.Configure(cfg, config.seed, false);               // empty junction: ordinary spawning and scoring suspended
            if (ghost) ghost.gameObject.SetActive(false);
            Session.Start(GameMode.Training, Difficulty.Easy, runner.Sim);
            // the officer already holds every road (distracted: the earlier stop the driver missed; early release: the waiting car)
            if (ex != RI.Exercise.Emergency) runner.Control.Apply(Order.Of(OrderKind.GeneralStop, "incident setup"), runner.Sim.Time, runner.Sim);
            incidents.language = Loc.Kit; incidents.viewer = runner.rigCamera ? runner.rigCamera.transform : incidents.viewer;
            incidents.Begin(ex); ReadyLeft = IncidentReadySeconds;
            var a = incidents.Model.A;
            var p = new VehicleProfile { Kind = a.Kind, Length = (float)a.Spec.Length, Width = (float)a.Spec.Width, Emergency = a.Kind == RI.VehicleClass.Ambulance };
            Proxy = runner.Sim.Spawn(Compass.FromKit(a.Path.From), p, -1, 0f, 0f, ex == RI.Exercise.Distracted);
            Proxy.External = true; Proxy.Clock = null; SyncProxy();
            runner.Sim.Log("incident_start", Proxy.Id, $"exercise={ex};weather={CurrentWeather}");
            runner.Paused = false;
            ShowPage(""); RefreshHud(true);
            if (spec && !Live && spec.current == SpectatorView.View.Eyes) spec.Set(SpectatorView.View.Officer);
        }

        // Validated gesture orders -> the exercise's input events. Only A is the targeted driver.
        public RI.InputEvent IncidentInput(Order o)
        {
            if (!incidents || incidents.Model == null || Proxy == null) return RI.InputEvent.None;
            switch (o.Kind)
            {
                case OrderKind.Whistle: return RI.InputEvent.Whistle;
                case OrderKind.GeneralStop: return RI.InputEvent.AllStop;
                case OrderKind.PalmStop: return o.VehicleId == Proxy.Id ? RI.InputEvent.StopTarget : RI.InputEvent.None;
                case OrderKind.Beckon: return runner.Control.Policy.ReleasedVehicle == Proxy.Id ? RI.InputEvent.Release : RI.InputEvent.None;
                case OrderKind.Directional:
                case OrderKind.BodyAxis:
                    // stopping A's road repeats the stop; opening it releases A (emergency: it also holds the conflicting road)
                    if (runner.Control.Policy.StopAxis == Compass.AxisOf(Proxy.From)) return RI.InputEvent.AllStop;
                    return Exercise == RI.Exercise.Emergency ? RI.InputEvent.DirectPriority : RI.InputEvent.Release;
            }
            return RI.InputEvent.None;
        }

        void OnSimStep(float dt)
        {
            Session.TrackingOk = !Live || runner.Recognizer.HeadValid; // no inaction time while the headset is not tracking
            if (Mode == GameMode.Training && InactionExercise)
            {
                if (ReadyLeft > 0f) { ReadyLeft = Mathf.Max(0f, ReadyLeft - dt); Session.SuppressInaction = ReadyLeft > 0f; }
                return;
            }
            if (Mode != GameMode.Training || !incidents || incidents.Model == null) return;
            // tracking interruption: the exercise waits (no active seconds) until the headset tracks again
            bool lost = Live && !runner.Recognizer.HeadValid;
            if (lost != trackingHold) { trackingHold = lost; incidents.Pause(lost); }
            if (ReadyLeft > 0f) { ReadyLeft = Mathf.Max(0f, ReadyLeft - dt); SyncProxy(); return; } // the exercise clock has not started
            incidents.Step(dt); // exactly once per active simulation step; no-op while paused or finished
            SyncProxy();
        }

        void SyncProxy()
        {
            if (Proxy == null || !incidents || incidents.Model == null) return;
            var a = incidents.Model.A; var sim = runner.Sim;
            Proxy.S = sim.Cfg.spawnDistance + (float)a.Front; Proxy.Speed = (float)a.Speed; Proxy.Waiting = a.Speed < 0.05;
            Proxy.Phase = a.Front < -sim.Cfg.boxHalf ? VehiclePhase.Approaching : a.Cleared ? VehiclePhase.Cleared : VehiclePhase.Entered;
            bool distracted = Exercise == RI.Exercise.Distracted && !incidents.Model.Warned && incidents.Model.Outcome == RI.Result.Running;
            Proxy.Distracted = distracted; Proxy.MissedVersion = distracted ? 0 : -1; Proxy.Perceived = runner.Control.Policy;
            if (Proxy.Phase == VehiclePhase.Cleared) RemoveProxy();
        }

        void RemoveProxy() { if (Proxy != null && runner.Pipeline != null) runner.Sim.Vehicles.Remove(Proxy); Proxy = null; }

        void OnIncidentFinished(RI.Result r)
        {
            incidentFinishedCount++;
            if (Mode != GameMode.Training) return;
            runner.Paused = true; // freeze traffic, gestures and spawning; head tracking, menus and UI stay live
            var m = incidents.Model;
            runner.Sim.Log("incident_end", Proxy?.Id, $"result={r};t={m.Elapsed:0.00};blocked={m.Wait.Seconds:0.00};weather={CurrentWeather}");
            Session.Elapsed = m.Elapsed;
            Session.End(r == RI.Result.Clear, "inc_" + r, "", r, $"{Kind(m.A.Kind)} / {Kind(m.B.Kind)}");
        }
        static string Kind(RI.VehicleClass k) => k.ToString();

        // ---------------- tutorial staging (controlled traffic) ----------------
        void StageLesson(TutorialController.Lesson l)
        {
            var sim = runner.Sim; var ctl = runner.Control;
            foreach (var v in sim.Vehicles.ToList()) if (v.Phase == VehiclePhase.Approaching && v.S < sim.StopLineS - 30f) sim.Vehicles.Remove(v);
            ctl.Apply(Order.Of(l == TutorialController.Lesson.Whistle || l == TutorialController.Lesson.PointBeckon ? OrderKind.GeneralStop : OrderKind.Normal, "tutorial"), sim.Time, sim);
            tutorialSpawnAt = sim.Time + 0.5; tutorialNormalAt = -1; ghostT = 0;
            GuidedTarget = null; guidedStopAt = -1; Tutorial.TargetActive = false;
            if (l == TutorialController.Lesson.DistractedGuided || l == TutorialController.Lesson.AmbulanceGuided)
                foreach (var v in sim.Vehicles.ToList()) if (v.Phase == VehiclePhase.Approaching) sim.Vehicles.Remove(v);   // an empty scene: only the guided target matters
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
            if (lesson == TutorialController.Lesson.DistractedGuided || lesson == TutorialController.Lesson.AmbulanceGuided) { TickGuidedLesson(lesson, t); return; }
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

        // Guided lessons (Update 5): the target appears on the road behind the officer, so they must turn to find it (arrows guide them).
        //  distracted: a phone driver is released under the normal order, then a general stop is given that it misses; whistling wakes it.
        //  ambulance: its road is held by a directional stop while cross traffic drives; the officer stops the others and gives it priority
        //             (a body quarter turn, or general stop + point + beckon). Done once it has safely crossed.
        void TickGuidedLesson(TutorialController.Lesson lesson, double t)
        {
            var sim = runner.Sim; var ctl = runner.Control;
            bool alive = GuidedTarget != null && sim.Vehicles.Contains(GuidedTarget);
            if (lesson == TutorialController.Lesson.DistractedGuided)
            {
                if ((!alive || GuidedTarget.Phase != VehiclePhase.Approaching || !GuidedTarget.Distracted) && t >= tutorialSpawnAt)
                {   // first car, or it got through without a whistle: send another
                    ctl.Apply(Order.Of(OrderKind.Normal, "tutorial"), t, sim);
                    var a = RoadBehindHead();
                    if (sim.HasRoomToSpawn(a, VehicleProfile.Car(4.5f))) { GuidedTarget = sim.Spawn(a, VehicleProfile.Car(runner.modelLengths[0]), 0, 0f, -1f, true); guidedStopAt = t + 1.0; }
                    tutorialSpawnAt = t + 3.0;
                }
                if (guidedStopAt > 0 && t >= guidedStopAt) { guidedStopAt = -1; ctl.Apply(Order.Of(OrderKind.GeneralStop, "tutorial"), t, sim); }   // the order it misses
                Tutorial.TargetActive = GuidedTarget != null && sim.Vehicles.Contains(GuidedTarget) && GuidedTarget.RunningStop && GuidedTarget.Phase == VehiclePhase.Approaching;
                return;
            }
            // ambulance
            if (GuidedTarget != null && GuidedTarget.Phase == VehiclePhase.Cleared) { Tutorial.TargetActive = false; Tutorial.ObjectiveReached(); return; }   // safely across
            if (!alive && t >= tutorialSpawnAt)
            {
                var a = RoadBehindHead();
                ctl.Apply(Order.Of(OrderKind.Directional, "tutorial", Compass.AxisOf(a)), t, sim);   // the ambulance's road is held, the cross roads drive
                if (sim.HasRoomToSpawn(a, VehicleProfile.Car(6f))) GuidedTarget = sim.Spawn(a, VehicleProfile.FromClass(RI.VehicleClass.Ambulance, 0.5), -1, 0f, -1f);
                tutorialSpawnAt = t + 3.0;
            }
            Tutorial.TargetActive = alive;
            // steady cross traffic so "stop the other vehicles" means something
            if (alive && t >= guidedStopAt)
            {
                var cross = Compass.AxisOf(GuidedTarget.From) == Axis.NorthSouth ? new[] { Approach.East, Approach.West } : new[] { Approach.North, Approach.South };
                var c = cross[UnityEngine.Random.Range(0, 2)];
                if (sim.Vehicles.Count(v => v.From == c && v.Phase == VehiclePhase.Approaching) < 2 && sim.HasRoomToSpawn(c, VehicleProfile.Car(4.5f)))
                { var car = runner.PickCar(new System.Random((int)(t * 10))); sim.Spawn(c, VehicleProfile.Car(car.length), car.model, 0f); }
                guidedStopAt = t + 2.5;
            }
        }
        Approach RoadBehindHead()
        {   // the road whose direction is furthest from where the officer looks
            float yaw = HeadYaw(); Approach best = Approach.South; float worst = -1f;
            foreach (Approach a in Enum.GetValues(typeof(Approach))) { float d = Mathf.Abs(Mathf.DeltaAngle(yaw, Compass.YawOf(Compass.FromDir(a)))); if (d > worst) { worst = d; best = a; } }
            return best;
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
                case TutorialController.Lesson.DistractedGuided: if (on) g.Right = SynthArm.Whistle; break;
                case TutorialController.Lesson.AmbulanceGuided: if (on) g.Right = SynthArm.Up; break;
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
            if (Page == "handcheck" && hcStep < HandCheckPoses.Length)
            {   // hand pose exercise: open, fist, one finger, two fingers (any tracked hand)
                var g = runner.Recognizer; string want = HandCheckPoses[hcStep];
                if (g.HandL.Pose == want || g.HandR.Pose == want) { hcStep++; menu.Refresh(); }
            }
            if ((Page == "calibration" || Page == "tracking" || Page == "rotation" || Page == "handcheck") && Time.frameCount % 6 == 0 && menu)
            {
                // the status grows (warnings): rebuild the panel when its line count changes, otherwise just refresh the text
                int lines = Page == "calibration" && Extras?.Calibrator != null ? Extras.Calibrator.Status(runner.Recognizer.Cal).Split('\n').Length : 0;
                if (lines != shownStatusLines) { shownStatusLines = lines; ShowPage(Page); } else menu.Refresh();
            }
            if (DeskInput.Down(KeyCode.F3)) SkeletonOverlay = !SkeletonOverlay;
            // the day moves on in Endless as the traffic tightens; the shift page previews the hovered shift's light
            if (State == GameState.Playing && Mode == GameMode.Endless) { var dt = TimeOfDay.ForEndless((float)Session.Elapsed / 60f); if (dt != CurrentDay) SetDayTime(dt); }
            if (State == GameState.Menu && menu && menu.gameObject.activeSelf)
            {
                // the last shift pointed at stays lit while on the shift page (no flicker between tiles); any other page is midday
                var id = Page == "difficulty" ? menu.Hover?.Id : null;
                var want = id == "Easy" ? DayTime.Morning : id == "Hard" ? DayTime.Evening : id == "Medium" ? DayTime.Midday : Page == "difficulty" ? CurrentDay : DayTime.Midday;
                if (want != CurrentDay) SetDayTime(want);
            }
            if (mist) mist.Pause(State == GameState.Paused || (weather && weather.Paused));
            if (State == GameState.Playing && Mode == GameMode.Tutorial) TickTutorial();
            if (State == GameState.Playing && Mode == GameMode.Timed)
            {   // one tick per second in the last 10 s (pause holds the count; resume does not repeat a second)
                int sec = Mathf.CeilToInt((float)Session.TimeLeft - 1e-4f);
                if (sec >= 1 && sec <= 10 && sec != lastTickSecond) { lastTickSecond = sec; if (PlaySfx(tickClip, tickVolume)) TicksPlayed++; }
            }
            if (weather) weather.Duck = State == GameState.Results ? resultAmbienceLevel : 1f;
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
            HeadPose(out var headP, out var headR);
            if (Timer) { if (Mode == GameMode.Timed && State == GameState.Playing) Timer.Show(Session.TimeLeft, headP, headR, Time.unscaledDeltaTime); else Timer.Hide(); }
            UpdateGuide(headP, headR);
            if (runner.spectatorCamera && runner.rigCamera) runner.spectatorCamera.backgroundColor = runner.rigCamera.backgroundColor; // the weather's sky in both views
            if (dim && dim.activeSelf) { HeadPose(out var dp, out _); dim.transform.position = dp; dimMat.color = new Color(0.02f, 0f, 0f, 0.82f * WastedFade + 0.1f); }
            // floating countdown above the training ambulance (same clock as the HUD)
            var mdl = incidents ? incidents.Model : null;
            if (trainingBadge && Mode == GameMode.Training && !InactionExercise && Exercise == RI.Exercise.Emergency && mdl != null && mdl.Outcome == RI.Result.Running && mdl.Wait.Seconds > 0 && incidents.A)
                trainingBadge.Show(incidents.A.transform.position + Vector3.up * ((float)mdl.A.Spec.Height + 2.4f), mdl.Wait.Seconds, RI.BlockedClock.Limit, runner.spectatorCamera && runner.spectatorCamera.enabled ? runner.spectatorCamera : runner.rigCamera);
            else if (trainingBadge) trainingBadge.Hide();
            if (spec)
            {
                HeadPose(out var hp, out var hr); spec.eyePos = hp; spec.eyeRot = hr;
                var cam = spec.GetComponent<Camera>();
                bool eyes = spec.current == SpectatorView.View.Eyes;
                int mask = cam.cullingMask; mask |= 1 << (eyes ? LayerFP : LayerTP); mask &= ~(1 << (eyes ? LayerTP : LayerFP)); cam.cullingMask = mask;
            }
        }

        // Tutorial guidance arrows: only in the guided tutorial lessons, never in Endless, Timer or Incident Training.
        void UpdateGuide(Vector3 headPos, Quaternion headRot)
        {
            if (!Guide) return;
            var v = GuidedTarget;
            bool on = Mode == GameMode.Tutorial && State == GameState.Playing && Tutorial.Guided && !Tutorial.Complete && Tutorial.TargetActive && v != null && runner.Sim.Vehicles.Contains(v);
            if (!on) { Guide.Hide(); return; }
            var sim = runner.Sim;
            Guide.Show(v.Id, () => sim.Vehicles.Contains(v) ? sim.CenterPosition(v) : (Vector3?)null, () => v.Emergency ? 2.8f : 1.6f,
                icons ? icons.Get(v.Emergency ? "a_ambulance" : "i_whistle") : null, () => Loc.T(Tutorial.HintKey));
            Guide.Tick(headPos, headRot, Time.unscaledDeltaTime);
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
            if (DeskInput.Down(KeyCode.J) && !Live && State == GameState.Playing && runner.Scheduler != null) runner.Scheduler.RequestEmergency(); // jury: ambulance now
            if (DeskInput.Down(KeyCode.Y) && !Live) SetWeather((RI.Weather)(((int)CurrentWeather + 1) % 5));                         // next weather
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
            var pageTitle = menu.Label(() => Loc.T("title"), 0.085f, 1f, 0.01f); pageTitle.fontStyle = FontStyle.Bold;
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
                    menu.RowSized(0.075f, ("rotation", () => Loc.T("menu_rotation"), () => ShowPage("rotation")), ("handcheck", () => Loc.T("menu_handcheck"), () => { hcStep = 0; ShowPage("handcheck"); }));
                    menu.Row(("back", () => Loc.T("menu_back"), () => ShowPage("main")));
                    break;
                case "rotation":
                    menu.Label(() => Loc.T("menu_rotation"), 0.04f, 0.7f, 0.01f);
                    menu.Label(RotationText, 0.024f, 0.9f, 0.02f, true);
                    menu.Row(("back", () => Loc.T("menu_back"), () => ShowPage("tracking")));
                    break;
                case "handcheck":
                    menu.Label(() => Loc.T("menu_handcheck"), 0.04f, 0.7f, 0.01f);
                    menu.Label(() => hcStep < HandCheckPoses.Length ? $"{hcStep + 1}/4 · {Loc.T("hc_" + HandCheckPoses[hcStep])}" : Loc.T("hc_done"), 0.04f, 1f, 0.02f);
                    menu.Label(FingerTable, 0.022f, 0.9f, 0.02f, true);
                    menu.RowSized(0.075f, ("hcrestart", () => Loc.T("cal_restart"), () => { hcStep = 0; menu.Refresh(); }), ("back", () => Loc.T("menu_back"), () => ShowPage("tracking")));
                    break;
                case "main":
                    menu.TileRow(0.21f,
                        ("tutorial", Ic("m_tutorial"), () => Loc.T("menu_tutorial"), () => StartMode(GameMode.Tutorial, Difficulty.Easy)),
                        ("training", Ic("m_training"), () => Loc.T("tile_training"), () => ShowPage("training")),
                        ("endless", Ic("m_endless"), () => Loc.T("tile_endless"), () => StartMode(GameMode.Endless, Difficulty.Easy)),
                        ("timer", Ic("m_timer"), () => Loc.T("tile_timer"), () => ShowPage("difficulty")),
                        ("demo", Ic("m_demo"), () => Loc.T("tile_demo"), () => StartMode(GameMode.SponsorDemo, Difficulty.Easy)));
                    menu.Space(0.015f);
                    WeatherRow();
                    LanguageRow();
                    menu.Space(0.015f);
                    menu.TileRow(0.11f, ("tracking", Ic("a_tracking"), () => Loc.T("tile_tracking"), () => ShowPage("tracking")), ("recalibrate", Ic("a_recalibrate"), () => Loc.T("tile_recalibrate"), Recalibrate),
                                         ("recenter", Ic("a_recenter"), () => Loc.T("tile_recenter"), () => { AnchorMenu(HeadYaw()); ShowPage(Page); }));
                    break;
                case "training":
                    menu.Label(() => Loc.T("training_title"), 0.034f, 0.7f, 0.02f);
                    menu.TileRow(0.24f,
                        ("inc_Distracted", Ic("i_distracted"), () => Wrap(Loc.T("inc_distracted"), 14), () => StartTraining(RI.Exercise.Distracted)),
                        ("inc_EarlyRelease", Ic("i_early"), () => Wrap(Loc.T("inc_early"), 14), () => StartTraining(RI.Exercise.EarlyRelease)),
                        ("inc_Emergency", Ic("i_emergency"), () => Wrap(Loc.T("inc_emergency"), 14), () => StartTraining(RI.Exercise.Emergency)),
                        ("inc_Inaction", Ic("i_inaction"), () => Wrap(Loc.T("inc_inaction"), 14), StartInactionDrill));
                    menu.Space(0.015f);
                    WeatherRow();
                    menu.TileRow(0.075f, ("back", Ic("a_back"), null, () => ShowPage("main")));
                    break;
                case "difficulty":
                    menu.Label(() => Loc.T("menu_choose_difficulty"), 0.034f, 0.7f, 0.02f);
                    menu.TileRow(0.30f, new[] { Difficulty.Easy, Difficulty.Medium, Difficulty.Hard }.Select(d =>
                    {
                        var day = TimeOfDay.For(d); string k = d.ToString().ToLower();
                        return (d.ToString(), Ic(TimeOfDay.Icon(day)), (Func<string>)(() => $"{Loc.T(TimeOfDay.NameKey(day))}\n<size=44><color=#9aa6b0>{Loc.T("diff_" + k + "_desc")}</color></size>"), (Action)(() => StartMode(GameMode.Timed, d)));
                    }).ToArray());
                    menu.TileRow(0.075f, ("back", Ic("a_back"), null, () => ShowPage("main")));
                    break;
                case "pause":
                    menu.Label(() => Loc.T("menu_pause"), 0.045f, 0.8f, 0.02f);
                    menu.TileRow(0.17f, ("resume", Ic("a_play"), () => Loc.T("menu_resume"), Resume), ("restart", Ic("a_restart"), () => Loc.T("menu_restart"), Restart), ("menu", Ic("a_home"), () => Loc.T("tile_menu"), ReturnToMenu));
                    if (Mode == GameMode.Endless || Mode == GameMode.Timed)
                        menu.TileRow(0.095f, ("recalibrate", Ic("a_recalibrate"), () => Loc.T("tile_recalibrate"), Recalibrate), ("ambulance", Ic("a_ambulance"), () => Loc.T("tile_ambulance"), () => { runner.Scheduler?.RequestEmergency(); Resume(); }));
                    else menu.TileRow(0.095f, ("recalibrate", Ic("a_recalibrate"), () => Loc.T("tile_recalibrate"), Recalibrate));
                    WeatherRow();
                    LanguageRow();
                    break;
                case "results" when Session.EndKey == "end_inaction":
                {   // cinematic defeat (original style): dark red WASTED, what happened, how to prevent it, run statistics
                    var s = Session;
                    var title = menu.Label(() => Loc.T("wasted"), 0.12f, 1f, 0.01f); title.color = new Color(0.62f, 0.05f, 0.04f); title.fontStyle = FontStyle.Bold;
                    menu.Label(() => Loc.T("wasted_sub"), 0.032f, 0.9f, 0.02f);
                    menu.Label(() => Loc.T("inaction_reason"), 0.026f, 0.8f, 0.0f);
                    menu.Label(() => Wrap(Loc.T("inaction_advice"), 60), 0.026f, 0.95f, 0.02f);
                    menu.Label(() => Loc.T("res_cleared", s.Cleared) + "   ·   " + Loc.T("res_score", s.Score) + "   ·   " + Loc.T("res_survival", s.Elapsed) + "   ·   " + Loc.T("res_difficulty", Loc.T(Mode == GameMode.Training ? "mode_training" : "menu_" + Diff.ToString().ToLower())), 0.024f, 0.7f, 0.02f);
                    menu.TileRow(0.15f, ("retry", Ic("a_restart"), () => Loc.T("menu_retry"), Restart), ("menu", Ic("a_home"), () => Loc.T("tile_menu"), ReturnToMenu), ("practice", Ic("a_practice"), () => Loc.T("tile_practice"), StartInactionDrill));
                    break;
                }
                case "results":
                {
                    var s = Session;
                    if (s.EndKey == "inc_inaction_clear")
                    {
                        menu.Label(() => Loc.T("inc_inaction_clear_title"), 0.05f, 1f, 0.01f);
                        menu.Label(() => Wrap(Loc.T("inc_inaction_clear_advice"), 56), 0.028f, 0.95f, 0.02f);
                        menu.TileRow(0.15f, ("retry", Ic("a_restart"), () => Loc.T("menu_retry"), Restart), ("menu", Ic("a_home"), () => Loc.T("tile_menu"), ReturnToMenu));
                        break;
                    }
                    bool debrief = s.EndCause != RI.Result.Running;
                    menu.Label(() => Loc.T(s.Won ? "res_victory" : "res_gameover"), 0.05f, 1f, 0.0f);
                    // the expansion's debrief: what happened, what the player did wrong and how to prevent it (EN / FR / NL)
                    if (debrief) menu.Label(() => RI.Debrief.Title(s.EndCause, Loc.Kit), 0.045f, 1f, 0.01f);
                    if (Mode != GameMode.Training && Loc.Has(s.EndKey)) menu.Label(() => Loc.T(s.EndKey, s.EndKey.StartsWith("end_collision") || s.EndKey == "end_distracted" || s.EndKey == "end_early_release" ? s.EndDetail : Loc.Road(s.EndDetail, false)), 0.032f, 0.75f, 0.01f);
                    if (debrief) menu.Label(() => Wrap(RI.Debrief.Advice(s.EndCause, Loc.Kit), 56), 0.028f, 0.95f, 0.02f);
                    menu.Label(() => Loc.T("res_elapsed", s.Elapsed) + (s.EndVehicles != "" ? "   ·   " + Loc.T("res_vehicles", s.EndVehicles) : "") + "   ·   " + Loc.T("res_weather", RI.Debrief.WeatherName(CurrentWeather, Loc.Kit)), 0.026f, 0.7f, 0.02f);
                    if (s.Scored) { menu.Label(() => Loc.T("res_score", s.Score), 0.06f, 1f, 0.0f); menu.Label(() => Loc.T("res_stats", s.Cleared, s.Trucks, s.Elapsed), 0.028f, 0.7f, 0.02f); }
                    menu.TileRow(0.15f, ("retry", Ic("a_restart"), () => Loc.T("menu_retry"), Restart), ("menu", Ic("a_home"), () => Loc.T("tile_menu"), ReturnToMenu));
                    break;
                }
            }
            if (Live && runner.Recognizer != null && !runner.Recognizer.LeftJointsValid && !runner.Recognizer.RightJointsValid && page != "calibration" && page != "tracking")
                menu.Label(() => Loc.T("tracking_lost"), 0.03f, 1f);
            menu.Finish();
        }

        void WeatherRow()
        {
            var all = new[] { RI.Weather.Sunny, RI.Weather.Cloudy, RI.Weather.Fog, RI.Weather.Rain, RI.Weather.Snow };
            menu.TileRow(0.11f, all.Select(w => ("w_" + w, Ic("w_" + w.ToString().ToLower()), (Func<string>)null, (Action)(() => { SetWeather(w); ShowPage(Page); }))).ToArray());
            foreach (var b in menu.Buttons.Skip(menu.Buttons.Count - 5)) b.Selected = b.Id == "w_" + CurrentWeather;
        }

        void LanguageRow()
        {
            menu.TileRow(0.11f,
                ("en", Ic("flag_en"), (Func<string>)null, () => Loc.Current = Loc.Lang.EN),
                ("fr", Ic("flag_fr"), null, () => Loc.Current = Loc.Lang.FR),
                ("nl", Ic("flag_nl"), null, () => Loc.Current = Loc.Lang.NL));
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
                hud.Icons(0.055f, () => sMode, Ic(ModeIcon()), () => icons ? icons.Get(Mode == GameMode.Timed || Mode == GameMode.Endless ? TimeOfDay.Icon(CurrentDay) : null) : null, () => icons ? icons.Get("w_" + CurrentWeather.ToString().ToLower()) : null);
                hudScore = hud.Label(() => sScore, 0.06f, 1f, 0.0f);
                sOrder = ""; hudOrder = hud.Label(() => sOrder, 0.032f, 1f, 0.01f + 0.032f * 1.3f); // room for the general-stop status line
                sWarn = ""; hudWarn = hud.Label(() => sWarn, 0.034f, 1f, 0.034f * 1.3f); // two-line warnings (inaction) fit
                if (Mode == GameMode.Training) sTut = "\n";
                hudTut = hud.Label(() => sTut, 0.03f, 0.9f, 0.01f);
                hud.RowSized(0.065f, ("pause", () => Loc.T("menu_pause_btn") + "  ‖", Pause));
                hud.Finish(); hudBuilt = true;
            }
            // HUD floats low and to the left of the body's forward direction, facing the officer.
            HeadPose(out var hp, out _); float yaw = runner.Recognizer.BodyYaw - 30f;
            Vector3 pos = new Vector3(hp.x, 0, hp.z) + Quaternion.Euler(0, yaw, 0) * Vector3.forward * 1.7f + Vector3.up * (hp.y - 0.25f);
            hud.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(pos - hp));
            var s = Session;
            sMode = Loc.T(Live ? "input_live" : "input_rehearsal");
            sScore = Mode == GameMode.Timed ? $"{s.Score}   <size=56><color=#FFC61E>{TimerDisplay.Format(s.TimeLeft)}</color></size>"
                          : Mode == GameMode.Endless ? $"{s.Score}   <size=56><color=#FFC61E>{(int)s.Elapsed / 60}:{(int)s.Elapsed % 60:00}</color></size>"
                          : Mode == GameMode.Training ? $"<size=44>{Loc.T(ExerciseKey())}</size>"
                          : $"<size=48>{s.Cleared} {Loc.T("hud_cleared")}</size>";
            sOrder = OrderText();
            string w = CurrentWarning();
            sWarn = w != "" ? "!  " + w : TrackingWarning();
            float sev = WarningSeverity();
            hudWarn.color = Color.Lerp(new Color(1f, 0.85f, 0.3f), new Color(1f, 0.25f, 0.2f), sev) * (0.6f + 0.4f * Mathf.Abs(Mathf.Sin(Time.time * (6f + 8f * sev))));
            sTut = Mode == GameMode.Tutorial ? TutorialText() : Mode == GameMode.Training ? Wrap(Loc.T(ExerciseKey().Replace("inc_", "inc_hint_")), 44) : "";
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
            sb.AppendLine(FingerTable());
            sb.AppendLine($"Torso: {g.BodyYaw:0}° {g.TorsoSrc}  axis {g.BodyAxis}  head {g.HeadYawFromTorso:+0;-0}° from torso  {(g.TorsoConfident ? "confident" : "head turned far")}");
            int conf = (g.HeadValid ? 20 : 0) + (g.LeftTrackerValid ? 20 : 0) + (g.RightTrackerValid ? 20 : 0) + (g.LeftJointsValid ? 20 : 0) + (g.RightJointsValid ? 20 : 0);
            sb.AppendLine($"Tracking confidence: {conf}%    calibrated: {(g.Cal.calibrated ? "yes" : "no")}  eye {g.Cal.eyeHeight:0.00} m  arm {g.Cal.armReach:0.00} m");
            sb.AppendLine($"Frame rate: {fps:0} fps ({1000f / Mathf.Max(1f, fps):0.0} ms)    tracking events: {runner.EventCount}");
            for (int i = Mathf.Max(0, runner.RecentEvents.Count - 3); i < runner.RecentEvents.Count; i++) sb.AppendLine("  " + runner.RecentEvents[i]);
            return sb.ToString().TrimEnd();
        }

        string ModeIcon() => Mode switch { GameMode.Tutorial => "m_tutorial", GameMode.Endless => "m_endless", GameMode.Timed => "m_timer", GameMode.SponsorDemo => "m_demo", GameMode.Training => "m_training", _ => "m_demo" };
        public string ModeKey() => Mode switch { GameMode.Tutorial => "mode_tutorial", GameMode.Endless => "mode_endless", GameMode.Timed => "mode_timed", GameMode.SponsorDemo => "mode_demo", GameMode.Training => "mode_training", _ => "mode_menu" };
        public string OrderText()
        {
            var p = runner.Control.Policy;
            if (p.Mode == PolicyMode.GeneralStop) return Loc.T("order_general_line") + "\n<size=40>" + runner.GeneralStopStatus() + "</size>";
            return (p.Mode == PolicyMode.Directional ? Loc.T(p.StopAxis == Axis.NorthSouth ? "order_ns_stop" : "order_ew_stop") : Loc.T("order_normal"));
        }

        // Rotation diagnostics: torso vs head, wrist-baseline heading, and each tracked wrist on its own body side.
        public string RotationText()
        {
            var g = runner.Recognizer; var f = runner.LastFrame; var sb = new System.Text.StringBuilder();
            if (f == null || !f.Head.Valid) return "no head tracking";
            float head = Compass.YawOf(GestureRecognizer.Flat(f.Head.Rotation * Vector3.forward));
            sb.AppendLine($"Torso {Mathf.Repeat(g.BodyYaw, 360):000}°   head {Mathf.Repeat(head, 360):000}° ({g.HeadYawFromTorso:+0;-0}° from torso)   source {g.TorsoSrc}");
            sb.AppendLine($"Wrist baseline {(float.IsNaN(g.RawBaselineYaw) ? "--" : Mathf.Repeat(g.RawBaselineYaw, 360).ToString("000") + "°")}   traffic axis {g.BodyAxis}   avatar {(firstPerson ? Mathf.Repeat(firstPerson.VisualYaw, 360).ToString("000") + "°" : "-")}");
            string Side(bool left)
            {
                var t = left ? f.LeftTracker : f.RightTracker; if (!t.Valid) return $"{(left ? "L" : "R")} tracker: lost (held, no role swap)";
                float lat = Vector3.Dot(g.TrackerWrist(f, left) - g.Neck(f), g.BodyRight);
                bool ok = left ? lat < 0.05f : lat > -0.05f;
                return $"{(left ? "L" : "R")} wrist {(lat < 0 ? "left" : "right")} of the body {lat:+0.00;-0.00} m  {(ok ? "OK" : "CROSSED (identity kept)")}";
            }
            sb.AppendLine(Side(true)); sb.AppendLine(Side(false));
            if (Live && Extras != null) sb.AppendLine($"Tracker roles fixed at calibration: L = {Extras.Status.LeftTrackerName}   R = {Extras.Status.RightTrackerName}");
            sb.AppendLine("Turn 45 / 90 / 180 / 270 / 360°: both wrists stay OK; look sideways: torso unchanged.");
            return sb.ToString().TrimEnd();
        }

        // Per-finger live table (tracking test and hand check): state, extension, confidence, pose, joints, tracker and data age.
        public string FingerTable()
        {
            var g = runner.Recognizer; var f = runner.LastFrame; var sb = new System.Text.StringBuilder();
            string[] names = { "T", "I", "M", "R", "L" };
            foreach (bool left in new[] { true, false })
            {
                var h = left ? g.HandL : g.HandR; var j = f != null ? (left ? f.LeftJoints : f.RightJoints) : default; var t = f != null ? (left ? f.LeftTracker : f.RightTracker) : default;
                sb.Append(left ? "LEFT  " : "RIGHT ");
                for (int i = 0; i < 5; i++) sb.Append($"{names[i]} {HandPoseClassifier.Short(h.State[i])} {h.Extension[i] * 100:0}%  ");
                sb.AppendLine();
                sb.AppendLine($"      pose {h.Pose} ({h.PoseConfidence * 100:0}%)  joints {h.ValidJoints}/26 {(h.UsingAngles ? "angles" : "distances")}  data age {(j.P != null || j.Valid ? (j.Age * 1000).ToString("0") + " ms" : "--")}  tracker {(t.Valid ? t.Position.ToString("F2") : "lost")}");
            }
            return sb.ToString().TrimEnd();
        }
        public string WarningText()
        {
            var s = Session; if (s.WarningKey == "") return "";
            var parts = s.WarningArg.Split('|');
            string P(int i) => parts.Length > i ? parts[i] : "";
            return s.WarningKey switch
            {
                "warn_gridlock" => Loc.T("warn_gridlock", Loc.Road(P(0)), P(1)),
                "warn_emergency" => Loc.T("warn_emergency", Loc.Road(P(0))),
                "warn_emergency_blocked" => Loc.T("warn_emergency_blocked", Loc.Road(P(0)), P(1), P(2)),
                "warn_inaction" => Loc.T("warn_inaction", P(0)),
                _ => Loc.T("warn_queue", Loc.Road(P(0)))
            };
        }

        public string ExerciseKey() => InactionExercise ? "inc_inaction" : Exercise == RI.Exercise.Distracted ? "inc_distracted" : Exercise == RI.Exercise.EarlyRelease ? "inc_early" : "inc_emergency";

        // ---------------- officer inaction: controlled arcade sequence, then the WASTED screen ----------------
        System.Collections.IEnumerator InactionSequence()
        {
            WastedShown = false; WastedFade = 0f;
            runner.StartCharge(Session.InactionLeaderId ?? Session.EndDetail);   // the car moves; the camera never does
            float t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 1.1f) yield return null;
            var hit = Resources.Load<AudioClip>("RoadIncidents/Impact"); if (hit && sfx) sfx.PlayOneShot(hit, 1f);
            ShowDim(true); t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 0.6f) { WastedFade = (Time.realtimeSinceStartup - t0) / 0.6f * 0.5f; yield return null; }
            if (wastedClip && sfx) sfx.PlayOneShot(wastedClip, 0.9f);
            WastedShown = true; AnchorMenu(HeadYaw()); ShowPage("results");
            t0 = Time.realtimeSinceStartup;
            while (Time.realtimeSinceStartup - t0 < 1.5f) { WastedFade = 0.5f + 0.5f * (Time.realtimeSinceStartup - t0) / 1.5f; yield return null; }
            WastedFade = 1f; wastedRoutine = null;
        }

        void ShowDim(bool on)
        {
            if (on && !dim)
            {
                dim = GameObject.CreatePrimitive(PrimitiveType.Sphere); dim.name = "Defeat dim"; Destroy(dim.GetComponent<Collider>());
                dim.transform.localScale = Vector3.one * 6f; // radius 3 m: the menu (1.5 m) stays in front, the world behind darkens
                dimMat = new Material(Shader.Find("Sprites/Default")); dimMat.renderQueue = 2950; dim.GetComponent<Renderer>().sharedMaterial = dimMat;
                dim.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                dim.layer = 8; // first-person layer: the headset (and the jury's eyes view) sees it, the jury's other views do not
            }
            if (dim) dim.SetActive(on);
        }

        void ClearWasted()
        {
            if (wastedRoutine != null) { StopCoroutine(wastedRoutine); wastedRoutine = null; }
            if (runner) runner.StopCharge(); ShowDim(false); WastedShown = false; WastedFade = 0f;
            ResetRunAudio();   // every new run, restart and return to menu
        }

        // The one warning shown in the headset HUD and on the jury screen: emergency clock > session warnings > distracted approach.
        public string CurrentWarning()
        {
            if (Mode == GameMode.Training && InactionExercise && State == GameState.Playing)
            {
                if (ReadyLeft > 0f) return Loc.T("inc_ready", Mathf.CeilToInt(ReadyLeft));
                return Session.InactionRunning ? Loc.T("warn_inaction", (Session.Rules.inactionSeconds - Session.InactionSeconds).ToString("0.0")) : "";
            }
            if (Mode == GameMode.Training && incidents && incidents.Model != null && incidents.Model.Outcome == RI.Result.Running)
            {
                var m = incidents.Model;
                if (ReadyLeft > 0f) return Loc.T("inc_ready", Mathf.CeilToInt(ReadyLeft));
                if (Exercise == RI.Exercise.Emergency)
                    return m.Wait.Seconds > 0 ? Loc.T("warn_emergency_blocked", Loc.Road(Compass.FromKit(m.A.Path.From).ToString()), m.Wait.Seconds.ToString("0.00"), (RI.BlockedClock.Limit - m.Wait.Seconds).ToString("0.00"))
                                              : Loc.T("warn_emergency", Loc.Road(Compass.FromKit(m.A.Path.From).ToString()));
                if (Exercise == RI.Exercise.Distracted && !m.Warned) return Loc.T("warn_distracted", Loc.Road(Compass.FromKit(m.A.Path.From).ToString()));
                return "";
            }
            if (Session.WarningKey != "") return WarningText();
            if (State == GameState.Playing && runner.Pipeline != null)
                foreach (var v in runner.Sim.Vehicles) if (v.RunningStop && v.Phase == VehiclePhase.Approaching) return Loc.T("warn_distracted", Loc.Road(v.From.ToString()));
            return "";
        }
        public float WarningSeverity()
        {
            if (Mode == GameMode.Training && InactionExercise) return (float)(Session.InactionSeconds / Session.Rules.inactionSeconds);
            if (Mode == GameMode.Training && incidents && incidents.Model != null) return (float)(incidents.Model.Wait.Seconds / RI.BlockedClock.Limit);
            return Session.WarningSeverity;
        }
        public string TutorialText()
        {
            if (Tutorial.Complete) return Loc.T("tut_done");
            string dots = ""; for (int i = 0; i < Tutorial.RepsNeededNow; i++) dots += i < Tutorial.Reps ? "● " : "○ ";
            return $"{Loc.T("tut_lesson", Tutorial.LessonNumber)}   {dots.Trim()}  {Loc.T("tut_reps", Tutorial.Reps, Tutorial.RepsNeededNow)}\n{Wrap(Loc.T(Tutorial.HintKey), 44)}";
        }

        // ---------------- spectator overlay (jury screen) ----------------
        GUIStyle sBig, sMid, sSmall; Texture2D white, vignette;
        static Texture2D Vignette()
        {
            var t = new Texture2D(64, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++) { float d = new Vector2(x / 63f - 0.5f, y / 63f - 0.5f).magnitude / 0.707f; t.SetPixel(x, y, new Color(0, 0, 0, Mathf.SmoothStep(0.15f, 1f, d) * 0.95f)); }
            t.Apply(); return t;
        }
        void OnGUI()
        {
            if (runner.spectatorCamera == null || !runner.spectatorCamera.enabled) return;
            if (white == null) { white = new Texture2D(1, 1); white.SetPixel(0, 0, Color.white); white.Apply(); }
            float k = Mathf.Clamp(Screen.height / 1080f, 0.6f, 2f);
            GUIStyle S(int size, FontStyle fs) => new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(size * k), fontStyle = fs, alignment = TextAnchor.MiddleCenter, richText = true, normal = { textColor = Color.white } };
            sBig = S(34, FontStyle.Bold); sMid = S(18, FontStyle.Bold); sSmall = S(14, FontStyle.Normal);
            void Fill(Rect r, Color c) { var o = GUI.color; GUI.color = c; GUI.DrawTexture(r, white); GUI.color = o; }
            float W = Screen.width, m = 16 * k;
            if (WastedFade > 0f)
            {   // jury screen: darkened view, vignette, dark-red title
                Fill(new Rect(0, 0, W, Screen.height), new Color(0.02f, 0f, 0f, 0.55f * WastedFade));
                if (vignette == null) vignette = Vignette();
                var oc = GUI.color; GUI.color = new Color(1, 1, 1, WastedFade); GUI.DrawTexture(new Rect(0, 0, W, Screen.height), vignette); GUI.color = oc;
                if (WastedShown)
                {
                    var big = S(120, FontStyle.Bold); big.normal.textColor = new Color(0.62f, 0.05f, 0.04f, WastedFade);
                    GUI.Label(new Rect(0, Screen.height * 0.08f, W, 150 * k), Loc.T("wasted"), big);
                    var sub = S(22, FontStyle.Italic); sub.normal.textColor = new Color(0.85f, 0.8f, 0.78f, WastedFade);
                    GUI.Label(new Rect(0, Screen.height * 0.08f + 140 * k, W, 70 * k), Loc.T("wasted_sub"), sub);
                }
                return;
            }
            if (State == GameState.Playing || State == GameState.Paused || State == GameState.Results)
            {
                var r = new Rect(W * 0.5f - 230 * k, m + 92 * k, 460 * k, 64 * k); Fill(r, new Color(0.04f, 0.04f, 0.05f, 0.85f));
                var s = Session;
                string main = Mode == GameMode.Timed ? $"{s.Score}    {TimerDisplay.Format(s.TimeLeft)}" : Mode == GameMode.Endless ? $"{s.Score}    {s.Elapsed:0} s" : Mode == GameMode.Training ? Loc.T(ExerciseKey()) : $"{s.Cleared}";
                GUI.Label(new Rect(r.x, r.y + 2 * k, r.width, 40 * k), main, sBig);
                GUI.Label(new Rect(r.x, r.y + 40 * k, r.width, 20 * k), $"<color=#9a9a9a>{Loc.T(ModeKey())}{(Mode == GameMode.Timed ? " · " + Loc.T("menu_" + Diff.ToString().ToLower()) : "")}  ·  {Loc.T("hud_score")} / {(Mode == GameMode.Timed ? Loc.T("hud_time") : Loc.T("hud_cleared"))}</color>", sSmall);
                string warn = State == GameState.Playing ? CurrentWarning() : "";
                if (warn != "")
                {
                    float sev = WarningSeverity(), a = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * (6f + 8f * sev)));
                    var wr = new Rect(W * 0.5f - 320 * k, r.yMax + 8 * k, 640 * k, (sev > 0 ? 54 : 40) * k);
                    Fill(wr, Color.Lerp(new Color(1f, 0.80f, 0.20f), new Color(0.95f, 0.15f, 0.12f), sev) * new Color(a, a, a, 1f));
                    GUI.Label(wr, $"<color=#000000>!  {warn}</color>", sev > 0 ? sBig : sMid);
                }
                if (Mode == GameMode.Training && State == GameState.Playing)
                {
                    var tr = new Rect(W * 0.5f - 360 * k, Screen.height - m - 80 * k, 720 * k, 60 * k); Fill(tr, new Color(0.04f, 0.04f, 0.05f, 0.85f));
                    GUI.Label(tr, $"<size={Mathf.RoundToInt(16 * k)}>{Loc.T(ExerciseKey().Replace("inc_", "inc_hint_"))}</size>", sMid);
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
