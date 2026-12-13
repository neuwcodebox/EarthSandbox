using System;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

public static class CheckCanal
{
    static SandboxGame Game=>Object.FindAnyObjectByType<SandboxGame>();

    public static string Close()
    {
        var game=Game;
        Examples.Begin(game,Example.Flood);
        var p=game.World.Basin.Outlet;
        return $"raising dam at {p:F2}";
    }

    public static string Open() => Breach(false);
    public static string Slot() => Breach(true);

    static string Breach(bool narrow)
    {
        var game=Game;
        var w=game.World;
        var b=w.Basin;
        var p=b.Outlet;
        var along=new Vector3(b.Shape.Channel(p.z+2)-b.Shape.Channel(p.z-2),0,4).normalized;
        var across=Vector3.Cross(along,Vector3.up);
        var a=p-across*2.3f;
        var end=p+across*2.3f;
        // The toes spread beyond the original brush after the fill relaxes.
        w.Actions.Submit(new Intervention(Tool.Dig,a,narrow ? 2.3f : 3.64f,narrow ? 3.8f : 3.08f) { Path=new [] {end} });
        return $"opening from {a} to {end}";
    }

    static double Discharge(Basin basin,float z)
    {
        float x=basin.Shape.Channel(z);
        double sum=0;
        for (int i=-17;i<=17;i++) sum-=basin.Water.Cells[Basin.Cell(x+i,z)].Z;
        return sum;
    }

    static SurfaceSample At(Basin b,float z) => b.Sample(new Vector3(b.Shape.Channel(z),0,z));

    public static Task<string> Run() => Observe(false);
    public static Task<string> Narrow() => Observe(true);

    static async Task<string> Observe(bool narrow)
    {
        var g=Game;
        g.Restart();
        g.Clock.Pause(true);
        var w=g.World;
        var b=w.Basin;
        var p=b.Outlet;
        var s=new StringBuilder();
        double initial=b.Water.Volume();
        double through=0, blocked=0, opened=0;
        float crest=-1e5f;
        float peakLoad=0,undisturbed=0;
        for (int n=0;n<=1800;n++)
        {
            if (n>0) g.AdvanceOne();
            var upper=At(b,p.z+6);
            var dam=At(b,p.z);
            var lower=At(b,p.z-7);
            var q=Discharge(b,p.z-5);
            if (n>300 && n<=480) through+=q/180;
            if (n>960 && n<=1200)
            {
                blocked+=q/240;
                crest=Mathf.Max(crest,upper.Level);
            }
            if (n>1380 && n<=1620) opened+=q/240;
            if (n%120==0 || n==1230 || n==1260)
                s.AppendLine($"{w.Seconds:F1}s up={upper.Level:F3} damD={dam.Depth:F3} dn={lower.Level:F3} Q={q:F3} m3/s bed={b.Height(p.x,p.z):F3} silt={lower.Silt:F6}");
            if (n==480) { undisturbed=upper.Level; Close(); }
            if (n>=1200) peakLoad=Mathf.Max(peakLoad,lower.Silt);
            if (n==1200) Breach(narrow);
            if (n%32==0) await Task.Yield();
        }
        double residual=b.Water.Volume()-initial-b.SpringVolume-b.Water.BoundaryVolume-w.Actions.WaterAdded-w.Weather.RainVolume;
        s.AppendLine($"seed {g.Options.Seed} mean Q={through:F3} -> {blocked:F3} -> {opened:F3} m3/s, peak={crest:F3}, residual={residual:F5} m3");
        var solids=w.Sediment;
        double carry=solids.Suspended(), fine=solids.FineBed();
        double real=0;
        for (int i=0;i<b.Ground.Length;i++) real+=(b.Ground[i]-b.Original[i])*.25;
        real+=w.Terrain.Excavated-w.Terrain.Imported;
        s.AppendLine($"solid m3 lift={solids.Lifted:F5} suspended={carry:F5} settled={solids.Settled:F5} exported={solids.Exported:F5} geometry={real:F5} film={fine:F5} residual={real+fine+carry+solids.Exported:F6} peakDownstream={peakLoad:P3} updates={solids.Published} slid={solids.Slid:F3}");
        s.AppendLine($"barrier={(Math.Abs(blocked)<Math.Abs(through) && opened>blocked && crest>undisturbed)}");
        return s.ToString();
    }
    // A second channel through the bank, eight metres beside the original
    // outlet. Each reach uses the same two tools and queued paths as play.
    static Vector3 Tangent(Basin b)
    {
        float z=b.Outlet.z;
        return new Vector3(b.Shape.Channel(z+2)-b.Shape.Channel(z-2),0,4).normalized;
    }

    static Vector3 Point(Basin b,float upstream,float side)
    {
        var axis=Tangent(b);
        var p=b.Outlet+axis*upstream+Vector3.Cross(Vector3.up,axis)*side;
        p.y=b.Height(p.x,p.z);
        return p;
    }

    public static string Divert(int side)
    {
        var w=Game.World;
        var b=w.Basin;
        Vector3 P(float z,int shift)=>Point(b,z,shift);
        float depth=Mathf.Clamp(P(0,side).y-b.Lake.y+1.28f,.65f,22);
        var a=P(16,0);
        var inlet=P(7,side);
        var exit=P(-7,side);
        var channel=new Intervention(Tool.Dig,a,2.65f,2.2f)
        {
            Path=new[] {P(10,side/2),inlet,P(3,side),P(0,side),P(-3,side),exit,P(-10,side/2),P(-16,0)}
        };
        var cut=new Intervention(Tool.Dig,P(.68f,side),3.93f,Mathf.Clamp(depth-.64f,.12f,22))
        {
            Path=new[] {P(-.68f,side)}
        };
        if (!w.Actions.Submit(channel) || !w.Actions.Submit(cut)) throw new Exception("Rejected diversion");
        return $"bank {P(0,side):F2} inlet {inlet:F2} exit {exit:F2} cut {cut.Strength:F3} m";
    }

    public static string Load()
    {
        var w=Game.World;
        var b=w.Basin;
        double lower=0,marine=0,far=0;
        float depth=0;
        int reaches=0;
        for (int i=0;i<b.Water.Cells.Length;i++)
        {
            var c=b.Water.Cells[i];
            if (c.Silt<=0) continue;
            var point=Basin.XZ(i);
            float offshore=b.Shape.Shore(point.x)-point.y;
            if (point.y<b.Mouth.z) lower+=c.Silt;
            if (offshore>0) marine+=c.Silt;
            if (offshore>20) far+=c.Silt;
            if (offshore>0 && c.Silt>.00001f*c.Depth) reaches++;
            if (offshore>0) depth=Mathf.Max(depth,c.Silt);
        }
        return $"{w.Tick} estuary+sea {lower:G7} m3 outside initial shore {marine:G7} m3 beyond 20m {far:G7} m3 peak {depth:G7} m, {reaches} m2 >10 ppm volume";
    }

    public static string Profile(int side)
    {
        var b=Game.World.Basin;
        var log=new StringBuilder();
        for (int u=16;u>=-16;u--)
        {
            var p=Point(b,u,Mathf.Clamp01((16-Mathf.Abs(u))/9f)*side);
            var c=b.Sample(p);
            int k=Basin.Cell(p.x,p.z);
            var w=b.Water.Cells[k];
            log.AppendLine($"{u} {p.x:F2},{p.z:F2} ground {p.y:F3} grid {b.Water.Bed[k]:F3} depth {w.Depth:F3} stage {c.Level:F3} Q {w.Z:F3}");
        }
        return log.ToString();
    }

    public static string Bank(int side,int view)
    {
        var g=Game;
        var b=g.World.Basin;
        var c=Point(b,0,side);
        c.y=b.Shape.Stage(c.z);
        var p=b.Outlet;
        if (view==0) g.Eye.SetView(p+new Vector3(0,38,-9),p,55);
        if (view==1)
        {
            var eye=c-Tangent(b)*7.6f+Vector3.up*4.6f;
            eye.y=Mathf.Max(eye.y,b.Height(eye.x,eye.z)+1.8f);
            g.Eye.SetView(eye,c,62);
        }
        if (view==2) g.Eye.SetView(c+new Vector3(-4,6,8),c+Vector3.back*2,53);
        if (view==3) g.Eye.SetView(c+new Vector3(5,2,-11),c+new Vector3(0,0,-6),55);
        if (view==4) g.Eye.SetView(b.Mouth+new Vector3(7,12,-14),b.Mouth,60);
        if (view==5) g.Eye.SetView(b.Mouth+new Vector3(-13,55,-57),b.Mouth+Vector3.back*17,54);
        return $"{g.World.Tick} at {g.Eye.Position:F2} to {c:F2}";
    }

    // Positive downstream. Walk the boundary between hydraulic columns
    // across each opening, summing each face exactly once with its sign.
    static double SlotQ(Basin b,int offset)
    {
        var left=Point(b,0,offset-2.5f);
        var right=Point(b,0,offset+2.5f);
        int x=Mathf.FloorToInt(left.x),z=Mathf.FloorToInt(left.z);
        var cells=b.Water.Cells;
        double q=0;
        for (int i=1;i<=12;i++)
        {
            var p=Vector3.Lerp(left,right,i/12f);
            int nextX=Mathf.FloorToInt(p.x),nextZ=Mathf.FloorToInt(p.z);
            if (nextX>x) q-=cells[Basin.Cell(++x,z)].Z;
            if (nextZ>z) q+=cells[Basin.Cell(x,++z)].X;
            if (nextZ<z) q-=cells[Basin.Cell(x,z--)].X;
        }
        return q;
    }

    public static async Task<string> Watershed(int seed,int mode,int ticks,int side)
    {
        var g=Game;
        var o=WorldOptions.Default;
        o.Seed=seed;
        g.Generate(o);
        g.Clock.Pause(true);
        g.SetRecording(false);
        var w=g.World;
        var b=w.Basin;
        var p=b.Outlet;
        var water=b.Water;
        var s=w.Sediment;
        double initial=water.Volume();
        var label=$"Basin{seed}_{mode}_{side}";
        var log=new StringBuilder();
        var outPath="Artifacts/"+label+".csv";
        var bank=Point(b,0,side);
        var mouth=b.Mouth;
        var upper=Point(b,7,0);
        var mid=(mouth.z+p.z)*.5f;
        log.AppendLine("tick,upperM,oldQ,sideQ,lowerQ,midQ,mouthQ,seaWater,bankBedM,branchDepthM,load,lift,settle,carry,export,lowerLoad,midLoad,mouthLoad,lowerDelta,midDelta,mouthDelta,volResidual");
        double sideFlow=0,oldFlow=0,original=0,blocked=0,peak=0;
        double high=0,head=0;
        float peakD=0,peakS=0;
        var timer=System.Diagnostics.Stopwatch.StartNew();
        string choice="uncut";
        double WaterError()=>water.Volume()+w.Thermal.HeldWater-initial-b.SpringVolume-water.BoundaryVolume-w.Actions.WaterAdded-w.Weather.RainVolume;
        float Delta(float z)=>s.LayerDepth[Basin.Cell(b.Shape.Channel(z),z)];
        try
        {
            Bank(side,0);
            for (int n=0;n<=ticks;n++)
            {
                if (n>0) g.AdvanceOne();
                double branch=SlotQ(b,side);
                double channel=SlotQ(b,0);
                if (n>300 && n<=480) original+=Discharge(b,p.z-5)/180;
                if (n>960 && n<=1200) blocked+=Discharge(b,p.z-5)/240;
                if (n>1500 && n<=Math.Min(3600,ticks))
                {
                    sideFlow+=branch;
                    oldFlow+=channel;
                }
                if (n>1200)
                {
                    peak=Math.Max(peak,branch);
                    peakD=Mathf.Max(peakD,b.Sample(bank).Depth);
                    peakS=Mathf.Max(peakS,b.Sample(bank).Silt);
                }
                if (n==480) head=b.Sample(upper).Level;
                if (n>480 && n<=1200) high=Math.Max(high,b.Sample(upper).Level);
                if (n%60==0 || (n>=1200 && n<=1380 && n%10==0))
                {
                    var h=b.Sample(bank);
                    log.AppendLine(FormattableString.Invariant($"{n},{b.Sample(upper).Level:F4},{channel:F4},{branch:F4},{Discharge(b,p.z-13):F4},{Discharge(b,mid):F4},{Discharge(b,mouth.z):F4},{water.BoundaryVolume:F3},{b.Height(bank.x,bank.z):F3},{h.Depth:F3},{h.Silt:F6},{s.Lifted:F4},{s.Settled:F4},{s.Suspended():F4},{s.Exported:F6},{At(b,p.z-13).Silt:F6},{At(b,mid).Silt:F6},{At(b,mouth.z).Silt:F6},{Delta(p.z-13):F6},{Delta(mid):F6},{Delta(mouth.z):F6},{WaterError():F6}"));
                }
                if (n==480 && mode>0) Close();
                if (n==1200 && mode==2) choice=Divert(side);
                if (n%60==0) await Task.Yield();
            }
            System.IO.File.WriteAllText(outPath,log.ToString());
            double delta=w.Terrain.Excavated-w.Terrain.Imported;
            for (int i=0;i<b.Ground.Length;i++) delta+=(b.Ground[i]-b.Original[i])*.25;
            double residual=delta+s.FineBed()+s.Suspended()+s.Exported;
            float min=1e5f,max=0;
            foreach (var c in water.Cells)
            {
                if (!float.IsFinite(c.Depth+c.X+c.Z+c.Silt) || c.Depth<0 || c.Silt<0) throw new Exception("Invalid column");
                min=Mathf.Min(min,c.Depth);
                max=Mathf.Max(max,c.Depth);
            }
            int span=Math.Max(1,Math.Min(3600,ticks)-1500);
            var summary=$"{seed} mode {mode} {w.Tick}t {choice} head {head:F3} to {high:F3} Q {original:F3} to {blocked:F3} old {oldFlow/span:F3} side {sideFlow/span:F3} peak {peak:F3} depth {peakD:F3} silt {peakS:P4} range {min:F2}..{max:F2} water err {WaterError():F5}\n";
            summary+=$"eroded {s.Lifted:F5} settled {s.Settled:F5} carried {s.Suspended():F5} exported {s.Exported:F6} slid {s.Slid:F5} delta {delta:F5} fine {s.FineBed():F5} solid err {residual:F6} updates {s.Published} awake {w.Dynamics.Awake} runtime {timer.Elapsed.TotalSeconds:F2}s";
            System.IO.File.WriteAllText("Artifacts/"+label+".txt",summary);
            return summary;
        }
        finally
        {
            g.SetRecording(true);
        }
    }
}
