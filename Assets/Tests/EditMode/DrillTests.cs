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
            var drill = new TargetDrill(DrillKind.Flick, "Flicks", 12, 2, 40, 7,
                DrillPlans.FlickDistances, DrillPlans.FlickRadius, 3.0, true);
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
            Assert.IsTrue(drill.Completed.All(x => System.Math.Abs(x.TargetStart.Y) <= 25.0 + 1e-9));

            var rep = RoundReport.Build(40, drill.Completed, "test");
            Assert.AreEqual(10, rep.Flick.Trials);
            Assert.AreEqual(10, rep.Flick.ValidTrials);
            Assert.AreEqual(1.0, rep.Flick.Ratio.Mean, 0.02);
            Assert.AreEqual(1.0, rep.Flick.HitRate, 1e-9);
        }

        [Test]
        public void IdleTargetTimesOut()
        {
            var drill = new TargetDrill(DrillKind.Micro, "Micro", 2, 0, 40, 3,
                DrillPlans.MicroDistances, DrillPlans.MicroRadius, 1.0, false);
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
            var drill = new TrackingDrill("Tracking", 2, 0, 40, 11, DrillPlans.TrackingSpeeds, DrillPlans.TrackingRadius, 6.0);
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
                var r = TrackingAnalyzer.Analyze(tr);
                Assert.IsTrue(r.Valid);
                Assert.Greater(r.OnTarget, 0.95);
                Assert.AreEqual(1.0, r.VelocityGain, 0.05);
            }
        }
    }
}
