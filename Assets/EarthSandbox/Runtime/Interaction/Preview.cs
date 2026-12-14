using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace EarthSandbox
{
    sealed class Preview : IDisposable
    {
        readonly Camera lens;
        readonly Material ink;
        readonly Mesh mesh;
        readonly List<Vector3> points = new List<Vector3>(2048);
        readonly List<Color32> shades = new List<Color32>(2048);
        readonly List<int> triangles = new List<int>(3072);
        Color tint;
        float scale;
        Vector3 eye;

        public Preview(Camera lens)
        {
            this.lens=lens;
            ink=EnvironmentView.Make("EarthGuide");
            mesh=new Mesh { name="Tool preview", indexFormat=IndexFormat.UInt32 };
            mesh.MarkDynamic();
        }

        public void Clear()
        {
            points.Clear();
            shades.Clear();
            triangles.Clear();
        }

        void Line(Vector3 a,Vector3 b,float width=1.85f,float alpha=.96f)
        {
            Vector3 side=Vector3.Cross(b-a,eye-a).normalized;
            if (side.sqrMagnitude<.1f) return;
            int n=points.Count;
            Vector3 u=side*(width*scale*Vector3.Distance(eye,a));
            Vector3 v=side*(width*scale*Vector3.Distance(eye,b));
            Color32 c=new Color(tint.r,tint.g,tint.b,alpha);
            points.Add(a-u); points.Add(a+u); points.Add(b-v); points.Add(b+v);
            for (int j=0;j<4;j++) shades.Add(c);
            triangles.Add(n); triangles.Add(n+1); triangles.Add(n+2);
            triangles.Add(n+1); triangles.Add(n+3); triangles.Add(n+2);
        }

        void Circle(Basin basin,Vector3 centre,float radius,float offset,bool conform,bool water,float alpha)
        {
            Vector3 last=default;
            const int segments=80;
            for (int j=0;j<=segments;j++)
            {
                float angle=j*(Mathf.PI*2/segments);
                var p=centre+new Vector3(Mathf.Cos(angle),0,Mathf.Sin(angle))*radius;
                if (conform) p.y=water ? basin.Sample(p).Level : basin.Height(p.x,p.z);
                p.y+=offset+.046f;
                if (j>0 && Basin.Contains(p.x,p.z) && Basin.Contains(last.x,last.z)) Line(last,p,1.77f,alpha);
                last=p;
            }
        }

        void Arrow(Vector3 a,Vector3 b)
        {
            Vector3 d=b-a;
            Line(a,b,2.45f);
            Vector3 side=Vector3.Cross(d,eye-a).normalized;
            float r=Mathf.Min(d.magnitude*.37f,scale*20*Vector3.Distance(eye,b));
            Line(b,b-d.normalized*r+side*(r*.52f),2.5f);
            Line(b,b-d.normalized*r-side*(r*.52f),2.5f);
        }

        void Solid(ShapeLibrary.Shape shape,Intervention a)
        {
            var poses=Matrix4x4.TRS(a.Point,a.Rotation,a.Size);
            int start=points.Count;
            var c=new Color(tint.r,tint.g,tint.b,.26f);
            foreach (var v in shape.Corners)
            {
                points.Add(poses.MultiplyPoint3x4(v));
                shades.Add(c);
            }
            foreach (int n in shape.Faces) triangles.Add(n+start);
        }

        // Free flight of the centre until a first obstacle or waterline.
        // This guide is never used to advance the body or resolve contacts.
        void Trajectory(Experiment world,Intervention a)
        {
            var p=a.Point;
            var v=a.Direction;
            float height=p.y;
            for (int j=0;j<72;j++)
            {
                const float dt=SimulationClock.StepSeconds;
                var next=p;
                for (int step=0;step<5;step++)
                {
                    v=(v+Physics.gravity*dt)*(1-Dynamics.Damping*dt);
                    next+=v*dt;
                }
                if (!Basin.Contains(next.x,next.z)) break;
                var distance=next-p;
                if (world.Physics.Raycast(p,distance.normalized,out var hit,distance.magnitude,
                    Physics.DefaultRaycastLayers,QueryTriggerInteraction.Ignore))
                {
                    Line(p,hit.point,1.65f);
                    break;
                }
                var water=world.Basin.Sample(next);
                if (water.HasSurface && height>=water.Level && next.y<=water.Level)
                {
                    var contact=Vector3.Lerp(p,next,Mathf.InverseLerp(p.y,next.y,water.Level));
                    Line(p,contact,1.65f);
                    Circle(world.Basin,contact,a.Radius,0,false,false,.88f);
                    break;
                }
                if (j==0) Arrow(p,next);
                else Line(p,Vector3.Lerp(p,next,.63f),1.52f,.87f);
                p=next;
            }
        }

        void Section(Piece item,Intervention a)
        {
            Plane section=Fracture.Section(item,a.Point,a.Direction);
            var m=item.Node.localToWorldMatrix;
            var shape=item.Shape;
            for (int i=0;i<shape.Faces.Length;i+=3)
            {
                Vector3 prev=shape.Corners[shape.Faces[i+2]], hit=default;
                float start=section.GetDistanceToPoint(prev);
                bool first=true;
                for (int j=0;j<3;j++)
                {
                    var p=shape.Corners[shape.Faces[i+j]];
                    float d=section.GetDistanceToPoint(p);
                    if ((d<0)!=(start<0))
                    {
                        var q=m.MultiplyPoint3x4(Vector3.Lerp(prev,p,start/(start-d)));
                        q+=.007f*(eye-q).normalized;
                        if (first) hit=q;
                        else Line(hit,q,3.05f);
                        first=false;
                    }
                    prev=p;
                    start=d;
                }
            }
        }

        public void Show(Experiment world,Intervention a,AimPoint hover,bool dragging,List<Vector3> path,Surge route=default)
        {
            eye=lens.transform.position;
            scale=Mathf.Tan(lens.fieldOfView*.5f*Mathf.Deg2Rad)/Mathf.Max(1,lens.pixelHeight);
            tint = a.Tool switch
            {
                Tool.Dig or Tool.Cut or Tool.Heat or Tool.Eruption or Tool.Entry or Tool.Blast => new Color(1,.41f,.105f),
                Tool.Cool or Tool.Rain or Tool.Pour => new Color(.16f,.79f,1),
                _ => new Color(.27f,1,.74f)
            };
            var p=hover.Point;
            float radius=a.Radius;
            if (a.Tool==Tool.Log || a.Tool==Tool.Stone)
            {
                Solid(world.Shapes.For(a.Tool==Tool.Log ? PieceKind.Log : PieceKind.Rock,a.Variant),a);
                if (a.Direction.sqrMagnitude>0)
                {
                    // The velocity can point straight away from the camera.
                    // In that case the arc looks vertical. Mark the heading
                    // again at the foot of the drop, close to the surface.
                    Circle(world.Basin,p,a.Radius,0,false,false,.78f);
                    var root=p+Vector3.up*.085f;
                    Arrow(root,root+a.Direction.normalized*Mathf.Max(a.Radius*1.45f,a.Direction.magnitude*.4f));
                    Trajectory(world,a);
                }
                else
                {
                    Circle(world.Basin,p,radius,0,false,false,.87f);
                    for (int i=0;i<10;i++)
                        Line(Vector3.Lerp(a.Point,p,i*.1f),Vector3.Lerp(a.Point,p,i*.1f+.055f),1.5f,.86f);
                }
            }
            else if (a.Tool==Tool.Dig || a.Tool==Tool.Raise)
            {
                float rise=a.Strength*(a.Tool==Tool.Dig ? -1 : 1);
                Circle(world.Basin,p,radius,0,true,false,1);
                Circle(world.Basin,p,radius*.29f,rise,true,false,.78f);
                Arrow(p,p+Vector3.up*rise);
                var last=a.Point;
                Vector3 left=default,right=default;
                for (int k=0;k<path.Count;k++)
                {
                    Vector3 q=path[k];
                    Vector3 normal=Vector3.Cross(q-last,Vector3.up).normalized*radius;
                    Line(last,q,2.15f,.81f);
                    if (k>0)
                    {
                        Line(left,q-normal,1.45f,.62f);
                        Line(right,q+normal,1.45f,.62f);
                    }
                    left=q-normal; right=q+normal; last=q;
                }
            }
            else if (a.Tool==Tool.Blast)
            {
                var b=world.Basin;
                int marks=a.Direction.sqrMagnitude>.01f ? a.Count : 1;
                Vector3 last=default;
                for (int j=0;j<marks;j++)
                {
                    var at=Bursts.Site(a,j);
                    var centre=Bursts.Position(b,at,a.Strength);
                    at.y=b.Sample(at).Level;
                    float size=Bursts.Width(a.Radius);
                    tint=centre.y<at.y-.04f ? new Color(.14f,.91f,1) : new Color(1,.47f,.12f);
                    Circle(b,at,Mathf.Abs(centre.y-at.y)>.04f ? Mathf.Min(1.7f,size*.17f) : size,0,true,true,.68f);
                    if (Mathf.Abs(centre.y-at.y)>.04f)
                    {
                        for (int n=0;n<10;n++)
                            Line(Vector3.Lerp(at,centre,.1f*n),Vector3.Lerp(at,centre,.1f*n+.058f),1.7f,.83f);
                        Circle(b,centre,size,0,false,false,.96f);
                    }
                    Arrow(centre+Vector3.up*(4+size*.32f),centre);
                    if (j>0) Line(last,centre,1.4f,.61f);
                    last=centre;
                }
            }
            else if (a.Tool==Tool.Entry)
            {
                var end=a.Point+Vector3.up*a.Radius;
                var start=end-a.Direction*Mathf.Max(7,a.Radius*6);
                Arrow(start,end);
                Circle(world.Basin,a.Point,radius,0,true,true,.96f);
            }
            else if (a.Tool==Tool.Quake)
            {
                var b=world.Basin;
                Vector3 f=a.Direction;
                Vector3 side=Vector3.Cross(f,Vector3.up);
                Vector3 Surface(Vector3 q)
                {
                    q.y=b.Sample(q).Level+.08f;
                    return q;
                }
                float cover=radius/(radius+a.Burial);
                for (int j=-10;j<10;j++)
                {
                    Vector3 x=a.Point+side*(radius*.1f*j);
                    if (Basin.Contains(x.x,x.z))
                        Line(Surface(x),Surface(x+side*(radius*.069f)),2,.97f);
                }
                for (int j=-1;j<=1;j+=2)
                {
                    int sign=a.NormalFault ? -j : j;
                    tint=sign>0 ? new Color(1,.61f,.16f) : new Color(.12f,.76f,1);
                    var at=Surface(a.Point+f*(j*radius*.24f));
                    var above=at+Vector3.up*Mathf.Max(a.Strength*cover,scale*Vector3.Distance(eye,at)*40);
                    if (sign>0) Arrow(at,above);
                    else Arrow(above,at);
                    for (int k=1;k<5;k++)
                        Line(Surface(a.Point+f*(j*radius*.1f*k)),Surface(a.Point+f*(j*radius*.1f*(k+1))),2);
                }
            }
            else if (a.Tool==Tool.Eruption)
            {
                var b=world.Basin;
                var vent=a.Point;
                vent.y=b.Height(vent.x,vent.z);
                Circle(b,vent,Thermal.VentWidth(a),.16f,true,false,1);
                Arrow(vent,vent+a.Direction);
            }
            else if (a.Tool==Tool.Tsunami)
            {
                tint=route.Active ? new Color(.32f,.95f,1) : new Color(1,.39f,.16f);
                Vector3 d=route.Active ? new Vector3(route.Direction.x,0,route.Direction.y) : a.Direction;
                Vector3 side=Vector3.Cross(d,Vector3.up);
                Vector3 start=new Vector3(route.Entry.x,0,route.Entry.y);
                float length=Mathf.Clamp(Vector3.Distance(eye,a.Point)*.19f,6,72);
                Vector3 aim=a.Point+Vector3.up*1.4f;
                if (d.sqrMagnitude>.01f) Arrow(aim,aim+d*length);
                if (route.Active)
                {
                    for (int j=-4;j<=4;j++)
                    {
                        var edge=start+side*(j*.25f*radius);
                        Line(edge-side*(.1f*radius),edge+side*(.1f*radius),2);
                        if ((j&1)==0) Arrow(edge,edge+d*length);
                    }
                    float run=Mathf.Max(0,Vector3.Dot(aim-start,d));
                    for (int j=0;j<36;j++)
                    {
                        Vector3 q=start+d*(run*j/36);
                        q.y=world.Basin.Sample(q).Level+.75f;
                        Line(q,q+d*(run*.016f),1.5f,.7f);
                    }
                }
            }
            else if (a.Tool==Tool.Slide || a.Tool==Tool.Tornado)
            {
                var b=world.Basin;
                bool slip=a.Tool==Tool.Slide;
                tint=slip ? new Color(1,.61f,.21f) : new Color(.39f,.92f,1);
                Circle(b,a.Point,radius,.18f,true,!slip,1);
                if (slip)
                {
                    // Show the local unstable slopes rather than a launch direction.
                    for (int z=-2;z<=2;z++)
                    for (int x=-2;x<=2;x++)
                    {
                        if (x*x+z*z>5) continue;
                        Vector3 start=a.Point+new Vector3(x,0,z)*(.38f*radius);
                        if (!Basin.Contains(start.x,start.z)) continue;
                        var grade=Landslide.Failure(b,start,radius,a.Strength,1-.1444f*(x*x+z*z));
                        if (grade==Vector3.zero) continue;
                        var to=start+grade.normalized*radius*.26f;
                        start.y=b.Height(start.x,start.z)+.55f;
                        to.y=b.Height(to.x,to.z)+.55f;
                        Arrow(start,to);
                    }
                }
                else
                {
                    var d=a.Direction;
                    var end=a.Point+d;
                    end.y=b.Sample(end).Level;
                    if (d.sqrMagnitude>.01f) Arrow(a.Point+Vector3.up,end+Vector3.up);
                    if (dragging) Circle(b,end,radius,.2f,true,true,.5f);
                }
            }
            else if (a.Tool==Tool.Hand || a.Tool==Tool.Cut)
            {
                var item=world.Pieces[a.Target];
                if (a.Tool==Tool.Hand)
                {
                    if (item==null || item.Removed) return;
                    var grip=item.DrawPoint(a.Point,world.Motion.Back);
                    Circle(world.Basin,grip,Mathf.Min(.3f,radius),0,false,false,1);
                    if (dragging) Arrow(grip,a.Direction);
                }
                else
                {
                    if (item!=null && !item.Removed) Section(item,a);
                    if (path.Count>0 || item==null)
                        Circle(world.Basin,p,radius,0,false,false,.76f);
                    var last=a.Point;
                    foreach (var q in path)
                    {
                        Line(last,q,2,.92f);
                        var step=Vector3.Cross(q-last,eye-last).normalized*radius;
                        Line(last-step,q-step,1.3f,.58f);
                        Line(last+step,q+step,1.3f,.58f);
                        last=q;
                    }
                }
            }
            else
            {
                Circle(world.Basin,a.Point,radius,0,hover.Part==null,hover.Water,1);
                if (a.Tool==Tool.Wind || a.Tool==Tool.Pour)
                    Arrow(a.Point+Vector3.up*.38f,a.Point+Vector3.up*.38f+a.Direction.normalized*radius);
            }
            if (triangles.Count==0) return;
            mesh.Clear(false);
            mesh.SetVertices(points);
            mesh.SetColors(shades);
            mesh.SetTriangles(triangles,0);
            var parameters=new RenderParams(ink)
            {
                camera=lens, shadowCastingMode=ShadowCastingMode.Off,
                lightProbeUsage=LightProbeUsage.Off, reflectionProbeUsage=ReflectionProbeUsage.Off,
                motionVectorMode=MotionVectorGenerationMode.ForceNoMotion
            };
            Graphics.RenderMesh(parameters,mesh,0,Matrix4x4.identity);
        }

        public void Dispose()
        {
            Object.Destroy(ink);
            Object.Destroy(mesh);
        }
    }
}
