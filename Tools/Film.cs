using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using EarthSandbox;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

// Development captures only. Advance the live simulation once, in order.
// This editor script is outside Assets and adds no runtime state to a Player.
public static class Film
{
    sealed class View : IDisposable
    {
        readonly SandboxGame game;
        readonly Camera camera;
        readonly RenderTexture target;
        readonly Texture2D image;
        readonly RenderPipeline.StandardRequest request;
        readonly bool enabled,visible;

        public View(SandboxGame game,int width)
        {
            this.game=game;
            camera=game.Eye.Lens;
            int height=width*9/16;
            target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
            if (!target.Create()) throw new Exception("Failed to allocate the capture target");
            image=new Texture2D(width,height,TextureFormat.RGB24,false);
            request=new RenderPipeline.StandardRequest { destination=target };
            enabled=camera.enabled;
            visible=game.Hud.Visible;
            game.Hud.SetVisible(false);
            camera.enabled=false;
            camera.aspect=(float)width/height;
        }

        public async Task Frame(Experiment w,string file)
        {
            // Let Update publish the new positions, water level, lighting and particles.
            int frame=Time.frameCount;
            long tick=w.Tick;
            do { await Task.Yield(); } while (Time.frameCount==frame);
            if (game.World!=w || w.Tick!=tick) throw new Exception("World changed during capture");
            RenderPipeline.SubmitRenderRequest(camera,request);
            var previous=RenderTexture.active;
            try
            {
                RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,image.width,image.height),0,0,false);
                File.WriteAllBytes(file,image.EncodeToPNG());
            }
            finally { RenderTexture.active=previous; }
        }

        public void Dispose()
        {
            camera.ResetAspect();
            camera.enabled=enabled;
            game.Hud.SetVisible(visible);
            target.Release();
            Object.Destroy(target);
            Object.Destroy(image);
        }
    }

    public static async Task<string> Run(string name,string ticks,int width)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            throw new ArgumentException("Use a file stem");
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        g.Clock.Pause(true);
        var log=new StringBuilder();
        using var view=new View(g,width);
        foreach (var time in ticks.Split(','))
        {
            int targetTick=int.Parse(time);
            if (targetTick<w.Tick) throw new ArgumentException("Use ascending ticks");
            while (w.Tick<targetTick)
            {
                g.AdvanceOne();
                if (w.Tick%45==0 && w.Tick<targetTick) await Task.Yield();
            }
            await view.Frame(w,"Artifacts/"+name+time+".png");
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

    // At 30 fps a stride of one step is half speed. Mix the same interval
    // at the observer, with no dependence on the system audio output.
    // A continuous check for the live build. The intervention and camera are
    // set once per shot. No fixed particle positions or changes to world time.
    public static async Task<string> Reactions()
    {
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var report=new StringBuilder();
        var options=WorldOptions.Default;
        options.Climate=.89f;
        g.Generate(options);
        g.Clock.Pause(true);
        var w=g.World;
        var lake=w.Basin.Lake;
        g.Eye.SetView(lake+new Vector3(-64,121,-111),lake+Vector3.up*18,57);
        if (!w.Actions.Submit(new Intervention(Tool.Blast,lake,66,0)))
            throw new Exception("Water input rejected");
        report.AppendLine(await Clip("LiveLake",2,126,1,1280));

        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        w=g.World;
        var site=w.Settlement.Plots[0];
        site.y=w.Basin.Sample(site).Level;
        var limits=g.Input.For(Tool.Entry);
        g.Eye.SetView(site+new Vector3(-66,113,-96),site+Vector3.up*11,58);
        var impact=new Intervention(Tool.Entry,site,limits.Max,limits.PowerMax)
            { Direction=Flight.Direction(Vector3.right,limits.Tilt) };
        if (!w.Actions.Submit(impact)) throw new Exception("Entry input rejected");
        report.AppendLine(await Clip("LiveSky",252,120,1,1280));
        if (w.Entry.Struck==0) throw new Exception("No ground contact");
        g.Eye.SetView(site+new Vector3(-32,51,-44),site,61);
        report.AppendLine(await Clip("LiveDebris",374,99,2,1280));

        g.Generate(WorldOptions.Default);
        g.Clock.Pause(true);
        w=g.World;
        var target=w.Pieces.Headstone;
        var aim=target.Position;
        var dir=w.Basin.Lake-aim;
        dir.y=.54f*dir.magnitude;
        float size=Mathf.Max(target.Size.x,Mathf.Max(target.Size.y,target.Size.z));
        var eye=aim+dir.normalized*size*1.66f;
        eye.y=Mathf.Max(eye.y,w.Basin.Sample(eye).Level+1);
        var face=target.Collider.ClosestPoint(eye);
        g.Eye.SetView(eye,Vector3.Lerp(aim,face,.32f),54);
        if (!w.Actions.Submit(new Intervention(Tool.Heat,face,1.25f,3.6f)
            { Duration=127f/60f,Target=target.Id })) throw new Exception("Heat input rejected");
        report.AppendLine(await Clip("LiveHeat",2,84,2,1280));
        return report.ToString();
    }

    public static async Task<string> Clip(string name,int start,int count,int stride,int width)
    {
        if (string.IsNullOrEmpty(name) || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0 ||
            name=="." || name==".." || count<1 || stride!=1 && stride!=2 && stride!=4)
            throw new ArgumentException("Use a folder name, positive count and stride 1, 2 or 4");
        var g=Object.FindAnyObjectByType<SandboxGame>();
        var w=g.World;
        if (start<=w.Tick) throw new ArgumentException("Use a later tick");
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
        using var view=new View(g,width);
        int frames=0;
        using (var pcm=new BinaryWriter(File.Open(Path.Combine(root,"sound.raw"),FileMode.Create)))
        {
            while (w.Tick<stop)
            {
                g.AdvanceOne();
                field.Listen(w,eye.Position,eye.Lens.transform.right,rate);
                if (w.Tick>=start && w.Tick<stop && (w.Tick-start)%stride==0)
                    await view.Frame(w,Path.Combine(root,$"frame_{frames++:D6}.png"));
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
        if (frames!=count) throw new Exception("Incomplete take");
        string note=$"{name} {g.Options.Seed} {start}..{stop-stride} every {stride} ticks, {count} frames, {field.Direct} sounds, peak {peak:F3} RMS {Math.Sqrt(power/(count*3200)):F5}";
        File.WriteAllText(Path.Combine(root,"take.txt"),root+Environment.NewLine+note);
        return note;
    }
}
