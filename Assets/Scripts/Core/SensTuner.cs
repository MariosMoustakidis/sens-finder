using System;
using System.Collections.Generic;
using System.Linq;

namespace SensFinder.Core
{
    public enum TunerPhase
    {
        BiasSearch,
        Bracket,
        Done
    }

    public sealed class TunerSettings
    {
        public double WeightFlick = 0.45;
        public double WeightMicro = 0.30;
        public double WeightTracking = 0.25;
        /// <summary>Exponent applied to the raw correction (0.5 = move halfway in log space).</summary>
        public double Damping = 0.5;
        public double MaxStep = 0.15;
        public double MinStep = 0.03;
        public int MaxBiasRounds = 4;
        public double BracketWide = 0.15;
        public double BracketNarrow = 0.07;
        public double ConvergeTolerance = 0.03;
        public int MaxBracketRounds = 5;
        /// <summary>How many times each candidate is played per bracket round (interleaved, random order).</summary>
        public int BlockCycles = 2;
        public int MinValidTrials = 5;
        public int MinTrackingTrials = 3;
    }

    public sealed class BiasDecision
    {
        public int Round;
        public double InputCm360;
        public double CombinedRatio = double.NaN;
        public double CiLow = double.NaN;
        public double CiHigh = double.NaN;
        public bool Significant;
        public bool Applied;
        /// <summary>Factor applied to sensitivity (&gt;1 = faster).</summary>
        public double SensMultiplier = 1.0;
        public double NewCm360;
        public readonly List<string> Diagnostics = new List<string>();
    }

    public sealed class BracketCandidate
    {
        public double SensMultiplier;
        public double Cm360;
    }

    public sealed class BracketDecision
    {
        public int Round;
        public double CenterCm360;
        public double[] Multipliers;
        public double[] Scores;
        public double ChosenMultiplier;
        public bool VertexInside;
        public double NewCm360;
        public bool Converged;
    }

    /// <summary>
    /// Phase A nudges sensitivity against systematic over/undershoot. Phase B then plays three
    /// candidate sensitivities in interleaved blind blocks and fits a parabola to performance,
    /// which is robust to the player having adapted to whatever sensitivity they used last.
    /// </summary>
    public sealed class SensTuner
    {
        public readonly TunerSettings Settings;
        public readonly double StartCm360;
        public readonly List<BiasDecision> BiasHistory = new List<BiasDecision>();
        public readonly List<BracketDecision> BracketHistory = new List<BracketDecision>();

        readonly Random rng;
        double bracketWidth;

        public SensTuner(double startCm360, TunerSettings settings, int seed)
        {
            Settings = settings ?? new TunerSettings();
            StartCm360 = startCm360;
            CurrentCm360 = startCm360;
            Phase = TunerPhase.BiasSearch;
            bracketWidth = Settings.BracketWide;
            rng = new Random(seed);
        }

        public TunerPhase Phase { get; private set; }
        public double CurrentCm360 { get; private set; }
        public double BracketWidth { get { return bracketWidth; } }

        // ---------- Phase A ----------

        public BiasDecision SubmitBiasRound(RoundReport report)
        {
            if (Phase != TunerPhase.BiasSearch) throw new InvalidOperationException("Not in bias phase");

            var d = new BiasDecision { Round = BiasHistory.Count + 1, InputCm360 = CurrentCm360, NewCm360 = CurrentCm360 };
            d.Diagnostics.AddRange(Diagnose(report));

            double wSum = 0, rSum = 0, varSum = 0;
            Accumulate(report.Flick.Ratio, Settings.WeightFlick, Settings.MinValidTrials, ref wSum, ref rSum, ref varSum);
            Accumulate(report.Micro.Ratio, Settings.WeightMicro, Settings.MinValidTrials, ref wSum, ref rSum, ref varSum);
            Accumulate(report.Tracking.Gain, Settings.WeightTracking, Settings.MinTrackingTrials, ref wSum, ref rSum, ref varSum);

            if (wSum > 0)
            {
                double r = rSum / wSum;
                double se = Math.Sqrt(varSum) / wSum;
                d.CombinedRatio = r;
                d.CiLow = r - 1.96 * se;
                d.CiHigh = r + 1.96 * se;
                d.Significant = d.CiLow > 1.0 || d.CiHigh < 1.0;

                double m = Math.Pow(1.0 / r, Settings.Damping);
                m = Stats.Clamp(m, 1.0 - Settings.MaxStep, 1.0 + Settings.MaxStep);
                d.SensMultiplier = m;

                if (d.Significant && Math.Abs(m - 1.0) >= Settings.MinStep)
                {
                    d.Applied = true;
                    CurrentCm360 = CurrentCm360 / m; // faster sens = fewer cm per 360
                    d.NewCm360 = CurrentCm360;
                }
            }
            else
            {
                d.Diagnostics.Add("Not enough clean trials to judge over/undershoot this round.");
            }

            BiasHistory.Add(d);
            if (!d.Applied || BiasHistory.Count >= Settings.MaxBiasRounds)
                Phase = TunerPhase.Bracket;
            return d;
        }

        static void Accumulate(Summary s, double w, int minN, ref double wSum, ref double rSum, ref double varSum)
        {
            if (w <= 0 || s.N < minN || !Stats.IsFinite(s.Mean) || !Stats.IsFinite(s.Se)) return;
            wSum += w;
            rSum += w * s.Mean;
            varSum += w * w * s.Se * s.Se;
        }

        /// <summary>Plain-language explanations of what the round shows.</summary>
        public static List<string> Diagnose(RoundReport rep)
        {
            var notes = new List<string>();
            var flick = rep.Flick;
            var micro = rep.Micro;

            var longValues = rep.Results.Where(x => x.Valid && x.Trial.Kind == DrillKind.Flick && x.Trial.NominalDistance >= DrillPlans.LongFlick)
                .Select(x => x.PrimaryRatio);
            var longS = Stats.Summarize(longValues);
            var shortValues = rep.Results.Where(x => x.Valid && x.Trial.Kind == DrillKind.Flick && x.Trial.NominalDistance < DrillPlans.LongFlick)
                .Select(x => x.PrimaryRatio);
            var shortS = Stats.Summarize(shortValues);

            if (flick.Ratio.N >= 5)
            {
                if (flick.Ratio.CiExcludes(1.0))
                    notes.Add(flick.Ratio.Mean > 1
                        ? string.Format("Flicks overshoot by {0:0}% on average: your sensitivity is a bit fast for your arm/wrist movement.", (flick.Ratio.Mean - 1) * 100)
                        : string.Format("Flicks fall {0:0}% short on average: your sensitivity is a bit slow for your movement.", (1 - flick.Ratio.Mean) * 100));
                else if (flick.Ratio.Sd > 0.18)
                    notes.Add("Flicks land all over the place but with no consistent over/undershoot: that's consistency, not sensitivity. Practice will help more than changing the number.");
            }

            if (micro.Ratio.N >= 5 && micro.Ratio.CiExcludes(1.0))
                notes.Add(micro.Ratio.Mean > 1
                    ? "Small adjustments overshoot: the crosshair jumps past heads."
                    : "Small adjustments come up short: you need extra nudges to reach heads.");

            if (micro.Oscillations.N >= 5 && micro.Oscillations.Mean >= 1.5)
                notes.Add("You wobble back and forth around close targets. That often means the sensitivity is too high for fine aim.");

            bool longOver = longS.N >= 4 && longS.CiLow > 1.0;
            bool longUnder = longS.N >= 4 && longS.CiHigh < 1.0;
            bool smallUnder = (micro.Ratio.N >= 5 && micro.Ratio.CiHigh < 1.0) || (shortS.N >= 4 && shortS.CiHigh < 1.0);
            bool smallOver = (micro.Ratio.N >= 5 && micro.Ratio.CiLow > 1.0) || (shortS.N >= 4 && shortS.CiLow > 1.0);
            if (longOver && smallUnder)
                notes.Add("You overshoot long flicks but undershoot small ones. One sensitivity can't fix both; this is usually technique (big flicks driven by the arm, small ones by the wrist), so the tuner will compromise.");
            else if (longUnder && smallOver)
                notes.Add("You undershoot long flicks but overshoot small ones. That points to technique (stopping big arm movements early, twitchy wrist), not just the number.");

            // Direction (idea borrowed from directional-DPI mice): same sens, different landing by direction.
            var flicks = rep.Results.Where(x => x.Valid && x.Trial.Kind == DrillKind.Flick).ToList();
            AddDirectional(notes, "Flicks",
                "left", Stats.Summarize(flicks.Where(x => x.Trial.TargetStart.X < x.Trial.Start.X).Select(x => x.PrimaryRatio)),
                "right", Stats.Summarize(flicks.Where(x => x.Trial.TargetStart.X >= x.Trial.Start.X).Select(x => x.PrimaryRatio)));
            var micros = rep.Results.Where(x => x.Valid && x.Trial.Kind == DrillKind.Micro).ToList();
            Func<TrialResult, bool> sideways = x =>
                Math.Abs(x.Trial.TargetStart.X - x.Trial.Start.X) >= Math.Abs(x.Trial.TargetStart.Y - x.Trial.Start.Y);
            AddDirectional(notes, "Small adjustments",
                "sideways", Stats.Summarize(micros.Where(sideways).Select(x => x.PrimaryRatio)),
                "up/down", Stats.Summarize(micros.Where(x => !sideways(x)).Select(x => x.PrimaryRatio)));

            var tr = rep.Tracking;
            if (tr.Lag.N >= 2 && tr.Lag.Mean < -0.8)
                notes.Add(string.Format("While tracking you trail about {0:0.0} degrees behind the target.", -tr.Lag.Mean));
            if (tr.ReversalOvershoot.N >= 2 && tr.ReversalOvershoot.Mean > 2.0)
                notes.Add("When a strafing target changes direction you over-correct past it.");

            return notes;
        }

        static void AddDirectional(List<string> notes, string what, string aName, Summary a, string bName, Summary b)
        {
            if (a.N < 5 || b.N < 5) return;
            double diff = a.Mean - b.Mean;
            double se = Math.Sqrt(a.Se * a.Se + b.Se * b.Se);
            if (Math.Abs(diff) < 0.06 || Math.Abs(diff) < 1.96 * se) return;
            notes.Add(string.Format(
                "Direction matters: {0} going {1} land at {2:0}% of the distance, going {3} at {4:0}%. " +
                "Games only take one sensitivity, so this is about your arm/wrist path (directional-DPI mice like Corsair's PureVector correct it in hardware).",
                what, aName, a.Mean * 100, bName, b.Mean * 100));
        }

        // ---------- Phase B ----------

        public List<BracketCandidate> Candidates
        {
            get
            {
                var mults = new[] { 1.0 - bracketWidth, 1.0, 1.0 + bracketWidth };
                return mults.Select(m => new BracketCandidate { SensMultiplier = m, Cm360 = CurrentCm360 / m }).ToList();
            }
        }

        /// <summary>Candidate indices to play, each cycle in a fresh random order.</summary>
        public List<int> BuildBlockOrder()
        {
            var order = new List<int>();
            for (int c = 0; c < Settings.BlockCycles; c++)
            {
                var cycle = new List<int> { 0, 1, 2 };
                for (int i = cycle.Count - 1; i > 0; i--)
                {
                    int j = rng.Next(i + 1);
                    int tmp = cycle[i];
                    cycle[i] = cycle[j];
                    cycle[j] = tmp;
                }
                // avoid playing the same candidate twice in a row across cycles
                if (order.Count > 0 && order[order.Count - 1] == cycle[0])
                {
                    int tmp = cycle[0];
                    cycle[0] = cycle[1];
                    cycle[1] = tmp;
                }
                order.AddRange(cycle);
            }
            return order;
        }

        /// <summary>Each block report must have been played at one of Candidates' cm/360 values.</summary>
        public BracketDecision SubmitBracketRound(IList<RoundReport> blocks)
        {
            if (Phase == TunerPhase.BiasSearch) Phase = TunerPhase.Bracket;
            if (Phase != TunerPhase.Bracket) throw new InvalidOperationException("Tuning already finished");

            var cands = Candidates;
            var groups = new List<RoundReport>[cands.Count];
            for (int i = 0; i < groups.Length; i++) groups[i] = new List<RoundReport>();
            foreach (var b in blocks)
            {
                int best = 0;
                for (int i = 1; i < cands.Count; i++)
                    if (Math.Abs(cands[i].Cm360 - b.Cm360) < Math.Abs(cands[best].Cm360 - b.Cm360)) best = i;
                groups[best].Add(b);
            }

            double[] scores = ScoreCandidates(groups);
            double[] xs = cands.Select(c => Math.Log(c.SensMultiplier)).ToArray();

            bool concave;
            double vertex = ParabolaVertex(xs, scores, out concave);
            double xMin = xs.Min(), xMax = xs.Max();
            double chosenX;
            bool inside;
            if (concave && Stats.IsFinite(vertex))
            {
                chosenX = Stats.Clamp(vertex, xMin, xMax);
                inside = vertex > xMin * 0.9 && vertex < xMax * 0.9;
            }
            else
            {
                int best = 0;
                for (int i = 1; i < scores.Length; i++) if (scores[i] > scores[best]) best = i;
                chosenX = xs[best];
                inside = best == 1;
            }

            double mult = Math.Exp(chosenX);
            var d = new BracketDecision
            {
                Round = BracketHistory.Count + 1,
                CenterCm360 = CurrentCm360,
                Multipliers = cands.Select(c => c.SensMultiplier).ToArray(),
                Scores = scores,
                ChosenMultiplier = mult,
                VertexInside = inside,
            };

            CurrentCm360 = CurrentCm360 / mult;
            d.NewCm360 = CurrentCm360;
            double move = Math.Abs(mult - 1.0);

            bool narrow = bracketWidth <= Settings.BracketNarrow + 1e-9;
            if (!inside)
                bracketWidth = Settings.BracketWide;       // best is at the edge: keep exploring wide
            else if (!narrow)
                bracketWidth = Settings.BracketNarrow;     // found the hill: refine
            else if (move < Settings.ConvergeTolerance)
                d.Converged = true;

            BracketHistory.Add(d);
            if (d.Converged || BracketHistory.Count >= Settings.MaxBracketRounds)
                Phase = TunerPhase.Done;
            return d;
        }

        public void Finish()
        {
            Phase = TunerPhase.Done;
        }

        /// <summary>
        /// Composite score per candidate: hit rate and tracking on-target time up, time-to-kill and
        /// micro over/undershoot down. Each metric's differences are divided by its own
        /// measurement error, so a noisy metric can't outvote a precise one.
        /// </summary>
        public static double[] ScoreCandidates(IList<List<RoundReport>> groups)
        {
            int k = groups.Count;
            var scores = new double[k];
            int used = 0;

            Action<Func<List<RoundReport>, Summary>, double> add = (f, sign) =>
            {
                var vals = groups.Select(f).ToArray();
                if (vals.Any(v => !Stats.IsFinite(v.Mean) || !Stats.IsFinite(v.Se) || v.Se <= 1e-9)) return;
                double se = Math.Sqrt(vals.Average(v => v.Se * v.Se));
                double mean = vals.Average(v => v.Mean);
                for (int i = 0; i < k; i++) scores[i] += sign * (vals[i].Mean - mean) / se;
                used++;
            };

            add(g =>
            {
                int shots = g.Sum(b => b.Flick.Shots + b.Micro.Shots);
                int hits = g.Sum(b => b.Flick.Hits + b.Micro.Hits);
                if (shots == 0) return new Summary { Mean = double.NaN, Se = double.NaN };
                double p = (double)hits / shots;
                double pc = Stats.Clamp(p, 0.02, 0.98);
                return new Summary { N = shots, Mean = p, Se = Math.Sqrt(pc * (1 - pc) / shots) };
            }, +1);
            add(g => Stats.Pool(g.SelectMany(b => new[] { b.Flick.TimeToHit, b.Micro.TimeToHit })), -1);
            add(g => Stats.Pool(g.Select(b => b.Micro.AbsError)), -1);
            add(g => Stats.Pool(g.Select(b => b.Tracking.OnTarget)), +1);

            if (used > 0)
                for (int i = 0; i < k; i++) scores[i] /= used;
            return scores;
        }

        /// <summary>Vertex of the parabola through three points; concave is true when it opens downward.</summary>
        public static double ParabolaVertex(double[] x, double[] y, out bool concave)
        {
            double x1 = x[0], x2 = x[1], x3 = x[2], y1 = y[0], y2 = y[1], y3 = y[2];
            double denom = (x1 - x2) * (x1 - x3) * (x2 - x3);
            concave = false;
            if (Math.Abs(denom) < 1e-15) return double.NaN;
            double a = (x3 * (y2 - y1) + x2 * (y1 - y3) + x1 * (y3 - y2)) / denom;
            double b = (x3 * x3 * (y1 - y2) + x2 * x2 * (y3 - y1) + x1 * x1 * (y2 - y3)) / denom;
            concave = a < 0;
            if (Math.Abs(a) < 1e-15) return double.NaN;
            return -b / (2 * a);
        }
    }
}
