using System;
using System.Collections.Generic;
using UnityEngine;

namespace TrafficDemo
{
    public enum GameMode { None, Tutorial, Endless, Timed, SponsorDemo }
    public enum Difficulty { Easy, Medium, Hard }
    public enum GameState { Boot, Calibration, Menu, Playing, Paused, Results }

    [Serializable]
    public class DifficultyPreset
    {
        public float spawnMin, spawnMax, truckShare, distractedShare;
        public DifficultyPreset(float min, float max, float trucks, float distracted) { spawnMin = min; spawnMax = max; truckShare = trucks; distractedShare = distracted; }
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
        public DifficultyPreset hard = new DifficultyPreset(2.5f, 3.5f, 0.25f, 0.20f);
        // Endless: starts at Easy pacing and tightens every minute until the player loses.
        public float endlessIntervalPerMinute = 0.85f, endlessMinInterval = 1.2f;
        public float endlessTrucksPerMinute = 0.05f, endlessMaxTrucks = 0.40f;
        public float endlessDistractedPerMinute = 0.04f, endlessMaxDistracted = 0.25f;

        public DifficultyPreset For(Difficulty d) => d == Difficulty.Easy ? easy : d == Difficulty.Medium ? medium : hard;
    }

    // One spawn scheduler for the whole junction: interval, truck share and distraction from the difficulty (or the endless ramp).
    public sealed class SpawnScheduler
    {
        readonly System.Random rng; readonly GameRules rules; readonly DifficultyPreset preset; readonly bool endless;
        double next = 1.0, startedAt = -1; int lastApproach = -1;
        public float Interval { get; private set; }
        public float TruckShare { get; private set; }
        public float DistractedShare { get; private set; }

        public SpawnScheduler(int seed, GameRules r, GameMode mode, Difficulty d)
        {
            rng = new System.Random(seed); rules = r; endless = mode == GameMode.Endless; preset = endless ? r.easy : r.For(d);
            Interval = (preset.spawnMin + preset.spawnMax) * 0.5f; TruckShare = preset.truckShare; DistractedShare = preset.distractedShare;
        }

        // pickCar(rng) -> (model index, length). Returns the spawned vehicle or null.
        public Vehicle Tick(TrafficSim sim, double t, Func<System.Random, (int model, float length)> pickCar)
        {
            if (startedAt < 0) { startedAt = t; next = t + 1.0; }
            float minutes = (float)(t - startedAt) / 60f;
            float k = endless ? Mathf.Pow(rules.endlessIntervalPerMinute, minutes) : 1f;
            float lo = Mathf.Max(endless ? rules.endlessMinInterval : 0.1f, preset.spawnMin * k), hi = Mathf.Max(lo, preset.spawnMax * k);
            Interval = (lo + hi) * 0.5f;
            TruckShare = endless ? Mathf.Min(rules.endlessMaxTrucks, preset.truckShare + rules.endlessTrucksPerMinute * minutes) : preset.truckShare;
            DistractedShare = endless ? Mathf.Min(rules.endlessMaxDistracted, preset.distractedShare + rules.endlessDistractedPerMinute * minutes) : preset.distractedShare;
            if (t < next) return null;
            next = t + lo + (hi - lo) * rng.NextDouble();
            int a = rng.Next(4); if (a == lastApproach) a = rng.Next(4); lastApproach = a; // mild spread over the four roads
            bool truck = rng.NextDouble() < TruckShare;
            var car = pickCar(rng);
            var profile = truck ? VehicleProfile.BoxTruck : VehicleProfile.Car(car.length);
            bool distracted = rng.NextDouble() < DistractedShare;
            if (!sim.HasRoomToSpawn((Approach)a, profile))
            {
                sim.SpawnBlocked++; sim.Log("spawn_blocked", null, ((Approach)a).ToString());
                return null;
            }
            return sim.Spawn((Approach)a, profile, truck ? -1 : car.model, 0f, -1f, distracted);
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
        public string WarningKey = "", WarningArg = ""; public float WarningSeverity; // 0..1
        public readonly float[] StalledFor = new float[4];
        public bool Scored => Mode == GameMode.Endless || Mode == GameMode.Timed;
        public bool HasLosses => Scored;
        int simSeen;
        public event Action<GameSession> Ended;

        public void Start(GameMode m, Difficulty d, TrafficSim sim)
        {
            Mode = m; Diff = d; State = GameState.Playing; Score = Cleared = Trucks = Whistles = Collisions = 0; Elapsed = 0; TimeLeft = Rules.timedSeconds;
            Won = false; EndKey = EndDetail = WarningKey = WarningArg = ""; WarningSeverity = 0; Array.Clear(StalledFor, 0, 4);
            simSeen = sim != null ? sim.Events.Count : 0;
        }

        public void Pause() { if (State == GameState.Playing) State = GameState.Paused; }
        public void Resume() { if (State == GameState.Paused) State = GameState.Playing; }

        public void End(bool won, string key, string detail)
        {
            if (State == GameState.Results) return; // one terminal result per run
            Won = won; EndKey = key; EndDetail = detail; State = GameState.Results; WarningKey = ""; Ended?.Invoke(this);
        }

        public void Tick(TrafficSim sim, float dt)
        {
            if (State != GameState.Playing) return;
            Elapsed += dt;
            for (; simSeen < sim.Events.Count; simSeen++)
            {
                var e = sim.Events[simSeen];
                if (e.Kind == "clear") { Cleared++; bool truck = e.VehicleId != null && e.VehicleId.StartsWith("T"); if (truck) Trucks++; Score += truck ? Rules.truckPoints : Rules.carPoints; }
                else if (e.Kind == "collision") { Collisions++; if (HasLosses) { End(false, "end_collision", $"{e.VehicleId} / {e.Detail.Replace("with=", "")}"); return; } }
                else if (e.Kind == "spawn_blocked" && HasLosses) { End(false, "end_spawn", e.Detail); return; }
            }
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
                StalledFor[i] = queued && !moving ? StalledFor[i] + dt : 0f;
                if (StalledFor[i] > worst) { worst = StalledFor[i]; worstLane = i; }
                if (StalledFor[i] >= Rules.gridlockSeconds) { End(false, "end_gridlock", ((Approach)i).ToString()); return; }
            }
            WarningKey = ""; WarningArg = ""; WarningSeverity = 0;
            if (worst >= Rules.gridlockWarnSeconds)
            {
                WarningKey = "warn_gridlock"; WarningArg = $"{(Approach)worstLane}|{Mathf.CeilToInt(Rules.gridlockSeconds - worst)}";
                WarningSeverity = Mathf.InverseLerp(Rules.gridlockWarnSeconds, Rules.gridlockSeconds, worst);
            }
            else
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
        public enum Lesson { Whistle, VerticalStop, Horizontal, PointBeckon, PalmStop, Done }
        public const int RepsNeeded = 3;
        public Lesson Current { get; private set; } = Lesson.Whistle;
        public int Reps { get; private set; }
        public int LessonNumber => Current == Lesson.PalmStop ? 4 : Mathf.Min(4, (int)Current + 1);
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
            if (Reps >= RepsNeeded) Advance();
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
            }
        }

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
        public static string Road(string approach) => T("road_" + approach.ToLowerInvariant());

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
            ["menu_easy"] = new[] { "Easy", "Facile", "Makkelijk" },
            ["menu_medium"] = new[] { "Medium", "Moyen", "Gemiddeld" },
            ["menu_hard"] = new[] { "Hard", "Difficile", "Moeilijk" },
            ["menu_choose_difficulty"] = new[] { "Choose a difficulty", "Choisissez une difficulté", "Kies een moeilijkheid" },
            ["diff_easy_desc"] = new[] { "Calm traffic, every driver obeys", "Trafic calme, tous obéissent", "Rustig verkeer, iedereen gehoorzaamt" },
            ["diff_medium_desc"] = new[] { "Busier, some distracted drivers", "Plus dense, quelques distraits", "Drukker, soms afgeleide chauffeurs" },
            ["diff_hard_desc"] = new[] { "Rush hour, trucks, many distracted", "Heure de pointe, camions, distraits", "Spits, vrachtwagens, veel afgeleid" },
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
            ["order_ns_stop"] = new[] { "NORTH-SOUTH STOP  ·  EAST-WEST GO", "NORD-SUD ARRÊT  ·  EST-OUEST PASSE", "NOORD-ZUID STOP  ·  OOST-WEST RIJDT" },
            ["order_ew_stop"] = new[] { "EAST-WEST STOP  ·  NORTH-SOUTH GO", "EST-OUEST ARRÊT  ·  NORD-SUD PASSE", "OOST-WEST STOP  ·  NOORD-ZUID RIJDT" },
            ["mode_tutorial"] = new[] { "TUTORIAL", "TUTORIEL", "HANDLEIDING" },
            ["mode_endless"] = new[] { "ENDLESS", "INFINI", "EINDELOOS" },
            ["mode_timed"] = new[] { "TIMER", "CHRONO", "TIJD" },
            ["mode_demo"] = new[] { "SPONSOR DEMO", "DÉMO SPONSOR", "SPONSORDEMO" },
            ["mode_menu"] = new[] { "MENU", "MENU", "MENU" },
            ["warn_gridlock"] = new[] { "{0} ROAD BLOCKED - {1} s", "VOIE {0} BLOQUÉE - {1} s", "WEG {0} GEBLOKKEERD - {1} s" },
            ["warn_queue"] = new[] { "{0} QUEUE REACHING THE EDGE", "FILE {0} PRESQUE AU BORD", "FILE {0} BIJNA AAN DE RAND" },
            ["label_stop"] = new[] { "STOP", "STOP", "STOP" },
            ["label_go"] = new[] { "GO", "PASSE", "RIJ" },
            ["label_selected"] = new[] { "SELECTED", "CHOISI", "GEKOZEN" },
            ["label_released"] = new[] { "RELEASED", "LIBÉRÉ", "VRIJGEGEVEN" },
            ["label_distracted"] = new[] { "DISTRACTED", "DISTRAIT", "AFGELEID" },
            ["label_clearing"] = new[] { "CLEARING", "DÉGAGE", "RIJDT DOOR" },
            ["label_held"] = new[] { "HELD", "ARRÊTÉ", "TEGENGEHOUDEN" },
            ["road_north"] = new[] { "NORTH", "NORD", "NOORD" },
            ["road_east"] = new[] { "EAST", "EST", "OOST" },
            ["road_south"] = new[] { "SOUTH", "SUD", "ZUID" },
            ["road_west"] = new[] { "WEST", "OUEST", "WEST" },
            // results
            ["res_victory"] = new[] { "SHIFT COMPLETE", "SERVICE TERMINÉ", "DIENST VOLTOOID" },
            ["res_gameover"] = new[] { "GAME OVER", "PARTIE TERMINÉE", "SPEL VOORBIJ" },
            ["res_score"] = new[] { "Score {0}", "Score {0}", "Score {0}" },
            ["res_stats"] = new[] { "{0} vehicles cleared  ·  {1} trucks  ·  {2:0} s", "{0} véhicules passés  ·  {1} camions  ·  {2:0} s", "{0} voertuigen door  ·  {1} vrachtwagens  ·  {2:0} s" },
            ["end_collision"] = new[] { "Collision: {0}", "Collision : {0}", "Botsing: {0}" },
            ["end_spawn"] = new[] { "The {0} queue reached the edge of the city", "La file {0} a atteint le bord de la ville", "De file {0} bereikte de rand van de stad" },
            ["end_gridlock"] = new[] { "The {0} road stood still for 15 seconds", "La voie {0} est restée bloquée 15 secondes", "Weg {0} stond 15 seconden stil" },
            ["end_time"] = new[] { "180 seconds without an accident", "180 secondes sans accident", "180 seconden zonder ongeval" },
            // tutorial
            ["tut_lesson"] = new[] { "LESSON {0}/4", "LEÇON {0}/4", "LES {0}/4" },
            ["tut_whistle"] = new[] { "Whistle: bring a hand to your mouth to wake a distracted driver", "Sifflet : portez une main à la bouche pour réveiller un conducteur distrait", "Fluitje: breng een hand naar je mond om een afgeleide chauffeur te wekken" },
            ["tut_vertical"] = new[] { "Raise one arm straight up: every road stops", "Levez un bras bien droit : toutes les voies s'arrêtent", "Steek één arm recht omhoog: alle wegen stoppen" },
            ["tut_horizontal"] = new[] { "Stretch your arms sideways: roads facing your chest and back stop", "Tendez les bras sur les côtés : les voies face à votre poitrine et votre dos s'arrêtent", "Strek je armen opzij: wegen voor je borst en rug stoppen" },
            ["tut_persist"] = new[] { "Lower your arms: the order stays in force", "Baissez les bras : l'ordre reste en vigueur", "Laat je armen zakken: het bevel blijft gelden" },
            ["tut_turn"] = new[] { "Turn your whole body a quarter turn, arms down", "Tournez tout le corps d'un quart de tour, bras baissés", "Draai je hele lichaam een kwartslag, armen omlaag" },
            ["tut_beckon"] = new[] { "Point at a waiting car, then wave it toward you with an open hand", "Pointez une voiture à l'arrêt, puis faites-lui signe d'avancer main ouverte", "Wijs een wachtende auto aan en wenk hem met open hand" },
            ["tut_palm"] = new[] { "Show your palm to one approaching car, fingers up, arm out", "Montrez votre paume à une voiture qui arrive, doigts levés, bras tendu", "Toon je handpalm aan één naderende auto, vingers omhoog, arm gestrekt" },
            ["tut_done"] = new[] { "Tutorial complete. Well done, officer!", "Tutoriel terminé. Bravo, agent !", "Handleiding klaar. Goed gedaan, agent!" },
            ["tut_reps"] = new[] { "{0}/3", "{0}/3", "{0}/3" },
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
            ["cal_s8"] = new[] { "Step 8/8 · Stand straight, face the NORTH road and look ahead.", "Étape 8/8 · Tenez-vous droit, face à la route NORD, regard droit devant.", "Stap 8/8 · Sta rechtop, kijk naar de NOORDweg en kijk recht vooruit." },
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
