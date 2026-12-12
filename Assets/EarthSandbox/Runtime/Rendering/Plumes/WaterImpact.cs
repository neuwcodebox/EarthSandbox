using UnityEngine;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    sealed partial class Traces
    {
        static readonly Color32 foam=new Color32(201,232,234,255);
        static readonly Color32 spray=new Color32(197,231,244,255);
        static readonly Color32 hollow=new Color32(124,189,184,255);


        // Short whitewater follows local foam and discharge. Each metre has
        // stable sub-cell phases, so a frozen frame can be inspected from
        // either side of the surface without restarting a particle system.
        void Whitewater(Experiment w)
        {
            const int n=Basin.Side, bound=Basin.Radius-1;
            if (eye.y>90 || eye.y< -42) return;
            int range=submerged ? 17 : 29;
            int cx=Mathf.RoundToInt(eye.x),cz=Mathf.RoundToInt(eye.z);
            int ux=Mathf.Min(cx+range,bound),uz=Mathf.Min(cz+range,bound);
            var sea=w.Basin.Water;
            var cells=sea.Cells;
            var froth=w.Aeration.Foam;
            float now=w.Seconds;
            var wind=w.Weather.State.Background;
            var drift=new Vector3(wind.x,0,wind.y)*.24f;
            int end=Mathf.Min(Capacity,Quads+3200);
            for (int z=Mathf.Max(-bound,cz-range);z<=uz;z++)
            for (int x=Mathf.Max(-bound,cx-range);x<=ux;x++)
            {
                int k=(z+Basin.Radius)*n+x+Basin.Radius;
                float air=froth[k];
                if (air<.127f) continue;
                var c=cells[k];
                if (c.Depth<.056f) continue;
                Vector3 p=new Vector3(x,sea.Surface(k),z);
                var rel=p-eye;
                if (Vector3.Dot(rel,forward)<-1.7f || rel.sqrMagnitude>range*range) continue;
                Vector3 flow=new Vector3(c.X+cells[k-1].X,0,c.Z+cells[k-n].Z)*(.5f/Mathf.Max(.12f,c.Depth));
                float speed=flow.magnitude;
                float distance=rel.magnitude/range;
                float opacity=Ease((air-.127f)*1.29f)*Ease(2-2*distance);
                if (!submerged) opacity*=Ease((speed-.19f)*1.43f);
                if (opacity<.01f) continue;
                if (Quads>=end) return;
                var r=new Random((uint)(k*177137+1)|1u);
                flow=Vector3.ClampMagnitude(flow,2.2f);
                // Break up the line of foam into spreading tongues. Thin distant
                // cells first to keep spray visible near the observer.
                float cluster=Mathf.Sin(2.4f*now+x*1.52f+z*.86f)+Mathf.Sin(3.35f*now-x*.61f+z*1.21f);
                opacity*=Mathf.Clamp01(.68f+.25f*cluster);
                float amount=(submerged ? 38 : 26)/(1+5*distance*distance);
                int count=Mathf.CeilToInt(amount);
                for (int j=0;j<count;j++)
                {
                    float a=r.NextFloat();
                    float rate=submerged ? .64f+.6f*a : 2.36f+2.96f*a;
                    float phase=Mathf.Repeat(now*rate+r.NextFloat(),1);
                    var origin=p+new Vector3(r.NextFloat(-.52f,.52f),0,r.NextFloat(-.52f,.52f));
                    float size=r.NextFloat(.003f,.015f);
                    float tint=opacity*Ease(phase*6)*Ease(4-4*phase)*Mathf.Min(1,amount-j);
                    if (submerged)
                    {
                        float height=Mathf.Min(.71f,c.Depth)*(.21f+.74f*a);
                        var locus=origin+flow*((phase-.5f)*.61f)+Vector3.down*((1-phase)*height);
                        locus.x+=.084f*Mathf.Sin(phase*11+origin.z);
                        if (j%6==0) Cloud(Medium.Spray,locus,.19f+.29f*a,Alpha(foam,.42f*tint),a);
                        else Cloud(Medium.Bubble,locus,size*.83f,Alpha(foam,.83f*tint),a);
                    }
                    else
                    {
                        float dt=phase/rate;
                        var lateral=flow*(.57f+.48f*a)+new Vector3(r.NextFloat(-.65f,.65f),0,r.NextFloat(-.65f,.65f));
                        float launch=.5f*Gravity/rate;
                        Vector3 q=origin+lateral*dt+drift*(dt*dt)+Vector3.up*(dt*(launch-.5f*Gravity*dt));
                        if (j%5==0) Cloud(Medium.Spray,q,.14f+.22f*phase,Alpha(foam,.61f*tint),a);
                        else Streak(Medium.Droplet,q,lateral+Vector3.up*(launch-Gravity*dt),size,Alpha(spray,.79f*tint),a,.005f);
                    }
                }
            }
        }

        // A tilted cylinder first wets at one end. Let the source follow the line of
        // intersection, instead of emitting a circular crown at the rigid body's pivot.
        struct Front
        {
            public float Speed, Radius, Kick, Crossing, Seal, Stretch;
            public Vector3 Side, Half, Centre, Drive;

            public Front(in Signal e,float t)
            {
                float speed=Mathf.Min(46,Mathf.Abs(e.Motion.y));
                Speed=speed;
                var axis=e.Axis.y>=0 ? e.Axis : -e.Axis;
                Stretch=axis.magnitude;
                Radius=e.Radius*(Stretch>0 ? Mathf.Clamp(Mathf.Sqrt(e.Radius/Stretch)*.85f,.33f,1) : 1);
                var projected=new Vector3(axis.x,0,axis.z);
                Side=projected.normalized;
                float span=speed*t;
                Crossing=(2*axis.y+Radius*.71f)/Mathf.Max(.55f,speed);
                float length=Mathf.Clamp01(span/(2*axis.y+Radius*.18f));
                Half=projected*length;
                Drive=Vector3.ClampMagnitude(new Vector3(e.Motion.x,0,e.Motion.z),speed*1.4f);
                Centre=e.At+e.Offset*Ease(span/(.8f*Radius+2*axis.y)) + Drive*Mathf.Min(t,.55f*Radius/(speed+1));
                float depth=Mathf.Clamp01(e.Depth/Mathf.Max(.15f,1.06f*Radius));
                Radius=Mathf.Min(Radius,Mathf.Max(.14f,e.Depth*1.53f));
                Kick=Mathf.Min(speed,9+6*Mathf.Sqrt(Radius))*Mathf.Sqrt(depth)
                    *Mathf.Clamp(Mathf.Sqrt(Radius/.91f),.25f,1.18f)
                    *Mathf.Min(1,Mathf.Sqrt(e.Energy/(1420*e.Radius*e.Radius*e.Radius+2)));
                Seal=Mathf.Sqrt(2.7f*Radius/Gravity)*Mathf.Lerp(.55f,1.2f,Mathf.Clamp01(Kick/14));
            }
        }

        static float Crest(float a,float seed)
        {
            return .88f+.122f*Mathf.Sin(5*a+seed)+.106f*Mathf.Sin(9*a-seed*1.5f)+
                .042f*Mathf.Sin(15*a+3.3f*seed)+.037f*Mathf.Sin(25*a+seed);
        }

        // Sample a torn annulus along its height. The lower edge goes under the moving
        // surface so that the depth buffer, not a guessed shoreline, trims the film.
        static Vector3 Lip(in Front f,float time,float angle,float v,float seed,bool cavity)
        {
            Vector3 outwards=Direction(angle);
            float s=Crest(angle,seed);
            float r=f.Radius;
            float spread=Ease(time*f.Speed/(r*1.48f));
            float a=Vector3.Dot(outwards,f.Side);
            Vector3 axial=f.Half*(1.32f*a-.32f*a*a*a);
            float tilted=Vector3.Dot(f.Drive,outwards)/(f.Speed+1);
            float along=1+.3f*tilted;
            if (cavity)
            {
                float x=time/Mathf.Max(.035f,f.Seal);
                float taper=1-.94f*Ease((v-.66f)*2.93f)*Ease(x);
                float waist=1-Mathf.Exp(-28*(v-.73f)*(v-.73f))*Ease((x-.28f)*1.33f);
                float depth=f.Speed*time/(1+time*.76f/Mathf.Sqrt(r));
                float w=r*(.17f+.99f*spread)*(1.15f-.41f*v)*taper*waist;
                var centre=f.Centre+f.Drive*(v*time*.53f);
                return centre+axial*taper*waist+outwards*w*(.86f+.16f*s+.068f*Mathf.Sin(23*v+angle*3))
                    +Vector3.up*(.12f*r-depth*v);
            }
            float rise=f.Kick*.492f*s*along*time-4.905f*time*time;
            float top=Mathf.Max(.02f*r,rise);
            float baseWidth=(.09f+spread*.76f)*r+time*f.Kick*.136f;
            float waveWidth=baseWidth+v*(f.Kick*time*.21f*along-.61f*time*time)+v*v*r*.41f*(s-1);
            float waver=Mathf.Sin(14*angle+seed+v*3)*.063f*v;
            var curve=f.Drive*(v*.23f*time);
            float y=Mathf.Lerp(-r*.45f,top,v)+r*waver;
            return f.Centre+axial+outwards*(Mathf.Max(.03f*r,waveWidth)*(1+.08f*(s-1)))+curve+Vector3.up*y;
        }

        void Film(in Front f,float time,float seed,float detail,float fraction,bool cavity)
        {
            if (Limited || fraction<=0 || fraction>=1) return;
            int segments=detail>.45f ? 136 : 64;
            int rows=cavity ? 9 : 6;
            Medium medium=cavity ? Medium.Cavity : Medium.Sheet;
            var tint=Alpha(cavity?hollow:foam,(1-Ease((fraction-.48f)*1.92f))*Mathf.Clamp01(f.Kick*.31f));
            float dr=1f/rows,du=1f/segments;
            for (int k=0;k<segments && !Limited;k++)
            {
                float x=k*du;
                float a=6.2831853f*x,b=6.2831853f*(x+du);
                Vector3 here=Lip(f,time,a,0,seed,cavity),next=Lip(f,time,b,0,seed,cavity);
                for (int j=0;j<rows;j++)
                {
                    var p=Lip(f,time,a,(j+1)*dr,seed,cavity);
                    var q=Lip(f,time,b,(j+1)*dr,seed,cavity);
                    Segment(medium,here,next,q,p,x,du,j*dr,dr,tint,fraction);
                    here=p;
                    next=q;
                }
            }
        }

        void Splash(in Signal e,float t,float detail,ref Random rng)
        {
            var f=new Front(e,t);
            if (f.Kick<.46f) return;
            float r=f.Radius;
            float seed=rng.NextFloat(-3,4);
            float life=.086f*f.Kick;
            Film(f,t,seed,detail,t/life,false);

            // One short upward return flow in the space vacated by a sinking, compact
            // body. Buoyant or grazing entries mostly spread along the free surface.
            float vertical=f.Kick/(e.Motion.magnitude+.1f);
            float density=e.Energy/(.5f*f.Speed*f.Speed+1)/Mathf.Pow(e.Radius/.67f,3);
            float jet=Ease((density-650)/1200)*Ease((vertical-.32f)*1.7f)*Ease(e.Depth/(r*4));
            float fraction=Mathf.Min(1.65f,r*.83f+.27f)*Mathf.Clamp01(f.Kick*.27f);
            int n=(int)((340+1360*fraction)*(1+Mathf.Min(1.3f,f.Stretch*.31f))*detail);
            float distance=Vector3.Distance(eye,f.Centre);
            for (int i=0;i<n && !Limited;i++)
            {
                float angle=rng.NextFloat(0,6.2831853f);
                float lane=rng.NextFloat(-1,1);
                var radial=Direction(angle);
                float when=rng.NextFloat(0,1);
                float start=Mathf.Min(.24f,f.Crossing)*(.5f+.5f*lane)+.085f*when;
                bool verticalJet=rng.NextFloat()<jet*.23f;
                if (verticalJet) start=f.Seal*(1+rng.NextFloat(0,.4f));
                float age=t-start;
                float strength=rng.NextFloat(.36f,.91f)*Crest(angle,seed);
                float lift=f.Kick*strength;
                float lateral=f.Kick*rng.NextFloat(.06f,.37f);
                float size=rng.NextFloat(.35f,1);
                float drag=rng.NextFloat(.25f,1.37f);
                float flake=rng.NextFloat();
                if (age<=0) continue;
                if (verticalJet)
                {
                    lateral*=.35f;
                    lift*=.83f;
                }
                float a=1/(1+drag*age*.53f);
                float dt=age*a;
                float h=lift*dt-.5f*Gravity*age*age*(.7f+.3f*a);
                if (h<-.095f*r) continue;
                float layer=verticalJet ? .057f : .67f+.43f*when;
                Vector3 startPoint=f.Centre+f.Half*lane+radial*(r*layer);
                var drift=e.Wind*(.58f*(age-dt));
                var launch=radial*lateral+f.Drive*(.08f+.24f*strength);
                var p=startPoint+launch*dt+Vector3.up*h+drift;
                var v=launch*(a*a)+Vector3.up*(lift*a*a-Gravity*age);
                float fade=Ease((h+.06f)/(.25f*r+.06f));
                if (flake<.19f)
                {
                    float cloud=(.084f+r*.164f+age*.113f)*size;
                    Cloud(Medium.Spray,p,cloud,Alpha(spray,.124f*fade),flake*23+age*.13f);
                }
                else
                {
                    float radius=Mathf.Max(.00056f*distance,(.006f+.017f*r)*size*size);
                    if (flake>.93f) radius*=1.8f;
                    Streak(Medium.Droplet,p,v,radius,Alpha(foam,(.51f+.45f*size)*fade),flake,.0038f);
                }
            }
        }

        void Entrained(in Signal e,float t,float detail,ref Random rng)
        {
            var f=new Front(e,t);
            float r=f.Radius;
            if (f.Kick<.4f) return;
            Film(f,t,rng.NextFloat(0,5),detail,t/(f.Seal*1.26f),true);
            int n=(int)(Mathf.Min(1050,195+522*r)*detail*Mathf.Clamp01(f.Kick*.32f));
            for (int i=0;i<n && !Limited;i++)
            {
                float angle=rng.NextFloat(0,6.2831853f);
                float lane=rng.NextFloat(-1,1);
                float depth=rng.NextFloat(.02f,1);
                float spawn=rng.NextFloat()*.12f+depth*f.Seal*.68f;
                float age=t-spawn;
                float s=rng.NextFloat(.17f,1);
                var side=Direction(angle);
                float buoyancy=rng.NextFloat(.23f,.68f)*s;
                float w=rng.NextFloat(.36f,1.35f)*(.45f+depth);
                float drift=rng.NextFloat(-.25f,.25f);
                if (age<0) continue;
                float h=Mathf.Min(e.Depth*.98f,f.Speed*spawn/(1+spawn*.83f/Mathf.Sqrt(r)));
                h+=.095f*r+Mathf.Min(.7f,f.Kick*.08f)*age/(1+age*2);
                h-=age*(buoyancy+.14f)+.04f*Mathf.Sin(14*age+angle);
                if (h<0) continue;
                var p=f.Centre+f.Half*lane+f.Drive*(.62f*spawn)
                    +side*(r*w+age*drift+.055f*Mathf.Sin(6*age+lane*2))-Vector3.up*h;
                float alpha=Ease(age*17)*Ease(h*7)*Ease((7-t)*.48f);
                if (s<.24f)
                    Cloud(Medium.Spray,p,(.12f+.21f*r)*(.57f+depth),Alpha(hollow,.16f*alpha),age*.045f+s);
                else
                    Cloud(Medium.Bubble,p,(.009f+.049f*r)*s*s*alpha,Alpha(foam,alpha*.84f),depth);
            }
        }

        void Wash(in Signal e,float t,float detail,ref Random rng)
        {
            float scale=Mathf.Min(14,e.Motion.magnitude)*Mathf.Min(1.45f,Mathf.Sqrt(e.Radius*.84f));
            float extent=Mathf.Min(3.8f,e.Radius);
            float d=Vector3.Distance(eye,e.At);
            int count=(int)((34+98*extent)*detail);
            var away=new Vector3(e.Motion.x,0,e.Motion.z);
            Vector3 flow=away*.38f;
            for (int j=0;j<count && !Limited;j++)
            {
                var side=Direction(rng.NextFloat(0,6.2831853f));
                var u=(side+e.Normal*.43f).normalized;
                float radial=rng.NextFloat(.45f,1.25f);
                float size=rng.NextFloat(.25f,1);
                var v=u*(scale*rng.NextFloat(.12f,.65f))+flow;
                if (submerged)
                {
                    float depth=rng.NextFloat()*.31f*scale*t/(1+2.4f*t)-.28f*t*t;
                    var q=e.At+u*(radial*extent)+v*(t/(1+2*t))-Vector3.up*depth;
                    if (depth>0)
                        Cloud(Medium.Bubble,q,.036f*size,Alpha(foam,.55f*Ease(depth*6)),size);
                    continue;
                }
                float y=scale*rng.NextFloat(.17f,.73f);
                var offset=u*(radial*extent);
                float a=t-rng.NextFloat(0,.069f);
                if (a<=0) continue;
                float s=a/(1+.27f*a);
                float h=s*y-4.905f*a*a;
                if (h<0) continue;
                var p=e.At+offset+v*s+Vector3.up*h+e.Wind*((a-s)*.3f);
                float alpha=Ease(h*11);
                if (size>.73f)
                    Cloud(Medium.Spray,p,(.085f+extent*.19f)*size,Alpha(spray,.24f*alpha),radial+.31f*a);
                else
                    Streak(Medium.Droplet,p,v+Vector3.up*(y-Gravity*a),Mathf.Max(.00059f*d,(.007f+.016f*extent)*size),
                        Alpha(foam,.86f*alpha),radial,.0045f);
            }
        }

        void Drips(in Signal e,float t,float detail,ref Random rng)
        {
            for (int i=0;i<(int)(115*detail) && !Limited;i++)
            {
                var d=Direction(rng.NextFloat(0,6.2831853f));
                var velocity=e.Motion*rng.NextFloat(.22f,.89f)+d*rng.NextFloat(.12f,1.84f);
                var p=e.At+velocity*t+d*(e.Radius*rng.NextFloat(.25f,1))+Vector3.down*(4.905f*t*t);
                if (p.y<=e.At.y) continue;
                Streak(Medium.Droplet,p,velocity-Vector3.up*(9.81f*t),.016f,Alpha(foam,.57f),.31f);
            }
        }

        void Motes(float t)
        {
            const float width=12;
            var rng=Random.CreateFromIndex(519);
            for (int i=0;i<590 && !Limited;i++)
            {
                var a=(Vector3)rng.NextFloat3()*width;
                a+=new Vector3(.049f*t+.09f*Mathf.Sin(t+a.y),.014f*t,.016f*t);
                var p=new Vector3(Mathf.Repeat(a.x-eye.x,width),Mathf.Repeat(a.y-eye.y,width),
                    Mathf.Repeat(a.z-eye.z,width))-Vector3.one*(width*.5f);
                float size=rng.NextFloat(.0022f,.0076f);
                if (Vector3.Dot(p,forward)<.14f || p.sqrMagnitude>33) continue;
                Cloud(Medium.Spray,eye+p,size,Alpha(foam,.42f*Ease((33-p.sqrMagnitude)*.075f)),a.x*.41f);
            }
        }
    }
}
