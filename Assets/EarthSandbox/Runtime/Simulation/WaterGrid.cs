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

        public void Step(float seconds,Swell incoming=default)
        {
            // Limit the wave Courant number on each axis. Large edits may require substeps.
            int steps = math.max(1, (int)math.ceil(seconds * math.sqrt(9.81f * MaxDepth) / (.42f * Spacing)));
            var predict=new Faces
            {
                Cells=Cells,Bed=Bed,Flux=flux,W=Width,H=Height,
                Damping=Friction,Dt=seconds/steps,Dx=Spacing
            };
            var limit=new Limit
            {
                Cells=Cells,Bed=Bed,Flux=flux,Scale=limiter,SeaFlux=seaFlux,
                W=Width,Sea=SeaBoundary,Offshore=incoming,Dx=Spacing,Ratio=predict.Dt/Spacing
            };
            var advance=new Transfer
            {
                Cells=Cells,Flux=flux,Scale=limiter,SeaFlux=seaFlux,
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
                    predict.Run(Height);
                    limit.Run(Height);
                    advance.Run(Height);
                }
                else
                {
                    var faces=predict.Schedule(Height,4,ready);
                    var factors=limit.Schedule(Height,4,faces);
                    ready=advance.Schedule(Height,4,factors);
                }
            }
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
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Faces : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Column> Cells;
            [ReadOnly] public NativeArray<float> Bed;
            [WriteOnly, NativeDisableParallelForRestriction] public NativeArray<float2> Flux;
            public int W,H;
            public float Damping,Dt,Dx;

            float Discharge(float q, float ba, float da, int neighbour)
            {
                float db = Cells[neighbour].Depth;
                if (da + db <= 0) return 0;
                float bb = Bed[neighbour], a = ba + da, b = bb + db;
                float h = math.max(a, b) - math.max(ba, bb);
                if (h <= 1e-6f) return 0;
                // A wall above both surfaces closes the face. Equal surfaces generate no current.
                float drive = 9.81f * (Dt / Dx) * h * (a - b);
                float drag = Damping * (1 + .08f * math.abs(q) / math.max(.0025f, h * h));
                // Suppress hydraulic-jump ringing without damping small-amplitude reflected waves.
                float bore = math.saturate((math.abs(a - b) - .045f * h) / (.32f * h));
                drag += bore * math.sqrt(9.81f * h) / Dx;
                float flux = (q + drive) / (1 + Dt * drag);
                float donor = math.min(h, flux > 0 ? da : db);
                float limit = donor * math.min(.45f * Dx / Dt, 1.12f * math.sqrt(9.81f * donor));
                return math.clamp(flux, -limit, limit);
            }

            public void Execute(int z)
            {
                for (int x=0,i=z*W;x<W;x++,i++)
                {
                    var c=Cells[i];
                    float floor=Bed[i];
                    float u=x+1<W ? Discharge(c.X,floor,c.Depth,i+1) : 0;
                    float v=z+1<H ? Discharge(c.Z,floor,c.Depth,i+W) : 0;
                    Flux[i]=new float2(u,v);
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
            public int W;
            public bool Sea;
            public Swell Offshore;
            public float Dx,Ratio;

            public void Execute(int z)
            {
                for (int x=0,i=z*W;x<W;x++,i++)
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
                        float q=(Offshore.Incident(xi)-(floor+c.Depth))*math.sqrt(math.max(0,-9.81f*floor));
                        SeaFlux[x]=q;
                        outflow-=math.min(0,q);
                    }
                    float scale=outflow*Ratio>c.Depth ? c.Depth/(outflow*Ratio) : 1;
                    Scale[i]=new float2(scale,c.Silt>0 && c.Depth>0 ? c.Silt/c.Depth : 0);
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
            public int W;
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
                for (int x=0,i=z*W;x<W;x++,i++)
                {
                    var c=Cells[i];
                    float2 f=Flux[i];
                    float2 east=Transport(f.x,i,i+1);
                    float2 north=Transport(f.y,i,i+W);
                    float2 west=x==0 ? default : Transport(Flux[i-1].x,i-1,i);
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
                }
                total.z=deepest;
                Totals[z]=total;
            }
        }

        internal void Record(RecordBuffer r)
        {
            BoundaryVolume=r.Value(BoundaryVolume);
            BoundarySediment=r.Value(BoundarySediment);
            MaxDepth=r.Value(MaxDepth);
            SeaBoundary=r.Value(SeaBoundary);
            Friction=r.Value(Friction);
        }
    }
}
