using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    public sealed partial class FluidContact
    {
        const int MaxReach=6;
        const int Width=2*MaxReach;

        struct Result
        {
            public Vector3 Force,Torque,Reaction;
            public float Volume,Weight,Gap;
            public Vector3 Cut,Point;
            public int Touched;
        }

        NativeArray<Vector3> nodes;
        NativeArray<Result> result;
        NativeArray<float> kernel,next;
        NativeArray<int> touched;
        int count;

        void Allocate()
        {
            kernel=new NativeArray<float>(Width*Width+2*Width,Allocator.Persistent);
            result=new NativeArray<Result>(1,Allocator.Persistent);
            next=new NativeArray<float>(N*N,Allocator.Persistent);
            touched=new NativeArray<int>(N*N,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
        }

        public void Dispose()
        {
            if (nodes.IsCreated) nodes.Dispose();
            if (result.IsCreated) result.Dispose();
            if (kernel.IsCreated) kernel.Dispose();
            if (next.IsCreated) next.Dispose();
            if (touched.IsCreated) touched.Dispose();
        }

        // Run to completion for each wet body. A drag reaction must be visible
        // to the next body, even if both enter the same column in this step.
        Integrate Prepare(Piece piece,in Matrix4x4 pose,bool measure)
        {
            var shape=piece.Shape;
            int samples=shape.Samples.Length;
            int hull=measure ? shape.Hull.Length : 0;
            if (!nodes.IsCreated || nodes.Length<samples+hull)
            {
                if (nodes.IsCreated) nodes.Dispose();
                nodes=new NativeArray<Vector3>(NextPowerOfTwo(samples+hull),Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            }
            NativeArray<Vector3>.Copy(shape.Samples,nodes,samples);
            if (hull>0) NativeArray<Vector3>.Copy(shape.Hull,0,nodes,samples,hull);
            return new Integrate {
                Nodes=nodes,Length=samples,End=samples+hull,Pose=pose,
                Span=HeightSpan(piece,pose),Unit=piece.Volume/samples,Volume=piece.Volume,
                Ground=basin.Ground,Bed=basin.Water.Bed,Water=basin.Water.Cells,
                Measurement=measure,WasWet=piece.InWater,Occupied=piece.Submerged>0,
                Output=result,Kernel=kernel,Next=next,Touched=touched,Count=count
            };
        }

        [BurstCompile(CompileSynchronously=true,FloatMode=FloatMode.Strict)]
        struct Integrate : IJob
        {
            [ReadOnly] public NativeArray<Vector3> Nodes;
            [ReadOnly] public NativeArray<float> Ground,Bed;
            [ReadOnly] public NativeArray<Column> Water;
            [WriteOnly] public NativeArray<Result> Output;
            public NativeArray<float> Kernel,Next;
            [WriteOnly] public NativeArray<int> Touched;
            public int Length,End,Count;
            public Matrix4x4 Pose;
            public bool Measurement,WasWet,Occupied;
            public float Unit,Span,Volume;
            public Vector3 Size,Centre,Linear,Angular;
            public Quaternion Inverse;
            public float Material,Dt;

            public void Execute()
            {
                Result sum=default;
                sum.Gap=float.MaxValue;
                float scale=Measurement && Unit>.054f ? Clamp(.58f*Pow(Volume,1f/3f),1,MaxReach*.5f) : 0;
                for (int i=0;i<Length;i++)
                {
                    Vector3 p=Pose.MultiplyPoint3x4(Nodes[i]);
                    if (!Basin.Contains(p.x,p.z)) continue;
                    var c=Basin.ReadColumn(Ground,Bed,Water,p);
                    if (!c.HasSurface || c.Level<p.y-.5f*Span) continue;
                    float f=Immersion(c.Level,p.y,Span);
                    float v=Unit*f;
                    if (Measurement)
                    {
                        if (f<1)
                        {
                            float weight=f*(1-f);
                            sum.Cut+=new Vector3(p.x,c.Level,p.z)*weight;
                            sum.Weight+=weight;
                        }
                        sum.Volume+=v;
                        Displace(p,c.Level,v,scale);
                    }
                    else
                    {
                        p.y-=(1-f)*.5f*Span;
                        Vector3 r=p-Centre;
                        Vector3 velocity=Linear+Vector3.Cross(Angular,r)-c.Current;
                        Vector3 drag=-velocity*(v*Drag(velocity,Inverse,Size,Material,Dt));
                        Vector3 df=drag+Vector3.up*Buoyancy(v);
                        sum.Force+=df;
                        sum.Torque+=Vector3.Cross(r,df);
                        sum.Reaction-=drag;
                    }
                }

                // Use the actual hull for first entry or exit. Rotating a long
                // edge onto the water must not wait for a volume sample to cross.
                if (Measurement && (Occupied!=(sum.Volume>0) || !WasWet || sum.Volume<.15f*Volume))
                {
                    for (int i=Length;i<End;i++)
                    {
                        Vector3 p=Pose.MultiplyPoint3x4(Nodes[i]);
                        if (!Basin.Contains(p.x,p.z)) continue;
                        var c=Basin.ReadColumn(Ground,Bed,Water,p);
                        if (!c.HasSurface || p.y-c.Level>=sum.Gap) continue;
                        sum.Gap=p.y-c.Level;
                        sum.Point=new Vector3(p.x,c.Level,p.z);
                    }
                }
                sum.Touched=Count;
                Output[0]=sum;
            }

            void Deposit(int index,float share)
            {
                if (share<=0) return;
                if (Next[index]==0) Touched[Count++]=index;
                Next[index]+=share;
            }

            void Spline(int offset,int reach,float f,float invScale)
            {
                for (int i=0;i<2*reach;i++)
                {
                    float t=Abs((i+1-reach-f)*invScale);
                    float a=Max(0,2-t),b=Max(0,1-t);
                    Kernel[offset+i]=a*a*a-4*b*b*b;
                }
            }

            // A broad hull needs a wider kernel. Normalize after clipping the
            // columns on dry land or outside the grid to preserve displacement.
            void Displace(Vector3 p,float level,float volume,float scale)
            {
                float x=p.x+Basin.Radius,z=p.z+Basin.Radius;
                int ix=Min((int)x,N-2),iz=Min((int)z,N-2);
                float u=x-ix,v=z-iz;
                if (scale>0)
                {
                    int reach=CeilToInt(2*scale);
                    int x0=ix+1-reach,z0=iz+1-reach;
                    int left=Max(0,-x0),right=Min(2*reach,N-x0);
                    int lower=Max(0,-z0),upper=Min(2*reach,N-z0);
                    Spline(0,reach,u,1/scale);
                    Spline(Width,reach,v,1/scale);
                    int n=2*Width;
                    float sum=0;
                    for (int j=lower;j<upper;j++)
                    for (int k=left;k<right;k++)
                    {
                        int ground=2*((j+z0)*Basin.GroundSide+k+x0);
                        float shore=Clamp01((level-Ground[ground])/.37f);
                        float w=Kernel[k]*Kernel[Width+j]*shore;
                        Kernel[n++]=w;
                        sum+=w;
                    }
                    if (sum>.0001f)
                    {
                        float unit=volume/sum;
                        n=2*Width;
                        for (int j=lower;j<upper;j++)
                        for (int k=left;k<right;k++)
                            Deposit((j+z0)*N+k+x0,unit*Kernel[n++]);
                        return;
                    }
                }
                int i=ix+iz*N;
                Deposit(i,(1-u)*(1-v)*volume);
                Deposit(i+1,u*(1-v)*volume);
                Deposit(i+N,(1-u)*v*volume);
                Deposit(i+N+1,u*v*volume);
            }
        }
    }
}
