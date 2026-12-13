using UnityEngine;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    internal partial struct ParticleBatch
    {
        // The film is thin enough to ignore its mass. Its top follows the actual
        // lower edge while its foot follows the moving surface. One end of a
        // tilted log can keep draining even when the other end is still wet.
        internal void Drainage(Experiment w)
        {
            if (submerged || Limited) return;
            var parts=w.ReadOnly ? w.Pieces.All : w.Dynamics.Bodies;
            int stop=Mathf.Min(Quads+1280,Capacity);
            for (int i=0;i<parts.Count && Quads<stop;i++)
            {
                Piece p=parts[i];
                if (p.Removed || p.Support!=Fixing.Free || p.Damp.State.x<=0 || p.Damp.State.z<.031f) continue;
                float age=w.ScreenTime-p.Damp.State.x;
                if (age<0) continue;
                if (age>.41f || p.Submerged>.98f*p.Volume) continue;
                var turn=Quaternion.LerpUnclamped(Quaternion.identity,p.BackTurn,w.Motion.Back);
                Vector3 half=turn*FluidContact.LongAxis(p);
                float reach=half.magnitude;
                if (reach<.18f || Mathf.Abs(half.y)>.956f*reach) continue;
                var origin=p.DrawPosition(w.Motion.Back);
                var delta=origin-eye;
                if (delta.sqrMagnitude>35*35 || Vector3.Dot(delta,forward)<-reach) continue;
                Vector3 speed=w.ReadOnly ? p.RecordedVelocity : p.Body.linearVelocity;
                Vector3 angular=w.ReadOnly ? p.RecordedSpin : p.Body.angularVelocity;
                float rise=speed.y+Mathf.Abs(Vector3.Cross(angular,half).y);
                if (rise<.32f) continue;
                // Project the support vertex onto a section normal to the long
                // axis. Bias it slightly inside to avoid a bright seam.
                var along=half/reach;
                var matrix=p.Node.localToWorldMatrix;
                float bottom=0;
                Vector3 edge=default;
                foreach (var vertex in p.Shape.Hull)
                {
                    var d=turn*matrix.MultiplyVector(vertex);
                    d-=along*Vector3.Dot(d,along);
                    if (d.y<bottom) { bottom=d.y; edge=d; }
                }
                if (bottom>=-.024f) continue;
                float weight=Ease((.41f-age)*6.8f)*Ease((35-delta.magnitude)*.08f);
                var centre=origin+edge*.71f;
                var slopes=speed+Vector3.Cross(angular,edge);
                var spin=Vector3.Cross(angular,half);
                float width=Mathf.Min(-bottom,.26f);
                int count=Mathf.Clamp(Mathf.CeilToInt(15*reach),8,42);
                float step=1f/count;
                Vector3 left=default,foot=default;
                float previous=0;
                var across=Vector3.Cross(Vector3.up,along).normalized;
                for (int j=0;j<=count;j++)
                {
                    float u=j*step;
                    float s=(u*2-1)*.958f;
                    Vector3 top=centre+half*s;
                    Vector3 v=slopes+spin*s;
                    var surface=w.Surface.Sample(w.Basin,top);
                    float lift=top.y-surface.Level;
                    float extent=.081f+.183f*Mathf.Clamp(v.y,0,6)*Mathf.Sqrt(width*5.5f);
                    extent*=.86f+.21f*Mathf.Sin(s*7+p.Id)+.14f*Mathf.Cos(s*21+reach);
                    float opacity=surface.HasSurface ? weight*Ease((v.y-.21f)*1.74f)*Ease(lift*17)*
                        Ease((extent-lift)*2.41f/extent) : 0;
                    var basePoint=top;
                    float lag=Mathf.Clamp(lift/Mathf.Max(.5f,v.y),0,.18f);
                    var trailing=Vector3.ClampMagnitude(new Vector3(v.x,0,v.z)-surface.Current,3)*lag;
                    basePoint-=trailing;
                    basePoint+=across*(width*(.27f*Mathf.Sin(s*18+p.Id+lag*4)+.26f*Mathf.Sin(s*47+u*11)));
                    basePoint.y=surface.HasSurface ? Mathf.Clamp(surface.Level-.011f,top.y-1.45f,top.y) : top.y;
                    if (j>0 && opacity+previous>.034f && Quads<stop)
                    {
                        float phase=Mathf.Clamp01(lift/extent);
                        float strength=.5f*(opacity+previous)*Ease((1-Mathf.Abs(s)-.025f)/.16f+.37f);
                        float tile=reach*1.8f;
                        Segment(Medium.Runoff,foot,basePoint,top,left,(u-step)*tile,step*tile,0,1,
                            Alpha(spray,strength),phase);
                    }
                    left=top;
                    foot=basePoint;
                    previous=opacity;
                }
            }
        }

        // When the final corner leaves the water, vary the release time
        // across the wetted length. Drops leave the object and travel freely.
        void Drips(in Signal e,float t,float detail,ref Random random)
        {
            float size=Mathf.Clamp(e.Radius,.035f,.86f);
            float speed=Mathf.Clamp(e.Motion.y,0,8);
            float energy=Ease((speed-.32f)*.74f)*Ease(e.Depth*9);
            if (energy<.012f) return;
            var axis=e.Axis.y<0 ? -e.Axis : e.Axis;
            var span=new Vector3(axis.x,0,axis.z);
            float even=1-Ease(axis.y/Mathf.Max(size*2.36f,.09f));
            var start=e.At+new Vector3(e.Offset.x,0,e.Offset.z)*even;
            var movement=Vector3.ClampMagnitude(new Vector3(e.Motion.x,0,e.Motion.z),6);
            float extent=span.magnitude*even;
            int count=(int)((22+236*size+136*extent)*energy*detail);
            float range=Vector3.Distance(eye,start);
            for (int i=0;i<count && !Limited;i++)
            {
                float lane=random.NextFloat(-1,1);
                float seed=random.NextFloat();
                float bead=random.NextFloat();
                float delay=random.NextFloat();
                var radial=Direction(random.NextFloat(0,6.2831853f));
                float throwSpeed=random.NextFloat(.07f,.73f);
                float clock=delay*delay*(.068f+.16f*seed);
                float age=t-clock;
                if (age<=0) continue;
                float takeoff=Mathf.Max(0,speed*(.22f+.64f*bead)-Gravity*clock);
                float drag=.81f+.96f*(1-bead);
                float inv=1/(1+drag*age*.55f);
                float time=age*inv;
                float height=clock*(speed-.5f*Gravity*clock)+takeoff*time-.5f*Gravity*age*age;
                if (height<=0) continue;
                var velocity=movement*(.21f+.58f*bead)+radial*throwSpeed;
                var p=start+span*(even*lane)+radial*(size*(.09f+.36f*seed));
                p+=velocity*time+movement*clock+e.Wind*(.36f*(age-time))+Vector3.up*height;
                var v=velocity*(inv*inv)+Vector3.up*(takeoff*inv*inv-Gravity*age);
                float width=Mathf.Max(.00037f*range,(.0018f+.0068f*size)*(.3f+1.37f*seed*seed));
                float fade=Ease(height*18)*Ease(age*52)*Ease((1.3f-t)*4);
                if (seed<.096f)
                    Cloud(Medium.Spray,p,.042f+.11f*bead,Alpha(foam,fade*.119f),lane+age*.17f);
                else
                    Streak(Medium.Droplet,p,v,width,Alpha(spray,(.45f+.4f*seed)*fade),bead,.0026f);
            }
        }
    }
}
