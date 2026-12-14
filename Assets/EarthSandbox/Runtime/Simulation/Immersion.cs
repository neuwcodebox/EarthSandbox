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
            public Vector3 Force,Torque,Reaction,At;
            public float Volume,Weight,Gap;
            public Vector3 Cut,Point;
            public int Touched;
        }

        struct Range
        {
            public int Start,Hull,End;
            public bool Grouped;
        }

        struct HullState
        {
            public Range Range;
            public Matrix4x4 Pose;
            public bool WasWet,Occupied,Forces;
            public int Reuse;
            public float Unit,Span,Volume;
            public Vector3 Size,Centre,Linear,Angular;
            public Quaternion Inverse;
            public float Material;
        }

        struct Extent
        {
            public Matrix4x4 Pose;
            public Vector3 Half,Slice;
            public bool WasWet;
        }

        readonly List<Piece> candidates=new List<Piece>();
        NativeList<Extent> bounds;
        NativeList<int> close;
        readonly List<Piece> pending=new List<Piece>();
        readonly Dictionary<ShapeLibrary.Shape,Range> locations=new Dictionary<ShapeLibrary.Shape,Range>();
        readonly Dictionary<ShapeLibrary.Shape,Range> reduced=new Dictionary<ShapeLibrary.Shape,Range>();
        NativeList<Vector4> nodes;
        NativeList<Vector3> widths;
        NativeList<HullState> inputs;
        NativeList<Result> results,loads;
        NativeArray<float> kernel,next;
        NativeArray<int> touched;
        int count;

        void Allocate()
        {
            kernel=new NativeArray<float>(Width*Width+2*Width,Allocator.Persistent);
            bounds=new NativeList<Extent>(128,Allocator.Persistent);
            close=new NativeList<int>(128,Allocator.Persistent);
            inputs=new NativeList<HullState>(64,Allocator.Persistent);
            results=new NativeList<Result>(64,Allocator.Persistent);
            loads=new NativeList<Result>(64,Allocator.Persistent);
            nodes=new NativeList<Vector4>(8192,Allocator.Persistent);
            widths=new NativeList<Vector3>(8192,Allocator.Persistent);
            next=new NativeArray<float>(N*N,Allocator.Persistent);
            touched=new NativeArray<int>(N*N,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
        }

        public void Dispose()
        {
            if (bounds.IsCreated) bounds.Dispose();
            if (close.IsCreated) close.Dispose();
            if (nodes.IsCreated) nodes.Dispose();
            if (widths.IsCreated) widths.Dispose();
            if (inputs.IsCreated) inputs.Dispose();
            if (results.IsCreated) results.Dispose();
            if (loads.IsCreated) loads.Dispose();
            if (kernel.IsCreated) kernel.Dispose();
            if (next.IsCreated) next.Dispose();
            if (touched.IsCreated) touched.Dispose();
        }

        // Cluster neighbouring nodes only when a pile enters the water. The
        // original volume and first moment survive, including cut corners.
        // Long shafts retain multiple sections and the full outer hull still
        // determines first contact. Keep the chosen rule for this body's life.
        internal bool Crowded { get; set; }
        internal int NextStride=1;
        const int Limit=8*9*8;
        readonly Vector4[] cells=new Vector4[Limit];
        readonly Vector3[] lower=new Vector3[Limit],upper=new Vector3[Limit];

        Range Locate(ShapeLibrary.Shape shape,bool grouped)
        {
            var index=grouped ? reduced : locations;
            if (index.TryGetValue(shape,out var range)) return range;
            range.Grouped=grouped;
            range.Start=nodes.Length;
            if (grouped)
            {
                int x=shape.Slice.x<.16f ? RoundToInt(1/shape.Slice.x) : 2;
                int y=shape.Slice.y<.16f ? RoundToInt(1/shape.Slice.y) : 2;
                int z=shape.Slice.z<.16f || x>4 ? RoundToInt(1/shape.Slice.z) : 2;
                System.Array.Clear(cells,0,x*y*z);
                foreach (var s in shape.Samples)
                {
                    int ix=Clamp((int)((s.x+.5f)*x),0,x-1);
                    int iy=Clamp((int)((s.y+.5f)*y),0,y-1);
                    int iz=Clamp((int)((s.z+.5f)*z),0,z-1);
                    int slot=ix+x*(iy+y*iz);
                    if (cells[slot].w==0) lower[slot]=upper[slot]=s;
                    else
                    {
                        lower[slot]=Vector3.Min(lower[slot],s);
                        upper[slot]=Vector3.Max(upper[slot],s);
                    }
                    cells[slot]+=new Vector4(s.x,s.y,s.z,1);
                }
                for (int j=0;j<x*y*z;j++)
                {
                    Vector4 c=cells[j];
                    if (c.w==0) continue;
                    Vector3 at=new Vector3(c.x/c.w,c.y/c.w,c.z/c.w);
                    nodes.Add(new Vector4(at.x,at.y,at.z,c.w));
                    // Restrict the footprint at sloped cut faces.
                    widths.Add(shape.Slice+2*Vector3.Min(at-lower[j],upper[j]-at));
                }
            }
            else
            {
                foreach (var s in shape.Samples) nodes.Add(new Vector4(s.x,s.y,s.z,1));
            }
            range.Hull=nodes.Length;
            foreach (var s in shape.Hull) nodes.Add(new Vector4(s.x,s.y,s.z,0));
            range.End=nodes.Length;
            widths.ResizeUninitialized(range.End);
            index.Add(shape,range);
            return range;
        }

        // Cull dry bodies as one batch. Collect velocities and the integration
        // lattice only for the survivors, retaining their original order.
        [BurstCompile(CompileSynchronously=true)]
        struct Cull : IJob
        {
            [ReadOnly] public NativeArray<Extent> Bounds;
            [ReadOnly] public NativeArray<Column> Water;
            [ReadOnly] public NativeArray<float> Bed;
            public NativeList<int> Close;
            public void Execute()
            {
                for (int i=0;i<Bounds.Length;i++)
                {
                    var b=Bounds[i];
                    if (b.WasWet || MayTouch(b.Pose,b.Half,b.Slice,Water,Bed)) Close.Add(i);
                }
            }
        }

        internal void Enqueue(Piece piece,bool measure,bool advance=false)
        {
            // After the solve the new pose is already available. In a pile,
            // evaluate drag and buoyancy on small debris while integrating its
            // displaced volume. The water state is at most one step old. Consume
            // the pair of opposing forces together, and only on the next step.
            bool reusable=piece.Volume==piece.OriginalVolume && piece.OriginalVolume<1.15f &&
                piece.Kind!=PieceKind.Ice && piece.Kind!=PieceKind.Log;
            if (advance && Crowded && reusable && !piece.Dormant)
            {
                piece.LoadStep=log.Tick+NextStride;
                piece.LoadSlot=-1;
            }
            if (!measure && reusable && piece.LoadStep==log.Tick)
            {
                int slot=piece.LoadSlot;
                if (slot<0 || loads[slot].Force.sqrMagnitude==0) return;
                inputs.Add(new HullState { Reuse=slot+1,Volume=piece.Volume });
                pending.Add(piece);
                return;
            }
            var pose=piece.Node.localToWorldMatrix;
            bool wet=measure && (piece.InWater || piece.Submerged!=0);
            if (!Crowded)
            {
                if (wet || MayTouch(piece,pose)) EnqueueWet(piece,measure,pose);
                return;
            }
            bounds.Add(new Extent { Pose=pose,Half=piece.Shape.HalfExtent,Slice=piece.Shape.Slice,WasWet=wet });
            candidates.Add(piece);
        }

        void Collect(bool measure)
        {
            if (candidates.Count==0) return;
            close.Clear();
            new Cull { Bounds=bounds.AsArray(),Water=basin.Water.Cells,Bed=basin.Water.Bed,Close=close }.Run();
            for (int i=0;i<close.Length;i++)
            {
                int j=close[i];
                EnqueueWet(candidates[j],measure,bounds[j].Pose);
            }
            bounds.Clear();
            candidates.Clear();
        }

        void EnqueueWet(Piece piece,bool measure,in Matrix4x4 pose)
        {
            var shape=piece.Shape;
            if (!piece.SampledFluid)
            {
                piece.GroupedFluid=Crowded && piece.OriginalVolume<1.15f &&
                    piece.Kind!=PieceKind.Ice && piece.Kind!=PieceKind.Log && shape.Samples.Length>24;
                piece.SampledFluid=true;
            }
            var rule=Locate(shape,piece.GroupedFluid);
            var state=new HullState {
                Range=rule,Pose=pose,
                Span=HeightSpan(shape.Slice,pose),Unit=piece.Volume/shape.Samples.Length,Volume=piece.Volume,
                WasWet=piece.InWater,Occupied=piece.Submerged>0
            };
            state.Forces=!measure || piece.LoadStep==log.Tick+NextStride;
            if (state.Forces)
            {
                if (measure) piece.LoadSlot=pending.Count;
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

        // Both the cached and direct responses are applied before simulation.
        void Evaluate(bool measure,float dt)
        {
            results.ResizeUninitialized(inputs.Length);
            new Integrate {
                Nodes=nodes.AsArray(),Widths=widths.AsArray(),Input=inputs.AsArray(),Output=results.AsArray(),
                Loads=loads.AsArray(),
                Ground=basin.Ground,Bed=basin.Water.Bed,Water=basin.Water.Cells,
                Measurement=measure,Kernel=kernel,Next=next,Touched=touched,Count=count,Dt=dt
            }.Run();
            count=results[results.Length-1].Touched;
            inputs.Clear();
        }

        [BurstCompile(CompileSynchronously=true,FloatMode=FloatMode.Strict)]
        struct Integrate : IJob
        {
            [ReadOnly] public NativeArray<Vector4> Nodes;
            [ReadOnly] public NativeArray<Vector3> Widths;
            [ReadOnly] public NativeArray<float> Ground,Bed;
            [ReadOnly] public NativeArray<HullState> Input;
            [ReadOnly] public NativeArray<Result> Loads;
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
                    var sum=state.Reuse>0 ? Loads[state.Reuse-1] : Accumulate(in state);
                    sum.Touched=Count;
                    if (!Measurement && sum.Force.sqrMagnitude>0 && sum.Reaction.sqrMagnitude>.25f)
                        Push(sum.At,sum.Reaction*(Dt/Density),Max(1.5f,Pow(state.Volume,.33333f)));
                    Output[slot]=sum;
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

            Result Accumulate(in HullState state)
            {
                Result sum=default;
                sum.Gap=float.MaxValue;
                float scale=Measurement && state.Unit>.054f ? Clamp(.58f*Pow(state.Volume,1f/3f),1,MaxReach*.5f) : 0;
                for (int i=state.Range.Start;i<state.Range.Hull;i++)
                {
                    var node=Nodes[i];
                    Vector3 p=state.Pose.MultiplyPoint3x4(node);
                    if (!Basin.WetLevel(Ground,Bed,Water,p,out float level)) continue;
                    float span=state.Range.Grouped ? HeightSpan(Widths[i],state.Pose) : state.Span;
                    if (level<p.y-.5f*span) continue;
                    float f=Immersion(level,p.y,span);
                    float v=state.Unit*node.w*f;
                    if (Measurement)
                    {
                        if (f<1)
                        {
                            float weight=f*(1-f)*node.w;
                            sum.Cut+=new Vector3(p.x,level,p.z)*weight;
                            sum.Weight+=weight;
                        }
                        sum.Volume+=v;
                        Displace(p,level,v,scale);
                    }
                    if (state.Forces)
                    {
                        p.y-=(1-f)*.5f*span;
                        Vector3 r=p-state.Centre;
                        Vector3 velocity=state.Linear+Vector3.Cross(state.Angular,r)-Basin.CurrentAt(Water,Basin.Cell(p.x,p.z));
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
                        if (!Basin.WetLevel(Ground,Bed,Water,p,out float level) || p.y-level>=sum.Gap) continue;
                        sum.Gap=p.y-level;
                        sum.Point=new Vector3(p.x,level,p.z);
                    }
                }
                sum.At=state.Centre;
                return sum;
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
