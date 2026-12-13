using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace EarthSandbox
{
    // Damped motion of anchored surfaces and foliage. Physical failure uses
    // the fields directly, independent of whether this displacement is visible.
    [BurstCompile(CompileSynchronously=true)]
    internal struct Response : IJob
    {
        [ReadOnly] public NativeArray<float> Wind,Wave,Shear;
        public NativeArray<float4> Motion;
        public int AirN,GroundN;
        public bool Clear;
        float3 Sample(int g)
        {
            return new float3(Wave[g-1]-Wave[g+1]+Shear[g-GroundN]-Shear[g+GroundN],
                Wave[g],Wave[g-GroundN]-Wave[g+GroundN]+Shear[g+1]-Shear[g-1]);
        }

        public void Execute()
        {
            if (Clear)
            {
                for (int k=0;k<Motion.Length;k++) Motion[k]=default;
                return;
            }
            for (int z=1;z<AirN-1;z++)
            for (int x=1;x<AirN-1;x++)
            {
                int k=x+z*AirN;
                // Interpolate the 6 m bed onto the 4 m display grid.
                int gx=math.clamp(x*2/3,1,GroundN-3),gz=math.clamp(z*2/3,1,GroundN-3);
                int g=gx+gz*GroundN;
                float u=math.saturate((x*2-gx*3)/3f),v=math.saturate((z*2-gz*3)/3f);
                float3 bed=math.lerp(math.lerp(Sample(g),Sample(g+1),u),
                    math.lerp(Sample(g+GroundN),Sample(g+GroundN+1),u),v);
                float2 air=new float2(Wind[k-1]-Wind[k+1],Wind[k-AirN]-Wind[k+AirN]);
                float4 q=Motion[k];
                q.xyz=q.xyz*new float3(.84f,.82f,.84f)+bed*.011f;
                q.w=q.w*.78f+math.length(air)*.0012f;
                Motion[k]=math.clamp(q,new float4(-.067f,-.049f,-.067f,0),new float4(.067f,.049f,.067f,4));
            }
        }
    }
}
