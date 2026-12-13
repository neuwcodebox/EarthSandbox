using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

// Hold the world and lens still. Use the normal queue to raise soil, then
// introduce a crosswind after the cloud has left the ground.
public static class CheckWeather
{
    static SandboxGame Game=>Object.FindAnyObjectByType<SandboxGame>();

    static Vector3 Beach(Basin b)
    {
        float x=b.Shape.Options.Seed==1729 ? 81 : -87;
        float z=-Basin.Radius+1;
        while (z<b.Mouth.z+70 && b.Height(x,z)<.99f) z+=.25f;
        return new Vector3(x,b.Height(x,z),z);
    }

    public static string Setup(int seed,int view)
    {
        var g=Game;
        g.ReturnToLive();
        g.ReturnToOriginal();
        var options=WorldOptions.Default;
        options.Seed=seed;
        g.Generate(options);
        g.Clock.Pause(true);
        var w=g.World;
        var b=w.Basin;
        var p=Beach(b);
        if (view==0 || view==1)
        {
            g.Eye.SetView(p+new Vector3(0,1.88f,-13),p+Vector3.up*.82f,41);
            if (view==1)
            {
                w.Actions.Submit(new Intervention(Tool.Rain,p,46,1) { Duration=5 });
                for (int i=0;i<330;i++) g.AdvanceOne();
            }
            w.Actions.Submit(new Intervention(Tool.Dig,p,3.8f,1.57f));
        }
        else
        {
            p=b.Lake;
            if (view==2) g.Eye.SetView(p+new Vector3(11,69,-188),p+Vector3.up*35,55);
            if (view==3) g.Eye.SetView(p+new Vector3(-12,2.7f,-9),p+new Vector3(9,1.34f,11),56);
            if (view==4) g.Eye.SetView(p+new Vector3(16,233,-52),p,55);
            if (view==5) g.Eye.SetView(p+new Vector3(47,5,-48),p+new Vector3(-6,16,2),56);
            if (view==6) g.Eye.Visit(w,Lookout.Pier);
            if (view==7) g.Eye.SetView(p+new Vector3(61,151,-377),p+Vector3.up*103,55);
            w.Actions.Submit(new Intervention(Tool.Rain,p,view==7 ? 134 : 47,1) { Duration=7 });
        }
        return $"site={p} eye={g.Eye.Position} wet={w.Weather.At(p).z:F3} tick={w.Tick}";
    }

    public static string Wind(int direction,int site)
    {
        var w=Game.World;
        var at=site==0 ? Beach(w.Basin) : w.Basin.Lake;
        w.Actions.Submit(new Intervention(Tool.Wind,at,65,24)
            { Direction=Vector3.right*direction,Duration=5 });
        return $"wind {direction} from {w.Tick} wet={w.Weather.At(at).z:F3}";
    }
}
