using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;
using EarthSandbox;
using Object=UnityEngine.Object;

// Survey a cross-shore profile at the first unmodified beach. All motion after
// changing the background wind uses the regular experiment, with no rain source.
public static class CheckCoast
{
    static Vector3 Beach(Basin b,int x)
    {
        float z=-Basin.Radius+1;
        while (z<b.Mouth.z+45 && b.Height(x,z)<0) z+=.125f;
        if (z<=-Basin.Radius+1 || z>=b.Mouth.z+45) throw new Exception("No beach at "+x);
        return new Vector3(x,0,z);
    }

    static SandboxGame Start(int seed,int wind)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.ReturnToLive();
        g.ReturnToOriginal();
        var options=WorldOptions.Default;
        options.Seed=seed;
        g.Generate(options);
        g.Clock.Pause(true);
        if (wind==1) g.World.Weather.Set(new Vector2(-12,5),.39f,0);
        if (wind==2) g.World.Weather.Set(new Vector2(12,-5),.39f,0);
        if (wind==3) g.World.Weather.Set(Vector2.zero,.39f,0);
        return g;
    }

    public static string View(int seed,int wind,int x,int angle)
    {
        var g=Start(seed,wind);
        var b=g.World.Basin;
        var p=Beach(b,x);
        Vector3 eye,aim;
        float field=50;
        if (angle==0)
        {
            eye=p+new Vector3(4.8f,2.9f,-6.7f);
            aim=p+new Vector3(-4,.31f,-.26f);
        }
        else if (angle==1)
        {
            eye=p+new Vector3(2,2.7f,3.3f);
            aim=p+new Vector3(-8,.4f,-8);
        }
        else if (angle==2)
        {
            eye=p+new Vector3(-2,20,6.2f);
            aim=p+new Vector3(-3,0,-10);
        }
        else if (angle==3)
        {
            eye=new Vector3(x,32,-161);
            aim=new Vector3(x-31,0,-229);
            field=68;
        }
        else if (angle==4)
        {
            eye=new Vector3(x,2.74f,-189);
            aim=new Vector3(x+4,.24f,-201);
        }
        else
        {
            eye=p+new Vector3(3,-.63f,-8);
            aim=p+new Vector3(-2,-.42f,-1.99f);
        }
        eye.y=Mathf.Max(eye.y,b.Height(eye.x,eye.z)+.48f);
        g.Eye.SetView(eye,aim,field);
        return $"beach={p:F2} eye={eye:F2} aim={aim:F2}";
    }

    public static async Task<string> Survey(int seed,int wind,int x,string file)
    {
        var g=Start(seed,wind);
        var w=g.World;
        var b=w.Basin;
        var sea=b.Water;
        var p=Beach(b,x);
        var log=new StringBuilder();
        log.AppendLine("tick,offshore,shoal,wash,current,wetEdge,foam,massResidual");
        var t1=Basin.Cell(x,-184);
        var t2=Basin.Cell(x,p.z-9);
        float low=100,high=-100,lowest=100,highest=-100,bankMin=100,bankMax=-100;
        float speed=0,froth=0;
        double error=0,initial=sea.Volume();
        int significant=-1;
        for (int i=1;i<=2400;i++)
        {
            g.AdvanceOne();
            if (i%60==0)
            {
                double input=sea.BoundaryVolume+b.SpringVolume+w.Weather.RainVolume;
                error=Math.Max(error,Math.Abs(sea.Volume()+w.Thermal.HeldWater-input-initial));
                await Task.Yield();
            }
            if (i%3!=0) continue;
            float edge=-12,foam=0;
            var near=b.Sample(p+Vector3.back*1.6f);
            for (int z=-12;z<=12;z++)
            {
                var k=Basin.Cell(x,p.z+z);
                if (sea.Cells[k].Depth>=.028f) edge=z;
                foam=Mathf.Max(foam,w.Aeration.Foam[k]);
            }
            float off=sea.Surface(t1),shelf=sea.Surface(t2);
            if (!float.IsFinite(off+shelf+near.Depth+near.Current.magnitude+foam)) throw new Exception("Nonfinite surface");
            if (significant<0 && Mathf.Abs(shelf)>.075f) significant=i;
            if (i>1200)
            {
                bankMin=Mathf.Min(bankMin,edge);
                bankMax=Mathf.Max(bankMax,edge);
                low=Mathf.Min(low,off);
                high=Mathf.Max(high,off);
                lowest=Mathf.Min(lowest,shelf);
                highest=Mathf.Max(highest,shelf);
                speed=Mathf.Max(speed,near.Current.magnitude);
                froth=Mathf.Max(froth,foam);
            }
            log.AppendLine(FormattableString.Invariant($"{i},{off:F5},{shelf:F5},{near.Depth:F5},{near.Current.magnitude:F4},{edge:F2},{foam:F4},{error:F5}"));
        }
        var summary=FormattableString.Invariant($"seed={seed} wind={wind} shore={p:F3} first={significant} offshore={low:F3}..{high:F3} shelf={lowest:F3}..{highest:F3} run={bankMin:F2}..{bankMax:F2} speed={speed:F3} foam={froth:F3} error={error:F4} boundary={sea.BoundaryVolume:F3} history={g.History.First}..{g.History.Last} bytes={g.History.Bytes}");
        File.WriteAllText(Path.Combine("Artifacts",Path.GetFileName(file)+".csv"),log.ToString());
        File.AppendAllText(Path.Combine("Artifacts","Coast.txt"),file+" "+summary+Environment.NewLine);
        return summary;
    }
}
