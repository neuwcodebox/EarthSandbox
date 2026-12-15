using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    /// <summary>Offshore wave components approach the generated coastline at a fixed bearing.
    /// The mesh seaward of the simulated basin uses the same phases. Inside,
    /// topography, currents and reflected waves determine the surface.</summary>
    public struct Swell
    {
        public float4 Amplitude,Phase,Across,Along;
        float4 characteristic,sideways;
        public Surge A,B;
        internal float LongHead => Surge.HeadFactor*max(A.Height,B.Height);

        internal float CoastSpeed(float bed)
        {
            float depth=max(0,-bed);
            return sqrt(9.81f*(depth+LongHead*saturate(depth*.25f)));
        }

        public static Swell Offshore(Vector2 wind,float2 seed,float seconds,float angle=0)
        {
            // Keep directions fixed as the weather changes so the front never
            // rotates through the beach. Variations in fetch affect wave energy.
            var bearing=new float4(.18f,-.35f,.52f,-.69f);
            var normal=sqrt(1-bearing*bearing);
            if (angle!=0)
            {
                sincos(angle,out float s,out float c);
                float4 turned=bearing*c-normal*s;
                normal=bearing*s+normal*c;
                bearing=turned;
            }
            var frequency=new float4(.87f,1.19f,1.58f,2.13f);
            float4 k=frequency/12.12f;
            var u=new float2(wind.x,wind.y);
            var fetch=max(0,bearing*u.x+normal*u.y);
            float4 growth=saturate((.44f*length(u)+fetch)/18);
            var height=(.112f+.81f*growth)*new float4(.41f,.31f,.22f,.17f);
            height*=smoothstep(0,3,seconds);
            return new Swell
            {
                Amplitude=height,Across=k*bearing,Along=k*normal,
                Phase=frequency*seconds+.183f*new float4(seed.x,seed.y,-seed.x,-seed.y),
                characteristic=height*(1+normal),sideways=height*bearing
            };
        }

        // Beyond the active footprint the camera can still dive. Match the
        // analytic extension and boundary correction used by EarthWater.
        public static SurfaceSample Observe(Experiment world,Vector3 point)
        {
            var b=world.Basin;
            if (Basin.Contains(point.x,point.z)) return world.Surface.Sample(b,point);
            if (point.y>100) return default;
            float2 p=new float2(point.x,point.z);
            float2 edge=clamp(p,-Basin.Radius,Basin.Radius);
            float r=distance(p,edge);
            var swell=world.VisibleSea;
            float h=swell.Level(p)*(1-smoothstep(245,624,r))+swell.LongWave(p);
            if (r<24)
            {
                var border=world.Surface.Sample(b,new Vector3(edge.x,0,edge.y));
                if (border.HasSurface)
                {
                    float2 outward=(p-edge)/r;
                    float2 inner=edge-outward;
                    var next=world.Surface.Sample(b,new Vector3(inner.x,0,inner.y));
                    float slope=0;
                    if (next.HasSurface)
                    {
                        float2 a=edge+.5f*outward,c=edge-.5f*outward;
                        float analytic=swell.Level(a)+swell.LongWave(a)-swell.Level(c)-swell.LongWave(c);
                        slope=clamp(border.Level-next.Level-analytic,-.75f,.75f);
                    }
                    float u=r/24;
                    float residual=border.Level-swell.Level(edge)-swell.LongWave(edge);
                    h+=(1-u)*(1-u)*((1+2*u)*residual+r*slope);
                }
            }
            return new SurfaceSample { Level=h,Depth=max(0,h-b.Shape.Elevation(p)) };
        }

        float LongWave(float2 p)
        {
            float2 outside=p-clamp(p,-Basin.Radius,Basin.Radius);
            return A.Level(p)*(1-smoothstep(0,36,dot(outside,A.Direction)))+
                   B.Level(p)*(1-smoothstep(0,36,dot(outside,B.Direction)));
        }

        float Level(float2 p) => dot(Amplitude,sin(Phase-Across*p.x-Along*(p.y+Basin.Radius)));

        // The normal discharge carried by the prescribed wave plus its free
        // surface, expressed in metres before multiplying by local wave speed.
        public float Incident(float x) => dot(characteristic,sin(Phase-Across*x))+
            A.Incident(float2(x,-Basin.Radius),float2(0,1))+B.Incident(float2(x,-Basin.Radius),float2(0,1));

        public float Incident(float x,float z,float inwardX,float inwardZ)
        {
            var scale=Amplitude+inwardX*sideways+inwardZ*(characteristic-Amplitude);
            float2 p=float2(x,z-Basin.Radius),n=float2(inwardX,inwardZ);
            return dot(scale,sin(Phase-Across*x-Along*z))+A.Incident(p,n)+B.Incident(p,n);
        }
    }
}
