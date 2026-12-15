using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    public sealed partial class Hearing
    {
        MixFrame Surroundings(Experiment w,Vector3 ear,Vector3 right)
        {
            var b=w.Basin;
            var weather=w.Weather;
            float wind=weather.WindAt(ear).magnitude;
            float air=Exp(-.000091f*Max(0,ear.y));
            float rain=weather.At(ear).w;
            float bore=0,nearest=0,pan=0,flow=0,shore=0,breaking=0,hot=0,crackle=0,firePan=0;
            float ground=Max(0,ear.y-b.Height(ear.x,ear.z));
            if (ear.y<260)
            {
                // Direction from the most audible patch, strength from the neighbourhood.
                for (int dz=-3;dz<=3;dz++)
                for (int dx=-3;dx<=3;dx++)
                {
                    float x=ear.x+dx*Abs(dx)*2.1f,z=ear.z+dz*Abs(dz)*2.1f;
                    if (!Basin.Contains(x,z)) continue;
                    int k=Basin.Cell(x,z);
                    var a=b.Water.Cells[k];
                    if (a.Depth<.018f) continue;
                    var delta=new Vector3(x,b.Water.Surface(k),z)-ear;
                    float distance=delta.magnitude;
                    float weight=1/(1+distance*.39f);
                    float current=Sqrt(a.X*a.X+a.Z*a.Z)/Max(.12f,a.Depth);
                    bore=Max(bore,Clamp01((current-1)*.21f)*Clamp01(a.Depth*.45f)/(1+.048f*distance));
                    current=Min(2,current);
                    float bubbles=w.Aeration.Foam[k];
                    float strength=weight*(current+.59f*bubbles+.12f);
                    breaking=Max(breaking,weight*bubbles*Min(1,.35f+current));
                    if (strength>nearest)
                    {
                        nearest=strength;
                        pan=DotTo(delta,right);
                    }
                    shore=Max(shore,weight);
                    flow=Max(flow,strength);
                }
                var heat=w.Thermal;
                for (int j=0;j<heat.Heated.Count;j++)
                {
                    var p=heat.Heated[j];
                    if (p.Removed || p.Heat.Flame<.01f) continue;
                    var d=(p.Support==Fixing.Rooted ? p.Origin : p.Position)-ear;
                    float amount=p.Heat.Flame*Min(4,p.Size.y)/(1+.086f*d.sqrMagnitude);
                    if (amount>crackle) { crackle=amount; firePan=DotTo(d,right); }
                    hot+=amount;
                }
                if (heat.Burning>0)
                {
                    var sources=heat.Emissive;
                    for (int j=0;j<sources.Length;j++)
                    {
                        int k=sources[j];
                        float flame=heat.FlameAt(k);
                        if (flame<.01f) continue;
                        var xy=Thermal.Location(k);
                        float range=(ear.x-xy.x)*(ear.x-xy.x)+(ear.z-xy.y)*(ear.z-xy.y);
                        if (range>3600) continue;
                        var d=heat.Position(k)-ear;
                        float amount=flame/(1+.19f*d.sqrMagnitude);
                        if (amount>crackle) { crackle=amount;firePan=DotTo(d,right); }
                        hot+=.32f*amount;
                    }
                }
            }
            float fire=1-Exp(-hot*.67f);
            float gust=Clamp01((wind-2)/25);
            float hush=Clamp01(1-rain*2.31f-.94f*gust-1.62f*fire)*Clamp01(w.Forest.Cover*2);
            float groundLevel=1/(1+.028f*ground);
            float sea=b.Shape.ThroughRiver ? Clamp01((b.Mouth.z-ear.z+6)*.033f)*groundLevel : 0;
            float slip=w.Slides.Audible(ear);
            var vent=w.Thermal;
            float lava=Min(1,Sqrt(vent.Rate)*.1f)*Clamp01((w.Seconds-vent.Opened)*2)*
                Clamp01(1+(vent.Closed-w.Seconds)*.34f)/(1+.012f*(vent.Vent-ear).magnitude);
            var sky=weather.State;
            float cyclone=sky.Rotation/110/(1+Vector2.Distance(sky.Eye,new Vector2(ear.x,ear.z))/Max(1,sky.Core*3));
            var incoming=w.VisibleSea;
            if (!Basin.Contains(ear.x,ear.z) && (incoming.A.Active || incoming.B.Active))
            {
                var here=new Unity.Mathematics.float2(ear.x,ear.z);
                bore=Clamp01((incoming.A.Level(here)+incoming.B.Level(here))*.09f)*
                    Clamp01((Max(shore,sea)+.04f)*2.3f)*groundLevel;
            }
            var mix=new MixFrame
            {
                Birds=.093f*hush*groundLevel,
                Stream=.39f*Clamp01(flow*.83f), Bank=.097f*shore,
                Rain=rain*.34f*groundLevel,
                Hearth=.88f*Clamp01(.95f*crackle+.43f*fire),
                Wind=(.038f+.41f*gust)*air,
                Surf=.47f*bore+.17f*sea+.41f*Clamp01(breaking)+.058f*shore*Min(1,wind*.133f),
                Roar=.76f*lava+.25f*fire+.68f*slip+.58f*cyclone,
                FlowPan=pan,FirePan=firePan
            };
            if (!underwater && weather.Roofs.Overhead(ear))
            {
                mix.Wind*=.24f;
                mix.Birds*=.47f;
                mix.Surf*=.46f;
                mix.Stream*=.45f;
                mix.Bank*=.57f;
                mix.Rain*=.43f;
                mix.Roof=rain*.335f;
            }
            if (underwater)
            {
                mix.Birds=mix.Hearth=0;
                mix.Stream*=.56f;
                mix.Wind*=.18f;
                mix.Dive=.25f;
            }
            return mix;
        }
    }
}
