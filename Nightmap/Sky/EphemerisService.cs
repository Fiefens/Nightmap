using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace Nightmap
{
    //Ephemeris Service is a fancy way of saying
    //"where dis thing at at dis time"
    //(How a computer is supposed to know where Jupiter is right now)
    //answered mostly by ancient SPICE NASA libraries that are almost twice as old as I am, because gravity and 
    //physics and all that stuff is MATH that people have already figured out before me. Which is insane.

    public class BodyState
    {
        public string Name;
        public double[] Vector; 
        public double DistanceAu;
        public double RaDeg; 
        public double DecDeg; 
    }

    public class SunMoonSnapshot
    {
        public BodyState Sun;
        public BodyState Moon;
    }

    public class EphemerisService
    {
        private const double KmPerAu = 149597870.7;

        private static readonly string[] PlanetTargets =
        {
            "MERCURY BARYCENTER", "VENUS BARYCENTER", "MARS BARYCENTER",
            "JUPITER BARYCENTER", "SATURN BARYCENTER", "URANUS BARYCENTER", "NEPTUNE BARYCENTER"
        };

        private static readonly string[] PlanetNames =
        {
            "Mercury", "Venus", "Mars", "Jupiter", "Saturn", "Uranus", "Neptune"
        };

        private bool _kernelsLoaded;


        //make sure we actually loaded everything

        public void EnsureKernelsLoaded()
        {
            if (_kernelsLoaded) return;

            string baseDir = AppContext.BaseDirectory;
            LoadKernel(Path.Combine(baseDir, "naif0012.tls"));
            LoadKernel(Path.Combine(baseDir, "de430.bsp"));

            _kernelsLoaded = true;
        }
        private static void LoadKernel(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException(
                    $"CSPICE kernel not found at expected path: {path}", path);
            }

            CSpice.furnsh_c(path);
        }



        public double EtFromUtc(DateTime utc)
        {
            string utcString = utc.ToString("yyyy MMM dd HH:mm:ss");
            CSpice.str2et_c(utcString, out double et);
            return et;
        }

        //compute the state of ONE celestial body

        private BodyState ComputeBodyState(string target, double et)
        {
            var state = new double[6];
            CSpice.spkezr_c(target, et, "J2000", "LT+S", "EARTH", state, out _);
            CSpice.reclat_c(state, out double radius, out double lonRad, out double latRad);

            return new BodyState
            {
                Name = target,
                Vector = new[] { state[0], state[1], state[2] },
                DistanceAu = radius / KmPerAu,
                RaDeg = RadToDeg(lonRad),
                DecDeg = RadToDeg(latRad)
            };
        }

        //compute the state of ALL solar system bodies (oh and the moon that's there too)

        //-2-

        public List<SkyObject> ComputePositions(DateTime utc, GeoLocation observer)
        {
            EnsureKernelsLoaded();

            var results = new List<SkyObject>();
            double et = EtFromUtc(utc);

            for (int i = 0; i < PlanetTargets.Length; i++)
            {
                var body = ComputeBodyState(PlanetTargets[i], et);
                results.Add(new Planet(PlanetNames[i], body.RaDeg, body.DecDeg, body.DistanceAu));
            }

            var sun = ComputeBodyState("SUN", et);
            results.Add(new Sun { Name = "Sun", RA = sun.RaDeg, Dec = sun.DecDeg });

            var moon = ComputeBodyState("MOON", et);
            var (illuminatedFraction, _) = ComputeMoonPhase(moon, sun);
            results.Add(new Moon
            {
                Name = "Moon",
                RA = moon.RaDeg,
                Dec = moon.DecDeg,
                Phase = illuminatedFraction
            });

            return results;
        }

        //compute specific body position

        public BodyState ComputeNamedBody(string commonName, DateTime utc)
        {
            EnsureKernelsLoaded();
            double et = EtFromUtc(utc);

            string target = (commonName ?? "").Trim().ToUpperInvariant() switch
            {
                "SUN" => "SUN",
                "MOON" => "MOON",
                "MERCURY" => "MERCURY BARYCENTER",
                "VENUS" => "VENUS BARYCENTER",
                "MARS" => "MARS BARYCENTER",
                "JUPITER" => "JUPITER BARYCENTER",
                "SATURN" => "SATURN BARYCENTER",
                "URANUS" => "URANUS BARYCENTER",
                "NEPTUNE" => "NEPTUNE BARYCENTER",
                _ => null
            };

            return target == null ? null : ComputeBodyState(target, et);
        }

        //get sun and moon (used by many functions that need it to make sure the moon or sun
        //isn't too close to the cluster i'm trying to see)

        public SunMoonSnapshot ComputeSunMoon(DateTime utc)
        {
            EnsureKernelsLoaded();
            double et = EtFromUtc(utc);

            return new SunMoonSnapshot
            {
                Sun = ComputeBodyState("SUN", et),
                Moon = ComputeBodyState("MOON", et)
            };
        }

        //relevant; i want to see the FULL moon or I want to see craters or whatever

        public static (double IlluminatedFraction, bool Waxing) ComputeMoonPhase(
            BodyState moon, BodyState sun)
        {
            double dot = Dot(moon.Vector, sun.Vector);
            double cosElongation = dot / (Magnitude(moon.Vector) * Magnitude(sun.Vector));
            cosElongation = Math.Clamp(cosElongation, -1.0, 1.0);
            double elongationRad = Math.Acos(cosElongation);

            double illuminatedFraction = (1 - Math.Cos(elongationRad)) / 2.0;

            double diff = ((moon.RaDeg - sun.RaDeg) % 360 + 360) % 360;
            bool waxing = diff < 180;

            return (illuminatedFraction, waxing);
        }

        private static double Dot(double[] a, double[] b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];
        private static double Magnitude(double[] v) => Math.Sqrt(Dot(v, v));

        private static double RadToDeg(double rad) => rad * (180.0 / Math.PI);
    }

    public static class CSpice
    {
        private const string NativeLib = "cspice";

        [DllImport(NativeLib)]
        public static extern void furnsh_c(string file);

        [DllImport(NativeLib)]
        public static extern void str2et_c(string time, out double et);

        [DllImport(NativeLib)]
        public static extern void spkezr_c(
            string target,
            double et,
            string refFrame,
            string abcorr,
            string observer,
            double[] state,
            out double lightTime
        );

        [DllImport(NativeLib)]
        public static extern void reclat_c(double[] rectan, out double radius, out double lon, out double lat);

        [DllImport(NativeLib)]
        public static extern void erract_c(string op, int lenout, string action);

        [DllImport(NativeLib)]
        [return: MarshalAs(UnmanagedType.I1)]
        public static extern bool failed_c();

        [DllImport(NativeLib)]
        public static extern void getmsg_c(string option, int lenout, StringBuilder msg);

        [DllImport(NativeLib)]
        public static extern void reset_c();
    }
}
