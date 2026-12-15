using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    // Each 4 m patch stores the exact 8 x 8 half-metre vertices changed in
    // one simulation step. A long, sparse lava flow must not dirty the valley
    // between its extreme points or rouse unrelated piles of debris.
    internal struct GroundChanges : IDisposable
    {
        internal const int Side=(Basin.GroundSide+7)/8;
        public NativeArray<ulong> Points;
        public NativeList<int> Active;

        public static GroundChanges Allocate() => new GroundChanges {
            Points=new NativeArray<ulong>(Side*Side,Allocator.Persistent),
            Active=new NativeList<int>(Side*Side,Allocator.Persistent)
        };

        public void Mark(int x,int z)
        {
            int i=(x>>3)+(z>>3)*Side;
            ulong old=Points[i];
            if (old==0) Active.AddNoResize(i);
            Points[i]=old|(1UL<<((x&7)+8*(z&7)));
        }

        // After wave sampling, publish one common set of heights for
        // contact, support and rendering. Test the accumulated difference from
        // that last surface, never the size of a single erosion or cooling step.
        [BurstCompile(CompileSynchronously=true)]
        internal struct Publish : IJob
        {
            [ReadOnly] public NativeArray<float> Ground;
            public NativeArray<float> Surface;
            public GroundChanges Changes;

            public void Execute()
            {
                int count=0;
                for (int i=0;i<Changes.Active.Length;i++)
                {
                    int patch=Changes.Active[i];
                    int start=8*(patch%Side+patch/Side*Basin.GroundSide);
                    ulong mask=Changes.Points[patch],visible=0;
                    while (mask!=0)
                    {
                        int bit=tzcnt(mask);
                        mask&=mask-1;
                        int k=start+(bit&7)+(bit>>3)*Basin.GroundSide;
                        float h=Ground[k];
                        if (abs(h-Surface[k])<.003f) continue;
                        Surface[k]=h;
                        visible|=1UL<<bit;
                    }
                    Changes.Points[patch]=visible;
                    if (visible!=0) Changes.Active[count++]=patch;
                }
                Changes.Active.ResizeUninitialized(count);
            }
        }

        internal static int4 Bounds(Vector3 at,float radius)
        {
            int x0=max(0,(int)floor((at.x+Basin.Radius-radius)*2));
            int x1=min(Basin.GroundSide-1,(int)ceil((at.x+Basin.Radius+radius)*2));
            int z0=max(0,(int)floor((at.z+Basin.Radius-radius)*2));
            int z1=min(Basin.GroundSide-1,(int)ceil((at.z+Basin.Radius+radius)*2));
            return new int4(x0,z0,x1,z1);
        }

        internal static ulong Mask(int4 bounds,int i,int j)
        {
            int x=i*8,z=j*8;
            int left=max(0,bounds.x-x), right=min(7,bounds.z-x);
            int near=max(0,bounds.y-z), far=min(7,bounds.w-z);
            const ulong column=0x0101010101010101UL;
            ulong columns=column*(ulong)((1<<(right+1))-(1<<left));
            ulong rows=(ulong.MaxValue<<(8*near))&(ulong.MaxValue>>(8*(7-far)));
            return columns&rows;
        }

        public bool Near(Vector3 at,float radius)
        {
            int4 b=Bounds(at,radius);
            if (b.z<b.x || b.w<b.y) return false;
            for (int j=b.y>>3;j<=b.w>>3;j++)
            for (int i=b.x>>3;i<=b.z>>3;i++)
            {
                ulong mask=Points[i+j*Side];
                if (mask!=0 && (mask&Mask(b,i,j))!=0) return true;
            }
            return false;
        }

        public void Clear()
        {
            for (int i=0;i<Active.Length;i++) Points[Active[i]]=0;
            Active.Clear();
        }

        public void Dispose()
        {
            if (Active.IsCreated) Active.Dispose();
            if (Points.IsCreated) Points.Dispose();
        }
    }
}
