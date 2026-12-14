using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    public sealed partial class Thermal
    {
        // Brief surface heating need not wake every metre of a valley.
        // Sample a coarse skin once at illumination, then cool it lazily.
        // Actual ignitions join the normal metre-scale material solver.
        const int Stride=4, Side=(N-1)/Stride+1;
        Texture2D skinHeat;
        float[] incident;
        bool filmDirty;
        float lastFlash;
        float Cooling => Exp(-.163f*(world.Seconds-lastFlash));

        float Film(Vector3 p) => skinHeat.GetPixelBilinear(
            .5f+p.x/(Stride*Side),.5f+p.z/(Stride*Side)).r;

        // Cooling the surface also cools its transient skin, without
        // bringing old pulses back when another flash overlaps this one.
        void ChillFilm(Vector3 point,float radius,float change)
        {
            if (!skinHeat || world.Seconds-lastFlash>=45) return;
            var field=skinHeat.GetRawTextureData<float>();
            float delta=change/Cooling;
            int cx=RoundToInt((point.x+Edge)/Stride),cz=RoundToInt((point.z+Edge)/Stride);
            int n=CeilToInt(radius/Stride);
            for(int z=Max(0,cz-n);z<=Min(Side-1,cz+n);z++)
            for(int x=Max(0,cx-n);x<=Min(Side-1,cx+n);x++)
            {
                float dx=x*Stride-Edge-point.x,dz=z*Stride-Edge-point.z;
                float w=DistanceWeight(dx*dx+dz*dz,Max(radius,Stride));
                int i=x+z*Side;
                field[i]=Max(0,field[i]+delta*w);
            }
            filmDirty=true;
        }

        void Irradiate(Vector3 centre,float radius,float light)
        {
            float broad=SmoothStep(0,1,radius/98);
            if (broad<.012f) return;
            if (!skinHeat)
            {
                skinHeat=new Texture2D(Side,Side,TextureFormat.RFloat,false,true)
                {
                    name="Residual radiant warmth",wrapMode=TextureWrapMode.Clamp,
                    filterMode=FilterMode.Bilinear
                };
                incident=new float[Side*Side];
                var clear=skinHeat.GetRawTextureData<float>();
                for (int k=0;k<clear.Length;k++) clear[k]=0;
            }
            var field=skinHeat.GetRawTextureData<float>();
            System.Array.Clear(incident,0,incident.Length);
            float remaining=Cooling;
            for (int k=0;k<field.Length;k++) field[k]*=remaining;
            lastFlash=world.Seconds;
            filmDirty=true;
            float reach=radius*(1.6f+1.34f*broad);
            var source=centre+Vector3.up*(radius*.57f);
            int x0=Max(1,CeilToInt((centre.x+Edge-reach)/Stride));
            int x1=Min(Side-2,FloorToInt((centre.x+Edge+reach)/Stride));
            int z0=Max(1,CeilToInt((centre.z+Edge-reach)/Stride));
            int z1=Min(Side-2,FloorToInt((centre.z+Edge+reach)/Stride));
            for (int z=z0;z<=z1;z++)
            for (int x=x0;x<=x1;x++)
            {
                int i=(x+z*N)*Stride;
                var p=Position(i);
                var ray=source-p;
                float shape=Clamp01(1-ray.sqrMagnitude/(reach*reach));
                if (shape<=0) continue;
                // A ridge breaks up the illuminated area. Test the nearest
                // ground first and soften the edge across adjacent samples.
                float visible=1;
                for(int j=1;j<=8;j++)
                {
                    float u=j*.11f;
                    var q=p+ray*(u*u);
                    float h=Floor(Basin.Cell(q.x,q.z));
                    visible=Min(visible,Clamp01(.85f+(q.y-h)*.39f));
                    if (visible==0) break;
                }
                bool wet=basin.Water.Cells[i].Depth>.02f;
                float grain=PerlinNoise(p.x*.049f+61,p.z*.049f+44);
                float dose=light*broad*shape*(.12f+.31f*shape)*(.13f+.87f*visible)*(.69f+.58f*grain);
                if (wet) dose=Min(98,dose*.13f);
                int k=x+z*Side;
                incident[k]=dose;
                field[k]=Max(field[k],dose);
                if (dose<382 || wet || grain<.651f || ray.sqrMagnitude<radius*radius) continue;
                Expose(i,dose);
            }

            // Warm real pieces at their exposed sides. Keep the existing
            // full-strength core, with no double dose on its objects.
            foreach (var part in world.Pieces.All)
            {
                if (part.Removed || part.InWater) continue;
                Vector3 p=part.Support==Fixing.Rooted ? part.Origin : part.Position;
                float d=(p-centre).sqrMagnitude;
                if (d>reach*reach || d<radius*radius) continue;
                int x=Clamp(RoundToInt((p.x+Edge)/Stride),0,Side-1);
                int z=Clamp(RoundToInt((p.z+Edge)/Stride),0,Side-1);
                float dose=incident[x+z*Side];
                if (dose<136) continue;
                // A thick trunk retains a cooler interior than the thin
                // surface film. Overlapping pulses share the hottest face.
                if (part.Kind==PieceKind.Tree) dose*=Lerp(1,.57f,Clamp01(part.Size.x));
                float gain=dose-Max(0,part.Flux);
                if (gain>0)
                    Receive(part,p+(source-p).normalized*Min(.45f,part.Size.x*.5f),gain,part.Size.magnitude*.54f);
            }
        }
    }
}
