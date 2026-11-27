using System;
using NUnit.Framework;
using SensFinder.Core;

namespace SensFinder.Tests
{
    public class AnalyzerTests
    {
        /// <summary>Minimum-jerk position profile, 0..1 over tau 0..1.</summary>
        static double MinJerk(double tau)
        {
            if (tau <= 0) return 0;
            if (tau >= 1) return 1;
            return 10 * Math.Pow(tau, 3) - 15 * Math.Pow(tau, 4) + 6 * Math.Pow(tau, 5);
        }

        /// <summary>
        /// A flick that reacts, makes a primary movement to D*gain, then corrects to D and clicks.
        /// Direction is arbitrary (dirDeg) to check the projection works off-axis.
        /// </summary>
        public static TrialData MakeFlick(double D, double gain, double dirDeg, double dt = 0.002, double radius = 1.4)
        {
            double ux = Math.Cos(dirDeg * Math.PI / 180), uy = Math.Sin(dirDeg * Math.PI / 180);
            var start = new Vec2d(12, -3);
            var target = start + new Vec2d(ux * D, uy * D);
            var tr = new TrialData
            {
                Kind = DrillKind.Flick,
                TargetRadius = radius,
                NominalDistance = D,
                Start = start,
                TargetStart = target,
            };

            const double react = 0.18, primary = 0.26, correct = 0.16, hold = 0.05;
            double A = D * gain;
            double end = react + primary + correct + hold;
            double hitTime = react + primary + correct + 0.02;
            for (double t = 0; t <= end + 0.2; t += dt)
            {
                double s;
                if (t < react) s = 0;
                else if (t < react + primary) s = A * MinJerk((t - react) / primary);
                else s = A + (D - A) * MinJerk((t - react - primary) / correct);
                bool fire = tr.HitTime < 0 && t >= hitTime;
                if (fire)
                {
                    tr.HitTime = t;
                    tr.Shots++;
                    tr.Hits++;
                }
                tr.Samples.Add(new AimSample
                {
                    T = t,
                    Crosshair = start + new Vec2d(ux * s, uy * s),
                    Target = target,
                    Fired = fire,
                    Hit = fire,
                });
            }
            return tr;
        }

        [TestCase(1.2)]
        [TestCase(0.85)]
        [TestCase(1.0)]
        public void FlickRatioMatchesPrimaryMovement(double gain)
        {
            var r = MovementAnalyzer.Analyze(MakeFlick(30, gain, 10));
            Assert.IsTrue(r.Valid);
            Assert.AreEqual(gain, r.PrimaryRatio, 0.02);
            Assert.AreEqual(0.18, r.ReactionTime, 0.04);
        }

        [Test]
        public void OvershootCountsOneCorrectionAndOneCrossing()
        {
            var r = MovementAnalyzer.Analyze(MakeFlick(30, 1.2, -20));
            Assert.AreEqual(1, r.Corrections);
            Assert.AreEqual(0, r.Oscillations); // stays on the far side then settles inside the band
        }

        [Test]
        public void MicroAdjustRatioWorksAtLowFrameRate()
        {
            var tr = MakeFlick(3, 1.25, 200, 1.0 / 144, 0.45);
            tr.Kind = DrillKind.Micro;
            var r = MovementAnalyzer.Analyze(tr);
            Assert.IsTrue(r.Valid);
            Assert.AreEqual(1.25, r.PrimaryRatio, 0.04);
        }

        [Test]
        public void NoMovementIsInvalid()
        {
            var tr = MakeFlick(30, 1.0, 0);
            for (int i = 0; i < tr.Samples.Count; i++)
            {
                var s = tr.Samples[i];
                s.Crosshair = tr.Start;
                tr.Samples[i] = s;
            }
            Assert.IsFalse(MovementAnalyzer.Analyze(tr).Valid);
        }

        // ---- tracking ----

        const double Speed = 30, Period = 0.7;

        static double TargetX(double t)
        {
            // starts moving right, reverses every Period
            int k = (int)Math.Floor(t / Period);
            double inSeg = t - k * Period;
            double x = 0;
            double dir = 1;
            for (int i = 0; i < k; i++)
            {
                x += dir * Speed * Period;
                dir = -dir;
            }
            return x + dir * Speed * inSeg;
        }

        static TrialData MakeTracking(Func<double, double> crosshairX)
        {
            var tr = new TrialData { Kind = DrillKind.Tracking, TargetRadius = 1.2, Speed = Speed };
            for (double e = Period; e < 6; e += Period) tr.Events.Add(e);
            for (double t = 0; t <= 6; t += 0.002)
            {
                tr.Samples.Add(new AimSample
                {
                    T = t,
                    Crosshair = new Vec2d(crosshairX(t), 0),
                    Target = new Vec2d(TargetX(t), 0),
                });
            }
            return tr;
        }

        [Test]
        public void DelayedTrackerTrailsBySpeedTimesDelay()
        {
            var r = TrackingAnalyzer.Analyze(MakeTracking(t => TargetX(t - 0.1)));
            Assert.IsTrue(r.Valid);
            Assert.AreEqual(-3.0, r.Lag, 0.3);
            Assert.AreEqual(1.0, r.VelocityGain, 0.05);
        }

        [Test]
        public void FastTrackerHasGainAboveOne()
        {
            var r = TrackingAnalyzer.Analyze(MakeTracking(t => 1.1 * TargetX(t - 0.1)));
            Assert.AreEqual(1.1, r.VelocityGain, 0.05);
        }

        [Test]
        public void PerfectTrackerIsAlwaysOnTarget()
        {
            var r = TrackingAnalyzer.Analyze(MakeTracking(TargetX));
            Assert.AreEqual(1.0, r.OnTarget, 1e-6);
            Assert.AreEqual(0.0, r.Lag, 0.05);
        }
    }
}
