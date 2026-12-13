using System.Collections;
using UnityEngine;

namespace EarthSandbox
{
    internal sealed partial class PlayerCheck
    {
        // Watch a thin advancing front near a dry slope, then compare it
        // from above. The input follows the same queue as the pour tool.
        IEnumerator Runoff()
        {
            game.Clock.Pause(true);
            var w=game.World;
            var b=w.Basin;
            var at=w.Settlement.Plots[0]+Vector3.left*9;
            at.y=b.Height(at.x,at.z);
            game.Eye.SetView(at+new Vector3(4,10,-10),at,58);
            Require(w.Actions.Submit(new Intervention(Tool.Pour,at,2.7f,27) { Duration=4 }),"pour accepted");
            foreach (int t in new[] {12,42,98,180,265,355})
            {
                yield return Until(t,12);
                yield return Shot($"Run{t}");
            }
            game.Eye.SetView(at+new Vector3(0,33,-4),at,63);
            yield return Shot("Spread");
            Note($"runoff source={at:F2} volume={w.Actions.WaterAdded:F3}");
            Require(w.Actions.WaterAdded>100,"Runoff delivered");
        }

        IEnumerator DarkFlight(bool lake)
        {
            game.Clock.Pause(true);
            var w=game.World;
            var b=w.Basin;
            var p=lake ? b.Lake : b.Grove;
            p.y=b.Sample(p).Level;
            game.Eye.SetView(p+new Vector3(-9,7,-12),p,54);
            var tool=game.Input.For(Tool.Entry);
            Require(w.Actions.Submit(new Intervention(Tool.Entry,p,.5f,tool.Power)
                { Direction=Flight.Direction(Vector3.right,tool.Tilt) }),"Decelerating entry");
            while(w.Entry.Solid.Kind!=Arrival.Ground && w.Tick<3600)
            {
                for(int j=0;j<16 && w.Entry.Solid.Kind!=Arrival.Ground;j++)
                {
                    game.AdvanceOne();
                    Require(w.Entry.Strikes.Count==0 && w.Waves.Mist.Clouds.Count==0,"Explosive dark flight");
                }
                if(lake && w.Entry.Crossed>0 && w.Entry.Solid.Kind!=Arrival.Ground)
                    yield return Shot($"Splash{w.Tick}");
                yield return null;
            }
            var c=lake ? w.Entry.Wet : w.Entry.Solid;
            Require(c.Kind==(lake ? Arrival.Water : Arrival.Ground) && c.Body.Primary,"Primary contact");
            Require(w.Entry.Solid.Body.Submerged==lake && w.Entry.Excavated==0,"Ordinary contact");
            Note($"stone {c.Kind} at={c.At:F2} speed={c.Body.Speed:F2} mass={c.Body.Mass:F2} energy={c.Body.Energy:F0} flashes={w.Entry.Strikes.Count}");
            long contact=w.Tick;
            foreach(int n in new[]{0,10,60})
            {
                yield return Until(contact+n);
                yield return Shot($"Contact{n}");
            }
        }

        IEnumerator Extreme(string scenario)
        {
            var w=game.World;
            var p=w.Settlement.Plots[0];
            bool flood=scenario=="flood",fault=scenario=="fault";
            if (fault) p=w.Basin.Lake;
            if (!flood && !fault) p=w.Forest.Focal?.Position ?? w.Basin.Grove;
            p.y=w.Basin.Sample(p).Level;
            game.Eye.SetView(p+new Vector3(-104,174,-163),p,65);
            void StartTool(Tool kind,float time)
            {
                var s=game.Input.For(kind);
                float radius=kind==Tool.Pour ? s.Min : s.Max;
                var request=new Intervention(kind,p,radius,s.PowerMax)
                    { Direction=Vector3.right,Duration=time };
                Require(w.Actions.Submit(request),"Extreme "+kind);
            }
            void StartEvent()
            {
                if (flood)
                {
                    StartTool(Tool.Rain,9);
                    StartTool(Tool.Pour,7);
                }
                else if(fault) StartTool(Tool.Quake,1.5f);
                else
                {
                    StartTool(Tool.Wind,8);
                    StartTool(Tool.Heat,2);
                }
            }
            yield return Measure(180,600,StartEvent);
            Note($"extreme {scenario} depth={w.Basin.Water.MaxDepth:F3} pour={w.Actions.WaterAdded:F1} rain={w.Weather.RainVolume:F1} burning={w.Thermal.Burning} pieces={w.Thermal.LitPieces}");
            if (fault) TreeCheck();
            if (flood) Require(w.Actions.WaterAdded>125900 && w.Weather.RainVolume>1000,"Flood volume");
            yield return Shot("After");
        }

        IEnumerator HotLake()
        {
            game.Clock.Pause(true);
            var w=game.World;
            var b=w.Basin;
            var p=b.Lake;
            var thermal=w.Thermal;
            game.Eye.SetView(p+new Vector3(22,14,-35),p,66);
            for(int i=0;i<3;i++)
                Require(w.Actions.Submit(new Intervention(Tool.Heat,p,29,4){Duration=4}),"Lake heating");
            var water=b.Water;
            int centre=Basin.Cell(p.x,p.z);
            float peak=0;
            foreach(int tick in new[]{60,210,260,310,372,420,480,540,660,840})
            {
                yield return Until(tick,12);
                float crest=0;
                for(int z=-36;z<=36;z++)
                for(int x=-36;x<=36;x++)
                {
                    int i=centre+x+z*Basin.Side;
                    if(water.Cells[i].Depth<2) continue;
                    float neighbours=.25f*(water.Surface(i+1)+water.Surface(i-1)+
                        water.Surface(i+Basin.Side)+water.Surface(i-Basin.Side));
                    crest=Mathf.Max(crest,water.Surface(i)-neighbours);
                }
                peak=Mathf.Max(crest,peak);
                Note($"hotLake tick={tick} vapour={thermal.Evaporated:F3}/{thermal.Condensed:F3} crest={crest:F4}");
                yield return Shot($"Boil{tick}");
            }
            Require(thermal.Evaporated>100 && thermal.Condensed>.98*thermal.Evaporated,"Condensation returned");
            Require(peak<.15f,"Localized spike after boiling");
        }

        // Use fixed views relative to the generated lake. Both sides of the
        // interface see the same completed tick, without replaying the run.
        IEnumerator WaterViews()
        {
            foreach (int seed in new[] { 1729,4283 })
            foreach (bool impact in new[] { false,true })
            {
                var options=WorldOptions.Default;
                options.Seed=seed;
                game.Generate(options);
                game.Clock.Pause(true);
                var w=game.World;
                var b=w.Basin;
                var p=b.Lake;
                int first=w.Pieces.Count;
                double initial=b.Water.Volume();
                Examples.Begin(game,impact ? Example.Entry : Example.Immersion);
                var ticks=impact ? new[] { 640,680,704,721,738,755,815 } : new[] { 53,57,60,64,68,77,92 };
                float crest=0;
                int submerged=0;
                foreach (int t in ticks)
                {
                    yield return Until(t,12);
                    if (impact)
                    {
                        for (int z=-32;z<=32;z++)
                        for (int x=-32;x<=32;x++)
                        {
                            if (x*x+z*z<100) continue;
                            int i=Basin.Cell(p.x+x,p.z+z);
                            if (b.Water.Cells[i].Depth>5) crest=Mathf.Max(crest,b.Water.Surface(i)-p.y);
                        }
                    }
                    var above=impact ? new Vector3(12,4.1f,-26) : new Vector3(-4.7f,1.16f,-4.2f);
                    var below=impact ? new Vector3(9,-3.7f,-23) : new Vector3(-3.7f,-1.7f,-3.8f);
                    var target=p+(impact ? new Vector3(4,.28f,-11) : new Vector3(-1.8f,.19f,0));
                    game.Eye.SetView(p+above,target,impact ? 57 : 48);
                    yield return Shot($"Bank{seed}_{t}");
                    game.Eye.SetView(p+below,target,impact ? 64 : 54);
                    yield return Shot($"Dive{seed}_{t}");
                    if (game.View.Submerged) submerged++;
                }
                double delta=b.Water.Volume()+w.Thermal.HeldWater-initial-b.SpringVolume-b.Water.BoundaryVolume
                    -w.Weather.RainVolume-w.Actions.WaterAdded;
                Note($"waterViews seed={seed} impact={impact} crest={crest:F3} dives={submerged} residual={delta:F4}m3");
                Require(submerged>0 && Mathf.Abs((float)delta)<.01f*initial,"Waterline and volume");
                if (impact) Require(w.Entry.Crossed>0 && crest>.1f,"Crest outside the impact");
                else Require(w.Pieces[first].Submerged>0,"Stone entered the lake");
            }
        }
    }
}
