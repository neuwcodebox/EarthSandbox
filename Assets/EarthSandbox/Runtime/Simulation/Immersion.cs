using System.Collections.Generic;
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

        struct Range
        {
            public int Start,Hull,End;
        }

        struct HullState
        {
            public Range Range;
            public Matrix4x4 Pose;
            public bool WasWet,Occupied;
            public float Unit,Span,Volume;
            public Vector3 Size,Centre,Linear,Angular;
            public Quaternion Inverse;
            public float Material;
        }

        readonly List<Piece> pending=new List<Piece>();
        readonly Dictionary<ShapeLibrary.Shape,Range> locations=new Dictionary<ShapeLibrary.Shape,Range>();
        NativeList<Vector3> nodes;
        NativeList<HullState> inputs;
        NativeList<Result> results;
        NativeArray<float> kernel,next;
        NativeArray<int> touched;
        int count;

        void Allocate()
        {
            kernel=new NativeArray<float>(Width*Width+2*Width,Allocator.Persistent);
            inputs=new NativeList<HullState>(64,Allocator.Persistent);
            results=new NativeList<Result>(64,Allocator.Persistent);
            nodes=new NativeList<Vector3>(8192,Allocator.Persistent);
            next=new NativeArray<float>(N*N,Allocator.Persistent);
            touched=new NativeArray<int>(N*N,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
        }

        public void Dispose()
        {
            if (nodes.IsCreated) nodes.Dispose();
            if (inputs.IsCreated) inputs.Dispose();
            if (results.IsCreated) results.Dispose();
            if (kernel.IsCreated) kernel.Dispose();
            if (next.IsCreated) next.Dispose();
            if (touched.IsCreated) touched.Dispose();
        }

        // Mesh geometry is immutable, including after a uniform melt. Cache its
        // sampling rule once per shape. A split installs two new rules.
        Range Locate(ShapeLibrary.Shape shape)
        {
            if (locations.TryGetValue(shape,out var range)) return range;
            range.Start=nodes.Length;
            range.Hull=range.Start+shape.Samples.Length;
            range.End=range.Hull+shape.Hull.Length;
            nodes.ResizeUninitialized(range.End);
            NativeArray<Vector3>.Copy(shape.Samples,0,nodes.AsArray(),range.Start,shape.Samples.Length);
            NativeArray<Vector3>.Copy(shape.Hull,0,nodes.AsArray(),range.Hull,shape.Hull.Length);
            locations.Add(shape,range);
            return range;
        }

        internal void Enqueue(Piece piece,bool measure)
        {
            var pose=piece.Node.localToWorldMatrix;
            if ((!measure || !piece.InWater && piece.Submerged==0) && !MayTouch(piece,pose)) return;
            var shape=piece.Shape;
            var state=new HullState {
                Range=Locate(shape),Pose=pose,
                Span=HeightSpan(piece,pose),Unit=piece.Volume/shape.Samples.Length,Volume=piece.Volume,
                WasWet=piece.InWater,Occupied=piece.Submerged>0
            };
            if (!measure)
            {
                var body=piece.Body;
                state.Inverse=Quaternion.Inverse(piece.Rotation);
                state.Centre=body.worldCenterOfMass;
                state.Linear=body.linearVelocity;
                state.Angular=body.angularVelocity;
                state.Size=piece.Size;
                state.Material=piece.Density;
            }
            inputs.Add(state);
            pending.Add(piece);
        }

        // One call per pass. Preserve body ordering inside Burst, including
        // reactions on columns that the next active body is about to sample.
        void Evaluate(bool measure,float dt)
        {
            results.ResizeUninitialized(inputs.Length);
            new Integrate {
                Nodes=nodes.AsArray(),Input=inputs.AsArray(),Output=results.AsArray(),
                Ground=basin.Ground,Bed=basin.Water.Bed,Water=basin.Water.Cells,
                Measurement=measure,Kernel=kernel,Next=next,Touched=touched,Count=count,Dt=dt
            }.Run();
            count=results[results.Length-1].Touched;
            inputs.Clear();
        }

        [BurstCompile(CompileSynchronously=true,FloatMode=FloatMode.Strict)]
        struct Integrate : IJob
        {
            [ReadOnly] public NativeArray<Vector3> Nodes;
            [ReadOnly] public NativeArray<float> Ground,Bed;
            [ReadOnly] public NativeArray<HullState> Input;
            public NativeArray<Column> Water;
            [WriteOnly] public NativeArray<Result> Output;
            public NativeArray<float> Kernel,Next;
            [WriteOnly] public NativeArray<int> Touched;
            public bool Measurement;
            public int Count;
            public float Dt;

            public void Execute()
            {
                for (int slot=0;slot<Input.Length;slot++)
                {
                    var state=Input[slot];
                    Accumulate(in state,slot);
                }
            }

            void Push(Vector3 p,Vector3 impulse,float range)
            {
                int ceil = Mathf.CeilToInt(range);
                float normalization = 2/(Mathf.PI*range*range);
                for (int z=-ceil;z<=ceil;z++)
                for (int x=-ceil;x<=ceil;x++)
                {
                    float r2 = (z*z+x*x)/(range*range);
                    if (r2>=1 || !Basin.Contains(p.x+x,p.z+z)) continue;
                    int i=Basin.Cell(p.x+x,p.z+z);
                    var c = Water[i];
                    if (c.Depth<.02f) continue;
                    float weight = (1-r2)*normalization;
                    c.X += Mathf.Clamp(impulse.x*weight,-.45f*c.Depth,.45f*c.Depth);
                    c.Z += Mathf.Clamp(impulse.z*weight,-.45f*c.Depth,.45f*c.Depth);
                    Water[i]=c;
                }
            }

            void Accumulate(in HullState state,int slot)
            {
                Result sum=default;
                sum.Gap=float.MaxValue;
                float scale=Measurement && state.Unit>.054f ? Clamp(.58f*Pow(state.Volume,1f/3f),1,MaxReach*.5f) : 0;
                for (int i=state.Range.Start;i<state.Range.Hull;i++)
                {
                    Vector3 p=state.Pose.MultiplyPoint3x4(Nodes[i]);
                    if (!Basin.Contains(p.x,p.z)) continue;
                    var c=Basin.ReadColumn(Ground,Bed,Water,p);
                    if (!c.HasSurface || c.Level<p.y-.5f*state.Span) continue;
                    float f=Immersion(c.Level,p.y,state.Span);
                    float v=state.Unit*f;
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
                        p.y-=(1-f)*.5f*state.Span;
                        Vector3 r=p-state.Centre;
                        Vector3 velocity=state.Linear+Vector3.Cross(state.Angular,r)-c.Current;
                        Vector3 drag=-velocity*(v*Drag(velocity,state.Inverse,state.Size,state.Material,Dt));
                        Vector3 df=drag+Vector3.up*Buoyancy(v);
                        sum.Force+=df;
                        sum.Torque+=Vector3.Cross(r,df);
                        sum.Reaction-=drag;
                    }
                }

                // Use the actual hull for first entry or exit. Rotating a long
                // edge onto the water must not wait for a volume sample to cross.
                if (Measurement && (state.Occupied!=(sum.Volume>0) || !state.WasWet || sum.Volume<.15f*state.Volume))
                {
                    for (int i=state.Range.Hull;i<state.Range.End;i++)
                    {
                        Vector3 p=state.Pose.MultiplyPoint3x4(Nodes[i]);
                        if (!Basin.Contains(p.x,p.z)) continue;
                        var c=Basin.ReadColumn(Ground,Bed,Water,p);
                        if (!c.HasSurface || p.y-c.Level>=sum.Gap) continue;
                        sum.Gap=p.y-c.Level;
                        sum.Point=new Vector3(p.x,c.Level,p.z);
                    }
                }
                sum.Touched=Count;
                if (!Measurement && sum.Force.sqrMagnitude>0 && sum.Reaction.sqrMagnitude>.25f)
                    Push(state.Centre,sum.Reaction*(Dt/Density),Max(1.5f,Pow(state.Volume,.33333f)));
                Output[slot]=sum;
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
