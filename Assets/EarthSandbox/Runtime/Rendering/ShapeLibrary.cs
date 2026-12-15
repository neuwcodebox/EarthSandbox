using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EarthSandbox
{
    /// <summary>Reusable closed convex surfaces. Flat joint faces and end grain survive separation.</summary>
    public sealed class ShapeLibrary : IDisposable
    {
        public sealed class Shape
        {
            public Mesh Mesh;
            public float Fill;
            public Vector3[] Hull, Samples, Foot, Corners;
            public int[] Faces;
            public Vector3 Slice, HalfExtent;
            public Vector3 Centroid;
            internal Cut[] Planes;
            internal int Style;
            internal bool SnappedStem;
        }

        const int Variants = 16;
        readonly Dictionary<(int,int),Mesh> surfaces=new Dictionary<(int,int),Mesh>();
        readonly Shape[] stones = new Shape[Variants];
        readonly Shape[] floes=new Shape[64];
        readonly Bounds[] forms=new Bounds[64];
        readonly Shape beam, bark, pine;
        public readonly Material Material, Glass;
        internal readonly Mesh[] Roots={ RootPlate.Make(299),RootPlate.Make(1186),RootPlate.Make(931) };

        public ShapeLibrary()
        {
            Material = EnvironmentView.Make("EarthSolid");
            Glass = EnvironmentView.Make("EarthGlass");
            for (int i = 0; i < Variants; ++i)
                stones[i] = Build(i);
            beam = Build(-1);
            bark = Build(-2);
            pine = Build(-3);
        }

        internal Mesh Relief(Shape shape,Vector3 size)
        {
            int level=size.sqrMagnitude>17 ? 4 : size.sqrMagnitude>5 ? 3 : 2;
            var key=(shape.Style,level);
            if (!surfaces.TryGetValue(key,out var mesh))
            {
                mesh=RockSurface.Build(shape,level);
                surfaces.Add(key,mesh);
            }
            return mesh;
        }

        public Shape For(PieceKind kind, int variant)
        {
            switch (kind)
            {
                case PieceKind.Rock:
                case PieceKind.Shingle:
                case PieceKind.Clod:
                    return stones[variant & (Variants - 1)];
                case PieceKind.Ice: return Floe(variant,out _);
                case PieceKind.Log:
                case PieceKind.Post:
                case PieceKind.Stump:
                    return bark;
                case PieceKind.Tree: return pine;
                default: return beam;
            }
        }

        // The retained side is dot(normal, x) <= offset. Intersect all triples of joint planes.
        internal readonly struct Cut
        {
            public readonly Vector3 Normal;
            public readonly float Offset;
            public readonly float Exposed;
            public Cut(Vector3 normal,float offset,float exposed=0)
            {
                Normal=normal.normalized;
                Offset=offset;
                Exposed=exposed;
            }
        }

        // Adjacent cells use opposite sides of the same bisector. Jittered sites
        // break up the regular grid and a narrow wet seam allows free drift.
        internal Shape Floe(int cell,out Bounds form)
        {
            int x=cell%Basin.Side,z=cell/Basin.Side;
            static int Tile(int u,int v) => (u&7)+8*(v&7);
            static Vector3 Site(int u,int v)
            {
                var random=Geography.Stream((uint)Tile(u,v)*37379+5127);
                return new Vector3(random.NextFloat(-.235f,.235f),0,random.NextFloat(-.235f,.235f));
            }
            int tile=Tile(x,z);
            if (floes[tile]==null)
            {
                Vector3 site=Site(x,z);
                var planes=new List<Cut> {new Cut(Vector3.up,.5f),new Cut(Vector3.down,.5f)};
                for (int u=-2;u<=2;u++)
                for (int v=-2;v<=2;v++)
                {
                    if ((u|v)==0 || u*u+v*v>4) continue;
                    Vector3 d=new Vector3(u,0,v)+Site(x+u,z+v)-site;
                    float bevel=.012f+.05f*Mathf.Abs(d.x*d.z);
                    planes.Add(new Cut(d+Vector3.up*bevel,d.magnitude*.5f-.024f));
                }
                var shape=Make(-4,planes,true,out form);
                shape.Mesh.name="Floe "+tile;
                form.center+=site;
                forms[tile]=form;
                floes[tile]=shape;
            }
            form=forms[tile];
            return floes[tile];
        }

        static Shape Build(int variant)
        {
            var cuts = new List<Cut>();
            var rng = new System.Random(7231 + variant * 3557);
            float Rand(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
            cuts.Add(new Cut(Vector3.down, .5f));
            cuts.Add(new Cut(Vector3.up, .5f));
            if (variant <= -2)
            {
                for (int i = 0; i < 14; i++)
                {
                    float a = i * Mathf.PI / 7;
                    if (variant==-3)
                        cuts.Add(new Cut(new Vector3(Mathf.Cos(a),.381f,Mathf.Sin(a)),Rand(.261f,.276f)));
                    else
                        cuts.Add(new Cut(new Vector3(Mathf.Cos(a),.034f,Mathf.Sin(a)),Rand(.478f,.49f)));
                }
            }
            else
            {
                cuts.Add(new Cut(Vector3.left, .5f));
                cuts.Add(new Cut(Vector3.right, .5f));
                cuts.Add(new Cut(Vector3.forward, .5f));
                cuts.Add(new Cut(Vector3.back, .5f));
                for (int a = -1; a <= 1; a += 2)
                for (int b = -1; b <= 1; b += 2)
                for (int axis = 0; axis < 3; ++axis)
                {
                    Vector3 n = Vector3.zero;
                    n[(axis + 1) % 3] = a;
                    n[(axis + 2) % 3] = b;
                    if (variant == -1)
                    {
                        cuts.Add(new Cut(n, .695f));
                        continue;
                    }

                    n[axis] = Rand(-.57f, .57f);
                    n[(axis + 1) % 3] *= Rand(.5f, 1.4f);
                    float r = variant < 4 ? Rand(.53f, .669f) : Rand(.423f, .574f);
                    cuts.Add(new Cut(n, r));
                }
                if (variant >= 4)
                    for (int j = 0; j < 6; ++j)
                        cuts.Add(new Cut(new Vector3(Rand(-1, 1), Rand(-1, 1), Rand(-1, 1)), Rand(.435f, .55f)));
            }

            return Make(variant,cuts,false,out _);
        }

        // Re-use the convex half-spaces, including every previous fracture plane. Each
        // child gets a new unit box and local origin so that later cuts use the same rule.
        public static bool Split(Shape parent,Vector3 normal,float distance,bool torn,
            out Shape first,out Bounds low,out Shape second,out Bounds high)
        {
            first=second=null;
            low=high=default;
            if (normal.sqrMagnitude<.000001f) return false;
            float d=distance/normal.magnitude;
            var n=normal.normalized;
            float min=float.PositiveInfinity,max=float.NegativeInfinity;
            foreach (var v in parent.Hull)
            {
                float x=Vector3.Dot(n,v);
                min=Mathf.Min(min,x);
                max=Mathf.Max(max,x);
            }
            if (d<min+.018f*(max-min) || d>max-.018f*(max-min)) return false;
            float mark=torn ? 2 : 1;
            var a=new List<Cut>(parent.Planes) { new Cut(n,d,mark) };
            var b=new List<Cut>(parent.Planes) { new Cut(-n,-d,mark) };
            // Old corners are already intersections of the retained planes.
            // Only pairs meeting the new plane can add a point, and the
            // resulting section belongs to both children.
            var below=new List<Vector3>(parent.Hull.Length);
            var above=new List<Vector3>(parent.Hull.Length);
            foreach (var v in parent.Hull)
            {
                float side=Vector3.Dot(n,v)-d;
                if (side<=.00001f) below.Add(v);
                if (side>=-.00001f) above.Add(v);
            }
            for (int i=0;i<parent.Planes.Length;i++)
            for (int j=i+1;j<parent.Planes.Length;j++)
            {
                if (!Intersection(parent.Planes[i],parent.Planes[j],a[^1],a,out var point)) continue;
                if (!Duplicate(below,point)) below.Add(point);
                if (!Duplicate(above,point)) above.Add(point);
            }
            first=Make(parent.Style,a,true,out low,below);
            second=Make(parent.Style,b,true,out high,above);
            if (first!=null && second!=null)
            {
                float Volume(Shape s,Vector3 size) => s.Fill*size.x*size.y*size.z;
                float u=Volume(first,low.size),v=Volume(second,high.size);
                if (u>parent.Fill*.003f && v>parent.Fill*.003f && Mathf.Abs(u+v-parent.Fill)<parent.Fill*.001f)
                    return true;
            }
            if (first!=null) Recycle(first.Mesh);
            if (second!=null) Recycle(second.Mesh);
            first=second=null;
            return false;
        }

        static bool Outside(List<Cut> cuts,Vector3 p,float epsilon=0)
        {
            foreach (var cut in cuts) if (Vector3.Dot(cut.Normal,p)>cut.Offset+epsilon) return true;
            return false;
        }

        static bool Duplicate(List<Vector3> corners,Vector3 p)
        {
            foreach (var v in corners) if ((p-v).sqrMagnitude<1e-8f) return true;
            return false;
        }

        static bool Intersection(Cut a,Cut b,Cut c,List<Cut> cuts,out Vector3 point)
        {
            Vector3 bc=Vector3.Cross(b.Normal,c.Normal);
            float det=Vector3.Dot(a.Normal,bc);
            point=default;
            if (Mathf.Abs(det)<.0001f) return false;
            point=(bc*a.Offset+Vector3.Cross(c.Normal,a.Normal)*b.Offset+
                Vector3.Cross(a.Normal,b.Normal)*c.Offset)/det;
            return !Outside(cuts,point,.00001f);
        }

        static List<Vector3> Corners(List<Cut> cuts)
        {
            var corners=new List<Vector3>();
            for (int i = 0; i < cuts.Count; ++i)
            for (int j = i + 1; j < cuts.Count; ++j)
            for (int k = j + 1; k < cuts.Count; ++k)
            {
                if (Intersection(cuts[i],cuts[j],cuts[k],cuts,out var point) && !Duplicate(corners,point))
                    corners.Add(point);
            }
            return corners;
        }

        static Shape Make(int variant,List<Cut> cuts,bool fit,out Bounds box,List<Vector3> corners=null)
        {
            box=new Bounds(Vector3.zero,Vector3.one);
            corners??=Corners(cuts);
            if (corners.Count<4) return null;
            if (fit)
            {
                box=new Bounds(corners[0],Vector3.zero);
                foreach (var point in corners) box.Encapsulate(point);
                Vector3 size=box.size,centre=box.center;
                if (Mathf.Min(size.x,Mathf.Min(size.y,size.z))<.0001f) return null;
                var inv=new Vector3(1/size.x,1/size.y,1/size.z);
                for (int i=0;i<corners.Count;i++) corners[i]=Vector3.Scale(corners[i]-centre,inv);
                for (int i=0;i<cuts.Count;i++)
                {
                    Cut c=cuts[i];
                    var n=Vector3.Scale(c.Normal,size);
                    cuts[i]=new Cut(n,(c.Offset-Vector3.Dot(c.Normal,centre))/n.magnitude,c.Exposed);
                }
            }

            var attributes = new List<Vector2>();
            var used = new List<Cut>();
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var indices = new List<int>();
            float volume = 0;
            Vector3 centroid = Vector3.zero;
            foreach (var cut in cuts)
            {
                Vector3 n = cut.Normal;
                var poly = corners.FindAll(p => Mathf.Abs(Vector3.Dot(n, p) - cut.Offset) < .00005f);
                if (poly.Count < 3) continue;
                used.Add(cut);
                Vector3 centre = Vector3.zero;
                foreach (var p in poly) centre += p;
                centre /= poly.Count;
                Vector3 right = (poly[0] - centre).normalized, up = Vector3.Cross(n, right);
                float Angle(Vector3 p) => Mathf.Atan2(Vector3.Dot(p - centre, up), Vector3.Dot(p - centre, right));
                poly.Sort((a, b) => Angle(a).CompareTo(Angle(b)));
                int start = vertices.Count;
                foreach (var p in poly)
                {
                    vertices.Add(p);
                    normals.Add(variant<0 || cut.Exposed!=0 ? n : (n*.84f+p*.16f).normalized);
                    attributes.Add(new Vector2(cut.Exposed,0));
                }
                for (int i = 2; i < poly.Count; ++i)
                {
                    indices.Add(start);
                    indices.Add(start + i - 1);
                    indices.Add(start + i);
                    float d = Vector3.Dot(poly[0], Vector3.Cross(poly[i-1], poly[i])) / 6;
                    volume += d;
                    centroid += d * .25f * (poly[0] + poly[i-1] + poly[i]);
                }
            }
            if (!(volume>.0001f) || indices.Count<12) return null;
            var mesh = new Mesh { name=fit ? "Fracture" : variant<=-2 ? "Trunk" : variant==-1 ? "Sawn" : "Joint "+variant };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,attributes);
            mesh.SetTriangles(indices, 0);
            int nx = variant == -4 ? 8 : variant == -1 ? 7 : variant <= -2 ? 4 : 5;
            int ny = variant == -4 ? 4 : variant == -1 ? 3 : variant <= -2 ? 9 : 5;
            int nz = variant == -4 ? 8 : variant == -1 ? 3 : variant <= -2 ? 4 : 5;
            var samples = new List<Vector3>();
            var feet = new List<Vector3>();
            for (int j=0;j<ny;j++)
            for (int k=0;k<nz;k++)
            for (int i=0;i<nx;i++)
            {
                var sample = new Vector3((i+.5f)/nx-.5f,(j+.5f)/ny-.5f,(k+.5f)/nz-.5f);
                if (!Outside(cuts,sample)) samples.Add(sample);
            }
            for (int j=0;j<=12;j++)
            for (int i=0;i<=12;i++)
            {
                var foot = new Vector3(i/12f-.5f,-.5f,j/12f-.5f);
                if (!Outside(cuts,foot,.00001f)) feet.Add(foot);
            }
            foreach (var v in corners) if (v.y<=-.4999f) feet.Add(v);
            if (samples.Count==0) samples.Add(centroid/volume);
            var extent=Vector3.one*.5f;
            foreach (var v in corners)
                extent=Vector3.Max(extent,new Vector3(Mathf.Abs(v.x),Mathf.Abs(v.y),Mathf.Abs(v.z)));
            return new Shape
            {
                Mesh=mesh, HalfExtent=extent, Fill=volume, Centroid=centroid/volume, Hull=corners.ToArray(),
                Planes=used.ToArray(),Style=variant,
                Samples=samples.ToArray(), Foot=feet.ToArray(), Corners=vertices.ToArray(), Faces=indices.ToArray(), Slice=new Vector3(1f/nx,1f/ny,1f/nz)
            };
        }

        internal static void Recycle(Object asset)
        {
            if (Application.isPlaying) Object.Destroy(asset);
            else Object.DestroyImmediate(asset);
        }

        public void Dispose()
        {
            foreach (var m in surfaces.Values) Recycle(m);
            foreach (var s in stones) Recycle(s.Mesh);
            foreach (var f in floes) if (f!=null) Recycle(f.Mesh);
            Recycle(beam.Mesh);
            Recycle(bark.Mesh);
            Recycle(pine.Mesh);
            foreach (var mesh in Roots) Recycle(mesh);
            Recycle(Material);
            Recycle(Glass);
        }
    }
}
