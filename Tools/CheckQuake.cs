using EarthSandbox;
using UnityEngine;
using System;
using System.Text;
using System.IO;
using System.Threading.Tasks;
using Object=UnityEngine.Object;

public static class CheckQuake
{
    static SandboxGame Reset(int seed)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var opt=WorldOptions.Default;
        opt.Seed=seed;
        g.Generate(opt);
        g.Clock.Pause(true);
        return g;
    }

    static Intervention Input(Experiment w,bool lake,float metres)
    {
        var b=w.Basin;
        var centre=lake ? b.Lake : w.Settlement.Plots[0];
        centre.y=b.Height(centre.x,centre.z);
        return new Intervention(Tool.Quake,centre,16,metres) { Direction=Vector3.right,Duration=.61f };
    }

    static string Set(bool lake,float metres)
    {
        var g=Reset(1729);
        var w=g.World;
        var a=Input(w,lake,metres);
        if (lake) g.Eye.SetView(w.Basin.Lake+new Vector3(-5,10,-26),w.Basin.Lake,50);
        else g.Eye.Visit(w,Lookout.Village);
        w.Actions.Submit(a);
        return $"fault at {a.Point:F3} {metres} eye {g.Eye.Position:F3}";
    }

    public static string Town() => Set(false,1.34f);
    public static string Submerged() => Set(true,1.34f);
    public static string Gentle() => Set(false,.24f);

    // Compare measured waveforms at fixed surface instruments. Build the
    // reflecting ridges, cut them back down and excite the same rupture with
    // normal inputs. No edits to propagation coefficients or station records.
    public static string Corridor(int seed,int mode)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var o=WorldOptions.Default;
        o.Seed=seed;
        o.Mountains=.17f;
        o.TreeCover=o.Settlement=0;
        g.Generate(o);
        g.Clock.Pause(true);
        var w=g.World;
        var b=w.Basin;
        float best=float.MaxValue;
        Vector3 origin=default;
        for (int z=-60;z<=102;z+=6)
        for (int x=-111;x<=36;x+=6)
        {
            float loss=0;
            for (int row=-9;row<=9;row+=3)
            for (int dx=-42;dx<=93;dx+=3)
            {
                float h=b.Height(x+dx,z+row);
                float slope=Mathf.Abs(h-b.Height(x+dx-2,z+row));
                loss+=slope*slope+Mathf.Max(0,slope-.6f)*40;
                if (h<2.4f || b.Sample(new Vector3(x+dx,h,z+row)).Depth>.01f) loss+=15;
            }
            if (loss<best) { best=loss;origin=new Vector3(x,b.Height(x,z),z); }
        }

        if (mode>=1 && mode<=3) Wall(Tool.Raise,66);
        if (mode==3) Wall(Tool.Raise,-33);
        if (mode==4 || mode==5)
        {
            var a=origin+Vector3.left*9;
            var end=origin+Vector3.right*96;
            Place(new Intervention(mode==4 ? Tool.Dig : Tool.Raise,a,11,2.97f){Path=new[]{a,end}});
        }
        foreach (int offset in new[]{24,48,84})
            w.Gauges.Place(w,origin+Vector3.right*offset,Vector3.right);
        g.Eye.SetView(origin+new Vector3(39,61,-54),origin+new Vector3(32,0,1),63);
        return $"corridor {origin:F3} cost={best:F2} mode={mode}";

        void Wall(Tool tool,int x)
        {
            Vector3 a=origin+new Vector3(x,0,-38);
            Place(new Intervention(tool,a,3.2f,5.72f){Path=new[]{a,a+76*Vector3.forward}});
        }

        void Place(Intervention a)
        {
            if (!w.Actions.Submit(a)) throw new Exception("Refused "+a.Tool);
        }
    }

    public static string RemoveWall()
    {
        var w=Object.FindAnyObjectByType<SandboxGame>().World;
        var a=w.Gauges[0].Anchor+new Vector3(42,0,-38);
        var dig=new Intervention(Tool.Dig,a,3.2f,5.72f){Path=new[]{a,a+76*Vector3.forward}};
        float top=w.Basin.Height(a.x,a.z+38);
        if (!w.Actions.Submit(dig)) throw new Exception("Refused removal");
        return $"remove wall at {w.Tick} crest {top:F3}";
    }

    public static string Pulse()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        Vector3 origin=w.Gauges[0].Anchor-Vector3.right*24;
        origin.y=w.Basin.Height(origin.x,origin.z);
        var q=new Intervention(Tool.Quake,origin,7,.22f){Duration=.58f,Direction=Vector3.forward};
        if (!w.Actions.Submit(q)) throw new Exception("Refused quake");
        return $"source {origin:F3} at {w.Tick}";
    }

    public static async Task<string> Walls(int seed)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var summary=new StringBuilder();
        var csv=new StringBuilder("mode,tick,offset,air,ground,bed,depth\n");
        for (int mode=0;mode<6;mode++)
        {
            string setup=Corridor(seed,mode);
            var w=g.World;
            for (int i=0;i<90;i++)
            {
                if (mode==2 && i==30) RemoveWall();
                g.AdvanceOne();
                if (i%30==0) await Task.Yield();
            }
            Pulse();
            Vector3 x=w.Gauges[0].Anchor+Vector3.right*42;
            float face=w.Basin.Height(x.x,x.z);
            float steep=Mathf.Abs(face-w.Basin.Height(x.x-2,x.z));
            float direct=0,echo=0,beyond=0;
            int front=0,reflected=0;
            float far=0;
            int farStep=0;
            for (int i=1;i<=72;i++)
            {
                g.AdvanceOne();
                for (int j=0;j<3;j++)
                {
                    var station=w.Gauges[j];
                    if (!station.Read(w.Tick,out var r) || !float.IsFinite(r.Air+r.Ground))
                        throw new Exception($"station {j} at {i}");
                    csv.AppendLine(FormattableString.Invariant($"{mode},{i},{(j==0?24:j==1?48:84)},{r.Air:F7},{r.Ground:F7},{r.Bed:F4},{r.Depth:F4}"));
                    float p=Mathf.Abs(r.Air);
                    if (j==0 && i<=10 && p>direct) { direct=p;front=i; }
                    if (j==0 && i>=15 && i<=24 && p>echo) { echo=p;reflected=i; }
                    if (j==2 && i<=25 && p>beyond) beyond=p;
                    if (j==2 && i<=24 && Mathf.Abs(r.Ground)>far)
                    {
                        far=Mathf.Abs(r.Ground); farStep=i;
                    }
                }
                if (i%36==0) await Task.Yield();
            }
            summary.AppendLine($"{setup}, barrier {face:F2} step {steep:F2}, direct {direct:F2}@{front} return {echo:F2}@{reflected} behind {beyond:F2} ground {far:F4}@{farStep}");
        }
        File.WriteAllText(Path.Combine("Artifacts",$"Walls{seed}.csv"),csv.ToString());
        File.WriteAllText(Path.Combine("Artifacts",$"Walls{seed}.txt"),summary.ToString());
        return summary.ToString();
    }

    public static async Task<string> Compare()
    {
        var sb=new StringBuilder();
        foreach (int seed in new[]{1729,4283})
        for (int pass=0;pass<4;pass++)
        {
            bool lake=pass<2;
            float strength=pass==0?0:pass==2?.24f:1.34f;
            var g=Reset(seed);
            var w=g.World;
            var b=w.Basin;
            var a=Input(w,lake,strength);
            var origin=a.Point;
            var near=origin+Vector3.right*22;
            var far=origin+Vector3.right*74;
            if (far.x>174) { near.x-=44;far.x-=148; }
            var test=origin+Vector3.right*3;
            float h=b.Height(test.x,test.z);
            float high=0,low=0,peak=0;
            float level=b.Sample(near).Level;
            float airA=0,airB=0,soilA=0,soilB=0;
            int ag=0,bg=0,aa=0,ba=0,water=0;
            int n=w.Pieces.Count;
            double vol=b.Water.Volume();
            int top=0;
            if (strength!=0) w.Actions.Submit(a);
            for (int k=1;k<=270;k++)
            {
                g.AdvanceOne();
                top=Mathf.Max(top,w.Dynamics.Awake);
                float change=b.Height(test.x,test.z)-h;
                high=Mathf.Max(change,high);
                low=Mathf.Min(change,low);
                float At(Vector3 p,WaveField f) => Mathf.Abs(f.Sample(p.x,p.z));
                float p0=At(near,w.Waves.Air),p1=At(far,w.Waves.Air);
                float g0=At(near,w.Waves.Ground),g1=At(far,w.Waves.Ground);
                if (p0>airA) { aa=k;airA=p0; }
                if (p1>airB) { ba=k;airB=p1; }
                if (g0>soilA) { ag=k;soilA=g0; }
                if (g1>soilB) { bg=k;soilB=g1; }
                if (lake)
                {
                    float diff=Mathf.Abs(b.Sample(near).Level-level);
                    if (diff>peak) { peak=diff;water=k; }
                }
                if (k%30==0) await Task.Yield();
            }
            int released=0,damaged=0,broken=0,sunk=0;
            for (int i=0;i<n;i++)
            {
                var p=w.Pieces[i];
                if (p.Mobile) released++;
                if (p.Damage>.05f) damaged++;
                if (p.Removed && p.Kind==PieceKind.Glass) broken++;
                if (p.Mobile && p.Position.y<b.Height(p.Position.x,p.Position.z)-.4f) sunk++;
                if (!float.IsFinite(p.Position.sqrMagnitude)) throw new Exception("Invalid position");
            }
            double res=b.Water.Volume()-vol-b.SpringVolume-b.Water.BoundaryVolume-w.Weather.RainVolume;
            sb.AppendLine($"{seed} {(lake?"lake":"town")} {strength}m bed {low:F3}..{high:F3} air {airA:F2}@{aa} {airB:F2}@{ba} ground {soilA:F4}@{ag} {soilB:F4}@{bg} level {peak:F4}@{water} peak awake {top}, free {released}, damage {damaged}, glass {broken}, sunk {sunk}, residual {res:F4}");
            if (strength>0 && (high<.62f*strength || !float.IsFinite(airA+airB+soilA+soilB))) throw new Exception(sb.ToString());
            if (lake && strength>0 && (bg<=ag || ba<=aa || peak<.05f || water<=aa)) throw new Exception(sb.ToString());
            if (!lake && (sunk!=0 || (strength>1 ? broken<1 : broken>0))) throw new Exception(sb.ToString());
            if (Math.Abs(res)>.2 || strength==0 && (peak>.025f || released>0)) throw new Exception(sb.ToString());
        }
        return sb.ToString();
    }
}
