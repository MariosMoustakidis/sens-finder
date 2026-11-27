using System;
using System.Globalization;

namespace SensFinder.Core
{
    /// <summary>
    /// Aim position in (yaw, pitch) degrees. Yaw is unwrapped (it keeps counting past 360),
    /// so it stays proportional to mouse counts, which is the space sensitivity acts in.
    /// </summary>
    public struct Vec2d
    {
        public double X; // yaw, degrees, positive = right
        public double Y; // pitch, degrees, positive = up

        public Vec2d(double x, double y)
        {
            X = x;
            Y = y;
        }

        public static Vec2d operator +(Vec2d a, Vec2d b) { return new Vec2d(a.X + b.X, a.Y + b.Y); }
        public static Vec2d operator -(Vec2d a, Vec2d b) { return new Vec2d(a.X - b.X, a.Y - b.Y); }
        public static Vec2d operator *(Vec2d a, double k) { return new Vec2d(a.X * k, a.Y * k); }

        public double Dot(Vec2d o) { return X * o.X + Y * o.Y; }
        public double Length { get { return Math.Sqrt(X * X + Y * Y); } }

        public override string ToString()
        {
            return string.Format(CultureInfo.InvariantCulture, "({0:0.###}, {1:0.###})", X, Y);
        }
    }

    public static class AngleMath
    {
        const double Deg2Rad = Math.PI / 180.0;

        /// <summary>Unit view direction for yaw/pitch, in Unity's axes (x right, y up, z forward).</summary>
        public static void Direction(Vec2d a, out double x, out double y, out double z)
        {
            double yaw = a.X * Deg2Rad, pitch = a.Y * Deg2Rad;
            double cp = Math.Cos(pitch);
            x = cp * Math.Sin(yaw);
            y = Math.Sin(pitch);
            z = cp * Math.Cos(yaw);
        }

        /// <summary>True angle in degrees between two view directions.</summary>
        public static double AngularDistance(Vec2d a, Vec2d b)
        {
            double ax, ay, az, bx, by, bz;
            Direction(a, out ax, out ay, out az);
            Direction(b, out bx, out by, out bz);
            double dot = ax * bx + ay * by + az * bz;
            if (dot > 1) dot = 1;
            if (dot < -1) dot = -1;
            return Math.Acos(dot) / Deg2Rad;
        }
    }
}
