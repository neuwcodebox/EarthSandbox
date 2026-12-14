using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    [BurstCompile(CompileSynchronously=true)]
    internal partial struct ParticleBatch : IJob
    {
        internal enum Medium { Droplet, Bubble, Spray, Dust, Silt, Chip, Sheet, Cavity, Smoke, Ember, Fire, Steam, Trail, Shard, Spark, Runoff, Breaker, Billow, Funnel, Spatter }
        internal const int Capacity=14500;
        internal const float Gravity=9.81f;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Vertex
        {
            public Vector3 Position;
            public Color32 Tint;
            public Vector4 Data;

            public Vertex(Vector3 p, Color32 colour, float u,float v,Medium medium,float variation)
            {
                Position=p;
                Tint=colour;
                Data=new Vector4(u,v,(float)medium,variation);
            }
        }

        // Resolve material and splinter orientation once. The same impact can
        // still be viewed from either side of the water in the following frames.
        struct Source
        {
            public Signal Event;
            public Vector3 Normal;
            public PieceKind Material;
            public bool Splinter,Secondary;
        }

        internal NativeArray<Vertex> Buffer;
        NativeArray<Source> events;
        NativeList<Signal> jets;
        Weather.DustField flow;
        int generation,next,first;
        bool impacts,crowded;
        float now;
        NativeReference<int4> result;
        internal Vector3 eye,right,up,forward;
        internal bool submerged;
        internal int Quads,ActiveHits,Sprays,SiltClouds;
        internal bool Limited => Quads>=Capacity;

        internal void Allocate()
        {
            Buffer=new NativeArray<Vertex>(Capacity*4,Allocator.Persistent);
            events=new NativeArray<Source>(Signals.Slots,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            jets=new NativeList<Signal>(64,Allocator.Persistent);
            result=new NativeReference<int4>(Allocator.Persistent);
        }

        internal void Dispose()
        {
            Buffer.Dispose();
            events.Dispose();
            jets.Dispose();
            result.Dispose();
        }

        internal void Begin(Transform pose,bool underwater,Experiment world)
        {
            flow=world.Weather.Airborne;
            crowded=world.Dynamics.Load>300;
            now=world.ScreenTime;
            Quads=ActiveHits=Sprays=SiltClouds=0;
            eye=pose.position;
            right=pose.right;
            up=pose.up;
            forward=pose.forward;
            submerged=underwater;
        }

        static Source Describe(PieceStore pieces,in Signal e)
        {
            var source=new Source { Event=e };
            if (e.Energy<.5f || e.Kind!=Occurrence.Break && e.Kind!=Occurrence.Contact ||
                e.Depth>.055f && e.At.y<e.Surface-.035f) return source;
            Piece p=pieces[e.Source],q=pieces[e.Target];
            if (q==null && e.Kind==Occurrence.Contact && p?.Kind!=PieceKind.Glass && p?.Kind!=PieceKind.Metal)
                return source;
            Piece surface=q?.Wood==true || q?.Kind==PieceKind.Metal || q?.Kind==PieceKind.Glass ? q : p;
            if (surface!=null && (surface.Wood || surface.Kind==PieceKind.Glass || surface.Kind==PieceKind.Metal))
            {
                source.Splinter=true;
                source.Material=surface.Kind;
                source.Normal=surface.Wood ? surface.Node.up : e.Normal;
                source.Secondary=surface.Splits!=0;
            }
            return source;
        }

        internal void Contacts(Experiment world)
        {
            var log=world.Events;
            first=log.First;
            if (generation!=world.Generation || next<first || next>log.Count)
            {
                generation=world.Generation;
                next=first;
            }
            for (;next<log.Count;next++)
                events[next%Signals.Slots]=Describe(world.Pieces,log[next]);
            if (next==first || now-log[next-1].Time>9.1f) return;
            RunSources();
        }

        void RunSources()
        {
            this.Run();
            var counts=result.Value;
            Quads=counts.x;
            ActiveHits=counts.y;
            Sprays=counts.z;
            SiltClouds=counts.w;
        }

        public void Execute()
        {
            if (impacts)
            {
                Sheets();
                result.Value=new int4(Quads,ActiveHits,Sprays,SiltClouds);
                return;
            }
            for (int index=next-1;index>=first && !Limited;index--)
            {
                var source=events[index%Signals.Slots];
                var e=source.Event;
                float age=now-e.Time;
                if (age>9.1f) break;
                if (age<0 || e.Energy<.5f) continue;
                var relative=e.At-eye;
                float d=relative.magnitude;
                if (d>165+128*e.Radius || Vector3.Dot(forward,relative)<-24-6*e.Radius) continue;
                float detail=Mathf.Clamp01((20+42*e.Radius)/(d+.3f));
                if (crowded && d>10)
                {
                    if (e.Kind==Occurrence.Contact && e.Energy<40 && d>35) continue;
                    detail*=Mathf.Clamp(13/d,.17f,1);
                }
                var r=new Random(unchecked((uint)(e.Sequence*937+e.Source*29+3791))|1u);
                int before=Quads;
                switch (e.Kind)
                {
                    case Occurrence.Entry:
                        if (age>=(submerged ? 7 : 4.6f)) continue;
                        if (submerged) Entrained(e,age,detail,ref r);
                        else Splash(e,age,detail,ref r);
                        if (!submerged && Quads>before) Sprays++;
                        break;
                    case Occurrence.Wash:
                        if (age>=2.6f) continue;
                        Wash(e,age,detail,ref r);
                        if (!submerged && Quads>before) Sprays++;
                        break;
                    case Occurrence.Exit:
                        if (submerged || age>=1.3f) continue;
                        Drips(e,age,detail,ref r);
                        break;
                    case Occurrence.BedHit:
                        if (!submerged || age>=9) continue;
                        Impact(e,Vector3.zero,age,detail,true,ref r);
                        if (Quads>before) SiltClouds++;
                        break;
                    case Occurrence.Break:
                    case Occurrence.Rattle:
                    case Occurrence.Excavate:
                    case Occurrence.Raise:
                    case Occurrence.Contact:
                        if (source.Splinter)
                        {
                            if (submerged || age>=1.45f) continue;
                            Splinters(e,source,age,detail,ref r);
                            break;
                        }
                        bool wet=e.Depth>.055f && e.At.y<e.Surface-.035f;
                        if (wet!=submerged || age>=(wet?8:4.8f) || (!wet && e.Wetness>=.98f && e.Kind!=Occurrence.Break))
                            continue;
                        Impact(e,wet ? Vector3.zero : flow.Drift(e),age,detail,submerged,ref r);
                        break;
                    default: continue;
                }
                if (before!=Quads) ActiveHits++;
            }
            result.Value=new int4(Quads,ActiveHits,Sprays,SiltClouds);
        }

        internal void Drips(Experiment world)
        {
            var air=world.Weather;
            if (air.State.Rain<.03f && air.State.ShowerTime<=0) return;
            var exits=air.Roofs.Eaves;
            for (int i=0;i<exits.Count && !Limited;i++)
            {
                var edge=exits[i];
                float distance=(edge-eye).sqrMagnitude;
                if (distance>31*31) continue;
                var field=air.At(edge);
                if (field.w<.032f) continue;
                float brightness=field.w*(1-Ease((distance-144)/815));
                float floor=world.Basin.Height(edge.x,edge.z);
                float time=Mathf.Sqrt(Mathf.Max(0,2*(edge.y-floor)/Gravity));
                if (time<.16f) continue;
                Vector3 wind=new Vector3(field.x,0,field.y)*.061f;
                var rand=Random.CreateFromIndex((uint)(1347+i*5139));
                for (int j=0;j<4;j++)
                {
                    float seed=rand.NextFloat(0,1);
                    float u=Mathf.Repeat(world.ScreenTime/time+seed,1);
                    float t=time*u;
                    Vector3 jitter=Direction(rand.NextFloat(0,6.283f))*rand.NextFloat(.008f,.067f);
                    Vector3 p=edge+wind*(t*t)+jitter*(1+2*t)-Vector3.up*(Gravity*.5f*t*t);
                    float opacity=brightness*rand.NextFloat(.23f,.69f);
                    float width=rand.NextFloat(.005f,.012f);
                    var v=wind*(2*t)-Vector3.up*(t*Gravity);
                    Streak(Medium.Droplet,p,v,width,Alpha(new Color32(193,219,228,255),opacity),seed,.014f);
                }
            }
        }

        internal static Vector3 Direction(float theta) => new Vector3(Mathf.Cos(theta),0,Mathf.Sin(theta));
        internal static float Ease(float t) { t=Mathf.Clamp01(t); return t*t*(3-2*t); }

        internal static Color32 Alpha(Color32 colour,float amount)
        {
            colour.a=(byte)(255*Mathf.Clamp01(amount));
            return colour;
        }

        internal void Quad(Medium medium,Vector3 centre,Vector3 halfX,Vector3 halfY,Color32 tint,float f)
        {
            if (Limited || tint.a==0) return;
            int i=Quads++*4;
            Buffer[i]=new Vertex(centre-halfX-halfY,tint,-1,-1,medium,f);
            Buffer[i+1]=new Vertex(centre+halfX-halfY,tint,1,-1,medium,f);
            Buffer[i+2]=new Vertex(centre+halfX+halfY,tint,1,1,medium,f);
            Buffer[i+3]=new Vertex(centre-halfX+halfY,tint,-1,1,medium,f);
        }

        internal void Cloud(Medium medium,Vector3 p,float size,Color32 tint,float phase) =>
            Quad(medium,p,right*size,up*size,tint,phase);

        internal void Streak(Medium medium,Vector3 p,Vector3 velocity,float radius,Color32 tint,float variation,float exposure=.006f)
        {
            var along=velocity-forward*Vector3.Dot(velocity,forward);
            float extent=along.magnitude;
            var y=extent<.001f ? up : along/extent;
            var x=Vector3.Cross(y,forward);
            Quad(medium,p,x*radius,y*(radius+extent*exposure),tint,variation);
        }

        internal void Segment(Medium medium,Vector3 a,Vector3 b,Vector3 c,Vector3 d,
            float x,float width,float y,float height,Color32 tint,float param)
        {
            if (Limited) return;
            int i=Quads++*4;
            Buffer[i]=new Vertex(a,tint,x,y,medium,param);
            Buffer[i+1]=new Vertex(b,tint,x+width,y,medium,param);
            Buffer[i+2]=new Vertex(c,tint,x+width,y+height,medium,param);
            Buffer[i+3]=new Vertex(d,tint,x,y+height,medium,param);
        }
    }
}
