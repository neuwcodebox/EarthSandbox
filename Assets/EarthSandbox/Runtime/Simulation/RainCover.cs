using System.Collections.Generic;
using Unity.Collections;
using UnityEngine;
using static UnityEngine.Mathf;

namespace EarthSandbox
{
    /// <summary>Vertical footprint of roof sheets, including the large loose panels
    /// after collapse. The same snapshot drives wetting, visible rain and hearing.</summary>
    public sealed class RainCover : System.IDisposable
    {
        const int Limit=32;
        readonly List<Piece> sheets=new List<Piece>(Limit);
        int scanned,count;
        readonly Vector4[] centres=new Vector4[Limit],width=new Vector4[Limit],length=new Vector4[Limit];

        readonly List<int> intercepted=new List<int>(512);
        internal readonly List<Vector3> Eaves=new List<Vector3>(512);
        internal NativeArray<int> Route=new NativeArray<int>(Basin.Side*Basin.Side,Allocator.Persistent);

        public void Dispose()
        {
            if (Route.IsCreated) Route.Dispose();
        }

        internal void Refresh(PieceStore pieces)
        {
            if (scanned>pieces.Count)
            {
                scanned=0;
                sheets.Clear();
            }
            while (scanned<pieces.Count)
            {
                var p=pieces[scanned++];
                if (p.Finish==Finishing.Seam) sheets.Add(p);
            }
            int previous=count;
            count=0;
            bool moved=false;
            foreach (var p in sheets)
            {
                if (p.Removed || p.Size.x*p.Size.z<.85f) continue;
                var rotation=p.Rotation;
                var normal=rotation*Vector3.up;
                if (Mathf.Abs(normal.y)<.32f) continue;
                var plane=-normal/normal.y;
                var origin=p.Position;
                Vector4 Axis(Vector3 direction,float side)
                {
                    // Intersect a vertical line with the sheet before projecting
                    // the intersection onto the two original panel axes.
                    var d=direction+plane*direction.y;
                    return new Vector4(d.x,d.z,.5f*side+.02f,0);
                }
                var c=new Vector4(origin.x,origin.y,origin.z,0);
                var u=Axis(rotation*Vector3.right,p.Size.x);
                var v=Axis(rotation*Vector3.forward,p.Size.z);
                u.w=plane.x;
                v.w=plane.z;
                moved|=!centres[count].Equals(c) || !width[count].Equals(u) || !length[count].Equals(v);
                centres[count]=c;
                width[count]=u;
                length[count]=v;
                if (++count==Limit) break;
            }
            if (previous!=count || moved) Project();
        }

        // Reassign each intercepted square metre once, following the slope to
        // the first eave. Use that point both for the water budget and drips.
        void Project()
        {
            foreach (int index in intercepted) Route[index]=0;
            intercepted.Clear();
            Eaves.Clear();
            for (int i=0;i<count;i++)
            {
                Vector4 c=centres[i],u=width[i],v=length[i];
                Vector2 downhill=new Vector2(-u.w,-v.w);
                if (downhill.sqrMagnitude<.00001f) downhill=new Vector2(v.x,v.y);
                downhill.Normalize();
                float dx=u.x*downhill.x+u.y*downhill.y;
                float dz=v.x*downhill.x+v.y*downhill.y;
                float reach=Sqrt(u.z*u.z+v.z*v.z);
                int right=Min(Basin.Radius,FloorToInt(c.x+reach)),top=Min(Basin.Radius,FloorToInt(c.z+reach));
                for (int z=Max(-Basin.Radius,CeilToInt(c.z-reach));z<=top;z++)
                for (int x=Max(-Basin.Radius,CeilToInt(c.x-reach));x<=right;x++)
                {
                    float a=x-c.x,b=z-c.z;
                    float across=a*u.x+b*u.y,along=a*v.x+b*v.y;
                    if (Abs(across)>u.z || Abs(along)>v.z) continue;
                    int index=Basin.Cell(x,z);
                    if (Route[index]!=0) continue;
                    float Edge(float t,float extent,float rate) => Abs(rate)<.00001f ? float.MaxValue :
                        (extent*Sign(rate)-t)/rate;
                    float d=Min(Edge(across,u.z,dx),Edge(along,v.z,dz));
                    Vector2 edge=new Vector2(x,z)+d*downhill;
                    Vector2 drain=edge+.74f*downhill;
                    if (!Basin.Contains(drain.x,drain.y)) continue;
                    Route[index]=Basin.Cell(drain.x,drain.y)+1;
                    intercepted.Add(index);
                    float h=c.y+u.w*(edge.x-c.x)+v.w*(edge.y-c.z);
                    Eaves.Add(new Vector3(edge.x,h,edge.y));
                }
            }
        }

        public int Outlet(int index) => Route[index]-1;

        public bool Overhead(Vector3 point)
        {
            for (int i=0;i<count;i++)
            {
                Vector4 c=centres[i],u=width[i],v=length[i];
                float x=point.x-c.x,z=point.z-c.z;
                if (c.y+x*u.w+z*v.w<=point.y+.081f ||
                    Mathf.Abs(x*u.x+z*u.y)>u.z || Mathf.Abs(x*v.x+z*v.y)>v.z) continue;
                return true;
            }
            return false;
        }

        internal void Present(Vector3 eye)
        {
            bool near=false;
            for (int i=0;i<count;i++)
                if (((Vector3)centres[i]-eye).sqrMagnitude<38*38) { near=true; break; }
            Shader.SetGlobalInteger("_ESRoofCount",near ? count : 0);
            if (!near) return;
            Shader.SetGlobalVectorArray("_ESRoof",centres);
            Shader.SetGlobalVectorArray("_ESRoofU",width);
            Shader.SetGlobalVectorArray("_ESRoofV",length);
        }
    }
}
