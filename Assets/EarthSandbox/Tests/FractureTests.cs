using NUnit.Framework;
using UnityEngine;

namespace EarthSandbox.Tests
{
    public sealed class FractureTests
    {
        ShapeLibrary shapes;
        [OneTimeSetUp] public void Prepare() => shapes=new ShapeLibrary();
        [OneTimeTearDown] public void Close() => shapes.Dispose();

        [TestCase(PieceKind.Tree,0,.0f,1,.0f,-.28f)]
        [TestCase(PieceKind.Log,3,.18f,1,-.35f,.17f)]
        [TestCase(PieceKind.Board,0,1,.037f,.02f,-.37f)]
        [TestCase(PieceKind.Glass,0,1,1,.02f,-.01f)]
        [TestCase(PieceKind.Rock,1,.53f,-.34f,.27f,.17f)]
        [TestCase(PieceKind.Rock,9,.85f,.84f,-.64f,.16f)]
        public void ClosedPiecesPreserveVolumeAndFirstMoment(PieceKind kind,int variant,float x,float y,float z,float d)
        {
            var source=shapes.For(kind,variant);
            var n=new Vector3(x,y,z);
            Assert.IsTrue(ShapeLibrary.Split(source,n,d,false,out var a,out var low,out var b,out var high));
            try
            {
                float Volume(ShapeLibrary.Shape s,Bounds t)=>s.Fill*t.size.x*t.size.y*t.size.z;
                Vector3 At(Vector3 p,Bounds t)=>t.center+Vector3.Scale(t.size,p);
                float u=Volume(a,low),v=Volume(b,high);
                Assert.AreEqual(source.Fill,u+v,source.Fill*.0001f);
                Vector3 centre=(At(a.Centroid,low)*u+At(b.Centroid,high)*v)/(u+v);
                Assert.Less((centre-source.Centroid).magnitude,.0001f);
                foreach (var p in a.Hull) Assert.LessOrEqual(Vector3.Dot(n,At(p,low)),d+.0001f);
                foreach (var p in b.Hull) Assert.GreaterOrEqual(Vector3.Dot(n,At(p,high)),d-.0001f);
                Assert.IsTrue(ShapeLibrary.Split(b,Vector3.right,b.Centroid.x,true,
                    out var c,out var l,out var e,out var r));
                try { Assert.AreEqual(b.Fill,Volume(c,l)+Volume(e,r),.0001f); }
                finally { Object.DestroyImmediate(c.Mesh); Object.DestroyImmediate(e.Mesh); }
            }
            finally { Object.DestroyImmediate(a.Mesh); Object.DestroyImmediate(b.Mesh); }
        }

        [Test]
        public void TangentDoesNotCreateEmptyPhysicsBodies()
        {
            Assert.IsFalse(ShapeLibrary.Split(shapes.For(PieceKind.Board,0),Vector3.forward,.5f,false,
                out _,out _,out _,out _));
        }
    }
}
