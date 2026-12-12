using UnityEngine;

namespace EarthSandbox
{
    // Higher audio frequencies use paths, independent of the low-frequency grid.
    // Speeds, transmission and the origin time are evaluated once per route.
    public static class Travel
    {
        public static float Sound(float kelvin) => Mathf.Sqrt(Mathf.Max(130,kelvin)*401.87f);

        public static float Seconds(Vector3 from,Vector3 to,float speed,Vector3 wind=default)
        {
            var d=to-from;
            float length=d.magnitude;
            return length/Mathf.Max(1,speed+Vector3.Dot(d,wind)/Mathf.Max(.01f,length));
        }

        public static float AirTime(Vector3 from,Vector3 to,Weather weather)
        {
            var mid=(from+to)*.5f;
            if (Mathf.Abs(to.y-from.y)<900)
                return Seconds(from,to,Sound(weather.Ambient(mid)),weather.WindAt(mid));
            float sum=0;
            for (int i=0;i<8;i++)
            {
                var p=Vector3.Lerp(from,to,(i+.5f)/8);
                sum+=Seconds(from,to,Sound(weather.Ambient(p)),weather.WindAt(p))*.125f;
            }
            return sum;
        }
    }
}
