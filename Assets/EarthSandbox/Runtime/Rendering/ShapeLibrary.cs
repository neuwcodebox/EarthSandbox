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
            public Vector3 Slice;
            public Vector3 Centroid;
        }

        const int Variants = 16;
        readonly Shape[] stones = new Shape[Variants];
        readonly Shape beam, bark;
        public readonly Material Material;

        public ShapeLibrary()
        {
            Material = EnvironmentView.Make("EarthSolid");
            for (int i = 0; i < Variants; ++i)
                stones[i] = Build(i);
            beam = Build(-1);
            bark = Build(-2);
        }

        public Shape For(PieceKind kind, int variant)
        {
            switch (kind)
            {
                case PieceKind.Rock:
                case PieceKind.Shingle:
                case PieceKind.Clod:
                    return stones[variant & (Variants - 1)];
                case PieceKind.Log:
                case PieceKind.Post:
                case PieceKind.Stump:
                case PieceKind.Tree:
                    return bark;
                default: return beam;
            }
        }

        // The retained side is dot(normal, x) <= offset. Intersect all triples of joint planes.
        readonly struct Cut
        {
            public readonly Vector3 Normal;
            public readonly float Offset;
            public Cut(Vector3 normal, float offset) { Normal = normal.normalized; Offset = offset; }
        }

        static Shape Build(int variant)
        {
            var cuts = new List<Cut>();
            var rng = new System.Random(7231 + variant * 3557);
            float Rand(float a, float b) => Mathf.Lerp(a, b, (float)rng.NextDouble());
            cuts.Add(new Cut(Vector3.down, .5f));
            cuts.Add(new Cut(Vector3.up, .5f));
            if (variant == -2)
            {
                for (int i = 0; i < 14; i++)
                {
                    float a = i * Mathf.PI / 7;
                    cuts.Add(new Cut(new Vector3(Mathf.Cos(a), .034f, Mathf.Sin(a)), Rand(.478f, .49f)));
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

            var corners = new List<Vector3>();
            for (int i = 0; i < cuts.Count; ++i)
            for (int j = i + 1; j < cuts.Count; ++j)
            for (int k = j + 1; k < cuts.Count; ++k)
            {
                var a = cuts[i]; var b = cuts[j]; var c = cuts[k];
                Vector3 bc = Vector3.Cross(b.Normal, c.Normal);
                float det = Vector3.Dot(a.Normal, bc);
                if (Mathf.Abs(det) < .0001f) continue;
                var point = (bc * a.Offset + Vector3.Cross(c.Normal, a.Normal) * b.Offset +
                    Vector3.Cross(a.Normal, b.Normal) * c.Offset) / det;
                if (cuts.Exists(cut => Vector3.Dot(cut.Normal, point) > cut.Offset + .00001f)) continue;
                if (!corners.Exists(v => (point - v).sqrMagnitude < 1e-8f)) corners.Add(point);
            }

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
                    normals.Add(variant < 0 ? n : (n * .84f + p * .16f).normalized);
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
            var mesh = new Mesh { name = variant == -2 ? "Trunk" : variant == -1 ? "Sawn" : "Joint " + variant };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetTriangles(indices, 0);
            int nx = variant == -1 ? 7 : variant == -2 ? 4 : 5;
            int ny = variant == -1 ? 3 : variant == -2 ? 9 : 5;
            int nz = variant == -1 ? 3 : variant == -2 ? 4 : 5;
            var samples = new List<Vector3>();
            var feet = new List<Vector3>();
            for (int j=0;j<ny;j++)
            for (int k=0;k<nz;k++)
            for (int i=0;i<nx;i++)
            {
                var sample = new Vector3((i+.5f)/nx-.5f,(j+.5f)/ny-.5f,(k+.5f)/nz-.5f);
                if (!cuts.Exists(cut => Vector3.Dot(cut.Normal,sample)>cut.Offset)) samples.Add(sample);
            }
            for (int j=0;j<=12;j++)
            for (int i=0;i<=12;i++)
            {
                var foot = new Vector3(i/12f-.5f,-.5f,j/12f-.5f);
                if (!cuts.Exists(cut => Vector3.Dot(cut.Normal,foot)>cut.Offset+.00001f)) feet.Add(foot);
            }
            foreach (var v in corners) if (v.y<=-.4999f) feet.Add(v);
            return new Shape
            {
                Mesh=mesh, Fill=volume, Centroid=centroid/volume, Hull=corners.ToArray(),
                Samples=samples.ToArray(), Foot=feet.ToArray(), Corners=vertices.ToArray(), Faces=indices.ToArray(), Slice=new Vector3(1f/nx,1f/ny,1f/nz)
            };
        }

        public void Dispose()
        {
            foreach (var s in stones) Object.Destroy(s.Mesh);
            Object.Destroy(beam.Mesh);
            Object.Destroy(bark.Mesh);
            Object.Destroy(Material);
        }
    }
}
