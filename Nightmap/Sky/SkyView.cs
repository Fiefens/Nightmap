using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Nightmap
{
    //everything the sky needs to know about one stop
    public sealed class PlanStepView
    {
        public DateTime Utc;
        public List<SkyObject> Bodies;               // sun/moon/planets at this step's time

        public string TargetLabel;                   // "M42 Great Orion Nebula" / "Saturn"
        public double? TargetRa, TargetDec;          // null for sun/moon/planets
        public string TargetBodyName;

        public string AnchorLabel;                   // null when this stop has no anchor
        public double? AnchorRa, AnchorDec;
        public string HopText;                       // "3.2 deg east"

        public string TargetCatalogId;               // so it doesn't get drawn twice
    }


    public sealed class SkyView
    {
        private readonly NightmapApp _app;

        public bool FocusMode = true;
        public bool ShowLines = true, ShowDso = true, ShowGrid = true, ShowNames = true;
        public float ZoomMul = 1f;
        public double TelescopeFovDeg;                // eyepiece circle

        private const float GlideSeconds = 1.6f;

        private enum BodyKind { Planet, Sun, Moon }

        private struct BodyPos
        {
            public string Name;
            public BodyKind Kind;
            public double Ra, Dec, Phase;
            public Color Col;
        }

        //where the camera and everything else is at one moment
        private sealed class Snap
        {
            public double Ticks, CamRa, CamDec, FovDeg;
            public BodyPos[] Bodies;
        }

        private PlanStepView _step, _prevStep;
        private Snap _from, _to;
        private float _t = 1f;

        // current (possibly mid-glide) values
        private double _curTicks, _curRa, _curDec, _curFov = 40;
        private BodyPos[] _curBodies = Array.Empty<BodyPos>();
        private float _s = 1f;                         // eased glide progress
        private float _modeFade = 1f;

        private readonly List<Rectangle> _labels = new();

        public DateTime CurrentUtc => new DateTime((long)_curTicks, DateTimeKind.Utc);

        public SkyView(NightmapApp app) { _app = app; }

        //stepping

        public void SetStep(PlanStepView step, bool instant)
        {
            var snap = MakeSnap(step);
            if (_step == null || instant)
            {
                _from = _to = snap;
                _prevStep = null;
                _t = 1f;
            }
            else
            {
                _from = CurrentSnap();
                _to = snap;
                _prevStep = _step;
                _t = 0f;
            }
            _step = step;
            Apply();
        }

        public void ToggleMode()
        {
            FocusMode = !FocusMode;
            _modeFade = 0f;
        }

        public void Zoom(int notches)
        {
            if (notches == 0) return;
            ZoomMul = MathHelper.Clamp(ZoomMul * (float)Math.Pow(1.18, notches), 0.45f, 6f);
        }

        public void Update(float dt)
        {
            if (_t < 1f) _t = Math.Min(1f, _t + dt / GlideSeconds);
            _modeFade = Math.Min(1f, _modeFade + dt * 5f);
            Apply();
        }

        private Snap MakeSnap(PlanStepView step)
        {
            var bodies = ToBodies(step.Bodies);
            ResolveTarget(step, bodies, out double tRa, out double tDec);

            double camRa = tRa, camDec = tDec, fov = 28.0;
            if (step.AnchorRa.HasValue)
            {
                double sep = AstroMath.SeparationDeg(step.AnchorRa.Value, step.AnchorDec.Value, tRa, tDec);
                (camRa, camDec) = AstroMath.Between(step.AnchorRa.Value, step.AnchorDec.Value, tRa, tDec, 0.5);
                fov = MathHelper.Clamp((float)(sep * 2.4), 12f, 90f);
            }
            return new Snap { Ticks = step.Utc.Ticks, CamRa = camRa, CamDec = camDec, FovDeg = fov, Bodies = bodies };
        }

        private Snap CurrentSnap() => new Snap
        {
            Ticks = _curTicks,
            CamRa = _curRa,
            CamDec = _curDec,
            FovDeg = _curFov,
            Bodies = _curBodies
        };

        private void Apply()
        {
            if (_to == null) return;
            _s = _t * _t * _t * (_t * (_t * 6f - 15f) + 10f);
            if (_t >= 1f)
            {
                _curTicks = _to.Ticks;
                _curRa = _to.CamRa;
                _curDec = _to.CamDec;
                _curFov = _to.FovDeg;
                _curBodies = _to.Bodies;
                return;
            }

            _curTicks = _from.Ticks + (_to.Ticks - _from.Ticks) * _s;
            (_curRa, _curDec) = AstroMath.Between(_from.CamRa, _from.CamDec, _to.CamRa, _to.CamDec, _s);

            //zoom on a log scale, looks smoother
            double fromLog = Math.Log(_from.FovDeg);
            double toLog = Math.Log(_to.FovDeg);
            _curFov = Math.Exp(fromLog + (toLog - fromLog) * _s);

            int n = _to.Bodies.Length;
            if (_curBodies.Length != n) _curBodies = new BodyPos[n];
            for (int i = 0; i < n; i++)
            {
                var b = _to.Bodies[i];
                bool sameBody = i < _from.Bodies.Length && _from.Bodies[i].Name == b.Name;
                if (sameBody)
                {
                    var old = _from.Bodies[i];
                    (b.Ra, b.Dec) = AstroMath.Between(old.Ra, old.Dec, b.Ra, b.Dec, _s);
                }
                _curBodies[i] = b;
            }
        }

        private static BodyPos[] ToBodies(List<SkyObject> list)
        {
            if (list == null) return Array.Empty<BodyPos>();
            var res = new BodyPos[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                var o = list[i];
                var b = new BodyPos { Name = o.Name, Ra = o.RA, Dec = o.Dec, Col = Color.White };
                if (o is Sun)
                {
                    b.Kind = BodyKind.Sun;
                }
                else if (o is Moon m)
                {
                    b.Kind = BodyKind.Moon;
                    b.Phase = m.Phase;
                }
                else if (o is Planet p)
                {
                    //grey the planets down a bit so they match
                    var real = new Color(p.Color.R, p.Color.G, p.Color.B);
                    b.Col = Color.Lerp(real, new Color(235, 235, 240), 0.5f);
                }
                res[i] = b;
            }
            return res;
        }

        private static void ResolveTarget(PlanStepView step, BodyPos[] bodies, out double ra, out double dec)
        {
            ra = step.TargetRa ?? 0;
            dec = step.TargetDec ?? 0;
            if (step.TargetRa.HasValue || step.TargetBodyName == null) return;

            foreach (var b in bodies)
            {
                if (!string.Equals(b.Name, step.TargetBodyName, StringComparison.OrdinalIgnoreCase)) continue;

                ra = b.Ra;
                dec = b.Dec;
                return;
            }
        }

        //camera

        private struct Cam
        {
            public Vector3 F, U, R;         // forward, up, right
            public Vector2 C;
            public float K;                 // pixels per radian
            public bool Dome;

            public Vector2 Project(Vector3 v)
            {
                float c = Vector3.Dot(v, F);
                if (c > 0.9999995f) return C;
                float theta = (float)Math.Acos(Math.Max(-1f, c));
                float perp = (float)Math.Sqrt(Math.Max(1e-12f, 1f - c * c));
                var offset = new Vector2(Vector3.Dot(v, R), -Vector3.Dot(v, U));
                return C + offset * (theta / perp * K);
            }
        }

        private Cam MakeCam(SkyFrame frame, Rectangle b, out float pxPerDeg, out float domeRadius)
        {
            var cam = new Cam
            {
                C = new Vector2(b.X + b.Width / 2f, b.Y + b.Height / 2f),
                Dome = !FocusMode
            };
            domeRadius = Math.Min(b.Width, b.Height) / 2f - 36f;

            if (!FocusMode)
            {
                //flat on your back, looking straight up
                cam.F = new Vector3(0, 0, 1);
                cam.U = new Vector3(0, 1, 0);
                cam.R = new Vector3(-1, 0, 0);
                cam.K = domeRadius / (MathHelper.Pi / 2f);
                pxPerDeg = cam.K * MathHelper.Pi / 180f;
                return cam;
            }

            cam.F = frame.Dir(_curRa, _curDec);
            var up = new Vector3(0, 0, 1) - cam.F * cam.F.Z;
            if (up.LengthSquared() < 0.0025f) up = new Vector3(0, 1, 0) - cam.F * cam.F.Y;
            up.Normalize();
            cam.U = up;
            cam.R = Vector3.Cross(cam.F, cam.U);
            float fov = (float)_curFov / ZoomMul;
            pxPerDeg = Math.Min(b.Width, b.Height) / fov;
            cam.K = pxPerDeg * 180f / MathHelper.Pi;
            return cam;
        }

        //drawing

        public void Draw(Ui ui, Rectangle b)
        {
            var g = ui.G;
            var loc = _app.State.Location;
            if (loc == null || _to == null)
            {
                g.Rect(b, Palette.BgDeep);
                return;
            }

            _labels.Clear();
            var frame = SkyFrame.Create(CurrentUtc, loc.Latitude, loc.Longitude);

            //0 = night, 1 = day
            float day = Daylight(frame);
            var skyColor = Color.Lerp(new Color(7, 7, 10), new Color(52, 54, 62), day);

            var cam = MakeCam(frame, b, out float pxPerDeg, out float domeR);

            g.Rect(b, Palette.BgDeep);
            g.PushClip(b);
            if (cam.Dome)
            {
                g.Disc(cam.C, domeR, skyColor);
                g.Ring(cam.C, domeR, Palette.BorderHi * 0.8f, 1.5f);
            }
            else g.Rect(b, skyColor);

            _small = ui.Small;
            if (ShowGrid) DrawGrid(g, frame, cam, b, domeR);
            if (ShowLines) DrawConstellations(g, frame, cam, b, day);
            DrawStars(g, frame, cam, b, day, pxPerDeg);
            if (ShowDso) DrawDeepSky(g, ui, frame, cam, b, pxPerDeg);
            DrawBodies(g, ui, frame, cam, b, pxPerDeg);
            if (cam.Dome) DrawCompass(g, ui, cam, domeR);

            //markers go on top of everything
            if (_prevStep != null && _t < 1f)
                DrawStepMarkers(g, ui, frame, cam, _prevStep, 1f - _s, pxPerDeg);

            float stepAlpha = _prevStep != null ? Math.Max(_s, 0.0f) : 1f;
            DrawStepMarkers(g, ui, frame, cam, _step, stepAlpha, pxPerDeg);

            if (_modeFade < 1f) g.Rect(b, Palette.BgDeep * (1f - _modeFade));
            g.PopClip();
            g.Outline(b, Palette.Border);
        }

        private float Daylight(SkyFrame frame)
        {
            float day = 0f;
            foreach (var body in _curBodies)
            {
                if (body.Kind != BodyKind.Sun) continue;

                float sunAlt = SkyFrame.AltitudeDeg(frame.Dir(body.Ra, body.Dec));
                day = MathHelper.Clamp((sunAlt + 18f) / 18f, 0f, 1f);
            }
            return day;
        }

        private static bool Visible(Cam cam, Vector2 p, Rectangle b, int margin = 24)
        {
            bool insideX = p.X > b.X - margin && p.X < b.Right + margin;
            bool insideY = p.Y > b.Y - margin && p.Y < b.Bottom + margin;
            return insideX && insideY;
        }

        //below the horizon: gone in dome view, just dim in focus view
        private static float HorizonFade(Cam cam, Vector3 v)
        {
            if (cam.Dome) return v.Z < 0f ? 0f : Math.Min(1f, v.Z * 14f);
            return v.Z >= 0f ? 1f : Math.Max(0.18f, 1f + v.Z * 5f);
        }

        //grid & horizon

        private void DrawGrid(Gfx g, SkyFrame frame, Cam cam, Rectangle b, float domeR)
        {
            var faint = Palette.BorderHi * (cam.Dome ? 0.22f : 0.16f);

            if (cam.Dome)
            {
                foreach (int alt in new[] { 30, 60 })
                    Curve(g, cam, b, t => SkyFrame.FromAltAz(alt, t), 0, 360, 96, faint, 1f, false);
                for (int az = 0; az < 360; az += 45)
                    Curve(g, cam, b, t => SkyFrame.FromAltAz(t, az), 0, 90, 12, faint, 1f, false);
                return;
            }

            //horizon is thicker and dashed
            var horizon = Palette.BorderHi * 0.55f;
            Curve(g, cam, b, t => SkyFrame.FromAltAz(0, t), 0, 360, 180, horizon, 1.6f, true);
            for (int alt = 10; alt <= 80; alt += 10)
                Curve(g, cam, b, t => SkyFrame.FromAltAz(alt, t), 0, 360, 180, faint, 1f, false);
            for (int az = 0; az < 360; az += 15)
                Curve(g, cam, b, t => SkyFrame.FromAltAz(t, az), -10, 90, 40, faint, 1f, false);

            //N E S W along the horizon
            string[] names = { "N", "NE", "E", "SE", "S", "SW", "W", "NW" };
            for (int i = 0; i < 8; i++)
            {
                var p = cam.Project(SkyFrame.FromAltAz(0, i * 45));
                if (!Visible(cam, p, b, -30)) continue;
                g.Text(_small, names[i], p + new Vector2(-6, 6), Palette.TextDim);
            }
        }

        private UiFont _small;

        private void Curve(Gfx g, Cam cam, Rectangle b, Func<float, Vector3> f, float t0, float t1, int steps,
                           Color color, float thickness, bool dashed)
        {
            var prev = Vector2.Zero;
            bool prevOk = false;
            for (int i = 0; i <= steps; i++)
            {
                var v = f(t0 + (t1 - t0) * i / steps);
                bool ok = !cam.Dome || v.Z >= -0.001f;
                var p = cam.Project(v);
                bool drawThisOne = !dashed || i % 2 == 0;
                if (ok && prevOk && drawThisOne && (p - prev).LengthSquared() < 160000f)
                    g.Line(prev, p, color, thickness);

                prev = p;
                prevOk = ok;
            }
        }

        private void DrawCompass(Gfx g, Ui ui, Cam cam, float domeR)
        {
            string[] names = { "N", "E", "S", "W" };
            for (int i = 0; i < 4; i++)
            {
                var p = cam.Project(SkyFrame.FromAltAz(0, i * 90));
                var dir = p - cam.C;
                if (dir.LengthSquared() < 1f) continue;
                dir.Normalize();
                var size = ui.Body.Measure(names[i]);
                var pos = p + dir * 16f - size / 2f;
                g.Text(ui.Body, names[i], pos, i == 0 ? Palette.White : Palette.TextDim);
                g.Line(p, p + dir * 6f, Palette.BorderHi, 1.5f);
            }
        }

        //stars & constellations

        private void DrawConstellations(Gfx g, SkyFrame frame, Cam cam, Rectangle b, float day)
        {
            var stars = _app.SkyData.Stars;
            if (stars.Count == 0) return;
            float a = 0.34f * (1f - day * 0.85f);
            var col = new Color(128, 134, 150);

            foreach (var (ia, ib) in _app.SkyData.Lines)
            {
                var starA = stars[ia];
                var starB = stars[ib];
                var va = frame.Dir(starA.Ra, starA.Dec);
                var vb = frame.Dir(starB.Ra, starB.Dec);
                float fade = Math.Min(HorizonFade(cam, va), HorizonFade(cam, vb));
                if (fade <= 0.01f) continue;
                var pa = cam.Project(va);
                var pb = cam.Project(vb);
                if (!Visible(cam, pa, b, 80) && !Visible(cam, pb, b, 80)) continue;
                if ((pa - pb).LengthSquared() > 640000f) continue;
                g.Line(pa, pb, col * (a * fade), 1f);
            }
        }

        private void DrawStars(Gfx g, SkyFrame frame, Cam cam, Rectangle b, float day, float pxPerDeg)
        {
            var stars = _app.SkyData.Stars;
            float limit = MathHelper.Lerp(6.3f, 1.0f, day);
            float zoomScale = cam.Dome ? 1f : MathHelper.Clamp(pxPerDeg / 7f, 1f, 1.9f);
            float nameLimit = cam.Dome ? 1.7f : 2.8f + (ZoomMul - 1f);

            foreach (var s in stars)
            {
                float vis = MathHelper.Clamp((limit - s.Mag) / 1.5f, 0f, 1f);
                if (vis <= 0.01f) continue;
                var v = frame.Dir(s.Ra, s.Dec);
                float fade = HorizonFade(cam, v);
                if (fade <= 0.01f) continue;
                var p = cam.Project(v);
                if (!Visible(cam, p, b, 6)) continue;

                float rad = Math.Max(0.55f, (0.55f + (5.8f - s.Mag) * 0.40f) * zoomScale);
                float a = vis * fade;
                if (s.Mag < 1.8f) g.Glow(p, rad * 5f, s.Tint * (0.16f * a));
                g.Disc(p, rad, s.Tint * a);

                if (ShowNames && s.Name != null && s.Mag < nameLimit && fade > 0.5f)
                    Label(g, p, s.Name, Palette.TextDim * (0.9f * a), rad + 4f, false);
            }
        }

        //deep sky objects

        private void DrawDeepSky(Gfx g, Ui ui, SkyFrame frame, Cam cam, Rectangle b, float pxPerDeg)
        {
            var color = new Color(170, 174, 186);
            foreach (var t in _app.State.CatalogTargets)
            {
                if (SkipDso(t)) continue;
                var v = frame.Dir(t.RA, t.Dec);
                float fade = HorizonFade(cam, v);
                if (fade <= 0.01f) continue;
                var p = cam.Project(v);
                if (!Visible(cam, p, b, 20)) continue;

                float sizeDeg = (float)((t.SizeArcmin ?? DefaultSizeArcmin(t.Type)) / 60.0);
                float r = cam.Dome ? 3.6f : MathHelper.Clamp(sizeDeg * pxPerDeg * 0.5f, 4f, 20f);
                DrawDsoGlyph(g, p, r, t.Type, color * (0.7f * fade));

                bool roomForName = pxPerDeg > 9f || t.Magnitude < 7.5;
                if (ShowNames && !cam.Dome && fade > 0.5f && roomForName)
                {
                    string label = t.CatalogId;
                    if (pxPerDeg > 16f && t.HasCommonName) label = $"{t.CatalogId}  {t.CommonName}";
                    Label(g, p, label, color * 0.75f, r + 5f, false);
                }
            }
        }

        private bool SkipDso(CatalogTarget t)
        {
            if (_step?.TargetCatalogId == t.CatalogId) return true;
            return _t < 1f && _prevStep?.TargetCatalogId == t.CatalogId;
        }

        private static double DefaultSizeArcmin(string type) => type?.ToUpperInvariant() switch
        {
            "GC" => 12,
            "OC" => 30,
            "PN" or "PL" => 1.5,
            "DN" or "BN" => 40,
            "S" or "SN" => 30,
            _ => 8
        };

        private static void DrawDsoGlyph(Gfx g, Vector2 p, float r, string type, Color c)
        {
            switch ((type ?? "").ToUpperInvariant())
            {
                //open cluster: ring of dots
                case "OC":
                    for (int k = 0; k < 8; k++)
                        g.Disc(p + Gfx.Direction(k * MathHelper.PiOver4) * r, 0.9f, c);
                    break;
                //globular: circle + cross
                case "GC":
                    g.Ring(p, r, c, 1.2f);
                    g.Sparkle(p, r * 0.8f, c, 1f);
                    break;
                //planetary: ring with a dot and ticks
                case "PN" or "PL":
                    g.Ring(p, r * 0.7f, c, 1.2f);
                    g.Disc(p, 1.1f, c);
                    g.Line(p + new Vector2(-r * 1.4f, 0), p + new Vector2(-r * 0.9f, 0), c, 1f);
                    g.Line(p + new Vector2(r * 0.9f, 0), p + new Vector2(r * 1.4f, 0), c, 1f);
                    break;
                //nebulae and remnants: square
                case "DN" or "BN" or "PX" or "S" or "SN":
                    g.Square(p, r * 0.85f, c, 1.2f);
                    break;
                //galaxies: tilted ellipse
                case "SG" or "IG" or "EG" or "SP" or "SB" or "SX" or "EL" or "IR":
                    g.Ellipse(p, r, r * 0.42f, 0.55f, c);
                    break;
                default:
                    g.Diamond(p, r * 0.7f, c, 1.2f);
                    break;
            }
        }

        //sun, moon, planets

        private void DrawBodies(Gfx g, Ui ui, SkyFrame frame, Cam cam, Rectangle b, float pxPerDeg)
        {
            foreach (var body in _curBodies)
            {
                var v = frame.Dir(body.Ra, body.Dec);
                float fade = HorizonFade(cam, v);
                if (fade <= 0.01f) continue;
                var p = cam.Project(v);
                if (!Visible(cam, p, b, 20)) continue;

                string label = body.Name;
                if (body.Kind == BodyKind.Sun)
                {
                    float r = cam.Dome ? 7f : Math.Max(6f, 0.27f * pxPerDeg);
                    g.Glow(p, r * 5f, new Color(255, 244, 214) * (0.28f * fade));
                    g.Disc(p, r, new Color(255, 248, 232) * fade);
                    Label(g, p, label, Palette.Text * fade, r + 4f, false);
                }
                else if (body.Kind == BodyKind.Moon)
                {
                    float r = cam.Dome ? 6.5f : Math.Max(5.5f, 0.26f * pxPerDeg);
                    float lit = MathHelper.Clamp((float)body.Phase, 0f, 1f);
                    g.Glow(p, r * 4f, Color.White * (0.12f * lit * fade));
                    g.Disc(p, r, new Color(58, 60, 68) * fade);
                    g.Disc(p, r, Color.Lerp(new Color(70, 72, 80), new Color(238, 238, 242), lit) * fade);
                    Label(g, p, $"Moon {lit * 100:F0}%", Palette.Text * fade, r + 4f, false);
                }
                else
                {
                    float r = cam.Dome ? 3.4f : 4.2f;
                    g.Glow(p, r * 4f, body.Col * (0.22f * fade));
                    g.Disc(p, r, body.Col * fade);
                    Label(g, p, label, Palette.TextDim * fade, r + 4f, false);
                }
            }
        }

        //the plan step: anchor, target, dashed hop line

        private void DrawStepMarkers(
            Gfx g, Ui ui, SkyFrame frame, Cam cam, PlanStepView step, float alpha, float pxPerDeg)
        {
            if (step == null || alpha <= 0.01f) return;

            ResolveTarget(step, _curBodies, out double targetRa, out double targetDec);
            var targetDir = frame.Dir(targetRa, targetDec);
            var target = cam.Project(targetDir);
            bool hasTarget = !cam.Dome || targetDir.Z >= 0f;

            Vector2 anchor = default;
            bool hasAnchor = step.AnchorRa.HasValue;
            if (hasAnchor)
            {
                var anchorDir = frame.Dir(step.AnchorRa.Value, step.AnchorDec.Value);
                anchor = cam.Project(anchorDir);
                hasAnchor = !cam.Dome || anchorDir.Z >= 0f;
            }

            float scale = cam.Dome ? 0.72f : 1f;
            float targetR = 13f * scale;
            float anchorR = 10f * scale;

            if (hasTarget && !cam.Dome) DrawEyepiece(g, target, targetR, alpha, pxPerDeg);
            if (hasTarget && hasAnchor) DrawHopLine(g, ui, anchor, anchorR, target, targetR, step.HopText, alpha);
            if (hasAnchor) DrawAnchorMarker(g, anchor, anchorR, step.AnchorLabel, alpha);
            if (hasTarget) DrawTargetMarker(g, ui, target, targetR, step.TargetLabel, alpha);
        }

        private void DrawEyepiece(Gfx g, Vector2 target, float targetR, float alpha, float pxPerDeg)
        {
            if (TelescopeFovDeg <= 0) return;

            float radius = (float)(TelescopeFovDeg / 2.0) * pxPerDeg;
            if (radius <= targetR + 8f || radius >= 900f) return;

            g.Ring(target, radius, Palette.Target * (0.28f * alpha), 1.25f);
            g.Text(_small, $"eyepiece {TelescopeFovDeg:F1} deg",
                target + new Vector2(-30, -radius - 18f), Palette.Target * (0.55f * alpha));
        }

        //dashed line, flowing from the anchor to the target
        private void DrawHopLine(
            Gfx g, Ui ui, Vector2 anchor, float anchorR, Vector2 target, float targetR, string text, float alpha)
        {
            var dir = target - anchor;
            float len = dir.Length();
            if (len <= anchorR + targetR + 6f) return;
            dir /= len;

            var from = anchor + dir * (anchorR + 3f);
            var to = target - dir * (targetR + 3f);
            var color = Color.White * (0.88f * alpha);
            g.Dashed(from, to, color, 9f, 6f, ui.Time * 26f, 1.6f);
            g.Arrowhead(to, dir, 9f, color, 1.6f);

            if (string.IsNullOrEmpty(text) || _small == null) return;

            //distance goes next to the middle of the line
            var sideways = new Vector2(-dir.Y, dir.X);
            var pos = (from + to) / 2f + sideways * 14f - _small.Measure(text) / 2f;
            g.Text(_small, text, pos + Vector2.One, Color.Black * (0.8f * alpha));
            g.Text(_small, text, pos, Palette.White * (0.9f * alpha));
        }

        private void DrawAnchorMarker(Gfx g, Vector2 pos, float r, string label, float alpha)
        {
            var color = Palette.Anchor * alpha;
            g.Glow(pos, r * 4f, Palette.Anchor * (0.22f * alpha));
            g.Diamond(pos, r, color, 1.8f);
            g.Diamond(pos, r * 0.45f, color, 1.4f);
            Label(g, pos, "ANCHOR  " + label, color, r + 6f, true);
        }

        private void DrawTargetMarker(Gfx g, Ui ui, Vector2 pos, float r, string label, float alpha)
        {
            var color = Palette.Target * alpha;
            float pulse = (ui.Time * 0.9f) % 1f;
            g.Ring(pos, r + pulse * 16f, Palette.Target * (alpha * (1f - pulse) * 0.55f), 1.4f);
            g.Glow(pos, r * 4f, Palette.Target * (0.2f * alpha));
            g.Ring(pos, r, color, 1.8f);
            g.Ring(pos, r * 0.38f, color, 1.4f);

            //crosshair ticks
            for (int k = 0; k < 4; k++)
            {
                var d = Gfx.Direction(k * MathHelper.PiOver2);
                g.Line(pos + d * (r + 3f), pos + d * (r + 9f), color, 1.6f);
            }
            Label(g, pos, "TARGET  " + label, color, r + 11f, true);
        }

        //labels (tries not to stack them on top of each other)

        private void Label(Gfx g, Vector2 anchor, string text, Color color, float gap, bool force)
        {
            if (_small == null || string.IsNullOrEmpty(text)) return;
            var size = _small.Measure(text);
            var candidates = new[]
            {
                new Vector2(gap, -size.Y / 2f),
                new Vector2(-gap - size.X, -size.Y / 2f),
                new Vector2(-size.X / 2f, -gap - size.Y),
                new Vector2(-size.X / 2f, gap),
            };

            foreach (var off in candidates)
            {
                int x = (int)(anchor.X + off.X) - 2;
                int y = (int)(anchor.Y + off.Y) - 1;
                var r = new Rectangle(x, y, (int)size.X + 4, (int)size.Y + 2);

                if (!force && _labels.Exists(other => other.Intersects(r))) continue;
                _labels.Add(r);
                var pos = new Vector2(r.X + 2, r.Y + 1);
                g.Text(_small, text, pos + Vector2.One, Color.Black * 0.8f);
                g.Text(_small, text, pos, color);
                return;
            }
        }
    }
}
