using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    public sealed partial class Thermal
    {
        // Aerosol history has no mass in the water solver. Droplets containing
        // recoverable liquid use Parcel. Only Cinder can ignite a new surface.
        public struct Puff
        {
            public Vector3 Centre,Velocity;
            public float Age,Life,Width,Amount,Seed;
            public bool Pale;
        }

        internal const int MaxSmoke=2048;
        readonly List<Puff> smoke=new List<Puff>(MaxSmoke);
        internal void CopySmoke(Puff[] target)=>smoke.CopyTo(target);
        public IReadOnlyList<Puff> Smoke => smoke;

        void Emit(Vector3 point,int id,float size,float flame,float charred,float temperature,float steam,bool crown)
        {
            if (smoke.Count>=MaxSmoke) return;
            float hot=Clamp01((temperature-336)*.0036f);
            float smoulder=hot*Clamp01(charred*6);
            float density=Max(flame,smoulder*.48f);
            bool pale=steam>density*.56f && steam>.056f;
            if (pale) density=steam;
            if (density<.05f) return;
            int interval=crown ? 2 : (size<.54f ? 4 : 5);
            interval+=smoke.Count/570;
            if (SpreadKey(id,world.Tick,interval)!=0) return;
            uint key=unchecked((uint)(id*379+world.Tick*64743+1285));
            var r=Geography.Stream(key);
            float lift=crown ? 3.92f : pale ? 1.36f : 2.47f;
            float width=Max(.19f,size);
            Vector3 offset=new Vector3(r.NextFloat(-.32f,.32f),r.NextFloat(.03f,.24f),r.NextFloat(-.32f,.32f));
            smoke.Add(new Puff
            {
                Centre=point+offset*width,
                Velocity=Vector3.up*(lift*r.NextFloat(.69f,1.35f))+offset*1.14f,
                Age=0,Life=r.NextFloat(.74f,1.23f)*(pale ? 1.46f : crown ? 6.1f : 4.26f),
                Width=width,Amount=density,Seed=r.NextFloat(0,1),Pale=pale
            });
        }

        void CarrySmoke()
        {
            for (int j=smoke.Count-1;j>=0;j--)
            {
                var s=smoke[j];
                var air=weather.At(s.Centre);
                s.Age+=Dt*(1+air.w*(s.Pale ? .37f : .83f));
                if (s.Age>=s.Life)
                {
                    smoke[j]=smoke[^1];
                    smoke.RemoveAt(smoke.Count-1);
                    continue;
                }
                float f=s.Age/s.Life;
                float rise=s.Pale ? .83f : 1.41f+s.Width*.49f;
                float phase=37*s.Seed+s.Age*1.67f;
                Vector3 eddy=new Vector3(Sin(phase),Cos(phase*.93f),Cos(phase*.77f));
                var velocity=new Vector3(air.x,0,air.y)*(.41f+f*.43f)+Vector3.up*rise*(1-.68f*f);
                velocity+=eddy*(.47f+.84f*f);
                s.Velocity=Vector3.Lerp(s.Velocity,velocity,Dt*1.43f);
                s.Centre+=s.Velocity*Dt;
                s.Centre.y=Max(s.Centre.y,basin.Height(s.Centre.x,s.Centre.z)+.08f);
                smoke[j]=s;
            }
        }
    }
}
