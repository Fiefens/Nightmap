using System;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Nightmap
{
    //should you go? + everything you'd be looking at
    public sealed class PlanSummaryScreen : Screen
    {
        private readonly PlanJob _job;
        private float _scroll;
        private float _t;

        public PlanSummaryScreen(PlanJob job) { _job = job; }

        public override void Draw(Rectangle view)
        {
            _t += Ui.Dt;
            string window = $"{_job.StartLocal:ddd MMM d, h:mm tt}  to  {_job.EndLocal:ddd MMM d, h:mm tt}";
            var content = Ui.Header(view, "Your Plan", window, true, out bool back);
            if (back || Ui.KeyPressed(Keys.Escape)) Nav.Pop();

            int pad = 24;
            int leftW = (int)((content.Width - pad * 3) * 0.44f);
            var left = new Rectangle(content.X + pad, content.Y + pad, leftW, content.Height - pad * 2);
            var right = new Rectangle(left.Right + pad, left.Y, content.Right - left.Right - pad * 2, left.Height);

            DrawVerdict(left);
            DrawStops(right);
        }

        private void DrawVerdict(Rectangle r)
        {
            var f = Ui.Panel(r, "Should you go?");
            var rec = _job.Recommendation;
            if (rec == null)
            {
                G.Text(Ui.Body, "No forecast verdict available.", new Vector2(f.X, f.Y + 10), Palette.TextDim);
                return;
            }

            DrawGauge(new Vector2(f.X + 100, f.Y + 104), rec);

            int x = f.X + 224;
            DrawReasons(x, f.Y + 14, f.Right - x, rec);

            if (rec.BetterStartUtc.HasValue && rec.BetterEndUtc.HasValue)
                DrawBetterWindow(new Rectangle(f.X, f.Bottom - 96, f.Width, 96), rec);
        }

        //gauge, gap at the bottom
        private void DrawGauge(Vector2 c, PlanRecommendation rec)
        {
            const float radius = 78f;
            float start = MathHelper.ToRadians(135f);
            float sweep = MathHelper.ToRadians(270f);
            float filled = MathHelper.Clamp((float)rec.Percent / 100f, 0f, 1f);
            var color = Palette.ForVerdict(rec.Verdict);

            //fills up fast then slows down
            float left = 1f - Math.Min(1f, _t / 0.9f);
            float grow = 1f - left * left;

            G.Arc(c, radius, start, start + sweep, Palette.Border, 6f);
            if (filled > 0.005f) G.Arc(c, radius, start, start + sweep * filled * grow, color, 6f);

            for (int i = 0; i <= 10; i++)
            {
                var d = Gfx.Direction(start + sweep * i / 10f);
                float tickEnd = i % 5 == 0 ? 15f : 12f;
                G.Line(c + d * (radius + 9f), c + d * (radius + tickEnd), Palette.TextFaint, 1f);
            }

            string word = rec.Verdict switch
            {
                GoVerdict.Go => "YES",
                GoVerdict.Caution => "MAYBE",
                _ => "NO"
            };
            int cx = (int)c.X;
            int cy = (int)c.Y;
            string percent = $"{rec.Percent * grow:F0}%";
            G.TextCentered(Ui.Title, percent, new Rectangle(cx - 70, cy - 34, 140, 56), Palette.White, 0.85f);
            G.TextCentered(Ui.Body, word, new Rectangle(cx - 60, cy + 24, 120, 24), color);
        }

        private void DrawReasons(int x, int y, int w, PlanRecommendation rec)
        {
            Ui.SectionLabel("What's driving it", new Vector2(x, y));
            y += 24;
            if (rec.Reasons.Count == 0)
            {
                G.Text(Ui.Small, "Conditions look clean.", new Vector2(x, y), Palette.TextDim);
                y += 22;
            }
            foreach (var reason in rec.Reasons.Take(5))
                y = Bullet(x, y, w, reason, Palette.TextDim, Palette.BorderHi);

            var warnings = rec.Warnings.Take(4).ToList();
            if (!rec.HadAnyWeatherData) warnings.Add("No weather data was available for this window.");
            else if (rec.UsedStaleData) warnings.Add("Using the last saved forecast snapshot.");
            if (warnings.Count == 0) return;

            y += 8;
            Ui.SectionLabel("Heads up", new Vector2(x, y));
            y += 24;
            foreach (var warning in warnings)
                y = Bullet(x, y, w, warning, Palette.Warn, Palette.Warn);
        }

        private void DrawBetterWindow(Rectangle card, PlanRecommendation rec)
        {
            var tz = _job.Tz ?? TimeZoneInfo.Utc;
            var start = TimeZoneInfo.ConvertTimeFromUtc(rec.BetterStartUtc.Value, tz);
            var end = TimeZoneInfo.ConvertTimeFromUtc(rec.BetterEndUtc.Value, tz);

            G.Rect(card, Palette.PanelLo);
            G.Outline(card, Palette.Border);
            G.Rect(new Rectangle(card.X, card.Y, 3, card.Height), Palette.Good);

            int x = card.X + 16;
            string title = $"BETTER WINDOW  ({rec.BetterPercent:F0}%)";
            G.Text(Ui.Small, title, new Vector2(x, card.Y + 10), Palette.TextDim);
            string window = $"{start:ddd MMM d, h:mm tt}  to  {end:h:mm tt}";
            G.Text(Ui.Body, window, new Vector2(x, card.Y + 30), Palette.White);

            var button = new Rectangle(x, card.Bottom - 38, 170, 28);
            if (Ui.Button(button, "Use this window", BtnKind.Normal, true, Ui.Small))
            {
                Nav.Find<PlanSetupScreen>()?.UseWindow(start, end);
                Nav.Pop();
            }
        }

        private int Bullet(int x, int y, int w, string text, Color textColor, Color dot)
        {
            G.Rect(new Rectangle(x, y + 6, 5, 5), dot);
            var lines = Ui.Wrap(Ui.Small, text, w - 16);
            foreach (var line in lines.Take(3))
            {
                G.Text(Ui.Small, line, new Vector2(x + 14, y), textColor);
                y += (int)Ui.Small.LineHeight + 2;
            }
            return y + 4;
        }

        private void DrawStops(Rectangle r)
        {
            var plan = _job.Plan;
            string plural = plan.Stops.Count == 1 ? "" : "s";
            var f = Ui.Panel(r, $"{plan.Stops.Count} stop{plural}");

            if (plan.Stops.Count == 0)
            {
                Ui.DrawWrapped(Ui.Body,
                    "No feasible targets for this window. Try a wider window, a weaker star-hop requirement, " +
                    "or check the sky conditions.",
                    new Rectangle(f.X, f.Y + 10, f.Width, 100), Palette.TextDim);
                return;
            }

            var strip = new Rectangle(f.X, f.Y + 4, f.Width, 26);
            DrawTimeline(strip, plan);
            DrawStopList(new Rectangle(f.X, strip.Bottom + 30, f.Width, f.Bottom - strip.Bottom - 30 - 58), plan);

            if (plan.UnresolvedRequiredTokens.Count > 0)
            {
                string missing = "Couldn't resolve: " + string.Join(", ", plan.UnresolvedRequiredTokens);
                G.Text(Ui.Small, G.Fit(Ui.Small, missing, f.Width - 200), new Vector2(f.X, f.Bottom - 50), Palette.Warn);
            }

            var stepRect = new Rectangle(f.Right - 230, f.Bottom - 44, 230, 44);
            bool step = Ui.Button(stepRect, "Step Through Plan", BtnKind.Primary, true, null, Glyph.Right);
            if (step || Ui.KeyPressed(Keys.Enter)) Nav.Push(new PlanViewScreen(_job, 0));
        }

        private void DrawTimeline(Rectangle strip, ObservationPlan plan)
        {
            G.Rect(strip, Palette.PanelLo);
            G.Outline(strip, Palette.Border);

            double total = (plan.WindowEndUtc - plan.WindowStartUtc).TotalMinutes;
            float XFor(DateTime utc) =>
                strip.X + (float)((utc - plan.WindowStartUtc).TotalMinutes / total) * strip.Width;

            for (int i = 0; i < plan.Stops.Count; i++)
            {
                float x0 = XFor(plan.Stops[i].StartUtc);
                float x1 = XFor(plan.Stops[i].EndUtc);
                int width = Math.Max(3, (int)(x1 - x0) - 2);
                var color = i % 2 == 0 ? Palette.BorderHi : Palette.TextFaint;
                G.Rect(new Rectangle((int)x0 + 1, strip.Y + 3, width, strip.Height - 6), color);
            }

            var tz = _job.Tz ?? TimeZoneInfo.Utc;
            string start = $"{TimeZoneInfo.ConvertTimeFromUtc(plan.WindowStartUtc, tz):h:mm tt}";
            string end = $"{TimeZoneInfo.ConvertTimeFromUtc(plan.WindowEndUtc, tz):h:mm tt}";
            G.Text(Ui.Small, start, new Vector2(strip.X, strip.Bottom + 4), Palette.TextFaint);
            G.TextRight(Ui.Small, end, strip.Right, strip.Bottom + 4, Palette.TextFaint);
        }

        private void DrawStopList(Rectangle list, ObservationPlan plan)
        {
            const int rowH = 44;
            float contentH = plan.Stops.Count * rowH;
            Ui.BeginScroll("sumstops", list, contentH, ref _scroll);
            for (int i = 0; i < plan.Stops.Count; i++)
            {
                var row = new Rectangle(list.X, (int)(list.Y + i * rowH - _scroll), list.Width - 14, rowH - 4);
                if (row.Bottom < list.Y || row.Y > list.Bottom) continue;

                bool hover = Ui.Hover(row) && list.Contains(Ui.Mouse);
                DrawStopRow(row, plan.Stops[i], i, hover);

                if (hover && Ui.ClickPending && row.Contains(Ui.PressPos))
                {
                    Ui.ConsumeClick();
                    Nav.Push(new PlanViewScreen(_job, i));
                }
            }
            Ui.EndScroll("sumstops", list, contentH, ref _scroll);
        }

        private void DrawStopRow(Rectangle row, RouteStop stop, int index, bool hover)
        {
            G.Rect(row, hover ? Palette.PanelHi : Palette.PanelLo);
            G.Outline(row, Palette.Border);
            G.Ring(new Vector2(row.X + 22, row.Y + row.Height / 2f), 12f, Palette.BorderHi, 1.3f);
            var numberRect = new Rectangle(row.X + 10, row.Y, 24, row.Height);
            G.TextCentered(Ui.Small, (index + 1).ToString(), numberRect, Palette.Text);

            string name = G.Fit(Ui.Body, stop.DisplayName, row.Width - 190);
            G.Text(Ui.Body, name, new Vector2(row.X + 46, row.Y + 5), Palette.Text);

            var start = TimeZoneInfo.ConvertTimeFromUtc(stop.StartUtc, _job.Tz ?? TimeZoneInfo.Utc);
            string details = $"{start:h:mm tt}   alt {stop.AltitudeDeg:F0} deg";
            if (stop.Target != null) details += $"   mag {stop.Target.Magnitude:F1}";
            G.Text(Ui.Small, details, new Vector2(row.X + 46, row.Y + 6 + Ui.Body.LineHeight), Palette.TextDim);

            float tagY = row.Y + (row.Height - Ui.Small.LineHeight) / 2f;
            G.TextRight(Ui.Small, stop.HopTag, row.Right - 12, tagY, stop.Hop != null ? Palette.Anchor : Palette.Warn);
        }
    }
}
