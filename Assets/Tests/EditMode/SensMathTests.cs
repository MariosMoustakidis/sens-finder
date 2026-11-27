using NUnit.Framework;
using SensFinder.Core;

namespace SensFinder.Tests
{
    public class SensMathTests
    {
        [Test]
        public void Cs2Sens1At800DpiIs51_95Cm()
        {
            Assert.AreEqual(51.95, GameProfile.CS2.Cm360(1.0, 800), 0.01);
        }

        [Test]
        public void ValorantMatchingValueIsAbout52Cm()
        {
            Assert.AreEqual(52.0, GameProfile.Valorant.Cm360(0.314, 800), 0.05);
        }

        [Test]
        public void Cs2ToValorantRatioIs3_1818()
        {
            double val = SensMath.ConvertSens(1.0, GameProfile.CS2, GameProfile.Valorant);
            Assert.AreEqual(1.0 / 3.181818, val, 1e-5);
        }

        [Test]
        public void Cm360RoundTrips()
        {
            foreach (var p in GameProfile.All)
            {
                double cm = p.Cm360(0.87, 1600);
                Assert.AreEqual(0.87, p.SensFromCm360(cm, 1600), 1e-9);
            }
        }

        [Test]
        public void DegPerCountMatchesGame()
        {
            double cm = GameProfile.CS2.Cm360(2.0, 400);
            Assert.AreEqual(2.0 * 0.022, SensMath.DegPerCountFromCm360(cm, 400), 1e-12);
        }

        [Test]
        public void Cs2VerticalFovIs73_74()
        {
            Assert.AreEqual(73.74, GameProfile.CS2.VerticalFov(), 0.01);
        }

        [Test]
        public void Valorant103At16x9Is70_53Vertical()
        {
            Assert.AreEqual(70.53, GameProfile.Valorant.VerticalFov(), 0.01);
        }

        [Test]
        public void FovConversionRoundTrips()
        {
            double v = SensMath.VerticalFovFromHorizontal(103, 16.0 / 9.0);
            Assert.AreEqual(103, SensMath.HorizontalFovFromVertical(v, 16.0 / 9.0), 1e-9);
        }

        [Test]
        public void SummaryOfKnownValues()
        {
            var s = Stats.Summarize(new double[] { 1, 2, 3, 4, 5 });
            Assert.AreEqual(3.0, s.Mean, 1e-12);
            Assert.AreEqual(1.5811, s.Sd, 1e-4);
            Assert.AreEqual(3.0 - 2.776 * 1.5811 / System.Math.Sqrt(5), s.CiLow, 1e-3);
            Assert.IsTrue(s.CiExcludes(0.5));
            Assert.IsFalse(s.CiExcludes(3.0));
        }

        [Test]
        public void AngularDistanceOnHorizon()
        {
            Assert.AreEqual(10.0, AngleMath.AngularDistance(new Vec2d(0, 0), new Vec2d(10, 0)), 1e-9);
            Assert.AreEqual(5.0, AngleMath.AngularDistance(new Vec2d(30, 0), new Vec2d(30, 5)), 1e-9);
        }
    }
}
