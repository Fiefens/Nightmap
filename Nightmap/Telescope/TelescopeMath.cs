using System;

namespace Nightmap
{
    // various telescope formulas to make sure you dont try to use your amateur
    // plastic telescope to see something only a NASA Supertelescope can see

    public enum VisibilityTier { Invisible, Marginal, Moderate, Easy }

    public struct VisibilityResult
    {
        public VisibilityTier Tier;
        public double MarginMag;    // above 0 = you can see it
        public double Quality01;    // 0 = nope, 1 = easy
    }

    public static class TelescopeMath
    {
        //tuning knobs (all in one place)

        //how much dimmer than the sky a smudge can be before you lose it
        //recommending stuff you can't see? lower ReferenceLimitDeltaSb. too picky? raise it
        public const double ReferenceApertureMm = 120.0;
        public const double ReferenceLimitDeltaSb = 1.3;

        //clusters and doubles need some headroom over your faintest visible star
        public const double ClusterOffsetMag = 4.0;
        public const double DoubleStarOffsetMag = 1.5;

        //barely visible isn't worth the trip
        public const double MinRecommendMarginMag = 0.1;

        //past this it doesn't get any better
        private const double FullQualityMarginMag = 2.0;

        //basic optics

        public static double ApertureGainMag(double apertureMm)
        {
            const double eyePupilMm = 7.0;
            if (apertureMm <= 0) return 0;
            return 5 * Math.Log10(apertureMm / eyePupilMm);
        }

        public static double NakedEyeLimitFromSqm(double sqm)
        {
            double x = 4.316 - sqm / 5.0;
            return 7.93 - 5 * Math.Log10(Math.Pow(10, x) + 1);
        }

        public static double EffectiveLimitingMagnitude(double apertureMm, double skySqm) =>
            NakedEyeLimitFromSqm(skySqm) + ApertureGainMag(apertureMm);

        //for round things
        public static double SurfaceBrightnessFromSize(double integratedMag, double sizeArcmin) =>
            MeanSurfaceBrightness(integratedMag, sizeArcmin, sizeArcmin);

        //spreads the brightness over the whole ellipse
        public static double MeanSurfaceBrightness(double integratedMag, double majorArcmin, double minorArcmin)
        {
            double a = Math.Max(majorArcmin, 0.05) * 60.0 / 2.0;   // semi-axes in arcsec
            double b = Math.Max(minorArcmin, 0.05) * 60.0 / 2.0;
            double areaArcsec2 = Math.PI * a * b;
            return integratedMag + 2.5 * Math.Log10(Math.Max(areaArcsec2, 1e-6));
        }

        //visibility model

        //mirrors and obstructions eat some of your light
        public static double EffectiveApertureMm(TelescopeProfile t)
        {
            if (t == null || t.ApertureMm <= 0) return 0;
            double lightKept = t.Design switch
            {
                OpticalDesign.Refractor => 1.00,
                OpticalDesign.ReflectorNewtonian => 0.90,
                OpticalDesign.SchmidtCassegrain => 0.88,
                OpticalDesign.MaksutovCassegrain => 0.82,
                _ => 0.92
            };
            return t.ApertureMm * lightKept;
        }

        //bigger scope, fainter smudges
        public static double ExtendedDetectionLimit(double effectiveApertureMm)
        {
            if (effectiveApertureMm <= 0) return -99;
            return ReferenceLimitDeltaSb + 2.5 * Math.Log10(effectiveApertureMm / ReferenceApertureMm);
        }

        //more air to look through near the horizon
        public static double AltitudePenalty(double altDeg) =>
            1.2 * Math.Clamp((50.0 - altDeg) / 35.0, 0.0, 1.0);

        //giant faint things just kind of blend into the sky
        private static double SizePenalty(ObjectKind kind, double majorArcmin)
        {
            bool diffuse = kind == ObjectKind.Galaxy
                || kind == ObjectKind.EmissionNebula
                || kind == ObjectKind.ReflectionNebula
                || kind == ObjectKind.SupernovaRemnant;
            if (!diffuse || majorArcmin <= 60) return 0;

            return Math.Clamp(0.4 * Math.Log(majorArcmin / 60.0, 2.0), 0.0, 0.9);
        }

        //small and bright in the middle = easier
        private static double KindBonus(ObjectKind kind) => kind switch
        {
            ObjectKind.GlobularCluster => -0.6,
            ObjectKind.PlanetaryNebula => -0.8,
            _ => 0.0
        };

        public static VisibilityResult EvaluateVisibility(
            CatalogTarget t, TelescopeProfile scope, double skySqm, double altDeg)
        {
            //no magnitude means nobody wrote it down, NOT that it's super bright
            if (double.IsNaN(t.Magnitude) || t.Magnitude <= 0.0)
                return new VisibilityResult { Tier = VisibilityTier.Invisible, MarginMag = -99, Quality01 = 0 };

            double aperture = EffectiveApertureMm(scope);
            bool usesSurfaceBrightness = t.SurfaceBrightness.HasValue
                && t.Kind != ObjectKind.OpenCluster
                && t.Kind != ObjectKind.DoubleStar
                && t.Kind != ObjectKind.Other;
            double margin = usesSurfaceBrightness
                ? SmudgeMargin(t, aperture, skySqm, altDeg)
                : StarMargin(t, aperture, skySqm, altDeg);

            var result = new VisibilityResult { Tier = TierFor(margin), MarginMag = margin };
            if (result.Tier != VisibilityTier.Invisible)
                result.Quality01 = Math.Clamp(0.15 + 0.85 * margin / FullQualityMarginMag, 0.0, 1.0);
            return result;
        }

        private static VisibilityTier TierFor(double margin)
        {
            if (margin < MinRecommendMarginMag) return VisibilityTier.Invisible;
            if (margin < 0.7) return VisibilityTier.Marginal;
            if (margin < 1.5) return VisibilityTier.Moderate;
            return VisibilityTier.Easy;
        }

        //galaxies, nebulae, globulars
        private static double SmudgeMargin(CatalogTarget t, double aperture, double skySqm, double altDeg)
        {
            double major = t.SizeArcmin ?? 10.0;
            double brightness = t.SurfaceBrightness.Value
                + t.SbAdjust
                + KindBonus(t.Kind)
                + SizePenalty(t.Kind, major)
                + AltitudePenalty(altDeg);

            double dimmerThanSky = brightness - skySqm;
            double margin = ExtendedDetectionLimit(aperture) - dimmerThanSky;
            if (major >= 1.5) return margin;

            //tiny ones basically look like stars, so they have to pass that test too
            double faintest = EffectiveLimitingMagnitude(aperture, skySqm) - AltitudePenalty(altDeg);
            return Math.Min(margin, faintest - 0.5 - t.Magnitude);
        }

        //open clusters and double stars
        private static double StarMargin(CatalogTarget t, double aperture, double skySqm, double altDeg)
        {
            double headroom = t.Kind == ObjectKind.DoubleStar ? DoubleStarOffsetMag : ClusterOffsetMag;
            double faintest = EffectiveLimitingMagnitude(aperture, skySqm) - AltitudePenalty(altDeg);
            return faintest - headroom - t.Magnitude;
        }
    }
}
