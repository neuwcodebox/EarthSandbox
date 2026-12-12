using UnityEngine;

namespace EarthSandbox
{
    // Instantaneous wetted section for the spray, cavity and near-field ripples.
    internal readonly struct WaterEntry
    {
        const float Gravity=9.81f;
        public readonly float Speed, Radius, Kick, Crossing, Seal, Stretch, Depth, Pinch, Tear;
        public readonly Vector3 Side, Half, Centre, Drive;

        public WaterEntry(in Signal e,float t)
        {
            float down=Mathf.Abs(e.Motion.y);
            float speed=Mathf.Min(46,down);
            Depth=e.Depth;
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
            // Limit the whole incident vector together to keep its impact angle.
            var drift=new Vector3(e.Motion.x,0,e.Motion.z)*(speed/Mathf.Max(.01f,down));
            Drive=Vector3.ClampMagnitude(drift,speed*1.4f);
            Centre=e.At+e.Offset*Mathf.SmoothStep(0,1,span/(.8f*Radius+2*axis.y)) + Drive*Mathf.Min(t,.55f*Radius/(speed+1));
            float depth=Mathf.Clamp01(e.Depth/Mathf.Max(.15f,1.06f*Radius));
            Radius=Mathf.Min(Radius,Mathf.Max(.14f,e.Depth*1.53f));
            Kick=Mathf.Min(speed,9+6*Mathf.Sqrt(Radius))*Mathf.Sqrt(depth)
                *Mathf.Clamp(Mathf.Sqrt(Radius/.91f),.25f,1.18f)
                *Mathf.Min(1,Mathf.Sqrt(e.Energy/(1420*e.Radius*e.Radius*e.Radius+2)));
            Seal=Mathf.Sqrt(2.7f*Radius/Gravity)*Mathf.Lerp(.55f,1.2f,Mathf.Clamp01(Kick/14));
            Tear=Mathf.SmoothStep(0,1,(speed*speed/(Gravity*Radius+.01f)-16)/32);
            float density=e.Energy/(.5f*speed*speed+1)/Mathf.Pow(e.Radius/.67f,3);
            Pinch=Mathf.SmoothStep(0,1,(density-650)/1200)*Mathf.SmoothStep(0,1,(Kick/(e.Motion.magnitude+.1f)-.32f)*1.7f)
                *Mathf.SmoothStep(0,1,e.Depth/(Radius*4))*(1-Tear);
        }
    }
}
