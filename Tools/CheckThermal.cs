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
    // Broad sustained heating must not turn returning rain into a one-cell jet.
    public static async Task<string> HotLake()
    {
        var g=Game;
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        var w=g.World;
        var water=w.Basin.Water;
        var p=w.Basin.Lake;
        int centre=Basin.Cell(p.x,p.z);
        var t=w.Thermal;
        double initial=water.Volume();
        var log=new StringBuilder();
        for(int n=0;n<3;n++)
            if(!w.Actions.Submit(new Intervention(Tool.Heat,p,29,4){Duration=4})) throw new Exception("Heat");
        float bump=0,peak=0,packet=0,surge=0;
        var last=new float[81*81];
        for(int tick=1;tick<=1800;tick++)
        {
            g.AdvanceOne();
            foreach(var parcel in t.Mist) packet=Mathf.Max(packet,parcel.Volume);
            for(int z=-40,k=0;z<=40;z++)
            for(int x=-40;x<=40;x++,k++)
            {
                int i=centre+x+z*Basin.Side;
                float h=water.Surface(i);
                if(tick>1) surge=Mathf.Max(surge,h-last[k]);
                last[k]=h;
                if(water.Cells[i].Depth<2) continue;
                peak=Mathf.Max(peak,h-p.y);
                float around=.25f*(water.Surface(i+1)+water.Surface(i-1)+water.Surface(i+Basin.Side)+water.Surface(i-Basin.Side));
                bump=Mathf.Max(bump,h-around);
            }
            if(tick%60==0)
            {
                double residual=water.Volume()+t.HeldWater-initial-w.Basin.SpringVolume-water.BoundaryVolume-w.Weather.RainVolume;
                log.AppendLine($"time={tick/60} vapour={t.Evaporated:F2}/{t.Condensed:F2} packets={t.Mist.Count} max={packet:F3} jump={surge:F3} crest={peak:F3} bump={bump:F3} err={residual:F4}");
                if (surge>.15f || bump>.15f || Math.Abs(residual)>.15) throw new Exception(log.ToString());
                bump=peak=packet=surge=0;
            }
            if(tick%30==0) await Task.Yield();
        }
        if (t.Evaporated<100 || t.HeldWater>.01) throw new Exception(log.ToString());
        return log.ToString();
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
    public static string Volcano() => HeatRock(2.5f);
    public static string LongHeat() => HeatRock(4.8f);

    static string HeatRock(float duration)
    {
        var w=Start();
        var rock=w.Pieces.Headstone;
        var point=rock.Position+Vector3.up*rock.Size.y*.5f;
        Game.Eye.SetView(point+new Vector3(11,6,8),point+Vector3.down*3,53);
        w.Actions.Submit(new Intervention(Tool.Heat,point,2.14f,3.61f){Target=rock.Id,Duration=duration});
        return $"mass {rock.Mass} volume {rock.Volume} position {point}";
    }

    public static string Chill()
    {
        var w=Game.World;
        var p=w.Pieces.Headstone;
        w.Actions.Submit(new Intervention(Tool.Cool,p.Origin+new Vector3(3,-3,0),18,2.63f){Duration=3});
        return Status();
    }

    public static Task<string> Rock() => CheckMelt(false);
    public static Task<string> FullMelt() => CheckMelt(true);

    static async Task<string> CheckMelt(bool through)
    {
        var g=Game;
        var sb=new StringBuilder((through ? LongHeat() : Volcano())+"\n");
        var w=g.World;
        var t=w.Thermal;
        double final=0;
        int cooling=through ? 414 : 344;
        double left=0;
        double peak=0,afterCooling=0,partial=0;
        bool quenched=false;
        int firstStill=0;
        for (int i=1;i<=1500;i++)
        {
            if (i==cooling) Chill();
            g.AdvanceOne();
            peak=Math.Max(peak,t.Flowing);
            var rock=w.Pieces.Headstone;
            left=rock.Removed ? 0 : rock.Volume;
            if (t.PouredRock>0 && !rock.Removed)
            {
                if (rock.Temperature>=HeatTransfer.Fusion(rock.Kind)) partial++;
                if (Math.Abs(t.PouredRock+rock.Volume-rock.OriginalVolume)>.002)
                    throw new Exception($"partial volume drift at {w.Tick}");
            }
            // Material hotter than fusion may still melt its own surface while
            // cooling. Once the entire bed falls below fusion, no new liquid can appear.
            if (i>=cooling && !quenched)
            {
                quenched=true;
                foreach (int id in t.Marks)
                    if (t.Field(id).Heat.Temperature>=HeatTransfer.Fusion(PieceKind.Rock)) { quenched=false; break; }
                afterCooling=t.Flowing;
            }
            if (quenched && t.Flowing>afterCooling+.002)
                throw new Exception($"unheated remelting {t.Flowing} / {afterCooling}");
            if (quenched) afterCooling=t.Flowing;
            if (Math.Abs(t.FusedBed+t.PouredRock-t.Flowing-t.Hardened)>.002)
                throw new Exception($"melt volume drift at {i}");
            if (i>cooling && Math.Abs(t.Flowing)<1e-5 && firstStill==0) { firstStill=i; final=t.Hardened; }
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
        sb.AppendLine($"rock removed {w.Pieces.Headstone.Removed}, partly molten {partial} ticks, residual {left:F5}, deposited {t.PouredRock:F6}, peak {peak:F3}, solid at tick {firstStill}");
        if (!quenched || partial==0 || w.Pieces.Headstone.Removed!=through || Math.Abs(w.Pieces.Headstone.OriginalVolume-t.PouredRock-left)>.002 || peak<=0 || final<=0 || Math.Abs(t.Flowing)>.01 || Math.Abs(final-t.Hardened)>.01)
            throw new Exception(sb.ToString());
        return sb.ToString();
    }
}
