using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Nightmap
{
    public class AppState
    {
        public GeoLocation Location { get; set; }
        public List<SkyObject> SkyObjects { get; set; } = new List<SkyObject>();

        public AstroForecast Weather { get; set; }
        public double? DewPointC { get; set; }
        public double? VisibilityKm { get; set; }
        public SkyBrightness SkyBrightness { get; set; }

        //cool stuff the planner is allowed to pick from
        public List<CatalogTarget> CatalogTargets { get; set; } = new List<CatalogTarget>();

        //stars bright enough to hop from
        public List<Star> AnchorStars { get; set; } = new List<Star>();

        // will be populated by user input
        public TelescopeProfile Telescope { get; set; }

        public ObservationPlan LastPlan { get; set; }

        //looked up once, you're not changing timezones mid session (hopefully)
        public TimeZoneInfo TimeZone { get; set; }

        //the ground doesn't move either, so also only once
        public double? ElevationM { get; set; }

        //background tasks write this while the GUI reads it, hence the lock
        private readonly List<string> _consoleLog = new List<string>();
        private readonly object _logLock = new object();

        public void Log(string line)
        {
            lock (_logLock) _consoleLog.Add(line);
        }

        public int LogCount
        {
            get { lock (_logLock) return _consoleLog.Count; }
        }

        public string[] LogFrom(int startIndex)
        {
            lock (_logLock)
            {
                if (startIndex < 0) startIndex = 0;
                if (startIndex >= _consoleLog.Count) return Array.Empty<string>();
                return _consoleLog.GetRange(startIndex, _consoleLog.Count - startIndex).ToArray();
            }
        }

        public string LastLogLine()
        {
            lock (_logLock)
            {
                for (int i = _consoleLog.Count - 1; i >= 0; i--)
                    if (!string.IsNullOrWhiteSpace(_consoleLog[i])) return _consoleLog[i].Trim();
                return "";
            }
        }
    }

    public enum AppPhase { Starting, Ready }

    //one "build me a plan" request, start to finish
    public sealed class PlanJob
    {
        public bool Running = true;
        public bool Cancelled;
        public string Error;
        public ObservationPlan Plan;
        public PlanRecommendation Recommendation;
        public DateTime StartLocal, EndLocal, StartUtc, EndUtc;
        public TimeZoneInfo Tz;
        public TelescopeProfile Telescope;
        public List<string> RequiredTokens = new();
        public int LogStart;
        public bool SessionLogged;     // "mark session successful" already pressed
    }

    //the middleman: screens talk to this, this talks to everything else
    public sealed class NightmapApp
    {
        public AppState State { get; } = new AppState();
        public AppPhase Phase { get; private set; } = AppPhase.Starting;
        public int StartupStep { get; private set; }
        public const int StartupSteps = 8;
        public string StartupStatus { get; private set; } = "Booting...";

        public SkyMapData SkyData { get; private set; } = new SkyMapData();
        public PlanJob Job { get; private set; }            // current one, or the last one
        public PlanJob LastCompleted { get; private set; }  // for the "Last Plan" button
        public PlanRecommendation LastRecommendation => LastCompleted?.Recommendation;

        public bool ReportRunning { get; private set; }
        public int ReportLogStart { get; private set; }
        public bool ReportHasRun { get; private set; }

        public TelescopeProfileStore Scopes { get; } = new TelescopeProfileStore();
        public EphemerisService Ephemeris { get; } = new EphemerisService();

        private readonly LocationService _locationService = new LocationService();
        private readonly TimeZoneService _timeZoneService = new TimeZoneService();
        private readonly SevenTimerClient _sevenTimer = new SevenTimerClient();
        private readonly OpenMeteoClient _openMeteo = new OpenMeteoClient();
        private readonly LightPollutionService _lightPollution = new LightPollutionService();
        private readonly CatalogLoader _catalogLoader = new CatalogLoader();
        private readonly SessionLogStore _sessionLog = new SessionLogStore();
        private SessionReportGenerator _reportGenerator;
        private NightPlanner _nightPlanner;

        public bool Ready => Phase == AppPhase.Ready;

        public NightmapApp()
        {
            _reportGenerator = new SessionReportGenerator(Ephemeris, _sevenTimer, _openMeteo, _lightPollution);
            _nightPlanner = new NightPlanner(Ephemeris, _sessionLog, _sevenTimer, _openMeteo);
        }

        public DateTime LocalNow =>
            TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, State.TimeZone ?? TimeZoneInfo.Utc);

        public async Task RunStartupAsync()
        {
            try
            {
                await StartupCore();
            }
            catch (Exception ex)
            {
                State.Log($"Startup problem: {ex.Message}");
                StartupStatus = "Started with problems -- some data is missing";
                State.TimeZone ??= TimeZoneInfo.Utc;
                State.Location ??= new GeoLocation { Latitude = 0, Longitude = 0, City = "Unknown" };
            }
            finally
            {
                Phase = AppPhase.Ready;
            }
        }

        private void Step(string status)
        {
            StartupStep++;
            StartupStatus = status;
            State.Log(status);
        }

        private async Task StartupCore()
        {
            await FindLocation();
            Step("Position found");

            var here = State.Location;
            State.TimeZone = _timeZoneService.Resolve(here.Latitude, here.Longitude);
            string offset = TimeZoneService.FormatUtcOffset(State.TimeZone, DateTime.UtcNow);
            State.Log($"Timezone: {State.TimeZone.Id} ({offset})");
            Step("Time zone resolved");

            //where is everything right now
            State.SkyObjects = Ephemeris.ComputePositions(DateTime.UtcNow, here);
            State.Log($"  Object positions: OK ({State.SkyObjects.Count} bodies)");
            Step("Planets and moon located");

            //will the weather cooperate (probably not)
            StartupStatus = "Reading the forecast...";
            await LoadForecast(here);
            await LoadExtraWeather(here);
            Step("Forecast gathered");

            var sky = _lightPollution.GetSkyBrightness(here.Latitude, here.Longitude);
            State.SkyBrightness = sky;
            State.Log($"  Sky brightness: SQM {sky.Sqm:F2}  (approx. Bortle {sky.BortleClass})");
            Step("Light pollution checked");

            StartupStatus = "Loading catalogs...";
            LoadCatalogs();
            Step("Catalogs loaded");

            StartupStatus = "Charting the stars...";
            //pretty background stars and constellation lines
            SkyData = SkyMapData.Load(DataFile("hyg.csv"), DataFile("ConstellationLines.csv"));
            State.Log($"  Sky map: {SkyData.Stars.Count} stars, {SkyData.Lines.Count} constellation lines");
            Step("Star chart ready");

            LoadSavedTelescope();
            Step("Ready");
        }

        private async Task FindLocation()
        {
            StartupStatus = "Finding your position...";
            State.Log("Nightmap booting...");

            var location = await _locationService.GetApproximateLocation();
            if (location == null)
            {
                State.Location = new GeoLocation { Latitude = 0, Longitude = 0, City = "Unknown" };
                State.Log("Could not determine position automatically. Using fallback (0, 0).");
                return;
            }

            State.Location = location;
            State.Log($"Position found: {location.City}, {location.Region} " +
                      $"(lat {location.Latitude:F4}, lon {location.Longitude:F4})");
        }

        private async Task LoadForecast(GeoLocation here)
        {
            try
            {
                var astro = await _sevenTimer.GetForecastAsync(here.Latitude, here.Longitude);
                State.Weather = astro;

                State.Log($"  Cloud cover: {astro.CloudCover}/9   Seeing: {astro.Seeing}/8   " +
                          $"Transparency: {astro.Transparency}/8   Instability: {astro.LiftedIndex}");
                State.Log($"  Temp: {astro.TempC}C   Humidity: {astro.HumidityPct}%   " +
                          $"Wind: {astro.WindSpeedMs} m/s ({astro.WindDirection})   Precip: {astro.PrecipType ?? "none"}");
            }
            catch (Exception ex)
            {
                State.Log($"  Forecast unavailable: {ex.Message}");
            }
        }

        private async Task LoadExtraWeather(GeoLocation here)
        {
            try
            {
                var extra = await _openMeteo.GetSupplementalAsync(here.Latitude, here.Longitude);
                State.DewPointC = extra.DewPointC;
                State.VisibilityKm = extra.VisibilityKm;
                State.Log($"  Dew point: {extra.DewPointC}C   Visibility: {extra.VisibilityKm} km");

                State.ElevationM = await _openMeteo.GetElevationAsync(here.Latitude, here.Longitude);
                State.Log($"  Site elevation: {State.ElevationM:F0} m");
            }
            catch (Exception ex)
            {
                State.Log($"  Supplemental weather unavailable: {ex.Message}");
            }
        }

        //cool stuff to look at + stars to hop from
        private void LoadCatalogs()
        {
            State.CatalogTargets = _catalogLoader.LoadWorkbook(DataFile("NightmapCatalog.xlsx"));
            int messier = State.CatalogTargets.Count(t => t.Family == CatalogFamily.Messier);
            int caldwell = State.CatalogTargets.Count - messier;
            State.AnchorStars = _catalogLoader.LoadAnchorStars(DataFile("hyg.csv"));

            State.Log($"  Target catalog: {messier} Messier + {caldwell} Caldwell " +
                      $"({State.CatalogTargets.Count} total)");
            State.Log($"  Anchor stars loaded: {State.AnchorStars.Count}");
        }

        private void LoadSavedTelescope()
        {
            var saved = Scopes.Active ?? Scopes.All.FirstOrDefault();
            if (saved == null) return;

            Scopes.SetActive(saved.Name);
            State.Telescope = saved.Clone();
            State.Log($"  Telescope loaded: {Describe(saved)}");
        }

        private static string DataFile(string name) => Path.Combine(AppContext.BaseDirectory, name);

        //telescopes

        public static string Describe(TelescopeProfile t) =>
            $"{t.ApertureMm:F0}mm f/{t.FocalRatio:F1}  {DesignName(t.Design)}";

        public static string DesignName(OpticalDesign d) => d switch
        {
            OpticalDesign.Refractor => "Refractor",
            OpticalDesign.ReflectorNewtonian => "Newtonian",
            OpticalDesign.SchmidtCassegrain => "Schmidt-Cassegrain",
            OpticalDesign.MaksutovCassegrain => "Maksutov-Cassegrain",
            _ => "Other"
        };

        public static string HopName(StarHopConvenience h) => h switch
        {
            StarHopConvenience.Strong => "Strong",
            StarHopConvenience.Average => "Average",
            StarHopConvenience.Weak => "Weak",
            StarHopConvenience.VeryWeak => "Very weak",
            _ => "Not considered (GOTO)"
        };

        public bool IsActive(TelescopeProfile t) =>
            State.Telescope != null && string.Equals(State.Telescope.Name, t.Name, StringComparison.OrdinalIgnoreCase);

        public double LimitingMagnitude(TelescopeProfile t)
        {
            double sqm = State.SkyBrightness?.Sqm ?? 19.5;
            return TelescopeMath.EffectiveLimitingMagnitude(t.ApertureMm, sqm);
        }

        //no editingName means it's a brand new one
        public bool SaveTelescope(string editingName, TelescopeProfile profile, out string error)
        {
            bool editing = editingName != null;
            bool wasActive = editing &&
                string.Equals(Scopes.Active?.Name, editingName, StringComparison.OrdinalIgnoreCase);

            bool ok = editing
                ? Scopes.Update(editingName, profile, out error)
                : Scopes.Add(profile, out error);
            if (!ok) return false;

            //new scope? use it right away
            if (!editing || wasActive)
            {
                Scopes.SetActive(profile.Name);
                State.Telescope = profile.Clone();
            }
            return true;
        }

        public void UseTelescope(string name)
        {
            var p = Scopes.Find(name);
            if (p == null) return;
            Scopes.SetActive(p.Name);
            State.Telescope = p.Clone();
        }

        public bool DeleteTelescope(string name)
        {
            bool wasActive = string.Equals(State.Telescope?.Name, name, StringComparison.OrdinalIgnoreCase);
            if (!Scopes.Delete(name, out _)) return false;
            if (wasActive) State.Telescope = Scopes.Active?.Clone();
            return true;
        }

        //plans

        public bool PlanBusy => Job != null && Job.Running;

        public PlanJob StartPlan(DateTime startLocal, DateTime endLocal, List<string> requiredTokens, StarHopConvenience hop)
        {
            if (PlanBusy || State.Telescope == null || State.Location == null) return null;

            var tz = State.TimeZone ?? TimeZoneInfo.Utc;
            SessionWindow.BuildGrid(startLocal, endLocal, tz, out var startUtc, out var endUtc);

            var scope = State.Telescope.Clone();
            scope.HopConvenience = hop;

            var job = new PlanJob
            {
                StartLocal = startLocal,
                EndLocal = endLocal,
                StartUtc = startUtc,
                EndUtc = endUtc,
                Tz = tz,
                Telescope = scope,
                RequiredTokens = requiredTokens,
                LogStart = State.LogCount
            };
            Job = job;
            _ = RunPlanAsync(job);
            return job;
        }

        public void CancelPlan()
        {
            if (Job != null && Job.Running) Job.Cancelled = true;
        }

        private async Task RunPlanAsync(PlanJob job)
        {
            try
            {
                State.Log($"Building observation plan ({job.StartLocal:HH:mm MM/dd/yyyy} " +
                          $"to {job.EndLocal:HH:mm MM/dd/yyyy})...");

                var sky = State.SkyBrightness
                    ?? _lightPollution.GetSkyBrightness(State.Location.Latitude, State.Location.Longitude);

                State.Log("Checking forecast...");
                var timeline = await _nightPlanner.BuildTimelineAsync(
                    State.Location, job.StartUtc, job.EndUtc, State.Weather, msg => State.Log(msg));
                job.Recommendation = _nightPlanner.Recommend(timeline, job.StartUtc, job.EndUtc);

                State.Log("Choosing targets and star hops...");
                var plan = await Task.Run(() => _nightPlanner.BuildPlan(
                    State.CatalogTargets, job.RequiredTokens, State.Location, job.Telescope, sky,
                    State.AnchorStars, job.StartUtc, job.EndUtc, timeline));

                if (!job.Cancelled)
                {
                    job.Plan = plan;
                    State.LastPlan = plan;
                    LastCompleted = job;
                    State.Log($"Plan ready: {plan.Stops.Count} stops.");
                }
            }
            catch (Exception ex)
            {
                job.Error = ex.Message;
                State.Log($"Plan generation failed: {ex.Message}");
            }
            finally
            {
                job.Running = false;
            }
        }

        //so it doesn't send you to M42 every single night
        public void ConfirmSession(PlanJob job)
        {
            if (job?.Plan == null || job.SessionLogged) return;
            _nightPlanner.ConfirmSuccess(job.Plan, DateTime.UtcNow);
            job.SessionLogged = true;
        }

        //session report (old "generate" command)

        public void StartReport(DateTime startLocal, DateTime endLocal)
        {
            if (ReportRunning || State.Location == null) return;
            ReportRunning = true;
            ReportHasRun = true;
            ReportLogStart = State.LogCount;
            _ = Task.Run(async () =>
            {
                try { await _reportGenerator.RunAsync(State, startLocal, endLocal); }
                catch (Exception ex) { State.Log($"Session report failed: {ex.Message}"); }
                finally { ReportRunning = false; }
            });
        }

        //night window helper

        //when does it actually get dark? null if it never does (sorry, Norway)
        public (DateTime Start, DateTime End)? FindNightWindow(DateTime localDate)
        {
            if (State.Location == null) return null;

            //-18 is properly dark, -12 is the summer consolation prize
            return FindDarkness(localDate, -18.0) ?? FindDarkness(localDate, -12.0);
        }

        //noon to noon, first and last time the sun is low enough
        private (DateTime Start, DateTime End)? FindDarkness(DateTime localDate, double maxSunAlt)
        {
            var tz = State.TimeZone ?? TimeZoneInfo.Utc;
            var noon = localDate.Date.AddHours(12);
            var nextNoon = localDate.Date.AddHours(36);

            DateTime? first = null;
            DateTime? last = null;

            for (var t = noon; t <= nextNoon; t = t.AddMinutes(10))
            {
                if (!TryLocalToUtc(t, tz, out var utc)) continue;

                var sun = Ephemeris.ComputePositions(utc, State.Location).OfType<Sun>().FirstOrDefault();
                if (sun == null) return null;

                var (sunAlt, _) = CoordinateMath.RaDecToAltAz(
                    sun.RA, sun.Dec, State.Location.Latitude, State.Location.Longitude, utc);
                if (sunAlt > maxSunAlt) continue;

                first ??= t;
                last = t;
            }

            if (first == null) return null;
            return (first.Value, last.Value.AddMinutes(10));
        }

        private static bool TryLocalToUtc(DateTime local, TimeZoneInfo tz, out DateTime utc)
        {
            try
            {
                utc = TimeZoneInfo.ConvertTimeToUtc(DateTime.SpecifyKind(local, DateTimeKind.Unspecified), tz);
                return true;
            }
            catch
            {
                //skipped hour at a DST change
                utc = default;
                return false;
            }
        }
    }
}
