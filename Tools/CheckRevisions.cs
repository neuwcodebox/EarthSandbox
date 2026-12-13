using System;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

// Deliberately span several tile boundaries, then check the published triangles
// and the editable bed on the same tick. No dependence on frame rate or culling.
public static class CheckRevisions
{
    // Gust direction, loose branches and crown contacts must remain responsive
    // when the same load is applied to a compact stand or a whole slope.
    public static async Task<string> Crowns()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var log=new StringBuilder();
        foreach (int size in new[]{14,86})
        {
            g.Generate(WorldOptions.Default);
            g.Clock.Pause(true);
            var w=g.World;
            var p=w.Forest.Focal;
            var root=p.Origin-p.Basis*Vector3.up*(p.Size.y*.5f);
            w.Actions.Submit(new Intervention(Tool.Wind,root,size,46)
                { Direction=Vector3.right,Duration=5.4f });
            int peak=0,first=0,bent=0,swept=0,sign=0,lost=0;
            float fastest=0;
            for (int t=1;t<=512;t++)
            {
                g.AdvanceOne();
                peak=Math.Max(peak,w.Dynamics.Awake);
                if (w.Dynamics.Awake>0 && first==0) first=t;
                if (t%12==0)
                    foreach (var tree in w.Dynamics.Bodies)
                    {
                        if (!tree.Mobile || tree.Kind!=PieceKind.Tree) continue;
                        fastest=Mathf.Max(fastest,tree.Body.linearVelocity.magnitude);
                    }
                if (t%64==0) await Task.Yield();
            }
            foreach (var tree in w.Dynamics.Bodies)
            {
                if (!tree.Mobile || tree.Kind!=PieceKind.Tree) continue;
                swept++;
                if (tree.Node.up.y<.7f) bent++;
                if (tree.BrokenBoughs!=0) lost++;
                if (tree.Node.up.x>0) sign++;
                if (!float.IsFinite(tree.Position.sqrMagnitude)) throw new Exception("Non-finite branch");
            }
            log.AppendLine($"wind {size}m peak {peak} first {first}, trees {swept} bent {bent} downwind {sign} shed {lost}, max {fastest:F3}m/s");
            if (first==0 || swept==0 || bent==0 || sign==0 || !float.IsFinite(fastest) || fastest>100)
                throw new Exception(log.ToString());
        }
        return log.ToString();
    }

    // A narrow mound can pass through the middle of a beam without touching
    // any of its end vertices. Force the contact from below on a single tick.
    public static string Midspan()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var log=new StringBuilder();
        foreach (int seed in new[]{1729,4283})
        {
            var opt=WorldOptions.Default;
            opt.Seed=seed;
            g.Generate(opt);
            g.Clock.Pause(true);
            var w=g.World;
            var b=w.Basin;
            var parts=new Piece[3];
            for (int i=0;i<parts.Length;i++)
            {
                var pt=new Vector3(Mathf.Round(b.Lake.x)+(i-1)*10,b.Lake.y+1.55f,Mathf.Round(b.Lake.z));
                var rotation=Quaternion.Euler(90,i*44,0);
                if (!w.Actions.Submit(new Intervention(Tool.Log,pt,4){Rotation=rotation}))
                    throw new Exception("Log placement refused");
                g.AdvanceOne();
                parts[i]=w.Actions.LastPlacement;
            }
            foreach (var part in parts)
            {
                var pt=part.Body.worldCenterOfMass;
                pt.x=Mathf.Round(pt.x*2)*.5f;
                pt.z=Mathf.Round(pt.z*2)*.5f;
                float depth=pt.y+.79f-b.Height(pt.x,pt.z);
                int cuts=Mathf.Max(1,Mathf.CeilToInt(depth/20));
                for (int j=0;j<cuts;j++)
                    if (depth<=0 || !w.Actions.Submit(new Intervention(Tool.Raise,pt,1.16f,depth/cuts)))
                        throw new Exception("Raised bed refused");
            }
            float lowest=float.MaxValue,peak=0;
            int worst=0;
            for (int t=1;t<=21;t++)
            {
                g.AdvanceOne();
                foreach (var part in parts)
                {
                    if (!part.Mobile) throw new Exception("Lost log");
                    Vector3 centre=part.Body.worldCenterOfMass;
                    float clearance=centre.y-b.Height(centre.x,centre.z);
                    if (clearance<lowest) { lowest=clearance; worst=t; }
                    peak=Mathf.Max(peak,part.Body.linearVelocity.magnitude);
                }
            }
            log.AppendLine($"{seed} midspan min {lowest:F4}m on step {worst}, max speed {peak:F3}m/s");
            if (!float.IsFinite(lowest+peak) || lowest<.22f || peak>9) throw new Exception(log.ToString());
        }
        return log.ToString();
    }

    // Recreate both fields from the entire edited heightfield and compare the
    // first outgoing wave after each change, including the last strip of land.
    public static string WaveEdit()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        var w=g.World;
        using var air=new WaveField(WaveField.Medium.Air);
        using var ground=new WaveField(WaveField.Medium.Ground);
        float pressure=0,shock=0;
        int edge=Basin.Radius;
        var sites=new[]{new Vector3(-16,0,16-edge),new Vector3(.15f,0,20-edge),
            new Vector3(7.78f,0,28-edge),new Vector3(0,0,24-edge),
            new Vector3(6-edge,0,10-edge),new Vector3(edge-8,0,12-edge),
            new Vector3(edge-4,0,edge-6),new Vector3(16-edge,0,edge-9)};
        for (int i=0;i<sites.Length;i++)
        {
            var a=sites[i];
            var p=a+Vector3.right*(a.x>0 ? -4 : 4);
            var edit=new Intervention(i%2==0 ? Tool.Raise : Tool.Dig,a,5.8f,2.81f);
            if (!w.Actions.Submit(edit)) throw new Exception("Edit refused");
            w.Waves.Air.Clear();
            w.Waves.Ground.Clear();
            w.Waves.Pulse(p,14,8,.029f);
            g.AdvanceOne();
            air.Clear();
            ground.Clear();
            air.Disturb(p,14,8);
            ground.Disturb(p,14,.029f);
            air.MediumAt(w.Basin,i,Travel.Sound(w.Weather.State.AirK));
            ground.MediumAt(w.Basin,i,0);
            air.Step();
            ground.Step();
            for (int j=0;j<air.Value.Length;j++)
                pressure=Mathf.Max(pressure,Mathf.Abs(air.Value[j]-w.Waves.Air.Value[j]));
            for (int j=0;j<ground.Value.Length;j++)
                shock=Mathf.Max(shock,Mathf.Abs(ground.Value[j]-w.Waves.Ground.Value[j]));
        }
        string result=$"{sites.Length} edits, air {pressure:G6} Pa, ground {shock:G6} m/s";
        if (pressure>.0001f || shock>.000001f || !float.IsFinite(pressure+shock))
            throw new Exception(result);
        return result;
    }

    // Keep the spot on the same material point as the beam bends before
    // release. Its construction pose is no longer its actual transform.
    public static string HotJoint()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        var w=g.World;
        Piece post=null,beam=null;
        int index=0;
        foreach (var p in w.Pieces.All)
            if (p.Kind==PieceKind.Post && index++==6) { post=p; break; }
        if (post==null) throw new Exception("Pier post missing");
        foreach (var p in w.Pieces.All)
            if (p.Kind==PieceKind.Beam && (p.Left==post.Id || p.Right==post.Id)) { beam=p; break; }
        if (beam==null) throw new Exception("Pier beam missing");
        var local=new Vector3(beam.Right==post.Id ? .35f : -.35f,.5f,0);
        var start=beam.Node.TransformPoint(local);
        w.Actions.Submit(new Intervention(Tool.Heat,start,.12f,.46f) { Target=beam.Id,Duration=1.1f });
        Examples.Begin(g,Example.Pier);
        float movement=0,error=0;
        int steps=0;
        for (int j=0;j<130;j++)
        {
            g.AdvanceOne();
            if (!beam.Attached) break;
            var point=beam.Node.TransformPoint(local);
            movement=Mathf.Max(movement,Vector3.Distance(point,start));
            error=Mathf.Max(error,Vector3.Distance(beam.HotFace,point));
            steps++;
        }
        string result=$"hot spot moved {movement:F5} m in {steps} steps, material position error {error:F6} m";
        if (movement<.01f || error>.001f) throw new Exception(result);
        return result;
    }

    public static string Fuel()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        int tested=0,loam=0,cut=0;
        foreach (int seed in new[]{1729,4283})
        {
            var options=WorldOptions.Default;
            options.Seed=seed;
            g.Generate(options);
            g.Clock.Pause(true);
            var w=g.World;
            var b=w.Basin;
            var at=b.Grove;
            w.Actions.Submit(new Intervention(Tool.Dig,at,14,1.3f));
            w.Actions.Submit(new Intervention(Tool.Raise,at+Vector3.forward*23,9,1.7f));
            g.AdvanceOne();
            for (int z=0;z<Basin.Side;z++)
            for (int x=0;x<Basin.Side;x++)
            {
                int i=x+z*Basin.Side;
                var p=w.Thermal.Position(i);
                bool around=Mathf.Abs(p.x-at.x)<25 && Mathf.Abs(p.z-at.z)<34;
                if (!around && (i%31!=0) && z!=0 && z!=Basin.Side-1 && x!=0 && x!=Basin.Side-1) continue;
                float h=b.Height(p.x,p.z);
                var layer=w.Terrain.Stratum(p.x,p.z,h);
                bool expected=layer==Layer.Loam && h>b.Shape.Stage(p.z)+.94f &&
                    b.Water.Cells[i].Depth<=.018f && !w.Settlement.Cleared(p.x,p.z);
                bool found=w.Thermal.At(p).Fuel>0;
                if (expected!=found) throw new Exception($"Fuel mismatch at {p:F4} layer {layer} expected {expected}");
                tested++;
                if (found) loam++;
                if (Mathf.Abs(h-b.Original[2*(x+z*Basin.GroundSide)])>.2f) cut++;
            }
        }
        if (cut==0 || loam==0 || loam==tested) throw new Exception("Need both bare and vegetated ground");
        return $"{tested} surfaces, {loam} vegetated, {cut} edited";
    }

    public static string Seams()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var text=new StringBuilder();
        var hits=new RaycastHit[64];
        foreach (int seed in new[]{1729,4283})
        {
            var options=WorldOptions.Default;
            options.Seed=seed;
            g.Generate(options);
            g.Clock.Pause(true);
            var w=g.World;
            float max=0;
            int samples=0;
            for (int pass=0;pass<6;pass++)
            {
                float z=(pass/2-1)*32;
                var a=new Vector3(-Basin.Radius+5,0,z-5);
                var b=new Vector3(Basin.Radius-5,0,z+5);
                w.Actions.Submit(new Intervention(pass%2==0?Tool.Dig:Tool.Raise,a,7.5f,2.93f) {Path=new[]{b}});
                g.AdvanceOne();
                for (int tile=1-Basin.Radius/32;tile<Basin.Radius/32;tile++)
                for (int edge=-1;edge<=1;edge++)
                for (int row=-1;row<=1;row++)
                {
                    float x=tile*32+edge*.071f;
                    float y=z+row*.19f;
                    float level=w.Basin.Height(x,y);
                    int n=w.Physics.Raycast(new Vector3(x,215,y),Vector3.down,hits,320);
                    float error=float.PositiveInfinity;
                    for (int j=0;j<n;j++)
                    {
                        var hit=hits[j];
                        if (w.Pieces.Find(hit.collider)!=null) continue;
                        error=Mathf.Min(error,Mathf.Abs(hit.point.y-level));
                    }
                    max=Mathf.Max(max,error);
                    samples++;
                    if (error>.002f) throw new Exception($"step {w.Tick} at {x}/{y} level={level} error={error}");
                }
            }
            text.AppendLine($"seed={seed} {samples} rays max diff {max:F6}m");
        }
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        return text.ToString();
    }

    // Scalar volume integral over the published bed. Try oblique poses, including
    // a body whose centre is outside the water and a hull straddling the shore.
    public static string Lattice() => CheckLattice(false);
    public static string Pile() => CheckLattice(true);

    static string CheckLattice(bool pile)
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        var w=g.World;
        var b=w.Basin;
        int total=0,dry=0,wet=0,partial=0;
        double errorSum=0,bias=0;
        float maxFraction=0;
        string worst="";
        if (pile)
        {
            // A cloud of independent bodies above the lake is enough to engage
            // the busy-scene path without altering any sampled water column.
            for (int j=0;j<144;j++)
                w.Dynamics.Spawn(PieceKind.Rock,b.Lake+new Vector3(j%12,62,j/12),Vector3.one*.23f,Quaternion.identity);
            g.AdvanceOne();
            if (w.Dynamics.Awake<144) throw new Exception("Missing load");
        }
        var kinds=pile ? new[]{PieceKind.Rock,PieceKind.Tree,PieceKind.Beam,PieceKind.Board,
            PieceKind.Shingle,PieceKind.Clod,PieceKind.Metal,PieceKind.Glass} :
            new[]{PieceKind.Log,PieceKind.Rock,PieceKind.Tree,PieceKind.Beam};
        foreach (var kind in kinds)
        {
            Vector3 size=pile ? kind switch
            {
                PieceKind.Tree => new Vector3(.29f,8.3f,.29f),
                PieceKind.Beam => new Vector3(3.9f,.19f,.15f),
                PieceKind.Glass or PieceKind.Board or PieceKind.Metal => new Vector3(2.3f,.068f,1.5f),
                _ => new Vector3(.91f,.69f,.83f)
            } : new Vector3(1.3f,4.2f,1.14f);
            var p=w.Dynamics.Spawn(kind,b.Lake,size,Quaternion.identity);
            for (int k=0;k<250;k++)
            {
                float x=k/25*8-32;
                var origin=(k%2==0?b.Lake:b.Pier)+new Vector3(x,(k%17-8)*.25f,(k%13-6)*1.37f);
                var rot=Quaternion.Euler(k*3.9f,34,k*17.2f);
                p.Node.SetPositionAndRotation(origin,rot);
                p.Submerged=0;
                p.InWater=false;
                var m=p.Node.localToWorldMatrix;
                var h=p.Shape.Slice;
                float span=Mathf.Max(.008f,Mathf.Abs(m.m10)*h.x+Mathf.Abs(m.m11)*h.y+Mathf.Abs(m.m12)*h.z);
                double volume=0;
                foreach (var a in p.Shape.Samples)
                {
                    var point=m.MultiplyPoint3x4(a);
                    var c=b.Sample(point);
                    // A thin film wets the rock but provides no buoyant surface.
                    if (!c.HasSurface) continue;
                    volume+=Mathf.Clamp01(.5f+(c.Level-point.y)/span);
                }
                volume/=p.Shape.Samples.Length;
                w.Dynamics.Water.Measure(p);
                float error=Mathf.Abs((float)volume-p.Submerged/p.Volume);
                if (error>maxFraction)
                {
                    maxFraction=error;
                    worst=$"{kind} {k} {origin:F3} full {volume:F4} actual {p.Submerged/p.Volume:F4}";
                }
                if (!float.IsFinite(error) || !pile && error>.0001f) throw new Exception($"{kind} {k} error={error}");
                errorSum+=error;
                bias+=p.Submerged/p.Volume-volume;
                if (volume==0) dry++;
                else if (volume>=.99999) wet++;
                else partial++;
                total++;
            }
        }
        g.Restart();
        g.Clock.Pause(true);
        string result=$"{total} poses, dry {dry} wet {wet} partial {partial}, max fraction error {maxFraction:F8}, mean {errorSum/total:F7}, bias {bias/total:F7} worst {worst}";
        if (pile && (errorSum/total>.01 || Math.Abs(bias/total)>.003 || maxFraction>.18))
            throw new Exception(result);
        return result;
    }

    // Release a patch of stones through the normal tool queue. Once it has
    // settled under water, lift one piece clear, let it fall again, and check
    // that the remaining bodies still displace water even when sleeping.
    public static async Task<string> Gravel()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var log=new StringBuilder();
        foreach (int seed in new[]{1729,4283})
        {
            var opt=WorldOptions.Default;
            opt.Seed=seed;
            g.Generate(opt);
            g.Clock.Pause(true);
            var w=g.World;
            var b=w.Basin;
            double volume=b.Water.Volume();
            var source=b.Lake;
            for (int j=-7;j<=7;j++)
            for (int i=-7;i<=7;i++)
            {
                if (i*i+j*j<4) continue;
                var at=source+new Vector3(i*.83f,3.5f+.015f*i*j,j*.83f);
                w.Actions.Submit(new Intervention(Tool.Stone,at,.18f));
            }
            w.Actions.Submit(new Intervention(Tool.Stone,source+Vector3.up*3.1f,.34f));
            g.AdvanceOne();
            var stone=w.Actions.LastPlacement;
            int peak=0,entry=0,next=0,bed=0,rest=0;
            double displaced=0,maxDiff=0;
            float lift=0;
            for (int tick=2;tick<=780;tick++)
            {
                if (tick==420)
                {
                    var pos=stone.Position;
                    pos.y=b.Sample(pos).Level+2.1f;
                    w.Actions.Submit(new Intervention(Tool.Hand,stone.Position,.3f,2)
                        { Target=stone.Id,Direction=pos,Duration=1.35f });
                }
                int prior=w.Events.Count;
                g.AdvanceOne();
                peak=Math.Max(peak,w.Dynamics.Awake);
                if (stone.Removed || !float.IsFinite(stone.Position.sqrMagnitude))
                    throw new Exception("Lost the lifted stone");
                for (int n=prior;n<w.Events.Count;n++)
                {
                    var e=w.Events[n];
                    if (e.Source!=stone.Id) continue;
                    if (e.Kind==Occurrence.Entry)
                    {
                        if (entry==0) entry=tick;
                        if (tick>502 && next==0) next=tick;
                    }
                    if (e.Kind==Occurrence.BedHit && bed==0) bed=tick;
                }
                if (tick>=420 && tick<=502)
                    lift=Mathf.Max(lift,stone.Position.y-b.Sample(stone.Position).Level);
                if (tick%15!=0) continue;
                double sum=0;
                int asleep=0;
                foreach (var p in w.Dynamics.Bodies)
                {
                    if (p.Removed || !p.Mobile || p.Submerged<=0) continue;
                    sum+=p.Submerged;
                    if (p.Body.IsSleeping()) asleep++;
                }
                maxDiff=Math.Max(maxDiff,Math.Abs(sum-w.Dynamics.Water.Displacement));
                rest=Math.Max(rest,asleep);
                displaced=Math.Max(displaced,sum);
                if (tick%60==0) await Task.Yield();
            }
            double residual=b.Water.Volume()-volume+w.Thermal.HeldWater-b.SpringVolume-
                b.Water.BoundaryVolume-w.Weather.RainVolume-w.Actions.WaterAdded;
            log.AppendLine($"{seed} gravel awake {peak} resting wet {rest} entries {entry}/{next} bed {bed} lift {lift:F2}m peak {displaced:F3}m3 occupancy error {maxDiff:F6} water {residual:F4}");
            if (peak<180 || rest==0 || entry==0 || bed<entry || bed>=420 || lift<.9f || next==0 ||
                displaced<.1 || maxDiff>.002 || Math.Abs(residual)>.35)
                throw new Exception(log.ToString());
        }
        return log.ToString();
    }

    public static string Replant()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var rows=new StringBuilder();
        foreach (int seed in new[]{1729,4283})
        {
            var settings=WorldOptions.Default;
            settings.Seed=seed;
            g.Generate(settings);
            g.Clock.Pause(true);
            var w=g.World;
            var tree=w.Forest.Focal;
            if (tree==null) throw new Exception("Missing stand");
            g.Plant(0);
            if (tree.Attached) throw new Exception("Tree still planted");
            w.Actions.Submit(new Intervention(Tool.Dig,w.Basin.Lake,1,.2f));
            g.AdvanceOne();
            g.Plant(settings.TreeCover);
            if (!tree.Attached) throw new Exception("Restored tree not rooted");
            var basePoint=tree.Position-tree.Node.up*(tree.Size.y*.5f);
            w.Actions.Submit(new Intervention(Tool.Dig,basePoint,3.5f,5));
            g.AdvanceOne();
            if (!tree.Mobile || !tree.Uprooted) throw new Exception("Restored tree missed footing change");
            rows.AppendLine($"seed={seed} tree={tree.Id} released at {w.Tick}");
        }
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        return rows.ToString();
    }

    public static string Reheat()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        var w=g.World;
        var b=w.Basin;
        float smallestRise=float.PositiveInfinity;
        int trials=0;
        for (int j=0;j<18 && trials<9;j++)
        {
            float x=Mathf.Round(b.Bluff.x)-20+3*j;
            float z=Mathf.Round(b.Bluff.z);
            var p=new Vector3(x,b.Height(x,z),z);
            if (!Basin.Contains(x,z) || b.Sample(p).Depth>.01f) continue;
            float cold=w.Thermal.At(p).Temperature;
            var warm=new Intervention(Tool.Heat,p,1) { Duration=.125f };
            if (!w.Actions.Submit(warm)) throw new Exception("First input rejected");
            for (int i=0;i<15+trials;i++) g.AdvanceOne();
            float before=w.Thermal.At(p).Temperature;
            if (before<cold+20) throw new Exception("First heating missed");
            warm.Duration=1f/60;
            w.Actions.Submit(warm);
            for (int i=0;i<4;i++) g.AdvanceOne();
            float rise=w.Thermal.At(p).Temperature-before;
            if (rise<2 || rise>4.1f) throw new Exception($"Reheating delayed or integrated twice {rise}");
            smallestRise=Mathf.Min(smallestRise,rise);
            trials++;
        }
        if (trials<5) throw new Exception("Not enough dry cells");
        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        return $"Reheated {trials} cooling sites within four ticks, least change {smallestRise:F3} K";
    }

    public static async Task<string> Mixed()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var report=new StringBuilder();
        Vector3 prior=default;
        int[] first=new int[3];
        for (int view=0;view<2;view++)
        {
            g.Generate(WorldOptions.Default);
            g.Clock.Pause(true);
            var w=g.World;
            for (int i=0;i<240;i++) { g.AdvanceOne(); if (i%45==0) await Task.Yield(); }
            foreach (var action in new[]{Example.Rockfall,Example.Pier,Example.Flood,Example.Storm})
                Examples.Begin(g,action);
            g.Eye.Visit(w,view==0?Lookout.Overview:Lookout.Below);
            var p=w.Pieces.Headstone;
            int release=0,entry=0,bed=0;
            for (int i=0;i<1200;i++)
            {
                int k=w.Events.Count;
                g.AdvanceOne();
                for (;k<w.Events.Count;k++)
                {
                    var e=w.Events[k];
                    if (e.Source!=p.Id) continue;
                    if (release==0 && e.Kind==Occurrence.Release) release=(int)e.Tick;
                    if (entry==0 && e.Kind==Occurrence.Entry) entry=(int)e.Tick;
                    if (bed==0 && e.Kind==Occurrence.BedHit) bed=(int)e.Tick;
                }
                if (i%40==0) await Task.Yield();
            }
            var end=p.Position;
            report.AppendLine($"view {view} release {release} entry {entry} bed {bed} at {end:F3}, events={w.Events.Count}, terrain={w.Terrain.Revision}");
            if (!(release>0 && entry>=release && bed>=entry))
                throw new Exception(report.ToString());
            if (view==0)
            {
                prior=end;
                first=new[]{release,entry,bed};
            }
            else if (Vector3.Distance(prior,end)>.001f || release!=first[0] || entry!=first[1] || bed!=first[2])
                throw new Exception(report.ToString());
        }
        return report.ToString();
    }
}
