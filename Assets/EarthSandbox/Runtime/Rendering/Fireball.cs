using System;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    /// <summary>Segments live in the experiment. Only their projection, width compensation
    /// and the choice of the dominant shadow caster depend on presentation.</summary>
    internal sealed class Fireball : IDisposable
    {
        const int Slots=12160;
        const MeshUpdateFlags Fast=MeshUpdateFlags.DontRecalculateBounds|MeshUpdateFlags.DontValidateIndices|
            MeshUpdateFlags.DontNotifyMeshUsers|MeshUpdateFlags.DontResetBoneBounds;

        [StructLayout(LayoutKind.Sequential)]
        struct Point
        {
            public Vector3 Position;
            public Vector4 UV;
            public Vector2 Layer;

            public Point(Vector3 pos,float u,float v,float t,float power,float mode,float seed)
            {
                Position=pos;
                UV=new Vector4(u,v,t,power);
                Layer=new Vector2(mode,seed);
            }
        }

        readonly Point[] points=new Point[Slots*4];
        readonly Mesh mesh;
        readonly Material material;
        readonly GameObject ribbon;
        readonly Camera lens;
        readonly Light source;
        readonly Vector3 sun;
        readonly Quaternion day;
        Vector3 eye,right,up,gaze;
        int count;
        public Vector3 Direction { get; private set; }
        public float Radiance { get; private set; }

        public Fireball(Camera camera,Light light)
        {
            lens=camera;
            source=light;
            day=light.transform.rotation;
            sun=-light.transform.forward;
            mesh=new Mesh { name="Atmospheric trail" };
            mesh.MarkDynamic();
            mesh.SetVertexBufferParams(Slots*4,new VertexAttributeDescriptor(VertexAttribute.Position),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord0,VertexAttributeFormat.Float32,4),
                new VertexAttributeDescriptor(VertexAttribute.TexCoord1,VertexAttributeFormat.Float32,2));
            var indices=new ushort[Slots*6];
            for (int i=0;i<Slots;i++)
            {
                int k=i*4,f=i*6;
                indices[f]=(ushort)k;
                indices[f+1]=(ushort)(k+1);
                indices[f+2]=(ushort)(k+2);
                indices[f+3]=(ushort)k;
                indices[f+4]=(ushort)(k+2);
                indices[f+5]=(ushort)(k+3);
            }
            mesh.SetIndexBufferParams(indices.Length,IndexFormat.UInt16);
            mesh.SetIndexBufferData(indices,0,0,indices.Length,Fast);
            mesh.subMeshCount=1;
            mesh.bounds=new Bounds(Vector3.zero,Vector3.one*868000);
            material=EnvironmentView.Make("EarthBolide");
            ribbon=Landscape.Attach(null,mesh,material,false);
            ribbon.SetActive(false);
        }

        public void Dispose()
        {
            if (source) source.transform.rotation=day;
            Object.Destroy(mesh);
            Object.Destroy(material);
            Object.Destroy(ribbon);
        }

        void Flare(Vector3 p,float width,float intensity,float seed,float kind)
        {
            if (count>=Slots || Vector3.Dot(p-eye,gaze)<0) return;
            int i=4*count++;
            var r=width*right;
            var u=width*up;
            points[i]=new Point(p-r-u,-1,-1,0,intensity,kind,seed);
            points[i+1]=new Point(p+r-u,1,-1,0,intensity,kind,seed);
            points[i+2]=new Point(p+r+u,1,1,0,intensity,kind,seed);
            points[i+3]=new Point(p-r+u,-1,1,0,intensity,kind,seed);
        }

        static Vector3 Drift(in Condensation q,Vector3 p,float age)
        {
            float turn=p.y*.0071f+q.Body*1.5f;
            var eddy=new Vector3(Sin(turn),Cos(turn*.41f)*.5f,Sin(turn*.76f));
            return p+(q.Wind+eddy*(2.7f+q.Light))*age;
        }

        void Trail(in Condensation q,float now)
        {
            float age=now-q.End;
            if (age<0 || age>40 || count>=Slots) return;
            var start=Drift(q,q.A,now-q.Start);
            var end=Drift(q,q.B,age);
            float z=Vector3.Dot(end-eye,gaze);
            if (z<-450) return;
            var delta=end-start;
            Vector3 side=Vector3.Cross(delta,eye-start).normalized;
            float d=Vector3.Distance(eye,end);
            float pixel=Max(0,d*.00068f);
            float size=q.Width*(.79f+q.Light*1.03f)+pixel;
            int steps=d<1600 && age<.08f ? 14 : d<4000 && age<.29f ? 4 : 1;
            float seed=q.Body*.2371f;
            float luminance=q.Light*Clamp01(1.35f-age*.034f);
            float length=(q.B-q.A).magnitude;
            float v=q.End*5.2f;
            for (int j=0;j<steps && count<Slots;j++)
            {
                float u=(float)j/steps,f=(j+1f)/steps;
                float t=now-Lerp(q.Start,q.End,u),s=now-Lerp(q.Start,q.End,f);
                float widthA=size+Sqrt(Max(0,t))*(1.75f+4.24f*q.Light);
                float widthB=size+Sqrt(Max(0,s))*(1.75f+4.24f*q.Light);
                var a=start+delta*u;
                var b=start+delta*f;
                float va=v-length*.019f*(1-u),vb=v-length*.019f*(1-f);
                int i=4*count++;
                points[i]=new Point(a-side*widthA,-1,va,t,luminance,0,seed);
                points[i+1]=new Point(a+side*widthA,1,va,t,luminance,0,seed);
                points[i+2]=new Point(b+side*widthB,1,vb,s,luminance,0,seed);
                points[i+3]=new Point(b-side*widthB,-1,vb,s,luminance,0,seed);
            }
        }

        void Cast(Experiment w)
        {
            var entry=w.Entry;
            float light=0;
            Vector3 ray=sun;
            for (int i=0;i<entry.Path.Active.Count;i++)
            {
                var f=entry.Path.Active[i];
                if (f.Submerged) continue;
                Vector3 at=f.Position;
                float power=FlightPath.Luminosity(f.Watts,f.Speed);
                float intensity=power*power*Min(3.9f,49000/Max(1,at.magnitude));
                if (intensity>light)
                {
                    light=intensity;
                    ray=at;
                }
            }
            if (entry.LightEnd>w.Seconds)
            {
                float power=(entry.LightEnd-w.Seconds)*9.5f;
                if (power>light)
                {
                    light=power;
                    ray=entry.LightAt+Vector3.up*27;
                }
            }
            ray.y=Max(ray.y,ray.magnitude*.136f);
            Radiance=light;
            Direction=Vector3.Slerp(sun,ray.normalized,SmoothStep(0,1,Clamp01(light*1.28f)));
            if (light>0) source.transform.rotation=Quaternion.LookRotation(-Direction,Vector3.forward);
            else if (source.transform.rotation!=day) source.transform.rotation=day;
            Shader.SetGlobalVector("_ESDirect",new Vector4(Direction.x,Direction.y,Direction.z,light));
        }

        public void Draw(Experiment w,bool prime)
        {
            Cast(w);
            count=0;
            float now=w.Seconds;
            var path=w.Entry.Path;
            if (path.Active.Count>0 || path.WakeCount>0 && now-path.Wake(path.WakeCount-1).End<40)
            {
                var tr=lens.transform;
                eye=tr.position;
                right=tr.right;
                up=tr.up;
                gaze=tr.forward;
                int first=path.First;
                for (int i=path.WakeCount-1;i>=first;i--)
                {
                    if (now-path.Wake(i).End>40) { first=i+1;break; }
                }
                for (int i=first;i<path.WakeCount;i++) Trail(path.Wake(i),now);
                for (int i=0;i<path.Active.Count;i++)
                {
                    var f=path.Active[i];
                    if (f.Submerged) continue;
                    var p=f.Position;
                    float core=(float)f.Radius;
                    float intensity=FlightPath.Luminosity(f.Watts,f.Speed);
                    float distance=Vector3.Distance(p,eye);
                    if (intensity>.005f)
                    {
                        float span=core*(6.9f+17*intensity)+distance*(.007f+.063f*intensity);
                        Flare(p,span,intensity,f.Number,1);
                    }
                    if (distance<2400) Flare(p,core,1-intensity,f.Number,2);
                }
                var log=w.Events;
                for (int i=log.Count-1;i>=log.First;i--)
                {
                    var e=log[i];
                    float age=now-e.Time;
                    if (age>.61f) break;
                    if (age<0 || e.Kind!=Occurrence.Flash && e.Kind!=Occurrence.Strike) continue;
                    bool ground=e.Kind==Occurrence.Strike;
                    float bright=Clamp01((Log10(e.Energy)-6)*.22f)*Exp(-age*(ground ? 8.6f : 6.8f));
                    float width=ground ? Max(1.7f,e.Radius)*(1.06f+5.3f*age) :
                        12*e.Radius+Vector3.Distance(e.At,eye)*.078f;
                    Flare(e.At+Vector3.up*(ground ? (.063f+age)*e.Radius : 0),width,bright,e.Sequence,ground ? 3 : 1);
                }
            }
            if (prime && count==0) count=1;
            if (ribbon.activeSelf!=(count>0)) ribbon.SetActive(count>0);
            if (count==0) return;
            mesh.SetVertexBufferData(points,0,0,count*4,0,Fast);
            mesh.SetSubMesh(0,new SubMeshDescriptor(0,count*6) { vertexCount=count*4,bounds=mesh.bounds },Fast);
        }
    }
}
