using System;
using System.IO;
using System.Text;
using System.Security.Cryptography;
using UnityEngine;
using Unity.Mathematics;
using Unity.Collections;
using EarthSandbox;
using Watch=System.Diagnostics.Stopwatch;

// Run as a standalone editor check. Hash every column at selected steps so
// an optimisation cannot hide a different trajectory behind a good budget.
public static class CheckFlux
{
    const float Dt=SimulationClock.StepSeconds;
    static string Hash(WaterGrid grid)
    {
        using var hash=SHA256.Create();
        byte[] fingerprint=hash.ComputeHash(grid.Cells.Reinterpret<byte>(16).ToArray());
        return BitConverter.ToString(fingerprint).Replace("-","");
    }

    public static string Run()
    {
        var report=new StringBuilder();
        foreach (int seed in new[]{1729,4283,6021})
        {
            var options=WorldOptions.Default;
            options.Seed=seed;
            using var b=new Basin(options);
            using var air=new Weather(b);
            bool wet=seed==4283,closed=seed==6021;
            var grid=b.Water;
            grid.SeaBoundary=!closed;
            double first=grid.Volume();
            for (int i=0;i<grid.Cells.Length;i+=41)
            {
                var col=grid.Cells[i];
                if (col.Depth<.1f) continue;
                col.Silt=.018f*col.Depth;
                col.Z=col.Depth*.44f;
                grid.Cells[i]=col;
            }
            double load=0;
            for (int i=0;i<grid.Cells.Length;i++) load+=grid.Cells[i].Silt;
            var mic=new Watch();
            var wind=new Vector2(-9,14);
            air.Set(wind,1,wet ? 1 : 0);
            var k=Basin.Cell(b.Outlet.x,b.Outlet.z);
            for (int t=1;t<=453;t++)
            {
                if (wet) air.Step(t,Dt);
                if (t==37 || t==278)
                    for (int i=-5;i<=5;i++)
                        grid.Bed[k+i]+=t==37 ? 1.83f : -2.91f;
                if (t==101 && !closed)
                {
                    var c=grid.Cells[k];
                    c.Depth+=7;
                    grid.Cells[k]=c;
                    first+=7;
                }
                var sea=Swell.Offshore(wind,b.Shape.Phase,t*Dt);
                if (t>53) mic.Start();
                if (closed) grid.Step(Dt);
                else b.Flow(Dt,sea);
                if (t>53) mic.Stop();
                if (t==1 || t==82 || t==201 || t==453)
                    report.AppendLine($"{seed} tick {t} SHA256 {Hash(grid)}, depth {grid.MaxDepth:F6}, net {grid.BoundaryVolume:F6}, silt {grid.BoundarySediment:E7}");
            }
            double residual=grid.Volume()-first-grid.BoundaryVolume-air.RainVolume-b.SpringVolume;
            double mass=-load-grid.BoundarySediment;
            for (int j=0;j<grid.Cells.Length;j++)
            {
                var v=grid.Cells[j];
                if (!float.IsFinite(v.Depth+v.X+v.Z+v.Silt) || v.Depth<0 || v.Silt<0)
                    throw new Exception("Invalid water cell "+j);
                mass+=v.Silt;
            }
            report.AppendLine($"{seed} {mic.Elapsed.TotalMilliseconds/400:F3} ms/step, residual {residual:F6} m3, sediment {mass:E6} m3");
            if (Math.Abs(residual)/first>.0001 || Math.Abs(mass)/load>.0001) throw new Exception(report.ToString());
        }
        File.WriteAllText("Artifacts/Flux.txt",report.ToString());
        return report.ToString();
    }
}
