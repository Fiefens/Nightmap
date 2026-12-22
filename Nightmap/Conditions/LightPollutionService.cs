using System;
using System.IO;

namespace Nightmap
{
    public class SkyBrightness
    {
        public double Sqm { get; set; }
        public int BortleClass { get; set; }
        public bool IsPlaceholder { get; set; }
    }

    //COMPLETELY unused class
    //Was trying to manually calculate light pollution butthat was hard
    //Used to be important for stuff but apparently there's just like a manually updated light pollution map?
    //So used that instead




    public class LightPollutionService
    {
        private const string GridFileName = "LightPollutionGrid.bin";
        private const double PlaceholderSqm = 19.5;

        private LightPollutionGrid _grid;
        private bool _triedLoad;

        public SkyBrightness GetSkyBrightness(double lat, double lon)
        {
            EnsureGridLoaded();

            if (_grid != null && _grid.TryLookup(lat, lon, out double radianceNanoWatts))
            {
                const double naturalSkySqm = 21.6; // ~natural dark-sky background
                double artificialTerm = Math.Log10(Math.Max(radianceNanoWatts, 0) + 1.0);
                double sqm = naturalSkySqm - 1.1 * artificialTerm;
                return new SkyBrightness
                {
                    Sqm = sqm,
                    BortleClass = SqmToBortle(sqm),
                    IsPlaceholder = false
                };
            }

            return new SkyBrightness
            {
                Sqm = PlaceholderSqm,
                BortleClass = SqmToBortle(PlaceholderSqm),
                IsPlaceholder = true
            };
        }

        private void EnsureGridLoaded()
        {
            if (_triedLoad) return;
            _triedLoad = true;

            try
            {
                if (File.Exists(GridFileName))
                    _grid = LightPollutionGrid.LoadFromFile(GridFileName);
            }
            catch
            {
                _grid = null;
            }
        }

        private static int SqmToBortle(double sqm) => sqm switch
        {
            >= 21.85 => 1,
            >= 21.6 => 2,
            >= 21.3 => 3,
            >= 20.8 => 4,
            >= 20.3 => 5,
            >= 19.1 => 6,
            >= 18.5 => 7,
            >= 18.0 => 8,
            _ => 9
        };
    }

    internal class LightPollutionGrid
    {
        private double _minLat, _minLon, _cellSizeDeg;
        private int _rows, _cols;
        private float[] _values;

        public static LightPollutionGrid LoadFromFile(string path)
        {
            using var stream = File.OpenRead(path);
            using var reader = new BinaryReader(stream);

            var grid = new LightPollutionGrid
            {
                _minLat = reader.ReadDouble(),
                _minLon = reader.ReadDouble(),
                _cellSizeDeg = reader.ReadDouble(),
                _rows = reader.ReadInt32(),
                _cols = reader.ReadInt32()
            };

            int count = grid._rows * grid._cols;
            grid._values = new float[count];
            for (int i = 0; i < count; i++)
                grid._values[i] = reader.ReadSingle();

            return grid;
        }

        public bool TryLookup(double lat, double lon, out double radianceNanoWatts)
        {
            radianceNanoWatts = 0;
            if (_values == null || _cellSizeDeg <= 0) return false;

            int row = (int)Math.Round((lat - _minLat) / _cellSizeDeg);
            int col = (int)Math.Round((lon - _minLon) / _cellSizeDeg);

            if (row < 0 || row >= _rows || col < 0 || col >= _cols) return false;

            radianceNanoWatts = _values[row * _cols + col];
            return true;
        }
    }
}
