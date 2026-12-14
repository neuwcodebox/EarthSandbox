using System.Collections;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.UI;

namespace EarthSandbox
{
    internal sealed partial class PlayerCheck
    {
        IEnumerator FaultTrial()
        {
            game.Clock.Pause(true);
            var b=game.World.Basin;
            game.Eye.SetView(b.Lake+new Vector3(0,39,-56),b.Lake,60);
            yield return Press("Tools/Quake");
            Require(game.Input.Current==Tool.Quake,"Fault button");
            Fit("Tool options","Tools");
            var sliders=Control("Tool options").GetComponentsInChildren<Slider>();
            Require(sliders.Length==5,"Fault settings");
            var bar=(RectTransform)sliders[4].transform;
            yield return Click(RectTransformUtility.WorldToScreenPoint(null,bar.TransformPoint(bar.rect.center+Vector2.right*bar.rect.width*.43f)));
            Require(game.Input.Settings.NormalFault,"Normal fault control");
            yield return Shot("Fault");
            yield return Point(Tool.Quake,b.Lake,b.Lake+Vector3.right*12);
            Require(game.World.Actions.Pending==1,"Fault submitted");
            game.View.Layer=3;
            for (int i=1;i<=40;i++)
            {
                game.AdvanceOne();
                if (i is 8 or 24 or 40) yield return Shot($"Field{i}");
            }
        }

        IEnumerator RootFill()
        {
            game.Clock.Pause(true);
            var w=game.World;
            var tree=w.Forest.Focal;
            var start=tree.Origin;
            var root=start-tree.Basis*Vector3.up*(tree.Size.y*.5f);
            float bed=w.Basin.Height(root.x,root.z);
            game.Eye.SetView(root+new Vector3(3,3,-8),root+Vector3.up*2,54);
            while (!UnityEngine.Rendering.SplashScreen.isFinished) yield return null;
            yield return Shot("Stand");
            int step=0;
            foreach (float raise in new[]{.18f,1.6f,-1.78f,-2.4f})
            {
                var input=new Intervention(raise>0 ? Tool.Raise : Tool.Dig,root,6,Mathf.Abs(raise));
                Require(w.Actions.Submit(input),"Change cover");
                for (int i=0;i<42;i++)
                {
                    game.AdvanceOne();
                    if (i==2 || i==41) yield return Shot($"Bed{step}-{i}");
                }
                float fill=w.Basin.Height(root.x,root.z)-bed,shift=tree.Position.y-start.y;
                Note($"cover step={step} fill={fill:F3} shift={shift:F3} rooted={tree.Attached}");
                if (step<3) Require(tree.Attached && (tree.Origin-tree.Position).sqrMagnitude<1e-6f,"Root and stem agree");
                if (step==0) Require(shift>=0 && shift<fill*.65f,"Loose soil around trunk");
                if (step==1) Require(shift<fill && shift>fill-.65f,"Broad uplift with partial burial");
                if (step==2) Require(Mathf.Abs(shift)<.04f,"No residual root drift");
                if (step==3) Require(tree.Mobile,"Undercut roots release");
                step++;
            }
        }

        void SurveyTrees(int age)
        {
            int lifted=0,mobile=0;
            float deepest=0,highest=0;
            var w=game.World;
            foreach (var tree in w.Forest.Trees)
            {
                if (tree.Removed || tree.Fragment) continue;
                if (!tree.Attached) { mobile++; continue; }
                var root=tree.Origin-tree.Basis*Vector3.up*(tree.Size.y*.5f);
                float burial=w.Basin.Height(root.x,root.z)-root.y-.27f;
                deepest=Mathf.Max(deepest,burial);
                if (tree.RootLift>.1f) lifted++;
                highest=Mathf.Max(highest,tree.RootLift);
            }
            Note($"grove age={age} displaced={lifted} shift={highest:F2} cover={deepest:F2} free={mobile} awake={w.Dynamics.Awake}");
        }

        IEnumerator RadianceTrial(string scenario)
        {
            bool middle=scenario=="radianceMid";
            float height=scenario=="cloudHigh" ? 180 : scenario=="cloudLow" ? 55 : 0;
            game.Clock.Pause(true);
            var w=game.World;
            var b=w.Basin;
            var p=w.Settlement.Plots.Length>0 ? w.Settlement.Plots[0] : b.Grove;
            p.y=b.Sample(p).Level;
            var settings=game.Input.For(Tool.Blast);
            var input=new Intervention(Tool.Blast,p,middle ? settings.Max*.6f : settings.Max,height);
            game.Eye.SetView(p+new Vector3(-381,159+height,-401),p+Vector3.up*(158+height),62);
            Require(w.Actions.Submit(input),"Flash accepted");
            while (w.Bursts.Fired==0 && w.Tick<120) game.AdvanceOne();
            Require(w.Bursts.Fired==1,"Single flash");
            int warm=0,far=0;
            float peak=0;
            for(int z=-240;z<=240;z+=8)
            for(int x=-240;x<=240;x+=8)
            {
                var q=p+new Vector3(x,0,z);
                if (!Basin.Contains(q.x,q.z) || b.Sample(q).Depth>.02f) continue;
                float temp=w.Thermal.At(q).Temperature;
                if (temp<420) continue;
                warm++;
                if (x*x+z*z>125*125) far++;
                peak=Mathf.Max(temp,peak);
            }
            Note($"radiance warm={warm} distant={far} peak={peak:F0}");
            if (height==0) Require(warm>0 && (middle || far>0),"Immediate surface heat");
            long start=w.Tick;
            foreach(int age in new[]{1,9,28,75,138,235,390,610,950,1050,1370,2020})
            {
                yield return Until(start+age);
                yield return Shot($"Cloud{age}");
                if (age is 138 or 390 or 950) SurveyTrees(age);
                if (age==9 || age==390)
                {
                    game.View.Layer=1;
                    yield return null;
                    yield return Shot($"Heat{age}");
                    game.View.Layer=0;
                }
                Note($"column age={age} fire={w.Thermal.Burning} lit={w.Thermal.LitPieces} active={w.Thermal.Active}");
            }
        }

        IEnumerator BurstTrial()
        {
            game.Clock.Pause(true);
            var w=game.World;
            var p=w.Basin.Lake;
            game.Eye.SetView(p+new Vector3(0,57,-82),p+Vector3.up*14,60);
            yield return Press("Tools/Blast");
            Require(game.Input.Current==Tool.Blast,"Blast button");
            Fit("Tool options","Tools");
            var sliders=Control("Tool options").GetComponentsInChildren<Slider>();
            Require(sliders.Length==3,"Blast controls");
            Require(Hud.BurstLabel(1).EndsWith(" kg") && Hud.BurstLabel(Bursts.MaxSize*.5f).EndsWith(" t")
                && Hud.BurstLabel(Bursts.MaxSize).EndsWith(" kt"),"Scale units");
            for (int i=0;i<3;i++)
            {
                var bar=(RectTransform)sliders[i].transform;
                float u=i==0 ? 71f/(Bursts.MaxSize-1) : i==1 ? 48f/210 : 2f/7;
                var v=bar.rect.center+Vector2.right*((u-.5f)*bar.rect.width);
                yield return Click(RectTransformUtility.WorldToScreenPoint(null,bar.TransformPoint(v)));
            }
            var settings=game.Input.Settings;
            Note($"blast settings size={settings.Radius} height={settings.Power} count={settings.Count}");
            Require(settings.Count==3 && settings.Radius>=70 && settings.Power>=16 && settings.Power<=20,"Set blast sliders");
            var a=p-Vector3.right*29;
            var b=p+Vector3.right*29;
            yield return Point(Tool.Blast,a,b,true);
            yield return Point(Tool.Blast,a,b);
            yield return Tap(Key.Escape);
            Require(w.Actions.Pending==0,"Cancel drop before advancing");
            var first=Project(a);
            var end=Project(b);
            InputSystem.QueueStateEvent(pointer,new MouseState { position=first });
            yield return null;
            InputSystem.QueueStateEvent(pointer,new MouseState { position=first }.WithButton(MouseButton.Left));
            yield return null;
            InputSystem.QueueStateEvent(pointer,new MouseState { position=end }.WithButton(MouseButton.Left));
            yield return Shot("Adjust");
            InputSystem.QueueStateEvent(pointer,new MouseState { position=end });
            yield return null;
            Require(w.Actions.Pending==1,"Queue drop once");
            long start=w.Tick;
            yield return Until(start+30);
            Require(w.Bursts.Pending==3 && w.Bursts.Fired==0,"Flight before flash");
            yield return Shot("Incoming");
            yield return Until(start+100);
            var strikes=w.Entry.Strikes;
            Require(w.Bursts.Fired==3 && strikes.Count==3,"Three flashes");
            for (int i=0;i<3;i++)
            {
                var e=strikes[i];
                Note($"flash={i} at={e.At:F2} height={e.At.y-e.Surface:F3} tick={e.Tick} media={e.Kind}");
                Require(Mathf.Abs(e.At.y-e.Surface-settings.Power)<.01f,"Height above local surface");
                Require(Mathf.Abs(e.At.x-(a.x+29*i))<.13f,"Spread across stroke");
            }
            Require(w.Entry.Path.Launched==0 && w.Entry.Excavated==0,"Separate from space flight and bed impacts");
            game.Input.Select(Tool.Inspect);
            yield return Shot("Three");
            yield return Point(Tool.Blast,p);
            yield return Until(w.Tick+2);
            yield return Tap(Key.X);
            Require(w.Bursts.Pending==0,"Stop pending train");
            yield return Until(w.Tick+65);
            Require(w.Bursts.Fired==3,"Cancelled orbs cannot fire");
            yield return ExampleKey(Example.Blast);
            yield return Until(w.Tick+50);
            Require(w.Bursts.Fired==4 && w.Entry.Strikes[^1].At.y-w.Entry.Strikes[^1].Surface<2.02f,"Water example");
            yield return Shot("Demo");
            yield return RestartPaused();
            Require(game.World.Bursts.Pending==0 && game.World.Bursts.Fired==0,"No old train in a fresh world");
        }

        IEnumerator BurstFrames(string scenario)
        {
            game.Clock.Pause(true);
            yield return Until(96);
            var w=game.World;
            var b=w.Basin;
            bool deep=scenario=="deepWater";
            bool clamped=scenario=="shallowWater";
            bool below=scenario=="submerged" || deep || clamped;
            bool pool=scenario=="blastLake" || below;
            bool sky=scenario=="blastAir";
            bool margin=scenario=="blastEdge";
            var site=pool ? b.Lake : margin ? new Vector3(Basin.Radius-3,0,Basin.Radius-4) :
                w.Settlement.Plots.Length>0 ? w.Settlement.Plots[0] : b.Grove;
            site.y=b.Sample(site).Level;
            if (deep && b.Sample(site).Depth<31)
            {
                var dig=game.Input.For(Tool.Dig);
                for (int j=0;j<6 && b.Sample(site).Depth<31;j++)
                {
                    Require(w.Actions.Submit(new Intervention(Tool.Dig,site,Mathf.Min(dig.Max,19),Mathf.Min(14,dig.PowerMax))),"Prepare deep basin");
                    for (int t=0;t<176;t++) { game.AdvanceOne(); if (t%18==0) yield return null; }
                }
                for (int t=0;t<680;t++) { game.AdvanceOne(); if (t%18==0) yield return null; }
                site.y=b.Sample(site).Level;
            }
            float height=sky ? 57 : deep || clamped ? -30 : below ? -6 : 0;
            float level=pool ? 66 : 88;
            var eye=site+new Vector3(-64,121+height,-111);
            game.Eye.SetView(eye,site+Vector3.up*(18+height*.73f),57);
            long start=w.Tick;
            Require(w.Actions.Submit(new Intervention(Tool.Blast,site,level,height)),"Queue blast");
            float floor=b.Height(site.x,site.z);
            float initial=site.y,upward=0;
            float deepest=0,pressure=0,foam=0,water=0;
            int awake=0,mist=0;
            foreach (int age in new[]{-13,-1,0,3,7,12,18,26,36,55,95,180,330,510})
            {
                yield return Until(start+42+age);
                if (below)
                {
                    float y=b.Sample(site).Level;
                    if (age<0) initial=y;
                    if (age>=0 && age<=36) upward=Mathf.Max(upward,y-initial);
                    Note($"surface age={age} delta={y-initial:F3} depth={b.Sample(site).Depth:F2}");
                }
                if (age<0) Require(w.Bursts.Fired==0,"Early drop");
                else Require(w.Bursts.Fired==1,"Delayed blast");
                yield return Shot(age<0 ? $"Before{-age:00}" : $"Age{age:000}");
                if (below && age>=0 && age<=95)
                {
                    var pose=game.Eye.Pose;
                    game.Eye.SetView(site+new Vector3(0,-3,-17),site-Vector3.up*4,72);
                    yield return null;
                    yield return Shot($"Deep{age:000}");
                    game.Eye.Restore(pose);
                }
                if (below && age==0)
                {
                    var hit=w.Entry.Strikes[^1];
                    if (clamped) Require(hit.At.y>=floor && hit.At.y-floor<.15f,"Limited by the lake bottom");
                    else Require(Mathf.Abs(hit.Surface-hit.At.y+height)<.1f && hit.Depth>=-height,"Submerged centre");
                    var bed=Bursts.Position(b,site,-30);
                    // Suspended sediment can already have lowered the bed this step.
                    float bottom=b.Height(site.x,site.z);
                    Note($"submerged depth={hit.Surface-hit.At.y:F3} floor={floor:F3} current={bottom:F3} clamped={bed.y:F3}");
                    if (!deep) Require(bed.y>=bottom && bed.y<bottom+.2f,"Depth limited by bed");
                }
                if (age==0 || age==26 || age==180 || age==510) HeatReport(age);
                if (age<0) continue;
                if (w.Waves.Mist.Clouds.Count>0) mist++;
                awake=Mathf.Max(awake,w.Dynamics.Awake);
                pressure=Mathf.Max(pressure,Mathf.Abs(w.Waves.Air.Sample(site.x,site.z)));
                deepest=Mathf.Max(deepest,floor-b.Height(site.x,site.z));
                if (!pool) continue;
                for (int dz=-24;dz<=24;dz++)
                for (int dx=-24;dx<=24;dx++)
                {
                    int k=Basin.Cell(site.x+dx,site.z+dz);
                    foam=Mathf.Max(foam,w.Aeration.Foam[k]);
                    water=Mathf.Max(water,Mathf.Abs(b.Water.Surface(k)-site.y));
                }
            }
            Note($"blast {scenario} at={site:F2} pressure={pressure:F2} moved={awake} mistFrames={mist} deepest={deepest:F3} foam={foam:F2} water={water:F2} cut={w.Entry.Excavated:F1}m3 remainder={w.Entry.Fines:F5}m3");
            if (below) Require(upward>.2f,"Submerged upwelling");
            if (sky) Require(w.Entry.Excavated==0,"High flash excavated soil");
            else if (pool) Require(foam>.1f && water>.2f,"No splash");
            else Require(deepest>1 && w.Entry.Excavated>0,"No crater");
            Require(w.Entry.Path.Launched==0 && pressure>0 && (below ? mist==0 : mist>0),"Impulse without entry");
        }

        IEnumerator BurstLoad(bool train,bool extreme)
        {
            var w=game.World;
            var p=w.Settlement.Plots.Length>0 ? w.Settlement.Plots[0] : w.Basin.Grove;
            var a=new Intervention(Tool.Blast,p,extreme ? Bursts.MaxSize : 100,0);
            if (train)
            {
                a.Count=Bursts.MaxCount;
                a.Direction=Vector3.right*152;
                a.Point-=a.Direction*.5f;
            }
            game.Eye.SetView(p+new Vector3(-97,87,-132),p+Vector3.up*23,61);
            yield return Measure(180,900,()=>Require(w.Actions.Submit(a),"Blast load"));
            Note($"blastCount={w.Bursts.Fired} cut={w.Entry.Excavated:F1}m3 remainder={w.Entry.Fines:F4}m3");
            Require(w.Bursts.Fired==a.Count && w.Entry.Path.Launched==0,"Actual blast count");
        }
    }
}
