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
        internal enum Medium { Droplet, Bubble, Spray, Dust, Silt, Chip, Sheet, Cavity, Smoke, Ember, Fire, Steam, Trail, Shard, Spark, Runoff, Breaker }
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

        // Resolve references while still on the main thread. Only the
        // visible contacts and the data needed to expand them cross into
        // the job. Order stays newest-first, including on a replay seek.
        struct Source
        {
            public Signal Event;
            public float Age,Detail;
            public Vector3 Drift,Normal;
            public PieceKind Material;
            public bool Splinter,Secondary;
        }

        internal NativeArray<Vertex> Buffer;
        NativeList<Source> events;
        NativeReference<int4> result;
        internal Vector3 eye,right,up,forward;
        internal bool submerged;
        internal int Quads,ActiveHits,Sprays,SiltClouds;
        internal bool Limited => Quads>=Capacity;

        internal void Allocate()
        {
            Buffer=new NativeArray<Vertex>(Capacity*4,Allocator.Persistent);
            events=new NativeList<Source>(512,Allocator.Persistent);
            result=new NativeReference<int4>(Allocator.Persistent);
        }

        internal void Dispose()
        {
            Buffer.Dispose();
            events.Dispose();
            result.Dispose();
        }

        internal void Begin(Transform pose,bool underwater)
        {
            Quads=ActiveHits=Sprays=SiltClouds=0;
            eye=pose.position;
            right=pose.right;
            up=pose.up;
            forward=pose.forward;
            submerged=underwater;
        }

        internal void Contacts(Experiment world)
        {
            events.Clear();
            var log=world.Events;
            float now=world.ScreenTime;
            for (int j=log.Count-1;j>=log.First;j--)
            {
                var e=log[j];
                float age=now-e.Time;
                if (age>9.1f) break;
                if (age<0 || e.Energy<.5f) continue;
                var relative=e.At-eye;
                float d=relative.magnitude;
                if (d>165+128*e.Radius || Vector3.Dot(forward,relative)<-24-6*e.Radius) continue;
                var source=new Source { Event=e, Age=age, Detail=Mathf.Clamp01((20+42*e.Radius)/(d+.3f)) };
                switch (e.Kind)
                {
                    case Occurrence.Entry:
                        if (age>=(submerged ? 7 : 4.6f)) continue;
                        break;
                    case Occurrence.Wash:
                        if (age>=2.6f) continue;
                        break;
                    case Occurrence.Exit:
                        if (submerged || age>=1.3f) continue;
                        break;
                    case Occurrence.BedHit:
                        if (!submerged || age>=9) continue;
                        break;
                    case Occurrence.Break:
                    case Occurrence.Rattle:
                    case Occurrence.Excavate:
                    case Occurrence.Raise:
                    case Occurrence.Contact:
                        bool wet=e.Depth>.055f && e.At.y<e.Surface-.035f;
                        if (!wet && !submerged && (e.Kind==Occurrence.Contact || e.Kind==Occurrence.Break))
                        {
                            Piece p=world.Pieces[e.Source],q=world.Pieces[e.Target];
                            bool terrain=q==null && e.Kind==Occurrence.Contact;
                            if (!terrain || p?.Kind==PieceKind.Glass || p?.Kind==PieceKind.Metal)
                            {
                                Piece surface=q?.Wood==true || q?.Kind==PieceKind.Metal || q?.Kind==PieceKind.Glass ? q : p;
                                if (surface!=null && (surface.Wood || surface.Kind==PieceKind.Glass || surface.Kind==PieceKind.Metal))
                                {
                                    if (age>=1.45f) continue;
                                    source.Splinter=true;
                                    source.Material=surface.Kind;
                                    source.Normal=surface.Wood ? surface.Node.up : e.Normal;
                                    source.Secondary=surface.Splits!=0;
                                    break;
                                }
                            }
                        }
                        if (wet!=submerged || age>=(wet?8:4.8f) || (!wet && e.Wetness>=.98f && e.Kind!=Occurrence.Break))
                            continue;
                        if (!wet) source.Drift=world.Weather.Drift(e);
                        break;
                    default: continue;
                }
                events.Add(source);
            }
            if (events.Length==0) return;
            this.Run();
            var counts=result.Value;
            Quads=counts.x;
            ActiveHits=counts.y;
            Sprays=counts.z;
            SiltClouds=counts.w;
        }

        public void Execute()
        {
            for (int index=0;index<events.Length && !Limited;index++)
            {
                var source=events[index];
                var e=source.Event;
                float age=source.Age,detail=source.Detail;
                var r=new Random(unchecked((uint)(e.Sequence*937+e.Source*29+3791))|1u);
                int before=Quads;
                switch (e.Kind)
                {
                    case Occurrence.Entry:
                        if (submerged) Entrained(e,age,detail,ref r);
                        else Splash(e,age,detail,ref r);
                        if (!submerged && Quads>before) Sprays++;
                        break;
                    case Occurrence.Wash:
                        Wash(e,age,detail,ref r);
                        if (!submerged && Quads>before) Sprays++;
                        break;
                    case Occurrence.Exit:
                        Drips(e,age,detail,ref r);
                        break;
                    case Occurrence.BedHit:
                        Impact(e,Vector3.zero,age,detail,true,ref r);
                        if (Quads>before) SiltClouds++;
                        break;
                    default:
                        if (source.Splinter) Splinters(e,source,age,detail,ref r);
                        else Impact(e,source.Drift,age,detail,submerged,ref r);
                        break;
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
