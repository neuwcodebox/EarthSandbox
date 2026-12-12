using System;
using Unity.Mathematics;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    [Serializable]
    public struct WorldOptions
    {
        public int Seed;
        public float Mountains, Coast, TreeCover, Settlement, Climate, Season;
        public static WorldOptions Default => new WorldOptions
        {
            Seed = 1729, Mountains = .61f, Coast = .48f, TreeCover = .66f, Settlement = .4f,
            Climate = .54f, Season = .44f
        };
    }

    /// <summary>World coordinates in metres. Drainage and shorelines are shared by the preview and the full grid.</summary>
    public struct Geography
    {
        public const int Version = 2;
        public WorldOptions Options;
        public float2 Lake, Radius;
        public float Level, Outlet, Mouth;
        public float2 Phase;
        float turn, delta, bend, slope, coastZ, breadth, side;

        // CreateFromIndex reserves 0xffffffff. Reducing every index modulo that
        // value used to give the common signed seeds -1 and 0 identical terrain.
        public static Unity.Mathematics.Random Stream(uint index) => index == uint.MaxValue
            ? new Unity.Mathematics.Random(0x8df45167u)
            : Unity.Mathematics.Random.CreateFromIndex(index);

        public Geography(WorldOptions options)
        {
            Options = options;
            var random = Stream(unchecked((uint)options.Seed));
            Phase = random.NextFloat2(-436, 436);
            if (options.Seed == -1) Phase.x += 179.53f;
            Lake = new float2(random.NextFloat(-21, 21), random.NextFloat(53, 70));
            Radius = new float2(random.NextFloat(42, 62), random.NextFloat(41, 53));
            Level = random.NextFloat(5.2f, 7.5f);
            Outlet = Lake.y - Radius.y;
            turn = random.NextFloat(-1.2f, 1.2f);
            delta = random.NextFloat(-31, 31);
            bend = random.NextFloat(12, 22);
            breadth = random.NextFloat(5.4f, 7);
            side = random.NextBool() ? -1 : 1;
            slope = random.NextFloat(-.135f, .135f);
            coastZ = lerp(-141, -77, options.Coast);
            Mouth = coastZ + 21;
        }

        public float Stage(float z) => Level * smoothstep(Mouth, Outlet - 5, z);

        public float Channel(float z)
        {
            float u = saturate((Outlet + 14 - z) / (Outlet + 14 - coastZ));
            return Lake.x + delta * u + side * bend * (sin(8.2f * u + turn) - sin(turn))
                * smoothstep(0, .32f, u) + 3.2f * sin(17 * u) * u;
        }

        public float Shore(float x)
        {
            return coastZ + slope * x + 18 * noise.snoise(new float2(x * .0062f, Phase.x))
                + 5 * noise.snoise(new float2(Phase.y, x * .019f));
        }

        public float Cliff(float2 p)
        {
            float2 d = (p - Lake) / Radius;
            return smoothstep(.22f, .83f, -d.x) * (1 - smoothstep(.17f, .96f, abs(d.y)));
        }

        static float SmoothUnion(float a, float b, float k)
        {
            float h = max(k - abs(a - b), 0) / k;
            return min(a, b) - h * h * k * .25f;
        }

        public float Distance(float2 p)
        {
            float2 q = p * .027f + Phase;
            float shoreNoise = 2.8f * noise.snoise(q) + 1.1f * noise.snoise(q * 2.6f);
            float sea = p.y - Shore(p.x) + shoreNoise;
            float2 basin = (p - Lake) / Radius;
            float lake = (length(basin) - 1) * Radius.y + 6.3f * noise.snoise(q * .39f) + shoreNoise;
            float estuary = 1 - smoothstep(coastZ - 5, Mouth + 18, p.y);
            float width = breadth + 10 * estuary + 1.6f * sin(p.y * .118f + turn);
            float offset = p.x - Channel(p.y);
            float river = max(abs(offset) - width + shoreNoise * .41f, p.y - Outlet - 19);
            // Submerged lip on the inside of a bend becomes an exposed sand bar.
            float bar = 1 - length(new float2((offset - side * 2) * .32f, (p.y - Mouth + 3) * .09f));
            river = max(river, 4.2f * bar);
            return SmoothUnion(SmoothUnion(lake, river, 7), sea, 13);
        }

        static float Ridged(float2 p)
        {
            float s = 0;
            float weight = .66f;
            for (int i = 0; i < 6; i++)
            {
                float n = 1 - abs(noise.snoise(p));
                s += weight * n * n;
                p = new float2(p.x * 1.56f + p.y * 1.27f, p.y * 1.56f - p.x * 1.27f);
                weight *= .405f;
            }
            return s;
        }

        public float Elevation(float2 p)
        {
            float d = Distance(p);
            float2 q = Phase + p * .012f;
            float stage = Stage(p.y);
            float cliff = Cliff(p);
            float n = noise.snoise(q * 1.7f);
            float fine = .19f * noise.snoise(q * 13.7f) + .068f * noise.snoise(q * 41);
            if (d < 0)
            {
                float marine = 1 - smoothstep(coastZ - 29, Mouth + 6, p.y);
                float lake = smoothstep(Outlet - 5, Outlet + 24, p.y);
                float bottom = lerp(1.28f + n * .29f, 10.6f + 2 * n, lake) + 13.8f * marine;
                float grade = .24f + .53f * cliff + .06f * n;
                return stage - min(-d * grade, bottom) + fine * smoothstep(0, 5, -d);
            }

            float relief = Options.Mountains;
            float coast = smoothstep(coastZ - 20, coastZ + 45, p.y);
            float shelf = d * .185f + min(d, 14) * .046f * n;
            float spur = 1 - abs(noise.snoise(q * .31f));
            float2 warp = new float2(n, noise.snoise(q + 17)) * .075f;
            float ridges = Ridged(q * .39f + warp * .52f);
            float uplands = (spur * spur * 14 + 22 * ridges + 2.3f * n) * (.23f + relief);
            float headland = cliff * smoothstep(0, 6.8f, d) * (9.8f + n * 2.3f + 1.8f * ridges);
            float range = smoothstep(7, 98, d) * lerp(.34f, 1, coast);
            float earth = min(17, shelf) + headland + max(0, uplands) * range;
            float shade = noise.snoise(q * 4.8f) * (.28f + 1.2f * cliff + .32f * range);
            earth += (shade + fine * (1 + 2 * cliff + range)) * smoothstep(0, 4, d);

            // Steep exposures weather along a local set of dipping beds.
            // Sub-horizontal ledges are cut by narrower, steeper joints.
            float exposure=cliff*smoothstep(.85f,3.6f,d)*(1-smoothstep(10,24,d));
            if (exposure>0)
            {
                float strike=p.y+.34f*p.x+noise.snoise(q*7.2f)*.49f;
                float joint=abs(frac(strike*.231f)-.5f);
                float dip=.135f*p.y-.041f*p.x;
                float layer=(earth+dip)*.641f;
                float part=frac(layer);
                float terrace=(smoothstep(.324f,.75f,part)-part)*1.53f;
                float cleft=1-smoothstep(.02f,.117f,joint);
                earth+=exposure*(terrace-.89f*cleft+.33f*noise.snoise(q*11.3f));
            }

            // Long, broken ridgelines beyond the editable catchment. Keep the join continuous.
            float far = smoothstep(94, 915, d);
            if (far > 0)
            {
                float2 remote = Phase + p * .00078f;
                float backbone = Ridged(remote) * .81f + .38f * noise.snoise(remote * .43f);
                earth += far * max(0, 93 + 290 * backbone) * (.46f + relief);
            }
            return stage + max(.05f * min(d, 1), earth);
        }
    }
}
