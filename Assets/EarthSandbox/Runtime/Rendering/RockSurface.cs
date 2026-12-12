using System.Collections.Generic;
using UnityEngine;

namespace EarthSandbox
{
    /// <summary>Chipped edges and weathering shared by stones of a common shape.
    /// The exact bearing face and the original low-cost convex physics hull remain intact.</summary>
    internal static class RockSurface
    {
        public static Mesh Build(ShapeLibrary.Shape shape,int levels)
        {
            var points=new List<Vector3>(shape.Corners);
            var faces=shape.Faces;
            var edge=new Dictionary<(int,int),int>();
            int Half(int a,int b)
            {
                var key=a<b ? (a,b) : (b,a);
                if (edge.TryGetValue(key,out int m)) return m;
                int id=points.Count;
                points.Add((points[a]+points[b])*.5f);
                edge.Add(key,id);
                return id;
            }

            for (int pass=0;pass<levels;pass++)
            {
                edge.Clear();
                var next=new int[faces.Length*4];
                int n=0;
                for (int i=0;i<faces.Length;i+=3)
                {
                    int a=faces[i],b=faces[i+1],c=faces[i+2];
                    int d=Half(a,b),e=Half(b,c),f=Half(c,a);
                    next[n++]=a; next[n++]=d; next[n++]=f;
                    next[n++]=d; next[n++]=b; next[n++]=e;
                    next[n++]=f; next[n++]=e; next[n++]=c;
                    next[n++]=d; next[n++]=e; next[n++]=f;
                }
                faces=next;
            }

            var rounded=new Vector3[points.Count];
            float seed=shape.Style*19.314f+3.82f;
            for (int i=0;i<points.Count;i++)
            {
                var p=points[i];
                Vector3 gradient=Vector3.zero;
                float mass=0;
                foreach (var cut in shape.Planes)
                {
                    float distance=cut.Offset-Vector3.Dot(cut.Normal,p);
                    float w=Mathf.Clamp01(1-distance*12);
                    gradient+=cut.Normal*(w*w);
                    mass+=w*w;
                }
                var outward=rounded[i]=gradient.normalized;
                float x=p.x-p.z*.613f+seed;
                float y=p.y+p.z*.217f+p.x*.061f;
                float broad=Mathf.PerlinNoise(x*3.72f,y*4.47f)-.5f;
                float grit=Mathf.PerlinNoise((p.z+p.x*.5f)*13.2f,y*17.3f-seed)-.5f;
                float vein=Mathf.Abs(Mathf.Repeat(y*3.51f+broad*.41f+.14f,1)-.5f);
                float carve=Mathf.Clamp01(1-vein*10);
                float bevel=Mathf.Clamp01(mass-1)*(.027f+.039f*grit);
                float relief=Mathf.Clamp(.085f*broad+.043f*grit-.023f*carve,-.043f,.027f);
                float grip=Mathf.SmoothStep(0,1,(p.y+.5f)*13);
                points[i]=p+grip*(p.normalized*relief-outward*bevel);
            }

            var mesh=new Mesh { name="Weathered "+shape.Style };
            mesh.SetVertices(points);
            mesh.SetTriangles(faces,0);
            mesh.RecalculateNormals();
            var normals=mesh.normals;
            for (int i=0;i<normals.Length;i++)
            {
                // Slivers near the intersection of three planes can generate
                // unstable face normals. Fall back to the joint gradient.
                float cosine=Vector3.Dot(rounded[i],normals[i]);
                normals[i]=Vector3.Lerp(rounded[i],normals[i],Mathf.Clamp01(cosine*1.48f)*.66f).normalized;
            }
            mesh.normals=normals;
            mesh.uv=new Vector2[points.Count];
            return mesh;
        }
    }
}
