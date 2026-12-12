using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;
using Object=UnityEngine.Object;

namespace EarthSandbox
{
    /// <summary>
    /// Render one recorded time per presentation frame. The overlay is drawn
    /// only on the user's monitor. A folder becomes complete by a single rename
    /// after all PNGs and the manifest have been written successfully.
    /// </summary>
    public sealed class FrameExport
    {
        [Serializable] struct Frame
        {
            public long tick;
            public double seconds;
            public Vector3 eye,forward;
            public float fieldOfView,treeCover;
            public WeatherState weather;
            public int eventCount;
        }

        [Serializable] struct Applied
        {
            public long tick;
            public string tool;
            public Intervention input;
        }

        [Serializable] sealed class Manifest
        {
            public int generator=Geography.Version;
            public string application=Application.version,unity=Application.unityVersion;
            public string gpu=SystemInfo.graphicsDeviceName,driver=SystemInfo.graphicsDeviceVersion;
            public int stepsPerSecond=SimulationClock.Frequency;
            public int width,height,fps;
            public WorldOptions initial;
            public long historyStart,firstTick,lastTick;
            public bool recordedCamera,branch;
            public List<Applied> retainedInputs=new List<Applied>();
            public List<Frame> frames=new List<Frame>();
        }

        readonly SandboxGame game;
        Manifest data;
        string destination,partial;
        RenderTexture target;
        RenderPipeline.StandardRequest request;
        Texture2D image;
        LensPose view;
        Action restore;
        long previous;
        float speed;
        bool ready;
        int step;
        public bool Active { get; private set; }
        public int Written { get; private set; }
        public int Count { get; private set; }
        public string Message { get; private set; }
        public string Saved { get; private set; }
        public int Revision { get; private set; }

        public static string Folder => Path.Combine(Application.isEditor ?
            Path.GetFullPath("Artifacts") : Application.persistentDataPath,"Captures");

        internal string OutputDirectory { get; set; }=Folder;

        internal FrameExport(SandboxGame game) => this.game=game;

        public bool Begin(long first,long last,int fps,int width,bool recordedCamera=false,string root=null)
        {
            if (Active) return false;
            Saved=null;
            Message=null;
            Written=Count=0;
            if (!game.Reviewing || first<game.History.First || last>game.History.Last || last<first)
                return Fail("저장할 구간이 기록 범위를 벗어났습니다.");
            if (fps<1 || SimulationClock.Frequency%fps!=0 || width<16 || width%16!=0 ||
                width>SystemInfo.maxTextureSize)
                return Fail("프레임 간격이나 해상도를 확인하세요.");
            int height=width/16*9;
            step=SimulationClock.Frequency/fps;
            Count=checked(1+(int)((last-first)/step));
            try
            {
                data=new Manifest
                {
                    initial=game.History.Seed,historyStart=game.History.First,firstTick=first,lastTick=last,
                    width=width,height=height,fps=fps,recordedCamera=recordedCamera,branch=game.InBranch
                };
                foreach (var cue in game.History.Commands)
                {
                    if (cue.Tick>last) break;
                    data.retainedInputs.Add(new Applied { tick=cue.Tick,tool=cue.Input.Tool.ToString(),input=cue.Input });
                }
                string id=DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,6);
                destination=Path.Combine(root??OutputDirectory,"Basin-"+game.Options.Seed+"-"+id);
                partial=destination+".partial";
                Directory.CreateDirectory(partial);
                target=new RenderTexture(width,height,24,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB)
                    { name="Observation frames" };
                if (!target.Create()) return Fail("화면 버퍼를 만들 수 없습니다. 해상도를 낮춰 주세요.");
                request=new RenderPipeline.StandardRequest { destination=target };
                image=new Texture2D(width,height,TextureFormat.RGB24,false);
                previous=game.World.Tick;
                speed=game.Clock.Speed;
                game.Clock.Pause(true);
                game.Input.Cancel();
                restore=game.Eye.Bookmark();
                view=game.Eye.Pose;
                ready=false;
                Active=true;
                Revision++;
                return true;
            }
            catch (Exception error) { return Fail(Explain(error)); }
        }

        static string Explain(Exception e) => e switch
        {
            UnauthorizedAccessException=>"출력 폴더에 쓰기 권한이 없습니다.",
            IOException=>"프레임을 저장하지 못했습니다. 디스크 공간과 폴더를 확인하세요.",
            _=>"프레임을 만들지 못했습니다. "+e.GetType().Name
        };

        internal void Prepare()
        {
            try
            {
                long tick=data.firstTick+Written*step;
                game.History.Display(game.World,tick);
                game.Clock.Reset(tick,true);
                game.Eye.Restore(data.recordedCamera ? game.History.RecordedEye : view);
                ready=true;
            }
            catch (Exception e) { Fail(Explain(e)); }
        }

        internal void WriteFrame()
        {
            if (!Active || !ready) return;
            ready=false;
            var lens=game.Eye.Lens;
            var old=RenderTexture.active;
            try
            {
                lens.aspect=(float)target.width/target.height;
                RenderPipeline.SubmitRenderRequest(lens,request);
                RenderTexture.active=target;
                image.ReadPixels(new Rect(0,0,target.width,target.height),0,0,false);
                File.WriteAllBytes(Path.Combine(partial,$"frame_{Written:D5}.png"),image.EncodeToPNG());
                var w=game.World;
                data.frames.Add(new Frame
                {
                    tick=w.Tick,seconds=game.Clock.Seconds,eye=game.Eye.Position,forward=lens.transform.forward,
                    fieldOfView=lens.fieldOfView,treeCover=w.Forest.Cover,weather=w.Weather.State,eventCount=w.Events.Count
                });
                Written++;
                if (Written!=Count) return;
                File.WriteAllText(Path.Combine(partial,"capture.json"),JsonUtility.ToJson(data,true));
                Directory.Move(partial,destination);
                Saved=destination;
            }
            catch (Exception error) { Message=Explain(error); }
            finally
            {
                RenderTexture.active=old;
                lens.ResetAspect();
            }
            if (Saved!=null) Finish($"PNG {Written}장을 저장했습니다.");
            else if (Message!=null) Finish(Message);
        }

        bool Fail(string message)
        {
            Finish(message);
            return false;
        }

        public void Cancel()
        {
            if (Active) Finish($"출력을 취소했습니다. 저장된 {Written}장은 미완료 폴더에 남습니다.");
        }

        void Finish(string message)
        {
            bool started=Active;
            Dispose();
            Message=message;
            Revision++;
            if (started && game.Reviewing)
            {
                restore();
                game.Clock.Speed=speed;
                game.Seek(previous);
            }
            restore=null;
        }

        internal void Dispose()
        {
            ready=Active=false;
            if (target) { target.Release(); Object.Destroy(target); }
            if (image) Object.Destroy(image);
            target=null;
            image=null;
            data=null;
            request=null;
        }
    }
}
