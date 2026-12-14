using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    // A finite train of long waves in deep water. Distances are measured
    // along/across the ray, not in the local coordinates of an edge.
    public struct Surge
    {
        public float2 Entry,Direction;
        public float Height,Radius,Period,Speed,Travel;
        public int Count;
        internal const float HeadFactor=.22f;
        public float First => -Travel/Speed;
        public bool Active => Count>0 && Travel<Speed*Period*(Count-.25f)+Basin.Span*1.42f;

        public static Surge Plan(Basin b,Intervention a)
        {
            float2 at=new float2(a.Point.x,a.Point.z);
            float2 dir=normalizesafe(new float2(a.Direction.x,a.Direction.z));
            bool auto=lengthsq(dir)<.1f;
            float score=float.MaxValue;
            float2 entry=default,heading=default;
            const int r=Basin.Radius,n=Basin.Side;
            var bed=b.Water.Bed;
            // A manual bearing is never snapped to a cardinal direction.
            // Find the closest open inlet to the requested line of travel.
            for (int face=0;face<4;face++)
            {
                float2 inward=face==0 ? float2(0,1) : face==1 ? float2(0,-1) :
                    face==2 ? float2(1,0) : float2(-1,0);
                if (!auto && dot(inward,dir)<=.001f) continue;
                int begin=face==1 ? n*(n-1) : face==3 ? n-1 : 0;
                for (int k=0;k<n;k++)
                {
                    float depth=-bed[begin+k*(face>=2 ? n : 1)];
                    if (depth<.02f) continue;
                    float2 p=-inward*r+(face>=2 ? float2(0,k-r) : float2(k-r,0));
                    if (b.Shape.ThroughRiver && p.y>b.Shape.Mouth) continue;
                    float2 delta=at-p;
                    float2 d=auto ? normalizesafe(delta+inward*32,inward) : dir;
                    float side=abs(delta.x*d.y-delta.y*d.x);
                    float cost=(auto ? length(delta) : side+max(0,-dot(delta,d))*.7f)
                        +33/(1+depth)+9*(1-dot(d,inward));
                    if (cost>=score) continue;
                    heading=d;
                    entry=p;
                    score=cost;
                }
            }
            if (score==float.MaxValue) return default;
            float height=clamp(a.Strength,.2f,45);
            // Match the shelf's long-wave celerity at the selected inlet.
            int mouth=Basin.Cell(entry.x,entry.y);
            float speed=sqrt(9.81f*(clamp(-bed[mouth],8,25)+HeadFactor*height));
            float period=clamp(a.Duration,7,30);
            // Start the entire oblique front offshore, including the wing
            // closest to a corner. Sample the perimeter only while aiming.
            float width=clamp(a.Radius,42,900);
            float travel=-110-.31f*period*speed;
            for (int k=-r;k<=r;k+=12)
            {
                Approach(float2(k,-r));
                Approach(float2(k,r));
                Approach(float2(-r,k));
                Approach(float2(r,k));
            }
            void Approach(float2 point)
            {
                float2 offset=point-entry;
                float side=abs(offset.x*heading.y-offset.y*heading.x);
                if (side<=width)
                    travel=min(travel,dot(offset,heading)-.00012f*side*side-52-.44f*speed*period);
            }
            return new Surge { Entry=entry,Direction=heading,Height=height,Radius=width,
                Speed=speed,Period=period,Count=clamp(a.Count,1,5),Travel=travel };
        }

        public Surge At(float seconds)
        {
            var s=this;
            s.Travel+=Speed*seconds;
            return s.Active ? s : default;
        }

        // Same compact crest and leading/trailing troughs in EarthWater.
        public float Level(float2 p)
        {
            if (Count==0) return 0;
            float2 d=p-Entry;
            float across=dot(d,float2(-Direction.y,Direction.x));
            float warp=.00012f*across*across+4*sin(across*.039f)+1.46f*sin(across*.103f);
            float t=(Travel-dot(d,Direction)+warp)/(Speed*Period);
            int j=clamp((int)floor(t+.44f),0,Count-1);
            t-=j;
            if (abs(across)>=Radius || t<-.44f || t>.56f) return 0;
            float pulse=1-smoothstep(0,1,abs(t)/(t<0 ? .285f : .35f));
            pulse-=.19f*(1-smoothstep(0,.138f,abs(t+.302f)))+.16f*(1-smoothstep(0,.12f,abs(t-.44f)));
            float scale=j==0 ? (Count>1 ? .82f : 1) : 1/(1+.23f*(j-1));
            return Height*scale*pulse*(.93f+.07f*cos(across*.052f))*(1-smoothstep(.48f,1,abs(across)/Radius));
        }

        public float Incident(float2 p,float2 inward)
        {
            float incidence=dot(Direction,inward);
            return incidence>0 ? Level(p)*(1+incidence)*smoothstep(0,.18f,incidence) : 0;
        }
    }

    public sealed class SeaEvents
    {
        Surge first,second;
        float start,other;
        public int Slots(float time) => (first.At(time-start).Active ? 1 : 0)+(second.At(time-other).Active ? 1 : 0);
        public void Launch(Surge wave,float time)
        {
            if (!first.At(time-start).Active) { first=wave;start=time; }
            else { second=wave;other=time; }
        }
        public void Stop() => first=second=default;
        public Swell Apply(Swell swell,float time)
        {
            swell.A=first.At(time-start);
            swell.B=second.At(time-other);
            return swell;
        }
    }
}
