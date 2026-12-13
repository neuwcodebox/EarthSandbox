using System.Collections.Generic;
using UnityEngine;
using Random = Unity.Mathematics.Random;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    internal partial struct ParticleBatch
    {
        internal void Impacts(IReadOnlyList<Signal> strikes)
        {
            if (strikes.Count==0) return;
            jets.Clear();
            for (int i=strikes.Count-1;i>=0;i--) jets.Add(strikes[i]);
            impacts=true;
            RunSources();
            impacts=false;
        }

        void Sheets()
        {
            for (int i=0;i<jets.Length && Quads<Capacity/3;i++)
            {
                var e=jets[i];
                float age=now-e.Time;
                if (age<0 || e.Depth>.01f && age>3.6f) continue;
                float d=Vector3.Distance(e.At,eye);
                if (d>400+28*e.Radius) continue;
                var r=new Random(unchecked((uint)(e.Sequence*937+3791))|1u);
                Ejecta(e,flow.Drift(e),age,Clamp01((50+23*e.Radius)/(d+.3f)),ref r);
            }
        }

        // Large blocks and water volume are advanced by the simulation. This represents
        // the unresolved spray and fines between them, including cooling incandescent grains.
        void Ejecta(in Signal e,Vector3 travel,float age,float detail,ref Random random)
        {
            bool wet=e.Depth>.01f;
            var wind=travel/Max(age,.016f);
            float scale=Min(28,e.Radius);
            float size=Clamp01(scale*.124f);
            float strength=Sqrt(scale*Gravity);
            Vector3 downrange=e.Motion.normalized;
            downrange.y=0;
            float theta=random.NextFloat(-PI,PI);
            int rays=(int)(13+29*size);
            int n=(int)(size*detail*498)+57;
            for (int k=0;k<n && !Limited;k++)
            {
                float phase=random.NextFloat();
                float r=random.NextFloat(.09f,1);
                float angle=theta+2*PI*(k%rays)/rays;
                float fan=.65f+.23f*Sin(5*angle+theta)+.18f*Cos(7*angle+3.53f*theta);
                var around=Direction(angle+phase*.29f);
                var origin=e.At+around*(scale*r*(wet ? .27f : .65f));
                float drive=random.NextFloat(.38f,1.17f);
                float height=random.NextFloat(.57f,1.6f);
                float t=age-r*r*Min(.23f,scale*.013f)-phase*.056f;
                float length=random.NextFloat(.14f,.64f);
                float spin=random.NextFloat();
                if (t<0) continue;
                float u=t/(1+t*(.17f+r*.3f));
                var speed=around*(.66f+r*1.27f)+downrange*.82f+Vector3.up*(height+(1-r)*1.6f);
                speed*=strength*fan*drive*(wet ? 1.53f : 1.26f);
                float life=(wet ? 3.3f : 8.6f)*(.53f+phase*.47f);
                float fraction=t/life;
                if (fraction>=1) continue;
                if (k%4==0)
                {
                    // The cloud decelerates while its base travels along the moving face.
                    float span=t/(1+.815f*t);
                    var p=origin+speed*span+wind*(t-span)*(.53f+.25f*spin);
                    p.y+=t*(wet ? 1.57f : .56f)-.45f*span*span;
                    float width=(.05f+Sqrt(t)*.61f)*length*scale;
                    var fade=.79f*Ease(t*13)*(1-Ease(fraction));
                    Color32 colour=wet ? new Color32(219,234,238,255) :
                        spin>.33f ? new Color32(117,95,76,255) : new Color32(76,69,66,255);
                    Cloud(wet ? Medium.Steam : Medium.Dust,p,width,Alpha(colour,fade),phase+span*.24f);
                }

                var pos=origin+speed*u-Vector3.up*(4.905f*t*t);
                if (pos.y<e.At.y-.28f*scale) continue;
                var v=speed*(1-.39f*u)-Vector3.up*(Gravity*t);
                float width0=scale*(.0021f+.0083f*length);
                float opacity=1-Ease(fraction);
                if (wet)
                {
                    Streak(Medium.Droplet,pos,v,width0*.52f,Alpha(foam,opacity*.91f),spin,.017f);
                    float radius=(.021f+.23f*length)*scale*(.21f+Sqrt(t));
                    Cloud(Medium.Spray,pos,radius,Alpha(spray,opacity*.82f),phase+.21f*t);
                }
                else
                {
                    bool hot=phase>.78f && t<spin*.73f+.31f;
                    var tint=hot ? new Color32(255,99,23,255) : loam;
                    Streak(hot ? Medium.Spark : Medium.Chip,pos,v,width0*(hot ? .54f : 1),
                        Alpha(tint,opacity),spin,.012f);
                    if (k%3==0 && t<3)
                        Cloud(Medium.Dust,pos,width0*(4+t*7),Alpha(sand,.54f*opacity),spin);
                }
            }
        }
    }
}
