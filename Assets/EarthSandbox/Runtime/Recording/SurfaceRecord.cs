using System;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;

namespace EarthSandbox
{
    // All elevations and offsets are exact. Only the intermediate, read-only
    // frames omit submillimetre level changes. Compare with the last *recorded*
    // column so that many tiny changes cannot accumulate into a missing tide.
    internal sealed class SurfaceRecord : IDisposable
    {
        const int Area=Basin.Side*Basin.Side;
        const int Land=Basin.GroundSide*Basin.GroundSide;
        struct Change
        {
            // The 385×385 cell ID fits in 24 bits. Store bank saturation
            // in the remaining byte so a changed column still costs 32 bytes.
            public int Cell;
            public int Index => Cell & 0xffffff;
            public byte Wet => (byte)((uint)Cell>>24);
            public float Bed,Foam,Layer;
            public Column Water;
        }
        // Most marine cells change their water level and discharges on every
        // tick. Store only those differences in a display frame. 18 bits name
        // one of 385² cells, leaving 14 signed bits for the depth increment.
        // Replay starts from the preceding reconstructed sample, never the
        // preceding unquantized state. Physics always resumes from a full key.
        struct FlowChange
        {
            public int Address;
            public short X,Z;
            public int Index => Address&0x3ffff;
            public Column Apply(Column c)
            {
                c.Depth+=(Address>>18)*(1f/2048);
                c.X+=X*(1f/1024);
                c.Z+=Z*(1f/1024);
                return c;
            }
        }

        struct Node
        {
            public int Index;
            public float Height,Original;
        }

        NativeArray<Change> reference,changes;
        NativeArray<FlowChange> currents;
        NativeArray<float> prior;
        NativeArray<int> count,changed;
        internal readonly List<int> Edits=new List<int>(1024);
        public SurfaceRecord()
        {
            reference=new NativeArray<Change>(Area,Allocator.Persistent);
            changes=new NativeArray<Change>(Area,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            currents=new NativeArray<FlowChange>(Area,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            prior=new NativeArray<float>(Land,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            changed=new NativeArray<int>(Land,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            count=new NativeArray<int>(2,Allocator.Persistent);
        }
        public void Dispose()
        {
            reference.Dispose();
            changes.Dispose();
            currents.Dispose();
            prior.Dispose();
            changed.Dispose();
            count.Dispose();
        }

        public void Transfer(RecordBuffer r,Experiment w)
        {
            var b=w.Basin;
            var water=b.Water;
            if (r.Key)
            {
                if (!r.Write) prior.CopyFrom(b.Ground);
                r.Native(b.Ground);
                r.Native(b.Original);
                if (!r.Write)
                {
                    new Compare { Ground=b.Ground,Previous=prior,Indices=changed,Count=count }.Run();
                    int size=count[0];
                    for (int i=0;i<size;i++) Mark(w,changed[i]);
                }
                r.Native(water.Bed);
                r.Native(water.Cells);
                r.Native(w.Aeration.Foam);
                r.Native(b.BankWetness);
                r.Native(w.Sediment.LayerDepth);
            }
            else
            {
                int size=r.Value(Edits.Count);
                var nodes=r.Scratch<Node>(size);
                if (r.Write)
                {
                    for (int i=0;i<size;i++)
                    {
                        int k=Edits[i];
                        nodes[i]=new Node { Index=k,Height=b.Ground[k],Original=b.Original[k] };
                    }
                }
                r.Data(nodes,size);
                if (!r.Write)
                    for (int i=0;i<size;i++)
                    {
                        var edit=nodes[i];
                        b.Ground[edit.Index]=edit.Height;
                        b.Original[edit.Index]=edit.Original;
                        Mark(w,edit.Index);
                    }
            }
            Edits.Clear();
            var collect=new Collect
            {
                Cells=water.Cells, Bed=water.Bed, Foam=w.Aeration.Foam, Layer=w.Sediment.LayerDepth, Bank=b.BankWetness,
                Previous=reference, Out=changes,Flow=currents,Count=count,Key=r.Key,Load=!r.Write
            };
            if (r.Write) collect.Run();
            if (r.Key) return;
            int n=r.Value(count[0]);
            int m=r.Value(count[1]);
            if (n+m==0) return;
            if (n!=0) r.Native(changes,n);
            if (m!=0) r.Native(currents,m);
            if (!r.Write)
            {
                count[0]=n;
                count[1]=m;
                collect.Run();
            }
        }

        static void Mark(Experiment w,int k) => w.Land.Mark(k%Basin.GroundSide,k/Basin.GroundSide);

        [BurstCompile(CompileSynchronously=true)]
        struct Compare : IJob
        {
            [ReadOnly] public NativeArray<float> Ground,Previous;
            public NativeArray<int> Indices,Count;
            public void Execute()
            {
                int n=0;
                for (int i=0;i<Ground.Length;i++) if (Ground[i]!=Previous[i]) Indices[n++]=i;
                Count[0]=n;
            }
        }

        [BurstCompile(CompileSynchronously=true)]
        struct Collect : IJob
        {
            public NativeArray<Column> Cells;
            public NativeArray<float> Bed,Foam,Layer;
            public NativeArray<byte> Bank;
            public NativeArray<Change> Previous,Out;
            public NativeArray<FlowChange> Flow;
            public NativeArray<int> Count;
            public bool Key,Load;

            public void Execute()
            {
                if (Load)
                {
                    for (int i=0;i<Count[0];i++)
                    {
                        var a=Out[i];
                        Cells[a.Index]=a.Water;
                        Bed[a.Index]=a.Bed;
                        Foam[a.Index]=a.Foam;
                        Layer[a.Index]=a.Layer;
                        Bank[a.Index]=a.Wet;
                    }
                    for (int i=0;i<Count[1];i++)
                    {
                        var a=Flow[i];
                        Cells[a.Index]=a.Apply(Cells[a.Index]);
                    }
                    return;
                }
                int n=0,m=0;
                for (int k=0;k<Cells.Length;k++)
                {
                    var x=Cells[k];
                    var p=Previous[k];
                    if (!Key && p.Bed==Bed[k] && p.Wet==Bank[k] &&
                        math.abs(p.Water.Silt-x.Silt)<.0000005f && math.abs(p.Foam-Foam[k])<.003f &&
                        math.abs(p.Layer-Layer[k])<.00005f)
                    {
                        float3 d=new float3(x.Depth-p.Water.Depth,x.X-p.Water.X,x.Z-p.Water.Z);
                        if (math.all(math.abs(d)<new float3(.00025f,.0008f,.0008f)) &&
                            (p.Water.Depth>.029f)==(x.Depth>.029f)) continue;
                        // Preserve shallow wet / dry transitions and large jumps exactly.
                        if (x.Depth>.05f && math.all(math.abs(d)<new float3(3.99f,31.99f,31.99f)))
                        {
                            int3 units=(int3)math.round(d*new float3(2048,1024,1024));
                            var f=new FlowChange { Address=k|(units.x<<18),X=(short)units.y,Z=(short)units.z };
                            p.Water=f.Apply(p.Water);
                            if (math.abs(p.Water.Depth-x.Depth)<.00025f)
                            {
                                Previous[k]=p;
                                Flow[m++]=f;
                                continue;
                            }
                        }
                    }
                    var a=new Change { Cell=k | (Bank[k]<<24),Water=x,Bed=Bed[k],Foam=Foam[k],Layer=Layer[k] };
                    Previous[k]=a;
                    if (!Key) Out[n++]=a;
                }
                Count[0]=n;
                Count[1]=m;
            }
        }
    }
}
