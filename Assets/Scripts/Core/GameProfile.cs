using System;
using System.Globalization;

namespace SensFinder.Core
{
    /// <summary>
    /// How a game turns mouse counts into rotation, and what FOV it renders with.
    /// The trainer copies both so a tuned value feels identical in-game.
    /// </summary>
    public sealed class GameProfile
    {
        public readonly string Id;
        public readonly string Name;
        /// <summary>Degrees per count at sensitivity 1.0.</summary>
        public readonly double Yaw;
        /// <summary>Horizontal FOV in degrees...</summary>
        public readonly double HFovDeg;
        /// <summary>...measured at this aspect ratio (CS2: 4:3, Valorant: 16:9).</summary>
        public readonly double FovBasisAspect;
        public readonly int SensDecimals;

        public GameProfile(string id, string name, double yaw, double hFovDeg, double fovBasisAspect, int sensDecimals)
        {
            Id = id;
            Name = name;
            Yaw = yaw;
            HFovDeg = hFovDeg;
            FovBasisAspect = fovBasisAspect;
            SensDecimals = sensDecimals;
        }

        // CS2: m_yaw 0.022, fov 90 defined at 4:3 (Hor+), so vertical FOV is constant at ~73.74 deg.
        public static readonly GameProfile CS2 = new GameProfile("cs2", "Counter-Strike 2", 0.022, 90.0, 4.0 / 3.0, 3);

        // Valorant: 0.07 deg/count, fixed 103 deg horizontal at 16:9, so vertical FOV is ~70.53 deg.
        public static readonly GameProfile Valorant = new GameProfile("valorant", "Valorant", 0.07, 103.0, 16.0 / 9.0, 3);

        public static readonly GameProfile[] All = { CS2, Valorant };

        public static GameProfile ById(string id)
        {
            foreach (var p in All)
                if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) return p;
            return CS2;
        }

        /// <summary>Vertical FOV the trainer camera should use for this game.</summary>
        public double VerticalFov()
        {
            return SensMath.VerticalFovFromHorizontal(HFovDeg, FovBasisAspect);
        }

        public double RoundSens(double sens)
        {
            return Math.Round(sens, SensDecimals, MidpointRounding.AwayFromZero);
        }

        public double SensFromCm360(double cm360, double dpi)
        {
            return SensMath.SensFromCm360(cm360, Yaw, dpi);
        }

        public double Cm360(double sens, double dpi)
        {
            return SensMath.Cm360(sens, Yaw, dpi);
        }

        public string FormatSens(double sens)
        {
            return RoundSens(sens).ToString("0.###", CultureInfo.InvariantCulture);
        }

        /// <summary>What to type or set in the game.</summary>
        public string ApplyInstructions(double sens)
        {
            string s = FormatSens(sens);
            if (this == CS2) return "Console: sensitivity " + s;
            return "Settings > General > Mouse > Sensitivity: Aim = " + s;
        }
    }
}
