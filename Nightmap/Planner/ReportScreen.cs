using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Nightmap
{
    //the raw numbers for a window, if you're into that
    public sealed class ReportScreen : Screen
    {
        private WindowPicker _picker;
        private float _scroll;
        private int _lastCount;

        public override void OnEnter() => _picker = new WindowPicker(App.LocalNow);

        public override void Draw(Rectangle view)
        {
            var content = Ui.Header(view, "Session Report", "Raw weather and sky conditions for a window", true, out bool back);
            if (back || Ui.KeyPressed(Keys.Escape)) Nav.Pop();

            int pad = 24;
            int rightW = (int)MathHelper.Clamp(content.Width * 0.38f, 420f, 560f);
            int top = content.Y + pad;
            int height = content.Height - pad * 2;
            var right = new Rectangle(content.Right - pad - rightW, top, rightW, height);
            var left = new Rectangle(content.X + pad, top, right.X - content.X - pad * 2, height);

            _picker.Draw(Ui, left, App);

            var f = Ui.Panel(right, "Report");
            bool valid = _picker.IsValid(out string error);
            bool can = valid && App.Ready && !App.ReportRunning;
            string buttonText = App.ReportRunning ? "Generating..." : "Generate Report";
            if (Ui.Button(new Rectangle(f.X, f.Y, f.Width, 40), buttonText, BtnKind.Primary, can))
            {
                _scroll = 0;
                App.StartReport(_picker.Start.Value, _picker.End.Value);
            }
            if (!valid) G.Text(Ui.Small, error, new Vector2(f.X, f.Y + 48), Palette.Bad);

            var area = new Rectangle(f.X, f.Y + 70, f.Width, f.Height - 70);
            G.Rect(area, Palette.PanelLo);
            G.Outline(area, Palette.Border);

            if (!App.ReportHasRun)
            {
                Ui.DrawWrapped(Ui.Small,
                    "Pick a window and press Generate. The report lists cloud cover, seeing, transparency, " +
                    "dew point, moon and darkness for every 15 minutes.",
                    new Rectangle(area.X + 14, area.Y + 14, area.Width - 28, 90), Palette.TextDim);
                return;
            }

            var lines = App.State.LogFrom(App.ReportLogStart);
            var wrapped = new List<string>();
            foreach (var line in lines)
            {
                if (line.Length == 0) wrapped.Add("");
                else wrapped.AddRange(Ui.Wrap(Ui.Small, line, area.Width - 36));
            }

            float lh = Ui.Small.LineHeight + 3;
            float contentH = wrapped.Count * lh + 16;

            //stick to the bottom while it's still printing
            if (App.ReportRunning && lines.Length != _lastCount) _scroll = float.MaxValue;
            _lastCount = lines.Length;

            Ui.BeginScroll("report", area, contentH, ref _scroll);
            for (int i = 0; i < wrapped.Count; i++)
            {
                float y = area.Y + 8 + i * lh - _scroll;
                if (y < area.Y - lh || y > area.Bottom) continue;
                G.Text(Ui.Small, wrapped[i], new Vector2(area.X + 14, y), Palette.Text);
            }
            Ui.EndScroll("report", area, contentH, ref _scroll);
        }
    }
}
