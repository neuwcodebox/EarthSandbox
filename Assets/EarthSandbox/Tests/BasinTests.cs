using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;

namespace EarthSandbox.Tests
{
    public sealed class BasinTests
    {
        [Test]
        public void AWaterFrontReachesEveryPatchAtTheSharedCornerAndRecedes()
        {
            using var cells=new NativeArray<Column>(Basin.Side*Basin.Side,Allocator.TempJob);
            using var wet=new NativeArray<byte>(64,Allocator.TempJob);
            var check=new WaterSurface.Occupied { Cells=cells,Wet=wet };
            int site=95+95*Basin.Side;
            check.Cells[site]=new Column { Depth=.16f };
            check.Run(wet.Length);
            for (int i=0;i<wet.Length;i++)
                Assert.AreEqual(i/8<2 && i%8<2 ? 1 : 0,wet[i]);
            check.Cells[site]=default;
            check.Cells[cells.Length-1]=new Column { Depth=.1f };
            check.Run(wet.Length);
            for (int i=0;i<wet.Length;i++) Assert.AreEqual(i==wet.Length-1 ? 1 : 0,wet[i]);
        }

        [Test]
        public void OffshoreSurfaceMeetsEveryCoastVertexAndCoversTheFullRing()
        {
            WaterSurface.OffshoreGrid(out var points,out var faces);
            const int coast=4*Basin.Span;
            for (int i=0;i<coast;i++) Assert.AreEqual(1,(points[i+1]-points[i]).sqrMagnitude);
            Assert.AreEqual(points[0],points[coast]);
            double twiceArea=0;
            for (int i=0;i<faces.Length;i+=3)
            {
                var a=points[faces[i]];
                var b=points[faces[i+1]]-a;
                var c=points[faces[i+2]]-a;
                double area=(double)b.x*c.z-(double)b.z*c.x;
                if (area<=0) Assert.Fail($"Inverted surface at triangle {i/3}");
                twiceArea+=area;
            }
            double outer=points[^1].z;
            Assert.AreEqual(8*(outer*outer-Basin.Radius*Basin.Radius),twiceArea,.1);
        }

        [Test]
        public void TinyBedChangesAccumulateAcrossPatchSeamsWithoutAlteringTheWaterBed()
        {
            using var changes=GroundChanges.Allocate();
            const int n=Basin.GroundSide;
            using var heights=new NativeArray<float>(n*10,Allocator.TempJob);
            using var published=new NativeArray<float>(n*10,Allocator.TempJob);
            var edit=new GroundChanges.Publish { Ground=heights,Surface=published,Changes=changes };
            for (int i=1;i<=4;i++)
            {
                changes.Clear();
                foreach (int x in new[]{7,8,16})
                {
                    int z=x==7 ? 7 : 8;
                    edit.Ground[x+z*n]=(x==7 ? -1 : x==8 ? 1 : .1f)*i*.0008f;
                    changes.Mark(x,z);
                }
                edit.Run();
                Assert.AreEqual(i==4 ? 2 : 0,changes.Active.Length);
                Assert.AreEqual(i*.0008f,heights[8+8*n]);
            }
            Assert.AreEqual(heights[7+7*n],published[7+7*n]);
            Assert.AreEqual(heights[8+8*n],published[8+8*n]);
            Assert.AreEqual(0,published[16+8*n]);
            Assert.AreEqual(1UL<<63,changes.Points[0]);
            Assert.AreEqual(1UL,changes.Points[GroundChanges.Side+1]);
        }

        [TestCase(2)]
        [TestCase(4)]
        public void FarTilesCoverTheirAreaAndMatchEveryNeighbouringEdge(int stride)
        {
            const int width=64,row=width+1;
            int[] faces=Landscape.TileTriangles(width,stride);
            var edges=new HashSet<(int,int)>();
            int twiceArea=0;
            void Edge(int a,int b)
            {
                if (!edges.Remove((b,a))) Assert.IsTrue(edges.Add((a,b)));
            }
            for (int j=0;j<faces.Length;j+=3)
            {
                int a=faces[j],b=faces[j+1],c=faces[j+2];
                int area=(b/row-a/row)*(c%row-a%row)-(c/row-a/row)*(b%row-a%row);
                Assert.Greater(area,0);
                twiceArea+=area;
                Edge(a,b);
                Edge(b,c);
                Edge(c,a);
            }
            Assert.AreEqual(2*width*width,twiceArea);
            for (int x=0;x<width;x++)
            {
                Assert.IsTrue(edges.Remove((x*row,(x+1)*row)));
                Assert.IsTrue(edges.Remove((width*row+x,width*row+x+1)));
                Assert.IsTrue(edges.Remove(((x+1)*row+width,x*row+width)));
                Assert.IsTrue(edges.Remove((x+1,x)));
            }
            Assert.IsEmpty(edges);
        }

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
        public void DistantLandIncludesLowHorizonsEvenOnContinentalMaps()
        {
            var options=WorldOptions.Default;
            for (int seed=1729;seed<1736;seed++)
            {
                options.Seed=seed;
                var g=new Geography(options);
                int land=0,low=0;
                for(int i=0;i<96;i++)
                {
                    var a=i*(Unity.Mathematics.math.PI/48);
                    var p=new Unity.Mathematics.float2(Unity.Mathematics.math.cos(a),Unity.Mathematics.math.sin(a))*1800;
                    float h=g.Elevation(p);
                    if(h<=0) continue;
                    land++;
                    if(h<100) low++;
                }
                Assert.GreaterOrEqual(low*2,land,"Repeated high rim on seed "+seed);
            }
        }

        [Test]
        public void NextWorldExploresDifferentLandformsAndShorelines()
        {
            var options=WorldOptions.Default;
            var edges=new HashSet<int>();
            for(int seed=0;seed<36;seed++)
            {
                options.Seed=seed;
                var g=new Geography(options);
                int mask=0;
                for(int x=-Basin.Radius;x<=Basin.Radius;x+=8)
                {
                    if(g.Distance(new Unity.Mathematics.float2(x,-Basin.Radius))<0) mask|=1;
                    if(g.Distance(new Unity.Mathematics.float2(x, Basin.Radius))<0) mask|=2;
                    if(g.Distance(new Unity.Mathematics.float2(-Basin.Radius,x))<0) mask|=4;
                    if(g.Distance(new Unity.Mathematics.float2( Basin.Radius,x))<0) mask|=8;
                }
                edges.Add(mask);
            }
            Assert.Contains(0,new List<int>(edges),"An inland lake must be possible");
            Assert.IsTrue(edges.Contains(15),"Water can extend beyond all four edges");
            Assert.GreaterOrEqual(edges.Count,5,"Shoreline arrangement should vary across seeds");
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
        public void UsableWaterAndLandingWithOrWithoutAnOutlet(int seed, float coast)
        {
            var options = WorldOptions.Default;
            options.Seed = seed;
            options.Coast = coast;
            using var b = new Basin(options);
            Assert.Greater(b.Sample(b.Lake).Depth,2);
            Assert.Greater(b.Pier.y, b.Lake.y);
            Assert.AreEqual(b.Height(b.Pier.x, b.Pier.z), b.Pier.y);
            Assert.IsTrue(b.Sample(b.Outlet).HasSurface);
            if (!b.Shape.ThroughRiver) return;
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
        }
    }
}
