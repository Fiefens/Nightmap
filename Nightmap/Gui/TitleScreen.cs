using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Nightmap
{
    public sealed class TitleScreen : Screen
    {
        private float _t;
        private bool _quitDialog;

        public override float StarIntensity => 1f;

        public override void Draw(Rectangle view)
        {
            _t += Ui.Dt;
            Ui.Blocked = _quitDialog;

            float appear = Math.Min(1f, _t / 1.1f);
            float cx = view.Width / 2f;
            float logoY = Math.Max(110f, view.Height * 0.2f);

            //DrawLogo(new Vector2(cx, logoY), appear);

            const string title = "NIGHTMAP";
            float tracking = 18f;
            float tw = G.MeasureTracked(Ui.Title, title, tracking);
            float titleY = logoY + 62f;
            G.TextTracked(Ui.Title, title, new Vector2(cx - tw / 2f, titleY), Palette.White * appear, tracking);

            const string sub = "STARGAZING NIGHT PLANNER";
            float sw = G.MeasureTracked(Ui.Small, sub, 5f);
            float subY = titleY + Ui.Title.LineHeight + 6f;
            G.TextTracked(Ui.Small, sub, new Vector2(cx - sw / 2f, subY), Palette.TextDim * appear, 5f);

            // thin geometric rule under the subtitle
            float ruleY = subY + 30f;
            //G.Line(new Vector2(cx - 90, ruleY), new Vector2(cx - 12, ruleY), Palette.Border, 1f);
            //G.Line(new Vector2(cx + 12, ruleY), new Vector2(cx + 90, ruleY), Palette.Border, 1f);
            //G.Diamond(new Vector2(cx, ruleY), 4f, Palette.BorderHi, 1.2f);

            //buttons
            bool ready = App.Ready;
            int bw = 320, bh = 46, gap = 12;
            int y = (int)Math.Max(ruleY + 30f, view.Height * 0.5f);
            int x = (int)(cx - bw / 2f);

            if (Ui.Button(new Rectangle(x, y, bw, bh), "Plan", BtnKind.Primary, ready))
                StartPlanning();
            y += bh + gap;

            if (App.LastCompleted?.Plan != null && App.LastCompleted.Plan.Stops.Count > 0)
            {
                if (Ui.Button(new Rectangle(x, y, bw, bh), "Last Plan", BtnKind.Normal, ready))
                    Nav.Push(new PlanViewScreen(App.LastCompleted, 0));
                y += bh + gap;
            }

            if (Ui.Button(new Rectangle(x, y, bw, bh), "Telescopes", BtnKind.Normal, ready))
                Nav.Push(new TelescopeScreen());
            y += bh + gap;

            if (Ui.Button(new Rectangle(x, y, bw, bh), "Reports", BtnKind.Normal, ready))
                Nav.Push(new ReportScreen());
            y += bh + gap;

            if (Ui.Button(new Rectangle(x, y, bw, bh), "Quit", BtnKind.Ghost))
                _quitDialog = true;

            //status strip
            DrawStatus(view);

            if (ready && !_quitDialog && Ui.KeyPressed(Keys.Enter)) StartPlanning();
            if (!_quitDialog && Ui.KeyPressed(Keys.Escape)) _quitDialog = true;

            if (_quitDialog)
            {
                Ui.Blocked = false;
                int r = Ui.Dialog(view, "Quit Nightmap?", "", "Quit", "Stay", false);
                if (r == 1) C.Quit();
                else if (r == 2) _quitDialog = false;
            }
        }

        private void StartPlanning()
        {
            if (App.State.Telescope == null)
            {
                Ui.Toast("Set up a telescope first, then plan your night.");
                Nav.Push(new TelescopeScreen());
                return;
            }
            Nav.Push(new PlanSetupScreen());
        }

        private void DrawLogo(Vector2 c, float a)
        {
            float rot = _t * 0.22f;
            G.Glow(c, 90f, Palette.White * (0.05f * a));
            G.Ring(c, 46f, Palette.White * (0.55f * a), 1.4f);
            G.Ring(c, 32f, Palette.White * (0.22f * a), 1f);

            for (int sq = 0; sq < 2; sq++)
            {
                bool outer = sq == 0;
                float r = outer ? 36f : 26f;
                float spin = outer ? rot : rot * -1.4f;
                float baseAngle = spin + sq * MathHelper.PiOver4;
                var pts = new Vector2[4];
                for (int i = 0; i < 4; i++)
                {
                    pts[i] = c + Gfx.Direction(baseAngle + i * MathHelper.PiOver2) * r;
                }
                G.Polyline(pts, Palette.White * ((outer ? 0.7f : 0.4f) * a), 1.3f, true);
            }

            var orbit = c + Gfx.Direction(_t * 0.7f) * 46f;
            G.Glow(orbit, 12f, Palette.White * (0.4f * a));
            G.Disc(orbit, 3f, Palette.White * a);

            G.Sparkle(c, 9f, Palette.White * a, 1.4f);
            G.Disc(c, 2.2f, Palette.White * a);
        }

        private void DrawStatus(Rectangle view)
        {
            float cx = view.Width / 2f;
            float y = view.Height - 62f;

            if (!App.Ready)
            {
                int w = 360;
                var track = new Rectangle((int)(cx - w / 2f), (int)y + 24, w, 3);
                float p = App.StartupStep / (float)NightmapApp.StartupSteps;
                G.Rect(track, Palette.Border);
                G.Rect(new Rectangle(track.X, track.Y, (int)(w * Math.Min(1f, p)), 3), Palette.White);
                var sm = Ui.Small.Measure(App.StartupStatus);
                G.Text(Ui.Small, App.StartupStatus, new Vector2(cx - sm.X / 2f, y), Palette.TextDim);
                return;
            }

            var parts = new List<string>();
            var loc = App.State.Location;
            if (loc != null && !string.IsNullOrEmpty(loc.City) && loc.City != "Unknown")
                parts.Add(string.IsNullOrEmpty(loc.Region) ? loc.City : $"{loc.City}, {loc.Region}");
            if (App.State.TimeZone != null)
                parts.Add(TimeZoneService.FormatUtcOffset(App.State.TimeZone, DateTime.UtcNow));
            if (App.State.SkyBrightness != null)
                parts.Add($"Bortle {App.State.SkyBrightness.BortleClass}");
            var moon = App.State.SkyObjects.OfType<Moon>().FirstOrDefault();
            if (moon != null) parts.Add($"Moon {moon.Phase * 100:F0}% lit");
            parts.Add(App.State.Telescope?.Name ?? "No telescope yet");

            string line = string.Join("     |     ", parts);
            var size = Ui.Small.Measure(line);
            G.Text(Ui.Small, line, new Vector2(cx - size.X / 2f, y + 10), Palette.TextDim);
        }
    }
}
