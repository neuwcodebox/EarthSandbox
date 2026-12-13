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
        // A negative word starts a run, with 18 bits of cell index and
        // a signed 13-bit depth delta. The next word holds two 16-bit
        // discharge deltas. Adjacent cells with small changes then need
        // only one positive word each (9 + 11 + 11 signed bits).
        static class FlowChange
        {
            public static void Encode(NativeArray<int> stream,ref int n,int index,int next,int3 d)
            {
                if (index==next && math.all(math.abs(d)<new int3(256,1024,1024)))
                    stream[n++]=(d.x&511)|((d.y&2047)<<9)|((d.z&2047)<<20);
                else
                {
                    stream[n++]=int.MinValue|index|(d.x<<18);
                    stream[n++]=(d.y&65535)|(d.z<<16);
                }
            }

            public static int3 Decode(NativeArray<int> stream,ref int n,ref int index)
            {
                int a=stream[n++];
                if (a>=0) return new int3((a<<23)>>23,(a<<12)>>21,(a<<1)>>21);
                index=a&0x3ffff;
                int b=stream[n++];
                return new int3((a<<1)>>19,(short)b,b>>16);
            }

            // Keep writer and reader on the same reconstructed values.
            public static Column Apply(Column c,int3 d)
            {
                c.Depth+=d.x*(1f/2048);
                c.X+=d.y*(1f/1024);
                c.Z+=d.z*(1f/1024);
                return c;
            }
        }

        struct Node
        {
            public int Index;
            public float Height,Original;
        }

        NativeArray<Change> reference,changes;
        NativeArray<int> currents;
        NativeArray<float> prior;
        NativeArray<int> count,changed;
        internal readonly List<int> Edits=new List<int>(1024);
        public SurfaceRecord()
        {
            reference=new NativeArray<Change>(Area,Allocator.Persistent);
            changes=new NativeArray<Change>(Area,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            currents=new NativeArray<int>(2*Area,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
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
            public NativeArray<int> Flow;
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
                    int word=0,index=0;
                    while (word<Count[1])
                    {
                        int3 delta=FlowChange.Decode(Flow,ref word,ref index);
                        Cells[index]=FlowChange.Apply(Cells[index],delta);
                        index++;
                    }
                    return;
                }
                int n=0,m=0,next=-1;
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
                            (p.Water.Depth>Basin.Film)==(x.Depth>Basin.Film)) continue;
                        // Preserve shallow wet / dry transitions and large jumps exactly.
                        if (x.Depth>.05f && math.all(math.abs(d)<new float3(1.99f,31.99f,31.99f)))
                        {
                            int3 units=(int3)math.round(d*new float3(2048,1024,1024));
                            p.Water=FlowChange.Apply(p.Water,units);
                            if (math.abs(p.Water.Depth-x.Depth)<.00025f)
                            {
                                Previous[k]=p;
                                FlowChange.Encode(Flow,ref m,k,next,units);
                                next=k+1;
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
