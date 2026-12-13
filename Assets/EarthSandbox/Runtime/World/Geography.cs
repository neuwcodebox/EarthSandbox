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

    public enum Landform { Highlands, Inlets, Caldera, Delta, Mesa, Islands, Twins }

    /// <summary>World coordinates in metres. Drainage and shorelines are shared by the preview and the full grid.</summary>
    public struct Geography
    {
        public const int Version = 4;
        // A graded through-river is just one possible drainage regime.
        public bool ThroughRiver;
        float2 axis, stretch, centre;
        float frequencyScale, ledgeWidth, lakeWidth, basinWidth;
        float datum, bending, coastBias;
        int drainage;
        public Landform Form;
        public WorldOptions Options;
        public float2 Lake, Radius;
        public float Level, Outlet, Mouth;
        public float2 Phase;
        float turn, delta, bend, slope, coastZ, breadth, side, orientation, frequency, coastWidth, uplift;

        // CreateFromIndex reserves 0xffffffff. Reducing every index modulo that
        // value used to give the common signed seeds -1 and 0 identical terrain.
        public static Unity.Mathematics.Random Stream(uint index) => index == uint.MaxValue
            ? new Unity.Mathematics.Random(0x8df45167u)
            : Unity.Mathematics.Random.CreateFromIndex(index);

        public Geography(WorldOptions options)
        {
            this=default;
            Options = options;
            var random = Stream(unchecked((uint)options.Seed));
            Phase = random.NextFloat2(-436, 436);
            if (options.Seed == -1) Phase.x += 179.53f;
            // Sample all seven geologies in a run of seeds, with a different
            // starting point in neighbouring groups. Drainage has its own stream.
            uint seed=unchecked((uint)options.Seed),group=seed/7;
            var pattern=Stream(seed^0x5b35d26bu);
            uint offset=group^(group>>1);
            Form=(Landform)((seed%7*3+2*(offset%7))%7);
            float2 size = random.NextFloat2(0,1);
            Radius = Form switch
            {
                Landform.Inlets => lerp(float2(40,108),float2(57,151),size),
                Landform.Caldera => lerp(float2(85,82),float2(123,118),size),
                Landform.Delta => lerp(float2(64,42),float2(120,66),size),
                Landform.Mesa => lerp(float2(43,54),float2(74,101),size),
                Landform.Islands => lerp(float2(57,51),float2(112,92),size),
                Landform.Twins => lerp(float2(48,56),float2(86,110),size),
                _ => lerp(float2(57,47),float2(95,91),size)
            };
            float x = random.NextFloat(-146,146);
            if (Form==Landform.Twins) x=random.NextFloat(-167,-29);
            Lake = float2(x,random.NextFloat(Radius.y-29,min(233,342-Radius.y)));
            Level = random.NextFloat(5.2f, 10.7f);
            Outlet = Lake.y - Radius.y;
            turn = random.NextFloat(-PI, PI);
            delta = random.NextFloat(-138,138);
            bend = random.NextFloat(19,54);
            breadth = random.NextFloat(6.4f,11.8f);
            side = random.NextBool() ? -1 : 1;
            slope = random.NextFloat(-.21f,.21f);
            orientation = random.NextFloat(-.46f,.46f);
            frequency = random.NextFloat(5.3f,13.7f);
            float shift = Form==Landform.Islands ? 116 : Form==Landform.Delta ? 49 : Form==Landform.Mesa ? -63 : 0;
            coastZ = clamp(lerp(-299,-100,options.Coast)+shift+random.NextFloat(-44,44),-327,min(-39,Outlet-147));
            coastWidth = random.NextFloat(22,54);
            if (Form==Landform.Islands || Form==Landform.Inlets) coastWidth *= 1.85f;
            uplift = random.NextFloat(.84f,1.28f);
            Mouth = coastZ + 26;
            // A graded outlet remains common in highlands and deltas. Even
            // two worlds with the same geology need not share a river system.
            ThroughRiver = Form==Landform.Highlands || pattern.NextFloat()<(Form==Landform.Delta ? .37f : .041f);
            if (ThroughRiver) return;

            // Sample independent drainage, fault strike and sea coverage. A preview
            // and the world grid evaluate exactly the same continuous function.
            Level=0;
            axis=float2(cos(turn),sin(turn));
            stretch=random.NextFloat2(.0013f,.0047f);
            bending=random.NextFloat(.17f,.61f);
            drainage=random.NextInt(0,6);
            centre=pattern.NextFloat2(-133,133);
            frequencyScale=pattern.NextFloat(.64f,1.53f);
            basinWidth=pattern.NextFloat(.68f,1.37f);
            ledgeWidth=pattern.NextFloat(.92f,1.27f);
            lakeWidth=pattern.NextFloat(.95f,1.28f);
            if (Form==Landform.Islands) drainage=pattern.NextBool() ? 1 : 5;
            if (Form==Landform.Delta && pattern.NextBool()) drainage=2;
            if (Form==Landform.Inlets) stretch.y*=.39f;
            coastBias=random.NextFloat(.14f,.52f)+(options.Coast-.48f)*.6f;
            if (drainage==0) coastBias*=.63f;
            if (drainage==4) coastBias*=.75f;
            if (Form==Landform.Islands) coastBias+=.19f;
            if (Form==Landform.Mesa) coastBias-=.12f;
            Survey();
        }

        // Domain-warped bathymetry. The level set can have multiple components,
        // no contact with an edge, or open water on any combination of edges.
        float Field(float2 p)
        {
            float2 uv=float2(dot(p,axis),dot(p,float2(-axis.y,axis.x)))*stretch+Phase;
            float2 q=uv+.78f*bending*float2(noise.snoise(uv*1.21f),noise.snoise(uv*1.07f+21));
            float baseRock=noise.snoise(q);
            float shelf=noise.snoise(q*2.07f+11);
            float rough=.096f*noise.snoise(uv*5.81f)+.033f*noise.snoise(uv*13.29f);
            switch (drainage)
            {
                case 0: // interior depressions, raised divides at the perimeter
                    return baseRock+.37f*shelf+rough+2.15f*smoothstep(253,395,cmax(abs(p)));
                case 1: // drowned summits
                    return .72f*baseRock+.59f*shelf+rough+.17f*noise.snoise(q*3.8f);
                case 2: // a folded valley network
                    return 1.56f*abs(baseRock+.21f*shelf)+.28f*shelf+rough*.7f;
                case 4: // a steep fault with a sinuous, flooded floor
                    float trench=dot(float2(-axis.y,axis.x),p-centre)*.0078f;
                    return abs(trench+.48f*baseRock+.21f*shelf)*basinWidth+.13f*shelf+rough;
                case 5: // a partly drowned massif with fragmented flanks
                    float2 peak=(p-centre)*float2(.0033f,.0023f)*basinWidth;
                    return .61f*baseRock+.39f*shelf+rough-length(peak);
                default: // a coast with a freely oriented regional gradient
                    return baseRock+.31f*shelf+rough+dot(axis,p)*.0038f;
            }
        }

        void Survey()
        {
            // Choose the waterline by area so changing coast coverage remains
            // effective on both steep and nearly level maps.
            var samples=new float[32*32];
            for(int i=0;i<samples.Length;i++)
                samples[i]=Field(float2(i%32,i/32)*24-372);
            Array.Sort(samples);
            datum=samples[(int)(1023*clamp(coastBias,.085f,.695f))];

            // Look for a sheltered deep spot with a bank on its west. This
            // locates the pier and the rockfall without dictating the catchment.
            float best=float.NegativeInfinity;
            for(int z=-288;z<=288;z+=16)
            for(int x=-256;x<=288;x+=16)
            {
                float2 p=float2(x,z);
                float wet=datum-Field(p);
                if (wet<.035f) continue;
                float bank=Field(p-float2(65,0))-datum;
                float score=min(wet,.72f)+min(bank,.48f)+.65f*min(.48f,datum-Field(p-float2(0,24)))
                    +.22f*min(.5f,Field(p+float2(71,0))-datum)+.0006f*dot(axis,p);
                if (score<=best) continue;
                best=score;
                Lake=p;
            }
            if (best==float.NegativeInfinity) Lake=axis*153;
            Radius=float2(54*lakeWidth,46*ledgeWidth);
            Outlet=Lake.y-37;
            Mouth=Outlet-133;
        }

        float BasinDistance(float2 p)
        {
            float2 rel=p-Lake;
            float scale=clamp(.0034f/cmax(stretch),.63f,1.45f);
            float d=(Field(p)-datum)*44*scale;
            // Small minimum clearances for the functional landing and cliff.
            // Smooth unions only fill a gap where the surveyed bank is too thin.
            if (cmax(abs(rel))<128)
            {
                float grit=noise.snoise(p*.045f+Phase)*3.6f;
                float hollow=length((rel+float2(2,8))*float2(1.18f/lakeWidth,.91f/ledgeWidth))-39+grit;
                float ledge=length((rel+float2(66*lakeWidth,4))*float2(1.34f,.78f/ledgeWidth))-32+grit;
                float adjusted=-SmoothUnion(-SmoothUnion(d,hollow,9),ledge,10);
                d=lerp(adjusted,d,smoothstep(90,127,cmax(abs(rel))));
            }
            return d;
        }

        public float Stage(float z) => ThroughRiver ? Level*smoothstep(Mouth, Outlet - 5, z) : 0;

        public float Channel(float z)
        {
            float u = saturate((Outlet + 14 - z) / (Outlet + 14 - coastZ));
            float reach = min(bend,(Outlet+14-coastZ)*.134f);
            float wave = sin(frequency*u+turn)-sin(turn);
            float path = Lake.x + delta*u + side*reach*wave*smoothstep(0,.29f,u)
                + 6.3f*sin(22*u+turn)*u;
            return clamp(path,-Basin.Radius+49,Basin.Radius-49);
        }

        public float Shore(float x)
        {
            float edge = coastZ + slope*x + coastWidth*noise.snoise(float2(x*.0052f,Phase.x))
                + 10*noise.snoise(float2(Phase.y,x*.019f));
            return clamp(edge,-Basin.Radius+20,min(52,Outlet-52));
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
            if (!ThroughRiver) return BasinDistance(p);
            float2 q = p * .027f + Phase;
            float shoreNoise = 2.8f * noise.snoise(q) + 1.1f * noise.snoise(q * 2.6f);
            float sea = p.y - Shore(p.x) + shoreNoise;
            float2 rel=p-Lake;
            float2 basin=rel/Radius;
            // Skew and narrow the arms independently of the rock face at the
            // broadest part. Every form keeps a navigable core and lake outlet.
            float arm=smoothstep(.12f,1,basin.y);
            basin.x+=arm*(orientation*basin.y+.22f*sin(4*basin.y+turn));
            float shore=(length(basin)-1)*min(Radius.x,Radius.y);
            float lake=shore+6.3f*noise.snoise(q*.39f)+shoreNoise;
            float u=saturate((Outlet-p.y)/(Outlet-coastZ));
            float estuary=1-smoothstep(coastZ-5,Mouth+18,p.y);
            float width=breadth+15*estuary+1.6f*sin(p.y*.118f+turn);
            float offset=p.x-Channel(p.y);
            float river=max(abs(offset)-width+shoreNoise*.41f,p.y-Outlet-21);
            float bar=1-length(float2((offset-side*2)*.32f,(p.y-Mouth+3)*.09f));
            river=max(river,4.2f*bar);
            if (Form==Landform.Inlets)
            {
                // Long drowned side valleys split the upper reach.
                float2 branch=rel-float2(side*68,Radius.y*.46f);
                branch.x-=side*branch.y*.81f;
                lake=SmoothUnion(lake,(length(branch/float2(34,82))-1)*34+shoreNoise,17);
                river-=u*(11+12*sin(10*u+turn));
            }
            else if (Form==Landform.Twins)
            {
                float2 branch=rel-float2(Radius.x+104,orientation*127);
                branch.y+=.46f*branch.x;
                float second=(length(branch/float2(83,109))-1)*83+shoreNoise*2;
                float cut=abs(rel.y-orientation*.45f*rel.x-9*sin(rel.x*.053f))-5.9f;
                second=min(second,max(cut,max(-rel.x,rel.x-Radius.x-96)));
                lake=SmoothUnion(lake,second,8);
            }
            else if (Form==Landform.Caldera)
            {
                float2 plug=basin-float2(.37f,.24f);
                lake=max(lake,(.23f-length(plug))*Radius.x+shoreNoise);
            }
            else if (Form==Landform.Delta && u>0)
            {
                float fork=112*smoothstep(.22f,.97f,u);
                float branch=abs(offset-fork*(1+.32f*sin(13*u)))-width*.74f;
                float creek=abs(offset+fork*(.73f+.36f*cos(11*u)))-width*.55f;
                river=SmoothUnion(river,min(branch,creek)+shoreNoise,9);
            }
            else if (Form==Landform.Islands && p.y<Mouth+68)
            {
                float island=34*noise.snoise(q*.45f)+13*noise.snoise(q*.91f)+shoreNoise-8;
                // New islets must not dam the estuary or seal the open sea boundary.
                float edge=shoreNoise+7*noise.snoise(q*.53f+31);
                float fringe=min(abs(offset)-31+edge,p.y+Basin.Radius-34-edge);
                // Fade the connected shelf at the river instead of clipping
                // every island against a straight channel wall.
                sea=max(sea,SmoothUnion(fringe,island,12));
            }
            // A narrow guaranteed path connects a skewed lake to the channel.
            float throat=max(abs(p.x-Lake.x)-6,max(Outlet-2-p.y,p.y-Lake.y));
            return SmoothUnion(SmoothUnion(min(lake,throat),river,7),sea,13);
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
            float2 q = Phase + p * (ThroughRiver ? .012f : .012f*frequencyScale);
            float stage = Stage(p.y);
            float cliff = Cliff(p);
            float n = noise.snoise(q * 1.7f);
            float fine = .19f * noise.snoise(q * 13.7f) + .068f * noise.snoise(q * 41);
            if (d < 0)
            {
                float marine = ThroughRiver ? 1 - smoothstep(coastZ - 29, Mouth + 6, p.y) : smoothstep(5,78,-d);
                float lake = ThroughRiver ? smoothstep(Outlet - 5, Outlet + 24, p.y) : 1;
                float bottom = lerp(1.28f + n * .29f, 10.6f + 2 * n, lake) + 13.8f * marine;
                float grade = .24f + .53f * cliff + .06f * n;
                return stage - min(-d * grade, bottom) + fine * smoothstep(0, 5, -d);
            }

            float relief = Options.Mountains;
            float coast = ThroughRiver ? smoothstep(coastZ - 20, coastZ + 45, p.y) : smoothstep(0,45,d);
            float shelf = d * .185f + min(d, 14) * .046f * n;
            float spur = 1 - abs(noise.snoise(q * .31f));
            float2 warp = new float2(n, noise.snoise(q + 17)) * .075f;
            float ridges = Ridged(q * .39f + warp * .52f);
            float uplands = (spur * spur * 14 + 22 * ridges + 2.3f * n) * (.23f + relief);
            float headland = cliff * smoothstep(0, 6.8f, d) * (9.8f + n * 2.3f + 1.8f * ridges);
            float range = smoothstep(7, 98, d) * lerp(.34f, 1, coast);
            float broad = .5f+.5f*noise.snoise(q*.19f);
            float plateau = max(0,uplands)*uplift;
            float foot = min(19,shelf);
            switch (Form)
            {
                case Landform.Highlands:
                    plateau*=1.4f+2.1f*broad;
                    break;
                case Landform.Inlets:
                    plateau=plateau*2.2f+39*broad*relief;
                    range=smoothstep(6,62,d);
                    break;
                case Landform.Caldera:
                    // Eroded sections break the circular wall and leave
                    // separate buttresses above the same central lake.
                    float2 radial=(p-Lake)/Radius;
                    float2 bearing=radial*rsqrt(max(.004f,lengthsq(radial)));
                    float breach=noise.snoise(Phase+bearing*1.76f);
                    float flutes=abs(noise.snoise(Phase+bearing*5.7f+warp));
                    float crest=length(radial)+.16f*breach+.116f*n;
                    float rim=1-smoothstep(.04f,.64f,abs(crest-1.62f));
                    float intact=.44f+.63f*smoothstep(-.61f,.35f,breach);
                    plateau=plateau*1.18f+rim*(38+34*ridges+18*flutes)*intact*(.38f+relief);
                    range=smoothstep(7,39,d);
                    break;
                case Landform.Delta:
                    plateau*=.24f+.84f*smoothstep(Outlet-98,Outlet+156,p.y);
                    foot=lerp(foot,min(6,shelf*.54f),smoothstep(18,53,d));
                    break;
                case Landform.Mesa:
                    float rise=14+relief*62;
                    float ledge=(d+13*n+39*noise.snoise(q*.52f))/47;
                    plateau=plateau*.47f+rise*(.47f*smoothstep(.46f,.62f,ledge)
                        +.32f*smoothstep(1.19f,1.34f,ledge)+.21f*smoothstep(2.1f,2.22f,ledge));
                    range=smoothstep(6,34,d);
                    break;
                case Landform.Islands:
                    foot+=min(19,d*.51f)*(1-coast);
                    plateau*=.67f;
                    break;
                case Landform.Twins:
                    plateau*=.64f+1.85f*smoothstep(.26f,.57f,broad);
                    break;
            }
            float earth = foot + headland + plateau * range;
            // Approach the editing ceiling continuously, even with maximum relief.
            if (earth>129) earth=129+35*(1-exp((129-earth)/35));
            float shade = noise.snoise(q * 4.8f) * (.28f + 1.2f * cliff + .32f * range);
            earth += (shade + fine * (1 + 2 * cliff + range)) * smoothstep(0, 4, d);

            // Steep exposures weather along a local set of dipping beds.
            // Sub-horizontal ledges are cut by narrower, steeper joints.
            float exposure=cliff*smoothstep(.85f,3.6f,d)*(1-smoothstep(10,24,d));
            if (exposure>0)
            {
                float strike=p.y+.34f*p.x+noise.snoise(q*7.2f)*.49f;
                if (!ThroughRiver) strike+=2.39f*noise.snoise(q*2.2f)+.33f*noise.snoise(q*13.7f);
                float joint=abs(frac(strike*.231f)-.5f);
                float dip=.135f*p.y-.041f*p.x;
                float layer=(earth+dip)*.641f;
                if (!ThroughRiver) layer+=noise.snoise(q*2.1f+23)*1.38f;
                float part=frac(layer);
                float terrace=(smoothstep(.324f,.75f,part)-part)*1.53f;
                float cleft=1-smoothstep(.02f,.117f,joint);
                earth+=exposure*(terrace-.89f*cleft+.33f*noise.snoise(q*11.3f));
            }

            // Continue local ridges past the rim. Broad lowlands and isolated
            // ranges depend on regional geology, not on distance from the map.
            // Preserve generation-4 terrain, vegetation and support points in
            // the last 30 metres. Fade this small seam correction offshore.
            float margin=cmax(abs(p))-Basin.Radius;
            if (margin>-30 && margin<84)
            {
                float weight=smoothstep(Basin.Radius-30,1210,min(cmax(abs(p)),Basin.Radius));
                float2 seam=Phase+p*.00078f;
                float ridge=Ridged(seam)*.81f+.38f*noise.snoise(seam*.43f);
                earth+=weight*max(0,93+290*ridge)*(.46f+relief)*(1-smoothstep(0,84,margin));
            }
            float outside = length(max(abs(p)-Basin.Radius,0));
            if (outside>0)
            {
                float2 remote=Phase+p*.00083f;
                float region=noise.snoise(remote*.57f+17);
                float hills=smoothstep(-.46f,.63f,region);
                float flank=smoothstep(6,126,d);
                float rangeHeight=earth*lerp(.32f,1.03f,hills);
                if (region>.19f)
                    rangeHeight+=flank*Ridged(remote)*smoothstep(.19f,.8f,region)*relief*112;
                earth=lerp(earth,rangeHeight,smoothstep(0,420,outside));
            }
            return stage + max(.05f * min(d, 1), earth);
        }
    }
}
