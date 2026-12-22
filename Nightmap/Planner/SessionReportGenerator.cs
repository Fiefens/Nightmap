using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;

namespace Nightmap
{
    //spits out the whole night in 15 minute chunks
    public class SessionReportGenerator
    {
        private readonly EphemerisService _ephemeris;
        private readonly SevenTimerClient _sevenTimer;
        private readonly OpenMeteoClient _openMeteo;
        private readonly LightPollutionService _lightPollution;

        public SessionReportGenerator(
            EphemerisService ephemeris,
            SevenTimerClient sevenTimer,
            OpenMeteoClient openMeteo,
            LightPollutionService lightPollution)
        {
            _ephemeris = ephemeris;
            _sevenTimer = sevenTimer;
            _openMeteo = openMeteo;
            _lightPollution = lightPollution;
        }

        public async Task RunAsync(AppState state, DateTime startLocal, DateTime endLocal)
        {
            var tz = state.TimeZone ?? TimeZoneInfo.Utc;
            var location = state.Location;

            var grid = SessionWindow.BuildGrid(startLocal, endLocal, tz, out var startUtc, out var endUtc);

            state.Log("");
            state.Log($"Generating session report: {grid.Count} rows " +
                      $"({startLocal:HH:mm MM/dd/yyyy} to {endLocal:HH:mm MM/dd/yyyy}, " +
                      $"every {SessionWindow.GridStepMinutes} min)...");

            double? elevationM = state.ElevationM;
            if (elevationM == null)
            {
                try
                {
                    elevationM = await _openMeteo.GetElevationAsync(location.Latitude, location.Longitude);
                    state.ElevationM = elevationM;
                }
                catch (Exception ex)
                {
                    state.Log($"  Elevation lookup failed ({ex.Message}) -- continuing without it.");
                }
            }

            var skyBrightness = state.SkyBrightness ?? _lightPollution.GetSkyBrightness(
                location.Latitude, location.Longitude);
            state.SkyBrightness = skyBrightness;

            AstroSeries astroSeries = null;
            try
            {
                astroSeries = await _sevenTimer.GetSeriesAsync(location.Latitude, location.Longitude);
            }
            catch (Exception ex)
            {
                state.Log($"  Weather (7Timer!) fetch failed ({ex.Message}) -- weather rows will show '--'.");
            }

            HourlyWeatherSeries hourlySeries = null;
            try
            {
                hourlySeries = await _openMeteo.GetHourlyRangeAsync(
                    location.Latitude, location.Longitude, startUtc, endUtc);
            }
            catch (Exception ex)
            {
                state.Log($"  Weather (Open-Meteo) fetch failed ({ex.Message}) -- dew pt/visibility rows will show '--'.");
            }

            string tzOffset = TimeZoneService.FormatUtcOffset(tz, startUtc);
            state.Log($"  Timezone: {tz.Id} ({tzOffset})");
            state.Log(elevationM.HasValue
                ? $"  Site elevation: {elevationM.Value:F0} m"
                : "  Site elevation: unavailable");
            state.Log(skyBrightness.IsPlaceholder
                ? $"  Sky brightness: SQM {skyBrightness.Sqm:F2} (approx. Bortle {skyBrightness.BortleClass}) " +
                  "[PLACEHOLDER -- no LightPollutionGrid.bin found, see docs/LightPollutionData.md]"
                : $"  Sky brightness: SQM {skyBrightness.Sqm:F2} (approx. Bortle {skyBrightness.BortleClass})");
            state.Log("");

            foreach (var utc in grid)
            {
                LogRow(state, utc, location, tz, astroSeries, hourlySeries);
            }

            state.Log("");
            state.Log("Session report complete.");
        }

        private void LogRow(
            AppState state, DateTime utc, GeoLocation location, TimeZoneInfo tz,
            AstroSeries astroSeries, HourlyWeatherSeries hourlySeries)
        {
            var localTime = TimeZoneInfo.ConvertTimeFromUtc(utc, tz);
            string timeLabel = localTime.ToString("h:mm tt");

            var snapshot = _ephemeris.ComputeSunMoon(utc);

            var (sunAlt, _) = CoordinateMath.RaDecToAltAz(
                snapshot.Sun.RaDeg, snapshot.Sun.DecDeg, location.Latitude, location.Longitude, utc);
            sunAlt = CoordinateMath.ApplyRefraction(sunAlt);
            string twilight = CoordinateMath.ClassifyTwilight(sunAlt);

            var (moonAltGeocentric, _) = CoordinateMath.RaDecToAltAz(
                snapshot.Moon.RaDeg, snapshot.Moon.DecDeg, location.Latitude, location.Longitude, utc);
            double moonAlt = CoordinateMath.ApplyMoonParallax(moonAltGeocentric, snapshot.Moon.DistanceAu);

            var (illuminatedFraction, waxing) = EphemerisService.ComputeMoonPhase(snapshot.Moon, snapshot.Sun);
            string moonTrend = waxing ? "waxing" : "waning";

            state.Log($"[{timeLabel}] Twilight: {twilight} | " +
                      $"Moon: {illuminatedFraction * 100:F0}% ({moonTrend}), alt {moonAlt:F1} deg  " +
                      $"(Sun alt {sunAlt:F1} deg)");

            if (astroSeries?.Points is { Length: > 0 })
            {
                int index = (int)((utc - astroSeries.InitUtc).TotalHours / 3);
                index = Math.Clamp(index, 0, astroSeries.Points.Length - 1);
                var point = astroSeries.Points[index];
                var forecast = SevenTimerClient.ToForecast(point);
                string precip = string.IsNullOrEmpty(forecast.PrecipType) ? "none" : forecast.PrecipType;

                state.Log($"          Cloud: {forecast.CloudCover}/9  Seeing: {forecast.Seeing}/8  " +
                          $"Transparency: {forecast.Transparency}/8  Instability: {forecast.LiftedIndex}");
                state.Log($"          Temp: {forecast.TempC:F0}C  Humidity: {forecast.HumidityPct:F0}%  " +
                          $"Wind: {forecast.WindSpeedMs:F0} m/s {forecast.WindDirection}  Precip: {precip}");
            }
            else
            {
                state.Log("          Cloud: --  Seeing: --  Transparency: --  Instability: --");
                state.Log("          Temp: --  Humidity: --  Wind: --  Precip: --");
            }

            if (hourlySeries != null)
            {
                double dewPoint = Interpolate(hourlySeries.TimesUtc, hourlySeries.DewPointC, utc);
                double visibilityKm = Interpolate(hourlySeries.TimesUtc, hourlySeries.VisibilityKm, utc);

                state.Log($"          Dew pt: {dewPoint:F0}C  Visibility: {visibilityKm:F0} km  " +
                          $"Sky: SQM {state.SkyBrightness.Sqm:F1} (Bortle {state.SkyBrightness.BortleClass})");
            }
            else
            {
                state.Log($"          Dew pt: --  Visibility: --  " +
                          $"Sky: SQM {state.SkyBrightness.Sqm:F1} (Bortle {state.SkyBrightness.BortleClass})");
            }
        }

        private static double Interpolate(DateTime[] times, double[] values, DateTime target)
        {
            if (times.Length == 0) return double.NaN;
            if (target <= times[0]) return values[0];
            if (target >= times[^1]) return values[^1];

            for (int i = 0; i < times.Length - 1; i++)
            {
                if (target >= times[i] && target <= times[i + 1])
                {
                    double span = (times[i + 1] - times[i]).TotalSeconds;
                    double frac = span <= 0 ? 0 : (target - times[i]).TotalSeconds / span;
                    return values[i] + (values[i + 1] - values[i]) * frac;
                }
            }

            return values[^1];
        }
    }

    public static class SessionWindow
    {
        public const int GridStepMinutes = 15;
        public const int MaxWindowHours = 48;

        private const string TimeFormat = "HH:mm MM/dd/yyyy";

        //-9-

        public static bool TryParseRange(
            string arg, out DateTime startLocal, out DateTime endLocal, out string error)
        {
            startLocal = default;
            endLocal = default;
            error = null;

            var parts = arg.Split(" to ", StringSplitOptions.None);
            if (parts.Length != 2)
            {
                error = "Couldn't parse command -- expected: generate HH:MM MM/DD/YYYY to HH:MM MM/DD/YYYY";
                return false;
            }

            string startText = parts[0].Trim();
            string endText = parts[1].Trim();

            if (!DateTime.TryParseExact(startText, TimeFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out startLocal))
            {
                error = $"Couldn't parse start time '{startText}' -- expected HH:MM MM/DD/YYYY";
                return false;
            }

            if (!DateTime.TryParseExact(endText, TimeFormat, CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out endLocal))
            {
                error = $"Couldn't parse end time '{endText}' -- expected HH:MM MM/DD/YYYY";
                return false;
            }

            if (endLocal <= startLocal)
            {
                error = "End time must be after start time.";
                return false;
            }

            if ((endLocal - startLocal).TotalHours > MaxWindowHours)
            {
                error = $"Session window too long -- keep it under {MaxWindowHours} hours " +
                         "(check for a typo'd date/year).";
                return false;
            }

            return true;
        }

        public static List<DateTime> BuildGrid(
            DateTime startLocal, DateTime endLocal, TimeZoneInfo tz,
            out DateTime startUtc, out DateTime endUtc)
        {
            var startUnspecified = DateTime.SpecifyKind(startLocal, DateTimeKind.Unspecified);
            var endUnspecified = DateTime.SpecifyKind(endLocal, DateTimeKind.Unspecified);

            startUtc = TimeZoneInfo.ConvertTimeToUtc(startUnspecified, tz);
            endUtc = TimeZoneInfo.ConvertTimeToUtc(endUnspecified, tz);

            var grid = new List<DateTime>();
            for (var t = startUtc; t <= endUtc; t = t.AddMinutes(GridStepMinutes))
                grid.Add(t);

            return grid;
        }
    }
}
