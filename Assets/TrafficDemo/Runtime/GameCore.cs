using System;
using System.Collections.Generic;
using UnityEngine;
using RI = RoadIncidents;

namespace TrafficDemo
{
    public enum GameMode { None, Tutorial, Endless, Timed, SponsorDemo, Training }
    public enum Difficulty { Easy, Medium, Hard }
    public enum GameState { Boot, Calibration, Menu, Playing, Paused, Results }

    [Serializable]
    public class DifficultyPreset
    {
        public float spawnMin, spawnMax, truckShare, distractedShare, impatientShare;
        public DifficultyPreset(float min, float max, float trucks, float distracted, float impatient = 0f) { spawnMin = min; spawnMax = max; truckShare = trucks; distractedShare = distracted; impatientShare = impatient; }
    }

    // Editable game rules (stored in the GameConfig asset). Interval = seconds between two spawns at the junction.
    [Serializable]
    public class GameRules
    {
        public float timedSeconds = 180f;
        public float gridlockSeconds = 15f, gridlockWarnSeconds = 8f;
        public float queueWarnTail = 25f;           // warn when a queue's last car is this close to its spawn point
        public int carPoints = 100, truckPoints = 150;
        public DifficultyPreset easy = new DifficultyPreset(5.0f, 7.0f, 0.05f, 0.00f);
        public DifficultyPreset medium = new DifficultyPreset(3.5f, 5.0f, 0.15f, 0.08f);
        public DifficultyPreset hard = new DifficultyPreset(2.5f, 3.5f, 0.25f, 0.20f, 0.30f);
        public float endlessImpatient = 0.30f;      // Endless: impatient drivers once the evening rush starts
        // Endless: starts at Easy pacing and tightens every minute until the player loses.
        public float endlessIntervalPerMinute = 0.85f, endlessMinInterval = 1.2f;
        public float endlessTrucksPerMinute = 0.05f, endlessMaxTrucks = 0.40f;
        public float endlessDistractedPerMinute = 0.04f, endlessMaxDistracted = 0.25f;
        // Expansion: seconds between scheduled emergency vehicles (0 = none) and the share of turning trips.
        public float emergencyEasy = 95f, emergencyMedium = 70f, emergencyHard = 45f, endlessEmergencyStart = 90f, endlessEmergencyMin = 40f;
        public float turnShare = 0.45f;
        public float inactionSeconds = 5f, inactionWarnSeconds = 3f, inactionRelevantRange = 40f; // officer inaction (arcade failure)
        public int emergencyPoints = 250;
        public float EmergencyEvery(Difficulty d) => d == Difficulty.Easy ? emergencyEasy : d == Difficulty.Medium ? emergencyMedium : emergencyHard;

        public DifficultyPreset For(Difficulty d) => d == Difficulty.Easy ? easy : d == Difficulty.Medium ? medium : hard;
    }

    // One spawn scheduler for the whole junction: interval, truck share and distraction from the difficulty (or the endless ramp).
    public sealed class SpawnScheduler
    {
        readonly System.Random rng; readonly GameRules rules; readonly DifficultyPreset preset; readonly bool endless;
        double next = 1.0, startedAt = -1; int lastApproach = -1;
        double nextEmergency = double.MaxValue; bool emergencyRequested; readonly float emergencyEvery;
        // Distraction: exactly one distracted driver in every group of ten ordinary spawns, at a random slot of the group, and only as
        // the leading vehicle of an empty approach (never behind another car). Ambulances and scripted vehicles are not counted.
        public int OrdinarySpawned { get; private set; }
        public int DistractedSpawned { get; private set; }
        public bool DistractionEnabled => DistractedShare > 0f;   // Easy and the start of Endless stay fully compliant
        int groupSlot = -1;
        public float Interval { get; private set; }
        public float EmergencyEvery => emergencyEvery;
        public void RequestEmergency() => emergencyRequested = true; // jury: an ambulance on demand
        public float TruckShare { get; private set; }
        public float DistractedShare { get; private set; }
        public float ImpatientShare { get; private set; }
        public int ImpatientSpawned { get; private set; }
        readonly System.Random impatientRng; // separate stream: the seeded traffic of every mode stays as it was

        public SpawnScheduler(int seed, GameRules r, GameMode mode, Difficulty d)
        {
            rng = new System.Random(seed); impatientRng = new System.Random(seed * 31 + 7); rules = r; endless = mode == GameMode.Endless; preset = endless ? r.easy : r.For(d);
            Interval = (preset.spawnMin + preset.spawnMax) * 0.5f; TruckShare = preset.truckShare; DistractedShare = preset.distractedShare;
            emergencyEvery = endless ? r.endlessEmergencyStart : r.EmergencyEvery(d);
        }

        // Class mix for ordinary trips: Golf hatchbacks, sedans, Land Cruiser SUVs, vans (trucks by TruckShare).
        RI.VehicleClass PickClass(bool truck)
        {
            if (truck) return RI.VehicleClass.BoxTruck;
            double r = rng.NextDouble();
            return r < 0.35 ? RI.VehicleClass.Hatchback : r < 0.60 ? RI.VehicleClass.Sedan : r < 0.82 ? RI.VehicleClass.SUV : RI.VehicleClass.Van;
        }
        public static int ModelFor(RI.VehicleClass k) => k == RI.VehicleClass.Hatchback ? 0 : k == RI.VehicleClass.Van ? 1 : k == RI.VehicleClass.SUV ? 2 : -1; // -1: generated body

        // pickCar(rng) -> (model index, length). Returns the spawned vehicle or null.
        public Vehicle Tick(TrafficSim sim, double t, Func<System.Random, (int model, float length)> pickCar)
        {
            if (startedAt < 0) { startedAt = t; next = t + 1.0; nextEmergency = emergencyEvery > 0 ? t + emergencyEvery * 0.5 : double.MaxValue; }
            float minutes = (float)(t - startedAt) / 60f;
            float k = endless ? Mathf.Pow(rules.endlessIntervalPerMinute, minutes) : 1f;
            float lo = Mathf.Max(endless ? rules.endlessMinInterval : 0.1f, preset.spawnMin * k), hi = Mathf.Max(lo, preset.spawnMax * k);
            Interval = (lo + hi) * 0.5f;
            TruckShare = endless ? Mathf.Min(rules.endlessMaxTrucks, preset.truckShare + rules.endlessTrucksPerMinute * minutes) : preset.truckShare;
            DistractedShare = endless ? Mathf.Min(rules.endlessMaxDistracted, preset.distractedShare + rules.endlessDistractedPerMinute * minutes) : preset.distractedShare;
            ImpatientShare = endless ? (TimeOfDay.ForEndless(minutes) == DayTime.Evening ? rules.endlessImpatient : 0f) : preset.impatientShare;
            // Emergency encounter: scheduled (seeded) or requested; one ambulance at a time, straight through.
            if ((emergencyRequested || t >= nextEmergency) && !sim.Vehicles.Exists(x => x.Emergency && x.Phase != VehiclePhase.Cleared))
            {
                var amb = VehicleProfile.FromClass(RI.VehicleClass.Ambulance, rng.NextDouble());
                int first = rng.Next(4), ea = -1;
                for (int q = 0; q < 4 && ea < 0; q++) if (sim.HasRoomToSpawn((Approach)((first + q) % 4), amb)) ea = (first + q) % 4;
                if (ea >= 0)
                {
                    float every = endless ? Mathf.Max(rules.endlessEmergencyMin, emergencyEvery * Mathf.Pow(0.9f, minutes)) : emergencyEvery;
                    nextEmergency = every > 0 ? t + every * (0.8 + 0.4 * rng.NextDouble()) : double.MaxValue;
                    emergencyRequested = false;
                    return sim.Spawn((Approach)ea, amb, -1, 0f, -1f, false);
                }
            }
            if (t < next) return null;
            next = t + lo + (hi - lo) * rng.NextDouble();
            int a = rng.Next(4); if (a == lastApproach) a = rng.Next(4);
            if (DistractionEnabled && OrdinarySpawned % 10 == 0 && groupSlot < 0) groupSlot = rng.Next(10);
            bool due = DistractionEnabled && OrdinarySpawned % 10 == groupSlot;
            if (due)
            {
                // the distracted trip must lead its queue: an approach with no approaching vehicle
                int pick = -1;
                for (int q = 0; q < 4 && pick < 0; q++) { int c = (a + q) % 4; if (sim.LeadOf((Approach)c) == null) pick = c; }
                if (pick < 0) { next = t + 0.5; sim.Log("distracted_waiting", null, "no empty approach"); return null; } // retry soon; not counted
                a = pick;
            }
            lastApproach = a;
            bool truck = rng.NextDouble() < TruckShare;
            var kind = PickClass(truck);
            var profile = VehicleProfile.FromClass(kind, rng.NextDouble());
            bool distracted = due;
            rng.NextDouble(); // keeps the seeded sequence of the earlier per-spawn draw
            double tr = rng.NextDouble();
            var turn = tr < sim.Cfg.turnShare * 0.5 ? RI.Turn.Left : tr < sim.Cfg.turnShare ? RI.Turn.Right : RI.Turn.Straight;
            if (!sim.HasRoomToSpawn((Approach)a, profile))
            {
                sim.SpawnBlocked++; sim.Log("spawn_blocked", null, ((Approach)a).ToString());
                return null;
            }
            var v = sim.Spawn((Approach)a, profile, ModelFor(kind), 0f, -1f, distracted, turn);
            OrdinarySpawned++; if (distracted) DistractedSpawned++;
            if (!distracted && ImpatientShare > 0f && impatientRng.NextDouble() < ImpatientShare) { v.Impatient = true; ImpatientSpawned++; }
            if (OrdinarySpawned % 10 == 0) groupSlot = -1;
            return v;
        }
    }

    // Score, timer, warnings and the single terminal result of a run. Pure logic: the scene and the tests drive it.
    public sealed class GameSession
    {
        public GameMode Mode { get; private set; }
        public Difficulty Diff { get; private set; }
        public GameState State = GameState.Boot;
        public GameRules Rules = new GameRules();
        public int Score, Cleared, Trucks, Whistles, Collisions;
        public double Elapsed, TimeLeft;
        public bool Won; public string EndKey = "", EndDetail = "";
        public RI.Result EndCause = RI.Result.Running;   // the expansion's classification of the terminal event (debrief title and advice)
        public string EndVehicles = "";                 // vehicles involved, e.g. "Hatchback N3 / BoxTruck TE2"
        public string EmergencyId; public double EmergencySeconds; // the ambulance currently blocked, if any
        // Officer inaction: all traffic held by a general stop with nothing happening. Runs only in scored modes and its drill.
        public bool InactionDrill;            // incident training: inaction is the only loss
        public bool TrackingOk = true;        // false while the headset is not tracking (the director sets it)
        public bool SuppressInaction;         // get-ready phase of an exercise
        public double InactionSeconds { get; private set; }
        public bool InactionRunning { get; private set; }
        public string InactionLeaderId { get; private set; }
        public string WarningKey = "", WarningArg = ""; public float WarningSeverity; // 0..1
        public readonly float[] StalledFor = new float[4];
        public bool Scored => Mode == GameMode.Endless || Mode == GameMode.Timed;
        public bool HasLosses => Scored;
        int simSeen;
        public event Action<GameSession> Ended;

        public void Start(GameMode m, Difficulty d, TrafficSim sim)
        {
            Mode = m; Diff = d; State = GameState.Playing; Score = Cleared = Trucks = Whistles = Collisions = 0; Elapsed = 0; TimeLeft = Rules.timedSeconds;
            Won = false; EndKey = EndDetail = WarningKey = WarningArg = EndVehicles = ""; EndCause = RI.Result.Running; EmergencyId = null; EmergencySeconds = 0; WarningSeverity = 0; Array.Clear(StalledFor, 0, 4);
            InactionDrill = false; SuppressInaction = false; TrackingOk = true; InactionSeconds = 0; InactionRunning = false; InactionLeaderId = null;
            simSeen = sim != null ? sim.Events.Count : 0;
        }

        public void Pause() { if (State == GameState.Playing) State = GameState.Paused; }
        public void Resume() { if (State == GameState.Paused) State = GameState.Playing; }

        public void End(bool won, string key, string detail, RI.Result cause = RI.Result.Running, string vehicles = "")
        {
            if (State == GameState.Results) return; // one terminal result per run
            Won = won; EndKey = key; EndDetail = detail; EndCause = cause; EndVehicles = vehicles; State = GameState.Results; WarningKey = ""; Ended?.Invoke(this);
        }

        static string Who(TrafficSim sim, string id) { var v = sim.Find(id); return v == null ? id : $"{v.Kind} {id}"; }

        static string Field(string detail, string name)
        {
            if (detail == null) return "";
            foreach (var part in detail.Split(';')) { int i = part.IndexOf('='); if (i > 0 && part.Substring(0, i) == name) return part.Substring(i + 1); }
            return "";
        }

        // Starts only when a general stop holds at least one waiting ordinary vehicle, every vehicle near its line has stopped and nothing
        // is still committed in the junction. Keeps running while the stop holds someone (re-raising the arm does not reset it);
        // a release (directional order, beckon, emergency priority) ends the stop and resets it. At inactionSeconds the run ends.
        bool TickInaction(TrafficSim sim, float dt)
        {
            var pol = sim.Control.Policy;
            bool hold = TrackingOk && !SuppressInaction && pol.Mode == PolicyMode.GeneralStop && pol.ReleasedVehicle == null;
            string leader = null; double since = double.MaxValue; bool waiting = false, settled = true;
            if (hold)
                foreach (var v in sim.Vehicles)
                {
                    if (v.External) continue;
                    if (v.Phase == VehiclePhase.Entered) settled = false;
                    if (v.Phase != VehiclePhase.Approaching) continue;
                    // relevant: each road's leading vehicle near its line (followers still joining the queue do not matter)
                    if (sim.LeadOf(v.From) == v && sim.DistToStopLine(v) < Rules.inactionRelevantRange && (v.NoReturn || v.Speed > 0.1f)) settled = false;
                    if (!v.Emergency && v.Waiting)
                    {
                        waiting = true;
                        double ws = v.WaitingSince >= 0 ? v.WaitingSince : sim.Time;
                        if (sim.LeadOf(v.From) == v && ws < since) { since = ws; leader = v.Id; }
                    }
                }
            bool run = hold && waiting && (InactionRunning || settled);
            if (!run) { InactionRunning = false; InactionSeconds = 0; InactionLeaderId = null; return false; }
            InactionRunning = true; InactionLeaderId = leader ?? InactionLeaderId;
            InactionSeconds += dt;
            if (InactionSeconds >= Rules.inactionSeconds - 1e-4)
            {
                InactionSeconds = Rules.inactionSeconds;
                var lv = sim.Find(InactionLeaderId);
                End(false, "end_inaction", InactionLeaderId ?? "", RI.Result.Running, lv != null ? $"{lv.Kind} {lv.Id}" : "");
                return true;
            }
            return false;
        }

        public void Tick(TrafficSim sim, float dt)
        {
            if (State != GameState.Playing) return;
            Elapsed += dt;
            for (; simSeen < sim.Events.Count; simSeen++)
            {
                var e = sim.Events[simSeen];
                // ambulance ids start with A, trucks with T (road letters are N, E, S, W)
                if (e.Kind == "clear") { Cleared++; bool truck = e.VehicleId != null && e.VehicleId.StartsWith("T"), amb = e.VehicleId != null && e.VehicleId.StartsWith("A"); if (truck) Trucks++; Score += amb ? Rules.emergencyPoints : truck ? Rules.truckPoints : Rules.carPoints; }
                else if (e.Kind == "collision")
                {
                    Collisions++;
                    if (HasLosses)
                    {
                        string other = Field(e.Detail, "with"); var cause = Enum.TryParse(Field(e.Detail, "cause"), out RI.Result c) ? c : RI.Result.Collision;
                        string key = cause == RI.Result.DistractedCrash ? "end_distracted" : cause == RI.Result.EarlyReleaseCrash ? "end_early_release" : "end_collision";
                        End(false, key, $"{e.VehicleId} / {other}", cause, $"{Who(sim, e.VehicleId)} / {Who(sim, other)}"); return;
                    }
                }
                else if (e.Kind == "emergency_blocked" && HasLosses) { End(false, "end_emergency", Field(e.Detail, "approach"), RI.Result.EmergencyBlocked, Who(sim, e.VehicleId)); return; }
                else if (e.Kind == "spawn_blocked" && HasLosses) { End(false, "end_spawn", e.Detail); return; }
            }
            if ((HasLosses || InactionDrill) && TickInaction(sim, dt)) return;
            if (!HasLosses) return;

            // Gridlock: a lane with a car waiting where nothing has moved for gridlockSeconds.
            float worst = 0; int worstLane = -1;
            for (int i = 0; i < 4; i++)
            {
                bool queued = false, moving = false;
                foreach (var v in sim.Vehicles)
                {
                    if (v.From != (Approach)i || v.Phase != VehiclePhase.Approaching) continue;
                    if (v.Waiting) queued = true;
                    if (v.Speed > 0.3f) moving = true;
                }
                // a general stop is judged by the officer-inaction rule instead (5 s); gridlock counts directional and priority holds
                StalledFor[i] = queued && !moving && sim.Control.Policy.Mode != PolicyMode.GeneralStop ? StalledFor[i] + dt : 0f;
                if (StalledFor[i] > worst) { worst = StalledFor[i]; worstLane = i; }
                if (StalledFor[i] >= Rules.gridlockSeconds) { End(false, "end_gridlock", ((Approach)i).ToString()); return; }
            }
            WarningKey = ""; WarningArg = ""; WarningSeverity = 0;
            // Emergency first: an ambulance on the approaches is announced, a blocked one counts down to 5.00 s.
            EmergencyId = null; EmergencySeconds = 0;
            foreach (var v in sim.Vehicles)
            {
                if (!v.Emergency || v.Phase != VehiclePhase.Approaching || v.Clock == null) continue;
                EmergencyId = v.Id; EmergencySeconds = v.Clock.Seconds;
                if (v.Clock.Seconds > 0) { WarningKey = "warn_emergency_blocked"; WarningArg = $"{v.From}|{v.Clock.Seconds:0.0}|{RI.BlockedClock.Limit - v.Clock.Seconds:0.0}"; WarningSeverity = (float)(v.Clock.Seconds / RI.BlockedClock.Limit); }
                else { WarningKey = "warn_emergency"; WarningArg = v.From.ToString(); WarningSeverity = 0.4f; }
                break;
            }
            if (InactionRunning && InactionSeconds >= Rules.inactionWarnSeconds && (WarningKey == "" || Rules.inactionSeconds - InactionSeconds < RI.BlockedClock.Limit - EmergencySeconds))
            {
                WarningKey = "warn_inaction"; WarningArg = $"{Rules.inactionSeconds - InactionSeconds:0.0}";
                WarningSeverity = (float)Math.Min(1, (InactionSeconds - Rules.inactionWarnSeconds) / (Rules.inactionSeconds - Rules.inactionWarnSeconds));
            }
            if (WarningKey == "" && worst >= Rules.gridlockWarnSeconds)
            {
                WarningKey = "warn_gridlock"; WarningArg = $"{(Approach)worstLane}|{Mathf.CeilToInt(Rules.gridlockSeconds - worst)}";
                WarningSeverity = Mathf.InverseLerp(Rules.gridlockWarnSeconds, Rules.gridlockSeconds, worst);
            }
            else if (WarningKey == "")
                for (int i = 0; i < 4; i++)
                    if (sim.QueueTailS((Approach)i) < Rules.queueWarnTail) { WarningKey = "warn_queue"; WarningArg = ((Approach)i).ToString(); WarningSeverity = 0.5f; break; }

            if (Mode == GameMode.Timed)
            {
                TimeLeft -= dt;
                if (TimeLeft <= 0) { TimeLeft = 0; End(true, "end_time", ""); }
            }
        }
    }

    // Four lessons, three independent repetitions each. Lesson 4 has two exercises: point + beckon, then palm stop.
    public sealed class TutorialController
    {
        public enum Lesson { Whistle, VerticalStop, Horizontal, PointBeckon, PalmStop, DistractedGuided, AmbulanceGuided, Done }
        public const int RepsNeeded = 3;
        public const int LessonCount = 6;
        // guided exercises (Update 5): one success each, shown with on-screen guidance arrows
        public static int RepsNeededFor(Lesson l) => l == Lesson.DistractedGuided || l == Lesson.AmbulanceGuided ? 1 : RepsNeeded;
        public int RepsNeededNow => RepsNeededFor(Current);
        public bool Guided => Current == Lesson.DistractedGuided || Current == Lesson.AmbulanceGuided;
        public bool TargetActive { get; set; }   // set by the director: the guided target (distracted car / ambulance) is in play
        public Lesson Current { get; private set; } = Lesson.Whistle;
        public int Reps { get; private set; }
        public int LessonNumber => Current == Lesson.PalmStop ? 4 : Current == Lesson.DistractedGuided ? 5 : Current >= Lesson.AmbulanceGuided ? 6 : (int)Current + 1;
        public bool Complete => Current == Lesson.Done;
        public int Stage { get; private set; }   // lesson 3: 0 give order, 1 lower arms (persistence), 2 quarter turn
        double neutralSince = -1;
        public event Action<Lesson, int> RepDone;
        public event Action<Lesson> LessonStarted;

        public string HintKey => Current switch
        {
            Lesson.Whistle => "tut_whistle",
            Lesson.VerticalStop => "tut_vertical",
            Lesson.Horizontal => Stage == 0 ? "tut_horizontal" : Stage == 1 ? "tut_persist" : "tut_turn",
            Lesson.PointBeckon => "tut_beckon",
            Lesson.PalmStop => "tut_palm",
            Lesson.DistractedGuided => "tut_guided_distracted",
            Lesson.AmbulanceGuided => "tut_guided_ambulance",
            _ => "tut_done"
        };

        public void Restart() { Current = Lesson.Whistle; Reps = 0; Stage = 0; neutralSince = -1; LessonStarted?.Invoke(Current); }
        public void Skip() => Advance();

        void Advance()
        {
            if (Current == Lesson.Done) return;
            Current++; Reps = 0; Stage = 0; neutralSince = -1; LessonStarted?.Invoke(Current);
        }

        void Rep()
        {
            Reps++; Stage = 0; neutralSince = -1; RepDone?.Invoke(Current, Reps);
            if (Reps >= RepsNeededFor(Current)) Advance();
        }

        public void OnOrder(Order o, bool accepted)
        {
            if (!accepted) return;
            switch (Current)
            {
                case Lesson.Whistle: if (o.Kind == OrderKind.Whistle) Rep(); break;
                case Lesson.VerticalStop: if (o.Kind == OrderKind.GeneralStop) Rep(); break;
                case Lesson.Horizontal:
                    if (o.Kind == OrderKind.Directional) { Stage = 1; neutralSince = -1; }
                    else if (o.Kind == OrderKind.BodyAxis && Stage == 2) Rep();
                    else if (o.Kind == OrderKind.GeneralStop) Stage = 0;
                    break;
                case Lesson.PointBeckon: if (o.Kind == OrderKind.Beckon) Rep(); break;
                case Lesson.PalmStop: if (o.Kind == OrderKind.PalmStop) Rep(); break;
                case Lesson.DistractedGuided: if (o.Kind == OrderKind.Whistle && TargetActive) Rep(); break;   // whistle at the distracted driver
            }
        }

        // Guided ambulance exercise: the director reports when the ambulance has safely passed the junction.
        public void ObjectiveReached() { if (Current == Lesson.AmbulanceGuided) Rep(); }

        // Lesson 3 persistence: after the order, arms down for a moment while the order stays in force.
        public void Tick(GestureRecognizer g, TrafficController c, double t)
        {
            if (Current != Lesson.Horizontal || Stage != 1) return;
            if (c.Policy.Mode != PolicyMode.Directional) { Stage = 0; return; }
            if (g.RawPose == "neutral") { if (neutralSince < 0) neutralSince = t; if (t - neutralSince >= 1.0) Stage = 2; }
            else neutralSince = -1;
        }
    }

    // English / French / Dutch. Live switching; preference saved in PlayerPrefs.
    public static class Loc
    {
        public enum Lang { EN, FR, NL }
        const string PrefKey = "roadpolice.lang";
        static Lang current = (Lang)Mathf.Clamp(PlayerPrefsGet(), 0, 2);
        public static event Action Changed;
        public static Lang Current { get => current; set { if (current == value) return; current = value; PlayerPrefsSet((int)value); Changed?.Invoke(); } }
        static int PlayerPrefsGet() { try { return PlayerPrefs.GetInt(PrefKey, 0); } catch { return 0; } } // PlayerPrefs is unavailable off the main thread / outside play in some tests
        static void PlayerPrefsSet(int v) { try { PlayerPrefs.SetInt(PrefKey, v); PlayerPrefs.Save(); } catch { } }

        public static string T(string key) => Table.TryGetValue(key, out var a) ? a[(int)current] : key;
        public static string T(string key, params object[] args) { try { return string.Format(T(key), args); } catch (FormatException) { return T(key); } }
        public static bool Has(string key) => Table.ContainsKey(key);
        public static IEnumerable<string> Keys => Table.Keys;
        // Player-facing road names are relative to where the officer looks (ahead / behind / left / right): no compass words on screen.
        // The simulation, routing and logs keep North / East / South / West.
        public static Func<float> ViewerYaw;
        public static string Road(string approach) => Road(approach, true);
        public static string Road(string approach, bool upper)
        {
            if (!Enum.TryParse(approach, true, out Approach a)) return "";
            string k = RelativeKey(a, ViewerYaw != null ? ViewerYaw() : 0f);
            var w = T(k); return upper ? w.ToUpperInvariant() : w;
        }
        public static string RelativeKey(Approach a, float viewerYaw)
        {
            float d = Mathf.DeltaAngle(viewerYaw, Compass.YawOf(Compass.FromDir(a)));
            return Mathf.Abs(d) <= 45f ? "road_ahead" : Mathf.Abs(d) >= 135f ? "road_behind" : d > 0 ? "road_right" : "road_left";
        }
        public static RI.Language Kit => current == Lang.FR ? RI.Language.French : current == Lang.NL ? RI.Language.Dutch : RI.Language.English;

        static readonly Dictionary<string, string[]> Table = new Dictionary<string, string[]>
        {
            // menu
            ["title"] = new[] { "ROAD POLICE", "POLICE DE LA ROUTE", "VERKEERSPOLITIE" },
            ["subtitle"] = new[] { "Direct the junction with your body", "Dirigez le carrefour avec votre corps", "Regel het kruispunt met je lichaam" },
            ["menu_tutorial"] = new[] { "Tutorial", "Tutoriel", "Handleiding" },
            ["menu_endless"] = new[] { "Endless mode", "Mode infini", "Eindeloze modus" },
            ["menu_timer"] = new[] { "Timer mode", "Mode chrono", "Tijdmodus" },
            ["menu_demo"] = new[] { "Six-beat sponsor demo", "Démo sponsor en six temps", "Sponsordemo in zes stappen" },
            ["menu_language"] = new[] { "Language", "Langue", "Taal" },
            ["menu_back"] = new[] { "Back", "Retour", "Terug" },
            ["menu_easy"] = new[] { "Morning shift", "Service du matin", "Ochtenddienst" },
            ["menu_medium"] = new[] { "Midday traffic", "Trafic de midi", "Middagverkeer" },
            ["menu_hard"] = new[] { "Evening rush", "Heure de pointe du soir", "Avondspits" },
            ["menu_choose_difficulty"] = new[] { "Pick your shift", "Choisissez votre service", "Kies je dienst" },
            ["tile_training"] = new[] { "Incidents", "Incidents", "Incidenten" },
            ["tile_endless"] = new[] { "Endless", "Infini", "Eindeloos" },
            ["tile_timer"] = new[] { "Timer", "Chrono", "Tijdrit" },
            ["tile_menu"] = new[] { "Menu", "Menu", "Menu" },
            ["tile_practice"] = new[] { "Practise", "S'entraîner", "Oefenen" },
            ["tile_demo"] = new[] { "Demo", "Démo", "Demo" },
            ["tile_tracking"] = new[] { "Tracking", "Suivi", "Tracking" },
            ["tile_recalibrate"] = new[] { "Calibrate", "Calibrer", "Kalibreren" },
            ["tile_recenter"] = new[] { "Recenter", "Recentrer", "Centreren" },
            ["tile_ambulance"] = new[] { "Ambulance", "Ambulance", "Ambulance" },
            ["diff_easy_desc"] = new[] { "Light traffic · all obey", "Trafic léger · tous obéissent", "Rustig · iedereen gehoorzaamt" },
            ["diff_medium_desc"] = new[] { "Busier · some distracted", "Plus dense · des distraits", "Drukker · soms afgeleid" },
            ["diff_hard_desc"] = new[] { "Trucks · impatient drivers", "Camions · impatients", "Vrachtwagens · ongeduldig" },
            ["menu_pause_btn"] = new[] { "Pause", "Pause", "Pauze" },
            ["menu_pause"] = new[] { "Paused", "Pause", "Gepauzeerd" },
            ["menu_resume"] = new[] { "Resume", "Reprendre", "Hervatten" },
            ["menu_restart"] = new[] { "Restart", "Recommencer", "Opnieuw" },
            ["menu_main"] = new[] { "Return to menu", "Retour au menu", "Terug naar menu" },
            ["menu_retry"] = new[] { "Retry", "Réessayer", "Opnieuw proberen" },
            ["menu_recenter"] = new[] { "Recenter menu", "Recentrer le menu", "Menu centreren" },
            ["menu_skip"] = new[] { "Skip lesson", "Passer la leçon", "Les overslaan" },
            ["menu_hint_desktop"] = new[] { "Mouse: click   ·   Esc: pause", "Souris : clic   ·   Échap : pause", "Muis: klik   ·   Esc: pauze" },
            ["menu_hint_xr"] = new[] { "Point with your hand, pinch thumb and index to select", "Visez avec la main, pincez pouce et index pour choisir", "Richt met je hand, knijp duim en wijsvinger om te kiezen" },
            ["tracking_lost"] = new[] { "Hand tracking lost: show your hands", "Suivi des mains perdu : montrez vos mains", "Handtracking kwijt: toon je handen" },
            // hud
            ["hud_score"] = new[] { "SCORE", "SCORE", "SCORE" },
            ["hud_time"] = new[] { "TIME", "TEMPS", "TIJD" },
            ["hud_cleared"] = new[] { "cleared", "passés", "door" },
            ["hud_survived"] = new[] { "survived", "tenu", "volgehouden" },
            ["hud_order"] = new[] { "ORDER", "ORDRE", "BEVEL" },
            ["order_normal"] = new[] { "PRIORITY TO THE RIGHT", "PRIORITÉ À DROITE", "VOORRANG VAN RECHTS" },
            ["order_general"] = new[] { "GENERAL STOP - ALL ROADS", "ARRÊT GÉNÉRAL - TOUTES LES VOIES", "ALGEMENE STOP - ALLE WEGEN" },
            ["order_ns_stop"] = new[] { "FRONT AND BACK STOP  ·  SIDES GO", "DEVANT ET DERRIÈRE ARRÊT  ·  CÔTÉS PASSENT", "VOOR EN ACHTER STOP  ·  ZIJKANTEN RIJDEN" },
            ["order_ew_stop"] = new[] { "FRONT AND BACK STOP  ·  SIDES GO", "DEVANT ET DERRIÈRE ARRÊT  ·  CÔTÉS PASSENT", "VOOR EN ACHTER STOP  ·  ZIJKANTEN RIJDEN" },
            ["road_ahead"] = new[] { "ahead", "devant vous", "voor je" },
            ["road_behind"] = new[] { "behind you", "derrière vous", "achter je" },
            ["road_left"] = new[] { "on your left", "à gauche", "links" },
            ["road_right"] = new[] { "on your right", "à droite", "rechts" },
            ["mode_tutorial"] = new[] { "TUTORIAL", "TUTORIEL", "HANDLEIDING" },
            ["mode_endless"] = new[] { "ENDLESS", "INFINI", "EINDELOOS" },
            ["mode_timed"] = new[] { "TIMER", "CHRONO", "TIJD" },
            ["mode_demo"] = new[] { "SPONSOR DEMO", "DÉMO SPONSOR", "SPONSORDEMO" },
            ["mode_menu"] = new[] { "MENU", "MENU", "MENU" },
            ["warn_gridlock"] = new[] { "ROAD BLOCKED {0} - {1} s", "VOIE BLOQUÉE {0} - {1} s", "WEG GEBLOKKEERD {0} - {1} s" },
            ["warn_queue"] = new[] { "QUEUE {0} REACHING THE EDGE", "FILE {0} PRESQUE AU BORD", "FILE {0} BIJNA AAN DE RAND" },
            ["label_stop"] = new[] { "STOP", "STOP", "STOP" },
            ["label_go"] = new[] { "GO", "PASSE", "RIJ" },
            ["label_selected"] = new[] { "SELECTED", "CHOISI", "GEKOZEN" },
            ["label_released"] = new[] { "RELEASED", "LIBÉRÉ", "VRIJGEGEVEN" },
            ["label_distracted"] = new[] { "DISTRACTED", "DISTRAIT", "AFGELEID" },
            ["label_clearing"] = new[] { "CLEARING", "DÉGAGE", "RIJDT DOOR" },
            ["label_held"] = new[] { "HELD", "ARRÊTÉ", "TEGENGEHOUDEN" },
            // results
            ["res_victory"] = new[] { "SHIFT COMPLETE", "SERVICE TERMINÉ", "DIENST VOLTOOID" },
            ["res_gameover"] = new[] { "GAME OVER", "PARTIE TERMINÉE", "SPEL VOORBIJ" },
            ["res_score"] = new[] { "Score {0}", "Score {0}", "Score {0}" },
            ["res_stats"] = new[] { "{0} vehicles cleared  ·  {1} trucks  ·  {2:0} s", "{0} véhicules passés  ·  {1} camions  ·  {2:0} s", "{0} voertuigen door  ·  {1} vrachtwagens  ·  {2:0} s" },
            ["end_collision"] = new[] { "Collision: {0}", "Collision : {0}", "Botsing: {0}" },
            ["end_spawn"] = new[] { "The {0} queue reached the edge of the city", "La file {0} a atteint le bord de la ville", "De file {0} bereikte de rand van de stad" },
            ["end_gridlock"] = new[] { "The road {0} stood still for 15 seconds", "La voie {0} est restée bloquée 15 secondes", "De weg {0} stond 15 seconden stil" },
            ["end_distracted"] = new[] { "Collision: {0}", "Collision : {0}", "Botsing: {0}" },
            ["end_early_release"] = new[] { "Collision: {0}", "Collision : {0}", "Botsing: {0}" },
            ["end_emergency"] = new[] { "Ambulance stopped on the road {0}", "Ambulance arrêtée sur la voie {0}", "Ambulance stil op de weg {0}" },
            ["res_elapsed"] = new[] { "After {0:0.0} s", "Après {0:0.0} s", "Na {0:0.0} s" },
            ["res_vehicles"] = new[] { "Vehicles: {0}", "Véhicules : {0}", "Voertuigen: {0}" },
            ["res_weather"] = new[] { "Weather: {0}", "Météo : {0}", "Weer: {0}" },
            ["menu_training"] = new[] { "Incident training", "Entraînement aux incidents", "Incidenttraining" },
            ["menu_weather"] = new[] { "Weather", "Météo", "Weer" },
            ["menu_emergency_now"] = new[] { "Send an ambulance now", "Envoyer une ambulance", "Stuur nu een ambulance" },
            ["training_title"] = new[] { "Choose an incident", "Choisissez un incident", "Kies een incident" },
            ["inc_distracted"] = new[] { "1 · Distracted driver", "1 · Conducteur distrait", "1 · Afgeleide bestuurder" },
            ["inc_distracted_desc"] = new[] { "A driver missed your stop while a truck crosses", "Un conducteur a manqué votre arrêt pendant qu'un camion traverse", "Een bestuurder miste je stopteken terwijl een vrachtwagen oversteekt" },
            ["inc_early"] = new[] { "2 · Early release", "2 · Départ trop tôt", "2 · Te vroeg vrijgegeven" },
            ["inc_early_desc"] = new[] { "A long truck is still crossing the junction", "Un long camion traverse encore le carrefour", "Een lange vrachtwagen steekt nog over" },
            ["inc_emergency"] = new[] { "3 · Emergency priority", "3 · Priorité d'urgence", "3 · Voorrang bij nood" },
            ["inc_emergency_desc"] = new[] { "Let the ambulance through within 5 seconds", "Faites passer l'ambulance en moins de 5 secondes", "Laat de ambulance binnen 5 seconden door" },
            ["inc_hint_distracted"] = new[] { "Whistle, repeat the stop or palm-stop the blue car while it can still brake", "Sifflez, répétez l'arrêt ou faites stop de la paume à la voiture bleue tant qu'elle peut freiner", "Fluit, herhaal het stopteken of geef de blauwe auto een handpalmstop zolang hij kan remmen" },
            ["inc_hint_early"] = new[] { "Wait until the truck's rear has cleared, then point at the blue car and beckon", "Attendez que l'arrière du camion soit passé, puis pointez la voiture bleue et faites signe", "Wacht tot de achterkant van de vrachtwagen voorbij is, wijs dan de blauwe auto aan en wenk" },
            ["inc_hint_emergency"] = new[] { "Stop the other road (arm up), then point at the ambulance and beckon", "Arrêtez l'autre voie (bras levé), puis pointez l'ambulance et faites signe", "Stop de andere weg (arm omhoog), wijs dan de ambulance aan en wenk" },
            ["inc_ready"] = new[] { "GET READY  {0}", "PRÉPAREZ-VOUS  {0}", "MAAK JE KLAAR  {0}" },
            ["warn_inaction"] = new[] { "IMPATIENT DRIVERS  {0} s\nGIVE A COMMAND", "CONDUCTEURS IMPATIENTS  {0} s\nDONNEZ UN ORDRE", "ONGEDULDIGE BESTUURDERS  {0} s\nGEEF EEN BEVEL" },
            ["end_inaction"] = new[] { "You held all traffic for 5 seconds without a new command", "Vous avez bloqué tout le trafic 5 secondes sans nouvel ordre", "Je hield al het verkeer 5 seconden tegen zonder nieuw bevel" },
            ["wasted"] = new[] { "WASTED", "WASTED", "WASTED" },
            ["wasted_sub"] = new[] { "You held traffic for too long.\nAn impatient driver ignored your order.", "Vous avez retenu le trafic trop longtemps.\nUn conducteur impatient a ignoré votre ordre.", "Je hield het verkeer te lang tegen.\nEen ongeduldige bestuurder negeerde je bevel." },
            ["inaction_reason"] = new[] { "Failure: officer inaction (general stop held with no new command)", "Échec : inaction de l'agent (arrêt général maintenu sans nouvel ordre)", "Mislukt: passieve agent (algemene stop zonder nieuw bevel)" },
            ["inaction_advice"] = new[] { "Within 5 s of stopping everyone, open a road (arms out sideways) or wave one car through (point, then beckon).", "Dans les 5 s après l'arrêt général, ouvrez une voie (bras tendus) ou faites passer une voiture (pointer puis appeler).", "Open binnen 5 s na de algemene stop een weg (armen opzij) of laat één auto door (wijzen, dan wenken)." },
            ["res_difficulty"] = new[] { "Difficulty: {0}", "Difficulté : {0}", "Moeilijkheid: {0}" },
            ["res_survival"] = new[] { "Survived {0:0} s", "Survécu {0:0} s", "{0:0} s overleefd" },
            ["res_cleared"] = new[] { "{0} vehicles cleared", "{0} véhicules passés", "{0} voertuigen door" },
            ["menu_practice"] = new[] { "Practise this scenario", "S'entraîner à ce scénario", "Dit scenario oefenen" },
            ["inc_inaction"] = new[] { "4 · Officer inaction", "4 · Inaction de l'agent", "4 · Passieve agent" },
            ["inc_inaction_desc"] = new[] { "Everyone is stopped: give a new command within 5 s", "Tout le monde est arrêté : donnez un ordre en moins de 5 s", "Iedereen staat stil: geef binnen 5 s een nieuw bevel" },
            ["inc_hint_inaction"] = new[] { "Release a road (arms out sideways, 3) or point at a waiting car and beckon (P, K) before 5 s", "Libérez une voie (bras tendus, 3) ou pointez une voiture et appelez-la (P, K) avant 5 s", "Geef een weg vrij (armen opzij, 3) of wijs een auto aan en wenk (P, K) binnen 5 s" },
            ["inc_inaction_clear_title"] = new[] { "Traffic released in time", "Trafic libéré à temps", "Verkeer op tijd vrijgegeven" },
            ["inc_inaction_clear_advice"] = new[] { "You gave a new command before the drivers lost patience.", "Vous avez donné un nouvel ordre avant que les conducteurs ne perdent patience.", "Je gaf een nieuw bevel voordat de bestuurders hun geduld verloren." },
            ["label_impatient"] = new[] { "IMPATIENT", "IMPATIENT", "ONGEDULDIG" },
            ["label_waiting_cmd"] = new[] { "WAITING FOR COMMAND", "ATTEND UN ORDRE", "WACHT OP BEVEL" },
            ["order_general_line"] = new[] { "GENERAL STOP", "ARRÊT GÉNÉRAL", "ALGEMENE STOP" },
            ["order_all_stopped"] = new[] { "ALL APPROACHES STOPPED", "TOUTES LES VOIES ARRÊTÉES", "ALLE WEGEN STAAN STIL" },
            ["order_stopping"] = new[] { "STOPPING: {0} braking · {1} clearing", "ARRÊT EN COURS : {0} freinent · {1} dégagent", "STOPPEN: {0} remmen · {1} rijden door" },
            ["emergency_badge"] = new[] { "EMERGENCY", "URGENCE", "NOODGEVAL" },
            ["menu_rotation"] = new[] { "Rotation check", "Contrôle de rotation", "Rotatiecontrole" },
            ["menu_handcheck"] = new[] { "Hand pose check", "Contrôle des mains", "Handhoudingscontrole" },
            ["hc_open"] = new[] { "Open your hand", "Ouvrez la main", "Open je hand" },
            ["hc_fist"] = new[] { "Close your fist", "Fermez le poing", "Maak een vuist" },
            ["hc_point"] = new[] { "Point with ONE finger", "Pointez avec UN doigt", "Wijs met ÉÉN vinger" },
            ["hc_two"] = new[] { "Extend TWO fingers", "Tendez DEUX doigts", "Strek TWEE vingers" },
            ["hc_done"] = new[] { "Hand poses recognised", "Positions des mains reconnues", "Handhoudingen herkend" },
            ["mode_training"] = new[] { "INCIDENT TRAINING", "ENTRAÎNEMENT", "INCIDENTTRAINING" },
            ["warn_emergency"] = new[] { "AMBULANCE APPROACHING {0}", "AMBULANCE EN APPROCHE {0}", "AMBULANCE NADERT {0}" },
            ["warn_emergency_blocked"] = new[] { "AMBULANCE BLOCKED {1} s  ·  {2} s LEFT", "AMBULANCE BLOQUÉE {1} s  ·  ENCORE {2} s", "AMBULANCE GEBLOKKEERD {1} s  ·  NOG {2} s" },
            ["warn_distracted"] = new[] { "DISTRACTED DRIVER {0}: WHISTLE!", "CONDUCTEUR DISTRAIT {0} : SIFFLEZ !", "AFGELEIDE BESTUURDER {0}: FLUIT!" },
            ["label_emergency"] = new[] { "AMBULANCE", "AMBULANCE", "AMBULANCE" },
            ["end_time"] = new[] { "180 seconds without an accident", "180 secondes sans accident", "180 seconden zonder ongeval" },
            // tutorial
            ["tut_lesson"] = new[] { "LESSON {0}/6", "LEÇON {0}/6", "LES {0}/6" },
            ["tut_whistle"] = new[] { "Whistle: bring a hand to your mouth to wake a distracted driver", "Sifflet : portez une main à la bouche pour réveiller un conducteur distrait", "Fluitje: breng een hand naar je mond om een afgeleide chauffeur te wekken" },
            ["tut_vertical"] = new[] { "Raise one arm straight up: every road stops", "Levez un bras bien droit : toutes les voies s'arrêtent", "Steek één arm recht omhoog: alle wegen stoppen" },
            ["tut_horizontal"] = new[] { "Stretch your arms sideways: roads facing your chest and back stop", "Tendez les bras sur les côtés : les voies face à votre poitrine et votre dos s'arrêtent", "Strek je armen opzij: wegen voor je borst en rug stoppen" },
            ["tut_persist"] = new[] { "Lower your arms: the order stays in force", "Baissez les bras : l'ordre reste en vigueur", "Laat je armen zakken: het bevel blijft gelden" },
            ["tut_turn"] = new[] { "Turn your whole body a quarter turn, arms down", "Tournez tout le corps d'un quart de tour, bras baissés", "Draai je hele lichaam een kwartslag, armen omlaag" },
            ["tut_beckon"] = new[] { "Point at a waiting car, then wave it toward you with an open hand", "Pointez une voiture à l'arrêt, puis faites-lui signe d'avancer main ouverte", "Wijs een wachtende auto aan en wenk hem met open hand" },
            ["tut_palm"] = new[] { "Show your palm to one approaching car, fingers up, arm out", "Montrez votre paume à une voiture qui arrive, doigts levés, bras tendu", "Toon je handpalm aan één naderende auto, vingers omhoog, arm gestrekt" },
            ["tut_done"] = new[] { "Tutorial complete. Well done, officer!", "Tutoriel terminé. Bravo, agent !", "Handleiding klaar. Goed gedaan, agent!" },
            ["tut_reps"] = new[] { "{0}/{1}", "{0}/{1}", "{0}/{1}" },
            ["tut_guided_distracted"] = new[] { "Bring your hand to your mouth to whistle.", "Portez la main à la bouche pour siffler.", "Breng je hand naar je mond om te fluiten." },
            ["tut_guided_ambulance"] = new[] { "Stop the other vehicles and give the ambulance priority.", "Arrêtez les autres véhicules et laissez passer l'ambulance.", "Stop de andere voertuigen en geef de ambulance voorrang." },
            ["timer_label"] = new[] { "TIME LEFT", "TEMPS RESTANT", "RESTERENDE TIJD" },
            ["tut_watch"] = new[] { "Watch the ghost officer, then copy", "Observez l'agent fantôme, puis imitez", "Kijk naar de spookagent en doe na" },
            // calibration / input
            ["cal_title"] = new[] { "CALIBRATION", "CALIBRAGE", "KALIBRATIE" },
            ["cal_s1"] = new[] { "Step 1/8 · Put on the headset. Looking for it…", "Étape 1/8 · Mettez le casque. Recherche…", "Stap 1/8 · Zet de headset op. Zoeken…" },
            ["cal_s2"] = new[] { "Step 2/8 · Switch on both Ultimate Trackers on your wrists.", "Étape 2/8 · Allumez les deux Ultimate Trackers aux poignets.", "Stap 2/8 · Zet beide Ultimate Trackers op je polsen aan." },
            ["cal_s3"] = new[] { "Step 3/8 · Hold both hands in front of you, or raise your LEFT hand above your head.", "Étape 3/8 · Tenez les deux mains devant vous, ou levez la main GAUCHE au-dessus de la tête.", "Stap 3/8 · Houd beide handen voor je, of steek je LINKERhand boven je hoofd." },
            ["cal_s4"] = new[] { "Step 4/8 · Hold both hands in front of the headset, fingers spread.", "Étape 4/8 · Tenez les deux mains devant le casque, doigts écartés.", "Stap 4/8 · Houd beide handen voor de headset, vingers gespreid." },
            ["cal_s5"] = new[] { "Step 5/8 · Open and close both hands a few times.", "Étape 5/8 · Ouvrez et fermez les deux mains plusieurs fois.", "Stap 5/8 · Open en sluit beide handen een paar keer." },
            ["cal_s6"] = new[] { "Step 6/8 · Stretch both arms out sideways at shoulder height.", "Étape 6/8 · Tendez les deux bras sur les côtés à hauteur d'épaule.", "Stap 6/8 · Strek beide armen zijwaarts op schouderhoogte." },
            ["cal_s7"] = new[] { "Step 7/8 · Lower both arms naturally.", "Étape 7/8 · Baissez les deux bras naturellement.", "Stap 7/8 · Laat beide armen rustig zakken." },
            ["cal_s8"] = new[] { "Step 8/8 · Stand straight, face one road and look straight ahead.", "Étape 8/8 · Tenez-vous droit, face à une route, regard droit devant.", "Stap 8/8 · Sta rechtop, kijk naar één weg en kijk recht vooruit." },
            ["cal_done"] = new[] { "Calibration complete.", "Calibrage terminé.", "Kalibratie voltooid." },
            ["cal_headset"] = new[] { "Headset", "Casque", "Headset" },
            ["cal_trackers"] = new[] { "Trackers: {0}", "Trackers : {0}", "Trackers: {0}" },
            ["cal_hand_l"] = new[] { "Left hand {0}/26", "Main gauche {0}/26", "Linkerhand {0}/26" },
            ["cal_hand_r"] = new[] { "Right hand {0}/26", "Main droite {0}/26", "Rechterhand {0}/26" },
            ["cal_grip"] = new[] { "grip L {0}° R {1}°", "fermeture G {0}° D {1}°", "grip L {0}° R {1}°" },
            ["cal_height"] = new[] { "Eye height {0} m · arm {1} m", "Hauteur des yeux {0} m · bras {1} m", "Ooghoogte {0} m · arm {1} m" },
            ["cal_skip"] = new[] { "Skip step", "Passer l'étape", "Stap overslaan" },
            ["cal_restart"] = new[] { "Restart calibration", "Recommencer le calibrage", "Kalibratie opnieuw" },
            ["cal_continue"] = new[] { "Continue", "Continuer", "Doorgaan" },
            ["w_skipped"] = new[] { "Step {0} skipped", "Étape {0} passée", "Stap {0} overgeslagen" },
            ["w_no_trackers"] = new[] { "No Ultimate Tracker found: bare-hand mode, arm orders off", "Aucun Ultimate Tracker : mode mains nues, ordres de bras désactivés", "Geen Ultimate Tracker: handen-modus, armbevelen uit" },
            ["w_one_tracker"] = new[] { "Only one Ultimate Tracker found: arm orders off", "Un seul Ultimate Tracker : ordres de bras désactivés", "Maar één Ultimate Tracker: armbevelen uit" },
            ["w_roles"] = new[] { "Left/right wrist not identified: arm orders off", "Poignets gauche/droit non identifiés : ordres de bras désactivés", "Linker/rechter pols niet herkend: armbevelen uit" },
            ["w_hands_none"] = new[] { "Hands not seen by the cameras: fingers neutral, finger gestures off", "Mains non vues par les caméras : doigts neutres, gestes des doigts désactivés", "Handen niet gezien door de camera's: vingers neutraal, vingergebaren uit" },
            ["w_hands_one"] = new[] { "Only one hand was seen fully", "Une seule main vue entièrement", "Maar één hand volledig gezien" },
            ["w_openclose"] = new[] { "Open/close not seen on every hand", "Ouverture/fermeture non vue pour chaque main", "Openen/sluiten niet op elke hand gezien" },
            ["w_stretch"] = new[] { "Arm stretch not seen: default arm length", "Bras tendus non vus : longueur de bras par défaut", "Armstrek niet gezien: standaard armlengte" },
            ["w_lower"] = new[] { "Lowered arms not seen", "Bras baissés non vus", "Gezakte armen niet gezien" },
            ["w_turned"] = new[] { "You turned after the stretch: facing taken from the headset", "Vous avez tourné après l'étirement : orientation prise du casque", "Je draaide na de strek: richting van de headset genomen" },
            ["menu_tracking"] = new[] { "Tracking test", "Test du suivi", "Tracking-test" },
            ["menu_recalibrate"] = new[] { "Recalibrate", "Recalibrer", "Opnieuw kalibreren" },
            ["trk_title"] = new[] { "TRACKING TEST", "TEST DU SUIVI", "TRACKING-TEST" },
            ["trk_skeleton_on"] = new[] { "Hand skeleton: ON", "Squelette des mains : OUI", "Handskelet: AAN" },
            ["trk_skeleton_off"] = new[] { "Hand skeleton: OFF", "Squelette des mains : NON", "Handskelet: UIT" },
            ["warn_tracker_lost"] = new[] { "{0} TRACKER LOST: arm orders off", "TRACKER {0} PERDU : ordres de bras désactivés", "{0} TRACKER KWIJT: armbevelen uit" },
            ["warn_fingers_lost"] = new[] { "Fingers not visible: point, beckon, palm and whistle paused", "Doigts non visibles : pointer, appeler, paume et sifflet en pause", "Vingers niet zichtbaar: wijzen, wenken, handpalm en fluiten gepauzeerd" },
            ["side_left"] = new[] { "LEFT", "GAUCHE", "LINKER" },
            ["side_right"] = new[] { "RIGHT", "DROIT", "RECHTER" },
            ["input_live"] = new[] { "LIVE  VIVE FOCUS 3", "EN DIRECT  VIVE FOCUS 3", "LIVE  VIVE FOCUS 3" },
            ["input_rehearsal"] = new[] { "DESKTOP REHEARSAL", "RÉPÉTITION BUREAU", "DESKTOP-OEFENING" },
            ["lang_name"] = new[] { "English", "Français", "Nederlands" },
        };
    }
}
