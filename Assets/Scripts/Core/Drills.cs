using System;
using System.Collections.Generic;

namespace SensFinder.Core
{
    public struct TargetState
    {
        public Vec2d Position;
        public double Radius; // angular radius, degrees
        public bool Visible;
    }

    /// <summary>
    /// Engine-free drill logic. The Unity side calls Step() every frame with the crosshair
    /// position and whether the player fired, then draws Target.
    /// </summary>
    public abstract class DrillBase
    {
        public readonly DrillKind Kind;
        public readonly string Name;
        public readonly int TotalTrials;
        public readonly int WarmupTrials;
        public readonly double Cm360;
        public readonly List<TrialData> Completed = new List<TrialData>();

        /// <summary>Seconds to keep recording after a hit, so a flick that clicks while passing through still shows its overshoot.</summary>
        public double TailSeconds = 0.2;
        /// <summary>Pause between trials.</summary>
        public double GapSeconds = 0.3;

        /// <summary>Raised on every shot with whether it hit.</summary>
        public event Action<bool> ShotFired;

        protected readonly Random Rng;
        protected TrialData Current;
        protected TargetState target;

        int trialIndex;
        double nextSpawnTime;
        double tailEndTime = -1;
        bool started;

        protected DrillBase(DrillKind kind, string name, int totalTrials, int warmupTrials, double cm360, int seed)
        {
            Kind = kind;
            Name = name;
            TotalTrials = totalTrials;
            WarmupTrials = warmupTrials;
            Cm360 = cm360;
            Rng = new Random(seed);
        }

        public TargetState Target { get { return target; } }
        public bool Finished { get; private set; }
        public int TrialNumber { get { return trialIndex; } }
        public bool InTrial { get { return Current != null && tailEndTime < 0; } }

        public void Begin(double time)
        {
            started = true;
            nextSpawnTime = time + 0.5;
        }

        public void Step(double time, Vec2d crosshair, bool fired)
        {
            if (!started || Finished) return;

            if (Current == null)
            {
                if (time < nextSpawnTime) return;
                if (trialIndex >= TotalTrials)
                {
                    Finished = true;
                    target.Visible = false;
                    return;
                }
                Current = new TrialData
                {
                    Kind = Kind,
                    Index = trialIndex,
                    Warmup = trialIndex < WarmupTrials,
                    Cm360 = Cm360,
                    StartTime = time,
                    Start = crosshair,
                };
                OnSpawn(time, crosshair);
                target.Visible = true;
                Current.TargetStart = target.Position;
                Current.TargetRadius = target.Radius;
            }

            bool active = tailEndTime < 0;
            if (active) OnUpdate(time, crosshair);

            bool hit = false;
            if (active && fired)
            {
                Current.Shots++;
                hit = target.Visible && AngleMath.AngularDistance(crosshair, target.Position) <= target.Radius;
                if (hit)
                {
                    Current.Hits++;
                    if (Current.HitTime < 0) Current.HitTime = time - Current.StartTime;
                }
                var handler = ShotFired;
                if (handler != null) handler(hit);
            }

            Current.Samples.Add(new AimSample
            {
                T = time - Current.StartTime,
                Crosshair = crosshair,
                Target = target.Position,
                Fired = active && fired,
                Hit = hit,
            });

            if (active)
            {
                if (ShouldEndTrial(time - Current.StartTime, hit))
                {
                    target.Visible = false;
                    tailEndTime = time + TailSeconds;
                }
            }
            else if (time >= tailEndTime)
            {
                Completed.Add(Current);
                Current = null;
                tailEndTime = -1;
                trialIndex++;
                nextSpawnTime = time + GapSeconds;
            }
        }

        protected abstract void OnSpawn(double time, Vec2d crosshair);
        protected virtual void OnUpdate(double time, Vec2d crosshair) { }
        protected abstract bool ShouldEndTrial(double elapsed, bool hitThisFrame);

        protected double Uniform(double lo, double hi)
        {
            return lo + Rng.NextDouble() * (hi - lo);
        }
    }

    /// <summary>Static targets at controlled angular distances: used for both flicks and micro-adjustments.</summary>
    public sealed class TargetDrill : DrillBase
    {
        readonly double[] distances;
        readonly double radius;
        readonly double timeout;
        readonly bool mostlyHorizontal;
        public double PitchLimit = 25.0;

        public TargetDrill(DrillKind kind, string name, int trials, int warmup, double cm360, int seed,
            double[] distances, double radius, double timeout, bool mostlyHorizontal)
            : base(kind, name, trials, warmup, cm360, seed)
        {
            this.distances = distances;
            this.radius = radius;
            this.timeout = timeout;
            this.mostlyHorizontal = mostlyHorizontal;
        }

        protected override void OnSpawn(double time, Vec2d crosshair)
        {
            double nominal = distances[Rng.Next(distances.Length)];
            double d = nominal * Uniform(0.95, 1.05);
            Vec2d off;
            if (mostlyHorizontal)
            {
                double side = Rng.Next(2) == 0 ? -1 : 1;
                double phi = Uniform(-25, 25) * Math.PI / 180.0;
                off = new Vec2d(side * d * Math.Cos(phi), d * Math.Sin(phi));
            }
            else
            {
                double theta = Uniform(0, 2 * Math.PI);
                off = new Vec2d(d * Math.Cos(theta), d * Math.Sin(theta));
            }

            var pos = crosshair + off;
            if (Math.Abs(pos.Y) > PitchLimit) pos.Y = crosshair.Y - off.Y;
            pos.Y = Stats.Clamp(pos.Y, -PitchLimit, PitchLimit);

            target.Position = pos;
            target.Radius = radius;
            Current.NominalDistance = nominal;
        }

        protected override bool ShouldEndTrial(double elapsed, bool hitThisFrame)
        {
            if (hitThisFrame) return true;
            if (elapsed >= timeout)
            {
                Current.TimedOut = true;
                return true;
            }
            return false;
        }
    }

    /// <summary>A target strafing left/right with random reversals, like an ADAD spam.</summary>
    public sealed class TrackingDrill : DrillBase
    {
        readonly double[] speeds;
        readonly double radius;
        readonly double duration;
        public double MinReverse = 0.35;
        public double MaxReverse = 1.1;
        public double MaxOffset = 35.0;

        double dir;
        double speed;
        double nextReverse;
        double lastTime;
        double centerX;

        public TrackingDrill(string name, int trials, int warmup, double cm360, int seed,
            double[] speeds, double radius, double duration)
            : base(DrillKind.Tracking, name, trials, warmup, cm360, seed)
        {
            this.speeds = speeds;
            this.radius = radius;
            this.duration = duration;
            TailSeconds = 0;
            GapSeconds = 0.8;
        }

        protected override void OnSpawn(double time, Vec2d crosshair)
        {
            speed = speeds[Rng.Next(speeds.Length)];
            dir = Rng.Next(2) == 0 ? -1 : 1;
            nextReverse = time + Uniform(MinReverse, MaxReverse);
            lastTime = time;
            centerX = crosshair.X;
            target.Position = crosshair;
            target.Radius = radius;
            Current.Speed = speed;
            Current.NominalDistance = 0;
        }

        protected override void OnUpdate(double time, Vec2d crosshair)
        {
            double dt = time - lastTime;
            lastTime = time;
            bool atEdge = (target.Position.X - centerX) * dir > MaxOffset;
            if (time >= nextReverse || atEdge)
            {
                dir = -dir;
                Current.Events.Add(time - Current.StartTime);
                nextReverse = time + Uniform(MinReverse, MaxReverse);
            }
            target.Position = new Vec2d(target.Position.X + dir * speed * dt, target.Position.Y);
        }

        protected override bool ShouldEndTrial(double elapsed, bool hitThisFrame)
        {
            return elapsed >= duration;
        }
    }

    public enum SessionLength
    {
        Quick,
        Standard
    }

    /// <summary>The drill line-ups for a bias round and for one comparison block.</summary>
    public static class DrillPlans
    {
        public static readonly double[] FlickDistances = { 5, 10, 20, 35, 55, 80 };
        public static readonly double[] MicroDistances = { 1, 2, 3, 4.5, 6 };
        public static readonly double[] TrackingSpeeds = { 15, 30, 45 };

        public const double FlickRadius = 1.4;
        public const double MicroRadius = 0.45; // roughly a head at mid range
        public const double TrackingRadius = 1.2;

        public static List<Func<DrillBase>> BiasRound(double cm360, int seed, SessionLength length)
        {
            bool quick = length == SessionLength.Quick;
            return Build(cm360, seed,
                quick ? 22 : 34, quick ? 3 : 4,
                quick ? 15 : 23, quick ? 2 : 3,
                quick ? 3 : 4);
        }

        public static List<Func<DrillBase>> Block(double cm360, int seed, SessionLength length)
        {
            bool quick = length == SessionLength.Quick;
            return Build(cm360, seed,
                quick ? 10 : 14, quick ? 2 : 3,
                quick ? 7 : 10, 2,
                quick ? 1 : 2);
        }

        static List<Func<DrillBase>> Build(double cm360, int seed, int flicks, int flickWarm, int micros, int microWarm, int tracks)
        {
            return new List<Func<DrillBase>>
            {
                () => new TargetDrill(DrillKind.Flick, "Flicks", flicks, flickWarm, cm360, seed,
                    FlickDistances, FlickRadius, 3.0, true),
                () => new TargetDrill(DrillKind.Micro, "Micro-adjustments", micros, microWarm, cm360, seed + 1,
                    MicroDistances, MicroRadius, 2.5, false),
                () => new TrackingDrill("Tracking", tracks, 0, cm360, seed + 2,
                    TrackingSpeeds, TrackingRadius, 6.0),
            };
        }
    }
}
