using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;
using Random=Unity.Mathematics.Random;

namespace EarthSandbox
{
    /// <summary>Loosened soil and lateral roots share the motion of the lowest part of a trunk.</summary>
    static class RootPlate
    {
        public static Mesh Make(uint seed)
        {
            var rng=Random.CreateFromIndex(seed);
            var vertices=new List<Vector3>();
            var normals=new List<Vector3>();
            var indices=new List<int>();

            void Band(Vector3 centre,Vector3 tangent,Vector3 across,float width,float height,int sides,bool join)
            {
                Vector3 side=Vector3.Cross(across,tangent).normalized;
                int first=vertices.Count;
                for (int i=0;i<sides;i++)
                {
                    float theta=i*(2*PI/sides);
                    Vector3 r=across*(width*Cos(theta))+side*(height*Sin(theta));
                    vertices.Add(centre+r*rng.NextFloat(.81f,1.16f));
                    normals.Add(r.normalized);
                    if (!join) continue;
                    int a=first+i-sides,b=first+(i+1)%sides-sides;
                    indices.Add(a); indices.Add(a+sides); indices.Add(b);
                    indices.Add(b); indices.Add(a+sides); indices.Add(b+sides);
                }
            }
            for (int i=0;i<7;i++)
            {
                float u=i/6f;
                float r=(.008f+Sin(PI*u))*.58f;
                Band(Vector3.up*Lerp(-.34f,.29f,u),Vector3.up,Vector3.right,r,r,24,i>0);
            }
            for (int i=0;i<19;i++)
            {
                float a=(i+rng.NextFloat(-.31f,.31f))*(2*PI/19);
                Vector3 outDir=new Vector3(Cos(a),rng.NextFloat(-.48f,-.07f),Sin(a));
                Vector3 side=Vector3.Cross(outDir,Vector3.up).normalized;
                Vector3 p=Vector3.up*rng.NextFloat(.11f,.4f);
                float extent=rng.NextFloat(.65f,1.18f);
                float width=rng.NextFloat(.048f,.105f);
                for (int j=0;j<=7;j++)
                {
                    float u=j/7f;
                    float w=width*(1-.94f*u);
                    var v=p+outDir*(u*extent)+side*rng.NextFloat(-.051f,.051f)
                        +Vector3.up*(-.18f*Sin(PI*u)+rng.NextFloat(-.078f,.053f));
                    Band(v,outDir,side,w,w*1.14f,6,j>0);
                    if (j==4 && i%2==1) outDir+=side*.12f;
                }
            }
            var mesh=new Mesh { name="Roots and soil" };
            mesh.SetVertices(vertices);
            mesh.SetNormals(normals);
            mesh.SetUVs(0,new Vector2[vertices.Count]);
            mesh.SetTriangles(indices,0);
            mesh.UploadMeshData(true);
            return mesh;
        }

        public static float Radius(Piece p) => Clamp(p.InitialSize.x*2.76f,.55f,1.54f);

        public static void Attach(Piece p,ShapeLibrary shapes)
        {
            if (p.Roots)
            {
                p.Roots.SetActive(true);
                return;
            }
            p.Roots=Landscape.Attach(p.Node,shapes.Roots[p.GrainId%shapes.Roots.Length],shapes.Material);
            float scale=Radius(p);
            p.Roots.transform.localScale=new Vector3(scale/p.Size.x,scale/p.Size.y,scale/p.Size.z);
            p.Roots.transform.localPosition=Vector3.down*.5f;
            var block=new MaterialPropertyBlock();
            block.SetVector("_ESFinish",new Vector4(7,p.GrainId*.017f,.48f,p.Char));
            block.SetVector("_ESSize",new Vector4(scale,scale,scale,p.Temperature));
            p.Roots.GetComponent<MeshRenderer>().SetPropertyBlock(block);
        }
    }
}
