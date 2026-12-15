using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using static EarthSandbox.ParticleBatch;
using static UnityEngine.Mathf;
using Random=Unity.Mathematics.Random;

namespace EarthSandbox
{
    sealed partial class Traces
    {
        const int Lamps=7;
        readonly Vector4[] lightSources=new Vector4[Lamps];
        static readonly int CountId=Shader.PropertyToID("_ESGlowCount");
        static readonly int PointsId=Shader.PropertyToID("_ESGlow");

        struct FlameSource
        {
            public int Id;
            public Vector3 Position,Size,ContactLocal;
            public Quaternion Rotation;
            public float Flame,Temperature,Char,Fuel,Volume,Glow;
            public bool Tree,Ground;
        }

        NativeList<FlameSource> emitters;
        NativeArray<Vector4> lampData;
        NativeArray<float> scores;
        NativeReference<Unity.Mathematics.int2> fireCount;

        void AllocateFire()
        {
            emitters=new NativeList<FlameSource>(256,Allocator.Persistent);
            lampData=new NativeArray<Vector4>(Lamps,Allocator.Persistent);
            scores=new NativeArray<float>(Lamps,Allocator.Persistent);
            fireCount=new NativeReference<Unity.Mathematics.int2>(Allocator.Persistent);
        }

        void DisposeFire()
        {
            emitters.Dispose();
            lampData.Dispose();
            scores.Dispose();
            fireCount.Dispose();
        }

        void Burning(Experiment w)
        {
            var t=w.Thermal;
            float back=w.Motion.Back;
            float next=Max(0,w.Tick%Thermal.Bands-back)*SimulationClock.StepSeconds;
            emitters.Clear();
            var heated=t.Heated;
            for (int i=0;i<heated.Count;i++)
            {
                var p=heated[i];
                if (p.Removed || p.Heat.Flame<=.018f && p.Temperature<710) continue;
                bool anchored=p.Support==Fixing.Rooted;
                emitters.Add(new FlameSource {
                    Id=p.Id,Tree=p.Kind==PieceKind.Tree,Volume=p.Volume,Size=p.Size,
                    Position=anchored ? p.Origin : p.DrawPosition(back),
                    Rotation=anchored ? p.Basis : p.DrawRotation(back),
                    ContactLocal=p.ContactLocal,Flame=p.Heat.Flame,Char=p.Char,
                    Temperature=p.Temperature,Fuel=p.Fuel
                });
            }
            int count=submerged ? 0 : t.SmokeCount;
            int lights=0;
            if (emitters.Length>0 || t.Emissive.Length>0 || count>0)
            {
                float vertical=Tan(camera.fieldOfView*Deg2Rad*.5f);
                new FireJob {
                    batch=batch,time=w.ScreenTime,next=next,Result=fireCount,
                    lightSources=lampData,importance=scores,SmokeCount=count,
                    Sources=emitters,Puffs=t.Clouds,Ground=w.Basin.Ground,Air=w.Weather.Air,
                    Sites=t.Emissive,Cells=t.Cells,Water=w.Basin.Water.Cells,Bed=w.Basin.Water.Bed,
                    Vertical=vertical,Horizontal=vertical*camera.aspect
                }.Run();
                var result=fireCount.Value;
                batch.Quads=result.x;
                lights=result.y;
            }
            Shader.SetGlobalInteger(CountId,lights);
            if (lights>0)
            {
                lampData.CopyTo(lightSources);
                Shader.SetGlobalVectorArray(PointsId,lightSources);
            }
            if (submerged) return;
            Vapour(t,next);
            var embers=t.Embers;
            for (int j=0;j<embers.Count;j++)
            {
                var a=embers[j];
                var pos=a.Position+next*a.Velocity;
                float hot=Clamp01((a.Temperature-381)*.00161f);
                if ((pos-eye).sqrMagnitude>144*144) continue;
                batch.Streak(Medium.Ember,pos,a.Velocity,.003f+hot*.006f,Alpha(new Color32(255,106,11,255),.22f+hot),hot,.009f);
            }
        }

        void Vapour(Thermal heat,float next)
        {
            var vapour=heat.Mist;
            for (int i=0;i<vapour.Count;i++)
            {
                var q=vapour[i];
                float key=q.Phase;
                float age=q.Age+next;
                Vector3 p=q.Position+next*q.Velocity;
                if (q.Drops)
                {
                    var water=new Color32(172,211,217,126);
                    batch.Streak(Medium.Droplet,p,q.Velocity,.012f,water,key,.028f);
                }
                else
                {
                    // A cloud's volume can grow as neighbouring cells boil.
                    // Keep a persistent orientation so merging never shuffles it.
                    float spread=Min(1,Sqrt(q.Volume)*.54f);
                    var rng=Geography.Stream((uint)(key*1048576));
                    float size=(.39f+age*.46f)*(1+rng.NextFloat(2.46f,4.16f)*spread);
                    float angle=rng.NextFloat(0,2*PI);
                    float drift=rng.NextFloat(-.43f,.43f);
                    p+=Direction(angle+age*drift)*(.16f+.21f*age+spread*rng.NextFloat(.77f,3.58f));
                    p.y+=spread*(.39f+age*rng.NextFloat(.19f,1.24f));
                    float a=Clamp01(q.Volume*200)*(.149f+.27f*spread)*Ease(age*3.2f)*Clamp01((q.Temperature-298)*.04f);
                    var white=new Color32(219,229,232,255);
                    batch.Cloud(Medium.Steam,p,size,Alpha(white,a),key+age*.013f);
                    if (spread>.61f && (p-eye).sqrMagnitude<130*130)
                    {
                        var curl=p+Direction(angle+1.8f-age*drift)*(size*.72f);
                        curl.y+=size*.37f;
                        batch.Cloud(Medium.Steam,curl,size*.71f,Alpha(white,a*.63f),key*.71f-age*.01f);
                    }
                }
            }
        }

        // Build all curls, turbulent billows and per-frame lights after reading
        // the interpolated poses once. No repeated Transform or physics queries.
        [BurstCompile(CompileSynchronously=true)]
        struct FireJob : IJob
        {
            public ParticleBatch batch;
            public float time,next,Vertical,Horizontal;
            public int SmokeCount;
            public NativeList<FlameSource> Sources;
            [ReadOnly] public NativeArray<int> Sites;
            [ReadOnly] public NativeArray<Thermal.Cell> Cells;
            [ReadOnly] public NativeArray<Column> Water;
            [ReadOnly] public NativeArray<float> Bed;
            [ReadOnly] public NativeArray<Thermal.Puff> Puffs;
            [ReadOnly] public NativeArray<float> Ground;
            [ReadOnly] public NativeArray<Unity.Mathematics.float4> Air;
            public NativeArray<Vector4> lightSources;
            public NativeArray<float> importance;
            public NativeReference<Unity.Mathematics.int2> Result;
            int lights;
            float threshold;
            Vector3 eye=>batch.eye;
            Vector3 right=>batch.right;
            Vector3 up=>batch.up;
            Vector3 forward=>batch.forward;
            bool submerged=>batch.submerged;
            bool Limited=>batch.Limited;
            int Quads=>batch.Quads;

            bool Visible(Vector3 d,float radius)
            {
                float depth=Vector3.Dot(d,forward)+radius;
                return depth>=0 && Abs(Vector3.Dot(d,right))<=depth*Horizontal+radius &&
                    Abs(Vector3.Dot(d,up))<=depth*Vertical+radius;
            }

            Vector3 Wind(Vector3 p)
            {
                var air=Air[Weather.Index(p.x,p.z)];
                return new Vector3(air.x,0,air.y);
            }

            public void Execute()
            {
                // Select the distant glow directly in the heat grid. The
                // terrain shader still draws every patch of cooling rock.
                for (int i=0;i<Sites.Length;i++)
                {
                    int k=Sites[i];
                    var c=Cells[k];
                    int x=k%Basin.Side,z=k/Basin.Side;
                    if (Sites.Length>1000 && c.Heat.Flame<=.025f)
                    {
                        float dx=x-Basin.Radius-eye.x,dz=z-Basin.Radius-eye.z;
                        if (dx*dx+dz*dz>55*55 && unchecked((uint)k*2654435761u)>0x20000000u) continue;
                    }
                    float h=Ground[2*(x+z*Basin.GroundSide)];
                    Sources.Add(new FlameSource {
                        Id=k,Ground=true,Position=Thermal.Position(k,h,Water,Bed),Flame=c.Heat.Flame,Char=c.Heat.Char,
                        Glow=Clamp01(c.Liquid*5)*(.26f+c.Exposed*1.9f)
                    });
                }
                Smoke();
                for (int i=0;i<Sources.Length;i++)
                {
                    var source=Sources[i];
                    if (source.Ground) Vegetation(in source);
                    else Body(in source);
                }
                Result.Value=new Unity.Mathematics.int2(Quads,lights);
            }

            void Body(in FlameSource a)
            {
                bool tree=a.Tree;
                var stem=a.Rotation*Vector3.up;
                var centre=a.Position+a.Rotation*Vector3.Scale(a.Size,a.ContactLocal);
                if (tree)
                    centre=Vector3.Lerp(centre,a.Position+stem*(a.Size.y*.23f),Clamp01(a.Char*2+.04f));
                else centre=Vector3.Lerp(centre,a.Position,a.Char*.24f);
                float size=tree ? Clamp(a.Size.y*.14f,.39f,2.14f)*Lerp(.43f,1,Clamp01(a.Char*4)) :
                    Clamp(.18f+Pow(a.Volume,1f/3f)*.74f,.19f,1.34f);
                float intensity=a.Flame;
                float glow=Max(intensity,Clamp01((a.Temperature-720)*.00062f));
                Illuminate(centre+Vector3.up*(size*.57f),glow*size*size*8.6f,a.Id);
                if (intensity<.018f || submerged || Limited || !Visible(centre-eye,size*5)) return;
                var wind=Wind(centre);
                var r=Geography.Stream(unchecked((uint)(a.Id*42987+2187)));
                float d=(centre-eye).sqrMagnitude;
                int count=d<23*23 ? (tree ? 12 : 8) : d<75*75 ? (tree ? 6 : 3) : (tree ? 3 : 1);
                if (tree && Sources.Length>1500 && d>110*110)
                {
                    // Keep each visible crown, merging distant flame ribbons.
                    count=d>185*185 ? 1 : 2;
                    size*=count==1 ? 1.33f : 1.12f;
                }
                var offset=Quaternion.Inverse(a.Rotation)*Vector3.up*(size*.29f);
                for (int k=0;k<count;k++)
                {
                    Vector3 contact=centre;
                    float scale=size,flame=intensity;
                    if (tree)
                    {
                        Vector3 d0=Direction(k*2.4f+a.Id*5);
                        Vector3 radius=a.Rotation*d0;
                        float spread=Clamp01(a.Char*3);
                        float reach=Min(a.Size.y*.38f,spread*size*2.41f);
                        float h=Vector3.Dot(centre-a.Position,stem)+r.NextFloat(-1,.46f)*reach;
                        h=Clamp(h,-a.Size.y*.5f+.31f,a.Size.y*.49f);
                        contact=a.Position+stem*h+radius*(a.Size.x*.49f+spread*r.NextFloat(.02f,size*.67f));
                        scale*=r.NextFloat(.61f,1.45f);
                    }
                    else
                    {
                        Vector3 local=a.ContactLocal;
                        // Follow the grain even on a log lying on its side.
                        // Spread from the hit point, and kink the individual
                        // tongues instead of keeping one tall central flame.
                        int axis=a.Size.y>Max(a.Size.x,a.Size.z) ? 1 : a.Size.x>a.Size.z ? 0 : 2;
                        float half=Min(.49f,(.081f+1.23f*a.Char)*size/a.Size[axis]+.41f*a.Char);
                        float left=Max(-.49f,local[axis]-half),right=Min(.49f,local[axis]+half);
                        float lane=(k+r.NextFloat(.015f,.985f))/count;
                        local[axis]=Lerp(left,right,lane);
                        int other=(axis+2)%3;
                        float cross=Min(.44f,size*(.19f+a.Char*.61f)/a.Size[other]);
                        local[other]=Clamp(local[other]+cross*r.NextFloat(-1,1),-.47f,.47f);
                        var lifted=Vector3.Scale(local,a.Size)+offset;
                        var box=a.Size*.5f;
                        lifted=new Vector3(Clamp(lifted.x,-box.x,box.x),Clamp(lifted.y,-box.y,box.y),
                            Clamp(lifted.z,-box.z,box.z));
                        contact=a.Position+a.Rotation*lifted;
                        float extent=Abs(lane*2-1);
                        float pulse=.57f+.32f*Sin(a.Id+lane*10.7f+time*2.14f)+.22f*Cos(lane*39-time*4.38f);
                        float spread=Clamp01(half*3);
                        float spent=1-Clamp01(a.Fuel*4);
                        float cluster=Clamp01(pulse+.23f-.34f*extent);
                        flame*=Lerp(1,Clamp01(.19f+cluster*1.31f-.54f*spent),spread);
                        scale*=Lerp(.92f,.44f+.85f*cluster,spread)*(k%3==1 ? .63f : 1);
                    }
                    Flame(contact,wind,scale,flame,ref r);
                }
            }

            void Vegetation(in FlameSource a)
            {
                int id=a.Id;
                var p=a.Position;
                if (a.Glow>0) Illuminate(p+Vector3.up*.43f,a.Glow,id);
                if (a.Flame<=.025f || submerged) return;
                float f=a.Flame;
                Illuminate(p+Vector3.up*.48f,f*3.74f,id);
                Vector3 delta=p-eye;
                if (Limited || !Visible(delta,3)) return;
                float distance=delta.sqrMagnitude;
                var r=Geography.Stream(unchecked((uint)id*839+19));
                var wind=Wind(p);
                int count=distance<19*19 ? 5 : distance<41*41 ? 3 : distance<95*95 ? 2 : 1;
                for (int n=0;n<count;n++)
                {
                    var start=p+new Vector3(r.NextFloat(-.47f,.47f),0,r.NextFloat(-.47f,.47f));
                    start.y=Basin.TerrainAt(Ground,start.x,start.z)+.035f;
                    float size=r.NextFloat(.48f,1.03f)*(1-.46f*a.Char);
                    Flame(start,wind,size,f,ref r);
                }
            }

            // Limit per-pixel work and avoid stacking several lights at the same root.
            // Distance here only changes shading, never the heat flux.
            void Illuminate(Vector3 position,float intensity,int id)
            {
                if (intensity<.008f) return;
                float priority=intensity/(4+(position-eye).sqrMagnitude);
                if (lights==Lamps && priority<=threshold) return;
                int choice=lights;
                float lowest=float.MaxValue;
                int index=0;
                for (int i=0;i<lights;i++)
                {
                    if (((Vector3)lightSources[i]-position).sqrMagnitude<1.55f)
                    {
                        if (importance[i]>=priority) return;
                        choice=i;
                        break;
                    }
                    if (importance[i]<lowest) { lowest=importance[i]; index=i; }
                }
                if (choice==Lamps)
                {
                    if (priority<=lowest) return;
                    choice=index;
                    threshold=lowest;
                }
                lights=Max(lights,choice+1);
                float shimmer=.94f+.18f*Sin(time*14+id*.7f)+.12f*Cos(time*29-id*13);
                lightSources[choice]=new Vector4(position.x,position.y,position.z,intensity*shimmer);
                importance[choice]=priority;
            }

            void Flame(Vector3 basePoint,Vector3 wind,float height,float fraction,ref Random r)
            {
                float phase=r.NextFloat(0,1);
                float wave=phase*36;
                float size=height*(.27f+.89f*fraction)*(.94f+.15f*Sin(wave+time*11)+.12f*Cos(2*wave+time*18));
                float halfWidth=size*r.NextFloat(.246f,.473f);
                Vector3 drift=Vector3.ClampMagnitude(wind*(.037f+.079f*phase),1.14f);
                var lean=Vector3.up*(1.01f-.22f*drift.magnitude)+drift;
                lean+=Direction(wave+time*4.7f)*(.076f+.11f*Sin(time*6.6f+wave));
                Vector3 side=Vector3.Cross(lean,forward);
                if (side.sqrMagnitude<.015f) side=right;
                side.Normalize();
                Vector3 high=lean*(size*.8f);
                high+=up*(size*.21f*(1-Abs(Vector3.Dot(up,Vector3.up))));
                var tint=Alpha(new Color32(255,255,255,255),Sqrt(fraction));
                int sections=(basePoint-eye).sqrMagnitude<21*21 && Quads<Capacity*.61f ? 4 : 1;
                if (sections==1)
                {
                    batch.Quad(Medium.Fire,basePoint+high*.92f,side*halfWidth,high,tint,phase);
                    return;
                }

                // The foot stays attached, the middle curls and higher gas is swept
                // downwind. UVs are continuous across all four segments of the sheet.
                Vector3 foot=basePoint-high*.08f;
                Vector3 a=foot-side*halfWidth,b=foot+side*halfWidth;
                float rate=time*(6+5*phase)+wave;
                for (int n=1;n<=sections;n++)
                {
                    float s=n/(float)sections;
                    float bend=Sin(rate-7.8f*s)+.48f*Cos(rate*.83f+12*s);
                    float curl=bend*size*.157f*s;
                    Vector3 end=foot+high*(2*s)+drift*(size*.68f*s*(s-1))+side*curl;
                    var width=side*(halfWidth*(.86f+.14f*Sin(rate*.62f-s*6)));
                    Vector3 c=end+width,d=end-width;
                    batch.Segment(Medium.Fire,a,b,c,d,-1,2,2f*(n-1)/sections-1,2f/sections,tint,phase);
                    a=d;
                    b=c;
                }
            }

            void Smoke()
            {
                for (int i=0;i<SmokeCount;i++)
                {
                    var a=Puffs[i];
                    float age=a.Age+next;
                    float f=age/a.Life;
                    float scale=a.Width*(.48f+2.31f*f)+age*.27f;
                    Vector3 p=a.Centre+next*a.Velocity;
                    Vector3 delta=p-eye;
                    if (!Visible(delta,scale*1.6f) || delta.sqrMagnitude>510*510) continue;
                    float opacity=Ease(age*3.53f)*Ease((1-f)*1.58f)*a.Amount;
                    opacity*=Clamp01(delta.magnitude/Max(.3f,scale*.74f));
                    var colour=a.Pale ? new Color32(195,204,207,255) : new Color32(47,43,42,255);
                    float turn=a.Seed*31+age*(.51f-a.Seed);
                    var u=right*Cos(turn)+up*Sin(turn);
                    var v=up*Cos(turn)-right*Sin(turn);
                    batch.Quad(a.Pale ? Medium.Steam : Medium.Smoke,p,u*scale,v*scale*1.19f,
                        Alpha(colour,opacity*(a.Pale ? .47f : .69f)),a.Seed);
                }
            }
        }
    }
}
