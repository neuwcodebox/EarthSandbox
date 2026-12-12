using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;
using static Unity.Mathematics.math;

namespace EarthSandbox
{
    /// <summary>Surface bubble cover. It rides the depth-averaged flow and never adds or removes water.</summary>
    public sealed class Aeration : IDisposable
    {
        const int N=Basin.Side, Stride=3;
        readonly WaterGrid water;
        readonly NativeArray<byte> bank;
        NativeArray<float> previous;
        public NativeArray<float> Foam;

        public Aeration(Basin basin)
        {
            water=basin.Water;
            bank=basin.BankWetness;
            Foam=new NativeArray<float>(N*N,Allocator.Persistent);
            previous=new NativeArray<float>(N*N,Allocator.Persistent);
        }

        public void Step(long tick,Signals events,int first)
        {
            if (tick%Stride==0)
            {
                (previous,Foam)=(Foam,previous);
                new Carry
                {
                    Cells=water.Cells, From=previous, To=Foam, Bank=bank, Dry=tick%(Stride*2)==0
                }.Schedule(N*N,768).Complete();
            }
            for (int k=first;k<events.Count;k++)
            {
                var e=events[k];
                if (e.Kind!=Occurrence.Entry && e.Kind!=Occurrence.Wash && e.Kind!=Occurrence.Exit) continue;
                float wet=min(e.Radius,max(.16f,e.Depth*1.16f));
                float peak=saturate(abs(e.Motion.y)*.17f)*min(1.1f,.09f+wet*1.45f);
                float width=max(.85f,wet*1.42f);
                if (e.Kind==Occurrence.Wash)
                {
                    peak*=.54f;
                    width=max(.91f,wet*.98f);
                }
                Deposit(e.At,width,peak);
            }
        }

        public void Deposit(Vector3 point,float radius,float strength)
        {
            int span=(int)ceil(radius);
            int cx=(int)round(point.x),cz=(int)round(point.z);
            for (int z=cz-span;z<=cz+span;z++)
            for (int x=cx-span;x<=cx+span;x++)
            {
                if (!Basin.Contains(x,z)) continue;
                int id=Basin.Cell(x,z);
                if (water.Cells[id].Depth<=.028f) continue;
                float u=x-point.x,v=z-point.z;
                float w=saturate(1-(u*u+v*v)/(radius*radius));
                Foam[id]=min(1.33f,Foam[id]+w*strength);
            }
        }

        [BurstCompile(CompileSynchronously = true)]
        struct Carry : IJobParallelFor
        {
            [ReadOnly] public NativeArray<Column> Cells;
            [ReadOnly] public NativeArray<float> From;
            [WriteOnly] public NativeArray<float> To;
            public NativeArray<byte> Bank;
            public bool Dry;

            public void Execute(int i)
            {
                var c=Cells[i];
                // Leave the high-water mark on a receding shore and dry it
                // gradually, using simulation steps even when the bank is off screen.
                if (c.Depth>.012f) Bank[i]=255;
                else if (Dry && Bank[i]>0) Bank[i]=(byte)(Bank[i]-1);
                if (c.Depth<.024f || i<N || i>=N*(N-1) || i%N==0 || i%N==N-1)
                {
                    To[i]=0;
                    return;
                }
                float inv=.5f/max(.09f,c.Depth);
                float2 v=new float2(c.X+Cells[i-1].X,c.Z+Cells[i-N].Z)*inv;
                float rate=length(v);
                float2 dx=clamp(-v*(Stride*SimulationClock.StepSeconds),-.99f,.99f);
                int x=dx.x>=0 ? 1 : -1, z=dx.y>=0 ? N : -N;
                float a=lerp(From[i],From[i+x],abs(dx.x));
                float b=lerp(From[i+z],From[i+z+x],abs(dx.x));
                float entrain=saturate(rate*.59f-.76f)*saturate((rate+.2f)/(1.31f+c.Depth));
                // A shallow advancing front folds air into the water as it
                // slows. A standing sheet and a uniform current do not break.
                float piling=Cells[i-1].X+Cells[i-N].Z-c.X-c.Z;
                float froude=rate*rsqrt(9.81f*max(.08f,c.Depth));
                float surf=smoothstep(.094f,.54f,piling)*smoothstep(.19f,.58f,froude);
                surf*=smoothstep(.034f,.145f,c.Depth);
                float spread=(From[i-N]+From[i+N]+From[i-1]+From[i+1])*.25f;
                float fraction=lerp(lerp(a,b,abs(dx.y)),spread,.047f);
                To[i]=min(1.62f,max(0,fraction*.981f-.00083f)+entrain*.136f+surf*.31f);
            }
        }

        public void Dispose()
        {
            if (Foam.IsCreated) Foam.Dispose();
            if (previous.IsCreated) previous.Dispose();
        }
    }
}
