using NUnit.Framework;
using UnityEngine;

namespace EarthSandbox.Tests
{
    public sealed class EditTests
    {
        [Test]
        public void BacktrackingDoesNotDoubleTheCutOrDisplaceTheSameSolidTwice()
        {
            using var basin=new Basin(WorldOptions.Default);
            var edits=new Earthworks(basin);
            int cell=Basin.Cell(10,61);
            float before=basin.Height(10,61);
            double volume=basin.Water.Volume();
            basin.Water.Bed[cell]+=.215f;
            Vector3 a=new Vector3(0,0,61),b=new Vector3(19,0,61);
            var cut=edits.Stroke(a,new [] {b,a,b},3,-2.125f);
            Assert.Greater(cut.Changed,0);
            Assert.AreEqual(before-2.125f,basin.Height(10,61),.00001f);
            Assert.AreEqual(basin.Height(10,61)+.215f,basin.Water.Bed[cell],.00001f);
            var fill=edits.Stroke(a,new []{b},3,2.125f);
            Assert.AreEqual(before,basin.Height(10,61),.00001f);
            Assert.AreEqual(-cut.Volume,fill.Volume,.0001f);
            Assert.AreEqual(volume,basin.Water.Volume(),.00001);
        }

        [Test]
        public void AnEditOutsideTheWorldOrWithACorruptPointIsDeclined()
        {
            var a=new Intervention(Tool.Dig,new Vector3(0,4,0),2);
            Assert.IsTrue(a.Valid);
            a.Path=new [] { Vector3.zero, new Vector3(Basin.Radius+1,4,0) };
            Assert.IsFalse(a.Valid);
            a.Path=null;
            a.Strength=float.NaN;
            Assert.IsFalse(a.Valid);
        }

        [Test]
        public void ABlockNeedsSupportAroundItsProjectedCentre()
        {
            var p = new [] { new Vector2(-2,-2),new Vector2(2,-2),new Vector2(2,2),new Vector2(-2,2) };
            Assert.IsTrue(Supports.Straddles(p,0));
            p[1].x=p[2].x=-.3f;
            Assert.IsFalse(Supports.Straddles(p,.02f));
            Assert.IsFalse(Supports.Straddles(new Vector2[0],.1f));
            Assert.IsTrue(Supports.Straddles(new []{Vector2.left,Vector2.right},.01f));
        }

        [Test]
        public void BoxAtThirtyCentimetreDraftBalancesThreeHundredKilograms()
        {
            float volume=0;
            for (int j=0;j<3;j++)
            {
                float bottom=-.3f;
                float slice=.5f/3;
                volume+=slice*FluidContact.Immersion(0,bottom+(j+.5f)*slice,slice);
            }
            Assert.AreEqual(.3f,volume,.00001f);
            Assert.AreEqual(300*9.81f,FluidContact.Buoyancy(volume),.01f);
        }
    }
}
