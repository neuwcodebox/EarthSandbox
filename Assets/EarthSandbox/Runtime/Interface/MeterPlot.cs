using UnityEngine;
using UnityEngine.UI;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    // Draw in the same canvas as the labels. Time is sampled at 60 Hz rather
    // than at presentation frequency. The section uses the actual clipped layers.
    [RequireComponent(typeof(CanvasRenderer))]
    internal sealed class MeterPlot : MaskableGraphic
    {
        public static readonly Color[] Traces={Skin.Sea,Skin.Sun,new Color32(177,173,255,255)};
        static readonly Color32[] Layers={
            new Color32(222,180,117,255),new Color32(130,92,53,255),new Color32(163,143,121,255),
            new Color32(105,98,93,255),new Color32(60,69,81,255),new Color32(188,132,70,255)
        };
        const int Intervals=128;
        struct Column
        {
            public float Bed, Surface;
            public Earthworks.Section Rock;
            public bool Valid;
        }
        Column[] profile;
        int channel=-1,range;
        long end;
        float scale;
        Instruments meters;
        VertexHelper output;
        Vector2 origin;
        public float Floor { get; private set; }
        public float Ceiling { get; private set; }

        public static MeterPlot Add(Transform panel,int x,int y,int w,int h)
        {
            var r=Skin.Box(panel,"Plot",x,y,w,h);
            var plot=r.gameObject.AddComponent<MeterPlot>();
            plot.raycastTarget=false;
            return plot;
        }

        float Value(in Reading p,in Reading initial) =>
            channel==0 ? p.Air : channel==1 ? p.GroundSpeed : Station.WaterChange(p,initial);

        public void Graph(Experiment w,int field,int ticks,out float latest,out float peak,out long time)
        {
            channel=field;
            range=ticks;
            end=w.Tick;
            meters=w.Gauges;
            var source=meters[meters.Selected];
            latest=Value(source.Latest,source.Initial);
            time=-1;
            scale=field==0 ? 1 : .005f;
            peak=0;
            for (int i=0;i<Instruments.Slots;i++)
            {
                var s=meters[i];
                if (s==null) continue;
                long start=System.Math.Max(s.First,end-ticks);
                for (long k=start;k<=end;k++)
                {
                    if (!s.Read(k,out var p)) continue;
                    float v=Value(p,s.Initial);
                    scale=Max(scale,Abs(v));
                    if (i!=meters.Selected || Abs(v)<=Abs(peak)) continue;
                    peak=v;
                    time=k;
                }
            }
            SetVerticesDirty();
        }

        public void Section(Experiment w,Station at,float span)
        {
            channel=-1;
            profile??=new Column[Intervals+1];
            float min=float.MaxValue,max=float.MinValue;
            for (int i=0;i<=Intervals;i++)
            {
                ref Column item=ref profile[i];
                Vector3 p=at.Anchor+at.Right*(span*(i/(float)Intervals-.5f));
                item.Valid=Basin.Contains(p.x,p.z);
                if (!item.Valid) continue;
                var water=w.Basin.Sample(p);
                item.Bed=w.Basin.Height(p.x,p.z);
                item.Surface=water.Depth>.005f ? water.Level : item.Bed;
                item.Rock=w.Terrain.Profile(p.x,p.z);
                min=Min(min,item.Bed);
                max=Max(max,item.Surface);
            }
            Ceiling=Ceil(max+1.25f);
            Floor=Min(Ceiling-10,Mathf.Floor(min-3.75f));
            SetVerticesDirty();
        }

        void Face(Vector2 a,Vector2 b,Vector2 c,Vector2 d,Color32 colour)
        {
            int n=output.currentVertCount;
            output.AddVert(a+origin,colour,Vector2.zero);
            output.AddVert(b+origin,colour,Vector2.zero);
            output.AddVert(c+origin,colour,Vector2.zero);
            output.AddVert(d+origin,colour,Vector2.zero);
            output.AddTriangle(n,n+1,n+2);
            output.AddTriangle(n+2,n+3,n);
        }

        void Line(Vector2 a,Vector2 b,float width,Color colour)
        {
            var delta=(b-a).normalized;
            Vector2 normal=new Vector2(-delta.y,delta.x)*(width*.5f);
            a-=delta*.46f;
            b+=delta*.46f;
            Face(a+normal,b+normal,b-normal,a-normal,colour);
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            var bounds=rectTransform.rect;
            float width=bounds.width,h=bounds.height;
            output=vh;
            origin=bounds.min;
            if (channel<0)
            {
                if (profile!=null) CrossSection(width,h);
                return;
            }
            for (int k=1;k<6;k++)
            {
                float x=width*k/6;
                Line(new Vector2(x,0),new Vector2(x,h),1,new Color(.58f,.75f,.82f,.13f));
            }
            Line(new Vector2(0,h*.5f),new Vector2(width,h*.5f),1,Skin.Edge);
            // The active trace is never obscured by another station.
            for (int j=1;j<=Instruments.Slots;j++)
            {
                int index=(j+meters.Selected)%Instruments.Slots;
                var s=meters[index];
                if (s==null) continue;
                bool selected=index==meters.Selected;
                Color tint=Traces[index];
                if (!selected) tint.a=.68f;
                long start=System.Math.Max(s.First,end-range);
                Vector2 last=default;
                for (long k=start;k<=end;k++)
                {
                    if (!s.Read(k,out var p)) continue;
                    float v=Value(p,s.Initial);
                    float x=(k-end+range)/(float)range;
                    var loc=new Vector2(width*x,h*(.5f+.425f*v/scale));
                    if (k>start) Line(last,loc,selected?2.35f:1.5f,tint);
                    last=loc;
                }
                if (start<=end) Line(last-Vector2.right*2,last+Vector2.right*.3f,selected?5:3,tint);
            }
        }

        void CrossSection(float width,float height)
        {
            float Y(float elevation) => Clamp01((elevation-Floor)/(Ceiling-Floor))*height;
            for (int k=1;k<=Intervals;k++)
            {
                var a=profile[k-1];
                var b=profile[k];
                if (!a.Valid || !b.Valid) continue;
                float x0=(k-1)*width/Intervals,x1=k*width/Intervals;
                float left=0,right=0;
                void Band(float level0,float level1,Color colour)
                {
                    float next=Max(left,Y(level0)),end=Max(right,Y(level1));
                    if (next>left || end>right)
                        Face(new Vector2(x0,left),new Vector2(x0,next),new Vector2(x1,end),new Vector2(x1,right),colour);
                    left=next;
                    right=end;
                }
                Band(Min(a.Bed,a.Rock.Rock),Min(b.Bed,b.Rock.Rock),Layers[(int)Layer.Bedrock]);
                Band(Min(a.Bed,a.Rock.Weathered),Min(b.Bed,b.Rock.Weathered),Layers[(int)Layer.Fractured]);
                Band(Min(a.Bed,a.Rock.Top),Min(b.Bed,b.Rock.Top),Layers[(int)a.Rock.Soil]);
                Band(a.Bed,b.Bed,Layers[(int)Layer.Deposit]);
                Band(a.Surface,b.Surface,new Color32(33,111,137,255));
                Line(new Vector2(x0,Y(a.Bed)),new Vector2(x1,Y(b.Bed)),1.55f,new Color32(224,197,152,255));
                if (a.Surface>a.Bed || b.Surface>b.Bed)
                    Line(new Vector2(x0,Y(a.Surface)),new Vector2(x1,Y(b.Surface)),1.88f,Skin.Sea);
            }
            for (int i=1;i<5;i++)
                Line(new Vector2(0,i*height/5),new Vector2(width,i*height/5),1,new Color(1,1,1,.11f));
            for (int i=1;i<16;i+=2)
                Line(new Vector2(width*.5f,i*height/16),new Vector2(width*.5f,(i+1)*height/16),1.5f,Skin.Paper);
        }
    }
}
