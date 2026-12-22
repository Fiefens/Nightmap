using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Microsoft.Xna.Framework;

namespace Nightmap
{
    public sealed class MapStar
    {
        public float Ra, Dec;       // degrees
        public float Mag;
        public int Hip;
        public string Name;         // proper name or null
        public Color Tint;
    }

    //background stars + constellation lines, purely to look nice
    public sealed class SkyMapData
    {
        public const float FaintestMag = 5.6f;

        public readonly List<MapStar> Stars = new();
        public readonly List<(int A, int B)> Lines = new();     // indices into Stars

        public static SkyMapData Load(string hygPath, string constellationPath)
        {
            var data = new SkyMapData();
            if (!File.Exists(hygPath)) return data;

            var segments = LoadSegments(constellationPath);
            var neededHr = new HashSet<int>();
            foreach (var (a, b) in segments)
            {
                neededHr.Add(a);
                neededHr.Add(b);
            }

            var hrToIndex = data.LoadStars(hygPath, neededHr);

            foreach (var (a, b) in segments)
            {
                if (!hrToIndex.TryGetValue(a, out int indexA)) continue;
                if (!hrToIndex.TryGetValue(b, out int indexB)) continue;
                data.Lines.Add((indexA, indexB));
            }

            return data;
        }

        //each row is one long line through a bunch of stars (HR numbers, NOT Hipparcos)
        private static List<(int, int)> LoadSegments(string path)
        {
            var segments = new List<(int, int)>();
            var seen = new HashSet<(int, int)>();
            if (!File.Exists(path)) return segments;

            foreach (var line in File.ReadLines(path).Skip(1))
            {
                var parts = line.Split(',');
                if (parts.Length < 4) continue;

                var ids = new List<int>();
                foreach (var part in parts.Skip(2))
                    if (TryInt(part.Trim(), out int id)) ids.Add(id);

                for (int i = 0; i + 1 < ids.Count; i++)
                {
                    int a = ids[i];
                    int b = ids[i + 1];
                    if (a == b) continue;

                    //lines double back on themselves, only keep each piece once
                    var key = (Math.Min(a, b), Math.Max(a, b));
                    if (seen.Add(key)) segments.Add((a, b));
                }
            }

            return segments;
        }

        //gives back where each HR number ended up in the star list
        private Dictionary<int, int> LoadStars(string path, HashSet<int> neededHr)
        {
            var hrToIndex = new Dictionary<int, int>();

            foreach (var line in File.ReadLines(path).Skip(1))
            {
                var p = line.Split(',');
                if (p.Length < 17) continue;

                TryInt(p[1], out int hip);
                bool hasHr = TryInt(p[3], out int hr);
                if (hip == 0 && !hasHr) continue;            // the Sun row etc.

                if (!TryDouble(p[13], out double mag)) continue;
                bool needed = hasHr && neededHr.Contains(hr);
                if (mag > FaintestMag && !needed) continue;

                if (!TryDouble(p[7], out double raHours)) continue;
                if (!TryDouble(p[8], out double dec)) continue;
                TryDouble(p[16], out double colorIndex);

                string name = p[6].Trim().Trim('"');
                if (hasHr) hrToIndex[hr] = Stars.Count;
                Stars.Add(new MapStar
                {
                    Ra = (float)(raHours * 15.0),
                    Dec = (float)dec,
                    Mag = (float)mag,
                    Hip = hip,
                    Name = name.Length == 0 ? null : name,
                    Tint = TintFor(colorIndex)
                });
            }

            return hrToIndex;
        }

        private static bool TryInt(string s, out int value) =>
            int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        private static bool TryDouble(string s, out double value) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out value);

        //blue-ish for hot stars, orange-ish for cold ones
        private static Color TintFor(double ci)
        {
            if (ci < 0.0) return new Color(205, 220, 255);
            if (ci < 0.4) return new Color(228, 234, 248);
            if (ci < 0.8) return new Color(244, 242, 236);
            if (ci < 1.3) return new Color(255, 232, 205);
            return new Color(255, 214, 184);
        }
    }
}
