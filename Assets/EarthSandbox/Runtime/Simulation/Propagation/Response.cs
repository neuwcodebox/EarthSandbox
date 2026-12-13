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
                int g=(x*2+1)/3+((z*2+1)/3)*GroundN;
                float2 strain=new float2(Wave[g-1]-Wave[g+1],Wave[g-GroundN]-Wave[g+GroundN]);
                strain+=new float2(Shear[g-GroundN]-Shear[g+GroundN],Shear[g+1]-Shear[g-1]);
                float2 air=new float2(Wind[k-1]-Wind[k+1],Wind[k-AirN]-Wind[k+AirN]);
                float4 q=Motion[k];
                q.xz=q.xz*.84f+strain*.011f;
                q.y=q.y*.82f+Wave[g]*.011f;
                q.w=q.w*.78f+math.length(air)*.0012f;
                Motion[k]=math.clamp(q,new float4(-.067f,-.049f,-.067f,0),new float4(.067f,.049f,.067f,4));
            }
        }
    }
}
