using System.Collections;
using UnityEngine;

namespace EarthSandbox
{
    internal sealed partial class PlayerCheck
    {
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
