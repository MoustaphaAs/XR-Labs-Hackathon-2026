using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace TrafficDemo
{
    // One tick of the whole demo: pose frame -> recognizer -> controller -> traffic. Used by the scene and the tests.
    public sealed class DemoPipeline
    {
        public readonly TrafficSim Sim;
        public readonly TrafficController Control;
        public readonly GestureRecognizer Recognizer;
        public readonly SyntheticBody Synth;

        public DemoPipeline(SimConfig cfg, GestureConfig g, Calibration cal = null)
        {
            Control = new TrafficController { SelectionTimeout = cfg.selectionTimeout };
            Sim = new TrafficSim(cfg, Control);
            Recognizer = new GestureRecognizer { Cfg = g ?? new GestureConfig() };
            if (cal != null) Recognizer.Cal = cal;
            Recognizer.ResetState(Recognizer.Cal.forwardYaw);
            Synth = new SyntheticBody { Cal = Recognizer.Cal };
        }

        public List<(Order order, bool accepted)> Step(float dt, BodyFrame f, bool recognize = true)
        {
            var result = new List<(Order, bool)>();
            if (recognize)
                foreach (var o in Recognizer.Update(f, Query, TravelOf, Control.SelectedId))
                    result.Add((o, Control.Apply(o, f.Time, Sim)));
            Sim.Step(dt);
            return result;
        }

        // Rehearsal tick: the synthetic body stands in for the headset.
        public List<(Order order, bool accepted)> StepSynthetic(float dt) => Step(dt, Synth.Frame(Sim.Time + dt));

        public List<string> Query(Vector3 origin, Vector3 dir) => Sim.HitTest(origin, dir).Select(v => v.Id).ToList();
        public Vector3? TravelOf(string id) { var v = Sim.Find(id); return v == null ? (Vector3?)null : Compass.TravelDir(v.From); }

        // Synthetic officer looks at and points the right index finger at a car.
        public void PointAt(Vehicle target)
        {
            Synth.PointTarget = Sim.CenterPosition(target) + Vector3.up * 0.75f;
            Synth.Right = SynthArm.Point;
            Synth.HeadYawOffset = Mathf.DeltaAngle(Synth.BodyYaw, Compass.YawOf(GestureRecognizer.Flat(Synth.PointTarget)));
        }

        // Synthetic officer shows an open palm (fingers up) to a car, arm out, looking at it.
        public void PalmAt(Vehicle target, bool left = false)
        {
            Synth.PalmTarget = Sim.CenterPosition(target) + Vector3.up * 0.75f;
            if (left) Synth.Left = SynthArm.Palm; else Synth.Right = SynthArm.Palm;
            Synth.HeadYawOffset = Mathf.DeltaAngle(Synth.BodyYaw, Compass.YawOf(GestureRecognizer.Flat(Synth.PalmTarget)));
        }

        public void Beckon()
        {
            var v = Control.SelectedId != null ? Sim.Find(Control.SelectedId) : null;
            if (v != null) Synth.BeckonTravel = Compass.TravelDir(v.From);
            Synth.Right = SynthArm.Beckon; Synth.BeckonStart = Sim.Time;
        }
    }
}
