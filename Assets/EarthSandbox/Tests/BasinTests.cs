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

        [TestCase(1729, .48f)]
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
