using UnityEngine;
using static EarthSandbox.ParticleBatch;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    sealed partial class Traces
    {
        // Use local trail history, independent of visibility. Keep the
        // number of puffs and airborne fragments off the rigid body solver.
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
                if (Vector3.Dot(centre-eye,forward)<-size) continue;
                var colour=puff.Wet ? new Color32(146,112,78,255) : new Color32(167,131,95,255);
                batch.Cloud(puff.Wet ? Medium.Silt : Medium.Dust,centre,size,
                    Alpha(colour,.69f*Ease(1-f)*Ease(t*6)),puff.Seed);
            }
            if (submerged) return;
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
            float high=Min(455,150+radius*3.6f);
            var drift=new Vector3(state.Background.x,0,state.Background.y)*1.6f
                -new Vector3(state.Track.x,0,state.Track.y)*2.1f;
            float phase=time*Min(3,state.Spin/radius);
            var random=Unity.Mathematics.Random.CreateFromIndex((uint)w.Basin.Shape.Options.Seed);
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
                    : new Color32(121,132,137,255);
                float width=debris ? radius*(.32f+seed*.39f) : size*(.81f+seed*.48f)+3;
                float opacity=fade*(debris ? .53f : .8f)*Clamp01(Vector3.Distance(eye,p)/Max(width,.01f));
                batch.Cloud(debris && wet ? Medium.Spray : Medium.Dust,p,width,Alpha(tint,opacity),seed);
            }
        }
    }
}
