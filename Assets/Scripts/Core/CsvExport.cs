using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace SensFinder.Core
{
    /// <summary>One row per analysed trial, for digging into a session in a spreadsheet.</summary>
    public static class CsvExport
    {
        public static string Build(IEnumerable<RoundReport> reports)
        {
            var sb = new StringBuilder();
            sb.AppendLine("round,cm360,drill,trial,distance_deg,speed_dps,valid,hit,time_to_hit_s,shots,primary_ratio,perp_error_deg,reaction_s,corrections,oscillations,settle_s,on_target,velocity_gain,lag_deg,reversal_overshoot_deg");
            foreach (var rep in reports)
            {
                foreach (var r in rep.Results)
                {
                    var t = r.Trial;
                    sb.Append(Escape(rep.Label)).Append(',')
                      .Append(F(rep.Cm360)).Append(',')
                      .Append(t.Kind).Append(',')
                      .Append(t.Index).Append(',')
                      .Append(F(t.NominalDistance)).Append(',')
                      .Append(F(t.Speed)).Append(',')
                      .Append(r.Valid ? 1 : 0).Append(',')
                      .Append(t.WasHit ? 1 : 0).Append(',')
                      .Append(t.WasHit ? F(t.HitTime) : "").Append(',')
                      .Append(t.Shots).Append(',')
                      .Append(F(r.PrimaryRatio)).Append(',')
                      .Append(F(r.PerpendicularError)).Append(',')
                      .Append(F(r.ReactionTime)).Append(',')
                      .Append(r.Corrections).Append(',')
                      .Append(r.Oscillations).Append(',')
                      .Append(F(r.SettleTime)).Append(',')
                      .Append(F(r.OnTarget)).Append(',')
                      .Append(F(r.VelocityGain)).Append(',')
                      .Append(F(r.Lag)).Append(',')
                      .Append(F(r.ReversalOvershoot))
                      .AppendLine();
                }
            }
            return sb.ToString();
        }

        static string F(double v)
        {
            return Stats.IsFinite(v) ? v.ToString("0.####", CultureInfo.InvariantCulture) : "";
        }

        static string Escape(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            if (s.IndexOf(',') < 0 && s.IndexOf('"') < 0) return s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
    }
}
