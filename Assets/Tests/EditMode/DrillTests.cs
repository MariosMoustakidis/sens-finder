using System.Linq;
using NUnit.Framework;
using SensFinder.Core;

namespace SensFinder.Tests
{
    public class DrillTests
    {
        [Test]
        public void PerfectFlickerCompletesEveryTrial()
        {
            var area = SpawnArea.Default;
            var drill = new TargetDrill(DrillKind.Flick, "Flicks", 12, 2, 40, 7,
                DrillPlans.FlickDistances, DrillPlans.FlickRadius, 3.0, true, area);
            const double dt = 1.0 / 240;
            double t = 0;
            var aim = new Vec2d(0, 0);
            int shots = 0;
            drill.ShotFired += hit => shots++;
            drill.Begin(t);

            double spawnSeen = -1;
            for (int frame = 0; frame < 240 * 60 && !drill.Finished; frame++)
            {
                t += dt;
                bool fire = false;
                if (drill.InTrial)
                {
                    if (spawnSeen < 0) spawnSeen = t;
                    if (t - spawnSeen > 0.2)
                    {
                        aim = drill.Target.Position; // snap after a 200 ms "reaction"
                        fire = true;
                    }
                }
                else spawnSeen = -1;
                drill.Step(t, aim, fire);
            }

            Assert.IsTrue(drill.Finished);
            Assert.AreEqual(12, drill.Completed.Count);
            Assert.AreEqual(2, drill.Completed.Count(x => x.Warmup));
            Assert.IsTrue(drill.Completed.All(x => x.WasHit && !x.TimedOut));
            Assert.AreEqual(12, shots);
            Assert.IsTrue(drill.Completed.All(x => DrillPlans.FlickDistances.Contains(x.NominalDistance)));
            Assert.IsTrue(drill.Completed.All(x => area.Contains(x.TargetStart)));
            Assert.IsTrue(drill.Completed.All(x => area.InView(x.Start, x.TargetStart)));

            var rep = RoundReport.Build(40, drill.Completed, "test");
            Assert.AreEqual(10, rep.Flick.Trials);
            Assert.AreEqual(10, rep.Flick.ValidTrials);
            Assert.AreEqual(1.0, rep.Flick.Ratio.Mean, 0.02);
            Assert.AreEqual(1.0, rep.Flick.HitRate, 1e-9);
        }

        [TestCase(DrillKind.Flick, 106.26, 73.74)] // CS2 16:9
        [TestCase(DrillKind.Flick, 103.0, 70.53)]  // Valorant 16:9
        [TestCase(DrillKind.Flick, 90.0, 73.74)]   // CS2 4:3
        [TestCase(DrillKind.Micro, 106.26, 73.74)]
        public void TargetsStayInAreaAndOnScreen(DrillKind kind, double hfov, double vfov)
        {
            var area = SpawnArea.ForView(hfov, vfov);
            bool flick = kind == DrillKind.Flick;
            var drill = new TargetDrill(kind, "x", 400, 0, 40, 5,
                flick ? DrillPlans.FlickDistances : DrillPlans.MicroDistances,
                1.0, 3.0, flick, area);
            double t = 0;
            var aim = new Vec2d(0, 0);
            drill.Begin(t);
            for (int frame = 0; frame < 400000 && !drill.Finished; frame++)
            {
                t += 0.01;
                bool fire = drill.InTrial;
                if (fire) aim = drill.Target.Position; // snap and shoot, so the next spawn starts from the last target
                drill.Step(t, aim, fire);
            }

            Assert.AreEqual(400, drill.Completed.Count);
            foreach (var tr in drill.Completed)
            {
                Assert.IsTrue(area.Contains(tr.TargetStart), "outside area: " + tr.TargetStart);
                Assert.IsTrue(area.InView(tr.Start, tr.TargetStart), "off screen: " + tr.Start + " -> " + tr.TargetStart);
            }
            // every distance bucket still gets used
            var used = drill.Completed.Select(x => x.NominalDistance).Distinct().Count();
            Assert.AreEqual(flick ? DrillPlans.FlickDistances.Length : DrillPlans.MicroDistances.Length, used);
        }

        [Test]
        public void SpawnsInsideAreaEvenWhenLookingAway()
        {
            var area = SpawnArea.Default;
            var drill = new TargetDrill(DrillKind.Flick, "x", 3, 0, 40, 9,
                DrillPlans.FlickDistances, 1.0, 0.5, true, area);
            double t = 0;
            var behind = new Vec2d(180, 0);
            drill.Begin(t);
            for (int i = 0; i < 1000 && !drill.Finished; i++)
            {
                t += 0.01;
                drill.Step(t, behind, false);
            }
            Assert.AreEqual(3, drill.Completed.Count);
            Assert.IsTrue(drill.Completed.All(x => area.Contains(x.TargetStart)));
        }

        [Test]
        public void IdleTargetTimesOut()
        {
            var drill = new TargetDrill(DrillKind.Micro, "Micro", 2, 0, 40, 3,
                DrillPlans.MicroDistances, DrillPlans.MicroRadius, 1.0, false, SpawnArea.Default);
            double t = 0;
            drill.Begin(t);
            for (int i = 0; i < 2000 && !drill.Finished; i++)
            {
                t += 0.005;
                drill.Step(t, new Vec2d(0, 0), false);
            }
            Assert.AreEqual(2, drill.Completed.Count);
            Assert.IsTrue(drill.Completed.All(x => x.TimedOut && !x.WasHit));
        }

        [Test]
        public void PerfectTrackerStaysOnTarget()
        {
            var drill = new TrackingDrill("Tracking", 2, 0, 40, 11, DrillPlans.TrackingSpeeds, DrillPlans.TrackingRadius, 6.0, SpawnArea.Default);
            const double dt = 1.0 / 240;
            double t = 0;
            drill.Begin(t);
            var aim = new Vec2d(0, 0);
            for (int i = 0; i < 240 * 30 && !drill.Finished; i++)
            {
                t += dt;
                drill.Step(t, aim, false);
                aim = drill.Target.Position; // follow with one frame of delay
            }
            Assert.AreEqual(2, drill.Completed.Count);
            foreach (var tr in drill.Completed)
            {
                Assert.Greater(tr.Events.Count, 3);
                Assert.IsTrue(tr.Samples.All(s => System.Math.Abs(s.Target.X) <= SpawnArea.Default.HalfWidth + 1.0),
                    "tracking target left the play area");
                var r = TrackingAnalyzer.Analyze(tr);
                Assert.IsTrue(r.Valid);
                Assert.Greater(r.OnTarget, 0.95);
                Assert.AreEqual(1.0, r.VelocityGain, 0.05);
            }
        }
    }
}
