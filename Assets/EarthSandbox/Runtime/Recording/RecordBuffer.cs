using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;

namespace EarthSandbox
{
    // Live and branch histories return 512 KiB pages to the same pool.
    // The byte stream never carries managed references. Keep its growth
    // off the managed heap so recording does not force garbage collections.
    internal sealed class RecordPages
    {
        readonly Stack<NativeArray<byte>> available=new Stack<NativeArray<byte>>();

        public NativeArray<byte> Rent() => available.Count>0 ? available.Pop() :
            new NativeArray<byte>(RecordBuffer.Page,Allocator.Persistent,NativeArrayOptions.UninitializedMemory);

        public void Return(NativeArray<byte> page) => available.Push(page);

        public void Clear()
        {
            while (available.Count>0) available.Pop().Dispose();
        }
    }

    /// <summary>
    /// A one-second block of in-process state. Both ends walk the same typed fields.
    /// No engine handles, pointers or executable objects are copied into a block.
    /// Only the PNG exporter writes to disk.
    /// </summary>
    internal sealed class RecordBuffer
    {
        public const int Page=512*1024;
        readonly List<NativeArray<byte>> pages=new List<NativeArray<byte>>();
        readonly RecordPages free;
        readonly Dictionary<Type,Array> workspace;
        readonly int[] offsets=new int[SimulationClock.Frequency+1];
        int position,end,index;
        public int Bytes => pages.Count*Page;
        public bool Write { get; private set; }
        public bool Key => index==0;
        public long Start { get; private set; }
        public long Last { get; private set; }

        public RecordBuffer(RecordPages free,Dictionary<Type,Array> workspace)
        {
            this.free=free;
            this.workspace=workspace;
        }

        public void Begin(long tick,bool write)
        {
            Write=write;
            if (write && pages.Count==0) { Start=tick; Last=tick-1; offsets[0]=0; }
            index=checked((int)(tick-Start));
            if (index<0 || index>=offsets.Length-1 || (write ? Last+1!=tick : Last<tick))
                throw new InvalidOperationException("Missing frame "+tick);
            position=offsets[index];
            end=write ? int.MaxValue : offsets[index+1];
        }

        public void Finish()
        {
            if (Write)
            {
                offsets[index+1]=position;
                Last=Start+index;
            }
            else if (position!=end) throw new InvalidOperationException("Incomplete frame "+(Start+index));
        }

        public void Recycle()
        {
            foreach (var page in pages) free.Return(page);
            pages.Clear();
        }

        NativeArray<byte> Window(int count,out int offset,out int length)
        {
            if (count<0 || count>end-position) throw new InvalidOperationException("Record length");
            offset=position%Page;
            length=Math.Min(count,Page-offset);
            int slot=position/Page;
            if (slot>=pages.Count)
            {
                if (!Write || slot!=pages.Count) throw new InvalidOperationException("Missing page");
                pages.Add(free.Rent());
            }
            position+=length;
            return pages[slot];
        }

        public T Value<T>(T item) where T:unmanaged
        {
            int size=UnsafeUtility.SizeOf<T>();
            int tail=Page-position%Page;
            if (tail<size) position+=tail;
            var chunk=Window(size,out int at,out int length);
            var data=chunk.AsSpan().Slice(at,length);
            if (!Write) return MemoryMarshal.Read<T>(data);
            MemoryMarshal.Write(data,ref item);
            return item;
        }

        public void Native<T>(NativeArray<T> values,int count=-1) where T:unmanaged
        {
            int unit=UnsafeUtility.SizeOf<T>();
            var bytes=values.Reinterpret<byte>(unit);
            int total=count<0 ? bytes.Length : checked(count*unit);
            int i=0;
            while (i<total)
            {
                var page=Window(total-i,out int offset,out int span);
                if (Write) NativeArray<byte>.Copy(bytes,i,page,offset,span);
                else NativeArray<byte>.Copy(page,offset,bytes,i,span);
                i+=span;
            }
        }

        public void Data<T>(T[] values,int count,int first=0) where T:unmanaged
        {
            var bytes=MemoryMarshal.AsBytes(values.AsSpan(first,count));
            while (bytes.Length>0)
            {
                var page=Window(bytes.Length,out int offset,out int n);
                var dest=page.AsSpan().Slice(offset,n);
                if (Write) bytes.Slice(0,n).CopyTo(dest);
                else dest.CopyTo(bytes);
                bytes=bytes.Slice(n);
            }
        }

        public void Ring<T>(T[] values,int start,int stop) where T:unmanaged
        {
            int count=Math.Min(stop-start,values.Length);
            int k=(stop-count)%values.Length;
            int first=Math.Min(count,values.Length-k);
            Data(values,first,k);
            if (count>first) Data(values,count-first);
        }

        // Transient arrays are shared by all blocks of this history. They
        // cannot retain engine references or survive closing the experiment.
        public T[] Scratch<T>(int count) where T:unmanaged
        {
            if (count==0) return Array.Empty<T>();
            if (!workspace.TryGetValue(typeof(T),out var data) || data.Length<count)
            {
                data=new T[UnityEngine.Mathf.NextPowerOfTwo(count)];
                workspace[typeof(T)]=data;
            }
            return (T[])data;
        }

        public void Items<T>(List<T> values) where T:unmanaged
        {
            int n=Value(values.Count);
            var tmp=Scratch<T>(n);
            if (Write) values.CopyTo(tmp);
            Data(tmp,n);
            if (Write) return;
            values.Clear();
            for (int i=0;i<n;i++) values.Add(tmp[i]);
        }

        public int Signals,Wake,Stems;

        public void Parts(List<Piece> values,PieceStore store)
        {
            int n=Value(values.Count);
            var ids=Scratch<int>(n);
            if (Write)
                for (int i=0;i<n;i++) ids[i]=values[i].Id;
            Data(ids,n);
            if (Write) return;
            values.Clear();
            for (int i=0;i<n;i++) values.Add(store[ids[i]]);
        }
    }
}
