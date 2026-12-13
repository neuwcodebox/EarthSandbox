using UnityEngine;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    /// <summary>Layout is computed from the generated shore. Every visible support has a physical counterpart.</summary>
    static class ShoreBuilder
    {
        public static void Build(Basin basin, PieceStore pieces)
        {
            var rng = Geography.Stream(unchecked((uint)basin.Shape.Options.Seed * 179u + 37));
            Bluff(basin, pieces, ref rng);
            Landing(basin, pieces, ref rng);
            Talus(basin, pieces, ref rng);
            for (int s = 0; s < 2130; ++s)
            {
                float x = rng.NextFloat(-Basin.Radius+8, Basin.Radius-8);
                float z = rng.NextFloat(-Basin.Radius+8, Basin.Radius-8);
                float ground = basin.Height(x, z);
                float above = ground - basin.Shape.Stage(z);
                if (above < -1.4f || (above > 2.7f && basin.Normal(x, z).y > .85f)) continue;
                if (Mathf.Abs(z - basin.Pier.z) < 2.4f && Mathf.Abs(x - basin.Pier.x) < 18) continue;
                if (Mathf.Abs(z - basin.Bluff.z) < 18 && Mathf.Abs(x - basin.Bluff.x) < 12) continue;
                float r = .2f + Mathf.Pow(rng.NextFloat(), 3) * (above > 1 ? 2.55f : 1.12f);
                var size = new Vector3(r, r * rng.NextFloat(.38f, .85f), r * rng.NextFloat(.42f, 1.1f));
                pieces.Add(PieceKind.Shingle, new Vector3(x, ground + size.y * .19f, z), size,
                    Quaternion.Euler(rng.NextFloat(-22, 22), rng.NextFloat(360), 0), Fixing.Resting, rng.NextInt(4, 16));
            }
        }

        static void Bluff(Basin b, PieceStore pieces, ref Random rng)
        {
            // Outcrops share the slope's strike, with broader lateral joints flanking a deep overhang.
            var layout=Geography.Stream(unchecked((uint)b.Shape.Options.Seed)^0x78852879u);
            int first=b.Shape.ThroughRiver ? 3 : layout.NextInt(1,4);
            int last=b.Shape.ThroughRiver ? 3 : layout.NextInt(1,4);
            float spacing=b.Shape.ThroughRiver ? 4.4f : layout.NextFloat(4.35f,5.15f);
            for (int j = -first; j <= last; ++j)
            {
                bool main = j == 0;
                float z = b.Bluff.z + j*spacing;
                float station = z + (main ? 0 : rng.NextFloat(-.17f,.17f));
                float shelf = b.Lake.y + (main ? 4.3f : rng.NextFloat(1.65f, 7.6f));
                float x = b.Lake.x;
                while (x > -Basin.Radius + 10 && b.Height(x, station) < shelf + .25f) x -= .25f;
                var size = main ? new Vector3(6.7f, 5.9f, 4.05f) :
                    new Vector3(rng.NextFloat(3.35f, 5.7f), rng.NextFloat(2.15f, 5.1f), rng.NextFloat(3.3f, 4.05f));
                x -= main ? .56f : rng.NextFloat(.57f,.99f) * size.x * .5f;
                float yaw = main ? 1.3f : rng.NextFloat(-6,6);
                var p = new Vector3(x, shelf + size.y * .5f, station);
                var block = pieces.Add(PieceKind.Rock, p, size, Quaternion.Euler(0,yaw,0), Fixing.Resting,
                    main ? 1 : rng.NextInt(1, 16));
                Recess(b,block);
                if (main) pieces.Headstone = block;
            }
            WeatherCrests(b);
        }

        // Wind and rain wear away narrow fins left between adjacent joints.
        // A true cliff is high on its inland side and is retained.
        static void WeatherCrests(Basin b)
        {
            const int side=Basin.GroundSide;
            int cx=Mathf.RoundToInt((b.Bluff.x+Basin.Radius)/Basin.Interval);
            int cz=Mathf.RoundToInt((b.Bluff.z+Basin.Radius)/Basin.Interval);
            for (int reach=1;reach<=2;reach++)
            for (int z=Mathf.Max(2,cz-35);z<=Mathf.Min(side-3,cz+35);z++)
            for (int x=Mathf.Max(2,cx-42);x<=Mathf.Min(side-3,cx+42);x++)
            {
                int index=x+z*side;
                float h=b.Ground[index];
                if (h<b.Lake.y+1.7f) continue;
                float Pair(int offset)=>Mathf.Max(b.Ground[index-offset],b.Ground[index+offset]);
                float crest=Mathf.Min(Pair(reach),Pair(reach*side))+.52f*reach;
                crest=Mathf.Min(crest,Mathf.Min(Pair(reach*(side-1)),Pair(reach*(side+1)))+.72f*reach);
                if (crest>=h) continue;
                h=Mathf.Max(b.Lake.y+1.2f,crest);
                b.Ground[index]=b.Original[index]=h;
                if (((x|z)&1)==0) b.Water.Bed[x/2+z/2*Basin.Side]=h;
            }
        }

        // Intersect upright lines with the actual joint planes. Only the lower
        // envelope determines the recess. Padding protects the triangles between
        // grid points, so a released rock need not pop out of a vertical wall.
        static void Recess(Basin b,Piece block)
        {
            var centre=block.Position;
            var size=block.Size;
            var rotation=Quaternion.Inverse(block.Basis);
            int cx=Mathf.RoundToInt((centre.x+Basin.Radius)/Basin.Interval);
            int cz=Mathf.RoundToInt((centre.z+Basin.Radius)/Basin.Interval);
            int width=Mathf.CeilToInt(.64f*Mathf.Max(size.x,size.z)/Basin.Interval)+2;
            for (int gz=cz-width;gz<=cz+width;gz++)
            for (int gx=cx-width;gx<=cx+width;gx++)
            {
                if (gx<0 || gx>=Basin.GroundSide || gz<0 || gz>=Basin.GroundSide) continue;
                int index=gx+gz*Basin.GroundSide;
                if (b.Ground[index]<=centre.y-size.y*.5f) continue;
                var v=rotation*new Vector3(gx*Basin.Interval-Basin.Radius-centre.x,0,
                    gz*Basin.Interval-Basin.Radius-centre.z);
                float bottom=-.5f,top=.5f;
                foreach (var face in block.Shape.Planes)
                {
                    var n=face.Normal;
                    float x=n.x/size.x,z=n.z/size.z;
                    // A height vertex contributes to six triangles, whose outer
                    // points are ±X, ±Z and ±(X-Z). Pad in precisely those directions.
                    var dir=block.Basis*new Vector3(x,0,z);
                    float margin=Basin.Interval*Mathf.Max(Mathf.Abs(dir.x-dir.z),
                        Mathf.Max(Mathf.Abs(dir.x),Mathf.Abs(dir.z)));
                    float d=face.Offset+margin-v.x*x-v.z*z;
                    if (n.y<-.0001f) bottom=Mathf.Max(bottom,d/n.y);
                    else if (n.y>.0001f) top=Mathf.Min(top,d/n.y);
                    else if (d<0) { bottom=1; break; }
                }
                if (bottom>top) continue;
                float h=centre.y+bottom*size.y;
                if (h>=b.Ground[index]) continue;
                b.Ground[index]=b.Original[index]=h;
                if (((gx|gz)&1)==0) b.Water.Bed[gx/2+gz/2*Basin.Side]=h;
            }
        }

        static void Talus(Basin b, PieceStore pieces, ref Random rng)
        {
            for (int k = 0; k < 180; k++)
            {
                float z = b.Bluff.z + rng.NextFloat(-18,18);
                float x = b.Lake.x;
                float level = b.Lake.y + rng.NextFloat(-.9f,2.1f);
                while (x > -Basin.Radius + 6 && b.Height(x, z) < level) x -= .25f;
                float h = b.Height(x, z);
                if (Mathf.Abs(h - b.Lake.y) > 2.4f || Mathf.Abs(z - b.Pier.z) < 2.5f) continue;
                float r = .21f + Mathf.Pow(rng.NextFloat(), 3.5f) * 1.69f;
                var size = new Vector3(r, r*rng.NextFloat(.56f,.95f), r*rng.NextFloat(.55f,1.21f));
                pieces.Add(PieceKind.Shingle, new Vector3(x,h + size.y*.1f,z), size,
                    Quaternion.Euler(rng.NextFloat(-31,31),rng.NextFloat(360),rng.NextFloat(-33,6)),
                    Fixing.Resting, rng.NextInt(4,16));
            }
        }

        static void Landing(Basin b, PieceStore pieces, ref Random rng)
        {
            const float halfSpan = .96f;
            const int sections = 5;
            const float length = 3.12f;
            var a = b.Pier;
            float y = Mathf.Max(b.Lake.y + 1.19f, a.y + .57f);
            for (int i = 0; i < 3; ++i)
                for (int k = -1; k <= 1; ++k)
                    y = Mathf.Max(y, b.Height(a.x + i, a.z + k) + .49f);

            var posts = new Piece[sections + 1, 2];
            for (int j = 0; j <= sections; ++j)
            for (int s = 0; s < 2; s++)
            {
                float z = a.z + (s * 2 - 1) * halfSpan;
                float x = a.x + j * length;
                float bottom = b.Height(x, z) - .37f;
                float top = y - .35f;
                float h = Mathf.Max(.24f, top - bottom);
                posts[j, s] = pieces.Add(PieceKind.Post, new Vector3(x, top - h * .5f, z),
                    new Vector3(.34f, h, .34f), Quaternion.identity, Fixing.Fixed);
            }
            for (int j = 0; j < sections; ++j)
            {
                float x = a.x + j * length;
                Piece Beam(int s)
                {
                    var pos = new Vector3(x + .5f * length, y - .232f, a.z + (s * 2 - 1) * halfSpan);
                    return pieces.Add(PieceKind.Beam, pos, new Vector3(length - .009f, .236f, .192f),
                        Quaternion.identity, Fixing.Supported, left: posts[j,s].Id, right: posts[j+1,s].Id);
                }
                Piece near = Beam(0), far = Beam(1);
                const int boards = 11;
                for (int k = 0; k < boards; k++)
                {
                    float dx = (k + .5f) / boards * length;
                    float width = rng.NextFloat(2.48f, 2.54f);
                    var pos = new Vector3(x + dx, y - .057f, a.z + rng.NextFloat(-.017f, .017f));
                    var plank = pieces.Add(PieceKind.Board, pos, new Vector3(width, .114f, length / boards - .012f),
                        Quaternion.Euler(0, 90, 0), Fixing.Supported, left: near.Id, right: far.Id);
                    if (k == 8) pieces.PierEnd = plank;
                }

                // Short posts and two rail heights give a human scale without enclosing the approach.
                for (int s = 0; s < (j < 2 ? 2 : 1); s++)
                {
                    float railZ = a.z + (s * 2 - 1) * 1.10f;
                    int parent = s == 0 ? near.Id : far.Id;
                    pieces.Add(PieceKind.Beam, new Vector3(x + .094f, y + .47f, railZ),
                        new Vector3(.13f, .94f, .13f), Quaternion.identity, Fixing.Supported, left: parent);
                    if (j == (s == 0 ? sections - 1 : 1))
                        pieces.Add(PieceKind.Beam, new Vector3(x + length - .055f, y + .47f, railZ),
                            new Vector3(.13f, .94f, .13f), Quaternion.identity, Fixing.Supported, left: parent);
                    pieces.Add(PieceKind.Beam, new Vector3(x + length * .5f, y + 1, railZ),
                        new Vector3(length - .008f, .12f, .168f), Quaternion.identity, Fixing.Supported, left: parent);
                    pieces.Add(PieceKind.Beam, new Vector3(x + length * .5f, y + .51f, railZ - (s * 2 - 1) * .093f),
                        new Vector3(length - .012f, .098f, .053f), Quaternion.identity, Fixing.Supported, left: parent);
                }
            }
        }
    }
}
