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
        const int Patch=8, Limit=Basin.Radius/Patch;
        readonly Material material,gravel,occlusion;
        readonly Mesh coarse,detail,stones;
        readonly Texture2D current,initial,litter;
        Experiment stand;
        float cover;
        readonly Matrix4x4[] poses=new Matrix4x4[240];
        readonly Matrix4x4[] close=new Matrix4x4[128];
        readonly Matrix4x4[] shoals=new Matrix4x4[64];
        readonly Camera lens;
        Experiment last;
        int revision,reference;
        RenderParams parameters,pebbles,contacts;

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
            gravel=EnvironmentView.Make("EarthGravel");
            gravel.enableInstancing=true;
            pebbles=parameters;
            pebbles.material=gravel;
            occlusion=EnvironmentView.Make("EarthContact");
            occlusion.enableInstancing=true;
            contacts=parameters;
            contacts.material=occlusion;
            stones=Shingle();
            coarse=PatchMesh(false);
            detail=PatchMesh(true);
            current=Ground("Contact field");
            initial=Ground("Undisturbed soil");
            litter=new Texture2D(1024,1024,TextureFormat.R8,true,true)
            {
                name="Needle litter",filterMode=FilterMode.Bilinear,wrapMode=TextureWrapMode.Clamp
            };
            Shader.SetGlobalTexture("_ESLitterMask",litter);
            Shader.SetGlobalTexture("_ESHeight",current);
            Shader.SetGlobalTexture("_ESBed",initial);
            material.SetTexture("_ESHeight",current);
            material.SetTexture("_ESBed",initial);
            gravel.SetTexture("_ESHeight",current);
            gravel.SetTexture("_ESBed",initial);
            occlusion.SetTexture("_ESHeight",current);
            occlusion.SetTexture("_ESBed",initial);
        }

        static Texture2D Ground(string name) =>
            new Texture2D(Basin.GroundSide,Basin.GroundSide,TextureFormat.RFloat,false,true)
            {
                name=name,filterMode=FilterMode.Point,wrapMode=TextureWrapMode.Clamp
            };

        public void Draw(Experiment world,Vector3 eye)
        {
            if (stand!=world || cover!=world.Forest.Cover)
            {
                stand=world;
                cover=world.Forest.Cover;
                world.Forest.Litter(litter);
            }
            var b=world.Basin;
            if (Mathf.Max(Mathf.Abs(eye.x),Mathf.Abs(eye.z))>Basin.Radius+45 || eye.y-b.Height(eye.x,eye.z)>94) return;
            var forward=lens.transform.forward;
            float half=Mathf.Tan(lens.fieldOfView*Mathf.Deg2Rad*.5f);
            float cone=1f/(1+half*half*(1+lens.aspect*lens.aspect));
            int n=0,m=0,k=0;
            int left=Mathf.FloorToInt(eye.x/Patch),top=Mathf.FloorToInt(eye.z/Patch);
            for (int z=Mathf.Max(-Limit,top-7);z<=Mathf.Min(Limit-1,top+7);z++)
            for (int x=Mathf.Max(-Limit,left-7);x<=Mathf.Min(Limit-1,left+7);x++)
            {
                float u=(x+.5f)*Patch,v=(z+.5f)*Patch;
                Vector3 centre=new Vector3(u,b.Height(u,v),v);
                var delta=centre-eye;
                float d=delta.sqrMagnitude;
                float range=Vector3.Dot(forward,delta)+11;
                if (d>52*52 || range<0 || range*range<d*cone) continue;
                uint key=(uint)((x+Limit)+2*Limit*(z+Limit)+1)*12143u;
                var rng=Geography.Stream(key);
                var pose=Matrix4x4.TRS(centre,Quaternion.Euler(0,90*rng.NextInt(0,4),0),Vector3.one);
                poses[n++]=pose;
                if (d<28*28)
                {
                    close[m++]=pose;
                    if (Mathf.Abs(centre.y-b.Shape.Stage(v))<10)
                        shoals[k++]=pose;
                }
            }
            // No visible roots at altitude. Keep the same near-ground field
            // available within the 54 m range used by glass reflections.
            if (n==0 && eye.y-b.Height(eye.x,eye.z)>63) return;
            if (world!=last || reference!=world.Terrain.ReferenceRevision)
            {
                reference=world.Terrain.ReferenceRevision;
                initial.SetPixelData(b.Original,0);
                initial.Apply(false,false);
                last=world;
                revision=-1;
            }
            if (revision!=world.Terrain.Revision)
            {
                current.SetPixelData(b.Ground,0);
                current.Apply(false,false);
                revision=world.Terrain.Revision;
            }
            if (n>0) Graphics.RenderMeshInstanced(parameters,coarse,0,poses,n);
            if (m>0) Graphics.RenderMeshInstanced(parameters,detail,0,close,m);
            if (k>0)
            {
                Graphics.RenderMeshInstanced(pebbles,stones,0,shoals,k);
                Graphics.RenderMeshInstanced(contacts,stones,1,shoals,k);
            }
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
            // Tapered blades with a sunlit tip. Broader foliage uses
            // a wider fold. Near the eye, fine blades curl over at the tip.
            void Blade(Vector2 root,float angle,float tilt,float height,float width,float species,Color tint)
            {
                var dir=new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle));
                var side=new Vector3(-dir.z,0,dir.x)*width;
                int k=vertices.Count;
                if (species>1.5f)
                {
                    // Petiole, raised midrib and slightly twisted leaf margins.
                    // Store the signed distance from the rib in the straw channel.
                    float twist=Mathf.Sin(angle*11)*.44f;
                    int steps=near ? 7 : 5;
                    for (int j=0;j<=steps;j++)
                    {
                        float t=(float)j/steps;
                        float u=Mathf.Clamp01((t-.21f)/.8f);
                        float spread=.094f*(1-t)+1.68f*Mathf.Pow(Mathf.Sin(u*Mathf.PI),.68f);
                        var mid=height*t*(Vector3.up*(1.52f-(.45f+.33f*tilt)*t*t)+dir*(tilt*(.54f+.46f*t)));
                        for (int e=-1;e<=1;e++)
                        {
                            var edge=side*(e*spread)+Vector3.up*(width*spread*(-.32f*Mathf.Abs(e)+e*t*twist));
                            tint.r=e;
                            Point(root,mid+edge,t,species,tint);
                            if (j==0 || e==1) continue;
                            int p=vertices.Count-1;
                            faces.Add(p-3); faces.Add(p); faces.Add(p-2);
                            faces.Add(p-2); faces.Add(p); faces.Add(p+1);
                        }
                    }
                    return;
                }
                Vector3 end=height*(Vector3.up+dir*tilt);
                Vector3 fold=height*(Vector3.up*.61f+dir*(tilt*.23f));
                Point(root,-side,0,species,tint);
                Point(root, side,0,species,tint);
                if (near)
                {
                    // The outer blades bow more than the vertical shoots.
                    float curl=.14f+tilt*(.41f+.12f*tint.g);
                    for (int n=1;n<=4;n++)
                    {
                        float t=.25f*n;
                        var arc=height*t*(Vector3.up*(1.18f-t*curl)+dir*(tilt*t));
                        var w=side*(1-t*t);
                        Point(root,arc-w,t,species,tint);
                        if (n<4) Point(root,arc+w,t,species,tint);
                        int p=k+(n-1)*2;
                        faces.Add(p); faces.Add(p+2); faces.Add(p+1);
                        if (n<4) { faces.Add(p+1); faces.Add(p+2); faces.Add(p+3); }
                    }
                    return;
                }
                Point(root, fold-side*.61f,.58f,species,tint);
                Point(root, fold+side*.61f,.58f,species,tint);
                Point(root,end,1,species,tint);
                faces.Add(k); faces.Add(k+2); faces.Add(k+1);
                faces.Add(k+1); faces.Add(k+2); faces.Add(k+3);
                faces.Add(k+2); faces.Add(k+4); faces.Add(k+3);
            }
            int groups=near ? 610 : 259;
            for (int i=0;i<groups;i++)
            {
                Vector2 site=r.NextFloat2(-Patch*.5f,Patch*.5f);
                float species=r.NextFloat();
                bool broad=species<.086f;
                bool tall=species>.73f;
                int count=r.NextInt(near?4:3,near?9:7);
                float height=broad ? r.NextFloat(.064f,.19f) : r.NextFloat(.082f,.297f)*(tall ? 1.64f : 1);
                float rad=broad ? .014f : .096f;
                float phase=r.NextFloat(0,Mathf.PI*2);
                float straw=tall ? r.NextFloat(.28f,.88f) : broad ? 0 : r.NextFloat(.03f,.41f);
                float chance=r.NextFloat();
                for (int j=0;j<count;j++)
                {
                    float angle=phase+j*2.39996f+r.NextFloat(-.49f,.49f);
                    float tilt=broad ? r.NextFloat(.99f,1.68f) : r.NextFloat(.19f,1.07f);
                    float width=(near ? .005f : .0096f)*r.NextFloat(.73f,1.54f)*(broad ? 2.16f : 1);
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

        // A thin dressing of small pebbles. Larger mobile stones are individual
        // members of the physical shore. These have no mass or collision shape.
        static Mesh Shingle()
        {
            var points=new List<Vector3>();
            var anchors=new List<Vector4>();
            var colours=new List<Color>();
            var faces=new List<int>();
            var contacts=new List<int>();
            var random=Geography.Stream(87913);
            for (int i=0;i<195;i++)
            {
                Vector2 scatter=random.NextFloat2(-Patch*.5f,Patch*.5f);
                float baseSize=.032f+Mathf.Pow(random.NextFloat(),2)*.142f;
                int count=random.NextInt(2,6);
                for (int j=0;j<count;j++)
                {
                    float r=baseSize*(j==0 ? 1 : random.NextFloat(.22f,.78f));
                    float yaw=random.NextFloat(0,Mathf.PI*2);
                    var dir=new Vector2(Mathf.Cos(yaw),Mathf.Sin(yaw));
                    var root=scatter+dir*(j==0 ? 0 : baseSize*random.NextFloat(1.25f,4.1f));
                    float chance=random.NextFloat();
                    var anchor=new Vector4(root.x,root.y,r,chance);
                    float stretch=random.NextFloat(.52f,1);
                    float height=random.NextFloat(.26f,.78f);
                    float hue=random.NextFloat();
                    var tone=Color.Lerp(new Color(.069f,.073f,.071f),new Color(.34f,.204f,.105f),hue*hue);
                    tone=Color.Lerp(tone,new Color(.49f,.46f,.394f),Mathf.Pow(random.NextFloat(),5));
                    tone*=random.NextFloat(.54f,1.17f);
                    int start=points.Count;
                    int sides=r<.052f ? 5 : 8;
                    var spin=Quaternion.Euler(0,random.NextFloat(360),0);
                    void Vertex(float x,float y,float z)
                    {
                        points.Add(new Vector3(root.x,0,root.y)+spin*new Vector3(x*r,y*r*height,z*r*stretch));
                        anchors.Add(anchor);
                        colours.Add(new Color(tone.r,tone.g,tone.b,Mathf.Clamp01(.21f+y)));
                    }
                    for (int ring=0;ring<2;ring++)
                    for (int a=0;a<sides;a++)
                    {
                        float angle=(a+ring*.276f)*(2*Mathf.PI/sides);
                        float width=random.NextFloat(.77f,1.12f)*(ring==0 ? 1 : .68f);
                        float y=ring==0 ? -.61f : random.NextFloat(.44f,.82f);
                        Vertex(Mathf.Cos(angle)*width,y,Mathf.Sin(angle)*width);
                    }
                    int top=points.Count;
                    Vertex(random.NextFloat(-.31f,.31f),1,random.NextFloat(-.27f,.27f));
                    for (int a=0;a<sides;a++)
                    {
                        int p=start+a,q=start+(a+1)%sides;
                        faces.Add(p); faces.Add(p+sides); faces.Add(q);
                        faces.Add(q); faces.Add(p+sides); faces.Add(q+sides);
                        faces.Add(top); faces.Add(q+sides); faces.Add(p+sides);
                    }
                    if (r<.038f) continue;
                    // A soft contact shadow that follows the same profile and LOD.
                    // Cull it alongside the pebble on newly excavated banks.
                    int centre=points.Count;
                    for (int a=-1;a<8;a++)
                    {
                        float angle=a*(Mathf.PI*.25f);
                        float x=a<0 ? 0 : Mathf.Cos(angle);
                        float z=a<0 ? 0 : Mathf.Sin(angle);
                        Vertex(1.81f*x,0,1.81f*z);
                        colours[points.Count-1]=new Color(x,z,0,1);
                        if (a<0) continue;
                        contacts.Add(centre); contacts.Add(centre+1+(a+1)%8); contacts.Add(centre+1+a);
                    }
                }
            }
            var mesh=new Mesh { name="Shore gravel" };
            mesh.SetVertices(points);
            mesh.SetUVs(0,anchors);
            mesh.SetColors(colours);
            mesh.subMeshCount=2;
            mesh.SetTriangles(faces,0);
            mesh.SetTriangles(contacts,1);
            mesh.RecalculateNormals();
            mesh.bounds=new Bounds(Vector3.zero,new Vector3(Patch+3,52,Patch+3));
            mesh.UploadMeshData(true);
            return mesh;
        }

        public void Dispose()
        {
            Object.Destroy(current);
            Object.Destroy(initial);
            Object.Destroy(litter);
            Object.Destroy(coarse);
            Object.Destroy(detail);
            Object.Destroy(material);
            Object.Destroy(stones);
            Object.Destroy(gravel);
            Object.Destroy(occlusion);
            last=null;
        }
    }
}
