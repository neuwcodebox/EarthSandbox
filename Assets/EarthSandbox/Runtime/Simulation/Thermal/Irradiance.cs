using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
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
        NativeArray<float> incident,grain;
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

        void PrepareGrain()
        {
            // The film samples an immutable, world-space grain pattern.
            grain=new NativeArray<float>(Side*Side,Allocator.Persistent);
            for (int z=0;z<Side;z++)
            for (int x=0;x<Side;x++)
                grain[x+z*Side]=PerlinNoise((x*Stride-Edge)*.049f+61,(z*Stride-Edge)*.049f+44);
        }

        [BurstCompile(CompileSynchronously=true,FloatMode=FloatMode.Strict)]
        struct Illuminate : IJob
        {
            public Vector3 Source;
            public float Reach,Radius,Light,Remaining;
            [ReadOnly] public NativeArray<float> Soil,Bed,Grain;
            [ReadOnly] public NativeArray<Column> Water;
            public NativeArray<float> Field;
            [WriteOnly] public NativeArray<float> Incident;
            public NativeList<int> Fires;

            float Height(int i) => Soil[2*(i%N+i/N*Basin.GroundSide)];

            public void Execute()
            {
                for (int k=0;k<Field.Length;k++)
                {
                    Incident[k]=0;
                    Field[k]*=Remaining;
                }
                int x0=Max(1,CeilToInt((Source.x+Edge-Reach)/Stride));
                int x1=Min(Side-2,FloorToInt((Source.x+Edge+Reach)/Stride));
                int z0=Max(1,CeilToInt((Source.z+Edge-Reach)/Stride));
                int z1=Min(Side-2,FloorToInt((Source.z+Edge+Reach)/Stride));
                for (int z=z0;z<=z1;z++)
                for (int x=x0;x<=x1;x++)
                {
                    int i=(x+z*N)*Stride;
                    float h=Height(i);
                    float depth=Water[i].Depth;
                    if (depth>.015f) h=Max(h,Bed[i]+depth);
                    var p=new Vector3(x*Stride-Edge,h,z*Stride-Edge);
                    var ray=Source-p;
                    float shape=Clamp01(1-ray.sqrMagnitude/(Reach*Reach));
                    if (shape<=0) continue;
                    // Nearer ground contributes first to the softened shadow.
                    float visible=1;
                    for (int j=1;j<=8;j++)
                    {
                        float u=j*.11f;
                        var q=p+ray*(u*u);
                        float floor=Height(Basin.Cell(q.x,q.z));
                        visible=Min(visible,Clamp01(.85f+(q.y-floor)*.39f));
                        if (visible==0) break;
                    }
                    int k=x+z*Side;
                    float dose=Light*shape*(.12f+.31f*shape)*(.13f+.87f*visible)*(.69f+.58f*Grain[k]);
                    if (depth>.02f) dose=Min(98,dose*.13f);
                    Incident[k]=dose;
                    Field[k]=Max(Field[k],dose);
                    if (dose>=382 && Grain[k]>=.651f && ray.sqrMagnitude>=Radius*Radius) Fires.Add(k);
                }
            }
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
                incident=new NativeArray<float>(Side*Side,Allocator.Persistent);
                var clear=skinHeat.GetRawTextureData<float>();
                for (int k=0;k<clear.Length;k++) clear[k]=0;
            }
            float reach=radius*(1.6f+1.34f*broad);
            var source=centre+Vector3.up*(radius*.57f);
            using var fires=new NativeList<int>(256,Allocator.TempJob);
            new Illuminate {
                Source=source,Radius=radius,Reach=reach,Light=light*broad,Remaining=Cooling,
                Soil=basin.Ground,Bed=basin.Water.Bed,Water=basin.Water.Cells,Grain=grain,
                Field=skinHeat.GetRawTextureData<float>(),Incident=incident,Fires=fires
            }.Run();
            lastFlash=world.Seconds;
            filmDirty=true;
            for (int j=0;j<fires.Length;j++)
            {
                int k=fires[j];
                Expose((k%Side+k/Side*N)*Stride,incident[k]);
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
