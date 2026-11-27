using System;
using System.Collections.Generic;
using System.Linq;

namespace SensFinder.Core
{
    /// <summary>What one trial says about the player's aim.</summary>
    public sealed class TrialResult
    {
        public TrialData Trial;
        public bool Valid;

        // Flick / micro
        /// <summary>How far the first fast movement went, relative to the target distance. &gt;1 overshoot, &lt;1 undershoot.</summary>
        public double PrimaryRatio = double.NaN;
        public double PerpendicularError = double.NaN;
        public double ReactionTime = double.NaN;
        public double PeakSpeed = double.NaN;
        public int Corrections;
        public int Oscillations;
        public double SettleTime = double.NaN;

        // Tracking
        public double OnTarget = double.NaN;
        /// <summary>Crosshair speed relative to target speed in steady strafes.</summary>
        public double VelocityGain = double.NaN;
        /// <summary>Mean distance ahead (+) or behind (-) the target along its motion, degrees.</summary>
        public double Lag = double.NaN;
        /// <summary>How far past the target the player over-corrects after it reverses, degrees.</summary>
        public double ReversalOvershoot = double.NaN;
    }

    public static class Kinematics
    {
        /// <summary>Velocity by finite difference over a +-halfWindow time window (robust to uneven frame times).</summary>
        public static double[] WindowedVelocity(IList<double> t, IList<double> s, double halfWindow)
        {
            int n = t.Count;
            var v = new double[n];
            int j = 0, k = 0;
            for (int i = 0; i < n; i++)
            {
                while (t[j] < t[i] - halfWindow) j++;
                if (k < i) k = i;
                while (k + 1 < n && t[k + 1] <= t[i] + halfWindow) k++;
                int a = j, b = k;
                if (a == b)
                {
                    if (i + 1 < n) b = i + 1;
                    else if (i > 0) a = i - 1;
                }
                double dt = t[b] - t[a];
                v[i] = dt > 1e-9 ? (s[b] - s[a]) / dt : 0;
            }
            return v;
        }
    }

    /// <summary>
    /// Splits a flick into its primary submovement and later corrections. The primary
    /// movement ends at the first speed minimum after the peak; where it landed relative to
    /// the target is the over/undershoot signal.
    /// </summary>
    public static class MovementAnalyzer
    {
        public static TrialResult Analyze(TrialData tr)
        {
            var r = new TrialResult { Trial = tr };
            var smp = tr.Samples;
            int n = smp.Count;
            if (n < 6) return r;

            Vec2d p0 = tr.Start, T = tr.TargetStart;
            Vec2d delta = T - p0;
            double D = delta.Length;
            if (D < 0.2) return r;
            Vec2d u = delta * (1.0 / D);
            Vec2d perp = new Vec2d(-u.Y, u.X);

            var t = new double[n];
            var s = new double[n];
            for (int i = 0; i < n; i++)
            {
                t[i] = smp[i].T;
                s[i] = (smp[i].Crosshair - p0).Dot(u);
            }
            var v = Kinematics.WindowedVelocity(t, s, 0.01);

            int peak = 0;
            for (int i = 1; i < n; i++) if (v[i] > v[peak]) peak = i;
            double vp = v[peak];
            if (vp < Math.Max(D, 2.0)) return r; // no clear movement toward the target

            double th = 0.1 * vp;
            int onset = peak;
            while (onset > 0 && v[onset - 1] > th) onset--;
            int end = peak;
            while (end < n - 1 && v[end] > th) end++;
            while (end < n - 1 && v[end + 1] < v[end] && v[end + 1] > 0) end++;

            r.PrimaryRatio = s[end] / D;
            r.PerpendicularError = (smp[end].Crosshair - T).Dot(perp);
            r.ReactionTime = t[onset];
            r.PeakSpeed = vp;

            int last = n - 1;
            if (tr.WasHit)
                while (last > 0 && t[last] > tr.HitTime) last--;

            double cth = Math.Max(0.15 * vp, 1.0);
            bool above = false;
            for (int i = end + 1; i <= last; i++)
            {
                bool a = Math.Abs(v[i]) > cth;
                if (a && !above) r.Corrections++;
                above = a;
            }

            double band = Math.Max(tr.TargetRadius * 0.25, 0.05);
            int lastSign = 0;
            for (int i = end; i <= last; i++)
            {
                double e = s[i] - D;
                if (Math.Abs(e) < band) continue;
                int sg = e > 0 ? 1 : -1;
                if (lastSign != 0 && sg != lastSign) r.Oscillations++;
                lastSign = sg;
            }

            if (tr.WasHit)
            {
                int outside = -1;
                for (int i = 0; i <= last; i++)
                    if ((smp[i].Crosshair - T).Length > tr.TargetRadius) outside = i;
                r.SettleTime = outside >= 0 && outside + 1 < n ? Math.Max(0, t[outside + 1] - t[onset]) : 0;
            }

            r.Valid = r.PrimaryRatio > 0.3 && r.PrimaryRatio < 3.0;
            return r;
        }
    }

    public static class TrackingAnalyzer
    {
        const double Skip = 0.5;      // ignore the first half second (acquiring the target)
        const double Reaction = 0.3;  // ignore this long after each reversal for gain/lag

        public static TrialResult Analyze(TrialData tr)
        {
            var r = new TrialResult { Trial = tr };
            var smp = tr.Samples;
            int n = smp.Count;
            if (n < 10) return r;

            var t = new double[n];
            var cx = new double[n];
            var tx = new double[n];
            for (int i = 0; i < n; i++)
            {
                t[i] = smp[i].T;
                cx[i] = smp[i].Crosshair.X;
                tx[i] = smp[i].Target.X;
            }
            var vc = Kinematics.WindowedVelocity(t, cx, 0.015);
            var vt = Kinematics.WindowedVelocity(t, tx, 0.015);

            double onT = 0, totT = 0, num = 0, den = 0, lagSum = 0, lagW = 0;
            for (int i = 1; i < n; i++)
            {
                double dt = t[i] - t[i - 1];
                if (t[i] < Skip) continue;
                totT += dt;
                if (AngleMath.AngularDistance(smp[i].Crosshair, smp[i].Target) <= tr.TargetRadius) onT += dt;
                if (InReactionWindow(tr.Events, t[i])) continue;
                if (Math.Abs(vt[i]) < 0.3 * tr.Speed) continue;
                num += vc[i] * vt[i] * dt;
                den += vt[i] * vt[i] * dt;
                lagSum += (cx[i] - tx[i]) * Math.Sign(vt[i]) * dt;
                lagW += dt;
            }

            var overs = new List<double>();
            foreach (double e in tr.Events)
            {
                if (e < Skip) continue;
                int before = Array.FindLastIndex(t, x => x <= e - 0.03);
                if (before < 0) continue;
                double dNew = -Math.Sign(vt[before]);
                if (dNew == 0) continue;
                double max = 0;
                for (int i = 0; i < n; i++)
                {
                    if (t[i] < e + 0.15 || t[i] > e + 0.7) continue;
                    max = Math.Max(max, (cx[i] - tx[i]) * dNew);
                }
                overs.Add(max);
            }

            r.OnTarget = totT > 0 ? onT / totT : double.NaN;
            r.VelocityGain = den > 0 ? num / den : double.NaN;
            r.Lag = lagW > 0 ? lagSum / lagW : double.NaN;
            r.ReversalOvershoot = overs.Count > 0 ? overs.Average() : double.NaN;
            r.Valid = totT > 1.0 && den > 0 && r.VelocityGain > 0.2 && r.VelocityGain < 3.0;
            return r;
        }

        static bool InReactionWindow(List<double> events, double time)
        {
            foreach (double e in events)
                if (time >= e - 0.02 && time < e + Reaction) return true;
            return false;
        }
    }

    public sealed class BucketStat
    {
        public double Distance;
        public Summary Ratio;
    }

    /// <summary>Aggregated results of one drill type within a round or block.</summary>
    public sealed class DrillStats
    {
        public DrillKind Kind;
        public int Trials;
        public int ValidTrials;
        public int Shots;
        public int Hits;
        public int TargetsHit;
        public Summary Ratio;
        public Summary AbsError;
        public Summary TimeToHit;
        public Summary Oscillations;
        public Summary Corrections;
        public Summary OnTarget;
        public Summary Gain;
        public Summary Lag;
        public Summary ReversalOvershoot;
        public readonly List<BucketStat> Buckets = new List<BucketStat>();

        public double HitRate { get { return Shots > 0 ? (double)Hits / Shots : double.NaN; } }
        public double KillRate { get { return Trials > 0 ? (double)TargetsHit / Trials : double.NaN; } }
    }

    /// <summary>All trials played at one sensitivity (a bias round or a comparison block).</summary>
    public sealed class RoundReport
    {
        public double Cm360;
        public string Label;
        public readonly List<TrialResult> Results = new List<TrialResult>();
        public DrillStats Flick = new DrillStats { Kind = DrillKind.Flick };
        public DrillStats Micro = new DrillStats { Kind = DrillKind.Micro };
        public DrillStats Tracking = new DrillStats { Kind = DrillKind.Tracking };

        public DrillStats Get(DrillKind k)
        {
            return k == DrillKind.Flick ? Flick : (k == DrillKind.Micro ? Micro : Tracking);
        }

        public static TrialResult AnalyzeTrial(TrialData t)
        {
            return t.Kind == DrillKind.Tracking ? TrackingAnalyzer.Analyze(t) : MovementAnalyzer.Analyze(t);
        }

        public static RoundReport Build(double cm360, IEnumerable<TrialData> trials, string label)
        {
            var rep = new RoundReport { Cm360 = cm360, Label = label };
            foreach (var t in trials)
            {
                if (t.Warmup) continue;
                rep.Results.Add(AnalyzeTrial(t));
            }

            foreach (DrillKind kind in new[] { DrillKind.Flick, DrillKind.Micro, DrillKind.Tracking })
            {
                var all = rep.Results.Where(x => x.Trial.Kind == kind).ToList();
                var valid = all.Where(x => x.Valid).ToList();
                var ds = rep.Get(kind);
                ds.Trials = all.Count;
                ds.ValidTrials = valid.Count;
                ds.Shots = all.Sum(x => x.Trial.Shots);
                ds.Hits = all.Sum(x => x.Trial.Hits);
                ds.TargetsHit = all.Count(x => x.Trial.WasHit);

                if (kind == DrillKind.Tracking)
                {
                    ds.OnTarget = Stats.Summarize(all.Select(x => x.OnTarget));
                    ds.Gain = Stats.Summarize(valid.Select(x => x.VelocityGain));
                    ds.Lag = Stats.Summarize(valid.Select(x => x.Lag));
                    ds.ReversalOvershoot = Stats.Summarize(valid.Select(x => x.ReversalOvershoot));
                    continue;
                }

                ds.Ratio = Stats.Summarize(valid.Select(x => x.PrimaryRatio));
                ds.AbsError = Stats.Summarize(valid.Select(x => Math.Abs(x.PrimaryRatio - 1.0)));
                ds.TimeToHit = Stats.Summarize(all.Where(x => x.Trial.WasHit).Select(x => x.Trial.HitTime));
                ds.Oscillations = Stats.Summarize(valid.Select(x => (double)x.Oscillations));
                ds.Corrections = Stats.Summarize(valid.Select(x => (double)x.Corrections));
                foreach (var g in valid.GroupBy(x => x.Trial.NominalDistance).OrderBy(g => g.Key))
                    ds.Buckets.Add(new BucketStat { Distance = g.Key, Ratio = Stats.Summarize(g.Select(x => x.PrimaryRatio)) });
            }
            return rep;
        }
    }
}
