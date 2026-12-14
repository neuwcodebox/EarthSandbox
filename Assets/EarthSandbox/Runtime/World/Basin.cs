using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    public struct SurfaceSample
    {
        public float Level, Depth, Silt;
        public Vector3 Current;
        public bool HasSurface => Depth>Basin.Film;
    }

    /// <summary>Shared, editable bed and hydraulic domain. Origin is the centre of the catchment.</summary>
    public sealed class Basin : IDisposable
    {
        // Below this thickness water wets the bed and still flows.
        // It does not form a separate sheet for hulls, rays or the eye.
        public const float Film=.029f;
        internal const float ShoreTolerance=.043f;
        public const int Radius = 384, Span = Radius * 2, Side = Span + 1;
        public const int GroundSide = Span * 2 + 1;
        public const float Interval = .5f;
        public readonly Geography Shape;
        public readonly WaterGrid Water;
        public readonly Vector3 Lake, Bluff, Pier, Outlet, Mouth, Grove;
        public NativeArray<float> Ground, Original;
        // Local saturation of the exposed bed. This is a surface property, never mobile water.
        public NativeArray<byte> BankWetness;
        public double SpringVolume { get; private set; }

        public Basin(WorldOptions options)
        {
            Shape = new Geography(options);
            Water = new WaterGrid(Side, Side, 1) { SeaBoundary = Shape.ThroughRiver, Friction = .12f };
            Ground = new NativeArray<float>(GroundSide * GroundSide, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            Original = new NativeArray<float>(Ground.Length, Allocator.Persistent, NativeArrayOptions.UninitializedMemory);
            BankWetness = new NativeArray<byte>(Side * Side, Allocator.Persistent);
            try
            {
                new Generate { Values = Ground, Model = Shape }.Schedule(Ground.Length, 256).Complete();
                Ground.CopyTo(Original);
                for (int z = 0; z < Side; z++)
                {
                    float stage = Shape.Stage(z - Radius);
                    for (int x = 0; x < Side; x++)
                    {
                        int i=x+z*Side;
                        Water.Fill(i, Ground[2*x+2*z*GroundSide],stage);
                        if (Water.Cells[i].Depth>.012f) BankWetness[i]=255;
                    }
                }
                Lake = new Vector3(Shape.Lake.x, Shape.Level, Shape.Lake.y);
                Bluff = FindBank(Lake.z + Shape.Radius.y * .035f, -1, Shape.Level);
                Pier = FindBank(Lake.z - Shape.Radius.y * .6f, -1, Shape.Level + .6f);
                Grove = FindBank(Lake.z + Shape.Radius.y * .19f, 1, Shape.Level + 3.8f);
                Outlet = Shape.ThroughRiver ? ChannelPoint(Shape.Outlet-13) : NarrowWater();
                Mouth = Shape.ThroughRiver ? ChannelPoint(Shape.Mouth) : Lake;
            }
            catch { Dispose(); throw; }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Generate : IJobParallelFor
        {
            public Geography Model;
            [WriteOnly] public NativeArray<float> Values;
            public void Execute(int i)
            {
                float2 p = new float2(i % GroundSide, i / GroundSide) * Interval - Radius;
                Values[i] = Model.Elevation(p);
            }
        }

        Vector3 FindBank(float z, int sign, float elevation)
        {
            float x = Lake.x;
            while (abs(x) < Radius - 2 && Height(x, z) < elevation) x += sign * .125f;
            return new Vector3(x, Height(x, z), z);
        }

        // Prefer a shallow neck open upstream, even in a landlocked world.
        Vector3 NarrowWater()
        {
            Vector3 point=Lake;
            float best=float.MaxValue;
            for (int z=-340;z<=340;z+=6)
            for (int x=-340;x<=340;x+=6)
            {
                float depth=-Water.Bed[Cell(x,z)];
                if (depth<.33f || depth>5 || Water.Bed[Cell(x,z+7)]>-.15f) continue;
                float score=abs(depth-1.5f)+max(0,-Water.Bed[Cell(x-13,z)])+max(0,-Water.Bed[Cell(x+13,z)])
                    +.002f*(abs(x-Lake.x)+abs(z-Lake.z))+max(0,Water.Bed[Cell(x,z-7)]);
                if(score>=best) continue;
                best=score;
                point=new Vector3(x,0,z);
            }
            return point;
        }
        public Vector3 Upstream => Shape.ThroughRiver ?
            new Vector3(Shape.Channel(Outlet.z+2)-Shape.Channel(Outlet.z-2),0,4).normalized : Vector3.forward;

        Vector3 ChannelPoint(float z) => new Vector3(Shape.Channel(z), Shape.Stage(z), z);

        public static bool Contains(float x, float z) => abs(x) <= Radius && abs(z) <= Radius;

        public static int Cell(float x, float z)
        {
            return clamp((int)round(x) + Radius, 0, Span) + clamp((int)round(z) + Radius, 0, Span) * Side;
        }

        public static Vector2 XZ(int cell) => new Vector2(cell % Side - Radius, cell / Side - Radius);

        public float Height(float x, float z) => TerrainAt(Ground,x,z);

        internal static float TerrainAt(NativeArray<float> ground,float x,float z)
        {
            // Same diagonal as the collider, including halfway across a freshly cut tile edge.
            float gx = clamp((x + Radius) * 2, 0, GroundSide - 1);
            float gz = clamp((z + Radius) * 2, 0, GroundSide - 1);
            int ix = min((int)gx, GroundSide - 2), iz = min((int)gz, GroundSide - 2);
            int i = ix + iz * GroundSide;
            float u = gx - ix, v = gz - iz;
            float a = ground[i], b = ground[i + 1], c = ground[i + GroundSide], d = ground[i + GroundSide + 1];
            return u + v <= 1 ? a + u * (b - a) + v * (c - a)
                              : d + (1 - u) * (c - d) + (1 - v) * (b - d);
        }

        public Vector3 Normal(float x,float z) => NormalAt(Ground,x,z);

        internal static Vector3 NormalAt(NativeArray<float> ground,float x,float z) =>
            new Vector3(TerrainAt(ground,x-.5f,z)-TerrainAt(ground,x+.5f,z),1,
                        TerrainAt(ground,x,z-.5f)-TerrainAt(ground,x,z+.5f)).normalized;

        public SurfaceSample Sample(Vector3 p) => ReadColumn(Ground,Water.Bed,Water.Cells,p);

        // A dry or merely damp neighbourhood cannot quench a hot face.
        // The same four columns and shoreline rule as the full sample are
        // used whenever a body might be immersed.
        internal bool SubmergedAt(Vector3 p)
        {
            var cells=Water.Cells;
            int x=clamp((int)(p.x+Radius),0,Span-1),z=clamp((int)(p.z+Radius),0,Span-1);
            int i=x+z*Side;
            if (cells[i].Depth<=Film && cells[i+1].Depth<=Film &&
                cells[i+Side].Depth<=Film && cells[i+Side+1].Depth<=Film) return false;
            var water=Sample(p);
            return water.Depth>.032f && water.Level>p.y-.013f;
        }

        // Hull integration asks only for a wet surface. Dry patches need no
        // terrain read. Uniformly wet patches cannot contain a clipped corner.
        // At a shoreline defer to the full mixed wet/dry interpolation below.
        internal static bool WetLevel(NativeArray<float> ground,NativeArray<float> bed,
            NativeArray<Column> water,Vector3 p,out float level)
        {
            level=0;
            if (!Contains(p.x,p.z)) return false;
            float gx=p.x+Radius,gz=p.z+Radius;
            int ix=min((int)gx,Span-1),iz=min((int)gz,Span-1);
            int i=ix+iz*Side;
            float a=water[i].Depth,b=water[i+1].Depth,c=water[i+Side].Depth,d=water[i+Side+1].Depth;
            if (min(min(a,b),min(c,d))<=Film)
            {
                if (max(max(a,b),max(c,d))<=Film) return false;
                var sample=ReadColumn(ground,bed,water,p);
                level=sample.Level;
                return sample.HasSurface;
            }
            float u=gx-ix,v=gz-iz;
            float l=(1-u)*(1-v),r=u*(1-v),m=(1-u)*v,n=u*v;
            level=(l*(bed[i]+a)+r*(bed[i+1]+b)+m*(bed[i+Side]+c)+n*(bed[i+Side+1]+d))/(l+r+m+n);
            return level-TerrainAt(ground,p.x,p.z)>Film;
        }

        internal static Vector3 CurrentAt(NativeArray<Column> water,int index)
        {
            var c=water[index];
            return new Vector3(c.X+(index%Side==0 ? 0 : water[index-1].X),0,
                c.Z+(index<Side ? 0 : water[index-Side].Z))*(.5f/max(.09f,c.Depth));
        }

        internal static SurfaceSample ReadColumn(NativeArray<float> ground,NativeArray<float> bed,
            NativeArray<Column> water,Vector3 p)
        {
            float gx = clamp(p.x + Radius, 0, Span), gz = clamp(p.z + Radius, 0, Span);
            int ix = min((int)gx, Span - 1), iz = min((int)gz, Span - 1), i = ix + iz * Side;
            float u = gx - ix, v = gz - iz;
            float weight=0, level=0, thickness=0, low=float.MaxValue;
            float floor = TerrainAt(ground,p.x,p.z);
            for (int j = 0; j < 4; ++j)
            {
                int k = i + (j & 1) + (j >> 1) * Side;
                float w = ((j & 1) == 0 ? 1 - u : u) * (j < 2 ? 1 - v : v);
                if (w<=0) continue;
                float h=water[k].Depth;
                thickness+=w*h;
                if (h<=Film)
                {
                    low=min(low,bed[k]);
                    continue;
                }
                level += w * (bed[k]+h);
                weight += w;
            }
            // Do not interpolate the absolute elevations of thin rain films.
            // On a steep slope that would bridge a cut with invisible water.
            float depth;
            if (weight<.001f)
            {
                depth=min(Film,thickness);
                level=floor+depth;
            }
            else
            {
                level/=weight;
                depth=level-floor;
                // A pool can meet a rising bank at a level waterline. If the
                // neighbouring cell is lower and still dry, the advancing
                // front can supply only its local share of the water column.
                if (low+ShoreTolerance<level && depth>thickness)
                {
                    depth=thickness;
                    level=floor+depth;
                }
            }
            if (depth<=0) return new SurfaceSample { Level=floor };
            int index = Cell(p.x, p.z);
            Column c = water[index];
            return new SurfaceSample
            {
                Level = level, Depth = depth, Silt = c.Silt / max(.01f, c.Depth),
                Current = CurrentAt(water,index)
            };
        }

        public void Flow(float dt,Swell incoming=default) => Water.Finish(ScheduleFlow(dt,incoming));

        internal JobHandle ScheduleFlow(float dt,Swell incoming)
        {
            if (!Shape.ThroughRiver)
            {
                Water.ExchangeCoast(dt,incoming);
                return Water.Schedule(dt,incoming);
            }
            // The through-river uses its own south flux, but its side
            // coasts below the mouth can also admit oblique long waves.
            if (incoming.A.Active || incoming.B.Active)
                Water.ExchangeCoast(dt,incoming,(int)(Shape.Mouth+Radius)+1);
            // A distributed spring feeds the lake. The outlet is free to close or move.
            int spring = Cell(Lake.x, Lake.z + Shape.Radius.y * .42f);
            float volume = 13 * dt;
            for (int z = -5; z <= 5; ++z)
            for (int x = -5; x <= 5; ++x)
            {
                int i = spring + x + z * Side;
                var c = Water.Cells[i];
                c.Depth += volume / 121;
                Water.Cells[i] = c;
            }
            SpringVolume += volume;
            return Water.Schedule(dt,incoming);
        }

        public void Dispose()
        {
            if (Original.IsCreated) Original.Dispose();
            if (Ground.IsCreated) Ground.Dispose();
            if (BankWetness.IsCreated) BankWetness.Dispose();
            Water.Dispose();
        }
    }
}
