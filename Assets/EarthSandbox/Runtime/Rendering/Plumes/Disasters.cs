using UnityEngine;
using static EarthSandbox.ParticleBatch;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    sealed partial class Traces
    {
        // Use local trail history, independent of visibility. Keep the
        // number of puffs and airborne fragments off the rigid body solver.
        void Fountain(Experiment w)
        {
            var source=w.Thermal;
            // Only the coarse packets hold volume. Smaller incandescent
            // fragments reveal their motion and break up on the same impact.
            foreach (var c in source.Flight)
            {
                float age=w.ScreenTime-c.Born;
                if (age<0 || Limited) continue;
                var p=c.At(age);
                var velocity=c.Velocity-Vector3.up*(age*9.81f);
                float size=.13f+.64f*Pow(c.Volume,.333f);
                batch.Streak(Medium.Spatter,p,velocity,size,new Color32(255,165,55,255),c.Seed,.021f);
                for(int j=0;j<3;j++)
                {
                    var q=p+Direction(j*2.094f+c.Seed*19)*(size*(1.1f+j*.56f));
                    q.y+=size*Sin(c.Seed*34+j*5)*2;
                    batch.Streak(Medium.Ember,q,velocity,size*.21f,new Color32(255,87,27,245),c.Seed,.013f);
                }
            }
            for (int i=0;i<Min(source.Spatter.Length,source.Impacts) && !Limited;i++)
            {
                var hit=source.Spatter[i];
                float age=w.ScreenTime-hit.Time;
                if (age<0 || age>1.24f) continue;
                float size=Pow(hit.Volume,.333f);
                if (hit.Wet)
                {
                    var p=hit.Point+Vector3.up*(age*3.4f);
                    batch.Cloud(Medium.Steam,p,(age*4+1)*size,Alpha(Color.white,Ease(1-age)),hit.Seed);
                    continue;
                }
                for (int j=0;j<8;j++)
                {
                    float seed=Repeat(hit.Seed+.38196f*j,1);
                    var v=Direction(j*2.4f+hit.Seed*39)*(1.6f+3*seed)+Vector3.up*(2+4*seed);
                    v+=Vector3.ProjectOnPlane(hit.Velocity,Vector3.up)*.56f;
                    var p=hit.Point+v*age-Vector3.up*(age*age*4.905f);
                    if (p.y<w.Basin.Height(p.x,p.z)) continue;
                    batch.Streak(Medium.Ember,p,v-Vector3.up*(9.81f*age),size*(.055f+.15f*seed),
                        Alpha(new Color32(255,124,45,255),Ease(1.42f-age*1.34f)),seed,.034f);
                }
            }
            float time=w.ScreenTime-source.Opened,span=source.Closed-source.Opened;
            if (time<=0 || time>span+20 || source.Rate<=0) return;
            var rng=Unity.Mathematics.Random.CreateFromIndex((uint)Basin.Cell(source.Vent.x,source.Vent.z));
            var wind=w.Weather.WindAt(source.Vent);
            float width=source.Width,scale=Clamp(Pow(source.Rate/48,.33f),.38f,1.9f);
            var lake=w.Basin.Sample(source.Vent);
            float top=Sqrt(19.62f*source.Jet);
            // Connected incandescent jets, widening and fragmenting on ascent.
            for (int i=0;i<270 && !Limited;i++)
            {
                float seed=rng.NextFloat(),life=top*.113f;
                float age=Repeat(time+seed*life,life),birth=time-age;
                // Keep the random stream fixed when adjacent particles are
                // born or retire. Otherwise the whole plume jumps at once.
                float lift=rng.NextFloat(),spread=rng.NextFloat(),fan=rng.NextFloat();
                if (birth<0 || birth>=span) continue;
                float air=source.DryAt(birth);
                float u=age/life,pulse=Thermal.Pulse(birth);
                float launch=top*Sqrt(air)*(.54f+.46f*pulse)*(.82f+.18f*lift);
                var side=Direction(i*2.4f+Sin(birth*3)*.43f);
                float cone=width*(.09f+.42f*spread)+age*(.24f+1.44f*fan);
                if (air<.003f) continue;
                var p=source.Vent+side*cone+wind*(age*.12f);
                p.y+=age*(launch-4.905f*age);
                float size=Min(6,width*.236f+scale*.92f)*(.76f+seed*.55f)*(1-u*.64f);
                var v=Vector3.up*(launch-9.81f*age)+side*1.23f;
                batch.Streak(Medium.Spatter,p,v,size,
                    Alpha(new Color32(255,139,52,255),air*Ease((1-u)*3)),seed,.054f);
            }
            // Fine, cooler tephra rises with gas instead of falling as lava.
            for(int i=0;i<158 && !Limited;i++)
            {
                float seed=rng.NextFloat(),age=Repeat(time+seed*13,13);
                if (age>time || time-age>span) continue;
                var p=source.Vent+wind*(age*.74f)+Direction(i*2.4f)*(width*.72f+age*2);
                p.y+=age*(.45f*top+3)*(1-age*.052f);
                batch.Streak(Medium.Chip,p,wind,scale*(.12f+.38f*seed),
                    Alpha(new Color32(49,42,39,255),source.DryAt(time-age)*Ease((13-age)*.36f)),seed);
            }
            rng=Unity.Mathematics.Random.CreateFromIndex(122);
            for (int i=0;i<96 && !Limited;i++)
            {
                float seed=rng.NextFloat();
                float age=Repeat(time+seed*20,20);
                float birth=time-age;
                if (birth<0 || birth>=span) continue;
                float size=(width*1.53f+age*3.97f)*(.75f+.64f*Repeat(i*.619f,1));
                var p=source.Vent+wind*(age*.83f)+Direction(i*2.4f)*size*.55f;
                p.y=lake.Level+age*(5+1.28f*Sqrt(source.Jet))*(.83f+.36f*seed);
                float air=source.DryAt(birth);
                batch.Cloud(Medium.Billow,p,size,Alpha(new Color32(111,97,89,246),
                    air*.32f*Ease(age*.27f)*Ease((20-age)*.14f)),seed);
                float steam=(1-air)/(1+.17f*lake.Depth);
                p.y=lake.Level+age*3.16f;
                batch.Cloud(Medium.Steam,p,size*.71f,Alpha(new Color32(209,223,227,255),
                    steam*.48f*Ease(age*1.3f)*Ease((9-age)*.22f)),seed);
            }
        }

        // Turbid plumes follow the rising bed and the local current. No
        // dependency on the number of physics steps per rendered frame.
        void Submarine(Experiment w)
        {
            var v=w.Thermal;
            float t=w.ScreenTime-v.Opened;
            if (v.Rate<=0 || t<0 || w.ScreenTime>v.Closed+9) return;
            var water=w.Basin.Sample(v.Vent);
            if (water.Depth<.035f) return;
            var rng=Unity.Mathematics.Random.CreateFromIndex((uint)Basin.Cell(v.Vent.x,v.Vent.z));
            float fade=Ease(t*1.4f)*Ease((v.Closed+7-w.ScreenTime)*.24f)*Ease(water.Depth*.9f);
            float activity=Clamp(Sqrt(v.Rate/32),.25f,1.5f);
            for (int j=0;j<320 && !Limited;j++)
            {
                float seed=rng.NextFloat(),angle=rng.NextFloat()*2*PI;
                float age=Repeat(t+seed*8,8);
                float speed=.93f+1.95f*rng.NextFloat(),offset=rng.NextFloat(.09f,.84f);
                if (age>t || w.ScreenTime-age>v.Closed) continue;
                float rise=age*speed;
                var p=v.Vent+Direction(angle)*(v.Width*offset);
                p.y=w.Basin.Height(p.x,p.z);
                p+=Vector3.ClampMagnitude(water.Current,2)*(age*.34f)
                    +Direction(angle+age*1.72f)*(.14f+.17f*age)+Vector3.up*rise;
                float alpha=fade*Ease(rise*3)*Ease((water.Level-p.y)*3)*Ease(8-age);
                if (alpha<=.002f) continue;
                if (j%5==0)
                    batch.Cloud(Medium.Silt,p,(.57f+rise*.22f)*activity,
                        Alpha(new Color32(108,108,99,255),alpha*.61f),seed);
                else
                    batch.Cloud(Medium.Bubble,p,(.023f+.073f*seed)*activity,
                        Alpha(new Color32(175,222,238,255),alpha*.89f),seed);
            }
        }

        // Sample converging currents beyond the close-up droplet simulation.
        void Spray(Experiment w)
        {
            const int n=Basin.Side,r=Basin.Radius;
            var cells=w.Surface.DrawCells;
            var bed=w.Basin.Water.Bed;
            float now=w.ScreenTime;
            int end=batch.Quads+830;
            for (int z=3;z<n-2 && !Limited && batch.Quads<end;z+=6)
            for (int x=3;x<n-2;x+=6)
            {
                int k=z*n+x;
                var c=cells[k];
                if (c.Depth<.37f) continue;
                float rise=cells[k-1].X+cells[k-n].Z-c.X-c.Z;
                if (rise<.48f || w.Surface.DrawFoam[k]<.055f) continue;
                var p=new Vector3(x-r,c.Depth+bed[k],z-r);
                if (Vector3.Dot(forward,p-eye)<0 || (p-eye).sqrMagnitude>520*520) continue;
                var flow=new Vector3(c.X+cells[k-1].X,0,c.Z+cells[k-n].Z)*(.5f/c.Depth);
                float shear=Min(1,flow.magnitude*.26f);
                float intensity=Ease((rise-.48f)*.35f)*shear*Ease(w.Surface.DrawFoam[k]*1.25f);
                if (intensity<.04f) continue;
                float seed=Repeat(k*.02741f,1);
                float age=Repeat(now*.86f+seed,1);
                var q=p+flow*(age*.47f)+Direction(k)*(seed*2);
                float size=(1.2f+age*2.4f+seed*2)*shear;
                q.y+=age*(1-age)*size*1.42f;
                batch.Cloud(Medium.Spray,q,size,Alpha(new Color32(218,233,239,255),
                    .67f*intensity*Ease(age*5)*Ease(5-5*age)),seed);
            }
        }

        void Disasters(Experiment w)
        {
            var slide=w.Slides;
            float time=w.ScreenTime;
            for (int j=0;j<slide.Used && !Limited;j++)
            {
                var puff=slide.Dust[j];
                float t=time-puff.Born;
                if (t<0 || t>6 || puff.Wet!=submerged) continue;
                float f=t/6;
                var centre=puff.Point+puff.Drift*(t/(1+t*.53f))+Vector3.up*(t*(1.4f+.2f*puff.Width));
                float size=puff.Width*(.61f+1.04f*Sqrt(f));
                if (Vector3.Dot(centre-eye,forward)<-size || (centre-eye).sqrMagnitude<size*size*.23f) continue;
                var colour=puff.Wet ? new Color32(146,112,78,255) : new Color32(167,131,95,255);
                batch.Cloud(puff.Wet ? Medium.Silt : Medium.Dust,centre,size,
                    Alpha(colour,(puff.Wet ? .58f : .205f)*Ease(1-f)*Ease(t*6)),puff.Seed);
            }
            if (submerged) { Submarine(w); return; }
            Fountain(w);
            if (w.VisibleSea.A.Active || w.VisibleSea.B.Active) Spray(w);
            foreach (var lobe in slide.Flow)
            {
                if (!lobe.Loose || lobe.Wet || Limited) continue;
                var rand=Unity.Mathematics.Random.CreateFromIndex((uint)lobe.Serial);
                var at=lobe.Point-lobe.Velocity*(w.Motion.Back*SimulationClock.StepSeconds);
                for (int j=0;j<7;j++)
                {
                    float seed=rand.NextFloat(),age=Repeat(time*1.85f+seed,1);
                    var p=at+Direction(seed*6.28f)*lobe.Width*rand.NextFloat(.12f,.92f);
                    p+=lobe.Velocity*((age-.5f)*.15f);
                    p.y+=age*(1-age)*Min(10,lobe.Speed*.39f);
                    float size=Min(.45f,lobe.Width*.061f)*(.3f+seed)*Ease(1-age);
                    batch.Streak(Medium.Chip,p,lobe.Velocity,size,new Color32(114,85,58,245),seed);
                }
            }

            Funnel(w,time);
        }

        void Funnel(Experiment w,float time)
        {
            var weather=w.Weather;
            var s=weather.State;
            float power=s.Rotation;
            if (power>0 && !Limited)
            {
                var foot=new Vector3(s.Eye.x,0,s.Eye.y);
                foot.y=w.Basin.Sample(foot).Level;
                float r=s.Core,top=Min(391,125+r*3.2f);
                float growth=power/s.Spin,phase=time*Min(3.4f,s.Spin/r);
                var drift=new Vector3(s.Background.x,0,s.Background.y)*2.6f-new Vector3(s.Track.x,0,s.Track.y)*2;
                Vector3 Axis(float h) => foot+Vector3.up*(h*top)+drift*h+
                    Direction(h*7+time*.57f)*(r*h*.29f)+Direction(time*.88f+h*13)*(r*h*(1-h)*.26f);
                float Width(float h) => (2+r*(.34f+.24f*h+1.09f*h*h*h))*(.56f+.44f*growth);
                // Join a ragged cloud base to two nested, sheared curtains.
                var random=Unity.Mathematics.Random.CreateFromIndex((uint)w.Basin.Shape.Options.Seed);
                for(int i=0;i<42 && !Limited;i++)
                {
                    float seed=random.NextFloat(),size=Width(1)*(.68f+seed*.39f);
                    var p=Axis(1)+Direction(i*2.4f+phase*.096f)*(size*1.96f*seed);
                    p.y+=size*random.NextFloat(-.11f,.3f);
                    batch.Quad(Medium.Billow,p,right*size,up*(size*.42f),
                        Alpha(new Color32(113,126,138,255),growth*(.66f-.4f*seed)),seed);
                }
                const int sides=24,layers=24;
                for (int k=0;k<2;k++)
                {
                    for (int j=0;j<=layers;j++)
                    {
                        float h=j/(float)layers;
                        var axis=Axis(h);
                        float width=Width(h)*(1.02f+.34f*k);
                        for (int i=0;i<sides;i++)
                        {
                            float a=i*(2*PI/sides);
                            float curl=a+phase*.49f-h*5;
                            var p=axis+Direction(a)*width*(1+.048f*Sin(3*curl)+.037f*Sin(5*curl+h*16));
                            p.y-=Max(3,r*.14f)*(1-h)*(1-h);
                            rings[(j%2)*sides+i]=p;
                        }
                        if (j==0) continue;
                        for(int i=0;i<sides;i++)
                        {
                            int n=(i+1)%sides,b=(j%2)*sides,a=sides-b;
                            batch.Segment(Medium.Funnel,rings[a+i],rings[a+n],rings[b+n],rings[b+i],
                                i/(float)sides,1f/sides,h-1f/layers,1f/layers,
                                Alpha(new Color32(92,106,117,255),growth*(k==0 ? .97f : .49f)),
                                phase*(.68f-.14f*k)+k*3);
                        }
                    }
                }
                // Separate strands rotate faster at the foot.
                for(int i=0;i<154 && !Limited;i++)
                {
                    float seed=random.NextFloat(),h=Repeat(seed+time*.078f,1);
                    float width=Width(h);
                    var p=Axis(h)+Direction(phase*(.61f+.15f*seed)-6*h+i*2.4f)*(width*random.NextFloat(.8f,1.38f));
                    float size=width*(.34f+seed*.35f);
                    float fade=growth*Ease(7*h)*Ease((1-h)*7)*Clamp01((p-eye).magnitude/size);
                    batch.Quad(Medium.Billow,p,right*(size*1.19f),up*(size*.62f),
                        Alpha(new Color32(61,72,79,255),fade*.28f),seed);
                }
            }
            // A packet travels with the core, then loses angular speed and
            // fans out. Its material and lifetime survive crossing the shore.
            for (int i=0;i<weather.LiftCount && !Limited;i++)
            {
                var q=weather.Skirt[i];
                float age=time-q.Born,life=(q.Wet ? 2.12f : 3.02f)+q.Seed*1.04f;
                float u=age/life;
                if (u<0 || u>=1) continue;
                float a=q.Angle+age*q.Spin/(1+.54f*u);
                float radius=q.Radius*(1-.29f*Sin(3.8f*u)+.26f*u*u);
                var p=q.Origin-Direction(q.Angle)*q.Radius+Direction(a)*radius+q.Drift*(age*(1-.32f*u));
                p.y+=q.Speed*(.073f+q.Seed*.127f)*age*(1-.46f*u);
                float fade=Ease(age*5)*Ease((1-u)*1.9f)*Clamp01(q.Speed/56);
                float size=(2+q.Radius*.245f)*(1+u)*(.54f+.67f*q.Seed);
                if (Vector3.Dot(p-eye,forward)<-size) continue;
                var colour=q.Wet ? new Color32(192,212,221,255) : new Color32(142,103,71,255);
                if (i%3!=0)
                    batch.Cloud(q.Wet ? Medium.Spray : Medium.Dust,p,size,
                        Alpha(colour,fade*.86f*Clamp01((p-eye).magnitude/size)),q.Seed);
                else
                    batch.Streak(q.Wet ? Medium.Droplet : Medium.Chip,p,Direction(a+1.57f)*(q.Speed*.67f),
                        .08f+.31f*q.Seed,Alpha(q.Wet ? colour : new Color32(67,51,33,255),fade),q.Seed);
            }
        }
        readonly Vector3[] rings=new Vector3[48];
    }
}
