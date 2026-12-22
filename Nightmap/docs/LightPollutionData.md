# Light pollution grid data (Phase 4b)

`LightPollutionService` can read a preprocessed, coarse light-pollution raster
at runtime with no GDAL/raster dependency in the C# app. Producing that
raster is a one-time **offline** step outside the C# project, using Python.

If `LightPollutionGrid.bin` isn't present next to the executable,
`LightPollutionService` falls back to a flagged placeholder value (SQM 19.5,
`SkyBrightness.IsPlaceholder = true`) so the rest of the app keeps working.

## 1. Get a source raster

Download one of:
- David Lorenz's precomputed World Atlas raster, or
- A VIIRS annual composite (e.g. from the Colorado School of Mines' Earth
  Observation Group).

## 2. Resample and export with Python

```python
import rasterio
import numpy as np

with rasterio.open("source_raster.tif") as src:
    # Resample down to a coarse grid, e.g. 0.1 x 0.1 degrees, to keep the
    # exported file small (~6MB uncompressed at that resolution).
    data = src.read(1, out_shape=(1800, 3600))  # adjust to your resample target
    transform = src.transform

min_lon, max_lat = transform * (0, 0)
cell_size_deg = 0.1  # must match your resample target above

rows, cols = data.shape
min_lat = max_lat - rows * cell_size_deg

with open("LightPollutionGrid.bin", "wb") as f:
    import struct
    f.write(struct.pack("<ddd", min_lat, min_lon, cell_size_deg))
    f.write(struct.pack("<ii", rows, cols))
    f.write(data.astype("<f4").tobytes())
```

## 3. Binary format

Little-endian, no padding:

| Field         | Type      | Notes                                      |
|---------------|-----------|---------------------------------------------|
| `minLat`      | `double`  | Latitude of row 0                          |
| `minLon`      | `double`  | Longitude of col 0                         |
| `cellSizeDeg` | `double`  | Grid spacing in degrees (same for lat/lon) |
| `rows`        | `int32`   | Number of latitude bands                   |
| `cols`        | `int32`   | Number of longitude bands                  |
| values        | `float32[rows*cols]` | Row-major, radiance in nW/cm²/sr, row 0 = `minLat` |

## 4. Ship it

Drop `LightPollutionGrid.bin` next to `Nightmap.exe` (the `.csproj` already
copies it to the output directory if present — see the `None Include=` entry
for it). No code changes needed; `LightPollutionService` picks it up
automatically on the next run.

## 5. Recalibrate the radiance -> SQM formula

`LightPollutionService.RadianceToSqm` uses an approximate conversion. Once
you have real data flowing through it, compare its output against known
SQM readings for a few sites you can verify (e.g. published Bortle/SQM
values for well-documented dark-sky parks vs. city centers) and adjust the
constants to match.
