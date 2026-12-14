using UnityEngine;

namespace EarthSandbox
{
    internal enum Mark
    {
        Inspect, Hand, Stone, Log, Dig, Raise, Cut, Pour, Wind, Rain, Heat, Cool, Quake, Entry, Blast, Tsunami, Slide, Tornado, Eruption,
        World, Compass, Weather, Lab, Down, Pause, Play, Step, Prev, Next, Reset, Close, Back,
        Help, Settings, Eye, Dot, Pin, Wave, Camera, Shuffle, Check, More
    }

    /// <summary>Resolution-independent interface marks on a common 24-unit grid.</summary>
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class Glyph : UnityEngine.UI.MaskableGraphic
    {
        Mark mark;
        public Mark Mark
        {
            get => mark;
            set { if (mark!=value) { mark=value; SetVerticesDirty(); } }
        }

        UnityEngine.UI.VertexHelper output;
        float unit;
        Vector2 origin;

        Vector2 Point(float x,float y) => origin+new Vector2(x,-y)*unit;
        void Vertex(Vector2 p) => output.AddVert(p,color,Vector2.zero);

        void Triangle(Vector2 a,Vector2 b,Vector2 c)
        {
            int i=output.currentVertCount;
            Vertex(a); Vertex(b); Vertex(c);
            output.AddTriangle(i,i+1,i+2);
        }

        void Stroke(Vector2 a,Vector2 b,float thickness)
        {
            Vector2 side=Vector2.Perpendicular(b-a).normalized*(thickness*unit*.5f);
            int i=output.currentVertCount;
            Vertex(a+side); Vertex(b+side); Vertex(b-side); Vertex(a-side);
            output.AddTriangle(i,i+1,i+2);
            output.AddTriangle(i,i+2,i+3);
        }

        void Dot(Vector2 p,float r)
        {
            int start=output.currentVertCount;
            Vertex(p);
            for (int i=0;i<=12;i++)
            {
                float t=i*(Mathf.PI/6);
                Vertex(p+new Vector2(Mathf.Cos(t),Mathf.Sin(t))*(r*unit));
                if (i>0) output.AddTriangle(start,start+i,start+i+1);
            }
        }

        void Path(params float[] xy) => Lines(1.73f,xy);

        void Lines(float thickness,params float[] xy)
        {
            Vector2 last=default;
            for (int j=0;j<xy.Length;j+=2)
            {
                Vector2 p=Point(xy[j],xy[j+1]);
                if (j>0) Stroke(last,p,thickness);
                Dot(p,.5f*thickness);
                last=p;
            }
        }

        void Oval(float x,float y,float rx,float ry,float thickness=1.69f,float from=0,float to=360)
        {
            int steps=Mathf.CeilToInt((to-from)/12);
            Vector2 last=default;
            for (int k=0;k<=steps;k++)
            {
                float a=Mathf.Lerp(from,to,(float)k/steps)*Mathf.Deg2Rad;
                Vector2 p=Point(x+rx*Mathf.Cos(a),y+ry*Mathf.Sin(a));
                if (k>0) Stroke(last,p,thickness);
                last=p;
            }
        }

        protected override void OnPopulateMesh(UnityEngine.UI.VertexHelper vh)
        {
            vh.Clear();
            output=vh;
            var box=GetPixelAdjustedRect();
            unit=Mathf.Min(box.width,box.height)/24;
            origin=box.center+new Vector2(-12,12)*unit;
            switch (mark)
            {
                case Mark.Inspect:
                    Oval(10,10,6.8f,6.8f); Path(15,15,21,21); Path(7.5f,10,12.5f,10);Path(10,7.5f,10,12.5f); break;
                case Mark.Hand:
                    Path(7,12,7,5,8.4f,4,10,5,10,11); Path(10,6,10,3,11.6f,2,13,3,13,11);
                    Path(13,5,14.5f,4,16,5,16,12);Path(16,8,17.5f,7,19,8,19,15,18,19,15,22,10,22,7,19,2,12,3,10,5,11,7,14); break;
                case Mark.Stone:
                    Path(2,15,6,7,14,3,20,8,22,16,16,21,7,20,2,15);
                    Lines(1.4f,6,7,11,11,20,8); Lines(1.4f,11,11,9,17,7,20); break;
                case Mark.Log:
                    Oval(7,16,4.6f,5); Oval(7,16,1.6f,2,1.36f);
                    Path(4,12,14,3,17,3,20,5,21,9,20,12,10,20); Lines(1.3f,11,11,16,7); break;
                case Mark.Dig:
                    Path(4,12,11,19,7,22,2,22,2,15,4,12);Path(7.5f,15.5f,17,6);
                    Path(14,4,17,2,22,7,19,10,14,4); break;
                case Mark.Raise:
                    Path(2,20,7,13,10,15,14,10,22,20,2,20);Path(8,3,8,10);Path(4.5f,6.5f,11.5f,6.5f);break;
                case Mark.Cut:
                    Oval(6,6,3.4f,3.4f);Oval(6,18,3.4f,3.4f);
                    Path(8,8,21,20);Path(8,16,21,4);break;
                case Mark.Pour:
                    Path(12,2,6.4f,10.5f,5,14,5.5f,17,8,20,12,21,16,20,18.5f,17,19,14,17.5f,10.5f,12,2);
                    Path(8.2f,14,9,16.7f,11,17.6f);break;
                case Mark.Wind:
                    Path(3,8,13,8);Oval(13,5,3,3,1.7f,162,452);
                    Path(2,12,19,12);Oval(19,9,2.8f,3,1.7f,236,451);
                    Path(4,16,14,16);Oval(14,19,2.8f,3,1.7f,-90,165);break;
                case Mark.Rain:
                case Mark.Weather:
                    Path(6,15,4,15,2,13,2,10,4,8,6,8,7,5,10,3,14,3,17,5,18,8,20,8,22,10,22,13,20,15,17,15);
                    if (mark==Mark.Rain) { Path(10,13,7,20); Path(14,13,10,22);Path(17,17,15,21); }
                    else { Path(5,15,18,15);Path(5,19,15,19); }
                    break;
                case Mark.Heat:
                    Path(6,8,7,12,11,8,12,2,16,6,17,12,19,9,21,15,19,19,16,21,11,22,6,20,4,16,4,13,6,8);
                    Path(10,21,9,17,12,13,15,17,14,21);break;
                case Mark.Cool:
                    for (int i=0;i<6;i++)
                    {
                        float a=i*Mathf.PI/3;
                        var d=new Vector2(Mathf.Sin(a),Mathf.Cos(a));
                        Vector2 p=box.center+d*unit*6.6f;
                        Stroke(box.center,box.center+d*unit*10,1.65f);
                        Stroke(p,p+(Vector2.Perpendicular(d)-d)*unit*2.41f,1.45f);
                        Stroke(p,p-(Vector2.Perpendicular(d)+d)*unit*2.41f,1.45f);
                    }
                    break;
                case Mark.Tsunami:
                    Path(2,17,6,15,10,8,14,5,18,5,22,9,17,8,15,11,16,14,21,16);
                    Path(2,21,7,19,12,21,17,19,22,21);
                    break;
                case Mark.Slide:
                    Path(2,4,7,4,12,13,21,20,2,20);
                    Path(13,4,18,6,16,10,12,8,13,4);
                    Path(21,11,22,15,19,14,21,11);
                    break;
                case Mark.Eruption:
                    Path(2,21,7,16,9,11,15,11,18,17,22,21,2,21);
                    Path(9,8,6,5,3,6);
                    Path(12,7,12,2);
                    Path(15,8,18,4,21,4);
                    break;
                case Mark.Tornado:
                    Path(2,5,12,3,22,5,12,8,5,8);
                    Path(6,11,18,10,14,14,8,15);
                    Path(14,17,10,19,9,22);
                    break;
                case Mark.Quake:
                    Path(2,12,6,12,9,4,12,21,15,8,17,12,22,12);break;
                case Mark.Blast:
                    Path(12,2,14,8,21,5,17,12,22,16,15,16,13,22,10,17,3,20,7,13,2,9,9,9,12,2);
                    Dot(Point(12,13),1.7f);
                    break;
                case Mark.Entry:
                    Oval(8,16,5.5f,5.5f); Path(4,12,14,2); Path(11.5f,20,22,9); Path(13,11,21,3);
                    Dot(Point(6.6f,15),1.2f); Dot(Point(9,18),.9f); break;
                case Mark.World:
                    Oval(12,12,10,10,1.5f); Lines(1.58f,3,15,9,7,15,15); Lines(1.58f,13,12,16,9,21,15);
                    Lines(1.36f,5,17,9,16,15,17,19,16); Dot(Point(14,6),1.23f);break;
                case Mark.Compass:
                    Oval(12,12,9.7f,9.7f);Path(6.8f,17.2f,10,10,17.2f,6.8f,14,14,6.8f,17.2f);
                    Triangle(Point(10,10),Point(17,7),Point(14,14));break;
                case Mark.Lab:
                    Path(8,3,16,3); Path(10,3,10,9,3,19,4,21,20,21,21,19,14,9,14,3);Path(7,14,17,14);
                    Dot(Point(12,17.5f),1.15f);break;
                case Mark.Down: Path(5,9,12,16,19,9);break;
                case Mark.Pause: Lines(3.5f,8,5,8,19);Lines(3.5f,16,5,16,19);break;
                case Mark.Play: Triangle(Point(6,3),Point(21,12),Point(6,21));break;
                case Mark.Step: Triangle(Point(4,4),Point(16,12),Point(4,20));Lines(2.8f,20,5,20,19);break;
                case Mark.Prev: Path(12,6,6,12,12,18);Path(19,6,13,12,19,18);break;
                case Mark.Next: Path(5,6,11,12,5,18);Path(12,6,18,12,12,18);break;
                case Mark.Reset:
                    Oval(12.5f,12,8.8f,8.8f,1.99f,-151,157);Path(3,2,3,8,9,8);break;
                case Mark.Close: Lines(2,5,5,19,19);Lines(2,19,5,5,19);break;
                case Mark.Back: Path(14,5,7,12,14,19);break;
                case Mark.Help:
                    Oval(12,12,9.7f,9.7f);Path(9,9,10,7,13,6.5f,15,8,15,10,12,13,12,14);Dot(Point(12,17.5f),1.1f);break;
                case Mark.Settings:
                    Path(3,7,7,7);Path(11,7,21,7);Oval(9,7,2.4f,2.4f);
                    Path(3,17,13,17); Path(17,17,21,17);Oval(15,17,2.4f,2.4f);break;
                case Mark.Eye:
                    Path(2,12,6,7,12,5,18,7,22,12,18,17,12,19,6,17,2,12);Oval(12,12,3,3);break;
                case Mark.Dot: Dot(Point(12,12),6);break;
                case Mark.Pin:
                    Oval(12,9,6.5f,6.5f,1.8f,35,326);Path(6.6f,12.7f,12,21,17.4f,12.7f); Oval(12,9,2,2);break;
                case Mark.Wave:
                    for (int y=7;y<=17;y+=5) Path(2,y,6,y-2,10,y,14,y-2,18,y,22,y-2);
                    break;
                case Mark.Camera:
                    Path(3,7,7,7,9,4,15,4,17,7,21,7,21,20,3,20,3,7);Oval(12,13,4,4);break;
                case Mark.Shuffle:
                    Path(3,6,7,6,17,18,21,18);Path(3,18,7,18,17,6,21,6);
                    Path(18,3,21,6,18,9);Path(18,15,21,18,18,21);break;
                case Mark.Check: Lines(2.3f,4,12,10,18,21,6);break;
                case Mark.More:
                    for (int i=5;i<=19;i+=7) Dot(Point(i,12),1.85f);
                    break;
            }
            output=null;
        }
    }
}
