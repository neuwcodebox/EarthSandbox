using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    /// <summary>
    /// The suspended phase travels on the same four faces as water. Fine bed changes
    /// accumulate in metres until a patch is thick enough to recook its contact surface.
    /// All inventories are bulk cubic metres at the same packing fraction.
    /// </summary>
    public sealed class Sediment : IDisposable
    {
        const int N=Basin.Side, G=Basin.GroundSide, Interval=6, Width=32;
        const int Across=Basin.Span/Width;
        const float Threshold=.012f;
        readonly Basin basin;
        readonly Earthworks terrain;
        public NativeArray<float> Pending, LayerDepth;
        NativeArray<int> patch;
        NativeArray<double> totals;
        int next;
        public double Lifted { get; private set; }
        public double Settled { get; private set; }
        public double Applied { get; private set; }
        public double Slid { get; private set; }
        public double Exported => -basin.Water.BoundarySediment;
        public double Carried { get; private set; }
        public int Published { get; private set; }

        public Sediment(Basin basin,Earthworks terrain)
        {
            this.basin=basin;
            this.terrain=terrain;
            LayerDepth=new NativeArray<float>(N*N,Allocator.Persistent);
            Pending=new NativeArray<float>(N*N,Allocator.Persistent);
            patch=new NativeArray<int>(Across*Across,Allocator.Persistent);
            totals=new NativeArray<double>(4,Allocator.Persistent);
        }

        public double Suspended()
        {
            double sum=0;
            foreach (var c in basin.Water.Cells) sum+=c.Silt;
            return sum;
        }

        public double FineBed()
        {
            double sum=0;
            foreach (var d in Pending) sum+=d;
            return sum;
        }

        public void Step(long tick)
        {
            if (tick%Interval==0)
            {
                new Exchange
                {
                    Cells=basin.Water.Cells, Original=basin.Original, Ground=basin.Ground,
                    Deposit=LayerDepth, Accumulation=Pending, Dirty=patch, Total=totals,
                    Sweep=(int)(tick/Interval&3)
                }.Run();
                Lifted+=totals[0];
                Settled+=totals[1];
                Carried=totals[2];
                Slid+=totals[3];
            }
            // Keep individual cooking bursts small under a dam break. Unpublished
            // volume stays on the ledger and is available for subsequent transport.
            for (int j=0;j<patch.Length;j++)
            {
                int k=next;
                next=(next+1)%patch.Length;
                if (patch[k]==0) continue;
                Commit(k);
                break;
            }
        }

        // Only a blow against the bed stirs a patch by contact. Crossing the free
        // surface may influence erosion indirectly if it actually accelerates the flow.
        public void Stir(Vector3 at,float radius,float energy)
        {
            if (energy<4) return;
            float width=clamp(radius*1.79f,1.16f,6.9f);
            float amount=min(.15f,.00041f*sqrt(energy));
            int x0=Basin.Cell(at.x,at.z)%N;
            int z0=Basin.Cell(at.x,at.z)/N;
            int s=(int)ceil(width);
            for (int z=max(1,z0-s);z<=min(N-2,z0+s);z++)
            for (int x=max(1,x0-s);x<=min(N-2,x0+s);x++)
            {
                float dx=x-Basin.Radius-at.x,dz=z-Basin.Radius-at.z;
                float falloff=saturate(1-(dx*dx+dz*dz)/(width*width));
                if (falloff==0) continue;
                int id=x+z*N;
                var c=basin.Water.Cells[id];
                if (c.Depth<.041f) continue;
                int p=x*2+z*2*G;
                float reserve=max(0,basin.Ground[p]-basin.Original[p]+1.24f+Pending[id]);
                float suspended=min(reserve,min(.12f*c.Depth,amount*falloff));
                if (suspended<.000001f) continue;
                c.Silt+=suspended;
                basin.Water.Cells[id]=c;
                Pending[id]-=suspended;
                LayerDepth[id]-=suspended;
                Lifted+=suspended;
                Carried+=suspended;
                if (abs(Pending[id])>=Threshold) patch[x/Width+z/Width*Across]=1;
            }
        }

        void Commit(int sector)
        {
            patch[sector]=0;
            int left=sector%Across*Width, near=sector/Across*Width;
            int count=0;
            Vector2 lo=Vector2.one*Basin.Radius,hi=-lo;
            double volume=0;
            for (int z=max(1,near);z<near+Width;z++)
            for (int x=max(1,left);x<left+Width;x++)
            {
                int i=z*N+x;
                float dh=Pending[i];
                if (abs(dh)<Threshold) continue;
                float used=terrain.Exchange(x,z,dh);
                Pending[i]=dh-used;
                if (used==0) continue;
                count++;
                volume+=used;
                var q=Basin.XZ(i);
                lo=Vector2.Min(lo,q);
                hi=Vector2.Max(hi,q);
            }
            if (count==0) return;
            terrain.Include(new EditRegion(lo-Vector2.one*.5f,hi+Vector2.one*.5f,count,(float)volume));
            Applied+=volume;
            Published+=count;
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Exchange : IJob
        {
            public NativeArray<Column> Cells;
            [ReadOnly] public NativeArray<float> Original,Ground;
            public NativeArray<float> Deposit,Accumulation;
            public NativeArray<int> Dirty;
            [WriteOnly] public NativeArray<double> Total;

            public int Sweep;

            // Only unconfined fill can avalanche. The generated substrate and excavated
            // joint blocks keep their own strength and are handled by the support solver.
            float Slump(int x,int z,int i,int k,float available,float level)
            {
                float limit=Cells[i].Depth>.034f ? .79f : .94f;
                float tooSteep=0;
                int destination=i;
                for (int row=-1;row<=1;row++)
                for (int column=-1;column<=1;column++)
                {
                    if (row==0 && column==0) continue;
                    int j=i+row*N+column;
                    float distance=row*column==0 ? 1 : 1.41421356f;
                    float h=Ground[k+row*2*G+column*2]+Accumulation[j];
                    float grade=(level-h)/distance-limit;
                    if (grade<=tooSteep) continue;
                    tooSteep=grade;
                    destination=j;
                }
                if (tooSteep<=.009f) return 0;
                float quantity=min(available,min(.133f,tooSteep*.17f));
                Accumulation[i]-=quantity;
                Accumulation[destination]+=quantity;
                Dirty[x/Width+z/Width*Across]=1;
                Dirty[(destination%N)/Width+(destination/N)/Width*Across]=1;
                return quantity;
            }

            public void Execute()
            {
                const float dt=SimulationClock.StepSeconds*Interval;
                double eroded=0,settled=0,suspended=0;
                for (int z=0;z<N;z++)
                for (int x=0,i=z*N;x<N;x++,i++)
                {
                    var c=Cells[i];
                    if (c.Depth<.024f && c.Silt<=0) continue;
                    if (z==0 || x==0 || z==N-1 || x==N-1)
                    {
                        suspended+=c.Silt;
                        continue;
                    }
                    float h=max(.075f,c.Depth);
                    float2 flux=new float2(c.X+Cells[i-1].X,c.Z+Cells[i-N].Z);
                    float v2=dot(flux,flux)*.25f/(h*h);
                    if (v2<.1225f && c.Silt==0) continue;
                    int k=x*2+z*2*G;
                    float top=Ground[k]+Accumulation[i];
                    float cut=Original[k]-top;
                    float loose=saturate(-cut*6+max(0,Deposit[i])*19);
                    float slope=abs(Original[k-1]-Original[k+1])+abs(Original[k-G]-Original[k+G]);
                    float rock=smoothstep(.8f,2.3f,cut+.55f*slope);
                    float hold=lerp(.96f+.39f*saturate(slope)+2.3f*rock,.43f,loose);
                    // Attenuate free-surface disturbances over deep beds. The material
                    // capacity vanishes smoothly at the entrainment threshold.
                    float stress=max(0,v2/(1+.36f*h)-hold*hold);
                    float capacity=min(.091f,.017f*stress)*min(h,1.7f)*(1-.94f*rock);
                    float move=0;
                    if (capacity>c.Silt && c.Depth>.034f)
                    {
                        float reserve=max(0,min(top+74,2.42f-cut));
                        move=min(reserve,min(.048f*dt,(capacity-c.Silt)*dt*(.45f+.76f*loose)));
                        eroded+=move;
                    }
                    else if (c.Silt>0)
                    {
                        // Two settling times in one conserved load. Coarse material
                        // drops out quickly. The last dilute fraction can travel
                        // beyond the bar without allocating a second flow grid.
                        float excess=max(0,c.Silt-capacity);
                        float fine=min(excess,h*.00056f);
                        float coarseFall=saturate(dt*(.37f+.15f*rock)/h);
                        float fineFall=saturate(dt*.0037f/(h*(1+1.8f*v2)));
                        float fall=c.Depth<.024f ? excess : (excess-fine)*coarseFall+fine*fineFall;
                        move=-min(max(0,185-top),fall);
                        settled-=move;
                    }
                    c.Silt+=move;
                    Cells[i]=c;
                    suspended+=c.Silt;
                    Accumulation[i]-=move;
                    Deposit[i]-=move;
                    if (abs(Accumulation[i])>=Threshold) Dirty[x/Width+z/Width*Across]=1;
                }
                Total[0]=eroded;
                Total[1]=settled;
                Total[2]=suspended;
                double moved=0;
                // Use four offset sweeps so a parcel cannot cross an entire slope in
                // a single update merely because it lies along the traversal direction.
                for (int z=2+(Sweep>>1);z<N-2;z+=2)
                for (int x=2+(Sweep&1);x<N-2;x+=2)
                {
                    int i=x+z*N,k=x*2+z*2*G;
                    float level=Ground[k]+Accumulation[i];
                    float mobile=level-Original[k];
                    if (mobile>.04f) moved+=Slump(x,z,i,k,mobile,level);
                }
                Total[3]=moved;
            }
        }

        public void Dispose()
        {
            if (Pending.IsCreated) Pending.Dispose();
            if (LayerDepth.IsCreated) LayerDepth.Dispose();
            if (patch.IsCreated) patch.Dispose();
            if (totals.IsCreated) totals.Dispose();
        }

        internal void Record(RecordBuffer r)
        {
            Lifted=r.Value(Lifted);
            Settled=r.Value(Settled);
            Applied=r.Value(Applied);
            Slid=r.Value(Slid);
            Carried=r.Value(Carried);
            Published=r.Value(Published);
            if (!r.Key) return;
            r.Native(Pending);
            r.Native(patch);
            next=r.Value(next);
        }
    }
}
