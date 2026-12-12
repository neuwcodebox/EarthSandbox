using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    /// <summary>Handoff from upper air to the live contact, water and heat systems.</summary>
    public sealed class Entry
    {
        readonly Experiment world;
        readonly List<Excavation> cavities=new List<Excavation>();
        readonly List<Signal> strikes=new List<Signal>();
        public IReadOnlyList<Signal> Strikes => strikes;
        readonly List<Wavelet> arrivals=new List<Wavelet>();
        public readonly FlightPath Path;
        public Crossing Last { get; private set; }
        public Crossing Wet { get; private set; }
        public Crossing Solid { get; private set; }
        public int Crossed { get; private set; }
        public int Struck { get; private set; }
        public int Dispersed { get; private set; }
        public int Split { get; private set; }
        public int Working => cavities.Count;
        public float LightEnd { get; private set; }=-100;
        public Vector3 LightAt { get; private set; }
        public float Limit { get; private set; }
        public double Excavated { get; private set; }
        public double Rebuilt { get; private set; }
        public double Ballistic { get; private set; }
        public double Fines => Excavated-Rebuilt-Ballistic;

        struct Wavelet
        {
            public float When,Pressure;
            public Vector3 At;
        }

        public Entry(Experiment world)
        {
            this.world=world;
            Path=new FlightPath(world.Basin,world.Weather);
        }

        public void Launch(Intervention action) =>
            Path.Launch(action,(world.Tick-1)/(double)SimulationClock.Frequency);

        public bool Lead(out Flight body)
        {
            for (int j=Path.Active.Count-1;j>=0;j--)
            {
                body=Path.Active[j];
                if (body.Primary) return true;
            }
            body=default;
            return false;
        }

        internal void Step()
        {
            if (Path.Launched==0) return;
            const float dt=SimulationClock.StepSeconds;
            double end=world.Tick/(double)SimulationClock.Frequency;
            int open=cavities.Count;
            while (strikes.Count>0 && end-strikes[0].Time>8.6) strikes.RemoveAt(0);
            Path.Step(end);
            for (int i=0;i<Path.Changes.Count;i++)
            {
                var hit=Path.Changes[i];
                float phase=Clamp01(1-(float)(end-hit.Time)/dt);
                int before=cavities.Count;
                Connect(hit,phase);
                if (cavities.Count>before) Advance(cavities[^1],dt*(1-phase));
            }
            for (int i=open-1;i>=0;i--)
            {
                var c=cavities[i];
                if (Advance(c,dt)) cavities.RemoveAt(i);
            }
            if (world.Tick%6==0)
                for (int i=0;i<Path.Active.Count;i++)
                {
                    var f=Path.Active[i];
                    if (!f.Primary || f.Submerged || f.Speed<610 || f.Watts<5e7) continue;
                    Passage(f.Position,f.Motion,(float)f.Radius,(float)(f.Watts*.1),1,f.Number);
                }
            for (int j=arrivals.Count-1;j>=0;j--)
            {
                var wave=arrivals[j];
                if (wave.When>world.Seconds) continue;
                world.Waves.Pulse(wave.At,31,wave.Pressure,0);
                arrivals.RemoveAt(j);
            }
        }

        bool Advance(Excavation c,float dt)
        {
            double removed=c.Displaced,returned=c.Returned,ejected=c.Ejected;
            bool done=c.Step(world,dt);
            Excavated+=c.Displaced-removed;
            Rebuilt+=c.Returned-returned;
            Ballistic+=c.Ejected-ejected;
            return done;
        }

        void Passage(Vector3 at,Vector3 velocity,float radius,float energy,float phase,int id)
        {
            world.Events.Add(Occurrence.Passage,at,velocity,radius,energy,-1-id,phase:phase);
            // Non-local arrivals can still be heard. Resolve near-field forcing on the
            // ground grid only when it reaches the closest point of the live region.
            if (at.sqrMagnitude>1800*1800) return;
            var p=new Vector3(Clamp(at.x,-187,187),0,Clamp(at.z,-187,187));
            p.y=world.Basin.Sample(p).Level;
            float pressure=Min(1470,.19f*Sqrt(energy)/(24+Vector3.Distance(at,p)));
            if (pressure<.31f) return;
            arrivals.Add(new Wavelet { At=p,Pressure=pressure,When=world.Seconds+
                (phase-1)*SimulationClock.StepSeconds+Travel.AirTime(at,p,world.Weather) });
        }

        void Connect(in Crossing hit,float phase)
        {
            var f=hit.Body;
            Vector3 at=hit.At,velocity=f.Motion;
            if (f.Primary) Last=hit;
            float size=(float)f.Radius;
            float energy=(float)f.Energy;
            int id=-1-f.Number;
            switch (hit.Kind)
            {
                case Arrival.Outside: return;
                case Arrival.Split:
                    Split++;
                    Passage(at,velocity,size,energy*.0027f,phase,f.Number);
                    world.Events.Add(Occurrence.Flash,at,velocity,size,energy,id,phase:phase);
                    return;
                case Arrival.Dispersed:
                    Dispersed++;
                    if (!f.Submerged && f.Speed>1610)
                        world.Events.Add(Occurrence.Flash,at,velocity,size,energy,id,phase:phase);
                    return;
                case Arrival.Water:
                    Crossed++;
                    if (f.Primary) Wet=hit;
                    Water(hit,phase);
                    return;
            }

            Struck++;
            if (f.Primary) Solid=hit;
            var normal=world.Basin.Normal(at.x,at.z);
            float coupling=Clamp01(-Vector3.Dot(normal,velocity.normalized));
            float radius=Excavation.Size(energy*(.27f+.73f*coupling));
            var kind=f.Submerged ? Occurrence.BedHit : Occurrence.Contact;
            world.Events.Add(kind,at,velocity,Max(size,.51f*radius),energy,id,normal,phase);
            if (f.Submerged) world.Sediment.Stir(at,Max(size,radius),energy);
            if (radius<.61f)
            {
                // The last metres of a dark flight return to ordinary rigid-body motion.
                float scale=Pow((float)(f.Mass/(2630*world.Shapes.For(PieceKind.Rock,6).Fill)),1f/3);
                if (scale>.064f)
                    world.Dynamics.Spawn(PieceKind.Rock,at+normal*scale*.72f,Vector3.one*scale,
                        Quaternion.identity,Vector3.ClampMagnitude(Vector3.Reflect(velocity,normal)*.08f,3),variant:6);
                return;
            }

            var cut=new Excavation(world,hit,radius);
            cavities.Add(cut);
            float grade=Clamp01(radius*.05f);
            world.Waves.Pulse(at,Max(7,radius*.67f),grade*(f.Submerged ? 490 : 2750),2.57f*grade);
            if (!f.Submerged)
            {
                float warmth=Clamp01((float)(f.Speed-450)/2100);
                if (warmth>.001f) world.Thermal.Apply(at,radius*1.13f,980*warmth);
                Push(at,velocity,radius,energy,phase,id);
            }
        }

        void Push(Vector3 at,Vector3 velocity,float radius,float energy,float phase,int id)
        {
            if (energy<1e6f) return;
            world.Events.Add(Occurrence.Strike,at,velocity,radius,energy,id,Vector3.up,phase);
            if (strikes.Count>=64) strikes.RemoveAt(0);
            strikes.Add(world.Events[world.Events.Count-1]);
            LightAt=at;
            Limit=Clamp01((Log10(energy)-6)*.2f);
            LightEnd=world.Seconds+Limit*.32f;
        }

        void Water(in Crossing hit,float phase)
        {
            var f=hit.Body;
            var at=hit.At;
            int id=-1-f.Number;
            var basin=world.Basin;
            float energy=(float)f.Energy;
            float span=Min(19,Max((float)f.Radius,Excavation.Size(energy)*.78f));
            var direction=f.Motion.normalized;
            float strength=Clamp01(Log10(Max(1,energy))*.15f-.69f);
            world.Events.Add(Occurrence.Entry,at,f.Motion,Max((float)f.Radius,.39f*span),energy,
                id,Vector3.up,phase);
            Push(at,f.Motion,span,energy,phase,id);
            world.Thermal.Apply(at,span*.79f,1760*strength);
            if (strength<.01f) return;
            int x0=Max(-Basin.Radius+1,FloorToInt(at.x-span));
            int x1=Min(Basin.Radius-1,CeilToInt(at.x+span));
            int z0=Max(-Basin.Radius+1,FloorToInt(at.z-span));
            int z1=Min(Basin.Radius-1,CeilToInt(at.z+span));
            for (int z=z0;z<=z1;z++)
            for (int x=x0;x<=x1;x++)
            {
                int k=Basin.Cell(x,z);
                var c=basin.Water.Cells[k];
                if (c.Depth<.002f) continue;
                float u=x+.5f-at.x,v=z+.5f-at.z;
                float r=Sqrt(u*u+v*v);
                float drive=18.3f*strength*Min(10,c.Depth)*Clamp01(1-r*r/(span*span));
                c.X+=drive*(u/Max(.61f,r)+.51f*direction.x);
                c.Z+=drive*(v/Max(.61f,r)+.51f*direction.z);
                basin.Water.Cells[k]=c;
            }
            world.Aeration.Deposit(at,span,1.38f);
        }

        internal void Record(RecordBuffer r)
        {
            Path.Record(r);
            Last=r.Value(Last);
            Wet=r.Value(Wet);
            Solid=r.Value(Solid);
            Crossed=r.Value(Crossed);
            Struck=r.Value(Struck);
            Dispersed=r.Value(Dispersed);
            Split=r.Value(Split);
            LightEnd=r.Value(LightEnd);
            LightAt=r.Value(LightAt);
            Limit=r.Value(Limit);
            Excavated=r.Value(Excavated);
            Rebuilt=r.Value(Rebuilt);
            Ballistic=r.Value(Ballistic);
            r.Items(strikes);
            if (!r.Key) return;
            r.Items(arrivals);
            int n=r.Value(cavities.Count);
            if (!r.Write) cavities.Clear();
            for (int i=0;i<n;i++)
            {
                if (r.Write) cavities[i].Save(r);
                else cavities.Add(new Excavation(r,world.Pieces));
            }
        }
    }
}
