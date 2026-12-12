using System;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

public static class CheckThermal
{
    static SandboxGame Game => Object.FindAnyObjectByType<SandboxGame>();
    static Experiment Start()
    {
        var g=Game;
        g.Restart();
        g.Clock.Pause(true);
        return g.World;
    }

    static string Board(Piece p)
    {
        return $"{p.Temperature-273.15f:F1} C moisture {p.Moisture:F3} flame {p.Heat.Flame:F2} char {p.Char:F3} fuel {p.Fuel:F3}";
    }

    static async Task<string> Prepare(bool wet)
    {
        var w=Start();
        var g=Game;
        var board=w.Pieces.PierEnd;
        if (wet) w.Actions.Submit(new Intervention(Tool.Rain,board.Position,32,1){Duration=4});
        for (int i=0;i<240;i++)
        {
            g.AdvanceOne();
            if (i%60==59) await Task.Yield();
        }
        var point=board.Position+Vector3.up*(board.Size.y*.5f);
        g.Eye.SetView(point+new Vector3(2.4f,1.41f,1.49f),point+Vector3.up*.4f,46);
        w.Actions.Submit(new Intervention(Tool.Heat,point,.44f,1){Target=board.Id,Duration=3.5f});
        return $"t={w.Seconds:F2} {Board(board)}";
    }
    public static Task<string> Wet() => Prepare(true);
    public static Task<string> Dry() => Prepare(false);

    public static async Task<string> Compare()
    {
        var g=Game;
        var sb=new StringBuilder();
        foreach (bool wet in new[]{false,true})
        {
            sb.AppendLine(await Prepare(wet));
            var w=g.World;
            var p=w.Pieces.PierEnd;
            long ignition=0;
            for (int j=1;j<=540;j++)
            {
                if (j==241) w.Actions.Submit(new Intervention(Tool.Rain,p.Position,34,1){Duration=4});
                g.AdvanceOne();
                if (p.Heat.Burning && ignition==0) ignition=w.Tick;
                if (j%60==0 || j==210)
                {
                    sb.AppendLine($"t={w.Seconds:F2} {Board(p)}");
                    await Task.Yield();
                }
                if (j==210 && p.Heat.Burning==wet) throw new Exception(sb.ToString());
                if (j==336 && (p.Heat.Burning || !wet && (p.Char==0 || p.Temperature<295)))
                    throw new Exception(sb.ToString());
            }
            sb.AppendLine($"first ignition {ignition}");
        }
        return sb.ToString();
    }

    public static string Cold()
    {
        var w=Start();
        var lake=w.Basin.Lake;
        Game.Eye.SetView(lake+new Vector3(3.4f,2.2f,-4.2f),lake,49);
        w.Actions.Submit(new Intervention(Tool.Cool,lake,3.24f,1){Duration=3.5f});
        return lake.ToString();
    }

    public static string Boil()
    {
        var w=Start();
        var lake=w.Basin.Lake;
        Game.Eye.SetView(lake+new Vector3(5.8f,3.3f,-7.2f),lake+Vector3.up*1.33f,51);
        w.Actions.Submit(new Intervention(Tool.Heat,lake,2.34f,1.4f){Duration=4.12f});
        return lake.ToString();
    }
    public static string Warm()
    {
        var w=Game.World;
        w.Actions.Submit(new Intervention(Tool.Heat,w.Basin.Lake,5.28f,.65f){Duration=3});
        return Status();
    }

    public static string Status()
    {
        var w=Game.World;
        var t=w.Thermal;
        float high=0; int above=0;
        foreach (var p in w.Dynamics.Bodies)
            if (p.Kind==PieceKind.Ice && p.Mobile)
            {
                if (p.Position.y>w.Basin.Lake.y+1) above++;
                high=Mathf.Max(high,p.Body.linearVelocity.magnitude);
            }
        return $"{w.Seconds:F2}s cells {t.Active} burns {t.Burning}/{t.LitPieces} heat {t.Heated.Count} embers {t.Embers.Count}/{t.Landed} ice {t.Floes} off {above} vmax {high:F2} {t.Frozen:F5}/{t.Melted:F5} steam {t.Evaporated:F5}/{t.Condensed:F5} lava {t.Flowing:F5}/{t.Hardened:F5} bodies {w.Dynamics.Awake}";
    }

    public static async Task<string> Phase()
    {
        var g=Game;
        var sb=new StringBuilder();
        for (int stage=0;stage<2;stage++)
        {
            if (stage==0) Cold(); else Boil();
            var w=g.World;
            var b=w.Basin;
            var t=w.Thermal;
            double initial=b.Water.Volume();
            double peak=0;
            for (int j=1;j<=780;j++)
            {
                if (j==256 && stage==0) Warm();
                g.AdvanceOne();
                if (j%30==0)
                {
                    double residual=b.Water.Volume()-initial+t.HeldWater-b.Water.BoundaryVolume-b.SpringVolume-w.Weather.RainVolume;
                    peak=Math.Max(peak,Math.Abs(residual));
                    if (j==60 || j==240 || j==360 || j==540 || j==780)
                        sb.AppendLine($"{Status()} residual {residual:F6}");
                    await Task.Yield();
                }
            }
            if (stage==0 && (t.Frozen<=0 || t.Melted<t.Frozen*.98) || stage==1 && (t.Evaporated<=0 || t.Condensed<t.Evaporated*.98) || peak>.1)
                throw new Exception(sb.ToString());
        }
        return sb.ToString();
    }

    public static string Grove()
    {
        var w=Start();
        var p=w.Forest.Focal;
        var at=p!=null ? p.Position-p.Node.up*(p.Size.y*.5f-.62f) : w.Basin.Grove;
        Game.Eye.SetView(at+new Vector3(-13,3,-5),at+Vector3.up*2.3f,54);
        w.Actions.Submit(new Intervention(Tool.Wind,at,70,7){Direction=new Vector3(1,0,.34f),Duration=24});
        w.Actions.Submit(new Intervention(Tool.Heat,at,1.66f,1.39f){Target=p?.Id??-1,Duration=3.2f});
        return $"{p?.Id} {at} at {w.Thermal.At(at).Fuel} cover / {p?.Moisture} wet";
    }

    public static string Shower()
    {
        var w=Game.World;
        w.Actions.Submit(new Intervention(Tool.Rain,Game.Eye.Lens.transform.position,88,1){Duration=6});
        return Status();
    }

    public static async Task<string> Spread()
    {
        var g=Game;
        var sb=new StringBuilder(Grove()+"\n");
        var w=g.World;
        int peak=0,peakTrees=0;
        for (int i=1;i<=1440;i++)
        {
            if (i==1021) w.Actions.Submit(new Intervention(Tool.Rain,w.Basin.Grove,88,1){Duration=6});
            g.AdvanceOne();
            var t=w.Thermal;
            peak=Math.Max(peak,t.Burning);
            peakTrees=Math.Max(peakTrees,t.LitPieces);
            if (i%45!=0) continue;
            if (i%180==0) sb.AppendLine(Status());
            await Task.Yield();
        }
        sb.AppendLine($"peak {peak} cells, {peakTrees} pieces");
        if (peak<10 || peakTrees<2 || w.Thermal.Burning+w.Thermal.LitPieces!=0)
            throw new Exception(sb.ToString());
        return sb.ToString();
    }
    public static string Volcano()
    {
        var w=Start();
        var rock=w.Pieces.Headstone;
        var point=rock.Position+Vector3.up*rock.Size.y*.5f;
        Game.Eye.SetView(point+new Vector3(11,6,8),point+Vector3.down*3,53);
        w.Actions.Submit(new Intervention(Tool.Heat,point,2.14f,3.61f){Target=rock.Id,Duration=2.5f});
        return $"mass {rock.Mass} volume {rock.Volume} position {point}";
    }

    public static string Chill()
    {
        var w=Game.World;
        var p=w.Pieces.Headstone;
        w.Actions.Submit(new Intervention(Tool.Cool,p.Origin+new Vector3(3,-3,0),18,2.63f){Duration=3});
        return Status();
    }

    public static async Task<string> Rock()
    {
        var g=Game;
        var sb=new StringBuilder(Volcano()+"\n");
        var w=g.World;
        var t=w.Thermal;
        double final=0;
        double peak=0,afterCooling=0;
        int firstStill=0;
        for (int i=1;i<=1500;i++)
        {
            if (i==344) Chill();
            g.AdvanceOne();
            peak=Math.Max(peak,t.Flowing);
            if (i==344) afterCooling=t.Flowing;
            if (i>344 && t.Flowing>afterCooling+.002) throw new Exception($"unheated remelting {t.Flowing} / {afterCooling}");
            if (i>344) afterCooling=t.Flowing;
            if (i>344 && Math.Abs(t.Flowing)<1e-5 && firstStill==0) { firstStill=i; final=t.Hardened; }
            if (firstStill!=0 && i-firstStill>=180) break;
            if (i%45==0)
            {
                if (i%90==0)
                {
                    float max=0;
                    double weighted=0;
                    foreach (int j in t.Marks)
                    {
                        var c=t.Field(j);
                        max=Mathf.Max(c.Liquid,max);
                        weighted+=c.Liquid*Thermal.Location(j).x;
                    }
                    sb.AppendLine($"{w.Seconds:F2}s molten {t.Flowing:F5} solid {t.Hardened:F5} highest {max:F3} centreX {weighted/Math.Max(.01,t.Flowing):F2}");
                }
                await Task.Yield();
            }
        }
        sb.AppendLine($"rock removed {w.Pieces.Headstone.Removed}, deposited {t.PouredRock:F6}, peak {peak:F3}, solid at tick {firstStill}");
        if (!w.Pieces.Headstone.Removed || Math.Abs(w.Pieces.Headstone.Volume-t.PouredRock)>.001 || peak<=0 || final<=0 || Math.Abs(t.Flowing)>.01 || Math.Abs(final-t.Hardened)>.01)
            throw new Exception(sb.ToString());
        return sb.ToString();
    }
}
