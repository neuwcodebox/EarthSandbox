using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    /// <summary>A repeatable set of tufts and ground plants over the physical terrain.
    /// Roots use the same half-metre triangle diagonal as the contact surface.</summary>
    sealed class Understory : IDisposable
    {
        const int Patch=8;
        readonly Material material;
        readonly Mesh coarse,detail;
        readonly Texture2D current,initial;
        readonly Matrix4x4[] poses=new Matrix4x4[240];
        readonly Matrix4x4[] close=new Matrix4x4[128];
        readonly Camera lens;
        Experiment last;
        int revision,reference;
        RenderParams parameters;

        public Understory(Camera camera)
        {
            lens=camera;
            material=EnvironmentView.Make("EarthHerbs");
            material.enableInstancing=true;
            parameters=new RenderParams(material)
            {
                receiveShadows=true,shadowCastingMode=ShadowCastingMode.Off,
                motionVectorMode=MotionVectorGenerationMode.ForceNoMotion,
                lightProbeUsage=LightProbeUsage.Off,reflectionProbeUsage=ReflectionProbeUsage.Off
            };
            coarse=PatchMesh(false);
            detail=PatchMesh(true);
            current=Ground("Contact field");
            initial=Ground("Undisturbed soil");
            material.SetTexture("_ESHeight",current);
            material.SetTexture("_ESBed",initial);
        }

        static Texture2D Ground(string name) =>
            new Texture2D(Basin.GroundSide,Basin.GroundSide,TextureFormat.RFloat,false,true)
            {
                name=name,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp
            };

        public void Draw(Experiment world,Vector3 eye)
        {
            var b=world.Basin;
            if (Mathf.Max(Mathf.Abs(eye.x),Mathf.Abs(eye.z))>237 || eye.y-b.Height(eye.x,eye.z)>94) return;
            if (world!=last || reference!=world.Terrain.ReferenceRevision)
            {
                reference=world.Terrain.ReferenceRevision;
                initial.SetPixelData(b.Original,0);
                initial.Apply(false,false);
                material.SetVector("_ESBasin",new Vector4(b.Shape.Level,b.Shape.Mouth,b.Shape.Outlet-5,0));
                last=world;
                revision=-1;
            }
            if (revision!=world.Terrain.Revision)
            {
                current.SetPixelData(b.Ground,0);
                current.Apply(false,false);
                revision=world.Terrain.Revision;
            }
            var forward=lens.transform.forward;
            float half=Mathf.Tan(lens.fieldOfView*Mathf.Deg2Rad*.5f);
            float cone=1f/(1+half*half*(1+lens.aspect*lens.aspect));
            int n=0,m=0;
            int left=Mathf.FloorToInt(eye.x/Patch),top=Mathf.FloorToInt(eye.z/Patch);
            for (int z=Mathf.Max(-24,top-7);z<=Mathf.Min(23,top+7);z++)
            for (int x=Mathf.Max(-24,left-7);x<=Mathf.Min(23,left+7);x++)
            {
                float u=(x+.5f)*Patch,v=(z+.5f)*Patch;
                Vector3 centre=new Vector3(u,b.Height(u,v),v);
                var delta=centre-eye;
                float d=delta.sqrMagnitude;
                float range=Vector3.Dot(forward,delta)+11;
                if (d>52*52 || range<0 || range*range<d*cone) continue;
                uint key=(uint)((x+24)+48*(z+24)+1)*12143u;
                var rng=Geography.Stream(key);
                var pose=Matrix4x4.TRS(centre,Quaternion.Euler(0,90*rng.NextInt(0,4),0),Vector3.one);
                poses[n++]=pose;
                if (d<28*28) close[m++]=pose;
            }
            if (n>0) Graphics.RenderMeshInstanced(parameters,coarse,0,poses,n);
            if (m>0) Graphics.RenderMeshInstanced(parameters,detail,0,close,m);
        }

        static Mesh PatchMesh(bool near)
        {
            var vertices=new List<Vector3>();
            var features=new List<Vector4>();
            var colour=new List<Color>();
            var faces=new List<int>();
            Random r=Geography.Stream(near ? 26197u : 979u);
            void Point(Vector2 root,Vector3 offset,float h,float variety,Color tint)
            {
                vertices.Add(new Vector3(root.x,0,root.y)+offset);
                features.Add(new Vector4(root.x,root.y,h,variety));
                colour.Add(tint);
            }
            // Individual tapered blades with a sunlit tip. Broader foliage uses
            // the same five vertices but has its widest point above the stem.
            void Blade(Vector2 root,float angle,float tilt,float height,float width,float species,Color tint)
            {
                var dir=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                var side=new Vector3(-dir.z,0,dir.x)*width;
                int k=vertices.Count;
                float start=species>1.5f ? .24f : 1;
                float span=species>1.5f ? 1.63f : .61f;
                Vector3 end=height*(Vector3.up+dir*tilt);
                Vector3 fold=height*(Vector3.up*.61f+dir*(tilt*.23f));
                Point(root,-start*side,0,species,tint);
                Point(root, start*side,0,species,tint);
                Point(root, fold-side*span,.58f,species,tint);
                Point(root, fold+side*span,.58f,species,tint);
                Point(root,end,1,species,tint);
                faces.Add(k); faces.Add(k+2); faces.Add(k+1);
                faces.Add(k+1); faces.Add(k+2); faces.Add(k+3);
                faces.Add(k+2); faces.Add(k+4); faces.Add(k+3);
            }
            int groups=near ? 538 : 259;
            for (int i=0;i<groups;i++)
            {
                Vector2 site=r.NextFloat2(-Patch*.5f,Patch*.5f);
                float species=r.NextFloat();
                bool broad=species<.086f;
                bool tall=species>.73f;
                int count=r.NextInt(near?4:3,near?9:7);
                float height=broad ? r.NextFloat(.064f,.19f) : r.NextFloat(.095f,.31f)*(tall ? 1.61f : 1);
                float rad=broad ? .014f : .096f;
                float phase=r.NextFloat(0,Mathf.PI*2);
                float straw=tall ? r.NextFloat(.28f,.88f) : broad ? 0 : r.NextFloat(.03f,.41f);
                float chance=r.NextFloat();
                for (int j=0;j<count;j++)
                {
                    float angle=phase+j*2.39996f+r.NextFloat(-.49f,.49f);
                    float tilt=broad ? r.NextFloat(.99f,1.68f) : r.NextFloat(.13f,.87f);
                    float width=(near ? .0064f : .0109f)*r.NextFloat(.73f,1.54f)*(broad ? 2.16f : 1);
                    Vector2 root=site+new Vector2(Mathf.Cos(angle),Mathf.Sin(angle))*r.NextFloat(.002f,rad);
                    var hue=new Color(straw,r.NextFloat(.48f,1),chance,near?1:0);
                    Blade(root,angle,tilt,height*r.NextFloat(.55f,1.31f),width,broad ? 2 : tall ? 1 : 0,hue);
                }
            }
            var patch=new Mesh { name=near ? "Understory detail" : "Tufts and wild oats" };
            patch.SetVertices(vertices);
            patch.SetUVs(0,features);
            patch.SetColors(colour);
            patch.SetTriangles(faces,0);
            patch.bounds=new Bounds(Vector3.zero,new Vector3(Patch+2,52,Patch+2));
            patch.UploadMeshData(true);
            return patch;
        }

        public void Dispose()
        {
            Object.Destroy(current);
            Object.Destroy(initial);
            Object.Destroy(coarse);
            Object.Destroy(detail);
            Object.Destroy(material);
            last=null;
        }
    }
}
