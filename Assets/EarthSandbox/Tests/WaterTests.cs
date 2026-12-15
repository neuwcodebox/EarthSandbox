using System;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace EarthSandbox.Tests
{
    public sealed class WaterTests
    {
        const float Dt = SimulationClock.StepSeconds;

        [TestCase(1,0)]
        [TestCase(-1,0)]
        [TestCase(0,1)]
        [TestCase(0,-1)]
        public void LongWaveOnlyEntersFacingWaterAndAccountsForVolume(int x,int z)
        {
            const int n=53;
            using var g=new WaterGrid(n,n,1);
            for (int i=0;i<n*n;i++) g.Fill(i,-8,0);
            int edge=26-x*26+(26-z*26)*n;
            int next=edge+(x==0 ? 1 : n);
            g.Fill(next,2,0);
            double before=g.Volume();
            var sea=new Swell { A=new Surge { Entry=new float2(-26*x,26-26*z-Basin.Radius),
                Direction=new float2(x,z),Speed=15,Period=10,Count=1,Height=8,Radius=22 } };
            g.OpenCoast=true;
            g.Step(Dt,sea);
            Assert.Greater(g.Surface(edge),0);
            Assert.Zero(g.Cells[next].Depth);
            Assert.Zero(g.Surface(n*n-1-edge));
            Assert.That(g.Volume()-before,Is.EqualTo(g.BoundaryVolume).Within(.001));
        }

        [TestCase(1,0)]
        [TestCase(-1,0)]
        [TestCase(0,1)]
        [TestCase(0,-1)]
        public void TallCrestCrossesTheFirstFaceWithoutAnEdgeWall(int x,int z)
        {
            const int n=65,r=n/2;
            using var g=new WaterGrid(n,n,1) { OpenCoast=true,Friction=.12f };
            for (int i=0;i<n*n;i++) g.Fill(i,-8,0);
            int edge=r-x*r+(r-z*r)*n,step=x+z*n;
            var wave=new Surge { Entry=new float2(-x*r,r-z*r-Basin.Radius),
                Direction=new float2(x,z),Speed=13.25f,Period=9,Count=1,Height=45,Radius=280,Travel=-55 };
            double start=g.Volume();
            float peak=0,jump=0;
            for (int t=1;t<=310;t++)
            {
                g.Step(Dt,new Swell { A=wave.At(t*Dt) });
                peak=math.max(peak,g.Surface(edge+step));
                jump=math.max(jump,math.abs(g.Surface(edge)-g.Surface(edge+step)));
            }
            Assert.Greater(peak,30);
            Assert.Less(jump,4,"The inlet should not be steeper than the travelling front");
            Assert.That(g.Volume()-start,Is.EqualTo(g.BoundaryVolume).Within(.02));
        }

        [TestCase(19)]
        [TestCase(45)]
        public void ALongCrestCrossesTheShelfWithoutCollapsingToAStep(float height)
        {
            const float depth=15;
            using var water=new WaterGrid(1,285,1) { SeaBoundary=true,Friction=.12f };
            for (int k=0;k<285;k++) water.Fill(k,-depth,0);
            double before=water.Volume();
            var wave=new Surge { Entry=new float2(0,-Basin.Radius), Direction=new float2(0,1),
                Height=height,Count=1,Period=9,Radius=300,Speed=15,Travel=-60 };
            float jump=0,peak=0;
            int near=0,far=0;
            for (int t=1;t<=940;t++)
            {
                water.Step(Dt,new Swell { A=wave.At(t*Dt) });
                if (near==0 && water.Surface(12)>height*.4f) near=t;
                if (far==0 && water.Surface(105)>height*.4f) far=t;
                peak=math.max(peak,water.Surface(105));
                for (int i=10;i<115;i++)
                    jump=math.max(jump,math.abs(water.Surface(i)-water.Surface(i+1)));
            }
            Assert.Greater(near,0);
            Assert.Greater(far,near);
            Assert.Greater(peak,height*.66f);
            Assert.Less(jump,height*.085f,"An offshore face should span many cells");
            Assert.That(water.Volume()-before,Is.EqualTo(water.BoundaryVolume).Within(.01));
        }

        [TestCase(false, false)]
        [TestCase(false, true)]
        [TestCase(true, false)]
        [TestCase(true, true)]
        public void ARunningBoreClimbsThenDrainsWithoutAddingWater(bool reverse,bool vertical)
        {
            int slow=Run(1,.1f);
            int quick=Run(7,.1f);
            Assert.That(quick,Is.GreaterThan(slow+1));
            Assert.That(Run(7,.5f),Is.LessThan(quick));

            int Run(float speed,float slope)
            {
                using var sea=new WaterGrid(vertical ? 1 : 64,vertical ? 64 : 1,1);
                int Index(int i) => reverse ? 63-i : i;
                for(int i=0;i<64;i++) sea.Fill(Index(i),Mathf.Max(-1,(i-28)*slope),0);
                for(int i=14;i<28;i++)
                {
                    int k=Index(i);
                    var c=sea.Cells[k];
                    c.Depth+=.6f;
                    int face=reverse ? k-1 : k;
                    sea.Cells[k]=c;
                    var edge=sea.Cells[face];
                    if (vertical) edge.Z=c.Depth*speed*(reverse ? -1 : 1);
                    else edge.X=c.Depth*speed*(reverse ? -1 : 1);
                    sea.Cells[face]=edge;
                }
                double volume=sea.Volume();
                int reach=0,end=0;
                for(int i=0;i<900;i++)
                {
                    sea.Step(Dt);
                    end=0;
                    for(int j=28;j<64;j++)
                        if(sea.Cells[Index(j)].Depth>.035f) end=j-28;
                    reach=Math.Max(reach,end);
                }
                Assert.That(end,Is.LessThan(reach));
                Assert.That(sea.Volume(),Is.EqualTo(volume).Within(.0001));
                return reach;
            }
        }

        [Test]
        public void RisingCrestEntrainsAirBeforeItReachesTheBank()
        {
            using var basin=new Basin(WorldOptions.Default);
            using var air=new Aeration(basin);
            var sea=basin.Water;
            var events=new Signals(basin,null);
            // A steady 8 m/s current should transport existing foam without producing it.
            int fast=Sample(-9,1,1.5f,1.5f,0);
            for (int i=fast-1;i<=fast+1;i++)
                sea.Cells[i]=new Column { Depth=1.5f,X=12 };
            // Compare both horizontal directions with a falling front and a trough.
            int coast=Sample(0,Basin.Side,1.54f,1.11f,.62f);
            int channel=Sample(9,1,1.54f,1.11f,.62f);
            int flat=Sample(18,Basin.Side,1.5f,1.5f,0);
            int receding=Sample(27,Basin.Side,1.54f,1.11f,-.62f);
            int hollow=Sample(36,Basin.Side,1.94f,1.31f,.62f);
            double volume=sea.Volume();
            air.Step(3,events,0);
            Assert.Greater(air.Foam[coast],0);
            Assert.AreEqual(air.Foam[coast],air.Foam[channel],.00001f);
            foreach (int k in new[] {flat,fast,receding,hollow}) Assert.Zero(air.Foam[k]);
            Assert.AreEqual(volume,sea.Volume());

            int Sample(int x,int axis,float behind,float ahead,float rise)
            {
                int k=Basin.Cell(x,0);
                for (int z=-2;z<=2;z++)
                for (int j=-2;j<=2;j++)
                {
                    int i=k+j+z*Basin.Side;
                    sea.Bed[i]=-1.5f;
                    float d=i==k-axis ? behind : i==k+axis ? ahead : 1.5f;
                    float flux=1.05f+(i==k-axis ? .5f*rise : -.5f*rise);
                    sea.Cells[i]=new Column { Depth=d,X=axis==1 ? flux : 0,Z=axis==1 ? 0 : flux };
                }
                return k;
            }
        }

        [Test]
        public void ASteepDeepWaveSpillsOnTheLeadingFaceOnly()
        {
            using var basin=new Basin(WorldOptions.Default);
            using var air=new Aeration(basin);
            var water=basin.Water;
            int front=Profile(0,1,1,7);
            int trough=Profile(9,1,-1,7);
            int drawdown=Profile(18,1,1,-7);
            int swell=Profile(27,1,.05f,1);
            int opposed=Profile(36,-1,1,7);
            double volume=water.Volume();
            air.Step(3,new Signals(basin,null),0);
            Assert.Greater(air.Foam[front],0);
            foreach (int cell in new[] {trough,drawdown,swell,opposed})
                Assert.Zero(air.Foam[cell]);
            Assert.AreEqual(volume,water.Volume());

            int Profile(int x,float velocity,float slope,float rise)
            {
                int k=Basin.Cell(x,0);
                for (int z=-1;z<=1;z++)
                for (int j=-1;j<=1;j++)
                {
                    int i=k+j+z*Basin.Side;
                    water.Bed[i]=-10;
                    float offset=j==-1 ? .25f : j==1 ? -1.21f : 0;
                    float flux=velocity*10+(j<0 ? .5f : -.5f)*rise;
                    water.Cells[i]=new Column { Depth=10+offset*slope, X=flux };
                }
                return k;
            }
        }

        [Test]
        public void ClosedSteppedBasinStaysStillForAMinute()
        {
            using var grid = new WaterGrid(24, 13, .25f);
            for (int z = 0, i = 0; z < grid.Height; ++z)
            for (int x = 0; x < grid.Width; ++x, ++i)
                grid.Fill(i, .21f * x + (z < 5 ? .76f : 0), 4.3f);
            double initial = grid.Volume(), error = 0;
            float excursion = 0;
            for (int step = 0; step < 3600; step++)
            {
                grid.Step(Dt);
                error = Math.Max(error, Math.Abs(grid.Volume() - initial) / initial);
                for (int i = 0; i < grid.Cells.Length; i++)
                {
                    if (grid.Cells[i].Depth <= 0) continue;
                    excursion = Math.Max(excursion, Math.Abs(grid.Surface(i) - 4.3f));
                }
            }
            TestContext.WriteLine($"volume drift {error:P6}, max surface change {excursion} m");
            Assert.Less(error, .01);
            Assert.Less(excursion, .0002f);
        }

        [Test]
        public void SubmergedVolumeRaisesLevelOnlyOnceAndRemovalRestoresIt()
        {
            using var grid = new WaterGrid(8, 5, .5f) { Friction = .85f };
            for (int i = 0; i < grid.Cells.Length; ++i) grid.Fill(i, 0, 2);
            double initial = grid.Volume();
            for (int sign = 1; sign >= -1; sign -= 2)
            {
                for (int step = 0; step < 900; step++)
                {
                    if (step < 60) grid.Bed[18] += sign * .1f / (60 * grid.Area);
                    grid.Step(Dt);
                }
                float target = sign > 0 ? 2.01f : 2;
                TestContext.WriteLine($"target {target} m, corner {grid.Surface(0)} m, water {grid.Volume()} m³");
                for (int i = 0; i < grid.Cells.Length; ++i)
                    Assert.AreEqual(target, grid.Surface(i), .002);
                Assert.AreEqual(initial, grid.Volume(), .001);
            }
        }

        [Test]
        public void ANewlyOpenedChannelCarriesWaterAndSoilWithoutMakingEither()
        {
            using var grid = new WaterGrid(44, 7, .5f);
            for (int z = 0, i = 0; z < grid.Height; ++z)
            for (int x = 0; x < grid.Width; ++x, ++i)
            {
                grid.Fill(i, x == 10 ? 4 : -.01f * x, x < 10 ? 2 : -1);
                var c = grid.Cells[i];
                c.Silt = c.Depth * .045f;
                grid.Cells[i] = c;
            }
            double initial = grid.Volume();
            for (int step = 0; step < 180; step++) grid.Step(Dt);
            Assert.Zero(grid.Cells[13].Depth);
            for (int z = 0; z < grid.Height; ++z) grid.Bed[z * grid.Width + 10] = 0;
            double maxError = 0;
            for (int step = 0; step < 3600; step++)
            {
                if (step == 240)
                {
                    Assert.Greater(grid.Cells[18].Depth, .01f);
                    Assert.Greater(grid.Cells[18].Silt, 0);
                    for (int z = 0; z < grid.Height; ++z) grid.Bed[z * grid.Width + 10] = 4;
                }
                grid.Step(Dt);
                maxError = Math.Max(maxError, Math.Abs(grid.Volume() - initial) / initial);
            }
            double soil = 0;
            foreach (var c in grid.Cells)
            {
                Assert.That(c.Depth, Is.InRange(0f, 3f));
                Assert.That(c.Silt, Is.InRange(0f, 1f));
                soil += grid.Area * c.Silt;
            }
            TestContext.WriteLine($"minute max water error {maxError:P7}, suspended {soil:F6} m³");
            Assert.Less(maxError, .01);
            Assert.AreEqual(initial * .045, soil, .001);
        }

        [Test]
        public void AnOpenMouthExportsWaterAndSuspendedLoadExactlyOnce()
        {
            // A symmetric breach spans many rows. The open end admits waves,
            // but incoming water must not bring the exported soil back in.
            const int width=99, height=103;
            using var g=new WaterGrid(width,height,.16f) { SeaBoundary=true };
            double initialSilt=0;
            for (int z=0,i=0;z<height;z++)
            for (int x=0;x<width;x++,i++)
            {
                float floor=z==36 && Math.Abs(x-width/2)>9 ? 3 : -2.5f;
                g.Fill(i,floor,z>36 ? 1.7f : .38f);
                var c=g.Cells[i];
                c.Silt=.029f*c.Depth;
                initialSilt+=c.Silt*g.Area;
                g.Cells[i]=c;
            }
            double start=g.Volume();
            for (int t=0;t<95;t++) g.Step(Dt);
            double finalSilt=0;
            float asymmetry=0,least=0;
            for (int z=0,i=0;z<height;z++)
            for (int x=0;x<width;x++,i++)
            {
                var c=g.Cells[i];
                least=Math.Min(least,Math.Min(c.Depth,c.Silt));
                finalSilt+=g.Area*c.Silt;
                float opposite=g.Cells[z*width+width-1-x].Depth;
                asymmetry=Math.Max(asymmetry,Math.Abs(c.Depth-opposite));
            }
            Assert.Zero(least);
            Assert.Less(g.BoundaryVolume,0);
            Assert.Less(g.BoundarySediment,0);
            Assert.AreEqual(start+g.BoundaryVolume,g.Volume(),.0005);
            Assert.AreEqual(initialSilt+g.BoundarySediment,finalSilt,.00003);
            Assert.Less(asymmetry,.0001f);
            TestContext.WriteLine($"net {g.BoundaryVolume:F5} m³, solids {g.BoundarySediment:F6} m³, mirror {asymmetry:E3} m");
        }

        [Test]
        public void CoastalExchangeTracksAllFourSidesAndLeavesDryRimsAlone()
        {
            using var grid=new WaterGrid(37,29,1);
            int w=grid.Width,h=grid.Height;
            for (int i=0;i<w*h;i++) grid.Fill(i,1,0);
            int[] mouths={ w/2,w*(h-1)+w/2,w*(h/2),w*(h/2)+w-1 };
            foreach (int i in mouths)
            {
                grid.Fill(i,-2,1);
                var c=grid.Cells[i];
                c.Silt=.15f;
                grid.Cells[i]=c;
            }
            double initial=grid.Volume();
            grid.OpenCoast=true;
            grid.Step(Dt);
            double remaining=0;
            foreach (int i in mouths)
            {
                var c=grid.Cells[i];
                Assert.Less(c.Depth,3);
                Assert.AreEqual(.05f*c.Depth,c.Silt,1e-6f);
                remaining+=c.Silt;
            }
            Assert.AreEqual(initial+grid.BoundaryVolume,grid.Volume(),1e-5);
            Assert.AreEqual(.6+grid.BoundarySediment,remaining,1e-5);
            Assert.Zero(grid.Cells[0].Depth);
            Assert.Zero(grid.Cells[w*h-1].Depth);
        }

        [Test]
        public void WindSetsWaveEnergyButOnlyAnOpenBoundaryCanDriveTheShore()
        {
            const int n = 120;
            double Measure(bool open, float wind)
            {
                using var grid = new WaterGrid(1, n, 1) { SeaBoundary = open };
                for (int i = 0; i < n; i++) grid.Fill(i, Math.Max(-14, (i-105)*.22f), 0);
                double initial = grid.Volume(), error = 0;
                float wash = 0, early = 0;
                double energy = 0;
                for (int tick = 1; tick <= 3600; tick++)
                {
                    var incoming = Swell.Offshore(new Vector2(0, wind), new float2(3, 7), tick*Dt);
                    grid.Step(Dt, incoming);
                    if (tick < 300) early = Math.Max(early, Math.Abs(grid.Surface(95)));
                    wash = Math.Max(wash, grid.Cells[106].Depth);
                    if (tick > 900) energy += grid.Surface(95)*grid.Surface(95);
                    error = Math.Max(error, Math.Abs(grid.Volume() - grid.BoundaryVolume - initial));
                }
                TestContext.WriteLine($"open={open}, wind={wind}, peak wash={wash:F3}, early={early:F4}, energy={energy:F3}, drift={error:F6}");
                Assert.Less(error/initial, .0001);
                Assert.Less(early, .002f, "The boundary disturbance must take time to reach the shelf");
                if (open && wind > 0) Assert.Greater(wash, .025f, "The wave must wet the initially dry bank");
                if (!open) Assert.AreEqual(0, grid.BoundaryVolume);
                return energy;
            }
            Assert.Less(Measure(false, 14), .0001);
            double onshore = Measure(true, 14), offshore = Measure(true, -14), still = Measure(true, 0);
            Assert.Greater(onshore, offshore);
            Assert.Greater(offshore, still);
            Assert.Greater(still, 0);
        }

        [TestCase(2f)]
        [TestCase(.5f)]
        public void OpenSeaReturnsLessThanOneTenthOfTheIncidentPeak(float depth)
        {
            const float dx = .25f;
            using var grid = new WaterGrid(1, 256, dx) { Friction = 0, SeaBoundary = true };
            for (int z = 0; z < grid.Height; ++z)
            {
                float offset = (z + .5f) * dx - 32;
                grid.Fill(z, -depth, .006f * (float)Math.Exp(-offset * offset / 3));
            }
            double before = grid.Volume();
            double t = 16 / Math.Sqrt(9.81 * depth);
            float direct = 0, bounce = 0;
            for (int step = 1; step * Dt < 4 * t; ++step)
            {
                grid.Step(Dt);
                float level = Math.Abs((grid.Surface(63) + grid.Surface(64)) * .5f);
                if (step * Dt < 2 * t) direct = Math.Max(direct, level);
                else bounce = Math.Max(bounce, level);
            }
            TestContext.WriteLine($"h={depth} m, open reflection ratio {bounce / direct:P3}");
            Assert.AreEqual(before + grid.BoundaryVolume, grid.Volume(), .0002);
            Assert.Greater(direct, .002f);
            Assert.Less(bounce, direct * .1f);
        }

        [Test]
        public void AnObliqueFrontTurnsTowardTheNormalOnAShallowShelf()
        {
            // A plane pulse starts along a 30 degree normal. Observe its
            // first transmitted maximum, before it can return from the walls.
            const int width=108, height=112, middle=height/2, edge=52;
            const float step=.5f;
            using var grid=new WaterGrid(width,height,step) { Friction=0 };
            for (int z=0, i=0;z<height;z++)
            for (int x=0;x<width;x++,i++)
            {
                float distance=step*(.8660254f*(x-24)+.5f*(z-middle));
                grid.Fill(i,x<edge ? -2f : -.5f,.006f*Mathf.Exp(-distance*distance/3));
            }
            // Measure both components of the arrival-time gradient over 4 m.
            int[] stations={42+middle*width,62+middle*width};
            int[] offset={-4,4,-4*width,4*width};
            float[,] head=new float[2,4], at=new float[2,4];
            for (int n=1;n*Dt<=6.5f;n++)
            {
                grid.Step(Dt);
                for (int k=0;k<2;k++)
                for (int j=0;j<4;j++)
                {
                    float h=grid.Surface(stations[k]+offset[j]);
                    if (h<=head[k,j]) continue;
                    head[k,j]=h;
                    at[k,j]=n*Dt;
                }
            }

            for (int k=0;k<2;k++)
            {
                for (int j=0;j<4;j++)
                    Assert.Greater(head[k,j],.001f,"The pulse must reach each station");
                float dx=at[k,1]-at[k,0], dz=at[k,3]-at[k,2];
                float bearing=Mathf.Atan2(dz,dx)*Mathf.Rad2Deg;
                float speed=4/Mathf.Sqrt(dx*dx+dz*dz);
                float depth=k==0 ? 2 : .5f;
                float expected=Mathf.Asin(.5f*Mathf.Sqrt(depth/2))*Mathf.Rad2Deg;
                TestContext.WriteLine($"h={depth} m, angle {bearing:F2}°, speed {speed:F3} m/s");
                Assert.AreEqual(expected,bearing,3,"Front direction from the surface crests");
                Assert.AreEqual(Mathf.Sqrt(9.81f*depth),speed,.2f);
            }
        }

        [TestCase(2f)]
        [TestCase(.5f)]
        public void LongPulseReflectsAtDepthDependentTime(float depth)
        {
            const float dx = .25f;
            using var grid = new WaterGrid(256, 1, dx) { Friction = 0 };
            for (int x = 0; x < grid.Width; ++x)
            {
                float offset = (x + .5f) * dx - 32;
                grid.Fill(x, 0, depth + .006f * (float)Math.Exp(-offset * offset / 3));
            }
            double t = 16 / Math.Sqrt(9.81 * depth);
            float direct = 0, bounce = 0, td = 0, tb = 0;
            for (int step = 1; step * Dt < 4 * t; ++step)
            {
                grid.Step(Dt);
                float level = (grid.Surface(191) + grid.Surface(192)) * .5f - depth;
                if (step * Dt < 2 * t && level > direct) { direct = level; td = step * Dt; }
                if (step * Dt > 2 * t && level > bounce) { bounce = level; tb = step * Dt; }
            }
            TestContext.WriteLine($"h={depth} m, peaks at {td:F3} and {tb:F3} s ({direct:F5}, {bounce:F5} m)");
            Assert.AreEqual(t, td, .20);
            Assert.AreEqual(3 * t, tb, .35);
            Assert.Greater(bounce, direct * .6f);
        }
    }
}
