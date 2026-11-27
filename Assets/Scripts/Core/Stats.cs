using System;
using System.Collections.Generic;
using System.Linq;

namespace SensFinder.Core
{
    /// <summary>Mean, spread and 95% confidence interval of a set of values.</summary>
    public struct Summary
    {
        public int N;
        public double Mean;
        public double Sd;
        public double Se;
        public double CiLow;
        public double CiHigh;

        public bool HasData { get { return N > 0; } }

        /// <summary>True when the 95% CI lies entirely above or below the value.</summary>
        public bool CiExcludes(double value)
        {
            return N >= 2 && (CiLow > value || CiHigh < value);
        }
    }

    public static class Stats
    {
        // Two-sided 95% t critical values for df = 1..30.
        static readonly double[] T95 =
        {
            12.706, 4.303, 3.182, 2.776, 2.571, 2.447, 2.365, 2.306, 2.262, 2.228,
            2.201, 2.179, 2.160, 2.145, 2.131, 2.120, 2.110, 2.101, 2.093, 2.086,
            2.080, 2.074, 2.069, 2.064, 2.060, 2.056, 2.052, 2.048, 2.045, 2.042
        };

        public static double TCritical95(int df)
        {
            if (df < 1) return double.PositiveInfinity;
            if (df <= 30) return T95[df - 1];
            if (df <= 60) return 2.000;
            if (df <= 120) return 1.980;
            return 1.960;
        }

        public static bool IsFinite(double v)
        {
            return !double.IsNaN(v) && !double.IsInfinity(v);
        }

        public static Summary Summarize(IEnumerable<double> values)
        {
            var xs = values.Where(IsFinite).ToList();
            var s = new Summary { N = xs.Count };
            if (s.N == 0)
            {
                s.Mean = s.Sd = s.Se = s.CiLow = s.CiHigh = double.NaN;
                return s;
            }

            s.Mean = xs.Average();
            if (s.N == 1)
            {
                s.Sd = 0;
                s.Se = double.PositiveInfinity;
                s.CiLow = double.NegativeInfinity;
                s.CiHigh = double.PositiveInfinity;
                return s;
            }

            double mean = s.Mean;
            double ss = xs.Sum(x => (x - mean) * (x - mean));
            s.Sd = Math.Sqrt(ss / (s.N - 1));
            s.Se = s.Sd / Math.Sqrt(s.N);
            double half = TCritical95(s.N - 1) * s.Se;
            s.CiLow = s.Mean - half;
            s.CiHigh = s.Mean + half;
            return s;
        }

        /// <summary>N-weighted mean of several summaries' means (NaN if none have data).</summary>
        public static double PooledMean(IEnumerable<Summary> summaries)
        {
            double sum = 0;
            int n = 0;
            foreach (var s in summaries)
            {
                if (s.N <= 0 || !IsFinite(s.Mean)) continue;
                sum += s.Mean * s.N;
                n += s.N;
            }
            return n > 0 ? sum / n : double.NaN;
        }

        /// <summary>Combines summaries of the same measurement: N-weighted mean, pooled within-group SD.</summary>
        public static Summary Pool(IEnumerable<Summary> summaries)
        {
            int n = 0, df = 0;
            double sum = 0, ss = 0;
            foreach (var s in summaries)
            {
                if (s.N <= 0 || !IsFinite(s.Mean)) continue;
                n += s.N;
                sum += s.Mean * s.N;
                if (s.N > 1)
                {
                    df += s.N - 1;
                    ss += (s.N - 1) * s.Sd * s.Sd;
                }
            }
            var r = new Summary { N = n, Mean = n > 0 ? sum / n : double.NaN };
            r.Sd = df > 0 ? Math.Sqrt(ss / df) : double.NaN;
            r.Se = df > 0 ? r.Sd / Math.Sqrt(n) : double.NaN;
            double half = df > 0 ? TCritical95(df) * r.Se : double.NaN;
            r.CiLow = r.Mean - half;
            r.CiHigh = r.Mean + half;
            return r;
        }

        public static double Clamp(double v, double lo, double hi)
        {
            return v < lo ? lo : (v > hi ? hi : v);
        }
    }
}
