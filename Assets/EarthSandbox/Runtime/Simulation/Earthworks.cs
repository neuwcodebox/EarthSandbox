using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace EarthSandbox
{
    public enum Layer { Sand, Loam, Gravel, Fractured, Bedrock, Deposit }

    public readonly struct EditRegion
    {
        public readonly Vector2 Centre, Half;
        public readonly int Changed;
        public readonly float Volume, Radius;
        public EditRegion(Vector2 min,Vector2 max,int count,float volume)
        {
            Centre = (min+max)*.5f;
            Half = (max-min)*.5f;
            Radius = Half.magnitude;
            Volume = volume;
            Changed = count;
        }
        public bool Near(Vector3 p,float margin) => Mathf.Abs(p.x-Centre.x)<=Half.x+margin &&
            Mathf.Abs(p.z-Centre.y)<=Half.y+margin;
    }

    /// <summary>A drag is the swept footprint of a disc, applied once even if it loops over itself.</summary>
    public sealed class Earthworks
    {
        const int N = Basin.GroundSide;
        readonly Basin basin;
        readonly Landscape tiles;
        readonly float[] coverage = new float[N*N];
        readonly List<int> selected = new List<int>(4096);
        readonly List<EditRegion> dirty = new List<EditRegion>();
        public IReadOnlyList<EditRegion> Dirty => dirty;
        public double Imported { get; private set; }
        public double Excavated { get; private set; }
        public int Revision { get; private set; }
        public int ReferenceRevision { get; private set; }
        internal void ReferenceMoved() => ReferenceRevision++;

        public Earthworks(Basin basin, Landscape tiles = null)
        {
            this.basin = basin;
            this.tiles = tiles;
            Surface=new SurfaceEdit {
                Ground=basin.Ground,Bed=basin.Water.Bed,Cells=basin.Water.Cells,
                BankWetness=basin.BankWetness,Changes=tiles!=null ? tiles.Changes : default
            };
        }

        const float DepositMargin=.085f,WeatherDepth=.81f;
        // Vertical interfaces shared by excavation, thermal response and the live section view.
        public readonly struct Section
        {
            public readonly Layer Soil;
            public readonly float Top,Weathered,Rock;

            public Section(Layer soil,float top,float thickness)
            {
                Soil=soil;
                Top=top+DepositMargin;
                Weathered=soil==Layer.Fractured ? Top : top-thickness*WeatherDepth;
                Rock=top-thickness-2.15f;
            }

            public Layer At(float y) => y>Top ? Layer.Deposit : y>Weathered ? Soil :
                y>Rock ? Layer.Fractured : Layer.Bedrock;
        }

        public Layer Stratum(float x,float z,float y) => Profile(x,z).At(y);

        internal static float Thickness(float x,float z,float lean) =>
            (.42f+.97f*(.5f+.42f*noise.cnoise(new float2(x*.053f+45,z*.053f+29))))*lean;

        static Layer SurfaceLayer(float top,float stage,float lean) =>
            lean<=.38f ? Layer.Fractured :
            top<stage+1.13f ? (lean>.83f ? Layer.Sand : Layer.Gravel) :
            Mathf.Abs(top-stage)<1.6f || lean<.66f ? Layer.Gravel : Layer.Loam;

        // Thermal cells sit on exact land vertices. Compute the same slope
        // as Profile without doing four triangle lookups. There is no reason to
        // evaluate buried strata on an untouched surface or on top of new fill.
        internal bool HasLoam(int i,Vector3 p,float height)
        {
            int x=2*(i%Basin.Side),z=2*(i/Basin.Side);
            int k=x+z*N;
            float top=basin.Original[k],stage=basin.Shape.Stage(p.z);
            if (height>top+DepositMargin || height<=stage+.94f) return false;
            var g=basin.Ground;
            float dx=g[x>0 ? k-1 : k]-g[x<N-1 ? k+1 : k];
            float dz=g[z>0 ? k-N : k]-g[z<N-1 ? k+N : k];
            float lean=Mathf.Clamp01(1.27f/Mathf.Sqrt(dx*dx+1+dz*dz)-.26f);
            if (SurfaceLayer(top,stage,lean)!=Layer.Loam) return false;
            return height>=top || height>top-WeatherDepth*Thickness(p.x,p.z,lean);
        }

        public Section Profile(float x,float z)
        {
            int k = Mathf.Clamp(Mathf.RoundToInt((z+Basin.Radius)*2),0,N-1)*N +
                Mathf.Clamp(Mathf.RoundToInt((x+Basin.Radius)*2),0,N-1);
            float top = basin.Original[k];
            float lean = Mathf.Clamp01(basin.Normal(x,z).y*1.27f-.26f);
            float stage=basin.Shape.Stage(z);
            float thickness=Thickness(x,z,lean);
            return new Section(SurfaceLayer(top,stage,lean),top,thickness);
        }

        public static float Influence(float distance, float radius)
        {
            float t = Mathf.Clamp01((distance/radius-.29f)/.71f);
            return 1-t*t*(3-2*t);
        }

        public EditRegion Stroke(Vector3 start,Vector3[] path,float radius,float depth)
        {
            if (radius<=0 || Mathf.Abs(depth)<1e-6f || !Basin.Contains(start.x,start.z)) return default;
            Vector2 a = new Vector2(start.x,start.z);
            if (path==null || path.Length==0) Segment(a,a,radius);
            else
            {
                foreach (Vector3 vertex in path)
                {
                    var b = new Vector2(vertex.x,vertex.z);
                    Segment(a,b,radius);
                    a=b;
                }
            }
            return Apply(depth);
        }

        void Segment(Vector2 a,Vector2 b,float radius)
        {
            var delta = b-a;
            // Bound each raster box by the brush diameter even on a long diagonal.
            int pieces = Mathf.Max(1,Mathf.CeilToInt(delta.magnitude/Mathf.Max(1,1.6f*radius)));
            Vector2 step = delta/pieces;
            float inv = 1/Mathf.Max(1e-9f,step.sqrMagnitude);
            for (int j=0;j<pieces;++j)
            {
                Vector2 p = a + step*j;
                Vector2 low = Vector2.Min(p,p+step)-Vector2.one*radius;
                Vector2 high = Vector2.Max(p,p+step)+Vector2.one*radius;
                int x0 = Mathf.Max(1,Mathf.FloorToInt((low.x+Basin.Radius)*2));
                int x1 = Mathf.Min(N-2,Mathf.CeilToInt((high.x+Basin.Radius)*2));
                int z0 = Mathf.Max(1,Mathf.FloorToInt((low.y+Basin.Radius)*2));
                int z1 = Mathf.Min(N-2,Mathf.CeilToInt((high.y+Basin.Radius)*2));
                for (int z=z0;z<=z1;++z)
                for (int x=x0;x<=x1;++x)
                {
                    Vector2 q = new Vector2(x*.5f-Basin.Radius,z*.5f-Basin.Radius)-p;
                    float d2 = (q-step*Mathf.Clamp01(Vector2.Dot(q,step)*inv)).sqrMagnitude;
                    if (d2>=radius*radius) continue;
                    float weight = Influence(Mathf.Sqrt(d2),radius);
                    if (weight<=0) continue;
                    int i = x+z*N;
                    if (coverage[i]<=0) selected.Add(i);
                    coverage[i]=Mathf.Max(coverage[i],weight);
                }
            }
        }

        EditRegion Apply(float depth)
        {
            Vector2 low = Vector2.one*Basin.Radius, high = -low;
            int count = 0;
            double volume = 0;
            foreach (int i in selected)
            {
                int gx=i%N, gz=i/N;
                float dh = Modify(gx,gz,depth*coverage[i]);
                coverage[i]=0;
                if (dh==0) continue;
                var p = new Vector2(gx*.5f-Basin.Radius,gz*.5f-Basin.Radius);
                low=Vector2.Min(low,p);
                high=Vector2.Max(high,p);
                count++;
                volume+=dh*.25;
            }
            selected.Clear();
            if (count==0) return default;
            if (volume<0) Excavated-=volume;
            else Imported+=volume;
            var region = new EditRegion(low,high,count,(float)volume);
            dirty.Add(region);
            return region;
        }

        // Bilinear basis for a one-metre water column on the half-metre land lattice.
        // 1 + 4/2 + 4/4 samples x 0.25 m² integrates to exactly one square metre.
        internal float Exchange(int x,int z,float amount)
        {
            int gx=2*x,gz=2*z;
            float volume=Modify(gx,gz,amount);
            for (int j=-1;j<=1;j+=2)
            {
                volume+=Modify(gx+j,gz,.5f*amount);
                volume+=Modify(gx,gz+j,.5f*amount);
                volume+=Modify(gx+j,gz-1,.25f*amount);
                volume+=Modify(gx+j,gz+1,.25f*amount);
            }
            return volume*.25f;
        }

        // Called by both managed tools and the batched excavation jobs.
        // All views borrow the live basin arrays. No copy of the water level.
        internal struct SurfaceEdit
        {
            public NativeArray<float> Ground,Bed;
            [ReadOnly] public NativeArray<Column> Cells;
            public NativeArray<byte> BankWetness;
            public GroundChanges Changes;

            // Bed changes are incremental so an occupied column keeps its solid displacement.
            internal float Modify(int gx,int gz,float dh)
            {
                int k = gx+gz*N;
                float h = Ground[k];
                float next = Mathf.Clamp(h+dh,-74,185);
                if (h==next) return 0;
                Ground[k] = next;
                if ((gx&1)==0 && (gz&1)==0)
                {
                    int water = gx/2 + (gz/2)*Basin.Side;
                    Bed[water] += next-h;
                    if (Mathf.Abs(next-h)>.15f && Cells[water].Depth<=.012f)
                        BankWetness[water]=0;
                }
                if (Changes.Points.IsCreated) Changes.Mark(gx,gz);
                return next-h;
            }
        }

        internal SurfaceEdit Surface;
        internal float Modify(int gx,int gz,float dh) => Surface.Modify(gx,gz,dh);

        internal void Include(EditRegion area) => dirty.Add(area);

        internal void Prepare(bool deferContact)
        {
            if (dirty.Count>0) Revision++;
            tiles?.Prepare(deferContact);
        }

        public void Finish()
        {
            dirty.Clear();
            if (tiles!=null) tiles.Changes.Clear();
        }
    }
}
