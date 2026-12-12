using System;
using System.Collections.Generic;
using UnityEngine;
using RI = RoadIncidents;

namespace TrafficDemo
{
    // Compass approach a car comes FROM. North = +Z in world space.
    public enum Approach { North = 0, East = 1, South = 2, West = 3 }
    public enum Axis { NorthSouth, EastWest }
    public enum PolicyMode { Normal, GeneralStop, Directional }
    public enum ApproachState { Yield, Stop, MayDrive }

    public static class Compass
    {
        public static Axis AxisOf(Approach a) => (a == Approach.North || a == Approach.South) ? Axis.NorthSouth : Axis.EastWest;

        // Belgium drives on the right: the approach on a driver's right-hand side.
        public static Approach RightOf(Approach a) => (Approach)(((int)a + 3) % 4); // N->W, E->N, S->E, W->S
        public static Approach LeftOf(Approach a) => (Approach)(((int)a + 1) % 4);  // the approach that has `a` on its right
        public static Approach Opposite(Approach a) => (Approach)(((int)a + 2) % 4);
        // Same compass meaning in both enums: the road a vehicle comes FROM.
        public static RI.Approach Kit(Approach a) => a switch { Approach.North => RI.Approach.North, Approach.East => RI.Approach.East, Approach.South => RI.Approach.South, _ => RI.Approach.West };
        public static Approach FromKit(RI.Approach a) => a switch { RI.Approach.North => Approach.North, RI.Approach.East => Approach.East, RI.Approach.South => Approach.South, _ => Approach.West };

        public static Vector3 FromDir(Approach a) => a switch
        {
            Approach.North => Vector3.forward, Approach.East => Vector3.right,
            Approach.South => Vector3.back, _ => Vector3.left
        };

        // Direction of travel for a car arriving from approach a (straight through).
        public static Vector3 TravelDir(Approach a) => -FromDir(a);

        // Yaw in degrees, 0 = facing north (+Z), 90 = facing east (+X).
        public static float YawOf(Vector3 dir) => Mathf.Atan2(dir.x, dir.z) * Mathf.Rad2Deg;
        public static Axis AxisOfYaw(float yaw) { float y = Mathf.Repeat(yaw + 45f, 180f); return y < 90f ? Axis.NorthSouth : Axis.EastWest; }
        public static float AxisYaw(Axis a) => a == Axis.NorthSouth ? 0f : 90f;
        // Smallest angle between a heading and an axis (an axis has two opposite directions).
        public static float AngleToAxis(float yaw, Axis a) { float d = Mathf.Abs(Mathf.DeltaAngle(yaw, AxisYaw(a))); return d > 90f ? 180f - d : d; }
    }

    // Lane policy: the stored order, kept apart from the transient recognized pose.
    public sealed class LanePolicy
    {
        public readonly PolicyMode Mode;
        public readonly Axis StopAxis;          // Directional: the axis that sees chest/back
        public readonly string ReleasedVehicle; // single-use permission, or null
        public readonly int Version;
        public readonly double AcceptedAt;
        public readonly string Source;
        public readonly string[] Held;          // targeted palm stops: these cars stop whatever the lane order

        public LanePolicy(PolicyMode mode, Axis stopAxis, string released, int version, double acceptedAt, string source, string[] held = null)
        { Mode = mode; StopAxis = stopAxis; ReleasedVehicle = released; Version = version; AcceptedAt = acceptedAt; Source = source; Held = held ?? Array.Empty<string>(); }

        public bool IsHeld(string id) => id != null && Array.IndexOf(Held, id) >= 0;

        public static readonly LanePolicy Initial = new LanePolicy(PolicyMode.Normal, Axis.NorthSouth, null, 0, 0, "start");

        public ApproachState StateFor(Approach a, string vehicleId = null)
        {
            if (vehicleId != null && vehicleId == ReleasedVehicle) return ApproachState.MayDrive;
            if (IsHeld(vehicleId)) return ApproachState.Stop;
            switch (Mode)
            {
                case PolicyMode.GeneralStop: return ApproachState.Stop;
                case PolicyMode.Directional: return Compass.AxisOf(a) == StopAxis ? ApproachState.Stop : ApproachState.MayDrive;
                default: return ApproachState.Yield;
            }
        }

        public string Describe() => Mode switch
        {
            PolicyMode.GeneralStop => "GENERAL STOP",
            PolicyMode.Directional => $"DIRECTIONAL stop {(StopAxis == Axis.NorthSouth ? "N+S" : "E+W")}, go {(StopAxis == Axis.NorthSouth ? "E+W" : "N+S")}",
            _ => "NORMAL (priority to the right)"
        } + (ReleasedVehicle != null ? $" + release {ReleasedVehicle}" : "") + (Held.Length > 0 ? $" + hold {string.Join("/", Held)}" : "");
    }

    public enum OrderKind { None, GeneralStop, Directional, BodyAxis, Select, Beckon, Normal, Expire, Whistle, PalmStop }

    public struct Order
    {
        public OrderKind Kind; public Axis Axis; public string VehicleId; public string Source; public string Detail;
        public static Order Of(OrderKind k, string src, Axis axis = Axis.NorthSouth, string id = null) => new Order { Kind = k, Source = src, Axis = axis, VehicleId = id };
        public override string ToString() => Kind switch
        {
            OrderKind.Directional => $"Directional(facing {(Axis == Axis.NorthSouth ? "N/S" : "E/W")})",
            OrderKind.BodyAxis => $"BodyAxis({(Axis == Axis.NorthSouth ? "N/S" : "E/W")})",
            OrderKind.Select => $"Select({VehicleId})",
            OrderKind.PalmStop => $"PalmStop({VehicleId})",
            OrderKind.Expire => $"Expire({Detail})",
            _ => Kind.ToString()
        };
    }

    [Serializable]
    public class SimConfig
    {
        public float spawnDistance = 45f;   // front bumper distance from junction centre at spawn
        public float boxHalf = 3.5f;        // junction box half size
        public float crosswalkWidth = 3.0f; // zebra crossing just outside the box; cars stop before it
        public float stopLineGap = 1.0f;    // stop line distance before the crossing
        public float exitDistance = 70f;    // cars leaving the junction are removed this far past its centre
        public float laneOffset = 1.75f;
        public float cruiseSpeed = 8f;      // m/s (~29 km/h)
        public float accel = 2.0f;
        public float comfortDecel = 3.0f;   // planned braking
        public float maxDecel = 6.0f;       // emergency limit used by the point-of-no-return check
        public float reactionDelay = 0.8f;  // driver reaction time, s
        public float minGap = 2.0f;         // bumper-to-bumper gap when queued
        public float presenceRange = 25f;   // distance before the stop line at which a car counts for priority
        public float maxYieldWait = 10f;    // a lead car yielding longer than this is let through by the car on its right (demo courtesy, prevents starvation)
        public float selectionTimeout = 6f;
        // Game additions. Defaults keep the original rehearsal behaviour (fixed delay, courtesy on).
        public float reactionDelayMin = -1f, reactionDelayMax = -1f; // >= 0: delay sampled per decision in [min, max]
        public bool courtesyEnabled = true;  // the 10 s courtesy rule: rehearsal only, never in scored or training modes
        public bool distractedIgnoreCrossTraffic = true; // a driver who missed the officer's stop also does not look at cross traffic
        public int seed = 1;
        // Expansion (city game modes; the defaults keep the straight-through rehearsal and sponsor demo).
        public float turnShare = 0f;              // share of scheduled trips that turn left or right
        public bool releaseTrustsOfficer = false; // a beckoned driver trusts the officer and does not check cross traffic (early release has consequences)
        public float lateralAccel = 2.5f;         // m/s^2 comfortable cornering

        // Lane geometry of the real City_1_Map junction (measured from the top-down render, Logs/TrafficDemo/photos/top_60m_full.png):
        // 14 m roads, zebra 11.0-14.5 m from the centre, stop bar at 15.75 m, outer lane centre 5.25 m from the road axis.
        public static SimConfig City() => new SimConfig
        {
            spawnDistance = 90f, boxHalf = 11f, crosswalkWidth = 3.5f, stopLineGap = 2.1f, // stopped front bumper 16.6 m out, behind the bar
            exitDistance = 95f, laneOffset = 5.25f, presenceRange = 30f, cruiseSpeed = 9f,
            reactionDelayMin = 0.4f, reactionDelayMax = 0.9f, courtesyEnabled = false
        };
    }

    // Per-vehicle dynamics. Trucks are longer, keep a larger gap, accelerate slower and brake more gently.
    [Serializable]
    public struct VehicleProfile
    {
        public bool Truck, Emergency; public RI.VehicleClass Kind; public float Length, Width, Cruise, Accel, ComfortDecel, MaxDecel, MinGap;
        public static VehicleProfile Car(float length) => new VehicleProfile { Length = length, Width = 1.8f };   // other fields: SimConfig
        // The expansion's 12 m box truck (replaces the old 9.6 m one): slow to accelerate and to brake.
        public static VehicleProfile BoxTruck => new VehicleProfile { Truck = true, Kind = RI.VehicleClass.BoxTruck, Length = 12f, Width = 2.52f, Cruise = 7.5f, Accel = 1.3f, ComfortDecel = 1.8f, MaxDecel = 3.3f, MinGap = 3.5f };
        // Per-trip profile from the expansion's vehicle classes; the cruise speed is sampled once per trip (random01).
        public static VehicleProfile FromClass(RI.VehicleClass k, double random01)
        {
            var s = RI.VehicleSpec.Get(k); bool truck = k == RI.VehicleClass.BoxTruck;
            return new VehicleProfile
            {
                Kind = k, Truck = truck, Emergency = k == RI.VehicleClass.Ambulance, Length = (float)s.Length, Width = (float)s.Width,
                Cruise = (float)s.Cruise(random01), Accel = (float)s.Accel, ComfortDecel = (float)(s.Brake * 0.55), MaxDecel = (float)s.Brake, MinGap = truck ? 3.5f : -1f
            };
        }
    }

    // One contact between two actual footprints, with the causal facts of that pair.
    public struct CollisionRecord { public double Time; public string A, B; public RI.VehicleClass KindA, KindB; public RI.Result Cause; public Vector3 Point; }

    public enum VehiclePhase { Approaching, Entered, Cleared }

    public sealed class Vehicle
    {
        public string Id; public Approach From; public int Model; public float Length = 4.3f; public float Width = 1.8f;
        public float S;      // distance travelled by the front bumper
        public float Speed;
        public VehiclePhase Phase;
        public LanePolicy Perceived;       // policy this driver currently acts on
        public LanePolicy Pending; public double ReactAt = double.MaxValue;
        public bool NoReturn;              // too close to stop when the stop was given: clears
        public bool Braking; public bool Waiting; public double WaitingSince = -1;
        public double LastBrakeLoggedForVersion = -1;
        public string WhyWaiting = "";
        // dynamics (<= 0: use SimConfig)
        public bool Truck; public float Cruise = -1, Accel = -1, ComfortDecel = -1, MaxDecel = -1, MinGap = -1;
        public float Delay;                // reaction delay sampled for the current decision
        // attention
        public bool Distracted;            // misses the next officer stop until whistled at or palm-stopped
        public int MissedVersion = -1;     // policy version this driver failed to notice (runs it)
        public bool RunningStop => Distracted && MissedVersion >= 0;
        // expansion
        public RI.VehicleClass Kind; public RI.Turn Turn; public RI.Route Path; public double SpawnTime;
        public bool Emergency; public RI.BlockedClock Clock; public bool EmergencyExpired;
        public bool External;          // driven from outside (incident training proxy): never moved or collided here
        public bool PrematureRelease;  // entered on an officer release while conflicting traffic occupied its path
    }

    public struct SimEvent { public double Time; public string Kind; public string VehicleId; public string Detail; }

    // Deterministic, engine-free traffic model. Straight, left and right routes on the expansion's route geometry.
    public sealed class TrafficSim
    {
        public readonly SimConfig Cfg;
        public readonly List<Vehicle> Vehicles = new List<Vehicle>();
        public readonly TrafficController Control;
        public double Time;
        public readonly List<SimEvent> Events = new List<SimEvent>();
        readonly int[] spawnCount = new int[4];

        public readonly List<string> Collisions = new List<string>();
        readonly HashSet<string> collidedPairs = new HashSet<string>();
        readonly System.Random rng;
        public int SpawnBlocked;           // spawn attempts that found the queue at the spawn boundary

        public readonly List<CollisionRecord> CollisionLog = new List<CollisionRecord>();
        readonly bool[,] conflicts = new bool[12, 12];

        public TrafficSim(SimConfig cfg, TrafficController control) { Cfg = cfg; Control = control; rng = new System.Random(cfg.seed); BuildConflicts(); }

        static int RouteIndex(Approach a, RI.Turn t) => (int)a * 3 + (int)t;
        // Two routes conflict when their swept centre lines come within 2.6 m inside the junction area (crossings and merges).
        void BuildConflicts()
        {
            float area = Cfg.boxHalf + Cfg.crosswalkWidth + 1f;
            var pts = new List<Vector2>[12];
            for (int a = 0; a < 4; a++) for (int t = 0; t < 3; t++)
            {
                var r = new RI.Route(Compass.Kit((Approach)a), (RI.Turn)t, Cfg.laneOffset, false); var l = new List<Vector2>();
                for (double q = -area - 2; q <= r.ExitS(area + 2); q += 0.4) { var p = r.At(q); if (Math.Abs(p.X) <= area && Math.Abs(p.Z) <= area) l.Add(new Vector2((float)p.X, (float)p.Z)); }
                pts[RouteIndex((Approach)a, (RI.Turn)t)] = l;
            }
            for (int i = 0; i < 12; i++) for (int j = 0; j < 12; j++)
            {
                if (i / 3 == j / 3) continue; // same approach: queued, not crossing
                bool c = false;
                foreach (var p in pts[i]) { foreach (var q in pts[j]) if ((p - q).sqrMagnitude < 2.6f * 2.6f) { c = true; break; } if (c) break; }
                conflicts[i, j] = c;
            }
        }
        public bool RoutesConflict(Vehicle a, Vehicle b) => a.From != b.From && conflicts[RouteIndex(a.From, a.Turn), RouteIndex(b.From, b.Turn)];

        public float CruiseOf(Vehicle v) => v.Cruise > 0 ? v.Cruise : Cfg.cruiseSpeed;
        public float AccelOf(Vehicle v) => v.Accel > 0 ? v.Accel : Cfg.accel;
        public float ComfortOf(Vehicle v) => v.ComfortDecel > 0 ? v.ComfortDecel : Cfg.comfortDecel;
        public float MaxDecelOf(Vehicle v) => v.MaxDecel > 0 ? v.MaxDecel : Cfg.maxDecel;
        public float GapOf(Vehicle v) => v.MinGap > 0 ? v.MinGap : Cfg.minGap;
        public float SampleDelay() => Cfg.reactionDelayMin >= 0 ? Mathf.Lerp(Cfg.reactionDelayMin, Mathf.Max(Cfg.reactionDelayMin, Cfg.reactionDelayMax), (float)rng.NextDouble()) : Cfg.reactionDelay;
        // Distance a driver needs to stop at the line from now: reaction distance plus braking at the vehicle's limit.
        public float StopNeed(Vehicle v, float delay) => v.Speed * delay + v.Speed * v.Speed / (2f * MaxDecelOf(v));
        public bool CanStillStop(Vehicle v) => v.Phase == VehiclePhase.Approaching && DistToStopLine(v) >= StopNeed(v, Cfg.reactionDelayMax >= 0 ? Cfg.reactionDelayMax : Cfg.reactionDelay);
        // Rear bumper of the last car queued on an approach (S of the spawn point is 0).
        public float QueueTailS(Approach a) { float m = float.MaxValue; foreach (var v in Vehicles) if (v.From == a && v.Phase == VehiclePhase.Approaching) m = Mathf.Min(m, v.S - v.Length); return m; }

        public float StopLineS => Cfg.spawnDistance - Cfg.boxHalf - Cfg.crosswalkWidth - Cfg.stopLineGap;
        public float CrosswalkStartS => Cfg.spawnDistance - Cfg.boxHalf - Cfg.crosswalkWidth;
        public float DespawnS => Cfg.spawnDistance + Cfg.exitDistance;
        public float DespawnOf(Vehicle v) => Cfg.spawnDistance + (float)v.Path.ExitS(Cfg.exitDistance);
        public float BoxEntryS => Cfg.spawnDistance - Cfg.boxHalf;
        // Rear bumper past the far edge of the box along the vehicle's own route (straight: the old value).
        public float BoxExitS(Vehicle v) => Cfg.spawnDistance + (float)v.Path.ExitS(Cfg.boxHalf) + v.Length;
        // Route coordinate of a point sOffset behind (negative) or ahead of the front bumper: 0 = junction centre on the approach axis.
        public float RouteS(Vehicle v, float sOffset = 0f) => v.S + sOffset - Cfg.spawnDistance;
        public RI.PoseXZ CentrePose(Vehicle v) => v.Path.At(RouteS(v, -v.Length * 0.5f));
        public float YawOf(Vehicle v) => (float)CentrePose(v).Yaw;
        public bool Blinking(Vehicle v) => v.Path.Blinking(RouteS(v, -v.Length * 0.5f), Time - v.SpawnTime);
        public float DistToStopLine(Vehicle v) => StopLineS - v.S;

        public Vehicle Spawn(Approach from, int model = 0, float length = 4.3f, float startOffset = 0f, float speed = -1f)
            => Spawn(from, VehicleProfile.Car(length), model, startOffset, speed);

        public Vehicle Spawn(Approach from, VehicleProfile p, int model, float startOffset = 0f, float speed = -1f, bool distracted = false, RI.Turn turn = RI.Turn.Straight)
        {
            var v = new Vehicle
            {
                Id = $"{(p.Truck ? "T" : p.Emergency ? "A" : "")}{from.ToString()[0]}{++spawnCount[(int)from]}", From = from, Model = model, Length = p.Length, Width = p.Width > 0 ? p.Width : 1.8f,
                Truck = p.Truck, Cruise = p.Cruise, Accel = p.Accel, ComfortDecel = p.ComfortDecel, MaxDecel = p.MaxDecel, MinGap = p.MinGap,
                S = startOffset, Perceived = Control.Policy, Distracted = distracted,
                Kind = p.Kind, Turn = turn, Path = new RI.Route(Compass.Kit(from), turn, Cfg.laneOffset, p.Truck), SpawnTime = Time,
                Emergency = p.Emergency, Clock = p.Emergency ? new RI.BlockedClock() : null
            };
            v.Speed = speed < 0 ? CruiseOf(v) : speed;
            // A distracted driver did not see the order already standing at the junction either.
            if (distracted && Control.Policy.StateFor(from, v.Id) == ApproachState.Stop) v.Perceived = new LanePolicy(PolicyMode.Normal, Control.Policy.StopAxis, null, -1, Time, "unseen");
            Vehicles.Add(v);
            Log("spawn", v.Id, $"from={from} s={startOffset:0.0} route={turn} kind={p.Kind}{(p.Truck ? ";truck" : "")}{(p.Emergency ? ";emergency" : "")}{(distracted ? ";distracted" : "")}");
            return v;
        }

        // Whistle / palm stop: the driver looks up and acts on the current order after a reaction delay.
        public bool Alert(Vehicle v, string why)
        {
            if (v == null || !v.Distracted) return false;
            v.Distracted = false; v.MissedVersion = -1; v.Pending = null; v.ReactAt = double.MaxValue;
            if (v.Perceived.Version < 0) v.Perceived = new LanePolicy(PolicyMode.Normal, Control.Policy.StopAxis, null, -2, Time, "unseen");
            Log("alerted", v.Id, why); return true;
        }
        public int AlertAll(string why) { int n = 0; foreach (var v in Vehicles) if (v.Phase == VehiclePhase.Approaching && Alert(v, why)) n++; return n; }

        public bool HasRoomToSpawn(Approach a, VehicleProfile p) => QueueTailS(a) > p.Length + (p.MinGap > 0 ? p.MinGap : Cfg.minGap) + 1f;

        public Vector3 WorldPosition(Vehicle v, float sOffset = 0f)
        {
            var p = v.Path.At(RouteS(v, sOffset));
            return new Vector3((float)p.X, 0f, (float)p.Z);
        }
        public Vector3 CenterPosition(Vehicle v) => WorldPosition(v, -v.Length * 0.5f);

        public Vehicle LeadOf(Approach a)
        {
            Vehicle best = null;
            foreach (var v in Vehicles) if (v.From == a && v.Phase == VehiclePhase.Approaching && (best == null || v.S > best.S)) best = v;
            return best;
        }

        public Vehicle Find(string id) { foreach (var v in Vehicles) if (v.Id == id) return v; return null; }

        // Honest stop status for the general-stop banner: vehicles within range of their line that are still braking, the ones that
        // will clear the junction (committed or past the point of no return), and the ones already stopped.
        public void StopStatus(float range, out int braking, out int clearing, out int stopped)
        {
            braking = clearing = stopped = 0;
            foreach (var v in Vehicles)
            {
                if (v.External && v.Phase == VehiclePhase.Cleared) continue;
                if (v.Phase == VehiclePhase.Entered) { clearing++; continue; }
                if (v.Phase != VehiclePhase.Approaching || DistToStopLine(v) > range) continue;
                if (v.NoReturn || v.RunningStop) clearing++; else if (v.Waiting || v.Speed < 0.1f) stopped++; else braking++;
            }
        }

        bool PathOccupiedAgainst(Vehicle me)
        {
            float myGap = BoxEntryS - me.S;
            foreach (var o in Vehicles)
            {
                if (o == me || !RoutesConflict(me, o)) continue; // straight routes: exactly the crossing axis
                if (o.Phase == VehiclePhase.Entered) return true;
                // A conflicting car already committed to entering (moving, not braking, inside its stopping distance) that arrives first.
                if (o.Phase == VehiclePhase.Approaching && o.Speed > 1f && (!o.Braking || o.RunningStop))
                {
                    float gap = BoxEntryS - o.S;
                    if (gap < o.Speed * o.Speed / (2f * ComfortOf(o)) + 1f && (gap < myGap || (gap == myGap && o.From < me.From))) return true;
                }
            }
            return false;
        }

        // A car on the right counts if it is near the line and itself allowed to move under the priority rule.
        bool RightHasPriority(Vehicle me)
        {
            var r = LeadOf(Compass.RightOf(me.From));
            if (r == null || DistToStopLine(r) > Cfg.presenceRange) return false;
            if (r.Perceived.StateFor(r.From, r.Id) == ApproachState.Stop && !r.NoReturn) return false;
            if (AllFourPresent() && me.From == TieBreakWinner()) return false;
            if (Cfg.courtesyEnabled && LongWaiter(me) && CanStopAtLine(r) && !(LongWaiter(r) && r.WaitingSince <= me.WaitingSince)) return false; // courtesy (rehearsal only)
            return true;
        }

        // Starvation guard: under priority to the right a steady stream on the right would block a road forever.
        // The longest-waiting lead car goes once the car on its right can still stop comfortably; that car then lets it pass.
        bool LongWaiter(Vehicle v) => v != null && v.WaitingSince >= 0 && Time - v.WaitingSince > Cfg.maxYieldWait;
        // Firmer than comfort braking, so a car that started to give way does not lose the ability one step later and drive on.
        bool CanStopAtLine(Vehicle v) => v.Phase == VehiclePhase.Approaching && !v.NoReturn && DistToStopLine(v) >= v.Speed * v.Speed / (ComfortOf(v) + MaxDecelOf(v));
        string CourtesyHold(Vehicle v)
        {
            var l = LeadOf(Compass.LeftOf(v.From));
            if (l == null || v != LeadOf(v.From) || !LongWaiter(l) || !CanStopAtLine(v)) return null;
            if (l.Perceived.StateFor(l.From, l.Id) != ApproachState.Yield) return null;
            if (LongWaiter(v) && v.WaitingSince <= l.WaitingSince) return null;
            return $"lets {l.Id} go (waited {Time - l.WaitingSince:0} s)";
        }

        // Downstream clearance: do not enter unless the whole vehicle fits on the exit road behind a stopped car there.
        bool ExitBlocked(Vehicle me)
        {
            // stopped vehicles on my exit road (same heading, same lane) whose rear is within box + my length + gap of the centre
            var e = me.Path.At(me.Path.ExitS(Cfg.boxHalf + 1)); Vector2 dir = new Vector2((float)e.Fx, (float)e.Fz), lanePt = new Vector2((float)e.X, (float)e.Z);
            float need = Cfg.boxHalf + me.Length + GapOf(me);
            foreach (var o in Vehicles)
            {
                if (o == me || o.External || o.Phase == VehiclePhase.Approaching || o.Speed >= 0.5f) continue;
                var op = CentrePose(o); if (op.Fx * dir.x + op.Fz * dir.y < 0.9f) continue;
                var rear = WorldPosition(o, -o.Length); Vector2 r2 = new Vector2(rear.x, rear.z);
                float lateral = Mathf.Abs((r2.x - lanePt.x) * dir.y - (r2.y - lanePt.y) * dir.x);
                if (lateral < 1.6f && Vector2.Dot(r2, dir) < need) return true;
            }
            return false;
        }

        // Left turners give way to oncoming traffic; two opposing left turners go one after the other.
        string OncomingHold(Vehicle v)
        {
            if (v.Turn != RI.Turn.Left) return null;
            var o = LeadOf(Compass.Opposite(v.From));
            if (o == null || o.External || DistToStopLine(o) > Cfg.presenceRange) return null;
            bool oStopped = o.Perceived.StateFor(o.From, o.Id) == ApproachState.Stop && !o.NoReturn && !o.RunningStop;
            if (oStopped) return null;
            if (o.Turn == RI.Turn.Left) return o.From < v.From && (o.Waiting || o.Speed > 0.5f) ? "opposing left turn goes first" : null;
            // an oncoming car that is itself standing (giving way to its right) does not hold the left turner: priority to the right
            // decides, so three cars can never wait on each other in a circle
            if (o.Waiting && o.Speed < 0.5f) return null;
            return "yield to oncoming traffic";
        }

        bool SharesLane(Vehicle leader, Vehicle v)
        {
            if (leader.Turn == v.Turn) return true;
            float split = -(float)Math.Max(leader.Path.Entry, v.Path.Entry); // both still before either curve begins
            return RouteS(leader, -leader.Length) < split;
        }

        // Cornering speed: v <= sqrt(a_lat * R) on the curve, braking toward it before.
        float TurnCap(Vehicle v)
        {
            if (v.Turn == RI.Turn.Straight) return float.MaxValue;
            float vArc = Mathf.Sqrt(Cfg.lateralAccel * (float)v.Path.Radius), start = -(float)v.Path.Entry, end = start + (float)v.Path.Arc;
            if (RouteS(v, -v.Length) > end) return float.MaxValue;
            float front = RouteS(v);
            return front >= start ? vArc : Mathf.Sqrt(vArc * vArc + 2f * ComfortOf(v) * (start - front));
        }

        // Turns: the nearest vehicle ahead on my actual path (merges after the junction), from real footprints.
        Vehicle PathLeader(Vehicle v, out float along)
        {
            along = float.MaxValue; Vehicle best = null;
            var me = v.Path.At(RouteS(v)); Vector2 f = new Vector2((float)me.Fx, (float)me.Fz), p = new Vector2((float)me.X, (float)me.Z);
            foreach (var o in Vehicles)
            {
                if (o == v || o.External) continue;
                var op = CentrePose(o); if (op.Fx * f.x + op.Fz * f.y < 0.5f) continue;
                var rear = WorldPosition(o, -o.Length); Vector2 rel = new Vector2(rear.x, rear.z) - p;
                float a = Vector2.Dot(rel, f), lat = Mathf.Abs(rel.x * f.y - rel.y * f.x);
                if (a > -0.5f && a < 30f && lat < (v.Width + o.Width) * 0.5f + 0.4f && a < along) { along = a; best = o; }
            }
            return best;
        }

        bool AllFourPresent()
        {
            for (int i = 0; i < 4; i++) { var l = LeadOf((Approach)i); if (l == null || DistToStopLine(l) > Cfg.presenceRange) return false; }
            return true;
        }
        // Deterministic tie-break for an exact four-way arrival: North goes first.
        Approach TieBreakWinner() => Approach.North;

        // Returns null if allowed to enter, else the reason for holding at the line.
        public string HoldReason(Vehicle v)
        {
            if (v.NoReturn) return null;
            if (v.RunningStop && Cfg.distractedIgnoreCrossTraffic) return null; // eyes on the phone: drives straight on
            var st = v.Perceived.StateFor(v.From, v.Id);
            if (st == ApproachState.Stop)
                return v.Perceived.Mode == PolicyMode.GeneralStop ? "general stop" : "officer: chest/back faces this road";
            if (Cfg.releaseTrustsOfficer && v.Id == v.Perceived.ReleasedVehicle) return null; // waved through: trusts the officer
            if (PathOccupiedAgainst(v)) return "conflicting traffic in junction";
            string oncoming = OncomingHold(v); if (oncoming != null) return oncoming;
            if (st == ApproachState.Yield && RightHasPriority(v)) return $"yield to {Compass.RightOf(v.From)} (priority to the right)";
            if (ExitBlocked(v)) return "exit road blocked";
            if (st == ApproachState.Yield && Cfg.courtesyEnabled) return CourtesyHold(v);
            return null;
        }

        public void Step(float dt)
        {
            Time += dt;
            var policy = Control.Policy;
            foreach (var v in Vehicles)
            {
                if (v.Phase == VehiclePhase.Cleared) continue;
                if (v.MissedVersion == policy.Version) continue; // still not looking
                if (v.Pending == null ? v.Perceived.Version != policy.Version : v.Pending.Version != policy.Version)
                {
                    bool becomesStop = policy.StateFor(v.From, v.Id) == ApproachState.Stop && v.Perceived.StateFor(v.From, v.Id) != ApproachState.Stop;
                    if (v.Distracted && becomesStop && v.Phase == VehiclePhase.Approaching)
                    {
                        // Distracted driver misses the stop entirely and keeps going on the old order.
                        if (v.MissedVersion < 0) Log("missed_stop", v.Id, $"policy_v={policy.Version}");
                        v.MissedVersion = policy.Version; v.Pending = null; v.ReactAt = double.MaxValue; continue;
                    }
                    if (v.MissedVersion >= 0 && !becomesStop) v.MissedVersion = -1; // the order it missed is gone
                    // New order: driver acts after the reaction delay. Point of no return evaluated now.
                    v.Delay = SampleDelay();
                    v.Pending = policy; v.ReactAt = Time + v.Delay;
                    if (v.Phase == VehiclePhase.Approaching && becomesStop)
                    {
                        float need = StopNeed(v, v.Delay);
                        bool canStop = DistToStopLine(v) >= need;
                        if (!canStop && !v.NoReturn) { v.NoReturn = true; Log("no_return", v.Id, $"d={DistToStopLine(v):0.0} need={need:0.0}"); }
                    }
                    if (policy.StateFor(v.From, v.Id) != ApproachState.Stop) v.NoReturn = false;
                }
                if (v.Pending != null && Time >= v.ReactAt) { v.Perceived = v.Pending; v.Pending = null; v.ReactAt = double.MaxValue; }
            }

            // Leaders first per approach so followers see updated positions.
            Vehicles.Sort((a, b) => a.From != b.From ? a.From.CompareTo(b.From) : b.S.CompareTo(a.S));
            for (int i = 0; i < Vehicles.Count; i++)
            {
                var v = Vehicles[i];
                if (v.External) continue;
                float stopAt = float.MaxValue; string why = "";
                if (v.Phase == VehiclePhase.Approaching)
                {
                    string hold = HoldReason(v);
                    // Before the line: wait at the line (before the zebra). Already past it: an officer stop does not apply
                    // (the car finishes crossing); only conflicting traffic holds it, at the box edge, never back on the zebra.
                    if (hold != null && v.S <= StopLineS + 0.05f) { stopAt = StopLineS; why = hold; }
                    else if (hold != null && v.Perceived.StateFor(v.From, v.Id) != ApproachState.Stop) { stopAt = BoxEntryS - 0.2f; why = hold; }
                }
                // Same-lane car ahead, in any phase: cars keep their spacing after the junction too.
                Vehicle leader = null; // nearest car ahead still in my lane (a car that turned off no longer counts)
                for (int j = i - 1; j >= 0 && Vehicles[j].From == v.From; j--) if (!Vehicles[j].External && SharesLane(Vehicles[j], v)) { leader = Vehicles[j]; break; }
                if (leader != null)
                {
                    float behind = leader.S - leader.Length - GapOf(v);
                    if (behind < stopAt) { stopAt = behind; why = $"queued behind {leader.Id}"; }
                }
                if (Cfg.turnShare > 0f && (v.Phase != VehiclePhase.Approaching || RouteS(v) > -(float)v.Path.Entry - 1f))
                {
                    var pl = PathLeader(v, out float along);
                    if (pl != null && v.S + along - GapOf(v) < stopAt) { stopAt = v.S + along - GapOf(v); why = $"queued behind {pl.Id}"; }
                }
                float dist = stopAt - v.S;
                float cruise = Mathf.Min(CruiseOf(v), TurnCap(v));
                float vTarget = stopAt == float.MaxValue ? cruise : Mathf.Min(cruise, Mathf.Sqrt(2f * ComfortOf(v) * Mathf.Max(0f, dist - 0.05f)));
                bool wasBraking = v.Braking;
                if (v.Speed > vTarget + 0.01f) { v.Speed = Mathf.Max(vTarget, v.Speed - MaxDecelOf(v) * dt); v.Braking = true; }
                else { v.Speed = Mathf.Min(vTarget, v.Speed + AccelOf(v) * dt); v.Braking = false; }
                if (v.Braking && !wasBraking && v.LastBrakeLoggedForVersion != v.Perceived.Version)
                {
                    v.LastBrakeLoggedForVersion = v.Perceived.Version;
                    Log("brake", v.Id, $"why={why};policy_v={v.Perceived.Version};order_at={v.Perceived.AcceptedAt:0.000};delay={(Time - v.Perceived.AcceptedAt):0.000}");
                }
                v.S += v.Speed * dt;
                if (stopAt != float.MaxValue && v.S > stopAt) { v.S = Mathf.Max(stopAt, v.S - v.Speed * dt); }
                v.Waiting = stopAt != float.MaxValue && v.Speed < 0.1f && dist < 1.0f;
                v.WhyWaiting = v.Waiting ? why : "";
                // Wait clock runs from the first stop until box entry, so a car granted the courtesy keeps it while pulling away.
                if (v.Phase != VehiclePhase.Approaching) v.WaitingSince = -1; else if (v.Waiting && v.WaitingSince < 0) v.WaitingSince = Time;

                if (v.Phase == VehiclePhase.Approaching && v.S >= BoxEntryS)
                {
                    v.Phase = VehiclePhase.Entered;
                    if (v.Id == Control.Policy.ReleasedVehicle)
                    {
                        v.PrematureRelease = Cfg.releaseTrustsOfficer && PathOccupiedAgainst(v); // released into conflicting traffic: the officer's call
                        Control.ConsumeRelease(v.Id, Time);
                    }
                    Log("enter", v.Id, $"policy={v.Perceived.Describe()};no_return={v.NoReturn};route={v.Turn}{(v.PrematureRelease ? ";premature_release" : "")}");
                }
                if (v.Phase == VehiclePhase.Entered && v.S >= BoxExitS(v)) { v.Phase = VehiclePhase.Cleared; Log("clear", v.Id, ""); }
            }
            DetectCollisions();
            // Emergency vehicles: the blocked clock runs only while genuinely stationary and unable to proceed before the junction.
            foreach (var v in Vehicles)
            {
                if (!v.Emergency || v.Clock == null || v.External) continue;
                if (v.Phase != VehiclePhase.Approaching) { v.Clock.Reset(); continue; }
                bool blocked = v.Speed <= 0.05f && v.Waiting;
                if (v.Clock.Tick(dt, true, blocked) && !v.EmergencyExpired) { v.EmergencyExpired = true; Log("emergency_blocked", v.Id, $"approach={v.From};seconds={v.Clock.Seconds:0.00}"); }
            }
            // Cleared cars drive on down the exit road and are removed out of view.
            foreach (var v in Vehicles) if (!v.External && v.Phase == VehiclePhase.Cleared && v.S > DespawnOf(v)) Log("despawn", v.Id, $"s={v.S:0.0}");
            Vehicles.RemoveAll(v => !v.External && v.Phase == VehiclePhase.Cleared && v.S > DespawnOf(v));
            Control.Tick(this, Time);
        }

        // Actual oriented footprints (turning and exiting vehicles included). Per step a vehicle moves at most ~0.25 m (12 m/s x 0.02 s),
        // far below the smallest footprint, so contacts cannot tunnel. Each contact is classified from that pair's own facts.
        void DetectCollisions()
        {
            for (int i = 0; i < Vehicles.Count; i++)
                for (int j = i + 1; j < Vehicles.Count; j++)
                {
                    var a = Vehicles[i]; var b = Vehicles[j];
                    if (a.External || b.External || !Overlap(a, b)) continue;
                    string key = string.CompareOrdinal(a.Id, b.Id) < 0 ? a.Id + "|" + b.Id : b.Id + "|" + a.Id;
                    if (!collidedPairs.Add(key)) continue;
                    var cause = RI.Contact.Classify(true, a.RunningStop || b.RunningStop, a.PrematureRelease || b.PrematureRelease);
                    Collisions.Add(key);
                    CollisionLog.Add(new CollisionRecord { Time = Time, A = a.Id, B = b.Id, KindA = a.Kind, KindB = b.Kind, Cause = cause, Point = (CenterPosition(a) + CenterPosition(b)) * 0.5f });
                    Log("collision", a.Id, $"with={b.Id};cause={cause};routes={a.Turn}/{b.Turn}");
                }
        }

        static RI.VehicleSpec Footprint(Vehicle v) => new RI.VehicleSpec(Math.Max(0.5, v.Length - 0.1), Math.Max(0.5, v.Width - 0.1), 1.5, 1, 1, 1); // 5 cm tolerance per side
        public bool Overlap(Vehicle a, Vehicle b) => RI.Contact.Touch(CentrePose(a), Footprint(a), CentrePose(b), Footprint(b));

        float PerpOf(Vehicle v, Vector3 origin, Vector3 dir)
        {
            Vector3 to = CenterPosition(v) + Vector3.up * 0.75f - origin; return (to - dir * Vector3.Dot(to, dir)).magnitude;
        }

        // Cars whose footprint is within the pointing cone (perpendicular distance), sorted by distance.
        public List<Vehicle> HitTest(Vector3 origin, Vector3 dir, float coneDeg = 2.5f, float maxRange = 80f)
        {
            var hits = new List<Vehicle>();
            dir = dir.normalized;
            foreach (var v in Vehicles)
            {
                if (v.Phase != VehiclePhase.Approaching) continue;
                Vector3 c = CenterPosition(v) + Vector3.up * 0.75f;
                Vector3 to = c - origin; float along = Vector3.Dot(to, dir);
                if (along <= 0.5f || along > maxRange) continue;
                float perp = (to - dir * along).magnitude;
                if (perp <= v.Width * 0.6f + along * Mathf.Tan(coneDeg * Mathf.Deg2Rad)) hits.Add(v);
            }
            hits.Sort((a, b) => (CenterPosition(a) - origin).sqrMagnitude.CompareTo((CenterPosition(b) - origin).sqrMagnitude));
            // Occlusion: if the ray passes through the nearest car's body, cars behind it are hidden by it.
            // Still ambiguous when the ray only grazes cars (passes between them).
            if (hits.Count > 1 && PerpOf(hits[0], origin, dir) <= hits[0].Width * 0.5f) hits.RemoveRange(1, hits.Count - 1);
            return hits;
        }

        public void Log(string kind, string id, string detail) => Events.Add(new SimEvent { Time = Time, Kind = kind, VehicleId = id, Detail = detail });
    }

    // Owns lane policy, selection and order arbitration. Keys and live gestures both call Apply().
    public sealed class TrafficController
    {
        public LanePolicy Policy { get; private set; } = LanePolicy.Initial;
        public string SelectedId { get; private set; }
        public double SelectedAt { get; private set; }
        public float SelectionTimeout = 6f;
        public readonly List<SimEvent> Events = new List<SimEvent>();
        public string LastOrder = "-"; public string LastOrderSource = "-"; public string LastRejection = "";

        void SetPolicy(PolicyMode m, Axis axis, string released, double t, string src, string[] held = null)
        { Policy = new LanePolicy(m, axis, released, Policy.Version + 1, t, src, held ?? Policy.Held); Log(t, "policy", null, Policy.Describe() + $";src={src}"); }
        static string[] Without(string[] a, string id) => Array.FindAll(a, x => x != id);

        public bool Apply(Order o, double t, TrafficSim sim)
        {
            switch (o.Kind)
            {
                case OrderKind.Normal:
                    ClearSelection(t, "reset"); SetPolicy(PolicyMode.Normal, Policy.StopAxis, null, t, o.Source, Array.Empty<string>()); break;
                case OrderKind.Whistle:
                {
                    int n = sim != null ? sim.AlertAll("whistle") : 0;
                    Log(t, "whistle", null, $"alerted={n};src={o.Source}"); break; // attention only: never grants movement
                }
                case OrderKind.PalmStop:
                {
                    var v = sim?.Find(o.VehicleId);
                    if (v == null) return Reject(t, o, "target not found");
                    if (v.Phase != VehiclePhase.Approaching) return Reject(t, o, "target already in the junction");
                    sim.Alert(v, "palm stop");
                    if (Policy.IsHeld(v.Id)) return Reject(t, o, "already held");
                    if (!sim.CanStillStop(v)) return Reject(t, o, "too close to stop");
                    if (SelectedId == v.Id) ClearSelection(t, "palm stop");
                    var held = new string[Policy.Held.Length + 1]; Policy.Held.CopyTo(held, 0); held[held.Length - 1] = v.Id;
                    SetPolicy(Policy.Mode, Policy.StopAxis, Policy.ReleasedVehicle == v.Id ? null : Policy.ReleasedVehicle, t, o.Source, held);
                    Log(t, "palm_stop", v.Id, $"src={o.Source}"); break;
                }
                case OrderKind.GeneralStop:
                {
                    // A fresh raised arm is seen by every driver, distracted ones included (they still stop, never go).
                    int alerted = sim != null ? sim.AlertAll("general stop") : 0;
                    if (alerted > 0) Log(t, "general_stop_alert", null, $"alerted={alerted}");
                }
                    ClearSelection(t, "superseded by general stop");
                    SetPolicy(PolicyMode.GeneralStop, Policy.StopAxis, null, t, o.Source); break; // drops pending release
                case OrderKind.Directional:
                    ClearSelection(t, "superseded by directional order");
                    SetPolicy(PolicyMode.Directional, o.Axis, null, t, o.Source); break;
                case OrderKind.BodyAxis:
                    if (Policy.Mode != PolicyMode.Directional || Policy.StopAxis == o.Axis) return Reject(t, o, "body axis change without effect");
                    ClearSelection(t, "superseded by body turn");
                    SetPolicy(PolicyMode.Directional, o.Axis, null, t, o.Source); break;
                case OrderKind.Select:
                {
                    var v = sim?.Find(o.VehicleId);
                    if (v == null) return Reject(t, o, "target not found");
                    if (sim.LeadOf(v.From) != v) return Reject(t, o, "not the lead car");
                    if (v.Perceived.StateFor(v.From, v.Id) != ApproachState.Stop && Policy.StateFor(v.From, v.Id) != ApproachState.Stop)
                        return Reject(t, o, "target is not being held");
                    SelectedId = v.Id; SelectedAt = t; Log(t, "select", v.Id, $"src={o.Source}"); break;
                }
                case OrderKind.Beckon:
                {
                    if (SelectedId == null) return Reject(t, o, "beckon without a target");
                    string id = SelectedId; SelectedId = null; // one-shot
                    SetPolicy(Policy.Mode, Policy.StopAxis, id, t, o.Source, Without(Policy.Held, id));
                    Log(t, "release", id, $"src={o.Source}"); break;
                }
                case OrderKind.Expire:
                {
                    // An ambiguous target also cancels a release the driver has not yet used.
                    bool cancelRelease = o.Detail == "ambiguous hit" && Policy.ReleasedVehicle != null;
                    if (SelectedId == null && !cancelRelease) return false;
                    ClearSelection(t, o.Detail);
                    if (cancelRelease) { Log(t, "release_cancelled", Policy.ReleasedVehicle, o.Detail); SetPolicy(Policy.Mode, Policy.StopAxis, null, t, o.Source); }
                    return true; // not an order: keep LastOrder
                }
                default: return false;
            }
            LastOrder = o.ToString(); LastOrderSource = o.Source; LastRejection = "";
            return true;
        }

        bool Reject(double t, Order o, string why) { LastRejection = $"{o} rejected: {why}"; Log(t, "reject", o.VehicleId, LastRejection + $";src={o.Source}"); return false; }

        public void ClearSelection(double t, string why)
        { if (SelectedId != null) { Log(t, "selection_expired", SelectedId, why); SelectedId = null; } }

        public void ConsumeRelease(string id, double t)
        { if (Policy.ReleasedVehicle == id) { Policy = new LanePolicy(Policy.Mode, Policy.StopAxis, null, Policy.Version + 1, t, "release consumed", Policy.Held); Log(t, "release_consumed", id, ""); } }

        public void Tick(TrafficSim sim, double t)
        {
            // A targeted stop ends once its car is gone or past the line.
            foreach (var id in Policy.Held)
            {
                var hv = sim.Find(id);
                if (hv == null || hv.Phase != VehiclePhase.Approaching) { SetPolicy(Policy.Mode, Policy.StopAxis, Policy.ReleasedVehicle, t, "hold ended", Without(Policy.Held, id)); break; }
            }
            if (SelectedId == null) return;
            var v = sim.Find(SelectedId);
            if (v == null || v.Phase != VehiclePhase.Approaching) ClearSelection(t, "target vanished");
            else if (t - SelectedAt > SelectionTimeout) ClearSelection(t, "timeout");
        }

        public void Log(double t, string kind, string id, string detail) => Events.Add(new SimEvent { Time = t, Kind = kind, VehicleId = id, Detail = detail });
    }
}
