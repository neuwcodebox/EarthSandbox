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
        public readonly Mesh Sprig=MakeSprig(), Collar=MakeCollar();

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
            Object.Destroy(Collar);
            foreach (Mesh mesh in Meshes) Object.Destroy(mesh);
        }

        // A low flare with cambium ridges that rise out of the litter. The
        // shader bends only the outer tips onto the exact terrain triangle.
        // Units here are trunk diameters. The buried root plate is separate.
        static Mesh MakeCollar()
        {
            var rng=Random.CreateFromIndex(628);
            var points=new List<Vector3>();
            var uv=new List<Vector2>();
            var normals=new List<Vector3>();
            var data=new List<Color>();
            var indices=new List<int>();
            const int sides=6;
            for (int i=0;i<7;i++)
            {
                float angle=(i+rng.NextFloat(-.32f,.32f))*(2*PI/7);
                var radial=new Vector3(Cos(angle),0,Sin(angle));
                var across=Vector3.Cross(Vector3.up,radial);
                float length=rng.NextFloat(1.53f,2.68f);
                float curl=rng.NextFloat(-.56f,.56f);
                float rise=rng.NextFloat(.76f,1.56f);
                float thickness=rng.NextFloat(.177f,.33f);
                for (int k=0;k<=7;k++)
                {
                    float t=k/7f;
                    float scale=thickness*(1-.92f*t);
                    float x=.086f+length*(.28f*t+.72f*t*t);
                    float y=rise*Pow(1-t,4.1f)+.065f*Sin(PI*t)-.103f*t-.13f*SmoothStep(0,1,(t-.62f)*2.64f);
                    var p=radial*x+Vector3.up*y+across*(curl*t*t+.046f*Sin(8*t+i));
                    float slope=4.1f*rise*Pow(1-t,3.1f)/(length*(.28f+1.44f*t));
                    var outDir=(Vector3.up+radial*slope).normalized;
                    int ring=points.Count;
                    for (int j=0;j<=sides;j++)
                    {
                        float u=(float)j/sides;
                        float a=u*2*PI;
                        var normal=Cos(a)*across+Sin(a)*outDir;
                        var offset=scale*(normal+(.26f*Sin(a)*SmoothStep(0,1,t*3))*outDir);
                        points.Add(p+offset);
                        normals.Add(normal);
                        uv.Add(new Vector2(.52f*u+.21f*i,t*1.024f+.036f*i));
                        data.Add(new Color(-1,Lerp(.88f,.53f,t),SmoothStep(0,1,t*1.65f),.018f));
                        if (k==0 || j==sides) continue;
                        int z=ring+j;
                        int prev=z-sides-1;
                        indices.Add(z); indices.Add(prev); indices.Add(z+1);
                        indices.Add(z+1); indices.Add(prev); indices.Add(prev+1);
                    }
                }
            }
            var mesh=new Mesh { name="Root collar" };
            mesh.SetVertices(points);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,uv);
            mesh.SetColors(data);
            mesh.SetTriangles(indices,0);
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one*8);
            mesh.UploadMeshData(true);
            return mesh;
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
            int rings = level == 0 ? 11 : 3;
            for (int j = 0; j < sides; j++)
            {
                for (int k = 0; k <= rings; ++k)
                {
                    float h=(float)k/rings;
                    h=level==0 ? h*(.2f+h*.8f) : h;
                    float radius=width*(.497f-.46f*h+.25f*Exp(-29*h));
                    for (int s = 0; s <= 1; s++)
                    {
                        float u = (j+s)/(float)sides;
                        Vector3 outward = new Vector3(Cos(u*2*PI),0,Sin(u*2*PI));
                        float ridge=1+(.043f+.091f*Exp(-34*h))*Sin(u*8*PI+.34f*variety+h*7);
                        Vertex(outward*(radius*ridge)+Vector3.up*h,outward,u,h*7.2f,0,Lerp(.47f,.93f,h*4),0,h);
                    }
                    if (k > 0) Strip();
                }
            }

            // Consume exactly the same random stream for all levels. Distant
            // trees retain selected whorls on the same bearings as the close mesh.
            const int whorls=17;
            float phase = 0;
            for (int w = 0; w < whorls; w++)
            {
                float t = (w+rng.NextFloat(0,.53f))/whorls;
                float height = Lerp(start,.985f,t);
                float spread=1+.119f*Sin(18*t+3*variety)+.092f*Sin(7*t+variety);
                float reach=(.039f+(branch-.039f)*Pow(1-t,taper))*spread;
                float tilt = slope*(1-t) + .6f*t*t + .31f*Pow(t,6);
                int count = rng.NextInt(6,10);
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
                    bool retain=level==0 || (level==1 ? ((w+j)%4!=1) : (w%2==0 && j%2==0));
                    const int sheets=2;
                    for (int face = 0; face < sheets; face++)
                    {
                        float phi = roll + face*1.29f;
                        Vector3 side = across*Cos(phi) + Vector3.up*Sin(phi);
                        float amplitude = level == 0 ? .56f : level == 1 ? .692f : 1.03f;
                        float half = amplitude*l*(face==0 ? 1 : .73f);
                        Vector2 tile = new Vector2(rng.NextInt(2),rng.NextInt(2))*.5f;
                        if (!retain || face==1 && (level==2 || level==1 && j%3!=0)) continue;
                        int steps = level == 0 ? 3 : 1;
                        for (int k = 0; k <= steps; ++k)
                        {
                            float u = k/(float)steps;
                            Vector3 axis=root+dir*(u*l)-Vector3.up*(.138f*Sin(PI*u)*l);
                            axis+=across*(u*u*roll*.26f*l);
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
