using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using Object=UnityEngine.Object;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    /// <summary>Choose dry terraces along the same bank. Neither the vegetation random
    /// stream nor changes to the weather can move an existing foundation.</summary>
    public sealed class Settlement : IDisposable
    {
        public const int Limit=7;
        public readonly Vector3[] Plots;
        public readonly Quaternion[] Axes;
        public readonly Texture2D Trails;
        public Piece FrontWindow { get; internal set; }
        public Piece Column { get; internal set; }
        public Piece Footing { get; internal set; }
        const int N=Basin.GroundSide;
        NativeArray<byte> trail;

        public Settlement(Experiment world)
        {
            var basin=world.Basin;
            Plots=Plan(basin.Shape);
            Axes=new Quaternion[Plots.Length];
            Trails=new Texture2D(N,N,TextureFormat.R8,false,true)
            {
                name="Trails",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Bilinear
            };
            trail=Trails.GetRawTextureData<byte>();
            ClearTrail();
            var rng=Geography.Stream(unchecked((uint)basin.Shape.Options.Seed*21791u+557));
            for (int i=0;i<Plots.Length;i++)
            {
                var lot=Plots[i];
                float angle=-78+rng.NextFloat(-17,14);
                var axis=Axes[i]=Quaternion.Euler(0,angle,0);
                float highest=float.NegativeInfinity;
                for (int u=-4;u<=4;u++)
                for (int v=-4;v<=3;v++)
                {
                    Vector3 p=lot+axis*new Vector3(.93f*u,0,.9f*v);
                    highest=max(highest,basin.Height(p.x,p.z));
                }
                lot.y=highest+.68f;
                Plots[i]=lot;
                var front=lot+axis*new Vector3(.85f,0,-10.5f);
                Stamp(lot,lot,5.66f,.7f);
                Stamp(lot,front,1.85f,1);
                float distance=49*49;
                Vector3 start=front;
                for (int j=0;j<i;j++)
                {
                    Vector3 other=Plots[j]+Axes[j]*new Vector3(.85f,0,-10.5f);
                    float d=(other-front).sqrMagnitude;
                    if (d>distance) continue;
                    bool dry=true;
                    for (int k=1;k<12;k++)
                    {
                        Vector3 p=Vector3.Lerp(other,front,k/12f);
                        if (basin.Height(p.x,p.z)<basin.Shape.Stage(p.z)+.16f) { dry=false; break; }
                    }
                    if (!dry) continue;
                    start=other;
                    distance=d;
                }
                if (start!=front)
                {
                    Vector3 mid=(front+start)*.5f+Vector3.right*rng.NextFloat(-.67f,.78f);
                    Stamp(start,mid,1.53f,1);
                    Stamp(mid,front,1.53f,1);
                }
                Cabin.Build(world,this,lot,axis,i);
            }
            Trails.Apply(false,false);
            trail=Trails.GetRawTextureData<byte>();
        }

        void ClearTrail()
        {
            for (int i=0;i<trail.Length;i++) trail[i]=0;
        }

        public bool Cleared(float x,float z)
        {
            if (Plots.Length==0) return false;
            int i=clamp((int)round((x+Basin.Radius)*2),0,N-1)+N*clamp((int)round((z+Basin.Radius)*2),0,N-1);
            if (trail[i]>27) return true;
            foreach (var lot in Plots)
                if ((lot.x-x)*(lot.x-x)+(lot.z-z)*(lot.z-z)<8.15f*8.15f) return true;
            return false;
        }

        void Stamp(Vector3 a,Vector3 b,float reach,float amount)
        {
            Vector2 from=new Vector2(a.x,a.z),to=new Vector2(b.x,b.z);
            Vector2 dir=to-from;
            float inv=1/max(.001f,dir.sqrMagnitude);
            int x0=max(0,(int)((min(a.x,b.x)-reach+Basin.Radius)*2));
            int x1=min(N-1,(int)((max(a.x,b.x)+reach+Basin.Radius)*2));
            int z0=max(0,(int)((min(a.z,b.z)-reach+Basin.Radius)*2));
            int z1=min(N-1,(int)((max(a.z,b.z)+reach+Basin.Radius)*2));
            for (int z=z0;z<=z1;z++)
            for (int x=x0;x<=x1;x++)
            {
                Vector2 d=new Vector2(x*.5f-Basin.Radius,z*.5f-Basin.Radius)-from;
                float t=saturate(Vector2.Dot(d,dir)*inv);
                float w=1-smoothstep(.45f,1,(d-dir*t).magnitude/reach);
                int i=x+z*N;
                trail[i]=(byte)max(trail[i],w*amount*255);
            }
        }

        public void Dispose()
        {
            if (Trails) Object.Destroy(Trails);
        }

        public static Vector3[] Plan(Geography model)
        {
            if (model.Options.Settlement<=0) return Array.Empty<Vector3>();
            using var lots=new NativeArray<float3>(Limit,Allocator.TempJob);
            new Locate { Model=model,Lots=lots }.Run();
            int count=0;
            while (count<lots.Length && lots[count].y>0) ++count;
            var sites=new Vector3[count];
            for (int i=0;i<count;i++) sites[i]=lots[i];
            return sites;
        }

        [BurstCompile(CompileSynchronously=true)]
        struct Locate : IJob
        {
            public Geography Model;
            public NativeArray<float3> Lots;

            public void Execute()
            {
                int count=0;
                int target=(int)ceil(saturate(Model.Options.Settlement)*Limit);
                if (!Model.ThroughRiver)
                {
                    Terraces(target);
                    return;
                }
                float middle=Model.Outlet-22;
                for (int row=0;row<3 && count<target;row++)
                for (int index=0;index<6 && count<target;index++)
                {
                    float best=1e6f;
                    float3 plot=default;
                    for (int shift=-4;shift<=4;shift+=2)
                    {
                        float z=middle-index*17+shift;
                        if (z<Model.Mouth+7) continue;
                        float x=Model.Channel(z);
                        while (x>-Basin.Radius+30 && Model.Distance(new float2(x,z))<10+row*16) x-=1;
                        for (int offset=0;offset<=8;offset+=2)
                        {
                            float2 p=new float2(x-offset,z);
                            bool clear=p.x>-Basin.Radius+23;
                            for (int j=0;j<count;j++)
                                if (distancesq(p,Lots[j].xz)<13*13) clear=false;
                            if (!clear) continue;
                            float h=Model.Elevation(p),lo=h,hi=h;
                            for (int k=0;k<8;k++)
                            {
                                float2 edge=p+float2(cos(k*PI*.25f),sin(k*PI*.25f))*4.9f;
                                float y=Model.Elevation(edge);
                                lo=min(lo,y); hi=max(hi,y);
                            }
                            if (lo<Model.Stage(z)+.48f) continue;
                            float score=hi-lo+.046f*offset+.031f*abs(shift);
                            if (score>=best) continue;
                            best=score;
                            plot=float3(p.x,h,p.y);
                        }
                    }
                    if (plot.y>0) Lots[count++]=plot;
                }
            }

            void Terraces(int target)
            {
                var rng=Geography.Stream(unchecked((uint)Model.Options.Seed*3181+91));
                // Search the entire coast. Once a suitable terrace is found,
                // prefer adjacent lots without crossing the water to reach them.
                for (int slot=0;slot<target;slot++)
                {
                    float best=float.MaxValue;
                    float3 plot=default;
                    for (int j=0;j<370;j++)
                    {
                        float2 p=slot>0 && j<280 ? Lots[0].xz+rng.NextFloat2(-62,62) : rng.NextFloat2(-352,352);
                        if(cmax(abs(p))>354 || cmax(abs(p-Model.Lake))<93) continue;
                        bool free=true;
                        for(int i=0;i<slot;i++) if(distancesq(Lots[i].xz,p)<17*17) free=false;
                        if(!free) continue;
                        float d=Model.Distance(p);
                        if(d<9) continue;
                        float h=Model.Elevation(p),lo=h,hi=h;
                        for(int i=0;i<8;i++)
                        {
                            float2 delta=5.7f*float2(cos(i*PI*.25f),sin(i*PI*.25f));
                            float y=Model.Elevation(p+delta);
                            lo=min(lo,y); hi=max(hi,y);
                        }
                        if(lo<.5f) continue;
                        float cost=hi-lo+.029f*abs(d-17)+(slot>0 ? .018f*distance(Lots[0].xz,p) : 0);
                        if (cost>=best) continue;
                        best=cost;
                        plot=float3(p.x,h,p.y);
                    }
                    if(plot.y<=0) return;
                    Lots[slot]=plot;
                }
            }
        }
    }
}
