using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Nightmap
{
    //pick your night and what you want to see
    public sealed class PlanSetupScreen : Screen
    {
        private static readonly string[] Hops = { "Strong", "Average", "Weak", "Very weak", "GOTO" };
        private static readonly string[] Bodies = { "Moon", "Venus", "Mars", "Jupiter", "Saturn", "Uranus" };

        private WindowPicker _picker;
        private int _hop = 1;
        private bool _hopTouched;
        private string _targets = "";
        private readonly HashSet<string> _bodies = new();

        public void UseWindow(DateTime start, DateTime end) => _picker?.SetWindow(start, end);

        public override void OnEnter()
        {
            _picker = new WindowPicker(App.LocalNow);
            if (App.State.Telescope != null) _hop = (int)App.State.Telescope.HopConvenience;
        }

        public override void OnResume()
        {
            //might've switched telescopes, so update unless you picked a level yourself
            if (!_hopTouched && App.State.Telescope != null) _hop = (int)App.State.Telescope.HopConvenience;
        }

        public override void Draw(Rectangle view)
        {
            var content = Ui.Header(view, "Plan a Night", "Choose your window and what you want to see", true, out bool back);
            if (back || Ui.KeyPressed(Keys.Escape)) Nav.Pop();

            int pad = 24;
            int rightW = 390;
            int top = content.Y + pad;
            int height = content.Height - pad * 2;
            var right = new Rectangle(content.Right - pad - rightW, top, rightW, height);
            var left = new Rectangle(content.X + pad, top, right.X - content.X - pad * 2, height);

            _picker.Draw(Ui, left, App);
            DrawOptions(right);
        }

        private void DrawOptions(Rectangle r)
        {
            var f = Ui.Panel(r, "Options");
            int y = f.Y + 2;

            DrawTelescope(f.X, y, f.Width);
            y += 92;

            Ui.SectionLabel("Star-hop convenience tonight", new Vector2(f.X, y));
            int newHop = Ui.Segmented(new Rectangle(f.X, y + 22, f.Width, 34), Hops, _hop);
            if (newHop != _hop)
            {
                _hop = newHop;
                _hopTouched = true;
            }
            y += 72;

            DrawMustSee(f.X, y, f.Width);
            y += 134;

            bool valid = _picker.IsValid(out string error);
            DrawWindowBox(new Rectangle(f.X, y, f.Width, f.Bottom - 52 - y), valid, error);

            bool can = valid && App.State.Telescope != null && App.Ready && !App.PlanBusy;
            var goRect = new Rectangle(f.X, f.Bottom - 44, f.Width, 44);
            if (Ui.Button(goRect, "Generate Plan", BtnKind.Primary, can, null, Glyph.Right))
                Generate();
        }

        private void DrawTelescope(int x, int y, int w)
        {
            Ui.SectionLabel("Telescope", new Vector2(x, y));
            var box = new Rectangle(x, y + 22, w, 54);
            G.Rect(box, Palette.PanelLo);
            G.Outline(box, Palette.Border);

            var scope = App.State.Telescope;
            int textX = box.X + 12;
            if (scope != null)
            {
                string name = G.Fit(Ui.Body, scope.Name, box.Width - 100);
                G.Text(Ui.Body, name, new Vector2(textX, box.Y + 8), Palette.Text);
                var specsPos = new Vector2(textX, box.Y + 10 + Ui.Body.LineHeight);
                G.Text(Ui.Small, NightmapApp.Describe(scope), specsPos, Palette.TextDim);
            }
            else
            {
                G.Text(Ui.Body, "No telescope selected", new Vector2(textX, box.Y + 17), Palette.Warn);
            }

            var button = new Rectangle(box.Right - 82, box.Y + 11, 70, 32);
            if (Ui.Button(button, scope == null ? "Add" : "Change", BtnKind.Normal, true, Ui.Small))
                Nav.Push(new TelescopeScreen());
        }

        private void DrawMustSee(int x, int y, int w)
        {
            Ui.SectionLabel("Must-see targets (optional)", new Vector2(x, y));
            Ui.TextField("plan-targets", new Rectangle(x, y + 22, w, 36), ref _targets,
                "M42, C14, M31 ...", TextFilter.Any, 80);

            int chipW = (w - 2 * 6) / 3;
            for (int i = 0; i < Bodies.Length; i++)
            {
                int col = i % 3;
                int row = i / 3;
                var chip = new Rectangle(x + col * (chipW + 6), y + 66 + row * 30, chipW, 26);
                bool on = _bodies.Contains(Bodies[i]);
                if (!Ui.Chip(chip, Bodies[i], on)) continue;

                if (on) _bodies.Remove(Bodies[i]);
                else _bodies.Add(Bodies[i]);
            }
        }

        private void DrawWindowBox(Rectangle box, bool valid, string error)
        {
            G.Rect(box, Palette.PanelLo);
            G.Outline(box, Palette.Border);
            if (!valid)
            {
                var errorRect = new Rectangle(box.X + 12, box.Y + 12, box.Width - 24, box.Height - 20);
                Ui.DrawWrapped(Ui.Body, error, errorRect, Palette.Bad);
                return;
            }

            const string format = "ddd MMM d, h:mm tt";
            string start = _picker.Start.Value.ToString(format, CultureInfo.InvariantCulture);
            string end = _picker.End.Value.ToString(format, CultureInfo.InvariantCulture);
            int x = box.X + 12;
            G.Text(Ui.Small, "WINDOW", new Vector2(x, box.Y + 10), Palette.TextDim);
            G.Text(Ui.Body, start, new Vector2(x, box.Y + 28), Palette.White);
            G.Text(Ui.Body, "to  " + end, new Vector2(x, box.Y + 28 + Ui.Body.LineHeight + 2), Palette.White);

            string tz = "UTC";
            if (App.State.TimeZone != null)
                tz = TimeZoneService.FormatUtcOffset(App.State.TimeZone, DateTime.UtcNow);
            var d = _picker.Duration;
            G.Text(Ui.Small, $"{(int)d.TotalHours} h {d.Minutes} min   |   {tz}",
                new Vector2(x, box.Bottom - Ui.Small.LineHeight - 8), Palette.TextDim);
        }

        private void Generate()
        {
            var tokens = _targets.Split(',').Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
            tokens.AddRange(Bodies.Where(_bodies.Contains));

            var job = App.StartPlan(_picker.Start.Value, _picker.End.Value, tokens, (StarHopConvenience)_hop);
            if (job == null)
            {
                Ui.Toast("Couldn't start the plan -- is a telescope selected?", true);
                return;
            }
            Nav.Push(new PlanProgressScreen(job));
        }
    }

    //loading screen while the plan builds
    public sealed class PlanProgressScreen : Screen
    {
        private readonly PlanJob _job;
        private bool _left;
        private float _t;

        public PlanProgressScreen(PlanJob job) { _job = job; }

        private void Cancel()
        {
            if (_left) return;
            _left = true;
            App.CancelPlan();
            Nav.Pop();
        }

        public override void Draw(Rectangle view)
        {
            _t += Ui.Dt;
            float cx = view.Width / 2f;
            float cy = view.Height * 0.34f;
            var middle = new Vector2(cx, cy);

            bool done = !_job.Running && _job.Error == null && _job.Plan != null;
            if (done && !_left)
            {
                _left = true;
                Nav.Replace(new PlanSummaryScreen(_job));
            }

            //spinny thing
            G.Ring(middle, 38f, Palette.Border, 1.4f);
            for (int i = 0; i < 8; i++)
            {
                var p = middle + Gfx.Direction(_t * 2.2f - i * 0.28f) * 38f;
                G.Disc(p, 4.2f - i * 0.45f, Palette.White * (1f - i / 9f));
            }
            G.Sparkle(middle, 8f, Palette.TextDim, 1.2f);

            bool failed = !_job.Running && _job.Error != null;
            string head = failed ? "Something went wrong" : "Building your night";
            var hs = Ui.Big.Measure(head);
            G.Text(Ui.Big, head, new Vector2(cx - hs.X / 2f, cy + 70), failed ? Palette.Bad : Palette.White);
            string window = $"{_job.StartLocal:ddd MMM d, h:mm tt}  to  {_job.EndLocal:ddd MMM d, h:mm tt}";
            var ws = Ui.Small.Measure(window);
            G.Text(Ui.Small, window, new Vector2(cx - ws.X / 2f, cy + 70 + Ui.Big.LineHeight + 4), Palette.TextDim);

            //log, newest at the bottom
            var lines = App.State.LogFrom(_job.LogStart).Where(l => !string.IsNullOrWhiteSpace(l)).ToArray();
            int show = Math.Min(7, lines.Length);
            float y = cy + 70 + Ui.Big.LineHeight + 44;
            for (int i = 0; i < show; i++)
            {
                string line = lines[lines.Length - show + i].Trim();
                float a = 0.35f + 0.65f * (i + 1) / show;
                line = G.Fit(Ui.Small, line, Math.Min(760, view.Width - 80));
                var sz = Ui.Small.Measure(line);
                G.Text(Ui.Small, line, new Vector2(cx - sz.X / 2f, y), Palette.TextDim * a);
                y += Ui.Small.LineHeight + 4;
            }

            var btn = new Rectangle((int)cx - 80, (int)Math.Min(view.Bottom - 80, y + 30), 160, 40);
            bool leave = Ui.Button(btn, failed ? "Back" : "Cancel", failed ? BtnKind.Primary : BtnKind.Normal);
            if (leave || Ui.KeyPressed(Keys.Escape)) Cancel();
        }
    }
}
