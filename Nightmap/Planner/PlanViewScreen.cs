using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Nightmap
{
    //the actual plan. sky on the left, stops on the right
    public sealed class PlanViewScreen : Screen
    {
        private const int RowH = 62;

        private readonly PlanJob _job;
        private readonly int _startIndex;
        private readonly List<PlanStepView> _views = new();
        private SkyView _sky;
        private int _idx = -1;
        private float _scroll;
        private bool _scrollToSelected;

        public override float StarIntensity => 0f;

        public PlanViewScreen(PlanJob job, int startIndex) { _job = job; _startIndex = startIndex; }

        private ObservationPlan Plan => _job.Plan;

        public override void OnEnter()
        {
            _sky = new SkyView(App) { TelescopeFovDeg = _job.Telescope?.WidestTrueFovDeg ?? 0 };
            var loc = App.State.Location;

            //do all the planet math up front so it doesn't stutter later
            foreach (var stop in Plan.Stops)
            {
                List<SkyObject> bodies = null;
                try { bodies = App.Ephemeris.ComputePositions(stop.StartUtc, loc); }
                catch { bodies = App.State.SkyObjects; }

                _views.Add(MakeView(stop, bodies));
            }
            Go(Math.Clamp(_startIndex, 0, Math.Max(0, _views.Count - 1)), true);
        }

        private static PlanStepView MakeView(RouteStop stop, List<SkyObject> bodies)
        {
            var v = new PlanStepView { Utc = stop.StartUtc, Bodies = bodies };

            var target = stop.Target;
            if (target != null)
            {
                v.TargetRa = target.RA;
                v.TargetDec = target.Dec;
                v.TargetCatalogId = target.CatalogId;
                v.TargetLabel = target.HasCommonName ? $"{target.CatalogId}  {target.CommonName}" : target.CatalogId;
            }
            else
            {
                v.TargetBodyName = stop.DisplayName;
                v.TargetLabel = stop.DisplayName;
            }

            if (stop.Hop != null)
            {
                v.AnchorRa = stop.Hop.Anchor.RA;
                v.AnchorDec = stop.Hop.Anchor.Dec;
                v.AnchorLabel = stop.Hop.Anchor.Name;
                v.HopText = $"{stop.Hop.DistanceDeg:F1} deg {stop.Hop.Direction}";
            }
            return v;
        }

        private void Go(int i, bool instant = false)
        {
            if (_views.Count == 0) return;
            i = Math.Clamp(i, 0, _views.Count - 1);
            if (i == _idx && !instant) return;
            _idx = i;
            _sky.SetStep(_views[i], instant);
            _scrollToSelected = true;
        }

        public override void Update(float dt) => _sky?.Update(dt);

        public override void Draw(Rectangle view)
        {
            if (_views.Count == 0)
            {
                G.TextCentered(Ui.Body, "This plan has no stops.", view, Palette.TextDim);
                if (Ui.Button(new Rectangle(view.Width / 2 - 60, view.Height / 2 + 30, 120, 38), "Back")) Nav.Pop();
                return;
            }

            int panelW = (int)MathHelper.Clamp(view.Width * 0.30f, 370f, 450f);
            var panel = new Rectangle(view.Width - panelW, 0, panelW, view.Height);
            var map = new Rectangle(12, 12, view.Width - panelW - 24, view.Height - 24);

            //keyboard
            if (Ui.KeyPressed(Keys.Right) || Ui.KeyPressed(Keys.D) || Ui.KeyPressed(Keys.Down)) Go(_idx + 1);
            if (Ui.KeyPressed(Keys.Left) || Ui.KeyPressed(Keys.A) || Ui.KeyPressed(Keys.Up)) Go(_idx - 1);
            if (Ui.KeyPressed(Keys.Home)) Go(0);
            if (Ui.KeyPressed(Keys.End)) Go(_views.Count - 1);
            if (Ui.KeyPressed(Keys.Tab) || Ui.KeyPressed(Keys.F)) _sky.ToggleMode();
            if (Ui.KeyPressed(Keys.Escape)) Nav.Pop();

            if (_sky.FocusMode && map.Contains(Ui.Mouse) && Ui.Wheel != 0) _sky.Zoom(Ui.WheelConsume());

            _sky.Draw(Ui, map);
            DrawMapHud(map);
            DrawPanel(panel);
        }

        //map overlays

        private void DrawMapHud(Rectangle map)
        {
            DrawClock(map);
            DrawToggles(map);

            var bar = new Rectangle(map.X + 16, map.Bottom - 16 - 88, map.Width - 32, 88);
            G.Rect(bar, Palette.Panel * 0.94f);
            G.Outline(bar, Palette.Border);
            G.Corners(bar, Palette.BorderHi, 7);

            var stop = Plan.Stops[_idx];
            int half = bar.Width / 2;
            DrawTargetInfo(bar, half - 40, stop);
            DrawAnchorInfo(bar, bar.X + half, half - 40, stop);
        }

        private void DrawClock(Rectangle map)
        {
            var clock = new Rectangle(map.X + 16, map.Y + 16, 190, 58);
            G.Rect(clock, Palette.Panel * 0.9f);
            G.Outline(clock, Palette.Border);
            G.Corners(clock, Palette.BorderHi, 6);

            var local = TimeZoneInfo.ConvertTimeFromUtc(_sky.CurrentUtc, _job.Tz ?? TimeZoneInfo.Utc);
            string time = local.ToString("h:mm tt", CultureInfo.InvariantCulture);
            G.Text(Ui.Small, "SKY TIME", new Vector2(clock.X + 14, clock.Y + 9), Palette.TextDim);
            G.Text(Ui.Big, time, new Vector2(clock.X + 14, clock.Y + 26), Palette.White);

            string hint = _sky.FocusMode ? "wheel: zoom   tab: dome" : "tab: focus view";
            G.Text(Ui.Small, hint, new Vector2(clock.X + 2, clock.Bottom + 8), Palette.TextFaint);
        }

        private void DrawToggles(Rectangle map)
        {
            int right = map.Right - 16;
            var modeRect = new Rectangle(right - 180, map.Y + 16, 180, 34);
            int mode = Ui.Segmented(modeRect, new[] { "Focus", "Dome" }, _sky.FocusMode ? 0 : 1);
            bool wantsFocus = mode == 0;
            if (wantsFocus != _sky.FocusMode) _sky.ToggleMode();

            //widths + gaps = 268
            int x = right - 268;
            Toggle(ref x, map.Y + 58, 58, "Lines", ref _sky.ShowLines);
            Toggle(ref x, map.Y + 58, 78, "Deep sky", ref _sky.ShowDso);
            Toggle(ref x, map.Y + 58, 52, "Grid", ref _sky.ShowGrid);
            Toggle(ref x, map.Y + 58, 62, "Names", ref _sky.ShowNames);
        }

        private void Toggle(ref int x, int y, int width, string name, ref bool on)
        {
            if (Ui.Chip(new Rectangle(x, y, width, 26), name, on)) on = !on;
            x += width + 6;
        }

        private void DrawTargetInfo(Rectangle bar, int textW, RouteStop stop)
        {
            int x = bar.X + 18;
            G.Rect(new Rectangle(bar.X, bar.Y, 3, bar.Height), Palette.Target);
            G.Text(Ui.Small, "TARGET", new Vector2(x, bar.Y + 10), Palette.Target);
            G.Text(Ui.Body, G.Fit(Ui.Body, stop.DisplayName, textW), new Vector2(x, bar.Y + 28), Palette.White);

            string details = $"alt {stop.AltitudeDeg:F0} deg";
            if (stop.Target != null) details = $"mag {stop.Target.Magnitude:F1}   |   " + details;
            if (stop.WasPinned) details += "   |   requested";
            var detailsPos = new Vector2(x, bar.Y + 30 + Ui.Body.LineHeight);
            G.Text(Ui.Small, G.Fit(Ui.Small, details, textW), detailsPos, Palette.TextDim);
        }

        private void DrawAnchorInfo(Rectangle bar, int left, int textW, RouteStop stop)
        {
            int x = left + 20;
            var titlePos = new Vector2(x, bar.Y + 10);
            var bodyPos = new Vector2(x, bar.Y + 28);
            var stripe = new Rectangle(left + 1, bar.Y, 3, bar.Height);
            G.Rect(new Rectangle(left, bar.Y + 12, 1, bar.Height - 24), Palette.Border);

            if (stop.Hop != null)
            {
                var anchor = stop.Hop.Anchor;
                string name = $"{anchor.Name}   (mag {anchor.Magnitude:F1})";
                string id = stop.Target?.CatalogId ?? stop.DisplayName;
                string hop = $"hop {stop.Hop.DistanceDeg:F1} deg {stop.Hop.Direction} to reach {id}";

                G.Rect(stripe, Palette.Anchor);
                G.Text(Ui.Small, "ANCHOR STAR", titlePos, Palette.Anchor);
                G.Text(Ui.Body, G.Fit(Ui.Body, name, textW), bodyPos, Palette.White);
                var hopPos = new Vector2(x, bar.Y + 30 + Ui.Body.LineHeight);
                G.Text(Ui.Small, G.Fit(Ui.Small, hop, textW), hopPos, Palette.TextDim);
            }
            else if (stop.NeedsHop)
            {
                G.Rect(stripe, Palette.Warn);
                G.Text(Ui.Small, "NO ANCHOR", titlePos, Palette.Warn);
                Ui.DrawWrapped(Ui.Small,
                    "No clean aligned anchor star for this one. Star-hop from the nearest bright star " +
                    "with a chart, or use GOTO.",
                    new Rectangle(x, bar.Y + 30, textW, 50), Palette.TextDim);
            }
            else
            {
                G.Text(Ui.Small, "STAR HOP", titlePos, Palette.TextDim);
                G.Text(Ui.Body, "Not needed for this target", bodyPos, Palette.Text);
            }
        }

        //right panel

        private void DrawPanel(Rectangle p)
        {
            G.Rect(p, Palette.Panel);
            G.Rect(new Rectangle(p.X, 0, 1, p.Height), Palette.Border);
            int x = p.X + 20;
            int w = p.Width - 40;

            DrawPanelHeader(x, w, p.Right - 20);

            int listTop = 84;
            int navTop = p.Bottom - 140;
            DrawStopList(new Rectangle(p.X + 8, listTop, p.Width - 16, navTop - listTop - 10));

            //previous / next
            var prevRect = new Rectangle(x, navTop, 64, 52);
            var nextRect = new Rectangle(p.Right - 84, navTop, 64, 52);
            if (Ui.GlyphButton(prevRect, Glyph.Left, _idx > 0)) Go(_idx - 1);
            if (Ui.GlyphButton(nextRect, Glyph.Right, _idx < _views.Count - 1, true)) Go(_idx + 1);
            var countRect = new Rectangle(x + 64, navTop, w - 128, 52);
            G.TextCentered(Ui.Big, $"{_idx + 1} / {_views.Count}", countRect, Palette.White);

            DrawFooter(x, p.Bottom - 70, w);
        }

        private void DrawPanelHeader(int x, int w, int right)
        {
            Ui.SectionLabel("Observation plan", new Vector2(x, 18));
            string window = $"{_job.StartLocal:ddd MMM d}   {_job.StartLocal:h:mm tt} - {_job.EndLocal:h:mm tt}";
            G.Text(Ui.Body, window, new Vector2(x, 40), Palette.Text);

            var rec = _job.Recommendation;
            if (rec != null)
            {
                string word = rec.Verdict switch
                {
                    GoVerdict.Go => "GO",
                    GoVerdict.Caution => "MAYBE",
                    _ => "NO GO"
                };
                string text = $"{word}  {rec.Percent:F0}%";
                var color = Palette.ForVerdict(rec.Verdict);
                var size = Ui.Small.Measure(text);
                var badge = new Rectangle((int)(right - size.X - 20), 16, (int)size.X + 20, 22);
                G.Outline(badge, color);
                G.TextCentered(Ui.Small, text, badge, color);
            }

            G.Rect(new Rectangle(x, 72, w, 1), Palette.Border);
        }

        private void DrawStopList(Rectangle list)
        {
            float contentH = _views.Count * RowH + 8;
            if (_scrollToSelected) ScrollToSelected(list.Height);

            Ui.BeginScroll("planlist", list, contentH, ref _scroll);
            for (int i = 0; i < Plan.Stops.Count; i++)
            {
                int rowY = (int)(list.Y + 4 + i * RowH - _scroll);
                var row = new Rectangle(list.X + 6, rowY, list.Width - 22, RowH - 6);
                if (row.Bottom < list.Y - 4 || row.Y > list.Bottom + 4) continue;

                bool hover = Ui.Hover(row) && list.Contains(Ui.Mouse);
                DrawStopRow(row, i, hover);

                if (hover && Ui.ClickPending && row.Contains(Ui.PressPos))
                {
                    Ui.ConsumeClick();
                    Go(i);
                }
            }
            Ui.EndScroll("planlist", list, contentH, ref _scroll);
        }

        private void ScrollToSelected(int listHeight)
        {
            float top = _idx * RowH;
            float bottom = top + RowH + 8;
            if (top < _scroll) _scroll = top;
            else if (bottom > _scroll + listHeight) _scroll = bottom - listHeight;
            _scrollToSelected = false;
        }

        private void DrawStopRow(Rectangle row, int i, bool hover)
        {
            var stop = Plan.Stops[i];
            bool selected = i == _idx;
            float hoverFade = 0.6f * Ui.Smooth(HashCode.Combine("planrow", i), hover ? 1f : 0f);
            float selectFade = Ui.Smooth(HashCode.Combine("planrowsel", i), selected ? 1f : 0f, 16f);

            //line between the circles
            var circle = new Vector2(row.X + 24, row.Y + row.Height / 2f);
            var near = new Vector2(0, 16);
            var far = new Vector2(0, RowH - 16);
            if (i < Plan.Stops.Count - 1) G.Line(circle + near, circle + far, Palette.Border, 1f);
            if (i > 0) G.Line(circle - near, circle - far, Palette.Border, 1f);

            var card = new Rectangle(row.X + 48, row.Y, row.Width - 48, row.Height);
            var hoverFill = Color.Lerp(Palette.Panel, Palette.PanelHi, hoverFade);
            G.Rect(card, Color.Lerp(hoverFill, Palette.PanelHi, selectFade));
            G.Outline(card, Color.Lerp(Palette.Border, Palette.BorderHi, Math.Max(hoverFade, selectFade)));
            if (selectFade > 0.01f)
                G.Rect(new Rectangle(card.X, card.Y, 3, card.Height), Palette.White * selectFade);

            G.Disc(circle, 15f, selected ? Palette.White : Palette.Panel);
            if (!selected) G.Ring(circle, 15f, Palette.BorderHi, 1.3f);
            var numberRect = new Rectangle((int)circle.X - 15, (int)circle.Y - 15, 30, 30);
            G.TextCentered(Ui.Small, (i + 1).ToString(), numberRect, selected ? Palette.Ink : Palette.TextDim);

            DrawStopText(card, stop, selected);
        }

        private void DrawStopText(Rectangle card, RouteStop stop, bool selected)
        {
            int tagW = stop.HopTag.Length > 0 ? 44 : 0;
            string name = G.Fit(Ui.Body, stop.DisplayName, card.Width - 24 - tagW);
            G.Text(Ui.Body, name, new Vector2(card.X + 14, card.Y + 7), selected ? Palette.White : Palette.Text);

            var tz = _job.Tz ?? TimeZoneInfo.Utc;
            var start = TimeZoneInfo.ConvertTimeFromUtc(stop.StartUtc, tz);
            var end = TimeZoneInfo.ConvertTimeFromUtc(stop.EndUtc, tz);
            string details = $"{start:h:mm}-{end:h:mm tt}   alt {stop.AltitudeDeg:F0}";
            if (stop.Target != null) details += $"   mag {stop.Target.Magnitude:F1}";
            var detailsPos = new Vector2(card.X + 14, card.Y + 9 + Ui.Body.LineHeight);
            G.Text(Ui.Small, G.Fit(Ui.Small, details, card.Width - 28), detailsPos, Palette.TextDim);

            var tagColor = stop.Hop != null ? Palette.Anchor : Palette.Warn;
            G.TextRight(Ui.Small, stop.HopTag, card.Right - 12, card.Y + 9, tagColor);
            if (stop.WasPinned)
                G.Sparkle(new Vector2(card.Right - 16, card.Bottom - 14), 4f, Palette.Target, 1.3f);
        }

        private void DrawFooter(int x, int y, int w)
        {
            if (Ui.Button(new Rectangle(x, y, 96, 40), "Back", BtnKind.Normal, true, null, Glyph.Left)) Nav.Pop();

            bool logged = _job.SessionLogged;
            string logText = logged ? "Session logged" : "Log session as done";
            Glyph? logGlyph = logged ? Glyph.Check : null;
            var logRect = new Rectangle(x + 108, y, w - 160, 40);
            if (Ui.Button(logRect, logText, BtnKind.Normal, !logged, Ui.Small, logGlyph))
            {
                App.ConfirmSession(_job);
                Ui.Toast("Logged. These targets will be deprioritized for a while.");
            }

            if (Ui.GlyphButton(new Rectangle(x + w - 40, y, 40, 40), Glyph.Home)) Nav.Home();
        }
    }
}
