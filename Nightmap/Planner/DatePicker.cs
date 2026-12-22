using System;
using System.Globalization;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;

namespace Nightmap
{
    //calendar + clock, with a little dot for how bright the moon is that night
    public sealed class DateTimeField
    {
        public DateTime Value;               // local wall-clock time, minutes resolution
        public DateTime ViewMonth;           // first day of the month being shown
        public readonly string Title;

        private static readonly string[] Weekdays = { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };
        private static readonly string[] AmPm = { "AM", "PM" };

        public DateTimeField(string title, DateTime initial)
        {
            Title = title;
            SetValue(initial);
        }

        public void SetValue(DateTime v)
        {
            Value = new DateTime(v.Year, v.Month, v.Day, v.Hour, v.Minute, 0, DateTimeKind.Unspecified);
            ViewMonth = new DateTime(v.Year, v.Month, 1);
        }

        // returns true if the value changed this frame
        public bool Draw(Ui ui, Rectangle r, DateTime todayLocal)
        {
            var g = ui.G;
            var before = Value;
            ui.Panel(r);

            int x = r.X + 16;
            int w = r.Width - 32;
            ui.SectionLabel(Title, new Vector2(x, r.Y + 14));
            string valueText = Value.ToString("ddd, MMM d  h:mm tt", CultureInfo.InvariantCulture);
            g.Text(ui.Big, valueText, new Vector2(x, r.Y + 32));

            int navY = r.Y + 32 + (int)ui.Big.LineHeight + 12;
            DrawMonthNav(ui, x, navY, w);

            int gridY = navY + 60;
            int timeBlock = 40 + 10 + 26;                    // time row + gap + chip row
            int cellH = Math.Max(26, (r.Bottom - 16 - timeBlock - 12 - gridY) / 6);
            DrawDays(ui, x, gridY, w / 7f, cellH, todayLocal);

            int timeY = gridY + cellH * 6 + 12;
            DrawTimeRow(ui, x, timeY, w);
            DrawQuickTimes(ui, x, timeY + 46, w);

            return Value != before;
        }

        private void DrawMonthNav(Ui ui, int x, int y, int w)
        {
            if (ui.GlyphButton(new Rectangle(x, y, 30, 30), Glyph.Left)) ViewMonth = ViewMonth.AddMonths(-1);
            if (ui.GlyphButton(new Rectangle(x + w - 30, y, 30, 30), Glyph.Right)) ViewMonth = ViewMonth.AddMonths(1);

            string month = ViewMonth.ToString("MMMM yyyy", CultureInfo.InvariantCulture);
            ui.G.TextCentered(ui.Body, month, new Rectangle(x + 34, y, w - 68, 30), Palette.Text);

            float cellW = w / 7f;
            for (int i = 0; i < 7; i++)
            {
                var cell = new Rectangle((int)(x + cellW * i), y + 38, (int)cellW, 18);
                ui.G.TextCentered(ui.Small, Weekdays[i], cell, Palette.TextFaint);
            }
        }

        //6 weeks, Sunday first
        private void DrawDays(Ui ui, int x, int y, float cellW, int cellH, DateTime todayLocal)
        {
            var gridStart = ViewMonth.AddDays(-(int)ViewMonth.DayOfWeek);
            for (int i = 0; i < 42; i++)
            {
                int col = i % 7;
                int row = i / 7;
                var cell = new Rectangle((int)(x + cellW * col) + 1, y + row * cellH + 1, (int)cellW - 2, cellH - 2);
                DrawDay(ui, cell, gridStart.AddDays(i), todayLocal);
            }
        }

        private void DrawDay(Ui ui, Rectangle cell, DateTime day, DateTime todayLocal)
        {
            var g = ui.G;
            bool inMonth = day.Month == ViewMonth.Month;
            bool selected = day.Date == Value.Date;
            bool today = day.Date == todayLocal.Date;
            bool hover = ui.Hover(cell);

            if (selected) g.Rect(cell, Palette.White);
            else if (hover) g.Rect(cell, Palette.PanelHi);
            if (today && !selected) g.Outline(cell, Palette.BorderHi);

            var textColor = inMonth ? Palette.Text : Palette.TextFaint;
            if (selected) textColor = Palette.Ink;
            var label = day.Day.ToString(CultureInfo.InvariantCulture);
            var size = ui.Small.Measure(label);
            g.Text(ui.Small, label, new Vector2(cell.X + (cell.Width - size.X) / 2f, cell.Y + 3), textColor);

            //moon brightness dot
            double illum = AstroMath.MoonIllumination(DateTime.SpecifyKind(day.AddHours(22), DateTimeKind.Utc));
            float alpha = (float)(0.18 + 0.82 * illum) * (inMonth ? 1f : 0.45f);
            var dot = new Vector2(cell.X + cell.Width / 2f, cell.Bottom - 6);
            g.Disc(dot, 2.4f, (selected ? Palette.Ink : Palette.White) * alpha);

            if (hover && ui.ClickPending && cell.Contains(ui.PressPos))
            {
                ui.ConsumeClick();
                Value = day.Date + Value.TimeOfDay;
                if (!inMonth) ViewMonth = new DateTime(day.Year, day.Month, 1);
            }
        }

        private void DrawTimeRow(Ui ui, int x, int y, int w)
        {
            int hour12 = Value.Hour % 12;
            if (hour12 == 0) hour12 = 12;

            int nextX = DrawStepper(ui, x, y, hour12.ToString("00"), out int hourDelta, out var hourBox);
            ui.G.TextCentered(ui.Big, ":", new Rectangle(nextX, y, 14, 36), Palette.TextDim);
            DrawStepper(ui, nextX + 14, y, Value.Minute.ToString("00"), out int minDelta, out var minBox);

            if (ui.Hover(hourBox)) hourDelta += ui.WheelConsume();
            if (ui.Hover(minBox)) minDelta += ui.WheelConsume();

            //wraps around without touching the date
            int hour = Wrap(Value.Hour + hourDelta, 24);
            int minute = Wrap(Value.Minute + minDelta * 5, 60);
            Value = Value.Date.AddHours(hour).AddMinutes(minute);

            int pm = Value.Hour >= 12 ? 1 : 0;
            int newPm = ui.Segmented(new Rectangle(x + w - 78, y + 2, 78, 32), AmPm, pm);
            if (newPm != pm) Value = Value.AddHours(newPm == 1 ? 12 : -12);
        }

        private void DrawQuickTimes(Ui ui, int x, int y, int w)
        {
            string[] names = { "6 PM", "9 PM", "Midnight", "3 AM" };
            int[] hours = { 18, 21, 0, 3 };
            int chipW = (w - 3 * 6) / 4;
            for (int i = 0; i < 4; i++)
            {
                var chip = new Rectangle(x + i * (chipW + 6), y, chipW, 26);
                bool selected = Value.Hour == hours[i] && Value.Minute == 0;
                if (ui.Chip(chip, names[i], selected)) Value = Value.Date.AddHours(hours[i]);
            }
        }

        private static int Wrap(int value, int max) => (value % max + max) % max;

        private static int DrawStepper(Ui ui, int x, int y, string text, out int delta, out Rectangle box)
        {
            delta = 0;
            if (ui.GlyphButton(new Rectangle(x, y + 4, 28, 28), Glyph.Minus)) delta = -1;
            box = new Rectangle(x + 28, y, 42, 36);
            ui.G.TextCentered(ui.Big, text, box, Palette.White);
            if (ui.GlyphButton(new Rectangle(x + 70, y + 4, 28, 28), Glyph.Plus)) delta = +1;
            return x + 98;
        }
    }

    //two calendars and some shortcuts
    public sealed class WindowPicker
    {
        public readonly DateTimeField Start;
        public readonly DateTimeField End;

        private volatile bool _nightBusy;
        private volatile bool _nightDone;
        private (DateTime Start, DateTime End)? _nightResult;
        private string _note = "";

        public WindowPicker(DateTime nowLocal)
        {
            var (s, e) = TonightWindow(nowLocal);
            Start = new DateTimeField("Start", s);
            End = new DateTimeField("End", e);
        }

        public void SetWindow(DateTime start, DateTime end)
        {
            Start.SetValue(start);
            End.SetValue(end);
        }

        public TimeSpan Duration => End.Value - Start.Value;

        public bool IsValid(out string error)
        {
            error = null;
            if (End.Value <= Start.Value)
            {
                error = "The end has to be after the start.";
                return false;
            }
            if (Duration.TotalHours > SessionWindow.MaxWindowHours)
            {
                error = $"Keep the window under {SessionWindow.MaxWindowHours} hours.";
                return false;
            }
            return true;
        }

        //at 1 AM "tonight" still means last night
        private static DateTime NightBaseDate(DateTime nowLocal) =>
            nowLocal.Hour < 5 ? nowLocal.Date.AddDays(-1) : nowLocal.Date;

        private static (DateTime, DateTime) TonightWindow(DateTime nowLocal)
        {
            var baseDate = NightBaseDate(nowLocal);
            var start = baseDate.AddHours(21);
            var end = baseDate.AddDays(1).AddHours(0);
            if (nowLocal > start)
            {
                //round up to the next quarter hour
                int add = (15 - nowLocal.Minute % 15) % 15;
                start = nowLocal.Date.AddHours(nowLocal.Hour).AddMinutes(nowLocal.Minute + add);
            }
            if (end <= start.AddMinutes(30)) end = start.AddHours(3);
            return (start, end);
        }

        //slow, so it gets its own thread
        private void StartNightSearch(NightmapApp app)
        {
            _nightBusy = true;
            _note = "";

            var date = Start.Value.Date;
            if (Start.Value.Hour < 12) date = date.AddDays(-1);

            Task.Run(() =>
            {
                try { _nightResult = app.FindNightWindow(date); }
                catch { _nightResult = null; }
                _nightBusy = false;
                _nightDone = true;
            });
        }

        public void Draw(Ui ui, Rectangle r, NightmapApp app)
        {
            var g = ui.G;
            var now = app.LocalNow;

            //dusk to dawn search finished
            if (_nightDone)
            {
                _nightDone = false;
                if (_nightResult.HasValue)
                {
                    SetWindow(_nightResult.Value.Start, _nightResult.Value.End);
                    _note = "Dusk to dawn applied.";
                }
                else
                {
                    _note = "No full darkness found for that date.";
                }
            }

            //presets row
            int x = r.X;
            g.Text(ui.Small, "PRESETS", new Vector2(x, r.Y + 11), Palette.TextDim);
            x += 78;
            if (ui.Button(new Rectangle(x, r.Y, 110, 32), "Tonight", BtnKind.Normal, true, ui.Small))
            {
                var (s, e) = TonightWindow(now);
                SetWindow(s, e);
                _note = "";
            }
            x += 118;
            if (ui.Button(new Rectangle(x, r.Y, 140, 32), "Tomorrow night", BtnKind.Normal, true, ui.Small))
            {
                var b = NightBaseDate(now).AddDays(1);
                SetWindow(b.AddHours(21), b.AddDays(1).AddHours(2));
                _note = "";
            }
            x += 148;
            string nightText = _nightBusy ? "Working..." : "Dusk to dawn";
            bool canSearch = !_nightBusy && app.Ready;
            if (ui.Button(new Rectangle(x, r.Y, 150, 32), nightText, BtnKind.Normal, canSearch, ui.Small))
                StartNightSearch(app);
            x += 162;
            if (_note.Length > 0) g.Text(ui.Small, _note, new Vector2(x, r.Y + 10), Palette.TextDim);

            //the two calendars
            int top = r.Y + 44;
            int gap = 16;
            int w = (r.Width - gap) / 2;
            var left = new Rectangle(r.X, top, w, r.Bottom - top);
            var right = new Rectangle(r.X + w + gap, top, w, r.Bottom - top);

            var oldStart = Start.Value;
            if (Start.Draw(ui, left, now))
            {
                //drag the end along with it
                End.SetValue(End.Value + (Start.Value - oldStart));
            }
            End.Draw(ui, right, now);
        }
    }
}
