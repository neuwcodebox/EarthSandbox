using System.Collections.Generic;
using UnityEngine;
using Random = Unity.Mathematics.Random;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    // The incandescent head and the cooler material drawn up behind it
    // share a trajectory, including the wind recorded when the event began.
    internal readonly struct RisingHead
    {
        public readonly float Mix,Radius,Elapsed,Opacity,Heat,Pickup;
        public readonly Vector3 Centre;

        public RisingHead(in Signal e,float age)
        {
            float size=e.Radius;
            Mix=SmoothStep(0,1,size/130);
            Elapsed=Max(0,age)/(.42f+Mix*5.7f);
            // Only the lower part of the expanding cloud can entrain material.
            // Sample the original surface, before the bed or water moves.
            float gap=Max(0,e.At.y-e.Surface)/Max(.01f,size*.68f);
            Pickup=1-SmoothStep(0,1,gap);
            float lift=Sqrt(Max(0,age));
            float grow=Sqrt(1-Exp(-Max(0,age)*3.4f));
            float rise=size*(.35f*grow+.061f*lift+.73f*age/(age+6));
            Centre=e.At+Vector3.up*rise+Vector3.ClampMagnitude(e.Wind,17)*(.8f*age);
            Radius=size*(.135f+.46f*grow+.095f*lift);
            float cool=SmoothStep(0,1,(Elapsed-.54f)*.85f);
            float dilution=Lerp(.32f,1,Pickup);
            Opacity=Mix*Lerp(1,dilution,cool)*(1-SmoothStep(0,1,
                (age-(3+7*Pickup)*Mix)/(4+Mix*(10+9*Pickup))));
            Heat=1-SmoothStep(0,1,Elapsed*.83f);
        }
    }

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
                if (age<0) continue;
                bool under=e.Depth>.04f && e.At.y<e.Surface-.04f;
                if (submerged && !under || under && age>5.8f) continue;
                float d=Vector3.Distance(e.At,eye);
                if (d>400+28*e.Radius) continue;
                var r=new Random(unchecked((uint)(e.Sequence*937+3791))|1u);
                float detail=Clamp01((50+23*e.Radius)/(d+.3f));
                if (under) { Boil(e,age,detail,ref r); continue; }
                var head=new RisingHead(e,age);
                Updraft(e,head,age,detail);
                if (e.Kind!=Occurrence.AirFlash && e.Depth>.01f && age>4.8f) continue;
                if (e.Kind==Occurrence.AirFlash) Aloft(e,head,flow.Drift(e),age,detail,ref r);
                else
                {
                    var drift=flow.Drift(e);
                    if(age<8.6f) Ejecta(e,drift,age,detail,ref r);
                    if(e.Depth<.01f && e.Radius>2.4f) Column(e,head,drift,age,detail);
                }
            }
        }

        // Ascending parcels converge into a waist, spread below the head
        // and curl back on the outside of the rolling crown.
        void Updraft(in Signal e,in RisingHead head,float age,float detail)
        {
            // One finite packet per parcel. Late parcels start at the surface,
            // clear air leaves only the advecting cloud. Never recycle a trail.
            float opacity=head.Opacity*head.Pickup*Ease((head.Elapsed-.29f)*1.9f);
            if (opacity<.008f) return;
            float progress=age/(2.2f+8.1f*head.Mix);
            if (progress>=2.2f) return;
            var source=e.At;
            source.y=e.Surface;
            var random=new Random(unchecked((uint)(e.Sequence*4123+131))|1u);
            int n=32+(int)(detail*65);
            var colour=Color32.Lerp(new Color32(73,57,48,255),new Color32(193,202,207,255),
                Ease(e.Depth*4));
            for (int j=0;j<n && !Limited;j++)
            {
                float seed=random.NextFloat(),scatter=random.NextFloat(.06f,.24f);
                float u=progress*(.85f+scatter)-seed*(.32f+.52f*head.Pickup);
                float a=opacity*Ease(u*5)*Ease((1-u)*3.6f);
                if (a<.006f) continue;
                float angle=j*2.39996f+age*.21f+u;
                float spread=scatter*(1+2.8f*(u-.36f)*(u-.36f));
                var p=Vector3.Lerp(source,head.Centre,u*.91f);
                p+=Direction(angle)*spread*head.Radius;
                float width=head.Radius*(.12f+.19f*seed+.2f*Abs(u-.48f));
                Cloud(Medium.Billow,p,width,Alpha(colour,.69f*a),seed*15+u*.57f);
            }
        }

        // The water pocket, rising bubbles and wet crown share the same origin.
        // A submerged viewer sees the aerated column rather than a dry flame.
        void Boil(in Signal e,float t,float detail,ref Random rand)
        {
            float depth=e.Surface-e.At.y;
            float span=Min(28,e.Radius)/(1+.048f*depth);
            float reach=span*(1-Exp(-t*5));
            int n=(int)((submerged ? 540 : 232)*detail)+60;
            for(int k=0;k<n && !Limited;k++)
            {
                float u=rand.NextFloat(), v=rand.NextFloat();
                var radial=Direction(k*2.4f+u*.83f);
                float seed=rand.NextFloat();
                if(submerged)
                {
                    // Rolling, aerated water extends beyond the bright pocket.
                    // The thin bubbles in front break up its silhouette.
                    if (k%6==1)
                    {
                        float sweep=6.28f*v+t*(1.8f+.63f*seed);
                        float pocket=Min(depth*.76f,reach*.39f);
                        var froth=e.At+radial*(pocket*(1.12f+.38f*Cos(sweep)+u*.49f))+
                            Vector3.up*(pocket*(.23f+Sin(sweep)*.55f)+t*(.85f+seed));
                        float density=Ease(t*16)*(1-Ease(t/4.3f))*Ease(e.Surface-froth.y);
                        if (froth.y>e.Surface-e.Depth && density>0)
                            Cloud(Medium.Spray,froth,.26f+pocket*(.43f+.46f*seed),Alpha(foam,density*.55f),seed+t*.24f);
                    }
                    float lift=t*(.94f+seed*1.72f)+reach*(.43f*v-.11f);
                    var p=e.At+radial*(reach*Sqrt(u)*.54f)+Vector3.up*lift;
                    p.y+=Sin(k*.39f+t*2)*.24f;
                    if (p.y>=e.Surface || p.y<e.Surface-e.Depth) continue;
                    float fade=Ease(t*21)*(1-Ease(t/5.8f))*Ease(e.Surface-p.y);
                    Cloud(k%5==0 ? Medium.Silt : Medium.Bubble,p,
                        k%5==0 ? .35f+reach*.087f : .029f+v*v*.151f,
                        Alpha(k%5==0 ? new Color32(144,191,188,255) : foam,fade*.77f),seed+t*.12f);
                    continue;
                }
                float a=t-.013f*depth-u*.17f;
                if (a<0) continue;
                // Group droplets in jets with coherent radial motion. Large
                // drops fall out first, leaving a windblown veil overhead.
                float tipAngle=(k%17)*2.399963f+e.Sequence*.71f;
                float plume=.5f+.5f*Sin(tipAngle*3.7f+e.Sequence*.47f);
                float speed=(1.7f+Sqrt(span)*8.6f)*(.42f+v*.52f+plume*.32f);
                float loft=speed*a/(1+a*.39f)-4.905f*a*a;
                if (loft<0) continue;
                radial=Direction(tipAngle+.27f*(seed-.5f)+.032f*a);
                var tip=e.At+radial*(reach*(.10f+u*.48f)+a*(1+plume)*3.8f)+e.Wind*(a*.23f);
                tip.y=e.Surface+loft;
                float weight=(1-Ease(t/5.8f))*Ease(loft);
                Cloud(Medium.Spray,tip,(.33f+span*.129f)*(.5f+seed)*(.71f+.49f*t),
                    Alpha(spray,.73f*weight),seed+.23f*a);
                var motion=radial*(3.8f+plume*3.8f)+Vector3.up*(speed/(1+.39f*a)/(1+.39f*a)-9.81f*a);
                Streak(Medium.Droplet,tip,motion,.051f,Alpha(foam,weight),seed,.039f);
                if (k%3==0 && a<2.17f)
                {
                    var finger=tip+radial*(a*(2+seed*3));
                    Streak(Medium.Spray,finger,motion,(.08f+.017f*span)*(.74f+seed),
                        Alpha(spray,weight*.83f*(1-Ease(a/2.17f))),seed,.16f);
                }
            }
        }

        // The low, fast skirt entrains soil while the much slower head
        // overturns and draws material up the stem. Keep parcels attached
        // to the moving plume across detail changes.
        void Column(in Signal e,in RisingHead head,Vector3 drift,float t,float detail)
        {
            var rand=new Random(unchecked((uint)(e.Sequence*7477+1283))|1u);
            float scale=Min(126,e.Radius)-.34f*Clamp(e.Radius-84,0,42);
            float life=Min(17,7+1.73f*Sqrt(scale));
            if (t>=life) return;
            float age=t/life;
            float join=SmoothStep(0,1,scale/58);
            float rise=Lerp(Sqrt(scale)*t*(1.17f+14.7f/(1+.57f*t)),head.Centre.y-e.At.y,join);
            float swell=1-Exp(-t*5.3f);
            float opacity=Ease(t*7.2f)*(1-Ease((age-.27f)*1.37f))*(1-.9f*head.Mix)*(1-join*head.Heat*.97f);
            float spin=2.4f*t/(1+.32f*t);
            float baseAngle=e.Sequence*1.723f;
            int n=26+(int)(46*detail);
            for(int j=0;j<n && !Limited;j++)
            {
                float seed=rand.NextFloat(), r=rand.NextFloat();
                float theta=baseAngle+j*2.4f+seed*.31f;
                var radial=Direction(theta);
                bool cap=j%4!=0;
                float curl=spin+6.28f*r;
                float bulge=.91f+.16f*Sin(theta*3+1)+.12f*Sin(theta*7);
                float height=cap ? .94f+.17f*Sin(curl)+.18f*seed : .09f+.8f*seed;
                float ring=cap ? (.53f+.24f*Cos(curl)+.17f*seed)*bulge : .08f+.22f*r;
                var offset=head.Centre-e.At;
                offset.y=0;
                var p=e.At+Vector3.up*(rise*height)+radial*(scale*swell*ring*(1+1.47f*age))
                    +Vector3.Lerp(drift*(.19f+height*.62f),offset*height,join);
                float width=(.28f+seed*.25f+age*.49f)*scale*swell;
                byte c=(byte)(49+r*43+age*65+height*19);
                // Soot entrained around a hot core cools into brown dust.
                float warmth=(1-Ease(t*.94f))*(.5f+.5f*seed);
                var col=new Color32((byte)(c+22+warmth*44),(byte)(c*(1-.41f*warmth)),
                    (byte)((c-12)*(1-.54f*warmth)),255);
                Cloud(Medium.Billow,p,width,Alpha(col,opacity*(cap ? .88f : .62f)),seed*9+spin*.079f);
            }

            if(t>6) return;
            rand=new Random(unchecked((uint)(e.Sequence*3791+937))|1u);
            float advance=t/(.28f+.68f*t);
            float fade=Ease(t*8)*(1-Ease((t-.75f)/5.25f));
            for(int j=0;j<n && !Limited;j++)
            {
                float angle=baseAngle+j*2.4f;
                float s=rand.NextFloat(),r=rand.NextFloat();
                float spread=scale*advance*(1.26f+.46f*r+.22f*Cos(5*angle)+.16f*Sin(3*angle));
                var p=e.At+Direction(angle)*spread+drift*.38f+Vector3.up*(.16f*spread*s);
                float width=scale*swell*(.18f+.28f*s+.076f*t);
                Quad(Medium.Billow,p,right*width,up*(width*.72f),
                    Alpha(new Color32(161,136,111,255),fade*(.31f+.42f*r)),r*11+advance*.23f);
            }
        }

        // Curl a rising volume of hot air into drifting lobes. In open air
        // there is no column of soil or spray erupting from the flash itself.
        void Aloft(in Signal e,in RisingHead head,Vector3 drift,float age,float detail,ref Random random)
        {
            float size=e.Radius;
            float join=SmoothStep(0,1,size/58);
            float life=(3.8f+Sqrt(size)*1.21f)*Lerp(.75f,1,head.Pickup);
            if (age>life) return;
            float f=age/life;
            float growth=Sqrt(1-Exp(-age*3.7f));
            int number=24+(int)(detail*Min(164,size*6));
            float arc=age*2.3f/(1+age*.47f);
            float lift=age*(.22f+1.96f/(1+age*.81f));
            float opacity=Lerp(.64f,1,head.Pickup)*(1-.88f*head.Mix)*(1-head.Heat*join*.97f);
            float flash=.45f+.025f*size;
            for (int k=0;k<number && !Limited;k++)
            {
                float phase=random.NextFloat();
                float theta=k*2.4f+.34f*phase;
                var radial=Direction(theta);
                float a=random.NextFloat(-PI,PI)+arc;
                float r=random.NextFloat(.13f,.41f);
                float d=(.52f+r*Cos(a))*(.78f+.4f*phase);
                float y=r*Sin(a)+lift*(.38f+.54f*phase);
                var centre=e.At+drift*(.34f+.54f*f)+size*growth*(radial*d+Vector3.up*y);
                centre=Vector3.Lerp(centre,head.Centre+head.Radius*(radial*d+Vector3.up*(r*Sin(a))),join);
                float width=size*growth*(.09f+phase*.17f+.39f*f);
                float fade=Ease(age*7)*(1-Ease(f))*(1-Ease(f*1.34f-phase));
                byte c=(byte)(74+phase*57+f*29);
                Cloud(Medium.Billow,centre,width,Alpha(new Color32(c,(byte)(c-5),(byte)(c-9),255),
                    fade*.68f*Ease(age/flash*1.85f)*opacity),phase+arc*.13f);
                if (age>flash || k%3!=0) continue;
                var v=radial+(phase-.47f)*Vector3.up;
                var spark=e.At+v*(size*growth*(.35f+1.25f*phase))-Vector3.up*(age*age*3.8f);
                Streak(Medium.Spark,spark,v*size,.007f*size,
                    Alpha(new Color32(255,142,49,255),.9f*(1-Ease(age/flash))),phase,.029f);
            }
        }

        // Large blocks and water volume are advanced by the simulation. This represents
        // the unresolved spray and fines between them, including cooling incandescent grains.
        void Ejecta(in Signal e,Vector3 travel,float age,float detail,ref Random random)
        {
            bool wet=e.Depth>.01f;
            var wind=travel/Max(age,.016f);
            float scale=Min(28,e.Radius)+.29f*Clamp(e.Radius-28,0,161);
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
                speed*=strength*fan*drive*(wet ? 1.78f : 1.47f);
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
