using System;

namespace SensFinder.Core
{
    /// <summary>
    /// Sensitivity conversions. Everything is tuned in cm/360 (game-independent) and converted
    /// to each game's sensitivity value through its yaw constant (degrees per mouse count at sens 1).
    /// </summary>
    public static class SensMath
    {
        public const double CmPerInch = 2.54;

        /// <summary>Degrees of view rotation per mouse count.</summary>
        public static double DegPerCount(double sens, double yaw)
        {
            return sens * yaw;
        }

        /// <summary>Centimetres of mouse travel for a full 360 degree turn.</summary>
        public static double Cm360(double sens, double yaw, double dpi)
        {
            return 360.0 / (sens * yaw * dpi) * CmPerInch;
        }

        public static double SensFromCm360(double cm360, double yaw, double dpi)
        {
            return 360.0 * CmPerInch / (cm360 * yaw * dpi);
        }

        public static double DegPerCountFromCm360(double cm360, double dpi)
        {
            return 360.0 * CmPerInch / (cm360 * dpi);
        }

        public static double ConvertSens(double sens, GameProfile from, GameProfile to)
        {
            return sens * from.Yaw / to.Yaw;
        }

        public static double Edpi(double sens, double dpi)
        {
            return sens * dpi;
        }

        /// <summary>Vertical FOV for a horizontal FOV measured at the given aspect ratio.</summary>
        public static double VerticalFovFromHorizontal(double hFovDeg, double aspect)
        {
            double h = hFovDeg * Math.PI / 180.0;
            return 2.0 * Math.Atan(Math.Tan(h / 2.0) / aspect) * 180.0 / Math.PI;
        }

        public static double HorizontalFovFromVertical(double vFovDeg, double aspect)
        {
            double v = vFovDeg * Math.PI / 180.0;
            return 2.0 * Math.Atan(Math.Tan(v / 2.0) * aspect) * 180.0 / Math.PI;
        }
    }
}
