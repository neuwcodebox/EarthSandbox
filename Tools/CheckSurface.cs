using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

// Record the depth field before any tessellation or camera effects.
public static class CheckSurface
{
    // Compare old and new diagonals in metres. Evaluate the reconstruction
    // analytically from a saved wave, independent of camera and pixel coverage.
    static string Crests(WaterGrid w,int cx,int cz,float lake)
    {
        int stride=w.Width;
        float At(int k,bool mid)
        {
            if (!mid) return w.Surface(k);
            return .25f*(w.Surface(k)+w.Surface(k+1)+w.Surface(k+stride)+w.Surface(k+stride+1));
        }

        float Fit(int i,bool mid)
        {
            int from=-1,to=mid ? 2 : 1;
            float Weight(int offset) => mid ? (offset<0 || offset>1 ? 1 : 23)/48f :
                (offset==0 ? 4 : 1)/6f;
            float near=0;
            for (int z=from;z<=to;z++)
            for (int x=from;x<=to;x++)
                near+=Weight(x)*Weight(z)*w.Surface(i+z*stride+x);
            float h=At(i,mid);
            h+=Mathf.Clamp(near-h,-.62f,.62f);
            float d=h-.25f*(At(i+2,mid)+At(i-2,mid)+At(i+2*stride,mid)+At(i-2*stride,mid));
            return h+Mathf.Clamp(.236f*d,-.28f,.34f)*Mathf.SmoothStep(0,1,Mathf.InverseLerp(.038f,.27f,Mathf.Abs(d)));
        }

        float former=0,current=0,corrected=0;
        int count=0;
        for (int z=cz-31;z<=cz+31;z++)
        for (int x=cx-31;x<=cx+31;x++)
        {
            int i=Basin.Cell(x,z);
            float peak=.5f*(w.Surface(i)+w.Surface(i+stride+1));
            if (peak<lake+1) continue;
            float notch=peak-.5f*(w.Surface(i+stride)+w.Surface(i+1));
            bool wet=true;
            for (int a=-2;a<=3;a++)
            for (int b=-2;b<=3;b++)
                wet&=w.Cells[i+a+b*stride].Depth>1.1f;
            if (!wet) continue;
            corrected=Mathf.Max(corrected,Fit(i,false)-lake,Fit(i+stride+1,false)-lake);
            if (notch<=.21f) continue;
            former+=notch;
            current+=Mathf.Abs(.5f*(Fit(i,false)+Fit(i+stride+1,false))-Fit(i,true));
            count++;
        }
        return count==0 ? "" : $" diagonal={count} meanGap={former/count:F3}->{current/count:F3} crest={corrected:F3}";
    }

    public static string Pour(int seed)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.ReturnToLive();
        g.ReturnToOriginal();
        var options=WorldOptions.Default;
        options.Seed=seed;
        g.Generate(options);
        g.Clock.Pause(true);
        var w=g.World;
        var p=Source(w.Basin);
        g.Eye.SetView(p+new Vector3(-4.8f,3.92f,-8.61f),p+new Vector3(0,-.53f,-1.2f),48);
        if (!w.Actions.Submit(new Intervention(Tool.Pour,p,1.73f,4.4f) { Duration=1.4f }))
            throw new Exception("Runoff rejected");
        return p.ToString("F3");
    }

    static Vector3 Source(Basin b)
    {
        const float x=84;
        float z=-183;
        while (z<48 && b.Height(x,z)<b.Shape.Stage(z)+2.35f) z+=1;
        return new Vector3(x,b.Height(x,z),z);
    }

    public static async Task<string> Drain(int seed)
    {
        var log=new StringBuilder(Pour(seed)+"\n");
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        var b=w.Basin;
        var p=Source(b);
        int i=Basin.Cell(p.x,p.z);
        double initial=b.Water.Volume();
        foreach (int tick in new[]{0,12,80,100,161,220,366,540,840,1260,1728,2260})
        {
            while (w.Tick<tick)
            {
                g.AdvanceOne();
                if (w.Tick%60==0) await Task.Yield();
            }
            var error=b.Water.Volume()-initial+w.Thermal.HeldWater-w.Actions.WaterAdded-w.Weather.RainVolume-
                b.SpringVolume-b.Water.BoundaryVolume;
            int n=0;
            for (int a=-8;a<=8;a++)
            for (int c=-8;c<=8;c++)
            {
                int j=i+a+Basin.Side*c;
                if (b.Water.Cells[j].Depth<.012f && b.BankWetness[j]>0) n++;
            }
            log.AppendLine($"{tick} depth={b.Water.Cells[i].Depth:F4} damp={b.BankWetness[i]} saturated dry cells={n} add={w.Actions.WaterAdded:F3} residual={error:F6}m3");
        }
        return log.ToString();
    }

    public static async Task<string> Overwash(int seed)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var opts=WorldOptions.Default;
        opts.Seed=seed;
        g.Generate(opts);
        g.Clock.Pause(true);
        Examples.Begin(g,Example.Rockfall);
        var w=g.World;
        var b=w.Basin;
        var block=w.Pieces.Headstone;
        var report=new StringBuilder();
        double mismatch=0;
        for (int k=1;k<=630;k++)
        {
            g.AdvanceOne();
            if (k%45==0) await Task.Yield();
            double total=0;
            foreach (var part in w.Dynamics.Bodies)
                if (part.Mobile && !part.Removed) total+=part.Submerged;
            mismatch=Math.Max(mismatch,Math.Abs(total-w.Dynamics.Water.Displacement));
            if (k<144 || k%12!=0) continue;
            var at=block.Position;
            float max=0,occ=0;
            for (int j=-5;j<=5;j++)
            for (int h=-5;h<=5;h++)
            {
                int i=Basin.Cell(at.x+h,at.z+j);
                if (b.Water.Cells[i].Depth<.029f) continue;
                max=Mathf.Max(max,b.Water.Surface(i)-b.Lake.y);
                var p=Basin.XZ(i);
                occ=Mathf.Max(occ,b.Water.Bed[i]-b.Height(p.x,p.y));
            }
            var sample=b.Sample(at);
            float top=block.Collider.bounds.max.y-b.Lake.y;
            report.AppendLine($"{k} centre={at-b.Lake:F2} top={top:F2} water={sample.Level-b.Lake.y:F2} peak={max:F2} solid={occ:F2} sub={100*block.Submerged/block.Volume:F0}%");
        }
        report.AppendLine($"displaced max error={mismatch:F7}m3");
        return report.ToString();
    }

    public static async Task<string> Wave(int seed)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.ReturnToLive();
        g.ReturnToOriginal();
        var opts=WorldOptions.Default;
        opts.Seed=seed;
        g.Generate(opts);
        g.Clock.Pause(true);
        Examples.Begin(g,Example.Entry);
        var w=g.World;
        var b=w.Basin;
        var wave=b.Water;
        var report=new StringBuilder();
        foreach (int step in new[]{614,620,626,635,652,670,681,689,713,756,824,942})
        {
            while (w.Tick<step)
            {
                g.AdvanceOne();
                if (w.Tick%54==0) await Task.Yield();
            }
            int cx=Mathf.RoundToInt(b.Lake.x);
            int cz=Mathf.RoundToInt(b.Lake.z);
            var data=new StringBuilder("x,z,depth,h,u,v,silt,froth\n");
            float peak=0,pit=0,velocity=0,curvature=0;
            int jumps=0;
            for (int z=cz-34;z<=cz+34;z++)
            for (int x=cx-34;x<=cx+34;x++)
            {
                int i=Basin.Cell(x,z);
                var c=wave.Cells[i];
                float h=wave.Surface(i)-b.Lake.y;
                float f=1/Mathf.Max(c.Depth,.1f);
                float u=c.X*f,v=c.Z*f;
                if (c.Depth>1)
                {
                    peak=Mathf.Max(peak,h);
                    pit=Mathf.Min(pit,h);
                    velocity=Mathf.Max(velocity,Mathf.Sqrt(u*u+v*v));
                    float d=wave.Surface(i)-.25f*(wave.Surface(i-1)+wave.Surface(i+1)+wave.Surface(i+Basin.Side)+wave.Surface(i-Basin.Side));
                    curvature=Mathf.Max(curvature,Mathf.Abs(d));
                    if (Mathf.Abs(d)>.5f) jumps++;
                }
                data.AppendLine(FormattableString.Invariant($"{x},{z},{c.Depth:F5},{h:F5},{u:F5},{v:F5},{c.Silt:F6},{w.Aeration.Foam[i]:F5}"));
            }
            File.WriteAllText($"Artifacts/Surface{seed}-{step}.csv",data.ToString());
            report.AppendLine($"{step} h={pit:F3}..{peak:F3}m v={velocity:F2}m/s maxCurve={curvature:F3}m jumps={jumps} volume={wave.Volume():F4}{Crests(wave,cx,cz,b.Lake.y)}");
        }
        return report.ToString();
    }
}
