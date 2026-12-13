using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

// Run after an ordinary intervention. State is frozen except for the requested simulation steps.
// The same HDRP render request as standalone tests avoids dependence on the docked Game view size.
public static class Film
{
    public static async Task<string> Run(string name,string ticks,int width)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            throw new ArgumentException("Use a file stem");
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        g.Clock.Pause(true);
        g.Hud.SetVisible(false);
        int height=width*9/16;
        var lens=g.Eye.Lens;
        var target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
        target.Create();
        var request=new RenderPipeline.StandardRequest { destination=target };
        var copy=new Texture2D(width,height,TextureFormat.RGB24,false);
        var log=new StringBuilder();
        bool enabled=lens.enabled;
        try
        {
            lens.enabled=false;
            lens.aspect=(float)width/height;
            foreach (var time in ticks.Split(','))
            {
                int targetTick=int.Parse(time);
                if (targetTick<w.Tick) throw new ArgumentException("Use ascending ticks");
                while (w.Tick<targetTick)
                {
                    g.AdvanceOne();
                    if (w.Tick%45==0 && w.Tick<targetTick) await Task.Yield();
                }
                int frame=Time.frameCount;
                do { await Task.Yield(); } while (Time.frameCount<=frame);
                if (g.World!=w) throw new Exception("World changed");
                RenderPipeline.SubmitRenderRequest(lens,request);
                var previous=RenderTexture.active;
                try
                {
                    RenderTexture.active=target;
                    copy.ReadPixels(new Rect(0,0,width,height),0,0,false);
                    File.WriteAllBytes("Artifacts/"+name+time+".png",copy.EncodeToPNG());
                }
                finally { RenderTexture.active=previous; }
                log.AppendLine($"{w.Tick} t={w.Seconds:F3} bodies={w.Dynamics.Awake} hits={w.Events.Count} quads={g.View.Quads} sprays={g.View.Sprays} mud={g.View.SiltClouds}");
            }
            log.AppendLine($"position={g.Eye.Position} submerged={g.View.Submerged}");
            for (int j=w.Events.First;j<Math.Min(w.Events.Count,w.Events.First+12);j++)
            {
                var e=w.Events[j];
                log.AppendLine($"{e.Kind} t={e.Time:F3} #{e.Source} p={e.At:F2} speed={e.Motion.magnitude:F3} radius={e.Radius:F3} depth={e.Depth:F2}");
            }
            File.WriteAllText("Artifacts/"+name+".txt",log.ToString());
            return log.ToString();
        }
        finally
        {
            lens.ResetAspect();
            lens.enabled=enabled;
            target.Release();
            Object.Destroy(target);
            Object.Destroy(copy);
        }
    }

    // Use the shipping replay exporter for every frame. Sample the game
    // mixer at the same listener positions for a silent-desktop review at
    // 30 fps. The ordinary PNG sequence contains no audio.
    public static async Task<string> Clip(string name,int start,int count,int stride,int width)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
            name=="." || name==".." || count<1 || stride!=1 && stride!=2 && stride!=4)
            throw new ArgumentException("Use a folder name, positive count and stride 1, 2 or 4");
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        if (g.Reviewing || !g.Recording || start<=w.Tick) throw new Exception("Start from a live world with recording enabled");
        g.Clock.Pause(true);
        var eye=g.Eye;
        int stop=checked(start+stride*count);
        var bus=new AudioBus(g.Sounds.Library);
        var field=new Hearing(bus);
        string root=Path.GetFullPath(Path.Combine("Artifacts","Clips",name));
        Directory.CreateDirectory(root);
        float rate=stride*.5f;
        field.Listen(w,eye.Position,eye.Lens.transform.right,rate);
        float peak=0;
        double power=0;
        var block=new float[2*1600/stride];
        using (var pcm=new BinaryWriter(File.Open(Path.Combine(root,"sound.raw"),FileMode.Create)))
        {
            while (w.Tick<stop)
            {
                g.AdvanceOne();
                field.Listen(w,eye.Position,eye.Lens.transform.right,rate);
                bus.Render(block,2,48000);
                if (w.Tick>start)
                {
                    foreach (float v in block)
                    {
                        if (!float.IsFinite(v) || Mathf.Abs(v)>1) throw new Exception("Non-finite or clipped sound");
                        peak=Mathf.Max(peak,Mathf.Abs(v));
                        power+=v*v;
                        pcm.Write((short)(v*32767));
                    }
                }
                if (w.Tick%45==0) await Task.Yield();
                if (w!=g.World) throw new Exception("World changed");
            }
        }
        if (g.History.First>start || !g.Review()) throw new Exception($"Unavailable {g.History.First}..{g.History.Last}");
        try
        {
            if (!g.Export.Begin(start,stop-stride,60/stride,width,true,root)) throw new Exception(g.Export.Message);
            while (g.Export.Active) await Task.Yield();
            if (g.Export.Saved==null || g.Export.Written!=count) throw new Exception(g.Export.Message);
            string note=$"{name} {g.Options.Seed} {start}..{stop-stride} every {stride} ticks, {count} frames, {field.Direct} sounds, peak {peak:F3} RMS {Math.Sqrt(power/(count*3200)):F5}";
            File.WriteAllText(Path.Combine(root,"take.txt"),g.Export.Saved+Environment.NewLine+note);
            return note;
        }
        finally
        {
            g.ReturnToLive();
        }
    }
}
