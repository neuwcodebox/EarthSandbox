using System;
using Unity.Collections;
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

        public bool Near(Vector3 at,float radius)
        {
            int x0=max(0,(int)floor((at.x+Basin.Radius-radius)*2));
            int x1=min(Basin.GroundSide-1,(int)ceil((at.x+Basin.Radius+radius)*2));
            int z0=max(0,(int)floor((at.z+Basin.Radius-radius)*2));
            int z1=min(Basin.GroundSide-1,(int)ceil((at.z+Basin.Radius+radius)*2));
            if (x1<x0 || z1<z0) return false;
            for (int j=z0>>3;j<=z1>>3;j++)
            for (int i=x0>>3;i<=x1>>3;i++)
            {
                ulong mask=Points[i+j*Side];
                if (mask==0) continue;
                int x=i*8,z=j*8;
                int left=max(0,x0-x), right=min(7,x1-x);
                int near=max(0,z0-z), far=min(7,z1-z);
                const ulong column=0x0101010101010101UL;
                ulong columns=column*(ulong)((1<<(right+1))-(1<<left));
                ulong rows=(ulong.MaxValue<<(8*near))&(ulong.MaxValue>>(8*(7-far)));
                if ((mask&columns&rows)!=0) return true;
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
