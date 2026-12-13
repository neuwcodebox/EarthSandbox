using UnityEngine;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    internal partial struct ParticleBatch
    {
        static readonly Color32 foam=new Color32(201,232,234,255);
        static readonly Color32 spray=new Color32(197,231,244,255);
        static readonly Color32 hollow=new Color32(124,189,184,255);


        // Short whitewater follows local foam and discharge. Each metre has
        // stable sub-cell phases, so a frozen frame can be inspected from
        // either side of the surface without restarting a particle system.
        internal void Whitewater(Experiment w)
        {
            const int n=Basin.Side, bound=Basin.Radius-1;
            if (eye.y>90 || eye.y< -42) return;
            int range=submerged ? 17 : 29;
            int cx=Mathf.RoundToInt(eye.x),cz=Mathf.RoundToInt(eye.z);
            int ux=Mathf.Min(cx+range,bound),uz=Mathf.Min(cz+range,bound);
            var sea=w.Basin.Water;
            var cells=w.Surface.DrawCells;
            var froth=w.Surface.DrawFoam;
            float now=w.ScreenTime;
            var wind=w.Weather.State.Background;
            var drift=new Vector3(wind.x,0,wind.y)*.24f;
            int end=Mathf.Min(Capacity,Quads+3840);
            // Reserve the front of the buffer for the inner disc so a long
            // crest at the far edge never cuts off spray at the observer.
            int inner=submerged ? 7 : 12;
            for (int ring=0;ring<2;ring++)
            for (int z=Mathf.Max(-bound,cz-range);z<=uz;z++)
            for (int x=Mathf.Max(-bound,cx-range);x<=ux;x++)
            {
                int dx=x-cx,dz=z-cz;
                if ((dx*dx+dz*dz<=inner*inner)!=(ring==0)) continue;
                int k=(z+Basin.Radius)*n+x+Basin.Radius;
                var c=cells[k];
                if (c.Depth<.056f) continue;
                float air=froth[k];
                if (submerged && air<.127f) continue;
                float rise=cells[k-1].X+cells[k-n].Z-c.X-c.Z;
                if (air<.127f && rise<=.13f) continue;
                Vector3 p=new Vector3(x,sea.Bed[k]+c.Depth,z);
                var rel=p-eye;
                if (Vector3.Dot(rel,forward)<-1.7f || rel.sqrMagnitude>range*range) continue;
                Vector3 flow=new Vector3(c.X+cells[k-1].X,0,c.Z+cells[k-n].Z)*(.5f/Mathf.Max(.12f,c.Depth));
                float speed=flow.magnitude;
                float distance=rel.magnitude/range;
                if (Quads>=end) return;
                if (!submerged && rise>.13f)
                {
                    var current=new Unity.Mathematics.float2(flow.x,flow.z);
                    float curl=Aeration.Breaker(cells,sea.Bed,k,current,rise,out var down,out float bend);
                    if (curl>.018f) Spill(p,flow,new Vector3(down.x,0,down.y),bend,rise,c.Depth,
                        curl,distance,now,drift,k,end);
                }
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
                float amount=(submerged ? 38 : 16)/(1+9*distance*distance);
                int count=Mathf.CeilToInt(amount);
                for (int j=0;j<count && Quads<end;j++)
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
                        if (j%7==0)
                            Cloud(Medium.Spray,locus,.223f+.32f*a,Alpha(foam,.259f*tint),a);
                        else Cloud(Medium.Bubble,locus,size*.83f,Alpha(foam,.83f*tint),a);
                    }
                    else
                    {
                        float dt=phase/rate;
                        var lateral=flow*(.57f+.48f*a)+new Vector3(r.NextFloat(-.65f,.65f),0,r.NextFloat(-.65f,.65f));
                        float launch=(.28f+.21f*Ease(rise+.13f))*Gravity/rate;
                        Vector3 q=origin+lateral*dt+drift*(dt*dt)+Vector3.up*(dt*(launch-.5f*Gravity*dt));
                        if (j%5==0) Cloud(Medium.Spray,q,.118f+.165f*phase,Alpha(foam,.32f*tint),a);
                        else Streak(Medium.Droplet,q,lateral+Vector3.up*(launch-Gravity*dt),size,Alpha(spray,.79f*tint),a,.005f);
                    }
                }
            }
        }

        // Each piece of a rising crest follows the fitted peak between cells.
        // The leading lip folds back through the height field. The optical mass
        // is the foam already carried by Aeration.
        void Spill(Vector3 p,Vector3 current,Vector3 drop,float bend,float rise,
            float depth,float strength,float distance,float now,Vector3 wind,int seed,int end)
        {
            float slope=drop.magnitude;
            var travel=(drop+.046f*current).normalized;
            var across=new Vector3(travel.z,0,-travel.x);
            float back=Mathf.Min(.82f,slope/(Mathf.Max(0,bend)+.084f));
            var peak=p-travel*back+Vector3.up*(.634f*back*slope);
            float shear=Mathf.Clamp01(Vector3.Dot(travel,current));
            float roll=Mathf.Min(.41f,.039f+.33f*slope+.084f*shear+.061f*Mathf.Min(1,rise));
            roll*=Mathf.Clamp01(depth*1.83f)*(.52f+.48f*Mathf.Sqrt(strength));
            float width=.57f+.21f*shear;
            float opacity=Ease((1-distance)*2.21f)*Mathf.Sqrt(strength);
            float run=roll*(1.76f+.86f*shear);
            // Vary the lips over a few metres. Anchor this variation to position,
            // rather than an angle that changes rapidly along a bending front.
            float group=.59f+.27f*Mathf.Sin(.72f*peak.x+.95f*peak.z-now*.81f)+
                .21f*Mathf.Sin(1.68f*peak.x-1.02f*peak.z+1.51f*now);
            opacity*=.37f+.69f*group;
            roll*=.68f+.46f*group;
            run*=.67f+.47f*group;
            // The rapidly lifting crest in deep water throws spray. A
            // continuous curled sheet would show its folds above the swash.
            float sprayShare=Ease((depth-2.82f)/1.78f);
            float film=opacity*(1-sprayShare);
            var lateral=peak-across*width;
            Vector3 left=default,leftTop=default,leftLip=default,leftEnd=default;
            int pieces=distance<.37f ? 6 : distance<.62f ? 3 : 2;
            float step=1f/pieces;
            for (int j=0;j<=pieces && film>.005f && Quads+3<end;j++)
            {
                float u=step*j;
                var centre=lateral+across*(width*2*u);
                float a=centre.x+centre.z*.81f;
                float kick=.78f+.25f*Mathf.Sin(a*5.32f+now*3.1f)+
                    .16f*Mathf.Sin(12.95f*centre.x-10.6f*centre.z-now*3.65f);
                kick*=.69f+.31f*Mathf.Sin(u*3.141593f);
                float length=run*kick;
                float lift=roll*kick;
                float dropOff=slope*length+.56f*lift;
                var start=centre-travel*.28f-Vector3.up*.071f;
                var top=centre+travel*(length*.41f)+Vector3.up*(lift*.59f);
                var lip=centre+travel*length+Vector3.up*(lift*.17f);
                var finish=centre+travel*(length*.82f)-Vector3.up*dropOff;
                if (j>0)
                {
                    var colour=Alpha(foam,film);
                    Segment(Medium.Breaker,left,start,top,leftTop,u-step,step,0,.36f,colour,shear);
                    Segment(Medium.Breaker,leftTop,top,lip,leftLip,u-step,step,.36f,.26f,colour,shear);
                    Segment(Medium.Breaker,leftLip,lip,finish,leftEnd,u-step,step,.62f,.38f,colour,shear);
                }
                left=start;
                leftTop=top;
                leftLip=lip;
                leftEnd=finish;
            }

            var r=new Random(unchecked((uint)(seed*73981+137))|1u);
            float amount=(31f+19f*sprayShare)/(1+13*distance*distance);
            float kickUp=sprayShare*Ease((rise-.38f)*.32f);
            for (int i=0;i<amount && Quads<end;i++)
            {
                float u=r.NextFloat(-1,1);
                float bead=r.NextFloat();
                float start=r.NextFloat();
                float drift=r.NextFloat(-.85f,.85f);
                float rate=2.6f+1.38f*bead-kickUp*.74f;
                float t=Mathf.Repeat(now*rate+start,1);
                float age=t/rate;
                float lifting=(.63f+1.49f*bead*bead)*(.51f+.53f*group)*(.6f+.44f*shear);
                lifting+=kickUp*(.78f+.73f*bead);
                var launch=travel*(shear+Mathf.Min(1.6f,rise)*.57f+kickUp*1.03f)+across*drift+Vector3.up*lifting;
                var q=peak+travel*(run*(.32f+.5f*start))+across*(u*width)+Vector3.up*(.32f*roll);
                q+=launch*age+age*age*(wind*.52f-Vector3.up*(Gravity*.5f));
                float fade=opacity*Ease(1.4f*(1-Mathf.Abs(u)))*Ease(1.2f-t)*Ease(t*9)*Mathf.Min(1,amount-i);
                if (i%4==0 || (i%2==0 && start<sprayShare))
                    Cloud(Medium.Spray,q,.13f+.14f*t+kickUp*(.16f+.23f*bead),
                        Alpha(foam,(.41f+.29f*kickUp)*fade),bead);
                else
                    Streak(Medium.Droplet,q,launch-Vector3.up*(Gravity*age),.0025f+.006f*start,
                        Alpha(spray,.86f*fade),bead,.005f);
            }
        }

        // A tilted cylinder first wets at one end. Let the source follow the line of
        // intersection, instead of emitting a circular crown at the rigid body's pivot.
        static float Crest(float a,float seed)
        {
            return .88f+.122f*Mathf.Sin(5*a+seed)+.106f*Mathf.Sin(9*a-seed*1.5f)+
                .042f*Mathf.Sin(15*a+3.3f*seed)+.037f*Mathf.Sin(25*a+seed);
        }

        // Build one meridian at a time. The cross-section rolls out at the rim
        // and pinches in above a deep, compact entry. Grazing and very energetic
        // impacts tear before they can seal. Use the previous meridian once.
        static void Profile(in WaterEntry f,float time,float angle,float seed,bool cavity,System.Span<Vector3> column)
        {
            int rows=column.Length-1;
            var normal=Direction(angle);
            float s=Crest(angle,seed),r=f.Radius;
            float spread=Ease(time*f.Speed/(r*1.48f));
            float a=Vector3.Dot(normal,f.Side);
            var axial=f.Half*(1.32f*a-.32f*a*a*a);
            float progress=time/Mathf.Max(.035f,f.Seal);
            if (cavity)
            {
                float depth=Mathf.Min(f.Depth+.21f*r,f.Speed*time/(1+time*.76f/Mathf.Sqrt(r)));
                // The hollow follows the submerged path only until it hits
                // the bed. Momentum after that point belongs to the spray.
                var drift=f.Drive*Mathf.Min(time*.53f,depth/Mathf.Max(f.Speed,.55f));
                float pinch=Ease((progress-.28f)*1.33f);
                for (int j=0;j<=rows;j++)
                {
                    float u=(float)j/rows;
                    float taper=1-.94f*Ease((u-.66f)*2.93f)*Ease(progress);
                    float waist=1-Mathf.Exp(-28*(u-.73f)*(u-.73f))*pinch;
                    float w=r*(.17f+.99f*spread)*(1.15f-.41f*u)*taper*waist;
                    column[j]=f.Centre+drift*u+axial*(taper*waist)
                        +normal*(w*(.86f+.16f*s+.068f*Mathf.Sin(23*u+angle*3)))
                        +Vector3.up*(.12f*r-depth*u);
                }
                return;
            }

            float shear=Vector3.Dot(f.Drive,normal)/(f.Speed+1);
            float along=1+.29f*shear;
            float travel=f.Kick*time;
            float fold=f.Pinch*Ease((progress-.48f)*1.64f);
            float height=.51f*travel*s*along-.5f*Gravity*time*time;
            float top=Mathf.Max(.021f*r,height);
            float phase=angle*7+2.23f*seed;
            float corrugation=.105f*Mathf.Sin(phase)+.071f*Mathf.Sin(13*angle-seed)+.061f*Mathf.Sin(23*angle+seed);
            float baseWidth=(.13f+.81f*spread)*r+travel*.129f/(1+.35f*travel/r);
            float flare=spread*(r*.16f+travel*.167f*along)*(s+.16f);
            float bend=.176f*time/(1+.73f*progress);
            for (int j=0;j<=rows;j++)
            {
                float u=(float)j/rows;
                float curl=Ease((u-.63f)*2.7f);
                float neck=Ease((u-.05f)*1.39f);
                float width=baseWidth*(1+.09f*(s-1)+corrugation*(.081f+.4f*u*u));
                width+=flare*(.55f*u+.45f*curl);
                width*=1-fold*(.16f+.81f*neck-.17f*curl);
                width+=r*(.036f*Mathf.Sin(phase+u*6+.73f*progress)+.093f*(1-Ease(u*2.65f)));
                float y=Mathf.Lerp(-.34f*r,top,u)+r*u*(.052f*Mathf.Sin(14*angle+seed+u*3)+.19f*corrugation);
                var drift=f.Drive*(bend*(.47f*u+.47f*neck+.22f*curl));
                column[j]=f.Centre+axial+normal*Mathf.Max(.045f*r,width)+drift+Vector3.up*y;
            }
        }

        void Film(in WaterEntry f,float time,float seed,float detail,float fraction,bool cavity)
        {
            if (Limited || fraction<=0 || fraction>=1) return;
            int segments=detail>.45f ? 136 : 64;
            int rows=cavity ? 9 : 8;
            Medium medium=cavity ? Medium.Cavity : Medium.Sheet;
            float fade=1-Ease((fraction-.48f)*1.92f);
            var tint=Alpha(cavity?hollow:foam,fade*Mathf.Clamp01(f.Kick*.31f));
            if (tint.a==0) return;
            System.Span<Vector3> left=stackalloc Vector3[rows+1];
            System.Span<Vector3> rightEdge=stackalloc Vector3[rows+1];
            float dr=1f/rows,du=1f/segments;
            Profile(f,time,0,seed,cavity,left);
            for (int k=0;k<segments && !Limited;k++)
            {
                float x=k*du;
                Profile(f,time,6.2831853f*(x+du),seed,cavity,rightEdge);
                for (int j=0;j<rows;j++)
                    Segment(medium,left[j],rightEdge[j],rightEdge[j+1],left[j+1],x,du,j*dr,dr,tint,fraction);
                var swap=left;
                left=rightEdge;
                rightEdge=swap;
            }
        }

        void Splash(in Signal e,float t,float detail,ref Random rng)
        {
            var f=new WaterEntry(e,t);
            if (f.Kick<.46f) return;
            float r=f.Radius;
            float seed=rng.NextFloat(-3,4);
            float life=Mathf.Min(.093f*f.Kick,f.Seal*(1.61f-.71f*f.Tear));
            Film(f,t,seed,detail,t/life,false);

            // One short upward return flow in the space vacated by a sinking, compact
            // body. Buoyant or grazing entries mostly spread along the free surface.
            float jet=f.Pinch;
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
                    float radius=Mathf.Max(.00056f*distance,(.0034f+.0103f*r)*size*size);
                    if (flake>.957f) radius*=1.61f;
                    Streak(Medium.Droplet,p,v,radius,Alpha(foam,(.63f+.35f*size)*fade),flake,.0023f);
                }
            }
        }

        void Entrained(in Signal e,float t,float detail,ref Random rng)
        {
            var f=new WaterEntry(e,t);
            float r=f.Radius;
            if (f.Kick<.4f) return;
            // Violent entries aerate and tear the sheet before a long,
            // coherent cavity can follow the object across the basin.
            float collapse=Mathf.Lerp(f.Seal*1.26f,
                Mathf.Min(f.Seal,1.64f*f.Depth/Mathf.Max(f.Speed,.55f)+.11f),f.Tear);
            Film(f,t,rng.NextFloat(0,5),detail,t/Mathf.Max(.04f,collapse),true);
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
                float driftTime=Mathf.Min(.62f*spawn,h/Mathf.Max(f.Speed,.55f));
                var p=f.Centre+f.Half*lane+f.Drive*driftTime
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

        internal void Motes(float t)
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
