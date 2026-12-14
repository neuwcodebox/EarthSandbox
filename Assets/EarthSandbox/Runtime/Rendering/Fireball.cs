using System;
using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    /// <summary>Segments live in the experiment. Only their projection, width compensation
    /// and local flash illumination depend on presentation.</summary>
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

        NativeArray<Point> points=new NativeArray<Point>(Slots*4,Allocator.Persistent);
        NativeArray<Condensation> parcels=new NativeArray<Condensation>(FlightPath.Length,Allocator.Persistent);
        NativeReference<int> drawn=new NativeReference<int>(Allocator.Persistent);
        int generation,next;
        readonly Mesh mesh;
        readonly Material material;
        readonly GameObject ribbon;
        readonly Camera lens;
        readonly Vector3 sun;
        Vector3 eye,right,up,gaze;
        int count;
        public Vector3 Direction { get; private set; }
        public float Radiance { get; private set; }

        public Fireball(Camera camera,Light light)
        {
            lens=camera;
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
            if (points.IsCreated) points.Dispose();
            if (parcels.IsCreated) parcels.Dispose();
            if (drawn.IsCreated) drawn.Dispose();
            Object.Destroy(mesh);
            Object.Destroy(material);
            Object.Destroy(ribbon);
        }

        void Flare(Vector3 p,float width,float intensity,float seed,float kind,Vector3 motion=default,float phase=0)
        {
            if (count>=Slots || Vector3.Dot(p-eye,gaze)<0) return;
            int i=4*count++;
            var r=width*right;
            var u=width*up;
            float aspect=phase;
            if (motion.sqrMagnitude>.001f)
            {
                Vector3 tangent=Vector3.ProjectOnPlane(motion.normalized,(p-eye).normalized);
                aspect=tangent.magnitude;
                var axis=new Vector2(Vector3.Dot(tangent,right),Vector3.Dot(tangent,up)).normalized;
                if (axis.sqrMagnitude>.1f)
                {
                    u=width*(up*axis.y+right*axis.x);
                    r=width*(right*axis.y-up*axis.x);
                }
            }
            points[i]=new Point(p-r-u,-1,-1,aspect,intensity,kind,seed);
            points[i+1]=new Point(p+r-u,1,-1,aspect,intensity,kind,seed);
            points[i+2]=new Point(p+r+u,1,1,aspect,intensity,kind,seed);
            points[i+3]=new Point(p-r+u,-1,1,aspect,intensity,kind,seed);
        }

        // A parcel keeps its wind and endpoints for its entire life. A long
        // trail only adds the new endpoints to the job's buffer each frame.
        void Train(Experiment world,float now)
        {
            var path=world.Entry.Path;
            if (path.WakeCount==0) return;
            if (generation!=world.Generation || next<path.First || next>path.WakeCount)
            {
                generation=world.Generation;
                next=path.First;
            }
            for (;next<path.WakeCount;next++) parcels[next%parcels.Length]=path.Wake(next);
            new Project {
                First=path.First,End=next,Time=now,eye=eye,gaze=gaze,
                Path=parcels,points=points,Drawn=drawn
            }.Run();
            count=drawn.Value;
        }

        [BurstCompile(CompileSynchronously=true)]
        struct Project : IJob
        {
            public int First,End;
            public float Time;
            public Vector3 eye,gaze;
            [ReadOnly] public NativeArray<Condensation> Path;
            [WriteOnly] public NativeArray<Point> points;
            public NativeReference<int> Drawn;
            int count;

            public void Execute()
            {
                int first=First;
                for (int i=End-1;i>=first;i--)
                    if (Time-Path[i%Path.Length].B.Time>40) { first=i+1; break; }
                for (int i=first;i<End && count<Slots;i++) Trail(Path[i%Path.Length],Time);
                Drawn.Value=count;
            }

            static Vector3 Drift(in TrainPoint q,float age,float seed)
            {
                var p=q.Position;
                float turn=p.y*.0057f+seed*7.3f+p.x*.00031f;
                float knots=Sin(turn*.47f+1.25f);
                var eddy=new Vector3(Sin(turn+knots),Cos(turn*.68f)*.45f,Sin(turn*.76f+knots));
                return p+(q.Wind+eddy*(2.4f+1.9f*q.Light))*age;
            }

            // The sheath expands rapidly before the colder dust fans out.
            // Decrease contrast for debris whose apparent width is mostly pixel coverage.
            static float Span(float r,float power,float age,float range)
            {
                float column=Min(2.3f,Sqrt(r));
                float air=Sqrt(Max(0,age))*(2.8f+10.1f*power)+Min(1,age*7)*3.6f*power;
                return r*(1.2f+2.17f*power)+column*air+range*.0023f;
            }

            void Trail(Condensation q,float now)
            {
                float age=now-q.B.Time;
                if (age>40 || count>=Slots || now<q.A.Time) return;
                if (age<0)
                {
                    float u=InverseLerp(q.A.Time,q.B.Time,now);
                    q.B.Position=Vector3.Lerp(q.A.Position,q.B.Position,u);
                    q.B.Light=Lerp(q.A.Light,q.B.Light,u);
                    q.B.Clearance=Lerp(q.A.Clearance,q.B.Clearance,u);
                    q.B.Width=Lerp(q.A.Width,q.B.Width,u);
                    q.B.Time=now;
                    age=0;
                }
                float seed=q.Body*.2371f;
                float old=now-q.A.Time;
                var start=Drift(q.A,old,seed);
                var end=Drift(q.B,age,seed);
                if (Vector3.Dot(end-eye,gaze)<-470) return;
                var direction=q.B.Position-q.A.Position;
                float da=Vector3.Distance(eye,start),db=Vector3.Distance(eye,end);
                float d=Min(da,db);
                int steps=d<1600 && age<.08f ? 14 : d<4000 && age<.29f ? 4 : 1;
                var a=start;
                var sideA=Vector3.Cross(direction,eye-start).normalized*Span(q.A.Width,q.A.Light,old,da);
                float t=old;
                float va=q.A.Time;
                float la=q.A.Light*Min(1,.32f+.51f*q.A.Width)*q.A.Clearance;
                for (int j=0;j<steps && count<Slots;j++)
                {
                    float f=(j+1f)/steps;
                    float vb=Lerp(q.A.Time,q.B.Time,f),s=now-vb;
                    float radius=Lerp(q.A.Width,q.B.Width,f),power=Lerp(q.A.Light,q.B.Light,f);
                    var b=Vector3.Lerp(start,end,f);
                    var sideB=Vector3.Cross(direction,eye-b).normalized*Span(radius,power,s,Lerp(da,db,f));
                    float lb=power*Min(1,.32f+.51f*radius)*Lerp(q.A.Clearance,q.B.Clearance,f);
                    int i=4*count++;
                    points[i]=new Point(a-sideA,-1,va,t,la,0,seed);
                    points[i+1]=new Point(a+sideA,1,va,t,la,0,seed);
                    points[i+2]=new Point(b+sideB,1,vb,s,lb,0,seed);
                    points[i+3]=new Point(b-sideB,-1,vb,s,lb,0,seed);
                    a=b;
                    sideA=sideB;
                    t=s;
                    va=vb;
                    la=lb;
                }
            }
        }

        void Cast(Experiment w)
        {
            var entry=w.Entry;
            float light=0;
            Vector3 ray=sun;
            float span=1;
            for (int i=0;i<entry.Path.Active.Count;i++)
            {
                var f=entry.Path.Active[i];
                if (f.Submerged) continue;
                Vector3 at=w.Motion.Head(f);
                float power=FlightPath.Luminosity(f.Watts,f.Speed);
                float intensity=power*power*Min(3.9f,49000/Max(1,at.magnitude));
                if (intensity>light)
                {
                    light=intensity;
                    ray=at;
                    span=Max(120,at.magnitude);
                }
            }
            for (int k=0;k<entry.Blooms.Count;k++)
            {
                var bloom=entry.Blooms[k];
                float dt=w.ScreenTime-bloom.Time;
                if (dt<0 || dt>.48f) continue;
                float power=3.35f*Exp(-dt*8.1f)*Clamp01((Log10(bloom.Energy)-8)*.19f);
                if (power<=light) continue;
                ray=bloom.At;
                span=Max(90,ray.magnitude*.79f);
                light=power;
            }
            if (entry.LightEnd>w.ScreenTime && w.ScreenTime>=entry.LightStart)
            {
                float power=(entry.LightEnd-w.ScreenTime)*9.5f;
                if (power>light)
                {
                    light=power;
                    float radius=entry.Strikes.Count>0 ? entry.Strikes[^1].Radius : 4;
                    span=Max(8,radius*2.72f);
                    var e=entry.Strikes[^1];
                    bool wet=e.Depth>.04f && e.At.y<e.Surface-.04f;
                    ray=entry.LightAt+Vector3.up*(wet ? 0 : Max(.6f,radius*.4f));
                    if(wet) { span*=.38f; light*=.58f; }
                }
            }
            foreach (var strike in entry.Strikes)
            {
                float age=w.ScreenTime-strike.Time;
                if (age<0 || age>8 || strike.At.y<strike.Surface-.04f) continue;
                var head=new RisingHead(strike,age);
                float glow=head.Mix*head.Heat*(1.45f+9.6f*Exp(-age*3.3f));
                if (glow<=light) continue;
                light=glow;
                span=Max(8,strike.Radius*1.62f);
                ray=head.Centre;
            }
            // The directional light and its shadow map always belong to the sun.
            Radiance=light;
            Direction=sun;
            Shader.SetGlobalVector("_ESDirect",new Vector4(sun.x,sun.y,sun.z,light));
            Shader.SetGlobalVector("_ESFlash",new Vector4(ray.x,ray.y,ray.z,span*span));
        }

        // The quad carries a volume centre and radius. The fragment shader
        // clips the view ray against both the cloud and the scene depth.
        void Head(in RisingHead head)
        {
            int i=4*count++;
            float a=head.Elapsed,r=head.Radius,f=head.Opacity;
            points[i]=new Point(head.Centre,-1,-1,a,r,7,f);
            points[i+1]=new Point(head.Centre,1,-1,a,r,7,f);
            points[i+2]=new Point(head.Centre,1,1,a,r,7,f);
            points[i+3]=new Point(head.Centre,-1,1,a,r,7,f);
        }

        public void Draw(Experiment w,bool prime)
        {
            Cast(w);
            count=0;
            float now=w.ScreenTime;
            var path=w.Entry.Path;
            var falling=w.Bursts.Falling;
            if (falling.Count>0 || w.Entry.Strikes.Count>0 || w.Entry.Blooms.Count>0 || path.Active.Count>0 ||
                path.WakeCount>0 && now-path.Wake(path.WakeCount-1).B.Time<40)
            {
                var tr=lens.transform;
                eye=tr.position;
                right=tr.right;
                up=tr.up;
                gaze=tr.forward;
                Train(w,now);
                bool finishing=w.Bursts.Fired>0 && now<w.Seconds;
                for (int j=finishing ? -1 : 0;j<falling.Count;j++)
                {
                    var orb=j<0 ? w.Bursts.Landed : falling[j];
                    if (!orb.Display(w.Basin,now,out var centre)) continue;
                    float span=1.13f+.032f*orb.Size+Min(6,Vector3.Distance(eye,centre)*.018f);
                    Flare(centre,span,.96f,orb.Id*.71f,4,Vector3.down);
                    Flare(centre+Vector3.up*span*.87f,span*1.25f,.29f,orb.Id*.71f,1,Vector3.down);
                }
                for (int i=0;i<path.Active.Count;i++)
                {
                    var f=path.Active[i];
                    if (f.Submerged) continue;
                    var p=w.Motion.Head(f);
                    float core=(float)f.Radius;
                    float intensity=FlightPath.Luminosity(f.Watts,f.Speed);
                    if (!f.Primary) intensity*=.67f;
                    float distance=Vector3.Distance(p,eye);
                    if (intensity>.005f)
                    {
                        float span=core*(6.9f+17*intensity)+distance*(.007f+.063f*intensity);
                        Flare(p,span,intensity,f.Number,1,f.Motion);
                    }
                    if (distance<2400) Flare(p,core,1-intensity,f.Number,2);
                }
                // A breakup releases a widening turbulent knot into the same
                // moving atmosphere as the wake. No dependence on ring turnover.
                for (int knot=0;knot<w.Entry.Blooms.Count;knot++)
                {
                    var e=w.Entry.Blooms[knot];
                    float age=now-e.Time;
                    if(age<0 || age>34) continue;
                    float gain=Clamp01((Log10(e.Energy)-7)*.171f);
                    float d=Vector3.Distance(e.At,eye);
                    if (age<.57f)
                        Flare(e.At,14*e.Radius+d*.126f,gain*Exp(-age*5.67f),e.Sequence,1);
                    float grow=1-Exp(-age*3.4f);
                    float size=Clamp(Sqrt(e.Radius),.5f,3.6f);
                    float width=size*(24+grow*141+Sqrt(age)*44)+d*(.001f+.0078f*grow);
                    var axis=e.Motion.normalized;
                    var side=Vector3.Cross(axis,Vector3.up).normalized;
                    var centre=e.At+age*e.Wind;
                    float opacity=gain*(1-SmoothStep(0,1,(age-6)/28));
                    for(int k=-2;k<=2;k++)
                    {
                        float offset=k*.54f;
                        float phase=e.Sequence*.137f+k*2.7f;
                        var displacement=axis*offset+side*(.22f*Sin(phase+age*.23f))+Vector3.up*(.12f*Cos(phase));
                        var p=centre+width*displacement;
                        float radius=width*(1-.41f*Abs(offset));
                        if (Vector3.Distance(p,eye)<radius*.36f) continue;
                        Flare(p,radius,opacity,phase,5,phase:age);
                    }
                }
                // Thousands of individual contact or ignition events can pass
                // through the sound queue while the primary flash is still rising.
                var strikes=w.Entry.Strikes;
                // Bound volume tracing independently of the sprite budget.
                // Other overlapping strikes retain their particle columns.
                int volumes=0;
                for(int i=strikes.Count-1;i>=0 && volumes<3 && count<Slots;i--)
                {
                    var e=strikes[i];
                    float age=now-e.Time;
                    if (age<0 || age>34 || e.At.y<e.Surface-.04f) continue;
                    var head=new RisingHead(e,age);
                    if (head.Opacity<.025f || Vector3.Dot(head.Centre-eye,gaze)<-1.4f*head.Radius) continue;
                    Head(head);
                    volumes++;
                }
                for (int i=0;i<strikes.Count;i++)
                {
                    var e=strikes[i];
                    float age=now-e.Time;
                    float size=Max(1.7f,e.Radius);
                    float t=age/(.27f+size*.019f);
                    if (t<0 || t>=1) continue;
                    if (e.Depth>.04f && e.At.y<e.Surface-.04f)
                    {
                        float strength=(1-t)*(1-t)*Exp(-t*3.46f);
                        Flare(e.At,size*(.27f+.46f*Sqrt(t)),strength,e.Sequence*.17f,6,phase:t);
                        var boil=e.At;
                        boil.y=e.Surface+.11f;
                        Flare(boil,size*.77f,strength*.52f,e.Sequence*.17f,6,phase:t);
                        continue;
                    }
                    // Keep the early hot core inside the rapidly expanding air.
                    float width=Min(size*(.42f+1.84f*Sqrt(1-Exp(-5.3f*t))),size*.14f+age*265);
                    float rise=Min(.052f+.73f*Sqrt(t),.32f*width/size);
                    float bright=Clamp01((Log10(e.Energy)-6)*.22f)*(1-SmoothStep(0,1,t));
                    bright*=1-.78f*SmoothStep(0,1,size/130);
                    Flare(e.At+Vector3.up*(rise*size),width,bright,e.Sequence*.0037f,3,phase:t);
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
