using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace EarthSandbox
{
    /// <summary>Water and suspended solid depth in metres. Positive-edge discharges in m²/s.</summary>
    [Serializable]
    public struct Column
    {
        public float Depth, X, Z, Silt;
    }

    /// <summary>
    /// Local-inertia shallow water on a staggered grid. Each face owns one discharge.
    /// Bed includes the change in available space from submerged solid volume.
    /// </summary>
    public sealed class WaterGrid : IDisposable
    {
        public readonly int Width, Height;
        public readonly float Spacing;
        public float Area => Spacing * Spacing;
        public NativeArray<Column> Cells;
        public NativeArray<float> Bed;
        NativeArray<float2> flux,limiter;
        NativeArray<float> seaFlux;
        NativeArray<double3> totals;
        const int Strip=32;
        NativeArray<byte> occupied,active;
        readonly int strips;
        public bool SeaBoundary;
        public float Friction = .055f;
        public double BoundaryVolume { get; private set; }
        public double BoundarySediment { get; private set; }
        public float MaxDepth { get; private set; }

        public WaterGrid(int width, int height, float spacing)
        {
            if (width < 1 || height < 1 || !(spacing > 0)) throw new ArgumentOutOfRangeException();
            Width = width;
            Height = height;
            Spacing = spacing;
            int n = checked(width * height);
            Cells = new NativeArray<Column>(n, Allocator.Persistent);
            Bed = new NativeArray<float>(n, Allocator.Persistent);
            limiter = new NativeArray<float2>(n, Allocator.Persistent);
            flux = new NativeArray<float2>(n, Allocator.Persistent);
            seaFlux = new NativeArray<float>(width, Allocator.Persistent);
            totals = new NativeArray<double3>(height, Allocator.Persistent);
            strips=(width+Strip-1)/Strip;
            occupied=new NativeArray<byte>(height*strips,Allocator.Persistent);
            active=new NativeArray<byte>(height*strips,Allocator.Persistent);
        }

        public float Surface(int i) => Bed[i] + Cells[i].Depth;

        public void Fill(int i, float floor, float level)
        {
            Bed[i] = floor;
            float depth = math.max(0, level - floor);
            Cells[i] = new Column { Depth = depth };
            MaxDepth = math.max(MaxDepth, depth);
        }

        public double Volume()
        {
            double sum = 0;
            for (int i = 0; i < Cells.Length; ++i) sum += Cells[i].Depth;
            return sum * Area;
        }

        // A generated shoreline can meet any side of the domain. Exchange
        // only at submerged perimeter cells. Apply the net exchange before
        // the regular conservative solve and count a corner only once.
        public void ExchangeCoast(float seconds,Swell incoming,int sideEnd=0)
        {
            new Coast
            {
                W=Width,H=Height,Dx=Spacing,Ratio=seconds/Spacing,Offshore=incoming,SideEnd=sideEnd,
                Cells=Cells,Bed=Bed,Totals=totals
            }.Run();
            BoundaryVolume+=totals[0].x*Area;
            BoundarySediment+=totals[0].y*Area;
        }

        [BurstCompile(CompileSynchronously=true)]
        struct Coast : IJob
        {
            public int W,H,SideEnd;
            public float Dx,Ratio;
            public Swell Offshore;
            public NativeArray<Column> Cells;
            [ReadOnly] public NativeArray<float> Bed;
            [WriteOnly] public NativeArray<double3> Totals;

            void Edge(int x,int z,float nx,float nz,ref double3 total)
            {
                int i=z*W+x;
                float floor=Bed[i];
                if (floor>=0) return;
                var column=Cells[i];
                float height=Offshore.Incident((x-.5f*(W-1))*Dx,z*Dx,nx,nz);
                float old=column.Depth,load=column.Silt;
                float response=math.min(1,Ratio*Offshore.CoastSpeed(floor));
                column.Depth=math.max(0,old+(height-(floor+old))*response);
                if (column.Depth<old) column.Silt*=column.Depth/old;
                total.x+=column.Depth-old;
                total.y+=column.Silt-load;
                Cells[i]=column;
            }

            public void Execute()
            {
                double3 total=default;
                for (int x=0;SideEnd==0 && x<W;x++)
                {
                    Edge(x,0,0,1,ref total);
                    if (H>1) Edge(x,H-1,0,-1,ref total);
                }
                int end=SideEnd==0 ? H-1 : SideEnd;
                for (int z=1;z<end;z++)
                {
                    Edge(0,z,1,0,ref total);
                    if (W>1) Edge(W-1,z,-1,0,ref total);
                }
                Totals[0]=total;
            }
        }

        public void Step(float seconds,Swell incoming=default) => Finish(Schedule(seconds,incoming));

        internal JobHandle Schedule(float seconds,Swell incoming)
        {
            // Limit the wave Courant number on each axis. Large edits may require substeps.
            float head=incoming.LongHead;
            int steps = math.max(1, (int)math.ceil(seconds * math.sqrt(9.81f * (MaxDepth+head)) / (.42f * Spacing)));
            var detect=new Detect
            {
                Packed=Cells.Reinterpret<uint4>(),Wet=occupied,W=Width,Count=strips,Sea=SeaBoundary
            };
            var predict=new Faces
            {
                Cells=Cells,Bed=Bed,Flux=flux,W=Width,H=Height,
                Wet=occupied,Active=active,Count=strips,
                Damping=Friction,LongHead=head,Dt=seconds/steps,Dx=Spacing
            };
            var limit=new Limit
            {
                Cells=Cells,Bed=Bed,Flux=flux,Scale=limiter,SeaFlux=seaFlux,Active=active,Count=strips,
                W=Width,Sea=SeaBoundary,Offshore=incoming,Dx=Spacing,Ratio=predict.Dt/Spacing
            };
            var advance=new Transfer
            {
                Cells=Cells,Flux=flux,Scale=limiter,SeaFlux=seaFlux,Active=active,Count=strips,
                W=Width,Sea=SeaBoundary,Totals=totals,Ratio=limit.Ratio
            };

            // Each job index owns one complete row. A pass reads its neighbours
            // only from arrays sealed by the preceding pass. This also lets a
            // previously dry row receive water from either side in this step.
            JobHandle ready=default;
            for (int step=0;step<steps;step++)
            {
                advance.First=step==0;
                if (Cells.Length<8192)
                {
                    detect.Run(Height);
                    predict.Run(Height);
                    limit.Run(Height);
                    advance.Run(Height);
                }
                else
                {
                    var detectWet=detect.Schedule(Height,8,ready);
                    var faces=predict.Schedule(Height,3,detectWet);
                    var factors=limit.Schedule(Height,4,faces);
                    ready=advance.Schedule(Height,4,factors);
                }
            }
            return ready;
        }

        internal void Finish(JobHandle ready)
        {
            ready.Complete();
            BoundaryVolume+=totals[0].x*Area;
            BoundarySediment+=totals[0].y*Area;
            MaxDepth=0;
            for (int z=0;z<Height;z++) MaxDepth=math.max(MaxDepth,(float)totals[z].z);
            if (!math.isfinite(MaxDepth)) throw new ArithmeticException("Invalid water depth");
        }

        public void Dispose()
        {
            if (Cells.IsCreated) Cells.Dispose();
            if (Bed.IsCreated) Bed.Dispose();
            if (flux.IsCreated) flux.Dispose();
            if (limiter.IsCreated) limiter.Dispose();
            if (seaFlux.IsCreated) seaFlux.Dispose();
            if (totals.IsCreated) totals.Dispose();
            if (occupied.IsCreated) occupied.Dispose();
            if (active.IsCreated) active.Dispose();
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Detect : IJobParallelFor
        {
            [ReadOnly] public NativeArray<uint4> Packed;
            [WriteOnly,NativeDisableParallelForRestriction] public NativeArray<byte> Wet;
            public int W,Count;
            public bool Sea;

            // Scan the current columns every substep. Rain, re-entry, excavation
            // and the user can change any column before the next prediction.
            // Include the old discharges: a newly drained face must be cleared.
            public void Execute(int z)
            {
                int start=z*W;
                for (int k=0;k<Count;k++)
                {
                    int low=start+k*Strip,high=math.min(low+Strip,start+W);
                    uint4 any=0;
                    for (int i=low;i<high;i++) any|=Packed[i];
                    Wet[z*Count+k]=(byte)((any.x|any.y|any.z)!=0 || Sea && z==0 ? 1 : 0);
                }
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Faces : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Column> Cells;
            [ReadOnly] public NativeArray<float> Bed;
            [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<float2> Flux;
            public int W,H,Count;
            [ReadOnly] public NativeArray<byte> Wet;
            [NativeDisableParallelForRestriction] public NativeArray<byte> Active;
            public float Damping,Dt,Dx;

            // Four independent faces share a neighbour load. Keep the same order
            // of operations as the single-lane edge, including the donor limit.
            float4 Discharge(float4 q,float4 ba,float4 da,float4 bb,float4 db)
            {
                float4 a=ba+da,b=bb+db;
                float4 h=math.max(a,b)-math.max(ba,bb);
                bool4 open=(da+db>0) & (h>1e-6f);
                if (!math.any(open)) return 0;
                h=math.max(1e-6f,h);
                float4 pressure=h,head=0;
                float4 drag=Damping*(1+.08f*math.abs(q)/math.max(.0025f,h*h));
                float4 bore=math.saturate((math.abs(a-b)-.045f*h)/(.32f*h));
                // Preserve incoming long waves over the shelf but keep the
                // regular friction and slope limiter in shallow wash.
                if (LongHead>0)
                {
                    // A crest must not run twice as fast as its own foot.
                    // Linearise pressure about still water over the shelf.
                    // Restore free-surface acceleration and swash at land.
                    float4 depth=-math.max(ba,bb);
                    float4 offshore=math.smoothstep(.15f,5.5f,depth);
                    float4 reference=math.max(0,depth)+LongHead;
                    float4 runup=math.min(h,math.max(2.3f,reference));
                    pressure=math.lerp(runup,reference,offshore);
                    float4 shelf=math.saturate((h-.6f)*.24f);
                    drag*=1-.87f*shelf;
                    // Lose energy over the whole breaking region, not just at
                    // its leading step. Braking that step alone piles water up.
                    float4 bedDepth=math.max(0,depth);
                    float4 excess=math.saturate((h-1.72f*bedDepth-1)/(7+.9f*bedDepth));
                    drag+=(.087f+.21f*math.saturate((14-bedDepth)/11))*excess*excess;
                    bore*=(1-.87f*shelf)*(1-.58f*offshore);
                    // Incoming water retains some of its velocity head as
                    // it enters a thin layer in front of the crest.
                    head=LongHead*math.saturate((h-.35f)*.37f)*math.saturate((depth+1.5f)*.2f);
                }
                drag+=bore*math.sqrt(9.81f*h)/Dx;
                float4 drive=9.81f*(Dt/Dx)*pressure*(a-b);
                float4 flux=(q+drive)/(1+Dt*drag);
                float4 donor=math.min(h,math.select(db,da,flux>0));
                float4 kinetic=math.max(donor,head);
                float4 limit=donor*math.min(.45f*Dx/Dt,math.lerp(2.12f,1.12f,math.saturate(donor-1.2f))*math.sqrt(9.81f*kinetic));
                return math.select(0,math.clamp(flux,-limit,limit),open);
            }

            // Inland faces can carry momentum from the upstream face into
            // thinning water. Spend the velocity head on the bed step before
            // allowing a wet front across it. The same donor limiter and silt
            // transport still account for all the water crossing this face.
            float Swash(int i,bool alongX,float ba,float da,float bb,float db,float baseFlow)
            {
                if (ba==bb) return baseFlow;
                bool forward=bb>ba;
                float depth=forward ? da : db;
                float next=forward ? db : da;
                if (depth<.012f || next>1.4f || depth<next*.65f) return baseFlow;
                int stride=alongX ? 1 : W;
                int source=forward ? i-stride : i+stride;
                if (alongX ? (forward ? i%W==0 : i%W>=W-2) :
                    (forward ? i<W : i>=W*(H-2))) return baseFlow;
                var upstream=Cells[source];
                float sign=forward ? 1 : -1;
                float supply=sign*(alongX ? upstream.X : upstream.Z);
                if (supply<=.003f) return baseFlow;
                int behind=forward ? source : source+stride;
                float incident=math.max(depth,Cells[behind].Depth);
                float u=math.min(supply/incident,2.25f*math.sqrt(9.81f*incident));
                float climb=math.abs(bb-ba);
                float head=u*u*(.5f/9.81f);
                float clear=math.min(depth,depth+head-climb);
                if (clear<=0) return baseFlow;
                float speed=math.sqrt(math.max(0,u*u-19.62f*math.max(0,climb-depth+next)));
                float carry=clear*speed;
                float q=sign*baseFlow;
                if (carry<=q) return baseFlow;
                float blend=math.min(.45f,u*Dt/Dx)*math.saturate(1.4f-next);
                return sign*math.lerp(q,carry,blend);
            }

            public float LongHead;

            // Disperse short, steepening fronts along their own axes.
            // Only mix the previous face momentum. The same donor-limited
            // flux still carries depth and silt out of one cell into the next.
            void Spread(ref Column c,int i,int start,int end)
            {
                if (c.Depth<=.02f || Bed[i]<=-12) return;
                float f=math.min(.21f,11*Dt)*math.saturate((Bed[i]+12)*.125f);
                if (i>start && i+1<end)
                    c.X+=f*(Cells[i-1].X+Cells[i+1].X-2*c.X);
                if (i>=W && i+W<Cells.Length)
                    c.Z+=f*(Cells[i-W].Z+Cells[i+W].Z-2*c.Z);
            }

            float4 Floors(int i) => new float4(Bed[i],Bed[i+1],Bed[i+2],Bed[i+3]);

            public void Execute(int z)
            {
                for (int strip=0;strip<Count;strip++)
                {
                    int k=z*Count+strip;
                    // A one-strip halo includes both consumers of every face, even
                    // the first time water reaches a previously dry row.
                    bool run=Wet[k]!=0 || strip>0 && Wet[k-1]!=0 || strip+1<Count && Wet[k+1]!=0 ||
                        z>0 && Wet[k-Count]!=0 || z+1<H && Wet[k+Count]!=0;
                    int begin=z*W+strip*Strip,end=math.min(begin+Strip,(z+1)*W);
                    if (!run)
                    {
                        // Only the transition to dry needs a clear. A neighbour
                        // still reads the shared edge while this strip sleeps.
                        if (Active[k]!=0)
                        {
                            for (int j=begin;j<end;j++) Flux[j]=default;
                            Active[k]=0;
                        }
                        continue;
                    }
                    Active[k]=1;
                    int i=begin;
                    int rowEnd=(z+1)*W;
                    if (z+1<H)
                    {
                        for (;i+3<end && i+4<rowEnd;i+=4)
                        {
                            Column a=Cells[i],b=Cells[i+1],c=Cells[i+2],d=Cells[i+3];
                            float4 ground=Floors(i),depth=new float4(a.Depth,b.Depth,c.Depth,d.Depth);
                            float4 across=new float4(b.Depth,c.Depth,d.Depth,Cells[i+4].Depth);
                            float4 edge=new float4(ground.yzw,Bed[i+4]);
                            int n=i+W;
                            float4 above=new float4(Cells[n].Depth,Cells[n+1].Depth,Cells[n+2].Depth,Cells[n+3].Depth);
                            if (LongHead>0 && math.any((ground> -12) & (depth>.02f)))
                            {
                                Spread(ref a,i,rowEnd-W,rowEnd);
                                Spread(ref b,i+1,rowEnd-W,rowEnd);
                                Spread(ref c,i+2,rowEnd-W,rowEnd);
                                Spread(ref d,i+3,rowEnd-W,rowEnd);
                            }
                            float4 u=Discharge(new float4(a.X,b.X,c.X,d.X),ground,depth,edge,across);
                            float4 v=Discharge(new float4(a.Z,b.Z,c.Z,d.Z),ground,depth,Floors(n),above);
                            if (math.any((depth+across>.012f) & (math.min(depth,across)<1.4f)))
                                for(int j=0;j<4;j++) u[j]=Swash(i+j,true,ground[j],depth[j],edge[j],across[j],u[j]);
                            if (math.any((depth+above>.012f) & (math.min(depth,above)<1.4f)))
                                for(int j=0;j<4;j++) v[j]=Swash(i+j,false,ground[j],depth[j],Bed[n+j],above[j],v[j]);
                            Flux[i]=new float2(u.x,v.x);
                            Flux[i+1]=new float2(u.y,v.y);
                            Flux[i+2]=new float2(u.z,v.z);
                            Flux[i+3]=new float2(u.w,v.w);
                        }
                    }
                    for (;i<end;i++)
                    {
                        var c=Cells[i];
                        float floor=Bed[i];
                        if (LongHead>0) Spread(ref c,i,rowEnd-W,rowEnd);
                        float u=i+1<rowEnd ? Discharge(c.X,floor,c.Depth,Bed[i+1],Cells[i+1].Depth).x : 0;
                        float v=z+1<H ? Discharge(c.Z,floor,c.Depth,Bed[i+W],Cells[i+W].Depth).x : 0;
                        if (i+1<rowEnd) u=Swash(i,true,floor,c.Depth,Bed[i+1],Cells[i+1].Depth,u);
                        if (z+1<H) v=Swash(i,false,floor,c.Depth,Bed[i+W],Cells[i+W].Depth,v);
                        Flux[i]=new float2(u,v);
                    }
                }
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Limit : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Column> Cells;
            [ReadOnly] public NativeArray<float> Bed;
            [ReadOnly] public NativeArray<float2> Flux;
            [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<float2> Scale;
            [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<float> SeaFlux;
            public int W,Count;
            [ReadOnly] public NativeArray<byte> Active;
            public bool Sea;
            public Swell Offshore;
            public float Dx,Ratio;

            public void Execute(int z)
            {
                for (int strip=0;strip<Count;strip++)
                {
                    int k=z*Count+strip;
                    if (Active[k]==0) continue;
                    int begin=strip*Strip,end=math.min(begin+Strip,W);
                    for (int x=begin,i=z*W+begin;x<end;x++,i++)
                    {
                        var c=Cells[i];
                        var f=Flux[i];
                        // Limit all outward faces together, including the open coast.
                        float outflow=math.max(0,f.x)+math.max(0,f.y);
                        if (x!=0) outflow-=math.min(0,Flux[i-1].x);
                        if (z!=0) outflow-=math.min(0,Flux[i-W].y);
                        else if (Sea)
                        {
                            // Specify only the incoming characteristic. The outgoing
                            // part (including a disturbance from inside) can escape.
                            float xi=(x-.5f*(W-1))*Dx;
                            float floor=Bed[i];
                            float q=(Offshore.Incident(xi)-(floor+c.Depth))*Offshore.CoastSpeed(floor);
                            SeaFlux[x]=q;
                            outflow-=math.min(0,q);
                        }
                        float scale=outflow*Ratio>c.Depth ? c.Depth/(outflow*Ratio) : 1;
                        Scale[i]=new float2(scale,c.Silt>0 && c.Depth>0 ? c.Silt/c.Depth : 0);
                    }
                }
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Transfer : IJobParallelFor
        {
            [NativeDisableParallelForRestriction] public NativeArray<Column> Cells;
            [ReadOnly] public NativeArray<float2> Flux,Scale;
            [ReadOnly] public NativeArray<float> SeaFlux;
            public NativeArray<double3> Totals;
            public int W,Count;
            [ReadOnly] public NativeArray<byte> Active;
            public bool Sea,First;
            public float Ratio;

            // Both consumers of a face use the identical upwind limiter and
            // concentration, even when the donor is in another worker's row.
            float2 Transport(float q,int from,int to)
            {
                var s=Scale[q<0 ? to : from];
                float flow=q*s.x;
                return new float2(flow,flow*s.y);
            }

            public void Execute(int z)
            {
                double3 total=First ? default : Totals[z];
                float deepest=(float)total.z;
                for (int strip=0;strip<Count;strip++)
                {
                    int k=z*Count+strip;
                    if (Active[k]==0) continue;
                    int begin=strip*Strip,end=math.min(begin+Strip,W);
                    int first=z*W+begin;
                    float2 west=begin==0 ? default : Transport(Flux[first-1].x,first-1,first);
                    for (int x=begin,i=z*W+begin;x<end;x++,i++)
                    {
                        var c=Cells[i];
                        float2 f=Flux[i];
                        float2 east=Transport(f.x,i,i+1);
                        float2 north=Transport(f.y,i,i+W);
                        float2 south=z==0 ? default : Transport(Flux[i-W].y,i-W,i);
                        float incoming=west.y+south.y;
                        if (Sea && z==0)
                        {
                            south.x=SeaFlux[x];
                            if (south.x<0)
                            {
                                south.x*=Scale[i].x;
                                float exported=south.x*Scale[i].y;
                                incoming+=exported;
                                total.y+=Ratio*exported;
                            }
                            total.x+=Ratio*south.x;
                        }
                        c.X=east.x;
                        c.Z=north.x;
                        c.Silt=math.max(0,c.Silt+Ratio*(incoming-east.y-north.y));
                        c.Depth=math.max(0,c.Depth+Ratio*((west.x-east.x)+(south.x-north.x)));
                        deepest=math.max(deepest,c.Depth);
                        Cells[i]=c;
                        west=east;
                    }
                }
                total.z=deepest;
                Totals[z]=total;
            }
        }
    }
}
