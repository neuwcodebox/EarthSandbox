using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    /// <summary>Horizontal low-frequency field. Pressure in Pa for the air layer,
    /// vertical particle velocity in m/s for the shallow elastic layer. The two
    /// grids have different resolution, impedance and propagation speed.</summary>
    public sealed class WaveField : IDisposable
    {
        public enum Medium { Air, Ground, Shear }
        public readonly Medium Type;
        public readonly int N, Spacing, Substeps;
        readonly float dt;
        public NativeArray<float> Value, Rate;
        // Positive edge transmission, squared Courant number, velocity retention.
        NativeArray<float4> coefficients;
        int revision=-1;
        float lastSpeed;

        public WaveField(Medium type)
        {
            Type=type;
            bool air=type==Medium.Air;
            Spacing=air ? 4 : 6;
            N=Basin.Span/Spacing+1;
            Substeps=type==Medium.Ground ? 4 : 3;
            dt=SimulationClock.StepSeconds/Substeps;
            Value=new NativeArray<float>(N*N,Allocator.Persistent);
            Rate=new NativeArray<float>(N*N,Allocator.Persistent);
            coefficients=new NativeArray<float4>(N*N,Allocator.Persistent);
        }

        public void Dispose()
        {
            if (Value.IsCreated) Value.Dispose();
            if (Rate.IsCreated) Rate.Dispose();
            if (coefficients.IsCreated) coefficients.Dispose();
        }

        public void Clear()
        {
            new Reset { Values=Value, Velocities=Rate }.Run();
        }

        [BurstCompile(CompileSynchronously=true)]
        struct Reset : IJob
        {
            public NativeArray<float> Values,Velocities;
            public void Execute()
            {
                for (int i=0;i<Values.Length;i++) Values[i]=Velocities[i]=0;
            }
        }

        // Re-read modified heights. Neighbouring cells share the very same
        // transmission factor. Reducing a step at a cliff face removes its echo.
        public void MediumAt(Basin basin,int terrainRevision,float speed,NativeArray<int> patches=default)
        {
            bool stable=Type!=Medium.Air || abs(lastSpeed-speed)<.1f;
            if (revision==terrainRevision && stable) return;
            bool local=stable && revision>=0 && revision+1==terrainRevision &&
                patches.IsCreated && patches.Length>0 && patches.Length<GroundChanges.Side*GroundChanges.Side/4;
            // Do not mix sound speeds across the edge of a freshly dug hole.
            if (!local) lastSpeed=speed;
            revision=terrainRevision;
            var map=new Map {
                Air=Type==Medium.Air,Shear=Type==Medium.Shear,N=N,Stride=Spacing*2,Mesh=basin.Ground,Initial=basin.Original,
                Cells=coefficients,Sound=clamp(lastSpeed,295,369),Time=dt,Factor=dt/Spacing
            };
            if (local) new UpdateLinks { Medium=map,Patches=patches }.Run();
            else map.Run();
        }

        [BurstCompile(CompileSynchronously=true)]
        struct UpdateLinks : IJob
        {
            public Map Medium;
            [ReadOnly] public NativeArray<int> Patches;

            public void Execute()
            {
                int stride=Medium.Stride;
                for (int n=0;n<Patches.Length;n++)
                {
                    int id=Patches[n];
                    int x=id%GroundChanges.Side*8,z=id/GroundChanges.Side*8;
                    // A coefficient is stored on the negative side of a link.
                    // Include the outgoing links from the left and lower neighbours.
                    Medium.Refresh(max(0,(x+stride-1)/stride-1),min(Medium.N-1,(x+7)/stride),
                                   max(0,(z+stride-1)/stride-1),min(Medium.N-1,(z+7)/stride));
                }
            }
        }

        [BurstCompile(CompileSynchronously=true)]
        struct Map : IJob
        {
            public bool Air,Shear;
            public int N,Stride;
            public float Sound,Time,Factor;
            [ReadOnly] public NativeArray<float> Mesh,Initial;
            [WriteOnly] public NativeArray<float4> Cells;

            float Across(float diff)
            {
                // Cliff faces reflect most of the horizontal component. Retain
                // a weak transmitted component for energy diffracting overhead.
                float wall=saturate((abs(diff)*.5f-.6f)*.46f);
                return 1-.992f*wall*wall*(3-2*wall);
            }

            public void Execute() => Refresh(0,N-1,0,N-1);

            public void Refresh(int left,int right,int bottom,int top)
            {
                const int g=Basin.GroundSide;
                for (int j=bottom;j<=top;j++)
                for (int i=left;i<=right;i++)
                {
                    int k=(i+j*g)*Stride;
                    float height=Mesh[k];
                    float x=i<N-1 ? Mesh[k+Stride]-height : 0;
                    float z=j<N-1 ? Mesh[k+g*Stride]-height : 0;
                    float excavation=Initial[k]-height;
                    float bedrock=saturate(.2f+excavation*.34f+max(abs(x),abs(z))*.07f);
                    float speed=Air ? Sound : lerp(338,890,bedrock)*(Shear ? .57f : 1);
                    float damping=Air ? 1.25f : lerp(5.1f,2.35f,bedrock)*(Shear ? .69f : 1);
                    int edge=min(min(i,j),N-1-max(i,j));
                    float sponge=saturate(1-edge/10f);
                    float kappa=speed*Factor;
                    // Smooth absorption through the outer ten samples.
                    float friction=1/(1+Time*(damping+sponge*sponge*490));
                    Cells[j*N+i]=new float4(Air ? Across(x) : 1,Air ? Across(z) : 1,kappa*kappa,friction);
                }
            }
        }

        public void Disturb(Vector3 point,float radius,float amplitude)
        {
            float x=(point.x+Basin.Radius)/Spacing,z=(point.z+Basin.Radius)/Spacing;
            float r=max(radius/Spacing,2.5f);
            for (int j=max(1,(int)floor(z-r));j<=min(N-2,(int)ceil(z+r));j++)
            for (int i=max(1,(int)floor(x-r));i<=min(N-2,(int)ceil(x+r));i++)
            {
                float t=max(0,1-((x-i)*(x-i)+(z-j)*(z-j))/(r*r));
                Value[i+N*j]+=amplitude*t*t;
            }
        }

        Integrate Solver() => new Integrate { N=N,Count=Substeps,Now=Value,Velocity=Rate,Links=coefficients };

        public void Step() => Solver().Run();
        internal JobHandle ScheduleStep() => Solver().Schedule();

        [BurstCompile(CompileSynchronously=true)]
        struct Integrate : IJob
        {
            public int N,Count;
            public NativeArray<float> Now,Velocity;
            [ReadOnly] public NativeArray<float4> Links;
            public void Execute()
            {
                for (int step=0;step<Count;step++)
                {
                    for (int row=1;row<N-1;row++)
                    for (int i=row*N+1;i<(row+1)*N-1;i++)
                    {
                        float4 c=Links[i];
                        float a=Now[i];
                        float sum=(Now[i+1]-a)*c.x+(Now[i-1]-a)*Links[i-1].x+
                            (Now[i+N]-a)*c.y+(Now[i-N]-a)*Links[i-N].y;
                        Velocity[i]=(Velocity[i]+sum*c.z)*c.w;
                    }
                    for (int i=N;i<Now.Length-N;i++) Now[i]+=Velocity[i];
                }
            }
        }

        public float Sample(float x,float z)
        {
            if (!Basin.Contains(x,z)) return 0;
            x=(x+Basin.Radius)/Spacing;
            z=(z+Basin.Radius)/Spacing;
            int i=min((int)x,N-2),j=min((int)z,N-2);
            int k=i+j*N;
            return lerp(lerp(Value[k],Value[k+1],x-i),lerp(Value[k+N],Value[k+N+1],x-i),z-j);
        }

        internal Samples Readout => new Samples { N=N,Spacing=Spacing,Value=Value };

        internal struct Samples
        {
            public int N,Spacing;
            [ReadOnly] public NativeArray<float> Value;

            public Vector2 Gradient(int k)
            {
                int col=k%N;
                if (k<N || k>=Value.Length-N || col==0 || col==N-1) return default;
                return new Vector2(Value[k-1]-Value[k+1],Value[k-N]-Value[k+N])*.5f;
            }

            public int Index(Vector3 p)
            {
                return clamp((int)round((p.x+Basin.Radius)/Spacing),0,N-1)+
                    clamp((int)round((p.z+Basin.Radius)/Spacing),0,N-1)*N;
            }
        }
    }
}
