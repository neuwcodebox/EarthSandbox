using System;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

public static class CheckWave
{
    public static async Task<string> Run()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Restart();
        g.Clock.Pause(true);
        var w=g.World;
        var part=w.Pieces.Headstone;
        var q=part.Origin-Vector3.up*part.Size.y*.5f;
        var b=w.Basin;
        w.Actions.Submit(new Intervention(Tool.Dig,q+Vector3.right*1.38f,3.13f,3.8f));
        double initial=b.Water.Volume();
        float maxJump=0, crest=0, pulse=0, maxVolume=0;
        int jPeak=0,cPeak=0;
        float peakPoint=0;
        for (int j=1;j<=540;j++)
        {
            g.AdvanceOne();
            maxVolume=Mathf.Max(maxVolume,(float)w.Dynamics.Water.Displacement);
            if (j%16==0) await Task.Yield();
            if (j<120) continue;
            for (int z=-11;z<11;++z)
            for (int x=4;x<36;++x)
            {
                int i=Basin.Cell(q.x+x,q.z+z);
                if (b.Water.Cells[i].Depth<.08f || b.Water.Cells[i+1].Depth<.08f) continue;
                float jump=Mathf.Abs(b.Water.Surface(i)-b.Water.Surface(i+1));
                if (jump>maxJump) { maxJump=jump; jPeak=j; }
                float u=b.Water.Surface(i)-b.Lake.y;
                if (u>crest) { crest=u; cPeak=j; }
                if (x==33 && z==2 && u>pulse) { pulse=u; peakPoint=j/60f; }
            }
        }
        double residual=b.Water.Volume()-initial-b.SpringVolume-b.Water.BoundaryVolume;
        return $"crest={crest:F3}m @{cPeak} jump={maxJump:F3}m @{jPeak} pulse={pulse:F3}m @{peakPoint:F3}s maxSolid={maxVolume:F4}m3 residual={residual:F5}m3 centre={part.Position:F2}";
    }
}
