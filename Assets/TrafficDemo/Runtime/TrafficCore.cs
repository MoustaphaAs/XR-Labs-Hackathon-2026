using System;
using System.Collections.Generic;
using UnityEngine;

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

        public LanePolicy(PolicyMode mode, Axis stopAxis, string released, int version, double acceptedAt, string source)
        { Mode = mode; StopAxis = stopAxis; ReleasedVehicle = released; Version = version; AcceptedAt = acceptedAt; Source = source; }

        public static readonly LanePolicy Initial = new LanePolicy(PolicyMode.Normal, Axis.NorthSouth, null, 0, 0, "start");

        public ApproachState StateFor(Approach a, string vehicleId = null)
        {
            if (vehicleId != null && vehicleId == ReleasedVehicle) return ApproachState.MayDrive;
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
        } + (ReleasedVehicle != null ? $" + release {ReleasedVehicle}" : "");
    }

    public enum OrderKind { None, GeneralStop, Directional, BodyAxis, Select, Beckon, Normal, Expire }

    public struct Order
    {
        public OrderKind Kind; public Axis Axis; public string VehicleId; public string Source; public string Detail;
        public static Order Of(OrderKind k, string src, Axis axis = Axis.NorthSouth, string id = null) => new Order { Kind = k, Source = src, Axis = axis, VehicleId = id };
        public override string ToString() => Kind switch
        {
            OrderKind.Directional => $"Directional(facing {(Axis == Axis.NorthSouth ? "N/S" : "E/W")})",
            OrderKind.BodyAxis => $"BodyAxis({(Axis == Axis.NorthSouth ? "N/S" : "E/W")})",
            OrderKind.Select => $"Select({VehicleId})",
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
    }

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
    }

    public struct SimEvent { public double Time; public string Kind; public string VehicleId; public string Detail; }

    // Deterministic, engine-free traffic model. Straight-through movements only.
    public sealed class TrafficSim
    {
        public readonly SimConfig Cfg;
        public readonly List<Vehicle> Vehicles = new List<Vehicle>();
        public readonly TrafficController Control;
        public double Time;
        public readonly List<SimEvent> Events = new List<SimEvent>();
        readonly int[] spawnCount = new int[4];

        public TrafficSim(SimConfig cfg, TrafficController control) { Cfg = cfg; Control = control; }

        public float StopLineS => Cfg.spawnDistance - Cfg.boxHalf - Cfg.crosswalkWidth - Cfg.stopLineGap;
        public float CrosswalkStartS => Cfg.spawnDistance - Cfg.boxHalf - Cfg.crosswalkWidth;
        public float DespawnS => Cfg.spawnDistance + Cfg.exitDistance;
        public float BoxEntryS => Cfg.spawnDistance - Cfg.boxHalf;
        public float BoxExitS(Vehicle v) => Cfg.spawnDistance + Cfg.boxHalf + v.Length;
        public float DistToStopLine(Vehicle v) => StopLineS - v.S;

        public Vehicle Spawn(Approach from, int model = 0, float length = 4.3f, float startOffset = 0f, float speed = -1f)
        {
            var v = new Vehicle
            {
                Id = $"{from.ToString()[0]}{++spawnCount[(int)from]}", From = from, Model = model, Length = length,
                S = startOffset, Speed = speed < 0 ? Cfg.cruiseSpeed : speed, Perceived = Control.Policy
            };
            Vehicles.Add(v);
            Log("spawn", v.Id, $"from={from} s={startOffset:0.0}");
            return v;
        }

        public Vector3 WorldPosition(Vehicle v, float sOffset = 0f)
        {
            Vector3 travel = Compass.TravelDir(v.From);
            Vector3 right = new Vector3(travel.z, 0, -travel.x);
            Vector3 start = -travel * Cfg.spawnDistance + right * Cfg.laneOffset;
            return start + travel * (v.S + sOffset);
        }
        public Vector3 CenterPosition(Vehicle v) => WorldPosition(v, -v.Length * 0.5f);

        public Vehicle LeadOf(Approach a)
        {
            Vehicle best = null;
            foreach (var v in Vehicles) if (v.From == a && v.Phase == VehiclePhase.Approaching && (best == null || v.S > best.S)) best = v;
            return best;
        }

        public Vehicle Find(string id) { foreach (var v in Vehicles) if (v.Id == id) return v; return null; }

        bool PathOccupiedAgainst(Vehicle me)
        {
            float myGap = BoxEntryS - me.S;
            foreach (var o in Vehicles)
            {
                if (o == me || Compass.AxisOf(o.From) == Compass.AxisOf(me.From)) continue;
                if (o.Phase == VehiclePhase.Entered) return true;
                // A crossing car already committed to entering (moving, not braking, inside its stopping distance) that arrives first.
                if (o.Phase == VehiclePhase.Approaching && o.Speed > 1f && !o.Braking)
                {
                    float gap = BoxEntryS - o.S;
                    if (gap < o.Speed * o.Speed / (2f * Cfg.comfortDecel) + 1f && gap < myGap) return true;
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
            if (LongWaiter(me) && CanStopAtLine(r) && !(LongWaiter(r) && r.WaitingSince <= me.WaitingSince)) return false; // courtesy
            return true;
        }

        // Starvation guard: under priority to the right a steady stream on the right would block a road forever.
        // The longest-waiting lead car goes once the car on its right can still stop comfortably; that car then lets it pass.
        bool LongWaiter(Vehicle v) => v != null && v.WaitingSince >= 0 && Time - v.WaitingSince > Cfg.maxYieldWait;
        // Firmer than comfort braking, so a car that started to give way does not lose the ability one step later and drive on.
        bool CanStopAtLine(Vehicle v) => v.Phase == VehiclePhase.Approaching && !v.NoReturn && DistToStopLine(v) >= v.Speed * v.Speed / (Cfg.comfortDecel + Cfg.maxDecel);
        string CourtesyHold(Vehicle v)
        {
            var l = LeadOf(Compass.LeftOf(v.From));
            if (l == null || v != LeadOf(v.From) || !LongWaiter(l) || !CanStopAtLine(v)) return null;
            if (l.Perceived.StateFor(l.From, l.Id) != ApproachState.Yield) return null;
            if (LongWaiter(v) && v.WaitingSince <= l.WaitingSince) return null;
            return $"lets {l.Id} go (waited {Time - l.WaitingSince:0} s)";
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
            var st = v.Perceived.StateFor(v.From, v.Id);
            if (st == ApproachState.Stop)
                return v.Perceived.Mode == PolicyMode.GeneralStop ? "general stop" : "officer: chest/back faces this road";
            if (PathOccupiedAgainst(v)) return "conflicting traffic in junction";
            if (st == ApproachState.Yield && RightHasPriority(v)) return $"yield to {Compass.RightOf(v.From)} (priority to the right)";
            if (st == ApproachState.Yield) return CourtesyHold(v);
            return null;
        }

        public void Step(float dt)
        {
            Time += dt;
            var policy = Control.Policy;
            foreach (var v in Vehicles)
            {
                if (v.Phase == VehiclePhase.Cleared) continue;
                if (v.Pending == null ? v.Perceived.Version != policy.Version : v.Pending.Version != policy.Version)
                {
                    // New order: driver acts after the reaction delay. Point of no return evaluated now.
                    v.Pending = policy; v.ReactAt = Time + Cfg.reactionDelay;
                    if (v.Phase == VehiclePhase.Approaching && policy.StateFor(v.From, v.Id) == ApproachState.Stop
                        && v.Perceived.StateFor(v.From, v.Id) != ApproachState.Stop)
                    {
                        float need = v.Speed * Cfg.reactionDelay + v.Speed * v.Speed / (2f * Cfg.maxDecel);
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
                Vehicle leader = (i > 0 && Vehicles[i - 1].From == v.From) ? Vehicles[i - 1] : null;
                if (leader != null)
                {
                    float behind = leader.S - leader.Length - Cfg.minGap;
                    if (behind < stopAt) { stopAt = behind; why = $"queued behind {leader.Id}"; }
                }
                float dist = stopAt - v.S;
                float vTarget = stopAt == float.MaxValue ? Cfg.cruiseSpeed : Mathf.Min(Cfg.cruiseSpeed, Mathf.Sqrt(2f * Cfg.comfortDecel * Mathf.Max(0f, dist - 0.05f)));
                bool wasBraking = v.Braking;
                if (v.Speed > vTarget + 0.01f) { v.Speed = Mathf.Max(vTarget, v.Speed - Cfg.maxDecel * dt); v.Braking = true; }
                else { v.Speed = Mathf.Min(vTarget, v.Speed + Cfg.accel * dt); v.Braking = false; }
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
                    Log("enter", v.Id, $"policy={v.Perceived.Describe()};no_return={v.NoReturn}");
                    if (v.Id == Control.Policy.ReleasedVehicle) Control.ConsumeRelease(v.Id, Time);
                }
                if (v.Phase == VehiclePhase.Entered && v.S >= BoxExitS(v)) { v.Phase = VehiclePhase.Cleared; Log("clear", v.Id, ""); }
            }
            // Cleared cars drive on down the exit road and are removed out of view.
            foreach (var v in Vehicles) if (v.Phase == VehiclePhase.Cleared && v.S > DespawnS) Log("despawn", v.Id, $"s={v.S:0.0}");
            Vehicles.RemoveAll(v => v.Phase == VehiclePhase.Cleared && v.S > DespawnS);
            Control.Tick(this, Time);
        }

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

        void SetPolicy(PolicyMode m, Axis axis, string released, double t, string src)
        { Policy = new LanePolicy(m, axis, released, Policy.Version + 1, t, src); Log(t, "policy", null, Policy.Describe() + $";src={src}"); }

        public bool Apply(Order o, double t, TrafficSim sim)
        {
            switch (o.Kind)
            {
                case OrderKind.Normal:
                    ClearSelection(t, "reset"); SetPolicy(PolicyMode.Normal, Policy.StopAxis, null, t, o.Source); break;
                case OrderKind.GeneralStop:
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
                    SetPolicy(Policy.Mode, Policy.StopAxis, id, t, o.Source);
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
        { if (Policy.ReleasedVehicle == id) { Policy = new LanePolicy(Policy.Mode, Policy.StopAxis, null, Policy.Version + 1, t, "release consumed"); Log(t, "release_consumed", id, ""); } }

        public void Tick(TrafficSim sim, double t)
        {
            if (SelectedId == null) return;
            var v = sim.Find(SelectedId);
            if (v == null || v.Phase != VehiclePhase.Approaching) ClearSelection(t, "target vanished");
            else if (t - SelectedAt > SelectionTimeout) ClearSelection(t, "timeout");
        }

        public void Log(double t, string kind, string id, string detail) => Events.Add(new SimEvent { Time = t, Kind = kind, VehicleId = id, Detail = detail });
    }
}
