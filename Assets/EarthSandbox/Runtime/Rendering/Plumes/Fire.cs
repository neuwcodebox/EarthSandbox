using UnityEngine;
using static EarthSandbox.ParticleBatch;
using static UnityEngine.Mathf;
using Random=Unity.Mathematics.Random;

namespace EarthSandbox
{
    sealed partial class Traces
    {
        const int Lamps=7;
        readonly Vector4[] lightSources=new Vector4[Lamps];
        readonly float[] importance=new float[Lamps];
        static readonly int CountId=Shader.PropertyToID("_ESGlowCount");
        static readonly int PointsId=Shader.PropertyToID("_ESGlow");
        int lights;
        float time;

        // Limit per-pixel work and avoid stacking several lights at the same root.
        // Distance here only changes shading, never the heat flux.
        void Illuminate(Vector3 position,float intensity,int id)
        {
            if (intensity<.008f) return;
            float priority=intensity/(4+(position-eye).sqrMagnitude);
            int choice=lights;
            float lowest=float.MaxValue;
            int index=0;
            for (int i=0;i<lights;i++)
            {
                if (((Vector3)lightSources[i]-position).sqrMagnitude<1.55f)
                {
                    if (importance[i]>=priority) return;
                    choice=i;
                    break;
                }
                if (importance[i]<lowest) { lowest=importance[i]; index=i; }
            }
            if (choice==Lamps)
            {
                if (priority<=lowest) return;
                choice=index;
            }
            lights=Max(lights,choice+1);
            float shimmer=.94f+.18f*Sin(time*14+id*.7f)+.12f*Cos(time*29-id*13);
            lightSources[choice]=new Vector4(position.x,position.y,position.z,intensity*shimmer);
            importance[choice]=priority;
        }

        void Burning(Experiment w)
        {
            var t=w.Thermal;
            time=w.ScreenTime;
            lights=0;
            float next=Max(0,w.Tick%Thermal.Bands-w.Motion.Back)*SimulationClock.StepSeconds;
            if (!submerged) Smoke(t,next);
            for (int i=0;i<t.Heated.Count;i++)
            {
                var a=t.Heated[i];
                if (a.Removed || a.Temperature<465) continue;
                bool tree=a.Kind==PieceKind.Tree;
                var centre=Thermal.FireCentre(a)+a.BackShift*w.Motion.Back;
                float size=Thermal.PlumeSize(a);
                float intensity=a.Heat.Flame;
                if (intensity<=.022f && a.Temperature<710) continue;
                float glow=Max(intensity,Clamp01((a.Temperature-720)*.00062f));
                Illuminate(centre+Vector3.up*(size*.57f),glow*size*size*8.6f,a.Id);
                if (intensity<.018f || submerged) continue;
                var wind=w.Weather.WindAt(centre);
                var r=Geography.Stream(unchecked((uint)(a.Id*42987+2187)));
                float d=(centre-eye).magnitude;
                int count=d<23 ? (tree ? 12 : 8) : d<75 ? (tree ? 6 : 3) : (tree ? 3 : 1);
                if (Vector3.Dot(forward,centre-eye)<-size*3) continue;
                for (int k=0;k<count;k++)
                {
                    Vector3 contact=centre;
                    float scale=size,flame=intensity;
                    if (tree)
                    {
                        Vector3 axis=a.Node.up;
                        Vector3 d0=Direction(k*2.4f+a.Id*5);
                        Vector3 radius=a.Node.right*d0.x+a.Node.forward*d0.z;
                        float spread=Clamp01(a.Char*3);
                        float reach=Min(a.Size.y*.38f,spread*size*2.41f);
                        float h=Vector3.Dot(centre-a.Position,axis)+r.NextFloat(-1,.46f)*reach;
                        h=Clamp(h,-a.Size.y*.5f+.31f,a.Size.y*.49f);
                        contact=a.Position+axis*h+radius*(a.Size.x*.49f+spread*r.NextFloat(.02f,size*.67f));
                        scale*=r.NextFloat(.61f,1.45f);
                    }
                    else
                    {
                        Vector3 local=a.ContactLocal;
                        // Follow the grain even on a log lying on its side.
                        // Spread from the hit point, and kink the individual
                        // tongues instead of keeping one tall central flame.
                        int axis=a.Size.y>Max(a.Size.x,a.Size.z) ? 1 : a.Size.x>a.Size.z ? 0 : 2;
                        float half=Min(.49f,(.081f+1.23f*a.Char)*size/a.Size[axis]+.41f*a.Char);
                        float left=Max(-.49f,local[axis]-half),right=Min(.49f,local[axis]+half);
                        float lane=(k+r.NextFloat(.015f,.985f))/count;
                        local[axis]=Lerp(left,right,lane);
                        int other=(axis+2)%3;
                        float cross=Min(.44f,size*(.19f+a.Char*.61f)/a.Size[other]);
                        local[other]=Clamp(local[other]+cross*r.NextFloat(-1,1),-.47f,.47f);
                        contact=a.Node.TransformPoint(local);
                        if (a.Collider) contact=a.Collider.ClosestPoint(contact+Vector3.up*(size*.29f));
                        float extent=Abs(lane*2-1);
                        float pulse=.57f+.32f*Sin(a.Id+lane*10.7f+time*2.14f)+.22f*Cos(lane*39-time*4.38f);
                        float spread=Clamp01(half*3);
                        float spent=1-Clamp01(a.Fuel*4);
                        float cluster=Clamp01(pulse+.23f-.34f*extent);
                        flame*=Lerp(1,Clamp01(.19f+cluster*1.31f-.54f*spent),spread);
                        scale*=Lerp(.92f,.44f+.85f*cluster,spread)*(k%3==1 ? .63f : 1);
                    }
                    Flame(contact,wind,scale,flame,ref r);
                }
            }
            if (t.Burning>0 || t.Flowing>.001)
                for (int j=0;j<Thermal.Bands;j++)
                {
                    var stripe=t.ActiveSet(j);
                    for (int k=0;k<stripe.Count;k++)
                    {
                        int id=stripe[k];
                        var c=t.Field(id);
                        if (!c.Heat.Burning && c.Liquid<=.001f) continue;
                        Vector3 p=t.Position(id);
                        if (c.Liquid>0) Illuminate(p+Vector3.up*.43f,Clamp01(c.Liquid*5)*(.26f+c.Exposed*1.9f),id);
                        if (!c.Heat.Burning || submerged) continue;
                        float f=c.Heat.Flame;
                        Illuminate(p+Vector3.up*.48f,f*3.74f,id);
                        Vector3 delta=p-eye;
                        if (Vector3.Dot(forward,delta)<-3 || Limited) continue;
                        float distance=delta.sqrMagnitude;
                        var r=Geography.Stream(unchecked((uint)id*839+19));
                        var wind=w.Weather.WindAt(p);
                        int count=distance<19*19 ? 5 : distance<41*41 ? 3 : distance<95*95 ? 2 : 1;
                        for (int n=0;n<count;n++)
                        {
                            var start=p+new Vector3(r.NextFloat(-.47f,.47f),0,r.NextFloat(-.47f,.47f));
                            start.y=w.Basin.Height(start.x,start.z)+.035f;
                            float size=r.NextFloat(.48f,1.03f)*(1-.46f*c.Heat.Char);
                            Flame(start,wind,size,f,ref r);
                        }
                    }
                }
            Shader.SetGlobalInteger(CountId,lights);
            if (lights>0) Shader.SetGlobalVectorArray(PointsId,lightSources);
            if (submerged) return;
            var embers=t.Embers;
            for (int j=0;j<embers.Count;j++)
            {
                var a=embers[j];
                var pos=a.Position+next*a.Velocity;
                float hot=Clamp01((a.Temperature-381)*.00161f);
                if ((pos-eye).sqrMagnitude>144*144) continue;
                batch.Streak(Medium.Ember,pos,a.Velocity,.003f+hot*.006f,Alpha(new Color32(255,106,11,255),.22f+hot),hot,.009f);
            }
        }

        void Flame(Vector3 basePoint,Vector3 wind,float height,float fraction,ref Random r)
        {
            float phase=r.NextFloat(0,1);
            float wave=phase*36;
            float size=height*(.27f+.89f*fraction)*(.94f+.15f*Sin(wave+time*11)+.12f*Cos(2*wave+time*18));
            float halfWidth=size*r.NextFloat(.246f,.473f);
            Vector3 drift=Vector3.ClampMagnitude(wind*(.037f+.079f*phase),1.14f);
            var lean=Vector3.up*(1.01f-.22f*drift.magnitude)+drift;
            lean+=Direction(wave+time*4.7f)*(.076f+.11f*Sin(time*6.6f+wave));
            Vector3 side=Vector3.Cross(lean,forward);
            if (side.sqrMagnitude<.015f) side=right;
            side.Normalize();
            Vector3 high=lean*(size*.8f);
            high+=up*(size*.21f*(1-Abs(Vector3.Dot(up,Vector3.up))));
            var tint=Alpha(new Color32(255,255,255,255),Sqrt(fraction));
            int sections=(basePoint-eye).sqrMagnitude<21*21 && Quads<Capacity*.61f ? 4 : 1;
            if (sections==1)
            {
                batch.Quad(Medium.Fire,basePoint+high*.92f,side*halfWidth,high,tint,phase);
                return;
            }

            // The foot stays attached, the middle curls and higher gas is swept
            // downwind. UVs are continuous across all four segments of the sheet.
            Vector3 foot=basePoint-high*.08f;
            Vector3 a=foot-side*halfWidth,b=foot+side*halfWidth;
            float rate=time*(6+5*phase)+wave;
            for (int n=1;n<=sections;n++)
            {
                float s=n/(float)sections;
                float bend=Sin(rate-7.8f*s)+.48f*Cos(rate*.83f+12*s);
                float curl=bend*size*.157f*s;
                Vector3 end=foot+high*(2*s)+drift*(size*.68f*s*(s-1))+side*curl;
                var width=side*(halfWidth*(.86f+.14f*Sin(rate*.62f-s*6)));
                Vector3 c=end+width,d=end-width;
                batch.Segment(Medium.Fire,a,b,c,d,-1,2,2f*(n-1)/sections-1,2f/sections,tint,phase);
                a=d;
                b=c;
            }
        }

        void Smoke(Thermal heat,float next)
        {
            for (int i=0;i<heat.Smoke.Count;i++)
            {
                var a=heat.Smoke[i];
                float age=a.Age+next;
                float f=age/a.Life;
                float scale=a.Width*(.48f+2.31f*f)+age*.27f;
                Vector3 p=a.Centre+next*a.Velocity;
                Vector3 delta=p-eye;
                if (Vector3.Dot(forward,delta)<-scale || delta.sqrMagnitude>510*510) continue;
                float opacity=Ease(age*3.53f)*Ease((1-f)*1.58f)*a.Amount;
                opacity*=Clamp01(delta.magnitude/Max(.3f,scale*.74f));
                var colour=a.Pale ? new Color32(195,204,207,255) : new Color32(47,43,42,255);
                float turn=a.Seed*31+age*(.51f-a.Seed);
                var u=right*Cos(turn)+up*Sin(turn);
                var v=up*Cos(turn)-right*Sin(turn);
                batch.Quad(a.Pale ? Medium.Steam : Medium.Smoke,p,u*scale,v*scale*1.19f,
                    Alpha(colour,opacity*(a.Pale ? .47f : .69f)),a.Seed);
            }
            var vapour=heat.Mist;
            for (int i=0;i<vapour.Count;i++)
            {
                var q=vapour[i];
                float key=Repeat(39*q.Volume+.79f*q.Age,1);
                float age=q.Age+next;
                Vector3 p=q.Position+next*q.Velocity;
                if (q.Drops)
                {
                    var water=new Color32(172,211,217,126);
                    batch.Streak(Medium.Droplet,p,q.Velocity,.012f,water,key,.028f);
                }
                else
                {
                    float size=.39f+age*.46f;
                    p+=Direction(q.Volume*16428)*(.16f+.21f*age);
                    float a=Clamp01(q.Volume*200)*.149f*Ease(age*4)*Clamp01((q.Temperature-298)*.04f);
                    batch.Cloud(Medium.Steam,p,size,Alpha(new Color32(219,229,232,255),a),Repeat(q.Volume*871,1));
                }
            }
        }
    }
}
