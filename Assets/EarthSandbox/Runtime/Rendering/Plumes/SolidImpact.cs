using UnityEngine;
using Random = Unity.Mathematics.Random;

namespace EarthSandbox
{
    sealed partial class Traces
    {
        static readonly Color32 loam=new Color32(107,83,58,255);
        static readonly Color32 sand=new Color32(148,123,89,255);
        static readonly Color32 suspended=new Color32(59,55,36,255);

        void Impact(in Signal e,float age,float detail,bool wet,ref Random r)
        {
            bool soil=e.Kind==Occurrence.Raise || e.Kind==Occurrence.Excavate;
            var normal=e.Normal.sqrMagnitude<.1f ? Vector3.up : e.Normal;
            var deflection=Vector3.ProjectOnPlane(e.Motion,normal);
            float impulse=soil ? Mathf.Min(4,e.Radius) : e.Motion.magnitude;
            float extent=Mathf.Clamp(e.Radius,.085f,5);
            float scale=Mathf.Min(2.85f,Mathf.Pow(e.Energy*.000012f,.36f));
            float force=Mathf.Min(1.85f,impulse*.22f);
            float strength=scale*force;
            if (strength<.005f) return;
            float cloudExtent=wet ? .45f+scale*.54f : .24f+scale*.57f;
            float dust=wet ? 1 : 1-.98f*e.Wetness;
            int count=(int)(detail*(12+35*strength));
            var curl=wet ? Vector3.zero : e.Wind;
            float life=wet ? 9 : 4.8f;
            for (int i=0;i<count && !Limited;i++)
            {
                float seed=r.NextFloat();
                var radial=Direction(seed*Mathf.PI*2);
                float magnitude=r.NextFloat(.11f,.94f);
                var source=radial*(extent*magnitude*(soil || wet ? 1 : .54f));
                float lift=r.NextFloat(.08f,1.55f);
                float emission=r.NextFloat(0,.09f);
                float duration=life*r.NextFloat(.41f,1);
                float size=r.NextFloat(.25f,1);
                float t=age-emission;
                if (t<0 || t>duration) continue;
                var velocity=radial*(magnitude*(wet ? 3.2f : 1.68f))+normal*lift+deflection*.09f;
                float f=t/duration;
                float span=t/(1+t*1.51f);
                var p=e.At+source+velocity*(span*cloudExtent*(wet ? .64f : 1.93f));
                var drift=curl*(t-span)*(.25f+.13f*size);
                p+=drift+Vector3.up*(wet ? .15f*span-.03f*t : .16f*t);
                float width=cloudExtent*size*(.32f+Mathf.Sqrt(t)*.83f);
                float opacity=Ease(t*19)*(1-Ease(f))*dust*Mathf.Min(.88f,.14f+.38f*strength);
                Cloud(wet ? Medium.Silt : Medium.Dust,p,width,Alpha(wet ? suspended : sand,opacity*(wet ? .72f : .63f)),seed+span*.31f);
            }
            if (age>1.94f || wet) return;
            int chips=(int)(detail*(7+35*strength));
            for (int i=0;i<chips && !Limited;i++)
            {
                float seed=r.NextFloat();
                var radial=Direction(seed*Mathf.PI*2);
                var offset=radial*extent*r.NextFloat(0,soil?.83f:.19f);
                float speed=Mathf.Min(12,.28f*impulse+1.76f);
                var v=speed*(normal*r.NextFloat(.13f,1.04f)+radial*r.NextFloat(.12f,.76f))+deflection*.25f;
                var p=e.At+offset+v*age-Vector3.up*(4.905f*age*age);
                if (Vector3.Dot(p-e.At-offset,normal)<-.01f) continue;
                var size=Mathf.Min(.078f,.027f+.025f*extent)*(.27f+seed*seed);
                Streak(Medium.Chip,p,v-Vector3.up*(Gravity*age),size,
                    Alpha(seed>.4f ? loam : sand,Ease((1.94f-age)*3)),seed+age*1.1f,.0025f);
            }
        }
    }
}
