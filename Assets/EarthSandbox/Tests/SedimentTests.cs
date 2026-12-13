using NUnit.Framework;
using UnityEngine;

namespace EarthSandbox.Tests
{
    public sealed class SedimentTests
    {
        static double Change(Basin b)
        {
            double sum=0;
            for (int i=0;i<b.Original.Length;i++) sum+=(b.Ground[i]-b.Original[i])*.25;
            return sum;
        }

        [Test]
        public void BedImpactExchangesSolidVolumeAndLeavesWaterAlone()
        {
            using var basin=new Basin(WorldOptions.Default);
            using var transport=new Sediment(basin,new Earthworks(basin));
            double water=basin.Water.Volume();
            Vector3 p=basin.Lake;
            p.y=basin.Height(p.x,p.z);
            transport.Stir(p,.81f,90000);
            transport.Step(1);
            double lifted=transport.Suspended();
            Assert.Greater(lifted,.05);
            Assert.Less(Change(basin),-.02);
            Assert.That(transport.FineBed()+Change(basin)+lifted,Is.EqualTo(0).Within(2e-5));
            for (int i=1;i<=90;i++) transport.Step(i*6);
            Assert.Less(transport.Suspended(),lifted);
            Assert.Greater(transport.Settled,0);
            Assert.That(transport.FineBed()+Change(basin)+transport.Suspended(),Is.EqualTo(0).Within(2e-5));
            Assert.AreEqual(water,basin.Water.Volume());
        }

        [Test]
        public void CurrentLiftsLooseBedAndSettlesIntoTheQuieterNeighbour()
        {
            using var b=new Basin(WorldOptions.Default);
            var earth=new Earthworks(b);
            using var t=new Sediment(b,earth);
            var point=b.Outlet;
            int i=Basin.Cell(point.x,point.z);
            b.Water.Cells[i]=new Column { Depth=.84f,X=6 };
            double water=b.Water.Volume();
            for (int n=1;n<=14;n++) t.Step(6*n);
            Assert.Less(Change(b),-.01);
            Assert.Greater(b.Water.Cells[i].Silt,.01f);
            Assert.That(b.Water.Volume(),Is.EqualTo(water));
            // The fast shared face also scours its receiving cell before the flow stops.
            // Compare with that eroded bed to isolate deposition after deceleration.
            float scoured=t.LayerDepth[i+1];
            b.Water.Step(.02f);
            Assert.Greater(b.Water.Cells[i+1].Silt,0);
            var upstream=b.Water.Cells[i]; var adjacent=b.Water.Cells[i+1];
            upstream.X=adjacent.X=upstream.Z=adjacent.Z=0;
            b.Water.Cells[i]=upstream;
            b.Water.Cells[i+1]=adjacent;
            for (int n=15;n<45;n++) t.Step(6*n);
            Assert.Greater(t.LayerDepth[i+1],scoured);
            Assert.Less(b.Water.Cells[i+1].Silt,adjacent.Silt);
            Assert.That(t.Suspended()+t.Settled+t.Exported,Is.EqualTo(t.Lifted).Within(2e-5));
        }

        [Test]
        public void DiluteWaterStaysCloudyAfterHeavierGrainsHaveSettled()
        {
            using var b=new Basin(WorldOptions.Default);
            using var sediment=new Sediment(b,new Earthworks(b));
            int a=Basin.Cell(b.Lake.x,b.Lake.z),c=a+7;
            b.Water.Cells[a]=new Column { Depth=1, Silt=.00039f };
            b.Water.Cells[c]=new Column { Depth=1, Silt=.035f };
            double initial=sediment.Suspended();
            for (int j=1;j<=100;j++) sediment.Step(6*j);
            float dilute=b.Water.Cells[a].Silt;
            Assert.That(dilute,Is.InRange(.00031f,.00039f));
            Assert.Less(b.Water.Cells[c].Silt,.004f);
            var shallows=b.Water.Cells[a];
            shallows.Depth=.01f;
            b.Water.Cells[a]=shallows;
            sediment.Step(606);
            Assert.AreEqual(0,b.Water.Cells[a].Silt,1e-8f);
            Assert.AreEqual(initial,sediment.Suspended()+Change(b)+sediment.FineBed(),2e-5);
        }

        [Test]
        public void UnconfinedFillSpreadsWithoutCreatingMaterial()
        {
            using var b=new Basin(WorldOptions.Default);
            var earth=new Earthworks(b);
            using var t=new Sediment(b,earth);
            Vector3 p=new Vector3(-43,0,24);
            var initial=earth.Stroke(p,null,2.3f,5);
            float summit=b.Height(p.x,p.z);
            for (int n=1;n<=42;n++) t.Step(n*6);
            Assert.Less(b.Height(p.x,p.z),summit-.25f);
            Assert.Greater(t.Slid,.1f);
            Assert.That(t.FineBed()+Change(b)+t.Suspended(),Is.EqualTo(initial.Volume).Within(4e-5));
        }

        [Test]
        public void QuietWaterDoesNotCreateSediment()
        {
            using var b=new Basin(WorldOptions.Default);
            using var transport=new Sediment(b,new Earthworks(b));
            for (int i=1;i<6;i++) transport.Step(i*6);
            Assert.Zero(transport.Lifted);
            Assert.Zero(transport.Suspended());
            Assert.Zero(transport.Settled);
        }
    }
}
