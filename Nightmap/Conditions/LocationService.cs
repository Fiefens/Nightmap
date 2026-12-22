using System;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;
using GeoTimeZone;

namespace Nightmap
{
    public class GeoLocation
    {
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public string City { get; set; }
        public string Region { get; set; }
    }

    //Gets your location for astronomy calculations (and only astronomy calculations, for sure)

    public class LocationService
    {
        private readonly HttpClient _http = new HttpClient();

        public async Task<GeoLocation> GetApproximateLocation()
        {
            try
            {
                var response = await _http.GetFromJsonAsync<IpApiResponse>("http://ip-api.com/json/");
                if (response == null || response.Status != "success") return null;

                return new GeoLocation
                {
                    Latitude = response.Lat,
                    Longitude = response.Lon,
                    City = response.City,
                    Region = response.RegionName
                };
            }
            catch
            {
                return null;
            }
        }

        private class IpApiResponse
        {
            [JsonPropertyName("status")] public string Status { get; set; }
            [JsonPropertyName("lat")] public double Lat { get; set; }
            [JsonPropertyName("lon")] public double Lon { get; set; }
            [JsonPropertyName("city")] public string City { get; set; }
            [JsonPropertyName("regionName")] public string RegionName { get; set; }
        }
    }

    //gets your timezone (relevant, we want you looking at stars not 6 hours from the point you
    //were supposed to be out there

    public class TimeZoneService
    {
        public TimeZoneInfo Resolve(double lat, double lon)
        {
            try
            {
                var lookup = TimeZoneLookup.GetTimeZone(lat, lon);
                string ianaId = lookup.Result;
                return TimeZoneInfo.FindSystemTimeZoneById(ianaId);
            }
            catch
            {
                // if you're somehow in the ocean looking for stars, tough luck to you
                return TimeZoneInfo.Utc;
            }
        }

        public static string FormatUtcOffset(TimeZoneInfo tz, DateTime utcNow)
        {
            var offset = tz.GetUtcOffset(utcNow);
            string sign = offset < TimeSpan.Zero ? "-" : "+";
            var abs = offset.Duration();
            return $"UTC{sign}{abs.Hours:00}:{abs.Minutes:00}";
        }
    }
}
