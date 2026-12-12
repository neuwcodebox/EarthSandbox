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
        struct Node
        {
            public int Index;
            public float Height,Original;
        }

        NativeArray<Change> reference,changes;
        NativeArray<float> prior;
        NativeArray<int> count,changed;
        internal readonly List<int> Edits=new List<int>(1024);
        public SurfaceRecord()
        {
            reference=new NativeArray<Change>(Area,Allocator.Persistent);
            changes=new NativeArray<Change>(Area,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            prior=new NativeArray<float>(Land,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            changed=new NativeArray<int>(Land,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);
            count=new NativeArray<int>(1,Allocator.Persistent);
        }
        public void Dispose()
        {
            reference.Dispose();
            changes.Dispose();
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
                Previous=reference, Out=changes,Count=count,Key=r.Key,Load=!r.Write
            };
            if (r.Write) collect.Run();
            if (r.Key) return;
            int n=r.Value(count[0]);
            if (n==0) return;
            r.Native(changes,n);
            if (!r.Write)
            {
                count[0]=n;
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
                    return;
                }
                int n=0;
                for (int k=0;k<Cells.Length;k++)
                {
                    var x=Cells[k];
                    var p=Previous[k];
                    if (!Key && p.Bed==Bed[k] && p.Wet==Bank[k] && math.abs(p.Water.Depth-x.Depth)<.00025f &&
                        (p.Water.Depth>.029f)==(x.Depth>.029f) &&
                        math.abs(p.Water.X-x.X)<.0008f && math.abs(p.Water.Z-x.Z)<.0008f &&
                        math.abs(p.Water.Silt-x.Silt)<.0000005f && math.abs(p.Foam-Foam[k])<.003f &&
                        math.abs(p.Layer-Layer[k])<.00005f) continue;
                    var a=new Change { Cell=k | (Bank[k]<<24),Water=x,Bed=Bed[k],Foam=Foam[k],Layer=Layer[k] };
                    Previous[k]=a;
                    if (!Key) Out[n++]=a;
                }
                Count[0]=n;
            }
        }
    }
}
