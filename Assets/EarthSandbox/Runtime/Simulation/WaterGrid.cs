using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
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
        NativeArray<float2> limiter;
        NativeArray<int2> bounds;
        NativeArray<float> northSilt, seaFlux;
        NativeArray<double> result;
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
            bounds = new NativeArray<int2>(height, Allocator.Persistent);
            northSilt = new NativeArray<float>(width, Allocator.Persistent);
            seaFlux = new NativeArray<float>(width, Allocator.Persistent);
            result = new NativeArray<double>(3, Allocator.Persistent);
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
            var job = new Integrate
            {
                Cells = Cells, Bed = Bed, Scale = limiter, Rows = bounds, NorthSilt = northSilt, SeaFlux = seaFlux, Result = result,
                W = Width, H = Height, Sea = SeaBoundary, Offshore = incoming, Damping = Friction,
                Substeps = steps, Dt = seconds / steps, Dx = Spacing
            };
            job.Run();
            BoundaryVolume += result[0] * Area;
            BoundarySediment += result[1] * Area;
            MaxDepth = (float)result[2];
            if (!math.isfinite(MaxDepth)) throw new ArithmeticException("Invalid water depth");
        }

        public void Dispose()
        {
            if (Cells.IsCreated) Cells.Dispose();
            if (Bed.IsCreated) Bed.Dispose();
            if (bounds.IsCreated) bounds.Dispose();
            if (limiter.IsCreated) limiter.Dispose();
            if (northSilt.IsCreated) northSilt.Dispose();
            if (seaFlux.IsCreated) seaFlux.Dispose();
            if (result.IsCreated) result.Dispose();
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Integrate : IJob
        {
            public NativeArray<Column> Cells;
            [ReadOnly] public NativeArray<float> Bed;
            public NativeArray<float2> Scale;
            public NativeArray<int2> Rows;
            public NativeArray<float> NorthSilt, SeaFlux;
            public NativeArray<double> Result;
            public int W, H, Substeps;
            public bool Sea;
            public Swell Offshore;
            public float Damping, Dt, Dx;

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

            bool Empty(int i)
            {
                Column c = Cells[i];
                return c.Depth == 0 && c.X == 0 && c.Z == 0;
            }

            int2 ActiveSpan(int row)
            {
                var current = Rows[row];
                var south = Rows[math.max(0, row - 1)];
                var north = Rows[math.min(row + 1, H - 1)];
                return new int2(math.max(0, math.min(current.x - 1, math.min(south.x, north.x))),
                    math.min(W, math.max(current.y + 1, math.max(south.y, north.y))));
            }

            public void Execute()
            {
                float ratio = Dt / Dx;
                double net = 0, sediment = 0;
                float deepest = 0;
                for (int step = 0; step < Substeps; ++step)
                {
                    // Include dry receiving cells; no camera or arbitrary distance threshold is involved.
                    for (int z = 0; z < H; ++z)
                    {
                        int l = 0, r = W, first = z * W;
                        if (!Sea || z != 0)
                        {
                            while (l < W && Empty(first + l)) ++l;
                            while (r > 0 && Empty(first + r - 1)) --r;
                        }
                        Rows[z] = new int2(l, r);
                    }

                    for (int z = 0; z < H; ++z)
                    {
                        int2 span = ActiveSpan(z);
                        for (int x = span.x, i = z * W + x; x < span.y; ++x, ++i)
                        {
                            var c = Cells[i];
                            float floor = Bed[i];
                            c.X = x + 1 < W ? Discharge(c.X, floor, c.Depth, i + 1) : 0;
                            c.Z = z + 1 < H ? Discharge(c.Z, floor, c.Depth, i + W) : 0;
                            Cells[i] = c;
                            // West and south faces are already evaluated. Limit ALL outgoing faces together.
                            float outflow = math.max(0, c.X) + math.max(0, c.Z);
                            if (x != 0) outflow -= math.min(0, Cells[i - 1].X);
                            if (z != 0) outflow -= math.min(0, Cells[i - W].Z);
                            else if (Sea)
                            {
                                // Specify only the incoming characteristic. The outgoing
                                // part (including a disturbance from inside) can escape.
                                float xi=(x-.5f*(W-1))*Dx;
                                float level=floor+c.Depth;
                                SeaFlux[x]=(Offshore.Incident(xi)-level)*math.sqrt(math.max(0,-9.81f*floor));
                                outflow -= math.min(0, SeaFlux[x]);
                            }
                            float scale = outflow * ratio > c.Depth ? c.Depth / (outflow * ratio) : 1;
                            Scale[i] = new float2(scale, c.Silt > 0 && c.Depth > 0 ? c.Silt / c.Depth : 0);
                        }
                    }

                    float eastSilt = 0;
                    for (int z = 0; z < H; ++z)
                    {
                        int2 span = ActiveSpan(z);
                        for (int x = span.x, i = z * W + x; x < span.y; ++x, ++i)
                        {
                            var c = Cells[i];
                            float2 sx = Scale[c.X < 0 ? i + 1 : i];
                            float2 sz = Scale[c.Z < 0 ? i + W : i];
                            c.X *= sx.x;
                            c.Z *= sz.x;
                            float west = x == 0 ? 0 : Cells[i - 1].X;
                            float south = z == 0 ? 0 : Cells[i - W].Z;
                            float loadX = c.X * sx.y, loadZ = c.Z * sz.y;
                            float incoming = (west == 0 ? 0 : eastSilt) + (south == 0 ? 0 : NorthSilt[x]);
                            if (Sea && z == 0)
                            {
                                south = SeaFlux[x];
                                if (south < 0)
                                {
                                    south *= Scale[i].x;
                                    float exported = south * Scale[i].y;
                                    incoming += exported;
                                    sediment += ratio * exported;
                                }
                                net += ratio * south;
                            }
                            c.Silt = math.max(0, c.Silt + ratio * (incoming - loadX - loadZ));
                            eastSilt = loadX;
                            NorthSilt[x] = loadZ;
                            c.Depth = math.max(0, c.Depth + ratio * ((west - c.X) + (south - c.Z)));
                            deepest = math.max(deepest, c.Depth);
                            Cells[i] = c;
                        }
                    }
                }
                Result[0] = net;
                Result[1] = sediment;
                Result[2] = deepest;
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
