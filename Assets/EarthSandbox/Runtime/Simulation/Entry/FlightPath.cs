using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;
using static System.Math;

namespace EarthSandbox
{
    public enum Arrival { Split, Dispersed, Water, Ground, Outside }

    public readonly struct Crossing
    {
        public readonly Flight Body;
        public readonly Arrival Kind;
        public readonly Vector3 At;
        public readonly double Time;
        public Crossing(in Flight flight,Arrival kind,Vector3 at)
        {
            Body=flight;
            Kind=kind;
            At=at;
            Time=flight.Born+flight.Age;
        }
    }

    public struct TrainPoint
    {
        public Vector3 Position, Wind;
        public float Time, Width, Light;
    }

    public struct Condensation
    {
        public TrainPoint A,B;
        public int Body;
    }

    /// <summary>One time step may contain an entire pass through the local basin.
    /// Split it at each change of medium, without spending the remaining time twice.</summary>
    public sealed class FlightPath
    {
        public const int Capacity=24, Length=8192;
        readonly Basin basin;
        readonly Weather weather;
        readonly List<Flight> active=new List<Flight>(Capacity*5);
        readonly List<Crossing> changes=new List<Crossing>();
        readonly Condensation[] wake=new Condensation[Length];
        int id;
        public int Launched { get; private set; }
        public int Heads { get; private set; }
        public int WakeCount { get; private set; }
        public int First => Max(0,WakeCount-Length);
        public Condensation Wake(int index) => wake[index%Length];
        public IReadOnlyList<Flight> Active => active;
        public IReadOnlyList<Crossing> Changes => changes;
        public double Initial, Entrained, Landed, Departed, AirWork, WaterWork;
        public double Orbiting
        {
            get
            {
                double mass=0;
                foreach (var f in active) mass+=f.Mass;
                return mass;
            }
        }
        public double Error => Initial-Entrained-Landed-Departed-Orbiting;

        public FlightPath(Basin basin,Weather weather)
        {
            this.basin=basin;
            this.weather=weather;
        }

        public void Launch(Intervention aim,double time)
        {
            var f=Flight.Sight(aim,weather);
            f.Number=++id;
            f.Born=time;
            Initial+=f.Mass;
            active.Add(f);
            Launched++;
            Heads++;
        }

        public void Step(double until)
        {
            changes.Clear();
            for (int i=0;i<active.Count;i++)
            {
                var f=active[i];
                if (Trace(ref f,until)) active[i]=f;
                else
                {
                    if (f.Primary) Heads--;
                    active.RemoveAt(i--);
                }
            }
            if (changes.Count>1) changes.Sort((a,b)=>a.Time.CompareTo(b.Time));
        }

        void Transfer(in Flight f,Arrival kind,Vector3 at) => changes.Add(new Crossing(f,kind,at));

        // Distance to the first interface under the leading face. Away from the catchment
        // there is no virtual collision surface at the edge of the editable tiles.
        bool Intersects(in Flight f,out bool wet,out Vector3 at)
        {
            at=f.Position;
            wet=false;
            if (at.y>210 || !Basin.Contains(at.x,at.z)) return false;
            SurfaceSample s=basin.Sample(at);
            wet=!f.Submerged && s.HasSurface;
            at.y=wet ? s.Level : s.Level-s.Depth;
            return f.Centre.y-f.Radius<=at.y;
        }

        bool Trace(ref Flight f,double until)
        {
            var start=f;
            double remaining=until-f.Born-f.Age;
            while (remaining>1e-10)
            {
                var p=f.Position;
                double speed=f.Speed;
                // Reach a fine integration interval before crossing into the editable prism.
                double space=Max(p.y-210,Max(Abs(p.x),Abs(p.z))-Basin.Radius);
                double interval=Min(135,Max(f.Submerged ? .077 : .21,space*.84));
                double step=Min(remaining,interval/Max(.5,speed));
                Vector3 wind=f.Submerged ? basin.Sample(p).Current : weather.WindAt(p);
                var next=f;
                next.AdvanceToChange(ref step,wind);
                bool hit=Intersects(next,out bool water,out Vector3 contact);
                if (hit)
                {
                    double lo=0,hi=step;
                    for (int j=0;j<14;j++)
                    {
                        double m=(lo+hi)*.5;
                        var probe=f;
                        probe.Advance(m,wind);
                        if (Intersects(probe,out _,out _)) hi=m;
                        else lo=m;
                    }
                    step=hi;
                    next=f;
                    next.Advance(step,wind);
                    Intersects(next,out water,out contact);
                }

                double mass=f.Mass-next.Mass;
                Entrained+=mass;
                if (f.Submerged) WaterWork+=next.Work-f.Work;
                else AirWork+=next.Work-f.Work;
                f=next;
                remaining-=step;
                if (f.Mass<=Flight.Dust)
                {
                    Entrained+=f.Mass;
                    if (f.Submerged) WaterWork+=f.Energy;
                    else AirWork+=f.Energy;
                    Deposit(start,ref f);
                    Transfer(f,Arrival.Dispersed,f.Position);
                    return false;
                }
                if (hit)
                {
                    Deposit(start,ref f);
                    if (!water)
                    {
                        Landed+=f.Mass;
                        Transfer(f,Arrival.Ground,contact);
                        return false;
                    }
                    Transfer(f,Arrival.Water,contact);
                    f.Submerged=true;
                    start=f;
                }
                else if (f.CanBreak)
                {
                    Deposit(start,ref f);
                    Transfer(f,Arrival.Split,f.Position);
                    double chip=f.Shed();
                    active.Add(f.Chip(chip,++id,1));
                    active.Add(f.Chip(chip,++id,-1));
                    start=f;
                }
                if (f.Centre.y< -90 || f.Height>Flight.Top+1000)
                {
                    Departed+=f.Mass;
                    Deposit(start,ref f);
                    Transfer(f,Arrival.Outside,f.Position);
                    return false;
                }
            }
            Deposit(start,ref f);
            return true;
        }

        // Proxy for the optical response of the compressed gas. Cool falling stones
        // don't keep drawing a bright train after deceleration.
        public static float Luminosity(double power,double speed) =>
            Mathf.Clamp01((float)(Log10(Max(1,power))-7.3)*.23f)*
            Mathf.SmoothStep(0,1,Mathf.InverseLerp(1200,3700,(float)speed));

        void Deposit(in Flight a,ref Flight b)
        {
            if (a.Submerged) return;
            double dt=b.Age-a.Age;
            if (dt<1e-8) return;
            float glow=Luminosity((b.Work-a.Work)/dt,(a.Speed+b.Speed)*.5);
            if (glow<.001f) return;
            // A fragment may move hundreds of metres in one step. Reuse
            // the same parcel at a join, including the wind at release.
            float start=(float)(a.Born+a.Age);
            var previous=a.LastWake>First ? Wake(a.LastWake-1) : default;
            var left=previous.Body==a.Number && previous.B.Time==start ? previous.B :
                new TrainPoint { Position=a.Position,Time=start,Wind=weather.WindAt(a.Position),
                    Width=(float)a.Radius,Light=glow };
            var right=new TrainPoint { Position=b.Position,Time=(float)(b.Born+b.Age),
                Wind=weather.WindAt(b.Position),Width=(float)b.Radius,Light=glow };
            wake[WakeCount++%Length]=new Condensation { A=left,B=right,Body=b.Number };
            b.LastWake=WakeCount;
        }

        internal void Record(RecordBuffer r)
        {
            id=r.Value(id);
            Launched=r.Value(Launched);
            Heads=r.Value(Heads);
            Initial=r.Value(Initial);
            Entrained=r.Value(Entrained);
            Landed=r.Value(Landed);
            Departed=r.Value(Departed);
            AirWork=r.Value(AirWork);
            WaterWork=r.Value(WaterWork);
            r.Items(active);
            r.Items(changes);
            int previous=r.Write ? r.Wake : WakeCount;
            WakeCount=r.Value(WakeCount);
            r.Ring(wake,r.Key ? First : Max(First,previous),WakeCount);
            if (r.Write) r.Wake=WakeCount;
        }
    }
}
