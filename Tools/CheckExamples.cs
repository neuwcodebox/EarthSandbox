using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

// Compare the same ongoing experiment using a preset and direct tool inputs.
public static class CheckExamples
{
    static SandboxGame Game => Object.FindAnyObjectByType<SandboxGame>();
    static void Require(bool ok,string message)
    {
        if (!ok) throw new Exception(message);
    }
    static SandboxGame Reset(int seed=1729)
    {
        var g=Game;
        g.Hud.Close();
        var options=WorldOptions.Default;
        options.Seed=seed;
        g.Generate(options);
        g.Clock.Pause(true);
        return g;
    }
    struct Part
    {
        public Vector3 Position,Velocity,Size,Crack;
        public Quaternion Rotation;
        public bool Removed;
        public Fixing Support;
        public float Kelvins,Char,Burn,Damage,Moisture;
        public Piece.Stain Wet;
    }
    sealed class State
    {
        public readonly long Tick;
        public readonly int Signals,Smoke,Heated,Entry,Flight,Crossed,Marks,Burning,Airborne,Working;
        public readonly float Cover;
        public readonly double Volume,Occupied,HeatWater;
        public readonly float[] Ground,Bed,Foam,Layer;
        public readonly Column[] Columns;
        public readonly byte[] Damp;
        public readonly int[] Runoff;
        public readonly Part[] Pieces;
        public readonly Signal[] Events;
        public readonly Reading? Gauge;
        public readonly WeatherState Weather;
        public readonly Vector3[] Drift;
        public readonly long Last;

        public State(Experiment w)
        {
            Tick=w.Tick;
            Cover=w.Forest.Cover;
            Ground=w.Basin.Ground.ToArray();
            Bed=w.Basin.Water.Bed.ToArray();
            Damp=w.Basin.BankWetness.ToArray();
            Runoff=new int[Damp.Length];
            for (int i=0;i<Runoff.Length;i++) Runoff[i]=w.Weather.Roofs.Outlet(i);
            Columns=w.Basin.Water.Cells.ToArray();
            Foam=w.Aeration.Foam.ToArray();
            Layer=w.Sediment.LayerDepth.ToArray();
            Volume=w.Basin.Water.Volume();
            Occupied=w.Dynamics.Water.Displacement;
            HeatWater=w.Thermal.HeldWater;
            Smoke=w.Thermal.Smoke.Count;
            Heated=w.Thermal.Heated.Count;
            Marks=w.Thermal.Marks.Count;
            Burning=w.Thermal.Burning;
            Entry=w.Entry.Struck;
            Flight=w.Entry.Path.WakeCount;
            Crossed=w.Entry.Crossed;
            Airborne=w.Entry.Path.Active.Count;
            Working=w.Entry.Working;
            Weather=w.Weather.State;
            Gauge=w.Gauges[0]?.Latest;
            Last=w.Gauges[0]?.End??-1;
            Signals=w.Events.Count;
            Events=new Signal[Signals-w.Events.First];
            Drift=new Vector3[Events.Length];
            for (int i=w.Events.First;i<Signals;i++)
            {
                Events[i-w.Events.First]=w.Events[i];
                Drift[i-w.Events.First]=w.Weather.Drift(w.Events[i]);
            }
            Pieces=new Part[w.Pieces.Count];
            for (int i=0;i<Pieces.Length;i++)
            {
                var p=w.Pieces[i];
                Pieces[i]=new Part {Position=p.Position,Rotation=p.Rotation,Support=p.Support,
                    Removed=p.Removed,Size=p.Size,Kelvins=p.Temperature,Char=p.Char,Burn=p.Heat.Flame,Damage=p.Damage,Moisture=p.Moisture,Crack=p.PaneCrack,Wet=p.Damp,
                    Velocity=p.Mobile?p.Body.linearVelocity:default};
            }
        }

        public void Check(Experiment w)
        {
            if (Tick!=w.Tick || w.Events.Count!=Signals) throw new Exception($"time/events {Tick} / {w.Tick} : {Signals} / {w.Events.Count}");
            if (w.Forest.Cover!=Cover || !Weather.Equals(w.Weather.State)) throw new Exception("forest/weather "+Tick);
            if (w.Thermal.Burning!=Burning || w.Thermal.Smoke.Count!=Smoke || w.Thermal.Heated.Count!=Heated ||
                w.Thermal.Marks.Count!=Marks || w.Thermal.HeldWater!=HeatWater) throw new Exception("heat "+Tick);
            if (Entry!=w.Entry.Struck || Flight!=w.Entry.Path.WakeCount || Crossed!=w.Entry.Crossed ||
                Airborne!=w.Entry.Path.Active.Count || Working!=w.Entry.Working) throw new Exception("flight "+Tick);
            if (Last!=(w.Gauges[0]?.End??-1) || !Nullable.Equals(Gauge,w.Gauges[0]?.Latest)) throw new Exception("gauge "+Tick);
            if (Occupied!=w.Dynamics.Water.Displacement) throw new Exception("displacement "+Tick);
            for (int i=0;i<Events.Length;i++)
            {
                var a=Events[i];
                var b=w.Events[i+w.Events.First];
                if (!a.Travel.Equals(b.Travel) || !Drift[i].Equals(w.Weather.Drift(b)))
                    throw new Exception($"airborne motion {Tick}, {i} expected {Drift[i]:F5}, saw {w.Weather.Drift(b):F5}");
                if (a.Kind!=b.Kind || a.Tick!=b.Tick || a.Source!=b.Source || !a.At.Equals(b.At) || a.Time!=b.Time)
                    throw new Exception($"signal {Tick}:{i}");
            }
            for (int i=0;i<Pieces.Length;i++)
            {
                var a=Pieces[i];
                var b=w.Pieces[i];
                if (a.Removed!=b.Removed || b.Removed==b.Node.gameObject.activeSelf ||
                    a.Support!=b.Support || a.Size!=b.Size || a.Kelvins!=b.Temperature || a.Char!=b.Char || a.Burn!=b.Heat.Flame ||
                    a.Damage!=b.Damage || a.Moisture!=b.Moisture || a.Crack!=b.PaneCrack || !a.Wet.Equals(b.Damp) || Vector3.Distance(a.Position,b.Position)>.0001f ||
                    Mathf.Abs(Quaternion.Dot(a.Rotation,b.Rotation))<.999998f)
                    throw new Exception($"pose {Tick} #{i}/{b.Kind} {a.Removed}/{b.Removed} {a.Support}/{b.Support} {a.Position:F4}/{b.Position:F4} heat {a.Kelvins}/{b.Temperature}, damage {a.Damage}/{b.Damage}");
                if (!b.Removed && a.Support==Fixing.Free &&
                    (!b.Mobile || Vector3.Distance(a.Velocity,b.Body.linearVelocity)>.0005f))
                    throw new Exception("velocity "+Tick+" #"+i);
            }
            for (int i=Pieces.Length;i<w.Pieces.Count;i++)
                if (!w.Pieces[i].Removed || w.Pieces[i].Node.gameObject.activeSelf) throw new Exception("future fragment "+i);
            float max=0;
            var basin=w.Basin;
            for (int i=0;i<Ground.Length;i++)
                if (basin.Ground[i]!=Ground[i]) throw new Exception($"ground {Tick} #{i}");
            for (int i=0;i<Columns.Length;i++)
            {
                if (Runoff[i]!=w.Weather.Roofs.Outlet(i)) throw new Exception($"roof outlet {Tick} #{i}");
                if (Damp[i]!=basin.BankWetness[i]) throw new Exception($"bank {Tick} #{i}");
                if (Bed[i]!=basin.Water.Bed[i]) throw new Exception($"bed {Tick} #{i}");
                var a=Columns[i];
                var v=basin.Water.Cells[i];
                float q=Mathf.Max(Mathf.Abs(a.X-v.X),Mathf.Abs(a.Z-v.Z));
                float s=Mathf.Abs(a.Silt-v.Silt);
                float foam=Mathf.Abs(w.Aeration.Foam[i]-Foam[i]);
                float layer=Mathf.Abs(w.Sediment.LayerDepth[i]-Layer[i]);
                if (!float.IsFinite(q+s+foam+layer) || q>(0) || s>(0) ||
                    foam>(0) || layer>(0) || (a.Depth>.029f)!=(v.Depth>.029f))
                    throw new Exception($"column {Tick} #{i} flux={q} suspended={s} foam={foam} layer={layer}");
                max=Mathf.Max(max,Mathf.Abs(v.Depth-a.Depth));
            }
            if (!float.IsFinite(max) || max>(0)) throw new Exception($"water {Tick} max {max:E4}");
            if (Volume!=basin.Water.Volume()) throw new Exception("volume "+Tick);
        }
    }

    // Re-apply only accepted tool commands in a fresh world while looking
    // away. Gauges are observations, so recreate their initial positions.
    public static async Task<string> Direct(int seed)
    {
        var result=new StringBuilder();
        foreach (Example example in Enum.GetValues(typeof(Example)))
        {
            int end=example switch {
                Example.Entry=>786, Example.Rockfall=>432, Example.Flood=>495, Example.Wildfire=>525,
                Example.Storm=>380, Example.Immersion=>256, _=>288
            };
            var g=Reset(seed);
            var w=g.World;
            Examples.Begin(g,example);
            var inputs=w.Actions.Queued.ToArray();
            Require(inputs.Length>0,"Empty preset");
            var gauges=new List<(Vector3,Vector3)>();
            for (int k=0;k<Instruments.Slots;k++)
                if (w.Gauges[k] is Station m) gauges.Add((m.Anchor,m.Right));
            var extra=new Intervention(Tool.Dig,w.Basin.Outlet+Vector3.right*3.73f,2.08f,1.08f);
            var first=new Dictionary<int,State>();
            int intervene=end/2;
            for (int i=1;i<=end;i++)
            {
                if (i==intervene) Require(w.Actions.Submit(extra),"additional cut");
                g.AdvanceOne();
                if (i==1 || i==intervene-1 || i==intervene+2 || i==end) first.Add(i,new State(w));
                if (i%63==0) await Task.Yield();
            }
            g=Reset(seed);
            w=g.World;
            g.Eye.Visit(w,Lookout.Aerial);
            foreach (var m in gauges) w.Gauges.Place(w,m.Item1,m.Item2);
            for (int i=1;i<=end;i++)
            {
                if (i==1)
                    foreach (var command in inputs) Require(w.Actions.Submit(command),"manual input");
                if (i==intervene) Require(w.Actions.Submit(extra),"additional cut");
                g.AdvanceOne();
                if (first.TryGetValue(i,out var test))
                {
                    try { test.Check(w); }
                    catch (Exception ex) { throw new Exception($"{seed} {example} at {i}: {ex.Message}"); }
                }
                if (i%59==0) await Task.Yield();
            }
            result.AppendLine($"{seed} {example} 1..{end} {inputs.Length+1} inputs, cut {intervene}, {w.Events.Count} events, {w.Pieces.Count} IDs, {first.Count} checks");
            File.WriteAllText("Artifacts/Direct"+seed+".txt",result.ToString());
        }
        return result.ToString();
    }
}
