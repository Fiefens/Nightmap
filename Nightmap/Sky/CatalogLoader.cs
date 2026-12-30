using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace Nightmap
{
    //loads messier and caldwell catalogue of cool stuff to look at
    public class CatalogLoader
    {
        private static readonly HashSet<string> ExtendedTypeCodes = new(StringComparer.OrdinalIgnoreCase)
        {
            // messier: DN=diffuse nebula, PN=planetary nebula, SG/IG/EG=galaxies, S=supernova remnant
            "DN", "PN", "SG", "IG", "EG", "S",
            // caldwell: Bn=bright nebula, Pl=planetary nebula, Sb/Sp/Sx=spiral galaxy variants,
            // Ir=irregular galaxy, El=elliptical galaxy, Sn=supernova remnant, Px=other diffuse
            "Bn", "Pl", "Sb", "Sp", "Sx", "Ir", "El", "Sn", "Px"
        };

        //-4-

        //both catalogs from the Combined sheet of NightmapCatalog.xlsx
        public List<CatalogTarget> LoadWorkbook(string path)
        {
            var results = new List<CatalogTarget>();
            if (!File.Exists(path)) return results;

            foreach (var row in ExcelSheet.Read(path, "Combined", "CatalogID"))
            {
                string Text(string column) => row.TryGetValue(column, out string value) ? value : "";

                string id = Text("CatalogID");
                bool isMessier = id.StartsWith('M');
                if (!isMessier && !id.StartsWith('C')) continue;

                //M comments are whole sentences and C names come in lists, first bit is enough
                string commonName = Text("CommonName").Split(isMessier ? '.' : ',')[0].Trim();
                string ngcKey = Text("NGC_Key");
                string type = Text("SourceType");

                var target = new CatalogTarget
                {
                    CatalogId = id,
                    Family = isMessier ? CatalogFamily.Messier : CatalogFamily.Caldwell,
                    //IC numbers are a different list, so they don't count
                    NgcId = ngcKey.StartsWith("NGC") && int.TryParse(ngcKey.Substring(3), out int ngc) ? ngc : null,
                    Name = id,
                    CommonName = commonName == "" ? null : commonName,
                    RA = ParseDouble(Text("RA_deg")),
                    Dec = ParseDouble(Text("Dec_deg")),
                    Type = type,
                    Magnitude = ParseDouble(Text("Mag")),
                    SizeArcmin = ParseOptional(Text("Size_Major")),
                    SizeMinorArcmin = ParseOptional(Text("Size_Minor")),
                    SbAdjust = ParseDouble(Text("SB_Adjust")),
                    Constellation = Text("Constellation") == "" ? null : Text("Constellation"),
                    Kind = Enum.TryParse(Text("Kind"), true, out ObjectKind kind) ? kind : ClassifyType(type)
                };

                if (!target.SizeArcmin.HasValue) target.SizeArcmin = DefaultSizeArcmin(target.Kind);

                Finish(target);
                results.Add(target);
            }

            return results;
        }

        //the two csv loaders below are the old way in, only the web version still uses them

        public List<CatalogTarget> LoadMessier(string path)
        {
            var results = new List<CatalogTarget>();
            if (!File.Exists(path)) return results;

            var lines = File.ReadAllLines(path);
            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var parts = SplitCsvLine(lines[i]);
                if (parts.Length < 7) continue;

                if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int messierId))
                    continue;

                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int ngcId);
                double vMag = ParseDouble(parts[2]);
                string type = parts[3].Trim();
                string comments = parts[4].Trim();
                double raHours = ParseDouble(parts[5]);
                double dec = ParseDouble(parts[6]);

                var target = new CatalogTarget
                {
                    CatalogId = $"M{messierId}",
                    Family = CatalogFamily.Messier,
                    NgcId = ngcId > 0 ? ngcId : null,
                    Name = $"M{messierId}",
                    CommonName = string.IsNullOrWhiteSpace(comments) ? null : comments.Split('.')[0].Trim(),
                    RA = raHours * 15.0,
                    Dec = dec,
                    Type = type,
                    Magnitude = vMag
                };

                //messier.csv has no sizes, so they come from the table down there
                if (MessierData.TryGet(messierId, out var info))
                {
                    target.Kind = info.Kind;
                    target.SizeArcmin = info.MajorArcmin;
                    target.SizeMinorArcmin = info.MinorArcmin;
                    target.SbAdjust = info.SbAdjust;
                    if (target.Magnitude <= 0) target.Magnitude = info.Magnitude;
                }
                else
                {
                    target.Kind = ClassifyType(type);
                    target.SizeArcmin = DefaultSizeArcmin(target.Kind);
                }

                Finish(target);
                results.Add(target);
            }

            return results;
        }

        //load all the objects into the datasets
        public List<CatalogTarget> LoadCaldwell(string path)
        {
            var results = new List<CatalogTarget>();
            if (!File.Exists(path)) return results;

            var lines = File.ReadAllLines(path);
            for (int i = 1; i < lines.Length; i++)
            {
                if (string.IsNullOrWhiteSpace(lines[i])) continue;
                var parts = SplitCsvLine(lines[i]);
                if (parts.Length < 11) continue;

                string caldwellId = parts[0].Trim();
                string ngcField = parts[1].Trim();
                string type = parts[2].Trim();
                double mag = ParseDouble(parts[4]);
                ParseAxes(parts[5], out double? major, out double? minor);
                double raDeg = ParseDouble(parts[9]);
                double decDeg = ParseDouble(parts[10]);
                string constellation = parts.Length > 11 ? parts[11].Trim() : null;
                string commonName = parts.Length > 13 ? parts[13].Trim().Trim('"') : null;
                //some of these have like 3 names, just take the first
                if (commonName != null) commonName = commonName.Split(',')[0].Trim();

                var target = new CatalogTarget
                {
                    CatalogId = caldwellId,
                    Family = CatalogFamily.Caldwell,
                    NgcId = ExtractNgcNumber(ngcField),
                    Name = caldwellId,
                    CommonName = string.IsNullOrWhiteSpace(commonName) ? null : commonName,
                    RA = raDeg,
                    Dec = decDeg,
                    Type = type,
                    Magnitude = mag,
                    SizeArcmin = major,
                    SizeMinorArcmin = minor,
                    Constellation = constellation,
                    Kind = ClassifyType(type)
                };

                //some catalog numbers are straight up lies
                if (CaldwellVisualFixes.TryGetValue(caldwellId, out var fix))
                {
                    target.SizeArcmin = fix.Major;
                    target.SizeMinorArcmin = fix.Minor;
                    if (fix.Mag.HasValue) target.Magnitude = fix.Mag.Value;
                }

                if (!target.SizeArcmin.HasValue) target.SizeArcmin = DefaultSizeArcmin(target.Kind);

                Finish(target);
                results.Add(target);
            }

            return results;
        }

        //hand-fixed sizes, mostly nebulae where the csv counts a halo you'll never see
        private static readonly Dictionary<string, (double Major, double Minor, double? Mag)> CaldwellVisualFixes =
            new(StringComparer.OrdinalIgnoreCase)
            {
                ["C6"]   = (0.4, 0.3, null),    // Cat's Eye: ~20" bright core
                ["C15"]  = (0.5, 0.45, null),   // Blinking Planetary
                ["C22"]  = (0.5, 0.45, null),   // Blue Snowball
                ["C39"]  = (0.7, 0.65, null),   // Eskimo: ~40" disc
                ["C55"]  = (0.7, 0.45, null),   // Saturn Nebula: ~44" x 26" bright part
                ["C56"]  = (3.8, 3.5, 10.9),    // NGC 246: big, very faint
                ["C59"]  = (0.7, 0.6, null),    // Ghost of Jupiter: ~40" disc
                ["C109"] = (0.65, 0.6, null),   // NGC 3195: 40" x 35"
            };

        //fills in the stuff that depends on kind and size
        private static void Finish(CatalogTarget t)
        {
            bool looksLikeStars = t.Kind == ObjectKind.OpenCluster
                || t.Kind == ObjectKind.DoubleStar
                || t.Kind == ObjectKind.Other;
            t.OpticalClass = looksLikeStars ? TargetOpticalClass.PointLike : TargetOpticalClass.Extended;

            if (looksLikeStars || !t.SizeArcmin.HasValue || t.Magnitude <= 0) return;

            double major = t.SizeArcmin.Value;
            double minor = Math.Min(t.SizeMinorArcmin ?? major, major);
            t.SurfaceBrightness = TelescopeMath.MeanSurfaceBrightness(t.Magnitude, major, minor);
        }

        //type codes -> what it actually is
        private static ObjectKind ClassifyType(string type) => (type ?? "").Trim().ToLowerInvariant() switch
        {
            "gc" or "gb" or "glob" => ObjectKind.GlobularCluster,
            "oc" or "op" or "ocl" or "cl" or "open" => ObjectKind.OpenCluster,
            "pn" or "pl" => ObjectKind.PlanetaryNebula,
            "dn" or "bn" or "en" or "hii" or "nb" or "px" => ObjectKind.EmissionNebula,
            "rn" => ObjectKind.ReflectionNebula,
            "s" or "sn" or "snr" => ObjectKind.SupernovaRemnant,
            "sg" or "ig" or "eg" or "g" or "gx" => ObjectKind.Galaxy,
            "sb" or "sp" or "sx" or "ir" or "el" => ObjectKind.Galaxy,
            _ => ObjectKind.Other
        };

        //0 if it's not a number
        private static double ParseDouble(string s)
        {
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double value);
            return value;
        }

        private static double? ParseOptional(string s)
        {
            bool ok = double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out double value);
            return ok ? value : null;
        }

        //total guess for when there's no size
        private static double DefaultSizeArcmin(ObjectKind kind) => kind switch
        {
            ObjectKind.GlobularCluster => 12,
            ObjectKind.OpenCluster => 20,
            ObjectKind.PlanetaryNebula => 1.5,
            ObjectKind.EmissionNebula => 30,
            ObjectKind.ReflectionNebula => 10,
            ObjectKind.SupernovaRemnant => 20,
            ObjectKind.Galaxy => 8,
            _ => 5
        };

        //sizes come as "21x7", "0.3/5.8" or "30&30" because why would they agree
        private static void ParseAxes(string raw, out double? major, out double? minor)
        {
            major = null;
            minor = null;
            if (string.IsNullOrWhiteSpace(raw)) return;

            var pieces = raw.Split('x', 'X', '/', '&');
            major = ParseOptional(pieces[0]);
            if (pieces.Length > 1) minor = ParseOptional(pieces[1]);

            if (minor > major) (major, minor) = (minor, major);
        }

        //a normal Split(',') breaks on quoted commas and puts M13 in the wrong spot
        private static string[] SplitCsvLine(string line)
        {
            var fields = new List<string>();
            var sb = new System.Text.StringBuilder();
            bool inQuotes = false;

            foreach (char c in line)
            {
                if (c == '"')
                {
                    inQuotes = !inQuotes;
                }
                else if (c == ',' && !inQuotes)
                {
                    fields.Add(sb.ToString());
                    sb.Clear();
                }
                else
                {
                    sb.Append(c);
                }
            }

            fields.Add(sb.ToString());
            return fields.ToArray();
        }

        private static int? ExtractNgcNumber(string ngcField)
        {
            if (string.IsNullOrWhiteSpace(ngcField)) return null;
            var digits = new string(ngcField.Where(char.IsDigit).ToArray());
            return int.TryParse(digits, out int n) ? n : null;
        }

        //loads even more sky catalog stuff, but mostly the static things (i.e. stars which are
        //essentially the same relative position for thousands of years rather than planets which move
        //a lot

        public List<Star> LoadStars(string hygPath, string filterText)
        {
            var stars = new List<Star>();
            if (string.IsNullOrEmpty(filterText) || !File.Exists(hygPath)) return stars;

            var normalizedFilter = filterText.Trim().ToLowerInvariant();
            var lines = File.ReadAllLines(hygPath);

            for (int i = 1; i < lines.Length; i++)
            {
                var parts = lines[i].Split(',');
                if (parts.Length < 16) continue;

                string name = parts[6];
                string fallbackName = $"HIP {parts[1]}";
                string displayName = string.IsNullOrWhiteSpace(name) ? fallbackName : name;

                if (!displayName.ToLowerInvariant().Contains(normalizedFilter))
                    continue;

                double.TryParse(parts[7], out double ra);
                double.TryParse(parts[8], out double dec);
                double.TryParse(parts[13], out double mag);
                int.TryParse(parts[1], out int hipId);

                stars.Add(new Star
                {
                    HipId = hipId,
                    Name = displayName,
                    RA = ra,
                    Dec = dec,
                    Magnitude = mag,
                    SpectralType = parts[15]
                });
            }

            return stars;
        }

        public List<DeepSkyObject> LoadDeepSkyObjects(string ngcPath, string filterText)
        {
            var dsos = new List<DeepSkyObject>();
            if (string.IsNullOrEmpty(filterText) || !File.Exists(ngcPath)) return dsos;

            var normalizedFilter = filterText.Trim().ToLowerInvariant();
            var lines = File.ReadAllLines(ngcPath);

            for (int i = 1; i < lines.Length; i++)
            {
                var parts = lines[i].Split(',');
                if (parts.Length < 5) continue;

                string name = parts[0];
                if (!name.ToLowerInvariant().Contains(normalizedFilter)) continue;

                double.TryParse(parts[2], out double ra);
                double.TryParse(parts[3], out double dec);
                double.TryParse(parts[10], out double mag);

                dsos.Add(new DeepSkyObject
                {
                    Name = name,
                    Type = parts[1],
                    RA = ra,
                    Dec = dec,
                    Magnitude = mag
                });
            }

            return dsos;
        }

        public List<Star> LoadAnchorStars(string hygPath, double maxMagnitude = 4.5)
        {
            var stars = new List<Star>();
            if (!File.Exists(hygPath)) return stars;

            var lines = File.ReadAllLines(hygPath);
            for (int i = 1; i < lines.Length; i++)
            {
                var parts = lines[i].Split(',');
                if (parts.Length < 14) continue;

                if (!double.TryParse(parts[13], out double mag) || mag > maxMagnitude) continue;

                double.TryParse(parts[7], out double raHours);
                double.TryParse(parts[8], out double dec);
                int.TryParse(parts[1], out int hipId);

                string name = parts[6];
                string displayName = string.IsNullOrWhiteSpace(name) ? $"HIP {hipId}" : name;

                stars.Add(new Star
                {
                    HipId = hipId,
                    Name = displayName,
                    RA = raHours * 15.0, // hours -> degrees
                    Dec = dec,
                    Magnitude = mag,
                    SpectralType = parts.Length > 15 ? parts[15] : null
                });
            }

            return stars;
        }

        public List<ConstellationLine> LoadConstellationLines(string constellationPath)
        {
            var result = new List<ConstellationLine>();
            if (!File.Exists(constellationPath)) return result;

            foreach (var line in File.ReadAllLines(constellationPath))
            {
                var parts = line.Split(',').Select(p => p.Trim()).ToArray();
                if (parts.Length < 3) continue;

                var con = new ConstellationLine
                {
                    Abbreviation = parts[0],
                    HipSequence = new List<int>()
                };

                for (int i = 2; i < parts.Length; i++)
                    if (int.TryParse(parts[i], out int hip))
                        con.HipSequence.Add(hip);

                result.Add(con);
            }

            return result;
        }
    }

    public struct MessierInfo
    {
        public ObjectKind Kind;
        public double Magnitude;
        public double MajorArcmin;
        public double MinorArcmin;
        public double SbAdjust;
    }

    //sizes for all 110 Messier objects
    //number, kind, mag, major', minor', fudge factor (negative = easier to see)
    public static class MessierData
    {
        private static readonly string[] Rows =
        {
            "1,SNR,8.4,6,4,0",
            "2,GC,6.5,16,16,0",
            "3,GC,6.2,18,18,0",
            "4,GC,5.6,26,26,0.3",
            "5,GC,5.7,23,23,0",
            "6,OC,4.2,25,25,0",
            "7,OC,3.3,80,80,0",
            "8,EN,6.0,90,40,-3.5",
            "9,GC,7.7,9,9,0",
            "10,GC,6.6,20,20,0",
            "11,OC,6.3,14,14,0",
            "12,GC,6.7,16,16,0",
            "13,GC,5.8,20,20,0",
            "14,GC,7.6,11,11,0",
            "15,GC,6.2,12,12,-0.5",
            "16,OC,6.0,7,7,0",
            "17,EN,6.0,11,11,-0.5",
            "18,OC,6.9,9,9,0",
            "19,GC,6.8,14,14,0",
            "20,EN,6.3,28,28,0",
            "21,OC,5.9,13,13,0",
            "22,GC,5.1,32,32,0",
            "23,OC,5.5,27,27,0",
            "24,OC,4.6,90,40,0",
            "25,OC,4.6,32,32,0",
            "26,OC,8.0,15,15,0",
            "27,PN,7.4,8,5.7,0",
            "28,GC,6.8,11,11,0",
            "29,OC,6.6,10,10,0",
            "30,GC,7.2,12,12,0",
            "31,G,3.4,190,60,-2.0",
            "32,G,8.1,8.5,6.5,-1.5",
            "33,G,5.7,70,42,0",
            "34,OC,5.5,35,35,0",
            "35,OC,5.3,28,28,0",
            "36,OC,6.3,12,12,0",
            "37,OC,6.2,24,24,0",
            "38,OC,7.4,21,21,0",
            "39,OC,4.6,32,32,0",
            "40,DS,8.4,0.8,0.8,0",
            "41,OC,4.5,38,38,0",
            "42,EN,4.0,85,60,-3.4",
            "43,EN,9.0,20,15,-4.0",
            "44,OC,3.1,95,95,0",
            "45,OC,1.6,110,110,0",
            "46,OC,6.1,27,27,0",
            "47,OC,4.4,30,30,0",
            "48,OC,5.8,54,54,0",
            "49,G,8.4,10,8,0",
            "50,OC,5.9,15,15,0",
            "51,G,8.4,11,7,0",
            "52,OC,6.9,13,13,0",
            "53,GC,7.6,13,13,0",
            "54,GC,7.6,12,12,-0.5",
            "55,GC,6.3,19,19,0.5",
            "56,GC,8.3,8.8,8.8,0",
            "57,PN,8.8,1.4,1.0,0",
            "58,G,9.7,5.9,4.7,0",
            "59,G,9.6,5.4,3.7,0",
            "60,G,8.8,7.4,6,0",
            "61,G,9.7,6.5,5.8,0",
            "62,GC,6.5,15,15,-0.3",
            "63,G,8.6,12.6,7.2,0",
            "64,G,8.5,10,5,-0.8",
            "65,G,9.3,9.8,2.9,0",
            "66,G,8.9,9.1,4.2,0",
            "67,OC,6.9,30,30,0",
            "68,GC,7.3,11,11,0",
            "69,GC,7.6,10,10,0",
            "70,GC,7.9,8,8,0",
            "71,GC,8.2,7,7,0",
            "72,GC,9.2,6.6,6.6,0",
            "73,OC,9.0,2.8,2.8,0",
            "74,G,9.4,10.5,9.5,0",
            "75,GC,8.5,6.8,6.8,0",
            "76,PN,10.1,2.7,1.8,0.4",
            "77,G,8.9,7.1,6,-1.0",
            "78,RN,8.3,8,6,0",
            "79,GC,7.7,9.6,9.6,0",
            "80,GC,7.3,10,10,-0.5",
            "81,G,6.9,27,14,-0.5",
            "82,G,8.4,11,4.3,-0.5",
            "83,G,7.5,12.9,11.5,0",
            "84,G,9.1,6.5,5.6,0",
            "85,G,9.1,7.1,5.2,0",
            "86,G,8.9,8.9,5.8,0",
            "87,G,8.6,8.3,6.6,0",
            "88,G,9.6,6.9,3.7,0",
            "89,G,9.8,5.1,4.7,0",
            "90,G,9.5,9.5,4.4,0",
            "91,G,10.2,5.4,4.4,0",
            "92,GC,6.5,14,14,-0.3",
            "93,OC,6.0,22,22,0",
            "94,G,8.2,11.2,9.1,-1.5",
            "95,G,9.7,7.4,5,0",
            "96,G,9.2,7.6,5.2,0",
            "97,PN,9.9,3.4,3.4,0",
            "98,G,10.1,9.8,2.8,0",
            "99,G,9.9,5.4,4.8,0",
            "100,G,9.3,7.4,6.3,0",
            "101,G,7.9,28.8,26.9,0.4",
            "102,G,9.9,6.6,3.2,0",
            "103,OC,7.4,6,6,0",
            "104,G,8.0,8.7,3.5,-1.0",
            "105,G,9.3,5.4,4.8,0",
            "106,G,8.4,18.6,7.2,0",
            "107,GC,7.9,13,13,0",
            "108,G,10.0,8.7,2.2,0",
            "109,G,9.8,7.6,4.7,0",
            "110,G,8.5,21.9,10.9,0.3"
        };

        private static Dictionary<int, MessierInfo> _map;

        public static bool TryGet(int messierNumber, out MessierInfo info)
        {
            if (_map == null) Build();
            return _map.TryGetValue(messierNumber, out info);
        }

        private static void Build()
        {
            _map = new Dictionary<int, MessierInfo>();
            foreach (var row in Rows)
            {
                var p = row.Split(',');
                if (p.Length < 6) continue;

                ObjectKind kind = p[1] switch
                {
                    "G" => ObjectKind.Galaxy,
                    "GC" => ObjectKind.GlobularCluster,
                    "OC" => ObjectKind.OpenCluster,
                    "PN" => ObjectKind.PlanetaryNebula,
                    "EN" => ObjectKind.EmissionNebula,
                    "RN" => ObjectKind.ReflectionNebula,
                    "SNR" => ObjectKind.SupernovaRemnant,
                    "DS" => ObjectKind.DoubleStar,
                    _ => ObjectKind.Other
                };

                _map[int.Parse(p[0], CultureInfo.InvariantCulture)] = new MessierInfo
                {
                    Kind = kind,
                    Magnitude = double.Parse(p[2], CultureInfo.InvariantCulture),
                    MajorArcmin = double.Parse(p[3], CultureInfo.InvariantCulture),
                    MinorArcmin = double.Parse(p[4], CultureInfo.InvariantCulture),
                    SbAdjust = double.Parse(p[5], CultureInfo.InvariantCulture)
                };
            }
        }
    }
}
