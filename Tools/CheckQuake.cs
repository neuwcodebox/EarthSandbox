using EarthSandbox;
using UnityEngine;
using System;
using System.Text;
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
