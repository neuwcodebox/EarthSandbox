using System.Collections;
using UnityEngine;

namespace EarthSandbox
{
    internal sealed partial class PlayerCheck
    {
        IEnumerator DisasterUI()
        {
            var w=game.World;
            game.Clock.Pause(true);
            var p=w.Basin.Lake;
            p.y=w.Basin.Sample(p).Level;
            game.Eye.SetView(p+new Vector3(0,127,-84),p);
            yield return null;
            foreach (Tool tool in new[]{Tool.Tsunami,Tool.Slide,Tool.Tornado,Tool.Eruption})
            {
                yield return Press("Tools/"+tool);
                Fit("Tool options","Tools");
                if (tool==Tool.Slide)
                {
                    var slope=w.Basin.Bluff+Vector3.left*7;
                    slope.y=w.Basin.Height(slope.x,slope.z);
                    var previous=game.Eye.Pose;
                    game.Eye.SetView(slope+new Vector3(56,89,-43),slope);
                    yield return null;
                    yield return Point(tool,slope);
                    yield return Shot("Slope");
                    game.Eye.Restore(previous);
                    yield return null;
                    continue;
                }
                yield return Point(tool,p,tool==Tool.Eruption ? p : p+new Vector3(19,0,33));
                yield return Shot(tool.ToString());
                if (tool==Tool.Tsunami)
                {
                    SetControl(4,68);
                    yield return null;
                    yield return Point(tool,p);
                }
            }
            foreach (var a in w.Actions.Queued)
                if (a.Tool==Tool.Tsunami)
                    Require(a.Direction.x>.2f && a.Direction.z>.5f,"Oblique bearing");
        }

        IEnumerator SubmarineTrial(string scenario)
        {
            game.Clock.Pause(true);
            var w=game.World;
            var b=w.Basin;
            bool ocean=scenario=="islandVent",deep=scenario!="ventShore";
            var p=b.Lake;
            if (ocean)
            {
                float depth=0;
                for(int z=-340;z<=340;z+=12)
                for(int x=-340;x<=340;x+=12)
                {
                    var q=new Vector3(x,0,z);
                    var sample=b.Sample(q);
                    if (sample.Depth>depth && Mathf.Abs(sample.Level)<.5f)
                    { p=q; depth=sample.Depth; }
                }
                Require(depth>9,"Open sea vent");
            }
            if (!deep)
            {
                float best=float.MaxValue;
                for (int j=0;j<120;j++)
                {
                    var q=Vector3.Lerp(b.Lake,b.Grove,j/120f);
                    float error=Mathf.Abs(b.Sample(q).Depth-1.6f);
                    if (error<best) { best=error; p=q; }
                }
            }
            p.y=b.Sample(p).Level;
            var above=p+new Vector3(-22,15,-22);
            var below=p+new Vector3(-10,Mathf.Min(-2.1f,7-b.Sample(p).Depth),-7);
            float floor=b.Height(p.x,p.z);
            Note($"vent site={p:F2} depth={p.y-floor:F3}");
            var action=new Intervention(Tool.Eruption,p,6,32){Duration=10,Direction=Vector3.up*65};
            Require(w.Actions.Submit(action),"Vent input");
            int switches=0;
            float peak=0,min=1e6f,fall=0,old=0;
            int k=Basin.Cell(p.x,p.z);
            double airborne=0;
            for (int tick=1;tick<=900;tick++)
            {
                game.AdvanceOne();
                var c=w.Thermal.Field(k);
                airborne=System.Math.Max(airborne,w.Thermal.FlyingLava);
                float t=c.Skin;
                if (tick>=90 && tick<=520)
                {
                    peak=Mathf.Max(t,peak);
                    min=Mathf.Min(t,min);
                    fall=Mathf.Max(fall,old-t);
                    if ((old>870)!=(t>870)) switches++;
                }
                old=t;
                if (tick is 90 or 169 or 170 or 171 or 172 or 175 or 180 or 300 or 456 or 599 or 660 or 900)
                {
                    Note($"vent time={tick} K={t:F0} depth={b.Sample(p).Depth:F2} floor={b.Height(p.x,p.z):F2} air={w.Thermal.FlyingLava:F2}");
                    if (deep)
                    {
                        game.Eye.SetView(below,new Vector3(p.x,b.Height(p.x,p.z)+1,p.z),66);
                        yield return Shot($"Bed{tick}");
                    }
                    if (tick<169 || tick>=180)
                    {
                        game.Eye.SetView(above,p+Vector3.up*(deep ? 1 : 6),66);
                        yield return Shot($"Pool{tick}");
                    }
                }
                else if (tick%15==0) yield return null;
            }
            var m=w.Thermal;
            Note($"seabed switches={switches} min={min:F0} peak={peak:F0} fall={fall:F0} rise={b.Height(p.x,p.z)-floor:F2} airPeak={airborne:F2} poured={m.PouredRock:F3} hard={m.Hardened:F3} flowing={m.Flowing:F3} vapour={m.Evaporated:F2}");
            Require(switches<=2 && fall<90 && peak>950,"Persistent submerged glow");
            if (deep) Require(airborne==0 && m.Hardened>319 && m.Field(k).Skin<700,"Cooled submerged bed");
            else Require(airborne>0,"Vent emerging above the waterline");
            Require(b.Height(p.x,p.z)>floor && System.Math.Abs(m.Supplied-m.PouredRock-m.FlyingLava-m.Escaped)<.1,"Submarine bed budget");
        }

        IEnumerator ExtremeTrial(bool entry)
        {
            game.Clock.Pause(true);
            var w=game.World;
            var b=w.Basin;
            var at=w.Settlement.Plots.Length>0 ? w.Settlement.Plots[0] : b.Grove;
            at.y=b.Sample(at).Level;
            var tool=entry ? Tool.Entry : Tool.Blast;
            var settings=game.Input.For(tool);
            var a=new Intervention(tool,at,settings.Max,entry ? settings.PowerMax : 0);
            if (entry) a.Direction=Flight.Direction(Vector3.right,settings.Tilt);
            game.Eye.SetView(at+new Vector3(-303,278,-342),at+Vector3.up*52,63);
            Require(w.Actions.Submit(a),"Extreme input");
            int steps=0;
            while ((entry ? w.Entry.Struck : w.Bursts.Fired)==0 && steps++<1800)
            {
                game.AdvanceOne();
                if (steps%12==0) yield return null;
            }
            Require(steps<1800,"Extreme arrival");
            for (int age=0;age<=720;age++)
            {
                if (age>0) game.AdvanceOne();
                if (age is 2 or 16 or 45 or 96 or 180 or 360 or 720)
                {
                    Note($"extreme {tool} age={age} size={settings.Max} cut={w.Entry.Excavated:F1} pieces={w.Dynamics.Awake} hot={w.Thermal.Active}");
                    yield return Shot($"Scale{age}");
                }
                else if (age%12==0) yield return null;
            }
            Require(w.Entry.Excavated>0 && double.IsFinite(w.Entry.Excavated),"Finite deformation");
        }

        IEnumerator DisasterTrial(string scenario)
        {
            var w=game.World;
            var b=w.Basin;
            bool timed=scenario.EndsWith("Load");
            bool island=scenario.StartsWith("island");
            bool profile=scenario.StartsWith("profile"),high=scenario=="profileHigh";
            bool sea=profile || island || scenario.StartsWith("tsunami"),slide=scenario.StartsWith("slip");
            bool lava=scenario.StartsWith("eruption");
            Tool kind=lava ? Tool.Eruption : sea ? Tool.Tsunami : slide ? Tool.Slide : Tool.Tornado;
            bool flat=scenario=="slipFlat",wide=scenario=="vortexWide",bank=scenario=="vortexBank";
            var at=sea ? b.Mouth : lava ? b.Bluff+Vector3.left*17 : slide ? b.Bluff : b.Grove;
            if (flat)
            {
                float best=float.MaxValue;
                for(int z=-338;z<=338;z+=18)
                for(int x=-338;x<=338;x+=18)
                {
                    float h=b.Height(x,z);
                    if (h<3 || b.Water.Cells[Basin.Cell(x,z)].Depth>.01f) continue;
                    float relief=0;
                    for(int v=-14;v<=14;v+=2)
                    for(int u=-14;u<=14;u+=2)
                        relief=Mathf.Max(relief,Mathf.Abs(b.Height(x+u,z+v)-h));
                    if (relief<best) { best=relief; at=new Vector3(x,h,z); }
                }
                Note($"flat relief={best:F3}");
            }
            if (bank) at=b.Lake+Vector3.right*35;
            at.y=b.Sample(at).Level;
            var d=island ? new Vector3(-1,0,-.5f).normalized : lava ? Vector3.up*(timed ? 300 : 85) : sea ? new Vector3(.37f,0,1).normalized : slide ? Vector3.zero : Vector3.forward*98;
            var settings=game.Input.For(kind);
            if (bank) d=new Vector3(b.Grove.x-at.x+64,0,0);
            var action=new Intervention(kind,at,flat ? 10 : timed || wide ? settings.Max : settings.Radius,
                timed || high ? settings.PowerMax : sea ? 19 : settings.Power)
                { Count=sea ? 3 : 1,Duration=sea ? 9 : slide ? 4 : lava ? 9 : 15,Direction=d };
            var wave=sea ? Surge.Plan(b,action) : default;
            if (sea) Require(wave.Active,"Open inlet");
            var entry=new Vector3(wave.Entry.x,0,wave.Entry.y);
            var focus=sea ? entry+d*67 : at;
            var eye=island ? entry+Vector3.Cross(d,Vector3.up)*235+Vector3.up*160 : lava ? at+new Vector3(94,48,-93) : sea ? entry+new Vector3(224,142,18) : slide ? at+new Vector3(58,49,-63) : at+new Vector3(-210,192,-142);
            if (bank) { focus=at+d*.5f; eye=focus+new Vector3(-27,148,172); }
            if (wide) eye=at+new Vector3(-440,184,-342);
            if (profile) eye=entry+new Vector3(136,high ? 59 : 28,40);
            game.Eye.SetView(eye,focus+Vector3.up*(lava ? 30 : sea ? 0 : slide ? -6 : 94),66);
            Note($"trial {kind} at={at:F2} entry={entry:F2} first={(sea?wave.First:0):F2} dir={d:F3}");
            void StartEvent() => Require(w.Actions.Submit(action),"Accepted "+kind);
            if (timed)
            {
                yield return Measure(150,sea ? 3300 : 870,StartEvent);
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
            int crossing=Mathf.RoundToInt(wave.First*60);
            if (profile) frames=new[]{crossing-180,crossing-60,crossing,crossing+90,crossing+210,
                crossing+330,crossing+510,crossing+720,crossing+1110,crossing+1500};
            float steepest=0,shoal=0;
            double inAir=0,afterStop=0;
            int mixed=0;
            int clear=0,white=0;
            double initial=b.Water.BoundaryVolume;
            float peak=0,far=0,trough=0,speed=0;
            int first=0,second=0,maxWet=0;
            float depthHere=b.Sample(entry+d*12).Depth;
            float depthAhead=b.Sample(entry+d*68).Depth;
            var dry=new System.Collections.Generic.List<int>();
            if (sea)
                for (int i=0;i<b.Water.Bed.Length;i++)
                    if (b.Water.Bed[i]>.25f && b.Water.Cells[i].Depth<.01f) dry.Add(i);
            for(int tick=1;tick<=stop;tick++)
            {
                game.AdvanceOne();
                if (lava)
                {
                    inAir=System.Math.Max(inAir,w.Thermal.FlyingLava);
                    if (tick==540) afterStop=w.Thermal.Fallout;
                }
                if (bank && tick%12==0)
                {
                    int wet=0,dust=0;
                    for (int j=0;j<w.Weather.LiftCount;j++)
                    {
                        var q=w.Weather.Skirt[j];
                        if (w.Seconds-q.Born>2) continue;
                        if (q.Wet) wet++; else dust++;
                    }
                    if (wet>16 && dust>16) mixed++;
                }
                if (sea)
                {
                    float h=b.Sample(entry+d*12).Depth-depthHere;
                    float next=b.Sample(entry+d*68).Depth-depthAhead;
                    if (tick%60==0)
                    {
                        int wet=0;
                        foreach (int i in dry)
                            if (b.Water.Cells[i].Depth>.25f) wet++;
                        maxWet=Mathf.Max(maxWet,wet);
                    }
                    peak=Mathf.Max(peak,h);
                    far=Mathf.Max(next,far);
                    trough=Mathf.Min(h,trough);
                    if (first==0 && h>1) first=tick;
                    if (second==0 && next>1) second=tick;
                }
                else if (!slide && !lava)
                {
                    var centre=w.Weather.State.Eye;
                    speed=Mathf.Max(speed,w.Weather.WindAt(new Vector3(centre.x+settings.Radius,0,centre.y)).magnitude);
                }
                // Measure across the incoming crest away from dry cliffs.
                if (profile && tick%6==0 && tick>=crossing && tick<=crossing+1080)
                {
                    for (int z=8;z<115;z++)
                    for (int x=-48;x<=48;x+=2)
                    {
                        int i=Basin.Cell(entry.x+x,entry.z+z);
                        if (b.Water.Bed[i]>-9 || b.Water.Bed[i+Basin.Side]>-9) continue;
                        float jump=Mathf.Abs(b.Water.Surface(i)-b.Water.Surface(i+Basin.Side));
                        steepest=Mathf.Max(steepest,jump);
                        var c=b.Water.Cells[i];
                        if (jump>.15f || Mathf.Abs(c.Z)<2*c.Depth) continue;
                        clear++;
                        if (w.Aeration.Foam[i]>.75f) white++;
                    }
                }
                if (profile && tick%6==0 && tick>=crossing+510)
                {
                    for (int z=110;z<240;z++)
                    for (int x=-48;x<=48;x+=2)
                    {
                        int i=Basin.Cell(at.x+x,entry.z+z);
                        if (b.Water.Bed[i]>0 || b.Water.Bed[i+Basin.Side]>0 ||
                            Mathf.Min(b.Water.Cells[i].Depth,b.Water.Cells[i+Basin.Side].Depth)<.3f) continue;
                        shoal=Mathf.Max(shoal,Mathf.Abs(b.Water.Surface(i)-b.Water.Surface(i+Basin.Side)));
                    }
                }
                if (System.Array.IndexOf(frames,tick)>=0)
                {
                    if (profile && tick==crossing+720)
                        game.Eye.SetView(at+new Vector3(91,58,45),at-Vector3.forward*30,65);
                    if (sea && !profile && !island && tick==780) game.Eye.SetView(at+new Vector3(101,109,81),at-Vector3.forward*30,65);
                    Note($"age={tick} edge={b.Sample(entry+d*12).Level:F2} volume={b.Water.BoundaryVolume-initial:F1} slide={w.Slides.Active} cut={w.Slides.Cut:F2} bodies={w.Dynamics.Awake} wind={speed:F1}");
                    yield return Shot($"Frame{tick}");
                }
                else if (tick%18==0) yield return null;
            }
            if (bank)
            {
                Note($"mixed={mixed}");
                Require(mixed>0,"Coexisting spray and dust");
            }
            if (profile) Note($"profile slope={steepest:F3} saturated={white}/{clear} shoal={shoal:F3}");
            var soil=w.Slides;
            Note($"outcome {kind} peak={peak:F3} trough={trough:F3} far={far:F3} flooded={maxWet} arrivals={first}/{second} cut={soil.Cut:F3} deposited={soil.Placed:F3} rocks={soil.Rocks:F3} run={soil.Farthest:F1} remaining={soil.Active} speed={speed:F2}");
            if (sea)
            {
                Require(peak>3 && trough<-.25f && first>0 && maxWet>100,"Recession, crest and inundation");
                if (!island) Require(second>first,"Travel along the open channel");
            }
            if (flat) Require(soil.Cut==0 && soil.Active==0,"A flat bed cannot self-launch");
            else if (slide)
            {
                Require(soil.Cut>100 && soil.Farthest>6 && soil.Active==0,"Downhill runout");
                Require(System.Math.Abs(soil.Cut-soil.Placed-soil.Rocks)<soil.Cut*.002,"Landslide budget");
            }
            if (lava)
            {
                var vent=w.Thermal;
                Note($"vent airbornePeak={inAir:F2} fallout={vent.Fallout:F2} afterStop={vent.Fallout-afterStop:F2} air={vent.FlyingLava:F2} lost={vent.Escaped:F3}");
                Require(inAir>0 && vent.Fallout>afterStop+1 && vent.Impacts>0,"Ejecta must land after shutoff");
                Require(System.Math.Abs(vent.Supplied-vent.FlyingLava-vent.Escaped-vent.PouredRock)<.1,"Vent volume");
                Note($"vent poured={w.Thermal.PouredRock:F2} solid={w.Thermal.Hardened:F2} flowing={w.Thermal.Flowing:F2}");
                Require(System.Math.Abs(w.Thermal.PouredRock-9*settings.Power)<1 && w.Thermal.Flowing>0,"Finite lava discharge");
            }
            else if (!sea && !slide) Require(speed>30 && w.Weather.State.Rotation==0 && w.Dynamics.Awake>0,"Wind rose and fell");
        }
    }
}
