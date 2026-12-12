using System;

namespace RoadIncidents
{
    // All lengths in metres, all times in active simulation seconds. +Z is north.
    public enum Weather { Sunny, Cloudy, Fog, Rain, Snow }
    public enum Language { English, French, Dutch }
    public enum Approach { South, West, North, East }
    public enum Turn { Straight, Left, Right }
    public enum VehicleClass { Hatchback, Sedan, SUV, Van, BoxTruck, Ambulance }
    public enum Exercise { Distracted, EarlyRelease, Emergency }
    public enum Result { Running, Clear, DistractedCrash, EarlyReleaseCrash, EmergencyBlocked, Collision }
    [Flags] public enum InputEvent { None=0, Whistle=1, StopTarget=2, AllStop=4, Release=8, DirectPriority=16 }

    public struct VehicleSpec
    {
        public readonly double Length, Width, Height, MaxSpeed, Accel, Brake;
        public VehicleSpec(double l,double w,double h,double v,double a,double b)
        { Length=l; Width=w; Height=h; MaxSpeed=v; Accel=a; Brake=b; }
        public static VehicleSpec Get(VehicleClass kind)
        {
            switch(kind)
            {
                case VehicleClass.Sedan: return new VehicleSpec(4.8,1.86,1.48,11,2.7,5.4);
                case VehicleClass.SUV: return new VehicleSpec(5.2,2.05,1.95,9.5,2.1,4.7);
                case VehicleClass.Van: return new VehicleSpec(5.25,2.12,2.35,8.7,1.85,4.2);
                case VehicleClass.BoxTruck: return new VehicleSpec(12,2.52,3.8,7.8,1.3,3.3);
                case VehicleClass.Ambulance: return new VehicleSpec(6.7,2.35,2.95,12,2.7,4.8);
                default: return new VehicleSpec(4.2,1.8,1.45,10.5,3.3,5.3);
            }
        }
        // Sample once when spawning and hold this value until the vehicle is recycled.
        public double Cruise(double random01) { return MaxSpeed*(.72+.28*Math.Min(1,Math.Max(0,random01))); }
        public double StopDistance(double v,double reactionSeconds)
        { return v*Math.Max(0,reactionSeconds)+v*v/(2*Brake); }
    }

    public struct PoseXZ
    {
        public readonly double X,Z,Fx,Fz;
        public PoseXZ(double x,double z,double fx,double fz)
        { X=x;Z=z;Fx=fx;Fz=fz; }
        public double Yaw { get { return Math.Atan2(Fx,Fz)*180/Math.PI; } }
        public static PoseXZ FromYaw(double x,double z,double yaw)
        { double a=yaw*Math.PI/180;return new PoseXZ(x,z,Math.Sin(a),Math.Cos(a)); }
    }

    // Distance s increases monotonically. s=0 is the centre on a straight path.
    // On a bend s=-Entry begins the arc, followed by Arc metres, then the exit tangent.
    public struct Route
    {
        public readonly Approach From;
        public readonly Turn Direction;
        public readonly double Entry, Radius, Arc, Lane;
        public Route(Approach from,Turn turn,double lane=5.25,bool heavy=false)
        {
            From=from;Direction=turn;Lane=lane;
            // TrafficControlVR: right 11 m (was 13 / 15 heavy) and left 5 m (was 6.25) keep every class, the 12 m truck's tail swing
            // included, inside the city's 4 m-radius kerb corners and at least 1.9 m from the officer at the centre.
            Entry=turn==Turn.Left ? 5 : (turn==Turn.Right ? 11 : 0);
            Radius=turn==Turn.Left ? Entry+lane : (turn==Turn.Right ? Entry-lane : 0);
            if(lane<=0 || (turn!=Turn.Straight && Radius<=0))throw new ArgumentOutOfRangeException("lane");
            Arc=Radius*Math.PI/2;
        }
        public double ExitS(double exitDistance)
        { return Direction==Turn.Straight?exitDistance: -Entry+Arc+exitDistance-Entry; }
        public bool Blinking(double s,double tripSeconds)
        { return Direction!=Turn.Straight && s>=-36 && s<Arc-Entry && (tripSeconds%.72)<.36; }
        public PoseXZ At(double s)
        {
            double x=Lane,z=s,fx=0,fz=1;
            if(Direction!=Turn.Straight && s>=-Entry)
            {
                double d=s+Entry,sign=Direction==Turn.Right?1:-1;
                double a=Math.Min(d,Arc)/Radius;
                fx=sign*Math.Sin(a);fz=Math.Cos(a);
                x=Lane+sign*(Radius*(1-fz)+Math.Max(0,d-Arc));
                z=-Entry+Radius*Math.Sin(a);
            }
            switch(From)
            {
                case Approach.West: return new PoseXZ(z,-x,fz,-fx);
                case Approach.North: return new PoseXZ(-x,-z,-fx,-fz);
                case Approach.East: return new PoseXZ(-z,x,-fz,fx);
                default:return new PoseXZ(x,z,fx,fz);
            }
        }
    }

    public static class Contact
    {
        static double HalfExtent(PoseXZ p,VehicleSpec v,double ax,double az)
        { return .5*(v.Length*Math.Abs(p.Fx*ax+p.Fz*az)+v.Width*Math.Abs(p.Fz*ax-p.Fx*az)); }
        static bool Gap(PoseXZ a,VehicleSpec va,PoseXZ b,VehicleSpec vb,double ax,double az)
        { return Math.Abs((a.X-b.X)*ax+(a.Z-b.Z)*az)>HalfExtent(a,va,ax,az)+HalfExtent(b,vb,ax,az); }
        // Call at each integration substep, including vehicles already exiting.
        public static bool Touch(PoseXZ a,VehicleSpec va,PoseXZ b,VehicleSpec vb)
        {
            return !Gap(a,va,b,vb,a.Fx,a.Fz) && !Gap(a,va,b,vb,a.Fz,-a.Fx)
                && !Gap(a,va,b,vb,b.Fx,b.Fz) && !Gap(a,va,b,vb,b.Fz,-b.Fx);
        }
        public static Result Classify(bool actualContact,bool missedStop,bool prematureRelease)
        {
            if(!actualContact)return Result.Running;
            return missedStop?Result.DistractedCrash:(prematureRelease?Result.EarlyReleaseCrash:Result.Collision);
        }
    }

    // One instance per emergency vehicle. Reset when its trip ends, including pool reuse.
    public sealed class BlockedClock
    {
        public const double Limit=5.0;
        public double Seconds { get; private set; }
        public bool Expired { get { return Seconds>=Limit; } }
        public bool Tick(double dt,bool playing,bool blocked)
        {
            if(!playing || Expired)return Expired;
            if(!blocked)Seconds=0;
            else { Seconds+=Math.Max(0,dt); if(Seconds>=Limit-1e-8)Seconds=Limit; }
            return Expired;
        }
        public void Reset(){Seconds=0;}
    }

    public sealed class Trip
    {
        public readonly VehicleClass Kind;
        public readonly VehicleSpec Spec;
        public readonly Route Path;
        public double S {get;internal set;}
        public double Speed {get;internal set;}
        public PoseXZ Pose {get{return Path.At(S);}}
        public double Front {get{return S+Spec.Length/2;}}
        public double Rear {get{return S-Spec.Length/2;}}
        public bool Cleared {get{return Rear>=Path.ExitS(16.6);}}
        public Trip(VehicleClass kind,Approach approach,double s,double speed,Turn turn=Turn.Straight)
        { Kind=kind;Spec=VehicleSpec.Get(kind);Path=new Route(approach,turn,5.25,kind==VehicleClass.BoxTruck);S=s;Speed=speed; }
        internal void Drive(double dt,double target,bool brakeAtLine)
        {
            double gap=-16.6-Front;
            if(brakeAtLine && gap>=-1e-6)target=Math.Min(target,Math.Sqrt(Math.Max(0,2*Spec.Brake*gap)));
            double next=Speed+Math.Max(-Spec.Brake*dt,Math.Min(Spec.Accel*dt,target-Speed));
            double step=(Speed+next)*dt*.5;
            if(brakeAtLine && gap>=-1e-6 && step>=gap){step=Math.Max(0,gap);next=0;}
            S+=step;Speed=next;
        }
    }

    // Reproducible challenge pairs for training or tests. Only the two designated vehicles
    // use this model. Suspend the host spawner in a dedicated exercise.
    public sealed class Drill
    {
        public readonly Exercise Mode;
        public readonly Trip A,B;
        public readonly BlockedClock Wait=new BlockedClock();
        public Result Outcome {get;private set;}
        public double Elapsed {get;private set;}
        public bool Warned {get;private set;}
        public bool OthersHeld {get;private set;}
        public bool Priority {get;private set;}
        public bool Released {get;private set;}
        public bool Premature {get;private set;}
        public bool TooLate {get;private set;}
        public bool TruckClear {get{return B.Rear>7;}}
        double actionAt=double.PositiveInfinity;
        double holdAt=double.PositiveInfinity;
        bool bCommitted;
        double accumulator;
        const double Step=.01, Reaction=.55;
        public Drill(Exercise mode)
        {
            Mode=mode;
            if(mode==Exercise.Distracted)
            {
                A=new Trip(VehicleClass.Hatchback,Approach.South,-65,10.5);
                B=new Trip(VehicleClass.BoxTruck,Approach.East,-32.8,4.2);
            }
            else if(mode==Exercise.EarlyRelease)
            {
                A=new Trip(VehicleClass.Hatchback,Approach.South,-18.7,0);
                B=new Trip(VehicleClass.BoxTruck,Approach.East,-12,2.45);
            }
            else
            {
                A=new Trip(VehicleClass.Ambulance,Approach.South,-30,6.8);
                B=new Trip(VehicleClass.Sedan,Approach.East,-57,5.1);
            }
        }
        public void Act(InputEvent e)
        {
            if(Outcome!=Result.Running)return;
            if(Mode==Exercise.Distracted && !Warned && (e&(InputEvent.Whistle|InputEvent.StopTarget|InputEvent.AllStop))!=0)
            {
                if(-16.6-A.Front+1e-6>=A.Spec.StopDistance(A.Speed,Reaction))
                { Warned=true;actionAt=Elapsed+Reaction; }
                else TooLate=true;
            }
            if(Mode==Exercise.EarlyRelease && !Released && (e&InputEvent.Release)!=0)
            {Released=true;Premature=!TruckClear;actionAt=Elapsed+Reaction;}
            if(Mode==Exercise.Emergency)
            {
                if(!OthersHeld && (e&(InputEvent.AllStop|InputEvent.DirectPriority))!=0)
                {
                    OthersHeld=true;holdAt=Elapsed+Reaction;
                    bCommitted=-16.6-B.Front<B.Spec.StopDistance(B.Speed,Reaction);
                }
                if(OthersHeld && !Priority && (e&(InputEvent.Release|InputEvent.DirectPriority))!=0)
                { Priority=true;actionAt=Elapsed+Reaction; }
            }
        }
        public void Advance(double activeSeconds,bool paused=false)
        {
            if(paused || Outcome!=Result.Running || activeSeconds<=0 || double.IsNaN(activeSeconds) || double.IsInfinity(activeSeconds))return;
            accumulator+=activeSeconds;
            while(accumulator+1e-10>=Step && Outcome==Result.Running)
            {
                accumulator-=Step;
                Tick();
            }
        }
        void Tick()
        {
            bool waitingBefore=A.Speed<=.05;
            switch(Mode)
            {
                case Exercise.Distracted:
                    A.Drive(Step,10.5,Warned && Elapsed+1e-8>=actionAt);
                    B.Drive(Step,4.2,false);
                    break;
                case Exercise.EarlyRelease:
                    if(Elapsed+1e-8>=actionAt)A.Drive(Step,9,false);
                    B.Drive(Step,2.45,false);
                    break;
                case Exercise.Emergency:
                    bool canGo=Priority && Elapsed+1e-8>=actionAt && (!bCommitted || TruckClear);
                    A.Drive(Step,canGo?11:6.8,!canGo);
                    B.Drive(Step,5.1,OthersHeld && !bCommitted && Elapsed+1e-8>=holdAt);
                    Wait.Tick(Step,true,waitingBefore && A.Speed<=.05 && !canGo && !A.Cleared);
                    break;
            }
            Elapsed+=Step;
            Outcome=Contact.Classify(Contact.Touch(A.Pose,A.Spec,B.Pose,B.Spec),
                Mode==Exercise.Distracted && !Warned,Mode==Exercise.EarlyRelease && Premature);
            if(Outcome!=Result.Running)return;
            if(Wait.Expired){Outcome=Result.EmergencyBlocked;return;}
            if(Mode==Exercise.Distracted ? (Warned && B.Cleared && A.Speed<.01) : A.Cleared)Outcome=Result.Clear;
        }
    }
}
