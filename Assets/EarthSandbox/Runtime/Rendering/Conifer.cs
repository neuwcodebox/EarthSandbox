using System;
using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;
using Object = UnityEngine.Object;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    /// <summary>One trunk and an irregular spiral of side branches, in units of tree height.</summary>
    sealed class Conifer : IDisposable
    {
        public const int Varieties = 5, Levels = 3;
        public readonly Mesh[] Meshes = new Mesh[Varieties * Levels];
        public readonly Material Material;
        public readonly Mesh Sprig=MakeSprig();

        public static float Diameter(int variety) => .024f + .0031f * variety;

        public Conifer()
        {
            // The serialized material keeps the instancing variant in non-development Players.
            Material = new Material(Resources.Load<Material>("Surface/Stand"));
            for (int i = 0; i < Meshes.Length; ++i) Meshes[i] = Make(i % Varieties, i / Varieties);
        }

        public void Dispose()
        {
            Object.Destroy(Material);
            Object.Destroy(Sprig);
            foreach (Mesh mesh in Meshes) Object.Destroy(mesh);
        }

        static Mesh MakeSprig()
        {
            var rng=Random.CreateFromIndex(71);
            var points=new List<Vector3>();
            var uv=new List<Vector2>();
            var normals=new List<Vector3>();
            var data=new List<Color>();
            var indices=new List<int>();
            for (int i=0;i<9;i++)
            {
                float t=i/9f;
                float angle=i*2.42f;
                Vector3 radial=new Vector3(Sin(angle),0,Cos(angle));
                Vector3 across=Vector3.Cross(Vector3.up,radial);
                Vector3 dir=(Vector3.up*.53f+radial*(1-t*.73f)).normalized;
                float span=.46f*(1-.53f*t);
                Vector2 tile=new Vector2(rng.NextInt(2),rng.NextInt(2))*.5f;
                int start=points.Count;
                for (int k=0;k<4;k++)
                {
                    int a=k%2,b=k/2;
                    points.Add(Vector3.up*(t-.46f)+(dir*b+across*((a-.5f)*1.33f))*span);
                    normals.Add(dir);
                    uv.Add(tile+new Vector2(a*.498f+.001f,b*.498f+.001f));
                    data.Add(new Color(1,.63f+b*.26f,b,t));
                }
                indices.Add(start);indices.Add(start+2);indices.Add(start+1);
                indices.Add(start+1);indices.Add(start+2);indices.Add(start+3);
            }
            var mesh=new Mesh { name="Branch" };
            mesh.SetVertices(points);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,uv);
            mesh.SetColors(data);
            mesh.SetTriangles(indices,0);
            mesh.UploadMeshData(true);
            return mesh;
        }

        static Mesh Make(int variety, int level)
        {
            var rng = Random.CreateFromIndex((uint)(variety * 2189 + 917));
            var vertices = new List<Vector3>();
            var normals = new List<Vector3>();
            var uv = new List<Vector2>();
            var data = new List<Color>();
            var indices = new List<int>();
            float width = Diameter(variety);
            float start = rng.NextFloat(.16f,.37f);
            float branch = rng.NextFloat(.143f,.226f);
            float slope = rng.NextFloat(-.38f,.04f);
            float taper = rng.NextFloat(.57f,1.22f);

            void Vertex(Vector3 p, Vector3 n, float u, float v, float leaf, float ambient, float edge, float t)
            {
                vertices.Add(p - Vector3.up*.5f);
                normals.Add(n.normalized);
                uv.Add(new Vector2(u,v));
                data.Add(new Color(leaf,ambient,edge,t));
            }

            // Each pair forms a plank of a strip. Both faces receive light and cast a shadow.
            void Strip()
            {
                int k = vertices.Count - 4;
                indices.Add(k); indices.Add(k + 2); indices.Add(k + 1);
                indices.Add(k + 1); indices.Add(k + 2); indices.Add(k + 3);
            }

            int sides = level == 0 ? 11 : level == 1 ? 7 : 4;
            int rings = level == 0 ? 6 : 2;
            for (int j = 0; j < sides; j++)
            {
                for (int k = 0; k <= rings; ++k)
                {
                    float h = (float)k/rings;
                    float radius = width * (.495f - .46f*h + (k == 0 ? .177f : 0));
                    for (int s = 0; s <= 1; s++)
                    {
                        float u = (j+s)/(float)sides;
                        Vector3 outward = new Vector3(Cos(u*2*PI),0,Sin(u*2*PI));
                        Vertex(outward*radius + Vector3.up*h, outward, u, h*7.2f, 0, Lerp(.51f,.93f,h*3),0,h);
                    }
                    if (k > 0) Strip();
                }
            }

            int whorls = level == 0 ? 17 : level == 1 ? 14 : 8;
            float phase = 0;
            for (int w = 0; w < whorls; w++)
            {
                float t = (w+rng.NextFloat(0,.53f))/whorls;
                float height = Lerp(start,.985f,t);
                float reach = (.055f + (branch-.055f)*Pow(1-t,taper)) * (level == 2 ? 1.07f : 1);
                float tilt = slope*(1-t) + .6f*t*t + .31f*Pow(t,6);
                int count = level == 0 ? rng.NextInt(6,10) : level == 1 ? 6 : 4;
                phase += rng.NextFloat(.65f,2.5f);
                for (int j = 0; j < count; j++)
                {
                    float a = phase + 2*PI*(j+rng.NextFloat(-.31f,.31f))/count;
                    Vector3 outDir = new Vector3(Cos(a),0,Sin(a));
                    Vector3 across = Vector3.Cross(Vector3.up, outDir);
                    int sector=(RoundToInt(a*2/PI)&3)+(height>.54f ? 4 : 0);
                    float l = reach*rng.NextFloat(.63f,1.21f);
                    float rise = tilt+rng.NextFloat(-.21f,.23f);
                    Vector3 dir = (outDir+Vector3.up*rise).normalized;
                    Vector3 root = Vector3.up*(height+rng.NextFloat(-.02f,.02f));
                    float blue = rng.NextFloat(.85f,1.05f);
                    float roll = rng.NextFloat(-.67f,.67f);
                    int sheets = level == 0 || (level == 1 && j%2==0) ? 2 : 1;
                    for (int face = 0; face < sheets; face++)
                    {
                        float phi = roll + face*1.29f;
                        Vector3 side = across*Cos(phi) + Vector3.up*Sin(phi);
                        float amplitude = level == 0 ? .56f : level == 1 ? .715f : 1.04f;
                        float half = amplitude*l*(face==0 ? 1 : .73f);
                        Vector2 tile = new Vector2(rng.NextInt(2),rng.NextInt(2))*.5f;
                        int steps = level == 0 ? 3 : 1;
                        for (int k = 0; k <= steps; ++k)
                        {
                            float u = k/(float)steps;
                            Vector3 axis = root + dir*(u*l) - Vector3.up*(.10f*Sin(PI*u)*l);
                            for (int s = 0; s <= 1; s++)
                            {
                                Vector3 n = Vector3.up*.76f + outDir*.57f + (s*2-1)*side*.58f;
                                Vertex(axis+(s*2-1)*side*half,n, tile.x+.001f+.498f*s,tile.y+.001f+.498f*u,
                                    height>.846f ? 9 : 1+sector, (.28f+.16f*t+.51f*u)*blue, u, height);
                            }
                            if (k > 0) Strip();
                        }
                    }
                }
            }
            // The leader and its terminal shoots interrupt the otherwise horizontal last tier.
            for (int j = 0; j < 3; ++j)
            {
                float a = j*PI/3;
                Vector3 side = new Vector3(Cos(a),0,Sin(a));
                for (int k = 0; k < 2; ++k)
                {
                    for (int s = 0; s <= 1; ++s)
                        Vertex(Vector3.up*(.878f+k*.133f)+side*((s*2-1)*.059f),
                            Vector3.up+(s*2-1)*side,.5f*s,.5f*k,9,.68f+.31f*k,k,.93f);
                    if (k > 0) Strip();
                }
            }

            var mesh = new Mesh { name = $"Pine {variety} / {level}" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,uv);
            mesh.SetColors(data);
            mesh.SetTriangles(indices,0);
            mesh.bounds = new Bounds(Vector3.zero,new Vector3(1,1.19f,1));
            mesh.UploadMeshData(true);
            return mesh;
        }
    }
}
