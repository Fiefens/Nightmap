using System;
using System.Globalization;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Nightmap
{
    //7timer and openmeteo upkeep

    public class AstroForecast
    {
        public int CloudCover { get; set; }
        public int Seeing { get; set; }
        public int Transparency { get; set; }
        public double TempC { get; set; }
        public double HumidityPct { get; set; }
        public double WindSpeedMs { get; set; }
        public string WindDirection { get; set; }
        public string PrecipType { get; set; }
        public int LiftedIndex { get; set; }
    }

    public class AstroSeries
    {
        public DateTime InitUtc { get; set; }
        public SevenTimerPoint[] Points { get; set; }
    }

    public class SupplementalWeather
    {
        public double DewPointC { get; set; }
        public double VisibilityKm { get; set; }
    }

    public class HourlyWeatherSeries
    {
        public DateTime[] TimesUtc { get; set; }
        public double[] DewPointC { get; set; }
        public double[] VisibilityKm { get; set; }
    }

    internal class SevenTimerResponse
    {
        [JsonPropertyName("init")] public string Init { get; set; }
        [JsonPropertyName("dataseries")] public SevenTimerPoint[] DataSeries { get; set; }
    }

    public class SevenTimerPoint
    {
        [JsonPropertyName("timepoint")] public int TimePoint { get; set; } // hours after init
        [JsonPropertyName("cloudcover")] public int CloudCover { get; set; }
        [JsonPropertyName("seeing")] public int Seeing { get; set; }
        [JsonPropertyName("transparency")] public int Transparency { get; set; }
        [JsonPropertyName("temp2m")] public double Temp2m { get; set; }
        [JsonPropertyName("rh2m")] public double Rh2m { get; set; }
        [JsonPropertyName("wind10m")] public SevenTimerWind Wind10m { get; set; }
        [JsonPropertyName("prec_type")] public string PrecType { get; set; }
        [JsonPropertyName("lifted_index")] public int LiftedIndex { get; set; }
    }

    public class SevenTimerWind
    {
        [JsonPropertyName("speed")] public double Speed { get; set; }
        [JsonPropertyName("direction")] public string Direction { get; set; }
    }

    internal class OpenMeteoResponse
    {
        [JsonPropertyName("hourly")] public OpenMeteoHourly Hourly { get; set; }
    }

    internal class OpenMeteoHourly
    {
        [JsonPropertyName("time")] public string[] Time { get; set; }
        [JsonPropertyName("dew_point_2m")] public double[] DewPoint2m { get; set; }
        [JsonPropertyName("visibility")] public double[] Visibility { get; set; }
    }

    internal class ElevationResponse
    {
        [JsonPropertyName("elevation")] public double[] Elevation { get; set; }
    }

    // 7Timer does a lot of weather work for us
    // this makes sure we don't try to go and look for stars in a thunderstorm

    public class SevenTimerClient
    {
        private static readonly HttpClient SharedHttp = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(15)
        };

        private readonly HttpClient _http;

        public SevenTimerClient() : this(SharedHttp) { }

        public SevenTimerClient(HttpClient http)
        {
            _http = http ?? throw new ArgumentNullException(nameof(http));
        }

        public async Task<AstroForecast> GetForecastAsync(double lat, double lon, CancellationToken ct = default)
        {
            var series = await GetSeriesAsync(lat, lon, ct);
            var now = DateTime.UtcNow;
            var point = series.Points
                .OrderBy(p => Math.Abs((series.InitUtc.AddHours(p.TimePoint) - now).TotalMinutes))
                .First();
            return ToForecast(point);
        }

        public async Task<AstroSeries> GetSeriesAsync(double lat, double lon, CancellationToken ct = default)
        {
            string latStr = lat.ToString("0.####", CultureInfo.InvariantCulture);
            string lonStr = lon.ToString("0.####", CultureInfo.InvariantCulture);
            string url = $"https://www.7timer.info/bin/api.pl?lon={lonStr}&lat={latStr}&product=astro&output=json";

            var response = await _http.GetFromJsonAsync<SevenTimerResponse>(url, ct);

            if (response?.DataSeries == null || !response.DataSeries.Any())
                throw new InvalidOperationException("7Timer returned no forecast data.");

            return new AstroSeries
            {
                InitUtc = ParseInit(response.Init),
                Points = response.DataSeries
            };
        }

        public static AstroForecast ToForecast(SevenTimerPoint point) => new AstroForecast
        {
            CloudCover = point.CloudCover,          // 1-9 bucket (1 = clear, 9 = overcast)
            Seeing = point.Seeing,                  // 1-8 bucket
            Transparency = point.Transparency,      // 1-8 bucket
            TempC = point.Temp2m,                   // real degrees C
            HumidityPct = RhCodeToPct(point.Rh2m),  // actual percent
            WindSpeedMs = WindCodeToMs(point.Wind10m?.Speed ?? 0),
            WindDirection = point.Wind10m?.Direction,
            PrecipType = point.PrecType,
            LiftedIndex = point.LiftedIndex
        };

        public static double RhCodeToPct(double rawCode)
        {
            int code = (int)Math.Round(rawCode);
            if (code >= 16) return 100;
            if (code == 15) return 97;
            return Math.Clamp(code * 5 + 22.5, 0, 100);
        }

        public static double WindCodeToMs(double rawCode) => (int)Math.Round(rawCode) switch
        {
            1 => 0.15,
            2 => 1.9,
            3 => 5.7,
            4 => 9.4,
            5 => 14.0,
            6 => 20.9,
            7 => 28.6,
            8 => 35.0,
            _ => 0
        };

        private static DateTime ParseInit(string init)
        {
            if (DateTime.TryParseExact(init, "yyyyMMddHH", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var dt))
            {
                return dt;
            }

            //guessing the time would shift the whole forecast, so just blow up
            throw new FormatException($"Unexpected 7Timer init value: '{init}'");
        }
    }

    public class OpenMeteoClient
    {
        private readonly HttpClient _http = new HttpClient();

        //just the first hour, for startup
        public async Task<SupplementalWeather> GetSupplementalAsync(double lat, double lon)
        {
            string url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}" +
                          "&hourly=dew_point_2m,visibility&forecast_days=1";
            var response = await _http.GetFromJsonAsync<OpenMeteoResponse>(url);

            return new SupplementalWeather
            {
                DewPointC = response.Hourly.DewPoint2m[0],
                VisibilityKm = response.Hourly.Visibility[0] / 1000.0
            };
        }

        //how high up are you
        public async Task<double> GetElevationAsync(double lat, double lon)
        {
            string url = $"https://api.open-meteo.com/v1/elevation?latitude={lat}&longitude={lon}";
            var response = await _http.GetFromJsonAsync<ElevationResponse>(url);
            return response.Elevation[0]; // meters
        }

        //dew point and visibility for every hour
        public async Task<HourlyWeatherSeries> GetHourlyRangeAsync(
            double lat, double lon, DateTime startUtc, DateTime endUtc)
        {
            string startDate = startUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            string endDate = endUtc.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

            string url = $"https://api.open-meteo.com/v1/forecast?latitude={lat}&longitude={lon}" +
                          "&hourly=dew_point_2m,visibility&timezone=UTC" +
                          $"&start_date={startDate}&end_date={endDate}";

            var response = await _http.GetFromJsonAsync<OpenMeteoResponse>(url);
            var hourly = response.Hourly;

            var times = new DateTime[hourly.Time.Length];
            for (int i = 0; i < hourly.Time.Length; i++)
            {
                times[i] = DateTime.SpecifyKind(
                    DateTime.Parse(hourly.Time[i], CultureInfo.InvariantCulture),
                    DateTimeKind.Utc);
            }

            var visibilityKm = new double[hourly.Visibility.Length];
            for (int i = 0; i < hourly.Visibility.Length; i++)
                visibilityKm[i] = hourly.Visibility[i] / 1000.0;

            return new HourlyWeatherSeries
            {
                TimesUtc = times,
                DewPointC = hourly.DewPoint2m,
                VisibilityKm = visibilityKm
            };
        }
    }
}
