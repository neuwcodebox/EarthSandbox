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
            float time=w.ScreenTime-source.Opened,span=source.Closed-source.Opened;
            if (time<=0 || time>span+20 || source.Rate<=0) return;
            var rng=Unity.Mathematics.Random.CreateFromIndex((uint)Basin.Cell(source.Vent.x,source.Vent.z));
            var wind=w.Weather.WindAt(source.Vent);
            float width=source.Width,scale=Clamp(Pow(source.Rate/48,.33f),.38f,1.9f);
            var lake=w.Basin.Sample(source.Vent);
            bool wet=lake.Depth>.25f;
            // A dense ascending core breaks into slower ballistic clots.
            float top=Sqrt(19.62f*source.Jet);
            for (int i=0;i<158 && !Limited;i++)
            {
                float seed=Repeat(i*.74939f,1);
                float age=Repeat(time+seed*top*.063f,top*.063f);
                if (age>time || time-age>span) continue;
                float u=age/(top*.063f);
                var side=Direction(i*2.4f);
                float pulse=.72f+.16f*Repeat(i*.377f,1)+.05f*Sin((time-age)*4);
                var p=source.Vent+side*width*(.1f+.34f*Repeat(i*.351f,1)+u*.32f)+wind*(age*.16f);
                p.y+=age*(top*pulse-4.905f*age);
                var tint=Color32.Lerp(new Color32(255,201,67,240),new Color32(255,66,14,200),u);
                batch.Streak(Medium.Ember,p,Vector3.up*top,scale*(1.13f+seed)*Ease((1-u)*2),
                    Alpha(tint,Ease((1-u)*2)),seed,.094f);
            }
            for (int i=0;i<440 && !Limited;i++)
            {
                float seed=rng.NextFloat();
                float rise=Sqrt(19.62f*source.Jet)*(.36f+seed*.64f);
                float flight=rise/4.905f;
                float age=Repeat(time+rng.NextFloat()*flight,flight);
                float birth=time-age;
                var sample=rng.NextFloat4();
                if (birth<0 || birth>=span) continue;
                float angle=sample.x*6.283f;
                var radial=Direction(angle);
                float pulse=.87f+.08f*Sin(4*birth)+.05f*Sin(1.85f*birth);
                var motion=radial*(rise*Lerp(.018f,.18f,sample.y))+.27f*wind;
                var p=source.Vent+radial*(width*sample.z*.69f)+motion*age;
                p.y+=pulse*age*(rise-4.905f*age);
                float f=age/flight;
                var tint=Color32.Lerp(new Color32(255,211,83,255),new Color32(244,50,6,210),Min(1,f*1.46f));
                batch.Streak(Medium.Ember,p,motion+Vector3.up*(pulse*(rise-age*9.81f)),
                    scale*(.24f+sample.w*1.09f)*(1-.66f*f),tint,seed,.058f);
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
                p.y=lake.Level+age*(6+.98f*Sqrt(source.Jet))*(.83f+.36f*seed);
                var tint=wet ? new Color32(219,225,216,238) : new Color32(88,76,70,246);
                batch.Cloud(wet ? Medium.Steam : Medium.Dust,p,size,
                    Alpha(tint,.81f*Ease(age*.54f)*Ease((20-age)*.14f)),seed);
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
                float size=puff.Width*(.77f+1.24f*Sqrt(f));
                if (Vector3.Dot(centre-eye,forward)<-size || (centre-eye).sqrMagnitude<size*size*.23f) continue;
                var colour=puff.Wet ? new Color32(146,112,78,255) : new Color32(167,131,95,255);
                batch.Cloud(puff.Wet ? Medium.Silt : Medium.Dust,centre,size,
                    Alpha(colour,.69f*Ease(1-f)*Ease(t*6)),puff.Seed);
            }
            if (submerged) return;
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

            var state=w.Weather.State;
            if (state.Rotation<=0 || Limited) return;
            var basePoint=new Vector3(state.Eye.x,0,state.Eye.y);
            basePoint.y=w.Basin.Sample(basePoint).Level;
            bool wet=w.Basin.Sample(basePoint).Depth>.18f;
            float radius=state.Core;
            float power=state.Rotation/state.Spin;
            float high=Min(400,134+radius*3.1f);
            var drift=new Vector3(state.Background.x,0,state.Background.y)*1.6f
                -new Vector3(state.Track.x,0,state.Track.y)*2.1f;
            float phase=time*Min(3,state.Spin/radius);
            var random=Unity.Mathematics.Random.CreateFromIndex((uint)w.Basin.Shape.Options.Seed);
            // The condensation funnel broadens into a rotating cloud base.
            for (int i=0;i<64 && !Limited;i++)
            {
                float seed=random.NextFloat();
                float a=i*2.4f+phase*.1f;
                var p=basePoint+drift+Vector3.up*(high+radius*random.NextFloat(-.33f,.7f))
                    +Direction(a)*(seed*radius*4.8f);
                float size=Max(19,radius)*(1.56f+seed);
                batch.Quad(Medium.Dust,p,right*size*1.88f,up*size*.63f,
                    Alpha(new Color32(99,112,124,255),power*(.63f-.37f*seed)),seed);
            }
            for (int i=0;i<340 && !Limited;i++)
            {
                bool debris=i>=180;
                float seed=random.NextFloat();
                float u=Repeat(seed+time*(debris ? .31f : .064f),1);
                float h=debris ? u*.19f : u;
                float theta=random.NextFloat(0,6.283f)+phase*(debris ? 1 : .68f)-h*8;
                float size=radius*(.32f+.34f*h+1.35f*h*h);
                float distance=debris ? radius*random.NextFloat(.5f,1.37f)*(1+u) : size*random.NextFloat(.17f,.86f);
                Vector3 p=basePoint+Vector3.up*(h*high)+drift*h+Direction(theta)*distance;
                p+=Direction(h*9+time*.47f)*radius*(h*.35f);
                float fade=power*Ease((1-u)*5)*Ease(u*18+.16f);
                if (debris && (i&1)==0)
                {
                    var velocity=Direction(theta+1.57f)*state.Rotation;
                    batch.Streak(Medium.Chip,p,velocity,Min(.52f,.085f+seed*.016f*radius),
                        Alpha(new Color32(73,61,38,255),fade),seed);
                    continue;
                }
                Color32 tint=debris ? wet ? new Color32(203,221,217,255) : new Color32(150,119,84,255)
                    : new Color32(96,108,117,255);
                float width=debris ? radius*(.32f+seed*.39f) : size*(.81f+seed*.48f)+3;
                float opacity=fade*(debris ? .53f : .8f)*Clamp01(Vector3.Distance(eye,p)/Max(width,.01f));
                batch.Cloud(debris && wet ? Medium.Spray : Medium.Dust,p,width,Alpha(tint,opacity),seed);
            }
        }
    }
}
