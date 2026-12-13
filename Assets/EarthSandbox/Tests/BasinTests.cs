using System.Collections.Generic;
using NUnit.Framework;

namespace EarthSandbox.Tests
{
    public sealed class BasinTests
    {
        [Test]
        public void ASeedSelectsLandAndSupportsIndependentlyOfWeatherAndPlanting()
        {
            var settings = WorldOptions.Default;
            using var first = new Basin(settings);
            settings.TreeCover = .12f;
            settings.Climate = 1;
            settings.Season = .93f;
            using var same = new Basin(settings);
            Assert.AreEqual(first.Bluff, same.Bluff);
            Assert.AreEqual(first.Pier, same.Pier);
            Assert.AreEqual(first.Outlet, same.Outlet);
            Assert.AreEqual(first.Water.Volume(), same.Water.Volume());
            for (int i = 0; i < same.Ground.Length; i += 67)
                Assert.AreEqual(first.Ground[i], same.Ground[i]);

            settings.Seed = 4283;
            using var other = new Basin(settings);
            Assert.AreNotEqual(first.Shape.Shore(-80), other.Shape.Shore(-80));
            Assert.AreNotEqual(first.Outlet, other.Outlet);
            Assert.AreNotEqual(first.Height(-75, 100), other.Height(-75, 100));
        }

        [Test]
        public void ThinRunoffFollowsTheCutInsteadOfBridgingIt()
        {
            using var basin=new Basin(WorldOptions.Default);
            // Four equally wet corners sit 1.3 metres above the middle of
            // an excavated patch. A film cannot suspend a body over that cut.
            const float thin=.0016f;
            for (int x=0;x<2;x++)
            for (int z=0;z<2;z++)
            {
                int i=Basin.Cell(x,z);
                basin.Water.Bed[i]=4;
                basin.Water.Cells[i]=new Column { Depth=thin };
            }
            int mid=Basin.GroundSide/2+1;
            basin.Ground[mid*Basin.GroundSide+mid]=2.7f;
            var at=new UnityEngine.Vector3(.5f,4,.5f);
            var film=basin.Sample(at);
            Assert.AreEqual(thin,film.Depth,1e-6f);
            Assert.AreEqual(2.7f+thin,film.Level,1e-6f);

            int corner=Basin.Cell(0,0);
            basin.Water.Bed[corner]=4.32f;
            basin.Water.Cells[corner]=new Column { Depth=.032f };
            var edge=basin.Sample(at);
            Assert.IsFalse(edge.HasSurface);
            Assert.AreEqual((.032f+thin*3)*.25f,edge.Depth,1e-6f);
            basin.Water.Bed[corner]=4;
            for (int x=0;x<2;x++)
            for (int z=0;z<2;z++)
                basin.Water.Cells[Basin.Cell(x,z)]=new Column { Depth=.48f };
            var pool=basin.Sample(at);
            Assert.AreEqual(4.48f,pool.Level,1e-5f);
            Assert.AreEqual(1.78f,pool.Depth,1e-5f);

            basin.Water.Bed[corner]=4.78f;
            basin.Water.Cells[corner]=default;
            var bank=basin.Sample(at);
            Assert.AreEqual(4.48f,bank.Level,1e-5f);
            Assert.AreEqual(1.78f,bank.Depth,1e-5f);
        }

        [Test]
        public void NegativeOneDoesNotAliasTheZeroSeed()
        {
            var options = WorldOptions.Default;
            options.Seed = 0;
            var zero = new Geography(options);
            options.Seed = -1;
            var other = new Geography(options);
            Assert.AreNotEqual(zero.Shore(10),other.Shore(10));
            Assert.AreNotEqual(zero.Lake,other.Lake);
        }

        [Test]
        public void NextWorldExploresDifferentLandformsAndShorelines()
        {
            var options=WorldOptions.Default;
            var forms=new HashSet<Landform>();
            var banks=new HashSet<int>();
            float length=0, width=0;
            for (int i=0;i<7;i++,options.Seed++)
            {
                var g=new Geography(options);
                forms.Add(g.Form);
                banks.Add((int)(g.Shore(270)/20));
                length=UnityEngine.Mathf.Max(length,g.Radius.y/g.Radius.x);
                width=UnityEngine.Mathf.Max(width,g.Radius.x/g.Radius.y);
            }
            Assert.AreEqual(7,forms.Count);
            Assert.GreaterOrEqual(banks.Count,3);
            Assert.Greater(length,1.6f);
            Assert.Greater(width,1.1f);
        }

        [TestCase(1729, .48f)]
        [TestCase(1730, .48f)]
        [TestCase(1731, .48f)]
        [TestCase(1732, .48f)]
        [TestCase(1733, .48f)]
        [TestCase(1734, .48f)]
        [TestCase(1735, .48f)]
        [TestCase(4283, .48f)]
        [TestCase(0, 0)]
        [TestCase(-1, 1)]
        [TestCase(6021, .75f)]
        public void WaterHasAConnectedRouteToOpenSea(int seed, float coast)
        {
            var options = WorldOptions.Default;
            options.Seed = seed;
            options.Coast = coast;
            using var b = new Basin(options);
            int start = Basin.Cell(b.Lake.x, b.Lake.z);
            var seen = new HashSet<int> { start };
            var next = new Queue<int>();
            next.Enqueue(start);
            bool sea = false;
            while (next.Count > 0)
            {
                var i = next.Dequeue();
                if (i < Basin.Side) sea = true;
                void Visit(int j)
                {
                    if (j < 0 || j >= b.Water.Cells.Length || b.Water.Cells[j].Depth <= 0 || !seen.Add(j)) return;
                    next.Enqueue(j);
                }
                Visit(i - Basin.Side);
                Visit(i + Basin.Side);
                if (i % Basin.Side > 0) Visit(i - 1);
                if (i % Basin.Side < Basin.Span) Visit(i + 1);
            }
            Assert.IsTrue(sea);
            Assert.IsTrue(seen.Contains(Basin.Cell(b.Outlet.x, b.Outlet.z)));
            Assert.Greater(b.Pier.y, b.Lake.y);
            Assert.AreEqual(b.Height(b.Pier.x, b.Pier.z), b.Pier.y);
        }
    }
}
