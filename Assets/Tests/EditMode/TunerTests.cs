using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using SensFinder.Core;

namespace SensFinder.Tests
{
    /// <summary>
    /// A fake player with a hidden ideal cm/360 and a "habit" their muscle memory is tuned to.
    /// Over/undershoot comes from the gap between habit and the current sens; performance peaks
    /// at the ideal. The habit drifts toward whatever they're playing (motor adaptation).
    /// </summary>
    sealed class SimPlayer
    {
        public double Ideal;
        public double Habit;
        public double Adapt;
        readonly Random rng;

        public SimPlayer(double ideal, double habit, double adapt, int seed)
        {
            Ideal = ideal;
            Habit = habit;
            Adapt = adapt;
            rng = new Random(seed);
        }

        double Gauss()
        {
            double u1 = 1.0 - rng.NextDouble(), u2 = rng.NextDouble();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }

        IEnumerable<double> Many(int n, double mean, double sd)
        {
            for (int i = 0; i < n; i++) yield return mean + Gauss() * sd;
        }

        public RoundReport Play(double cm360)
        {
            var rep = new RoundReport { Cm360 = cm360, Label = "sim" };
            double ratio = Habit / cm360; // tuned for Habit, playing at cm360
            rep.Flick.Ratio = Stats.Summarize(Many(30, ratio, 0.12));
            rep.Micro.Ratio = Stats.Summarize(Many(20, ratio, 0.15));
            rep.Tracking.Gain = Stats.Summarize(Many(4, 1 + (ratio - 1) * 0.3, 0.05));

            double q = Math.Log(cm360 / Ideal);
            double perf = -q * q;
            rep.Flick.Shots = 100;
            rep.Flick.Hits = (int)Math.Round(100 * Stats.Clamp(0.7 + 3 * perf + Gauss() * 0.01, 0, 1));
            rep.Micro.Shots = 100;
            rep.Micro.Hits = (int)Math.Round(100 * Stats.Clamp(0.6 + 3 * perf + Gauss() * 0.01, 0, 1));
            rep.Flick.TimeToHit = Stats.Summarize(Many(10, 0.6 - 2 * perf, 0.01));
            rep.Micro.TimeToHit = Stats.Summarize(Many(8, 0.45 - 2 * perf, 0.01));
            rep.Micro.AbsError = Stats.Summarize(Many(8, 0.08 + Math.Abs(q) * 0.5, 0.005));
            rep.Tracking.OnTarget = Stats.Summarize(Many(2, 0.6 + 2 * perf, 0.01));

            Habit += (cm360 - Habit) * Adapt;
            return rep;
        }
    }

    public class TunerTests
    {
        static double Run(SensTuner tuner, SimPlayer p)
        {
            int guard = 0;
            while (tuner.Phase == TunerPhase.BiasSearch && guard++ < 20)
                tuner.SubmitBiasRound(p.Play(tuner.CurrentCm360));
            while (tuner.Phase == TunerPhase.Bracket && guard++ < 40)
            {
                var cands = tuner.Candidates;
                var blocks = tuner.BuildBlockOrder().Select(i => p.Play(cands[i].Cm360)).ToList();
                tuner.SubmitBracketRound(blocks);
            }
            Assert.AreEqual(TunerPhase.Done, tuner.Phase);
            return tuner.CurrentCm360;
        }

        [Test]
        public void UnadaptedPlayerStartingTooFastConvergesToIdeal()
        {
            var p = new SimPlayer(40, 40, 0.2, 1);
            var tuner = new SensTuner(28, null, 1);
            double result = Run(tuner, p);
            Assert.AreEqual(40, result, 40 * 0.05);
            Assert.IsTrue(tuner.BiasHistory[0].Applied, "first round should see the overshoot");
            Assert.Greater(tuner.BiasHistory[0].CombinedRatio, 1.2);
        }

        [Test]
        public void UnadaptedPlayerStartingTooSlowConvergesToIdeal()
        {
            var p = new SimPlayer(40, 40, 0.2, 2);
            double result = Run(new SensTuner(55, null, 2), p);
            Assert.AreEqual(40, result, 40 * 0.05);
        }

        [Test]
        public void FullyAdaptedPlayerShowsNoBiasButBracketStillFindsIdeal()
        {
            // Habit always equals the current sens, so over/undershoot can't help; only the
            // comparison blocks can find the ideal.
            var p = new SimPlayer(40, 60, 1.0, 3);
            var tuner = new SensTuner(60, null, 3);
            double result = Run(tuner, p);
            Assert.AreEqual(40, result, 40 * 0.05);
        }

        [Test]
        public void AlreadyIdealStaysPut()
        {
            var p = new SimPlayer(40, 40, 0.2, 4);
            double result = Run(new SensTuner(40, null, 4), p);
            Assert.AreEqual(40, result, 40 * 0.03);
        }

        [Test]
        public void StepIsCappedAt15Percent()
        {
            var p = new SimPlayer(40, 40, 0, 5);
            var tuner = new SensTuner(20, null, 5);
            var d = tuner.SubmitBiasRound(p.Play(20));
            Assert.AreEqual(0.85, d.SensMultiplier, 1e-9);
            Assert.AreEqual(20 / 0.85, d.NewCm360, 1e-9);
        }

        [Test]
        public void ParabolaVertexOfKnownCurve()
        {
            bool concave;
            double v = SensTuner.ParabolaVertex(new[] { -0.1, 0, 0.12 },
                new[] { -Math.Pow(-0.1 - 0.05, 2), -Math.Pow(0 - 0.05, 2), -Math.Pow(0.12 - 0.05, 2) }, out concave);
            Assert.IsTrue(concave);
            Assert.AreEqual(0.05, v, 1e-9);
        }

        [Test]
        public void BlockOrderPlaysEachCandidateOncePerCycle()
        {
            var tuner = new SensTuner(40, new TunerSettings { BlockCycles = 3 }, 9);
            var order = tuner.BuildBlockOrder();
            Assert.AreEqual(9, order.Count);
            for (int c = 0; c < 3; c++)
                CollectionAssert.AreEquivalent(new[] { 0, 1, 2 }, order.Skip(c * 3).Take(3).ToArray());
            for (int i = 1; i < order.Count; i++) Assert.AreNotEqual(order[i - 1], order[i]);
        }

        [Test]
        public void DiagnosesDistanceDependentPattern()
        {
            var rep = new RoundReport { Cm360 = 40 };
            var rng = new Random(1);
            foreach (double d in new[] { 5.0, 10, 20, 35, 55, 80 })
            {
                for (int i = 0; i < 6; i++)
                {
                    double ratio = (d >= 35 ? 1.15 : 0.88) + (rng.NextDouble() - 0.5) * 0.04;
                    rep.Results.Add(new TrialResult
                    {
                        Trial = new TrialData { Kind = DrillKind.Flick, NominalDistance = d },
                        Valid = true,
                        PrimaryRatio = ratio,
                    });
                }
            }
            var notes = SensTuner.Diagnose(rep);
            Assert.IsTrue(notes.Any(n => n.Contains("overshoot long flicks but undershoot small")));
        }

        [Test]
        public void DiagnosesLeftRightDifference()
        {
            var rep = new RoundReport { Cm360 = 40 };
            var rng = new Random(2);
            for (int i = 0; i < 20; i++)
            {
                bool left = i % 2 == 0;
                rep.Results.Add(new TrialResult
                {
                    Trial = new TrialData
                    {
                        Kind = DrillKind.Flick,
                        NominalDistance = 20,
                        Start = new Vec2d(0, 0),
                        TargetStart = new Vec2d(left ? -20 : 20, 0),
                    },
                    Valid = true,
                    PrimaryRatio = (left ? 0.88 : 1.02) + (rng.NextDouble() - 0.5) * 0.04,
                });
            }
            var notes = SensTuner.Diagnose(rep);
            Assert.IsTrue(notes.Any(n => n.Contains("going left")));
        }
    }
}
