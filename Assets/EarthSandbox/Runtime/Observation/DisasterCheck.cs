using System.Collections;
using UnityEngine;

namespace EarthSandbox
{
    internal sealed partial class PlayerCheck
    {
        IEnumerator DisasterTrial(string scenario)
        {
            var w=game.World;
            var b=w.Basin;
            bool timed=scenario.EndsWith("Load");
            bool sea=scenario.StartsWith("tsunami"),slide=scenario.StartsWith("slip");
            Tool kind=sea ? Tool.Tsunami : slide ? Tool.Slide : Tool.Tornado;
            var at=sea ? b.Mouth : slide ? b.Bluff : b.Grove;
            at.y=b.Sample(at).Level;
            var d=sea ? new Vector3(.37f,0,1).normalized : slide ? Landslide.Down(b,at,24) : Vector3.forward*98;
            var settings=game.Input.For(kind);
            var action=new Intervention(kind,at,timed ? settings.Max : settings.Radius,
                timed ? settings.PowerMax : sea ? 19 : settings.Power)
                { Count=sea ? 3 : 1,Duration=sea ? 9 : slide ? 4 : 15,Direction=d };
            var wave=sea ? Surge.Plan(b,action) : default;
            if (sea) Require(wave.Active,"Open inlet");
            var entry=new Vector3(wave.Entry.x,0,wave.Entry.y);
            var focus=sea ? entry+d*67 : at;
            var eye=sea ? entry+new Vector3(224,142,18) : slide ? at+new Vector3(58,49,-63) : at+new Vector3(134,61,-152);
            game.Eye.SetView(eye,focus+Vector3.up*(sea ? 0 : slide ? -6 : 75),63);
            Note($"trial {kind} at={at:F2} entry={entry:F2} first={(sea?wave.First:0):F2} dir={d:F3}");
            void StartEvent() => Require(w.Actions.Submit(action),"Accepted "+kind);
            if (timed)
            {
                yield return Measure(150,sea ? 2050 : 870,StartEvent);
                Note($"load {kind} boundary={b.Water.BoundaryVolume:F1} cut={w.Slides.Cut:F2} maxDepth={b.Water.MaxDepth:F2}");
                yield break;
            }
            game.Clock.Pause(true);
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            game.Input.Select(kind);
            yield return Shot("Start");
            StartEvent();
            int stop=sea ? 2640 : slide ? 1290 : 1040;
            int[] frames=sea ? new[]{90,300,420,540,780,1110,1470,1970,2570} :
                slide ? new[]{75,170,275,390,600,915,1280} : new[]{90,225,420,690,880,1030};
            double initial=b.Water.BoundaryVolume;
            float peak=0,far=0,trough=0,speed=0;
            int first=0,second=0;
            for(int tick=1;tick<=stop;tick++)
            {
                game.AdvanceOne();
                if (sea)
                {
                    float h=b.Sample(entry+d*12).Level;
                    float next=b.Sample(entry+d*68).Level;
                    peak=Mathf.Max(peak,h);
                    far=Mathf.Max(next,far);
                    trough=Mathf.Min(h,trough);
                    if (first==0 && h>1) first=tick;
                    if (second==0 && next>1) second=tick;
                }
                else if (!slide)
                {
                    var centre=w.Weather.State.Eye;
                    speed=Mathf.Max(speed,w.Weather.WindAt(new Vector3(centre.x+settings.Radius,0,centre.y)).magnitude);
                }
                if (System.Array.IndexOf(frames,tick)>=0)
                {
                    if (sea && tick==780) game.Eye.SetView(at+new Vector3(101,109,81),at-Vector3.forward*30,65);
                    Note($"age={tick} edge={b.Sample(entry+d*12).Level:F2} volume={b.Water.BoundaryVolume-initial:F1} slide={w.Slides.Active} cut={w.Slides.Cut:F2} bodies={w.Dynamics.Awake} wind={speed:F1}");
                    yield return Shot($"Frame{tick}");
                }
                else if (tick%18==0) yield return null;
            }
            var soil=w.Slides;
            Note($"outcome {kind} peak={peak:F3} trough={trough:F3} far={far:F3} arrivals={first}/{second} cut={soil.Cut:F3} deposited={soil.Placed:F3} rocks={soil.Rocks:F3} run={soil.Farthest:F1} remaining={soil.Active} speed={speed:F2}");
            if (sea) Require(peak>3 && trough<-.5f && first>0 && second>first,"Offshore propagation");
            if (slide)
            {
                Require(soil.Cut>100 && soil.Farthest>6 && soil.Active==0,"Downhill runout");
                Require(System.Math.Abs(soil.Cut-soil.Placed-soil.Rocks)<soil.Cut*.002,"Landslide budget");
            }
            if (!sea && !slide) Require(speed>30 && w.Weather.State.Rotation==0,"Wind rose and fell");
        }
    }
}
