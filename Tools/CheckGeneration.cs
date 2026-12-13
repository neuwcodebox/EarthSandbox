using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using Object=UnityEngine.Object;

// Check that the M preview, final grid and physical supports agree. Values are
// measured on the generated world, including the recesses cut for the outcrop.
public static class CheckGeneration
{
    static SandboxGame Game=>Object.FindAnyObjectByType<SandboxGame>();

    static WorldOptions Select(int seed,int variant)
    {
        var o=WorldOptions.Default;
        o.Seed=seed;
        if (variant==1 || variant==2)
        {
            o.Climate=variant==1 ? .05f : .97f;
            o.Season=variant==1 ? .85f : .05f;
        }
        if (variant==3 || variant==4)
        {
            o.Coast=o.Mountains=variant==3 ? 0 : 1;
            o.TreeCover=o.Settlement=variant==3 ? 0 : 1;
        }
        if (variant==5)
        {
            o.Coast=.9f;
            o.Mountains=.07f;
            o.TreeCover=.26f;
            o.Settlement=1;
            o.Climate=.71f;
            o.Season=.79f;
        }
        return o;
    }

    public static string Preview(int seed,int variant)
    {
        var g=Game;
        var o=Select(seed,variant);
        g.Generate(o);
        g.Clock.Pause(true);
        var w=g.World;
        return $"seed {seed} variant {variant} cover {w.Forest.Cover:F2} stems {w.Forest.Trees.Count}, houses {w.Settlement.Plots.Length}, air {w.Weather.State.AirK:F1} K";
    }

    static void Vector(BinaryWriter writer,Vector3 p)
    {
        writer.Write(p.x); writer.Write(p.y); writer.Write(p.z);
    }

    static string Fingerprint(Experiment w,bool trees)
    {
        using var stream=new MemoryStream();
        using var writer=new BinaryWriter(stream);
        var b=w.Basin;
        for (int i=0;i<b.Ground.Length;i++) writer.Write(b.Ground[i]);
        for (int i=0;i<b.Water.Cells.Length;i++)
        {
            writer.Write(b.Water.Bed[i]);
            writer.Write(b.Water.Cells[i].Depth);
        }
        foreach (var p in w.Pieces.All)
        {
            if (p.Removed || !trees && p.Kind==PieceKind.Tree) continue;
            writer.Write((int)p.Kind);
            writer.Write((int)p.Support);
            writer.Write(p.Variant); writer.Write(p.Left); writer.Write(p.Right);
            Vector(writer,p.Position);
            Vector(writer,p.Size);
            var q=p.Rotation;
            writer.Write(q.x); writer.Write(q.y); writer.Write(q.z); writer.Write(q.w);
        }
        stream.Position=0;
        using var sha=SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","");
    }

    public static async Task<string> Repeat()
    {
        var g=Game;
        var log=new StringBuilder();
        string previous="";
        foreach (int seed in new[]{1729,4283,6021})
        {
            string first="";
            foreach (int variant in new[]{0,1,2,0})
            {
                Preview(seed,variant);
                var w=g.World;
                string same=Fingerprint(w,true);
                if (first!="" && same!=first || same==previous) throw new Exception($"Climate/seed {seed} v{variant}");
                first=same;
                log.AppendLine($"{seed} v{variant} {same}, coast {w.Basin.Shape.Shore(-80):F3}, outlet {w.Basin.Outlet:F3}");
                if (variant==0)
                {
                    var bare=Fingerprint(w,false);
                    w.Weather.Set(new Vector2(-12,5),.94f,.91f);
                    if (Fingerprint(w,true)!=same) throw new Exception("Weather changed the world while paused");
                    g.Plant(.04f);
                    int thin=0;
                    foreach (var tree in w.Forest.Trees) if (!tree.Removed) thin++;
                    if (Fingerprint(w,false)!=bare) throw new Exception("Tree cover changed the foundation");
                    g.Plant(WorldOptions.Default.TreeCover);
                    if (Fingerprint(w,true)!=same) throw new Exception("Could not restore cover");
                    log.AppendLine($"   {thin} visible -> {w.Forest.Trees.Count} restored");
                }
                await Task.Yield();
            }
            previous=first;
        }
        File.WriteAllText("Artifacts/Regrowth.txt",log.ToString());
        return log.ToString();
    }

    // Count shore arrangements from the actual wet/dry sign at the perimeter,
    // independently of biome names and the camera chosen for each world.
    public static string Topologies()
    {
        var histogram=new int[16];
        int outlets=0,min=int.MaxValue,max=0;
        const int samples=96, width=49;
        for(int seed=0;seed<samples;seed++)
        {
            var shape=new Geography(Select(seed,0));
            if (shape.ThroughRiver) outlets++;
            int mask=0,wet=0;
            for(int z=0;z<width;z++)
            for(int x=0;x<width;x++)
            {
                var p=new Unity.Mathematics.float2(x*16-Basin.Radius,z*16-Basin.Radius);
                if (shape.Distance(p)>=0) continue;
                wet++;
                if (z==0) mask|=1;
                if (z==width-1) mask|=2;
                if (x==0) mask|=4;
                if (x==width-1) mask|=8;
            }
            min=Math.Min(min,wet);
            max=Math.Max(max,wet);
            histogram[mask]++;
        }
        int types=0;
        foreach(int n in histogram) if (n!=0) types++;
        return $"Worlds={samples} distinctEdges={types} landlocked={histogram[0]} allEdges={histogram[15]} rivers={outlets} wet={100f*min/(width*width):F1}..{100f*max/(width*width):F1}% bins="+string.Join(",",histogram);
    }

    public static async Task<string> Survey()
    {
        var g=Game;
        var log=new StringBuilder("seed,variant,plots,stems,pieces,previewMismatch,badFootings,loose,floating,buried,gapM,worstId,undercutM,initialMoves,newPieces,awake,events\n");
        foreach (int seed in new[]{1729,4283,6021,0,-1,94371})
        foreach (int variant in new[]{0,3,4,5})
        {
            Preview(seed,variant);
            var w=g.World;
            var b=w.Basin;
            var plan=Settlement.Plan(new Geography(g.Options));
            int plots=Math.Abs(plan.Length-w.Settlement.Plots.Length);
            for (int i=0;i<Math.Min(plan.Length,w.Settlement.Plots.Length);i++)
            {
                Vector3 d=w.Settlement.Plots[i]-plan[i];
                if (Mathf.Abs(d.x)+Mathf.Abs(d.z)>.001f) plots++;
            }
            float gap=0,deep=0;
            int unseated=0,gravel=0,floaters=0,worst=-1,buried=0;
            foreach (var p in w.Pieces.All)
            {
                if (p.Support==Fixing.Rooted || p.Support==Fixing.Fixed)
                {
                    var bottom=p.Position-p.Node.up*(p.Size.y*.5f);
                    if (b.Height(bottom.x,bottom.z)<bottom.y) unseated++;
                }
                if (p.Kind!=PieceKind.Shingle) continue;
                gravel++;
                float min=float.MaxValue,max=float.MinValue;
                foreach (var v in p.Shape.Hull)
                {
                    var pt=p.Node.TransformPoint(v);
                    float h=pt.y-b.Height(pt.x,pt.z);
                    min=Mathf.Min(min,h);
                    max=Mathf.Max(max,h);
                }
                if (min>gap) {gap=min;worst=p.Id;}
                if (min>.005f) floaters++;
                if (max<0) buried++;
                deep=Mathf.Max(deep,-max);
            }
            int count=w.Pieces.Count;
            for (int i=0;i<120;i++)
            {
                g.AdvanceOne();
                if (i%40==39) await Task.Yield();
            }
            int moved=0;
            for (int i=0;i<count;i++)
            {
                var p=w.Pieces[i];
                if (p.Removed || (p.Position-p.Origin).sqrMagnitude>.04f*.04f) moved++;
            }
            log.AppendLine($"{seed},{variant},{plan.Length},{w.Forest.Trees.Count},{count},{plots},{unseated},{gravel},{floaters},{buried},{gap:F5},{worst},{deep:F5},{moved},{w.Pieces.Count-count},{w.Dynamics.Awake},{w.Events.Count}");
            File.WriteAllText($"Artifacts/Initial-v{Geography.Version}.csv",log.ToString());
        }
        return log.ToString();
    }

    public static string Detail(int id)
    {
        var w=Game.World;
        var p=w.Pieces[id];
        var aim=p.Position;
        Vector3 n=w.Basin.Normal(aim.x,aim.z);
        var along=Vector3.Cross(Vector3.up,n);
        if (along.sqrMagnitude<.001f) along=Vector3.forward;
        Game.Eye.SetView(aim+(along.normalized+n*.38f)*Mathf.Max(1,p.Size.magnitude*1.7f),aim,47);
        return $"#{id} {p.Kind} {p.Position:F3} {p.Size:F3} normal {n:F3}";
    }
}
