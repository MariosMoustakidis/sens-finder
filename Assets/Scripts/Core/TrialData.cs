using System.Collections.Generic;

namespace SensFinder.Core
{
    public enum DrillKind
    {
        Flick,
        Micro,
        Tracking
    }

    public struct AimSample
    {
        /// <summary>Seconds since the target appeared.</summary>
        public double T;
        public Vec2d Crosshair;
        public Vec2d Target;
        public bool Fired;
        public bool Hit;
    }

    /// <summary>Everything recorded for one target (flick/micro) or one tracking run.</summary>
    public sealed class TrialData
    {
        public DrillKind Kind;
        public int Index;
        public bool Warmup;
        /// <summary>Sensitivity (cm/360) the trial was played at.</summary>
        public double Cm360;
        public double TargetRadius;
        /// <summary>Requested spawn distance in degrees (used for grouping).</summary>
        public double NominalDistance;
        /// <summary>Tracking target speed in deg/s.</summary>
        public double Speed;
        public double StartTime;
        public Vec2d Start;
        public Vec2d TargetStart;
        public int Shots;
        public int Hits;
        /// <summary>Seconds from spawn to first hit, or -1.</summary>
        public double HitTime = -1;
        public bool TimedOut;
        /// <summary>Tracking: times (s since start) the target reversed direction.</summary>
        public readonly List<double> Events = new List<double>();
        public readonly List<AimSample> Samples = new List<AimSample>();

        public bool WasHit { get { return HitTime >= 0; } }
    }
}
