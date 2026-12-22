using System;
using Microsoft.Xna.Framework;

namespace Nightmap
{
    //same math as CoordinateMath but it only does the slow part once per frame
    //directions are (east, north, up)
    public readonly struct SkyFrame
    {
        private readonly double _lstRad;
        private readonly double _sinLat, _cosLat;

        private SkyFrame(double lstRad, double latRad)
        {
            _lstRad = lstRad;
            _sinLat = Math.Sin(latRad);
            _cosLat = Math.Cos(latRad);
        }

        public static SkyFrame Create(DateTime utc, double latDeg, double lonDeg)
        {
            double d = AstroMath.JulianDate(utc) - 2451545.0;
            double gmst = 280.46061837 + 360.98564736629 * d;
            double lst = (gmst + lonDeg) % 360.0;
            if (lst < 0) lst += 360.0;
            return new SkyFrame(lst * Math.PI / 180.0, latDeg * Math.PI / 180.0);
        }

        public Vector3 Dir(double raDeg, double decDeg)
        {
            double ha = _lstRad - raDeg * Math.PI / 180.0;
            double dec = decDeg * Math.PI / 180.0;
            double cosDec = Math.Cos(dec);
            double sinDec = Math.Sin(dec);
            double cosHa = Math.Cos(ha);
            double sinHa = Math.Sin(ha);

            double east = -cosDec * sinHa;
            double north = sinDec * _cosLat - cosDec * cosHa * _sinLat;
            double up = sinDec * _sinLat + cosDec * cosHa * _cosLat;
            return new Vector3((float)east, (float)north, (float)up);
        }

        public static float AltitudeDeg(Vector3 dir)
        {
            double alt = Math.Asin(MathHelper.Clamp(dir.Z, -1f, 1f));
            return (float)(alt * 180.0 / Math.PI);
        }

        // azimuth in degrees, 0 = north, 90 = east
        public static float AzimuthDeg(Vector3 dir)
        {
            double az = Math.Atan2(dir.X, dir.Y) * 180.0 / Math.PI;
            if (az < 0) az += 360.0;
            return (float)az;
        }

        public static Vector3 FromAltAz(double altDeg, double azDeg)
        {
            double alt = altDeg * Math.PI / 180.0;
            double az = azDeg * Math.PI / 180.0;

            double east = Math.Cos(alt) * Math.Sin(az);
            double north = Math.Cos(alt) * Math.Cos(az);
            double up = Math.Sin(alt);
            return new Vector3((float)east, (float)north, (float)up);
        }
    }

    public static class AstroMath
    {
        public static double JulianDate(DateTime utc) =>
            (utc - new DateTime(2000, 1, 1, 12, 0, 0, DateTimeKind.Utc)).TotalDays + 2451545.0;

        public static Vector3 EquatorialVector(double raDeg, double decDeg)
        {
            double ra = raDeg * Math.PI / 180.0;
            double dec = decDeg * Math.PI / 180.0;

            double x = Math.Cos(dec) * Math.Cos(ra);
            double y = Math.Cos(dec) * Math.Sin(ra);
            double z = Math.Sin(dec);
            return new Vector3((float)x, (float)y, (float)z);
        }

        public static (double Ra, double Dec) ToRaDec(Vector3 v)
        {
            v.Normalize();
            double ra = Math.Atan2(v.Y, v.X) * 180.0 / Math.PI;
            if (ra < 0) ra += 360.0;
            double dec = Math.Asin(MathHelper.Clamp(v.Z, -1f, 1f)) * 180.0 / Math.PI;
            return (ra, dec);
        }

        public static double SeparationDeg(double ra1, double dec1, double ra2, double dec2)
        {
            var a = EquatorialVector(ra1, dec1);
            var b = EquatorialVector(ra2, dec2);
            float cosAngle = MathHelper.Clamp(Vector3.Dot(a, b), -1f, 1f);
            return Math.Acos(cosAngle) * 180.0 / Math.PI;
        }

        //part way between two spots, the short way around
        public static (double Ra, double Dec) Between(double ra1, double dec1, double ra2, double dec2, double t)
        {
            var a = EquatorialVector(ra1, dec1);
            var b = EquatorialVector(ra2, dec2);
            var v = Vector3.Lerp(a, b, (float)t);
            if (v.LengthSquared() < 1e-8f) return (ra2, dec2); // antipodal: just jump
            return ToRaDec(v);
        }

        //rough guess at the moon, only good enough for the little calendar dots
        public static double MoonIllumination(DateTime utc)
        {
            const double synodic = 29.530588853;
            double phase = ((JulianDate(utc) - 2451550.1) / synodic) % 1.0;
            if (phase < 0) phase += 1.0;
            return (1.0 - Math.Cos(2.0 * Math.PI * phase)) / 2.0;
        }
    }

    public static class CoordinateMath
    {
        // ported directly from SkyShobe's SkyView.RaDecToAltAz.
        public static (double Alt, double Az) RaDecToAltAz(
            double raDeg, double decDeg, double latDeg, double lonDeg, DateTime utcTime)
        {
            double latRad = DegToRad(latDeg);
            double decRad = DegToRad(decDeg);

            //julian date, yes the integer division is on purpose
            int year = utcTime.Year;
            int month = utcTime.Month;
            int wholeDays = 367 * year
                - 7 * (year + (month + 9) / 12) / 4
                + 275 * month / 9
                + utcTime.Day;
            double hours = utcTime.Hour + utcTime.Minute / 60.0 + utcTime.Second / 3600.0;
            int calendarSign = Math.Sign(100 * year + month - 190002.5);
            double jd = wholeDays + 1721013.5 + hours / 24.0 - 0.5 * calendarSign + 0.5;

            double d = jd - 2451545.0;
            double gmst = 280.46061837 + 360.98564736629 * d;
            double lst = (gmst + lonDeg) % 360;
            if (lst < 0) lst += 360;

            double haRad = ((lst - raDeg) % 360) * Math.PI / 180.0;
            if (haRad < -Math.PI) haRad += 2 * Math.PI;
            if (haRad > Math.PI) haRad -= 2 * Math.PI;

            double sinDec = Math.Sin(decRad);
            double cosDec = Math.Cos(decRad);
            double sinLat = Math.Sin(latRad);
            double cosLat = Math.Cos(latRad);

            double sinAlt = sinDec * sinLat + cosDec * cosLat * Math.Cos(haRad);
            double alt = Math.Asin(sinAlt);

            double cosAz = (sinDec - Math.Sin(alt) * sinLat) / (Math.Cos(alt) * cosLat);
            double az = Math.Acos(Math.Clamp(cosAz, -1.0, 1.0));

            if (Math.Sin(haRad) > 0)
                az = 2 * Math.PI - az;

            return (RadToDeg(alt), RadToDeg(az));
        }

        //full disclosure, most of the functions in this class other functions are A.I. designed
        //i had Claude port most of the NASA math into C# form
        
        //refraction formula
        public static double ApplyRefraction(double apparentAltDeg)
        {
            double angleDeg = apparentAltDeg + 7.31 / (apparentAltDeg + 4.4);
            double correctionArcmin = 1.0 / Math.Tan(DegToRad(angleDeg));
            return apparentAltDeg + correctionArcmin / 60.0;
        }

        // moon parralax (if its worth correcting for lololol)
        public static double ApplyMoonParallax(double geocentricAltDeg, double moonDistanceAu)
        {
            const double earthRadiusKm = 6378.14;
            const double kmPerAu = 149597870.7;

            double moonDistKm = moonDistanceAu * kmPerAu;
            double parallaxDeg = RadToDeg(Math.Asin(earthRadiusKm / moonDistKm));

            return geocentricAltDeg - parallaxDeg * Math.Cos(DegToRad(geocentricAltDeg));
        }

        //classify twilight based on the position of the sun
        public static string ClassifyTwilight(double sunAltDeg) => sunAltDeg switch
        {
            >= 0 => "Day",
            >= -6 => "Civil twilight",
            >= -12 => "Nautical twilight",
            >= -18 => "Astronomical twilight",
            _ => "Night"
        };

        private static double DegToRad(double deg) => deg * Math.PI / 180.0;
        private static double RadToDeg(double rad) => rad * (180.0 / Math.PI);
    }
}
