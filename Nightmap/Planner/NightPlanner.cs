using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;

namespace Nightmap
{
    public enum GoVerdict
    {
        Go,
        Caution,
        NoGo
    }

    public class SlotConditions
    {
        public DateTime Utc;

        // raw
        public double CloudFraction;     // 0..1
        public int Seeing;               // 7Timer 1 (best) .. 8
        public int Transparency;         // 7Timer 1 (best) .. 8
        public int LiftedIndex;
        public double WindMs;            // m/s
        public double TempC;
        public double? DewPointC;
        public double? VisibilityKm;
        public double HumidityPct;
        public string PrecipType;
        public double SunAltDeg;
        public double MoonAltDeg;
        public double MoonIllumination;  // 0..1

        //1 = no problem, 0 = night ruined
        public double CloudF = 1, SeeingF = 1, TransparencyF = 1, StabilityF = 1, WindF = 1;
        public double DewF = 1, PrecipF = 1, VisibilityF = 1, MoonF = 1, DarknessF = 1;

        public double Quality;           // product of all of the above
        public double SkyDimmingMag;
        public double MoonSkySqm = 99;   // >= 90 means "no moonlight"

        public double DewSpreadC => DewPointC.HasValue ? TempC - DewPointC.Value : double.NaN;
    }

    public class PlanRecommendation
    {
        public double Percent;                       // 0..100 for the requested window
        public GoVerdict Verdict;
        public List<string> Reasons = new List<string>();    // what's dragging it down
        public List<string> Warnings = new List<string>();   // stuff to watch out for

        //only set if waiting is actually worth it
        public DateTime? BetterStartUtc;
        public DateTime? BetterEndUtc;
        public double BetterPercent;

        public bool UsedStaleData;
        public bool HadAnyWeatherData;
    }

    //all the planner needs to know about the weather
    public class ConditionsTimeline
    {
        public const int StepMinutes = 30;

        public List<SlotConditions> Slots = new List<SlotConditions>();
        public bool UsedStaleData;
        public bool HadAnyWeatherData;

        //0 = stay home, 1 = go go go
        public double QualityAt(DateTime utc) => Nearest(utc)?.Quality ?? 1.0;

        //how much haze and cloud dims things (mag)
        public double SkyDimmingMagAt(DateTime utc) => Nearest(utc)?.SkyDimmingMag ?? 0.0;

        //how bright the moonlight is, 90+ means no moon
        public double MoonSkySqmAt(DateTime utc) => Nearest(utc)?.MoonSkySqm ?? 99.0;

        public SlotConditions Nearest(DateTime utc)
        {
            if (Slots.Count == 0) return null;
            double minutes = (utc - Slots[0].Utc).TotalMinutes;
            int i = (int)Math.Round(minutes / StepMinutes);
            return Slots[Math.Clamp(i, 0, Slots.Count - 1)];
        }

        public List<SlotConditions> Between(DateTime fromUtc, DateTime toUtc) =>
            Slots.Where(s => s.Utc >= fromUtc && s.Utc < toUtc).ToList();
    }

    //-6-

    //-11-
    //is not code

    public class RouteStop
    {
        public string DisplayName;         // "M42 (Great Orion nebula)" / "Saturn" / "Moon"
        public CatalogTarget Target;       // null for a pinned Sun/Moon/planet stop
        public DateTime StartUtc;
        public DateTime EndUtc;
        public double Score;
        public double AltitudeDeg;
        public bool WasPinned;             // you asked for this one

        //star hop stuff
        public bool NeedsHop;              // too faint to just point at
        public AnchorHop Hop;              // null if you don't need one (or there isn't one)

        public string HopTag
        {
            get
            {
                if (Hop != null) return "HOP";
                return NeedsHop ? "NO ANCHOR" : "";
            }
        }
    }

    public class ObservationPlan
    {
        public List<RouteStop> Stops = new();
        public DateTime WindowStartUtc;
        public DateTime WindowEndUtc;

        //stuff you typed that isn't a real thing in the sky
        public List<string> UnresolvedRequiredTokens = new();
    }

    //which star to hop from and which way to go
    public class AnchorHop
    {
        public Star Anchor;
        public double DistanceDeg;   // anchor to target
        public string Direction;     // up / down / left / right
    }

    public class ScoredCandidate
    {
        public CatalogTarget Target;
        public double QualityPercent;
        public double Findability;     // these all go from 0 to 1
        public double Fame;
        public double AltitudeDeg;
        public bool HasAnchor;
        public double Score;           // 0 = not a candidate right now

        //can you actually see it in YOUR scope (Invisible = score 0)
        public VisibilityTier Visibility;
        public double VisibilityMarginMag;
    }

    // Greedy Randomized Adaptive Search Procedure
    // Solves the Orienteering Problem with Time Windows
    // Which is a ludicrous math problem that very conveniently describes exactly what I was trying to do
    // where you have a number of targets like stars or planets
    // Each has a window where it's available or most beautiful, but moving between them costs time
    // how many can you hit

    // Its like a shiba inu dog that wants to eat a bunch of steaks at a restaurant
    // But moving between tables costs time and the steaks arrive and leave the tables at different times 
    // How should the shiba plan his route so he can eat the maximum amount of steak?
    // Just like planets and stars
    // Exact same thing
    // For sure


    public class NightPlanner
    {
        private const int TickMinutes = 15;             // how often to re-check things
        private const int DefaultDurationMinutes = 20;   // time spent staring at one target
        private const double RclFraction = 0.8;          // close enough to the best score
        private const int RclMinSize = 3;
        private const double MinConditionsQuality = 0.15; // worse than this and you're just looking at clouds

        private static readonly string[] NamedBodies =
        {
            "SUN", "MOON", "MERCURY", "VENUS", "MARS", "JUPITER", "SATURN", "URANUS", "NEPTUNE"
        };

        private readonly EphemerisService _ephemeris;
        private readonly SessionLogStore _log;
        private readonly SevenTimerClient _sevenTimer;
        private readonly OpenMeteoClient _openMeteo;
        private readonly Random _rng;

        public NightPlanner(
            EphemerisService ephemeris, SessionLogStore log,
            SevenTimerClient sevenTimer, OpenMeteoClient openMeteo, int? seed = null)
        {
            _ephemeris = ephemeris;
            _log = log;
            _sevenTimer = sevenTimer;
            _openMeteo = openMeteo;
            _rng = seed.HasValue ? new Random(seed.Value) : new Random();
        }

        //-7-

        public ObservationPlan BuildPlan(
            List<CatalogTarget> catalog,
            IEnumerable<string> requiredTokens,
            GeoLocation location,
            TelescopeProfile telescope,
            SkyBrightness sky,
            List<Star> anchorStars,
            DateTime startUtc,
            DateTime endUtc,
            ConditionsTimeline conditions = null)
        {
            var plan = new ObservationPlan { WindowStartUtc = startUtc, WindowEndUtc = endUtc };
            var shown = new HashSet<string>();

            var pinnedStops = new List<RouteStop>();

            foreach (var token in requiredTokens ?? Enumerable.Empty<string>())
            {
                if (string.IsNullOrWhiteSpace(token)) continue;
                var stop = ResolvePinnedToken(token, catalog, location, startUtc, endUtc);
                if (stop == null)
                {
                    plan.UnresolvedRequiredTokens.Add(token);
                    continue;
                }

                AttachHop(stop, telescope, anchorStars, location);

                pinnedStops.Add(stop);
                if (stop.Target != null) shown.Add(stop.Target.CatalogId);
            }

            pinnedStops.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));

            var slots = FindFreeSlots(pinnedStops, startUtc, endUtc);

            //grasp loop
            var timeline = new List<RouteStop>();
            var remainingPinned = new Queue<RouteStop>(pinnedStops);

            foreach (var (from, to) in slots)
            {
                timeline.AddRange(RunGraspInSlot(
                    catalog, location, telescope, sky, anchorStars, from, to, shown, conditions));

                var slotEnd = to + TimeSpan.FromMinutes(1);
                while (remainingPinned.Count > 0 && remainingPinned.Peek().StartUtc <= slotEnd)
                    timeline.Add(remainingPinned.Dequeue());
            }
            timeline.AddRange(remainingPinned);

            timeline.Sort((a, b) => a.StartUtc.CompareTo(b.StartUtc));
            plan.Stops = timeline;
            return plan;
        }

        //the gaps between the stuff you asked for
        private static List<(DateTime From, DateTime To)> FindFreeSlots(
            List<RouteStop> pinnedStops, DateTime startUtc, DateTime endUtc)
        {
            var slots = new List<(DateTime From, DateTime To)>();
            var cursor = startUtc;

            foreach (var stop in pinnedStops)
            {
                if (stop.StartUtc > cursor) slots.Add((cursor, stop.StartUtc));
                if (stop.EndUtc > cursor) cursor = stop.EndUtc;
            }

            if (cursor < endUtc) slots.Add((cursor, endUtc));
            return slots;
        }

        public void ConfirmSuccess(ObservationPlan plan, DateTime confirmedUtc)
        {
            var toLog = plan.Stops
                .Where(s => s.Target != null)
                .Select(s => (s.Target.CatalogId, s.Score));

            _log.RecordShown(toLog, confirmedUtc);
        }

        private List<RouteStop> RunGraspInSlot(
            List<CatalogTarget> catalog,
            GeoLocation location,
            TelescopeProfile telescope,
            SkyBrightness sky,
            List<Star> anchorStars,
            DateTime slotStart,
            DateTime slotEnd,
            HashSet<string> shownThisPlan,
            ConditionsTimeline conditions)
        {
            var stops = new List<RouteStop>();
            var clock = slotStart;
            CatalogTarget previous = null;

            while (clock < slotEnd)
            {
                //clouds? daylight? skip ahead
                double conditionsQuality = conditions?.QualityAt(clock) ?? 1.0;
                if (conditionsQuality < MinConditionsQuality)
                {
                    clock = clock.AddMinutes(TickMinutes);
                    continue;
                }

                var tickSky = SkyAt(clock, sky, conditions);
                var feasible = new List<ScoredCandidate>();

                foreach (var target in catalog)
                {
                    if (shownThisPlan.Contains(target.CatalogId)) continue;

                    double novelty = _log.NoveltyPenalty(target.CatalogId, clock);
                    var scored = ScoreTarget(
                        target, location.Latitude, location.Longitude, clock,
                        telescope, tickSky, anchorStars, novelty, conditionsQuality);

                    if (scored.Score > 0) feasible.Add(scored);
                }

                if (feasible.Count == 0)
                {
                    clock = clock.AddMinutes(TickMinutes);
                    continue;
                }

                var chosen = PickOne(feasible);

                int slewMinutes = EstimateSlewMinutes(previous, chosen.Target, telescope);
                var stopStart = clock;
                var stopEnd = clock.AddMinutes(DefaultDurationMinutes);
                if (stopEnd > slotEnd) stopEnd = slotEnd;

                var newStop = new RouteStop
                {
                    DisplayName = FormatDisplayName(chosen.Target),
                    Target = chosen.Target,
                    StartUtc = stopStart,
                    EndUtc = stopEnd,
                    Score = chosen.Score,
                    AltitudeDeg = chosen.AltitudeDeg
                };
                AttachHop(newStop, telescope, anchorStars, location);
                stops.Add(newStop);

                shownThisPlan.Add(chosen.Target.CatalogId);
                previous = chosen.Target;
                clock = stopEnd.AddMinutes(slewMinutes);
            }

            return stops;
        }

        //tonight's sky at this exact moment
        private static SkyBrightness SkyAt(DateTime utc, SkyBrightness sky, ConditionsTimeline conditions)
        {
            if (conditions == null) return sky;

            //the moon adds its own light, then haze makes it worse
            double sqm = sky.Sqm;
            double moonSqm = conditions.MoonSkySqmAt(utc);
            if (moonSqm < 90)
            {
                double siteLight = Math.Pow(10, -0.4 * sqm);
                double moonLight = Math.Pow(10, -0.4 * moonSqm);
                sqm = -2.5 * Math.Log10(siteLight + moonLight);
            }
            sqm -= conditions.SkyDimmingMagAt(utc);

            if (sqm >= sky.Sqm - 0.001) return sky;

            return new SkyBrightness
            {
                Sqm = sqm,
                BortleClass = sky.BortleClass,
                IsPlaceholder = sky.IsPlaceholder
            };
        }

        //random pick from the best few, so it's not the same plan every time
        private ScoredCandidate PickOne(List<ScoredCandidate> feasible)
        {
            feasible.Sort((a, b) => b.Score.CompareTo(a.Score));

            double cutoff = feasible[0].Score * RclFraction;
            int minSize = Math.Min(RclMinSize, feasible.Count);

            var best = feasible.Where(c => c.Score >= cutoff).ToList();
            if (best.Count < minSize) best = feasible.Take(minSize).ToList();

            return best[_rng.Next(best.Count)];
        }

        //finds the star to hop from, if you need one
        private static void AttachHop(
            RouteStop stop, TelescopeProfile telescope, List<Star> anchorStars, GeoLocation location)
        {
            if (stop.Target == null || !NeedsAnchor(stop.Target, telescope)) return;

            stop.NeedsHop = true;
            stop.Hop = FindAlignedAnchor(
                stop.Target, anchorStars, location.Latitude, location.Longitude, stop.StartUtc,
                MaxHopDistanceDeg(telescope.HopConvenience));
        }

        private RouteStop ResolvePinnedToken(
            string token, List<CatalogTarget> catalog, GeoLocation location, DateTime start, DateTime end)
        {
            string norm = NormalizeId(token);
            if (norm == "THEMOON") norm = "MOON";

            if (NamedBodies.Contains(norm))
            {
                var best = BestTimeForNamedBody(norm, location, start, end);
                if (best == null) return null;

                return new RouteStop
                {
                    DisplayName = norm[0] + norm.Substring(1).ToLowerInvariant(),
                    Target = null,
                    StartUtc = best.Value.Time,
                    EndUtc = best.Value.Time.AddMinutes(DefaultDurationMinutes),
                    Score = 1.0,
                    AltitudeDeg = best.Value.AltitudeDeg,
                    WasPinned = true
                };
            }

            var match = catalog.FirstOrDefault(c => NormalizeId(c.CatalogId) == norm);
            if (match == null) return null;

            var bestTick = BestTimeInWindow(match.RA, match.Dec, location, start, end);
            if (bestTick == null) return null;

            return new RouteStop
            {
                DisplayName = FormatDisplayName(match),
                Target = match,
                StartUtc = bestTick.Value.Time,
                EndUtc = bestTick.Value.Time.AddMinutes(DefaultDurationMinutes),
                Score = 1.0,
                AltitudeDeg = bestTick.Value.AltitudeDeg,
                WasPinned = true
            };
        }

        private (DateTime Time, double AltitudeDeg)? BestTimeInWindow(
            double raDeg, double decDeg, GeoLocation loc, DateTime start, DateTime end)
        {
            DateTime? best = null;
            double bestAlt = double.MinValue;

            for (var t = start; t <= end; t = t.AddMinutes(TickMinutes))
            {
                var (alt, _) = CoordinateMath.RaDecToAltAz(raDeg, decDeg, loc.Latitude, loc.Longitude, t);
                if (alt <= bestAlt) continue;

                bestAlt = alt;
                best = t;
            }

            if (best == null || bestAlt < MinUsableAltitudeDeg) return null;
            return (best.Value, bestAlt);
        }

        private (DateTime Time, double AltitudeDeg)? BestTimeForNamedBody(
            string name, GeoLocation loc, DateTime start, DateTime end)
        {
            DateTime? best = null;
            double bestAlt = double.MinValue;

            for (var t = start; t <= end; t = t.AddMinutes(TickMinutes))
            {
                var body = _ephemeris.ComputeNamedBody(name, t);
                if (body == null) return null;

                var (alt, _) = CoordinateMath.RaDecToAltAz(body.RaDeg, body.DecDeg, loc.Latitude, loc.Longitude, t);
                if (alt <= bestAlt) continue;

                bestAlt = alt;
                best = t;
            }

            if (best == null || bestAlt < MinUsableAltitudeDeg) return null;
            return (best.Value, bestAlt);
        }

        private static int EstimateSlewMinutes(CatalogTarget from, CatalogTarget to, TelescopeProfile telescope)
        {
            if (telescope.HopConvenience == StarHopConvenience.NotConsidered) return 2; // GOTO/tracking mount
            if (from == null) return 3;

            double sep = AngularSeparationDeg(from.RA, from.Dec, to.RA, to.Dec);
            double minutes = 3 + sep * 0.3; // farther apart = more fumbling around
            return (int)Math.Clamp(minutes, 3, 15);
        }

        private static string NormalizeId(string s) =>
            (s ?? "").Replace(" ", "").Replace("-", "").ToUpperInvariant();

        private static string FormatDisplayName(CatalogTarget target) =>
            target.HasCommonName ? $"{target.CatalogId} ({target.CommonName})" : target.CatalogId;

        //Attempts to score how good a candidate is tonight,
        //basically quality X fame X urgency, minus points if you just saw it

        private const double MinUsableAltitudeDeg = 15.0;
        private const double ComfortableAltitudeDeg = 35.0;

        // these are "iconic" or whatever, have at least one
        private static readonly HashSet<string> IconicTargets = new(StringComparer.OrdinalIgnoreCase)
        {
            "M42", "M45", "M31", "M13", "M57", "M51", "M8", "M20", "M27", "M44", "M11", "M22", "M35",
            "C14", "C41", "C49", "C63", "C99", "C92"
        };


        //-8-

        private static ScoredCandidate ScoreTarget(
            CatalogTarget target,
            double latDeg,
            double lonDeg,
            DateTime utc,
            TelescopeProfile telescope,
            SkyBrightness sky,
            IReadOnlyList<Star> anchorStars,
            double noveltyPenalty01,
            double urgencyMultiplier)
        {
            var (altRaw, _) = CoordinateMath.RaDecToAltAz(target.RA, target.Dec, latDeg, lonDeg, utc);
            double alt = CoordinateMath.ApplyRefraction(altRaw);

            var result = new ScoredCandidate { Target = target, AltitudeDeg = alt };

            if (alt < MinUsableAltitudeDeg)
            {
                result.Score = 0;
                return result;
            }

            //can't see it, don't care
            var vis = TelescopeMath.EvaluateVisibility(target, telescope, sky.Sqm, alt);
            result.Visibility = vis.Tier;
            result.VisibilityMarginMag = vis.MarginMag;
            if (vis.Tier == VisibilityTier.Invisible)
            {
                result.Score = 0;
                return result;
            }

            double altitudeFactor = Math.Clamp(
                (alt - MinUsableAltitudeDeg) / (ComfortableAltitudeDeg - MinUsableAltitudeDeg), 0, 1);

            double frameFit = FovFrameFit(target, telescope);
            double viewQuality = Math.Clamp(vis.Quality01 * frameFit, 0, 1);
            double quality = viewQuality * (0.6 + 0.4 * altitudeFactor);

            //too faint to point at by eye, so you need a star to hop from
            bool hasAnchor = true;
            if (NeedsAnchor(target, telescope))
            {
                double maxHop = MaxHopDistanceDeg(telescope.HopConvenience);
                hasAnchor = FindAlignedAnchor(
                    target, anchorStars, latDeg, lonDeg, utc, maxHop) != null;
            }

            double findability = Findability(target, hasAnchor);
            double fame = Fame(target);

            result.QualityPercent = quality;
            result.Findability = findability;
            result.Fame = fame;
            result.HasAnchor = hasAnchor;

            //no clean hop is a dealbreaker unless you're good at this
            //strong hoppers can figure out their own route
            bool anchorRequired = telescope.HopConvenience == StarHopConvenience.Average
                || telescope.HopConvenience == StarHopConvenience.Weak
                || telescope.HopConvenience == StarHopConvenience.VeryWeak;
            if (!hasAnchor && anchorRequired)
            {
                result.Score = 0;
                return result;
            }
            if (!hasAnchor) quality *= 0.75;

            double rawScore = quality * (0.5 + 0.5 * fame) * urgencyMultiplier;
            result.Score = rawScore * (1 - Math.Clamp(noveltyPenalty01, 0, 1));
            return result;
        }

        //fainter than this and you're not finding it by eye
        private const double NaturalFindMagnitude = 4.0;

        //GOTO people never need one, lucky them
        private static bool NeedsAnchor(CatalogTarget target, TelescopeProfile telescope) =>
            telescope.HopConvenience != StarHopConvenience.NotConsidered
            && target.Magnitude > NaturalFindMagnitude;

        //how far (deg) we trust you to hop
        private static double MaxHopDistanceDeg(StarHopConvenience conv) => conv switch
        {
            StarHopConvenience.Strong => LudicrousHopDeg,
            StarHopConvenience.Average => 12.0,
            StarHopConvenience.Weak => 8.0,
            StarHopConvenience.VeryWeak => 5.0,
            _ => LudicrousHopDeg
        };

        private static double FovFrameFit(CatalogTarget target, TelescopeProfile telescope)
        {
            if (!target.SizeArcmin.HasValue) return 1.0; 

            double fovArcmin = telescope.WidestTrueFovDeg * 60.0;
            if (fovArcmin <= 0) return 1.0;

            double sizeRatio = target.SizeArcmin.Value / fovArcmin;

            if (sizeRatio <= 0.8) return 1.0;
            if (sizeRatio >= 2.0) return 0.3;
            double overflow = (sizeRatio - 0.8) / (2.0 - 0.8);
            return 1.0 - overflow * 0.7;
        }

        private static double Findability(CatalogTarget target, bool hasAnchor)
        {
            double obviousness = target.Magnitude switch
            {
                <= 4.0 => 1.0,
                <= 6.0 => 0.8,
                <= 9.0 => 0.5,
                _ => 0.3
            };
            if (hasAnchor) obviousness += 0.2;
            return Math.Clamp(obviousness, 0, 1);
        }

        private static double Fame(CatalogTarget target)
        {
            double baseFame = target.Family == CatalogFamily.Messier ? 0.7 : 0.55;
            if (target.HasCommonName) baseFame += 0.15;
            if (IconicTargets.Contains(target.CatalogId)) baseFame += 0.2;
            return Math.Clamp(baseFame, 0, 1);
        }

        //finds a bright star that's straight up, down, left or right of the thing you want
        //"straight" as in how the sky looks right then, since it won't stop spinning

        // how far away a "hop" can be before its ludicrous
        private const double LudicrousHopDeg = 20.0;

        //how crooked a hop can be and still count as straight
        private const double MaxOffAxisDeg = 1.0;
        private const double MaxTiltDeg = 5.0;
        private const double MinOffAxisDeg = 0.25;
        private const double MinHopDeg = 0.02;

        //shortest hop wins, brighter stars get a head start
        private static AnchorHop FindAlignedAnchor(
            SkyObject target,
            IReadOnlyList<Star> anchorStars,
            double latDeg,
            double lonDeg,
            DateTime utc,
            double maxHopDistanceDeg,
            double minAnchorAltitudeDeg = 10.0)
        {
            if (anchorStars == null) return null;

            var (tAlt, tAz) = CoordinateMath.RaDecToAltAz(target.RA, target.Dec, latDeg, lonDeg, utc);

            AnchorHop best = null;
            double bestCost = double.MaxValue;

            foreach (var star in anchorStars)
            {
                //way too far, don't bother with the real math
                double roughDistance = AngularSeparationDeg(star.RA, star.Dec, target.RA, target.Dec);
                if (roughDistance > maxHopDistanceDeg + 1.0) continue;

                var (sAlt, sAz) = CoordinateMath.RaDecToAltAz(star.RA, star.Dec, latDeg, lonDeg, utc);
                if (sAlt < minAnchorAltitudeDeg) continue;

                double midAltRad = (tAlt + sAlt) / 2.0 * Math.PI / 180.0;
                double dAlt = tAlt - sAlt;                               // + = target is above the anchor
                double wrappedAz = (((tAz - sAz) % 360 + 540) % 360) - 180;
                double dAz = wrappedAz * Math.Cos(midAltRad);   // + = target is to the right

                double dist, off;
                string direction;

                if (Math.Abs(dAz) >= Math.Abs(dAlt))
                {
                    dist = Math.Abs(dAz);
                    off = Math.Abs(dAlt);
                    direction = dAz > 0 ? "right" : "left";
                }
                else
                {
                    dist = Math.Abs(dAlt);
                    off = Math.Abs(dAz);
                    direction = dAlt > 0 ? "up" : "down";
                }

                if (dist < MinHopDeg || dist > maxHopDistanceDeg) continue;

                double tiltDrift = dist * Math.Tan(MaxTiltDeg * Math.PI / 180.0);
                double allowedOff = Math.Clamp(tiltDrift, MinOffAxisDeg, MaxOffAxisDeg);
                if (off > allowedOff) continue;

                double cost = dist + 1.5 * star.Magnitude;
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = new AnchorHop { Anchor = star, DistanceDeg = dist, Direction = direction };
                }
            }

            return best;
        }

        private static double AngularSeparationDeg(double ra1, double dec1, double ra2, double dec2)
        {
            double d1 = dec1 * Math.PI / 180.0;
            double d2 = dec2 * Math.PI / 180.0;
            double dRa = (ra1 - ra2) * Math.PI / 180.0;

            double cosAngle = Math.Sin(d1) * Math.Sin(d2) + Math.Cos(d1) * Math.Cos(d2) * Math.Cos(dRa);
            return Math.Acos(Math.Clamp(cosAngle, -1, 1)) * 180.0 / Math.PI;
        }

        //"Should I actually go?"
        //looks at the weather, the moon and the sun and gives you an honest answer

        public const double GoThresholdPercent = 70;
        public const double CautionThresholdPercent = 40;
        public const double BetterWindowMarginPercent = 10;
        public const int SearchHorizonHours = 72;

        //old forecast beats no forecast
        private AstroSeries _lastAstro;
        private HourlyWeatherSeries _lastHourly;

        //build timeline

        public async Task<ConditionsTimeline> BuildTimelineAsync(
            GeoLocation location, DateTime windowStartUtc, DateTime windowEndUtc, AstroForecast fallbackSnapshot,
            Action<string> log)
        {
            var timeline = new ConditionsTimeline();

            DateTime fromUtc = windowStartUtc;
            DateTime toUtc = windowEndUtc.AddHours(SearchHorizonHours);

            AstroSeries astro = null;
            HourlyWeatherSeries hourly = null;
            bool stale = false;

            try
            {
                astro = await _sevenTimer.GetSeriesAsync(location.Latitude, location.Longitude);
                _lastAstro = astro;
            }
            catch (Exception ex)
            {
                log?.Invoke($"  7Timer forecast unavailable ({ex.Message}).");
                if (_lastAstro != null)
                {
                    astro = _lastAstro;
                    stale = true;
                }
            }

            try
            {
                hourly = await _openMeteo.GetHourlyRangeAsync(location.Latitude, location.Longitude, fromUtc, toUtc);
                _lastHourly = hourly;
            }
            catch (Exception ex)
            {
                log?.Invoke($"  Open-Meteo forecast unavailable ({ex.Message}).");
                if (_lastHourly != null)
                {
                    hourly = _lastHourly;
                    stale = true;
                }
            }

            //nothing came back, use whatever we got at startup
            SevenTimerPoint snapshotPoint = null;
            if (astro?.Points == null || astro.Points.Length == 0)
            {
                astro = null;
                if (fallbackSnapshot != null)
                {
                    snapshotPoint = new SevenTimerPoint
                    {
                        CloudCover = fallbackSnapshot.CloudCover,
                        Seeing = fallbackSnapshot.Seeing,
                        Transparency = fallbackSnapshot.Transparency,
                        Temp2m = fallbackSnapshot.TempC,
                        Rh2m = fallbackSnapshot.HumidityPct,
                        Wind10m = new SevenTimerWind
                        {
                            Speed = fallbackSnapshot.WindSpeedMs,
                            Direction = fallbackSnapshot.WindDirection
                        },
                        PrecType = fallbackSnapshot.PrecipType,
                        LiftedIndex = fallbackSnapshot.LiftedIndex
                    };
                    stale = true;
                }
            }

            timeline.HadAnyWeatherData = astro != null || snapshotPoint != null;
            timeline.UsedStaleData = stale;

            //slots start right at the window start, keeps Nearest() simple
            for (var t = fromUtc; t <= toUtc; t = t.AddMinutes(ConditionsTimeline.StepMinutes))
            {
                var slot = new SlotConditions { Utc = t };

                var point = astro != null ? NearestPoint(t, astro) : snapshotPoint;
                if (point != null) FillWeather(slot, point);

                if (hourly != null && hourly.TimesUtc.Length > 0)
                {
                    slot.DewPointC = Interpolate(hourly.TimesUtc, hourly.DewPointC, t);
                    slot.VisibilityKm = Interpolate(hourly.TimesUtc, hourly.VisibilityKm, t);
                }

                FillAstronomy(slot, location);
                ScoreSlot(slot, hasWeather: point != null);
                timeline.Slots.Add(slot);
            }

            return timeline;
        }

        //recommendation

        public PlanRecommendation Recommend(ConditionsTimeline timeline, DateTime windowStartUtc, DateTime windowEndUtc)
        {
            var rec = new PlanRecommendation
            {
                UsedStaleData = timeline.UsedStaleData,
                HadAnyWeatherData = timeline.HadAnyWeatherData
            };

            var slots = timeline.Between(windowStartUtc, windowEndUtc);
            if (slots.Count == 0) slots = new List<SlotConditions> { timeline.Nearest(windowStartUtc) };

            rec.Percent = 100.0 * slots.Average(s => s.Quality);
            if (rec.Percent >= GoThresholdPercent) rec.Verdict = GoVerdict.Go;
            else if (rec.Percent >= CautionThresholdPercent) rec.Verdict = GoVerdict.Caution;
            else rec.Verdict = GoVerdict.NoGo;

            AddReasons(rec, slots);
            AddWarnings(rec, slots);
            FindBetterWindow(rec, timeline, windowStartUtc, windowEndUtc);

            if (!timeline.HadAnyWeatherData)
                rec.Warnings.Add("No weather data could be fetched -- this number only reflects darkness and the moon.");
            else if (timeline.UsedStaleData)
                rec.Warnings.Add("Using OLD forecast data (live fetch failed) -- treat this as a rough guess.");

            return rec;
        }

        private static void FindBetterWindow(
            PlanRecommendation rec, ConditionsTimeline timeline, DateTime startUtc, DateTime endUtc)
        {
            var duration = endUtc - startUtc;
            int slotsNeeded = Math.Max(1, (int)Math.Round(duration.TotalMinutes / ConditionsTimeline.StepMinutes));

            double bestPercent = -1;
            DateTime bestStart = default;

            for (var candidate = startUtc;
                 candidate <= startUtc.AddHours(SearchHorizonHours);
                 candidate = candidate.AddMinutes(ConditionsTimeline.StepMinutes))
            {
                var candidateEnd = candidate + duration;
                var window = timeline.Between(candidate, candidateEnd);
                if (window.Count < slotsNeeded) continue; // would run past the data we have

                double percent = 100.0 * window.Average(s => s.Quality);
                if (percent > bestPercent + 0.001)
                {
                    bestPercent = percent;
                    bestStart = candidate;
                }
            }

            if (bestPercent >= rec.Percent + BetterWindowMarginPercent && bestStart != startUtc)
            {
                rec.BetterStartUtc = bestStart;
                rec.BetterEndUtc = bestStart + duration;
                rec.BetterPercent = bestPercent;
            }
        }

        private static void AddReasons(PlanRecommendation rec, List<SlotConditions> slots)
        {
            var factors = new List<(string Text, double Mean)>();

            //label + the worst it gets
            void Check(string label, Func<SlotConditions, double> factor, Func<SlotConditions, string> format)
            {
                var worst = slots.OrderBy(factor).First();
                factors.Add(($"{label}: {format(worst)}", slots.Average(factor)));
            }

            Check("Cloud cover", s => s.CloudF, s => $"{s.CloudFraction * 100:F0}%");
            Check("Darkness", s => s.DarknessF, s => s.SunAltDeg > -18 ? $"sun {s.SunAltDeg:F0} deg" : "dark");
            Check("Transparency", s => s.TransparencyF, s => $"{s.Transparency}/8");
            Check("Seeing", s => s.SeeingF, s => $"{s.Seeing}/8");
            Check("Wind", s => s.WindF, s => $"{s.WindMs:F0} m/s");
            Check("Moonlight", s => s.MoonF, s => s.MoonAltDeg <= 0
                ? "moon down"
                : $"{s.MoonIllumination * 100:F0}% moon, alt {s.MoonAltDeg:F0} deg");
            Check("Dew risk", s => s.DewF, s => double.IsNaN(s.DewSpreadC) ? "n/a" : $"spread {s.DewSpreadC:F1}C");
            Check("Precipitation", s => s.PrecipF, s => s.PrecipType ?? "none");
            Check("Atmospheric stability", s => s.StabilityF, s => $"LI {s.LiftedIndex}");
            Check("Visibility", s => s.VisibilityF, s => s.VisibilityKm.HasValue ? $"{s.VisibilityKm.Value:F0} km" : "n/a");

            //only complain about stuff that costs more than 10%
            var worstFactors = factors.Where(f => f.Mean < 0.9).OrderBy(f => f.Mean).Take(4);
            foreach (var f in worstFactors)
                rec.Reasons.Add($"{f.Text} (-{(1 - f.Mean) * 100:F0}%)");

            if (rec.Reasons.Count == 0)
                rec.Reasons.Add("Nothing significant is working against you.");
        }

        private static void AddWarnings(PlanRecommendation rec, List<SlotConditions> slots)
        {
            double avgCloud = slots.Average(s => s.CloudF);
            double maxCloud = slots.Max(s => s.CloudF);

            if (avgCloud >= 8)
                rec.Warnings.Add("Overcast, sky is not available right now");
            else if (avgCloud >= 6)
                rec.Warnings.Add("Mostly cloudy, expect long gaps and poor views");
            else if (maxCloud >= 6)
                rec.Warnings.Add("Clouds are forecast to move in during part of this window");


            double maxWind = slots.Max(s => s.WindMs);
            if (maxWind >= 8)
                rec.Warnings.Add($"High wind (up to ~{maxWind:F0} m/s), expect heavy wobbleage");
            else if (maxWind >= 5)
                rec.Warnings.Add($"Breezy (up to ~{maxWind:F0} m/s), be cautious");

            var dewSlots = slots.Where(s => !double.IsNaN(s.DewSpreadC)).ToList();
            if (dewSlots.Count > 0)
            {
                double minSpread = dewSlots.Min(s => s.DewSpreadC);
                if (minSpread <= 2.5)
                    rec.Warnings.Add($"Dew risk: temperature drops to within {Math.Max(0, minSpread):F1}C of the dew point");
            }
            else if (slots.Any(s => s.HumidityPct >= 90))
            {
                rec.Warnings.Add("Very humid (90%+): dew on optics is likely");
            }

            var moonSlots = slots.Where(s => s.MoonAltDeg > 5 && s.MoonIllumination > 0.5).ToList();
            if (moonSlots.Count > 0)
            {
                double illum = moonSlots.Max(s => s.MoonIllumination) * 100;
                rec.Warnings.Add($"Bright moon ({illum:F0}% lit) will wash out faint galaxies and nebulae");
            }

            if (slots.Any(s => s.SunAltDeg > -12))
                rec.Warnings.Add("Part of this window is still in daylight/twilight");

            if (slots.Any(s => s.PrecipF < 0.5))
                rec.Warnings.Add("Precipitation is forecast during this window");

            if (slots.Any(s => s.LiftedIndex <= -4))
                rec.Warnings.Add("Unstable air in the forecast");
        }

        //per-slot scoring

        //7Timer gives clouds as a 1-9 code for some reason
        private static readonly double[] CloudFractionByCode =
            { 0.03, 0.125, 0.25, 0.375, 0.50, 0.625, 0.75, 0.875, 0.97 };

        //same deal with wind but 1-8, these are the middle of each range in m/s
        private static readonly double[] WindMsByCode =
            { 0.2, 1.9, 5.7, 9.4, 14.0, 20.9, 28.5, 35.0 };

        private static void FillWeather(SlotConditions slot, SevenTimerPoint p)
        {
            int cloudIdx = Math.Clamp(p.CloudCover, 1, 9) - 1;
            slot.CloudFraction = CloudFractionByCode[cloudIdx];
            slot.Seeing = Math.Clamp(p.Seeing, 1, 8);
            slot.Transparency = Math.Clamp(p.Transparency, 1, 8);
            slot.LiftedIndex = p.LiftedIndex;
            slot.TempC = p.Temp2m;
            slot.HumidityPct = p.Rh2m;
            slot.PrecipType = p.PrecType;

            double windCode = p.Wind10m?.Speed ?? 1;
            int windIdx = Math.Clamp((int)Math.Round(windCode), 1, 8) - 1;
            slot.WindMs = WindMsByCode[windIdx];
        }

        private void FillAstronomy(SlotConditions slot, GeoLocation loc)
        {
            try
            {
                var snap = _ephemeris.ComputeSunMoon(slot.Utc);

                var (sunAlt, _) = CoordinateMath.RaDecToAltAz(
                    snap.Sun.RaDeg, snap.Sun.DecDeg, loc.Latitude, loc.Longitude, slot.Utc);
                slot.SunAltDeg = CoordinateMath.ApplyRefraction(sunAlt);

                var (moonAlt, _) = CoordinateMath.RaDecToAltAz(
                    snap.Moon.RaDeg, snap.Moon.DecDeg, loc.Latitude, loc.Longitude, slot.Utc);
                slot.MoonAltDeg = CoordinateMath.ApplyMoonParallax(moonAlt, snap.Moon.DistanceAu);

                var (illum, _) = EphemerisService.ComputeMoonPhase(snap.Moon, snap.Sun);
                slot.MoonIllumination = illum;
            }
            catch
            {
                //no ephemeris files, just pretend it's dark
                slot.SunAltDeg = -30;
                slot.MoonAltDeg = -30;
                slot.MoonIllumination = 0;
            }
        }

        private static void ScoreSlot(SlotConditions s, bool hasWeather)
        {
            if (hasWeather) ScoreWeather(s);

            //big bright moon up high ruins everything
            double moonUp = Math.Clamp(s.MoonAltDeg / 30.0, 0, 1);
            s.MoonF = 1.0 - 0.4 * s.MoonIllumination * moonUp;

            s.DarknessF = DarknessFactor(s.SunAltDeg);

            double product = s.CloudF * s.SeeingF * s.TransparencyF * s.StabilityF * s.WindF
                           * s.DewF * s.PrecipF * s.VisibilityF * s.MoonF * s.DarknessF;
            s.Quality = Math.Clamp(product, 0, 1);

            //bad sky = stick to the bright stuff
            double dim = 0;
            if (hasWeather)
            {
                if (s.Transparency > 3) dim += 0.1 * (s.Transparency - 3);   // up to 0.5 mag
                dim += 1.5 * s.CloudFraction;                                // thin/patchy cloud
            }
            s.SkyDimmingMag = Math.Clamp(dim, 0, 2.5);

            //full moon is about 18.3 mag/arcsec^2, a half moon is only ~1/8 of that
            if (s.MoonAltDeg > 0 && s.MoonIllumination > 0.01)
            {
                double phaseF = Math.Pow(Math.Clamp(s.MoonIllumination, 0, 1), 3.0);
                double altF = Math.Sin(s.MoonAltDeg * Math.PI / 180.0);
                s.MoonSkySqm = 18.3 - 2.5 * Math.Log10(Math.Max(phaseF * altF, 1e-4));
            }
            else
            {
                s.MoonSkySqm = 99;
            }
        }

        private static void ScoreWeather(SlotConditions s)
        {
            //clouds, the big one
            double clearSky = Math.Clamp(1 - s.CloudFraction, 0, 1);
            s.CloudF = Math.Pow(clearSky, 1.5);

            //deep sky doesn't care about seeing until it gets bad
            if (s.Seeing <= 4) s.SeeingF = 1.0;
            else s.SeeingF = 1.0 - 0.30 * (s.Seeing - 4) / 4.0;

            //bad transparency eats faint stuff
            if (s.Transparency <= 3) s.TransparencyF = 1.0;
            else s.TransparencyF = 1.0 - 0.50 * (s.Transparency - 3) / 5.0;

            //any rain at all is a no
            bool dry = string.IsNullOrWhiteSpace(s.PrecipType)
                || s.PrecipType.Equals("none", StringComparison.OrdinalIgnoreCase);
            s.PrecipF = dry ? 1.0 : 0.0;

            //negative = angry air
            s.StabilityF = s.LiftedIndex switch
            {
                <= -6 => 0.4,
                <= -4 => 0.7,
                <= -1 => 0.95,
                _ => 1.0
            };

            s.WindF = WindFactor(s.WindMs);
            s.DewF = DewFactor(s);
            if (s.VisibilityKm.HasValue) s.VisibilityF = VisibilityFactor(s.VisibilityKm.Value);
        }

        private static double WindFactor(double ms)
        {
            if (ms <= 4) return 1.0;
            if (ms <= 10) return 1.0 - 0.5 * (ms - 4) / 6.0;
            return Math.Max(0.1, 0.5 - 0.4 * (ms - 10) / 7.0);
        }

        //dew, or just humidity if there's no dew point
        private static double DewFactor(SlotConditions s)
        {
            if (double.IsNaN(s.DewSpreadC))
            {
                if (s.HumidityPct >= 95) return 0.7;
                if (s.HumidityPct >= 90) return 0.85;
                return 1.0;
            }

            if (s.DewSpreadC <= 1) return 0.6;
            if (s.DewSpreadC <= 2.5) return 0.8;
            if (s.DewSpreadC <= 4) return 0.95;
            return 1.0;
        }

        private static double VisibilityFactor(double km)
        {
            if (km >= 10) return 1.0;
            if (km >= 3) return 0.8 + 0.2 * (km - 3) / 7.0;
            return 0.4 + 0.4 * km / 3.0;
        }

        //stars famously not visible in daytime
        private static double DarknessFactor(double sunAltDeg)
        {
            if (sunAltDeg >= -6) return 0.0;
            if (sunAltDeg >= -12) return 0.1;
            if (sunAltDeg >= -18) return 0.1 + 0.9 * (-12 - sunAltDeg) / 6.0;
            return 1.0;
        }

        //small helpers

        private static SevenTimerPoint NearestPoint(DateTime utc, AstroSeries series)
        {
            double hours = (utc - series.InitUtc).TotalHours;
            SevenTimerPoint best = series.Points[0];
            double bestDiff = double.MaxValue;
            foreach (var p in series.Points)
            {
                double diff = Math.Abs(p.TimePoint - hours);
                if (diff >= bestDiff) continue;

                bestDiff = diff;
                best = p;
            }
            return best;
        }

        private static double Interpolate(DateTime[] times, double[] values, DateTime target)
        {
            if (times.Length == 0 || values.Length == 0) return double.NaN;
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
}
