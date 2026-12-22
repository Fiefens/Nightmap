using System;
using System.Globalization;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Nightmap
{
    //your telescopes on the left, edit them on the right
    public sealed class TelescopeScreen : Screen
    {
        private static readonly string[] Designs = { "Refractor", "Newtonian", "SCT", "Mak", "Other" };
        private static readonly string[] Hops = { "Strong", "Average", "Weak", "Very weak", "GOTO" };

        private string _editingName;                 // null = new telescope
        private string _name = "", _aperture = "", _focal = "", _eyeMm = "24", _eyeFov = "68";
        private int _design = 4, _hop = 1;
        private string _error = "";
        private float _scroll;
        private bool _confirmDelete;

        public override void OnEnter()
        {
            var start = App.Scopes.Active ?? App.Scopes.All.FirstOrDefault();
            LoadOrNew(start);
        }

        private void LoadOrNew(TelescopeProfile p)
        {
            if (p != null) Load(p);
            else NewForm();
        }

        private void Load(TelescopeProfile p)
        {
            _editingName = p.Name;
            _name = p.Name;
            _aperture = Format(p.ApertureMm);
            _focal = Format(p.FocalLengthMm);
            _eyeMm = Format(p.WidestEyepieceMm);
            _eyeFov = Format(p.WidestEyepieceApparentFovDeg);
            _design = (int)p.Design;
            _hop = (int)p.HopConvenience;
            _error = "";
            Ui.Blur();
        }

        private void NewForm()
        {
            _editingName = null;
            _name = "";
            _aperture = "";
            _focal = "";
            _eyeMm = "24";
            _eyeFov = "68";
            _design = 4;
            _hop = 1;
            _error = "";
        }

        private static string Format(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);

        private static bool Num(string s, out double v) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v > 0;

        private bool TryBuild(out TelescopeProfile p, out string error)
        {
            p = null;
            error = null;

            if (_name.Trim().Length == 0) error = "Give the telescope a name.";
            else if (!Num(_aperture, out _)) error = "Aperture needs a positive number of mm.";
            else if (!Num(_focal, out _)) error = "Focal length needs a positive number of mm.";
            else if (!Num(_eyeMm, out _)) error = "Eyepiece focal length needs a positive number of mm.";
            else if (!Num(_eyeFov, out _)) error = "Eyepiece apparent field needs a positive number of degrees.";
            if (error != null) return false;

            Num(_aperture, out double aperture);
            Num(_focal, out double focal);
            Num(_eyeMm, out double eyepiece);
            Num(_eyeFov, out double eyepieceFov);

            p = new TelescopeProfile
            {
                Name = _name.Trim(),
                ApertureMm = aperture,
                FocalLengthMm = focal,
                Design = (OpticalDesign)_design,
                WidestEyepieceMm = eyepiece,
                WidestEyepieceApparentFovDeg = eyepieceFov,
                HopConvenience = (StarHopConvenience)_hop
            };
            error = null;
            return true;
        }

        public override void Draw(Rectangle view)
        {
            var content = Ui.Header(view, "Telescopes", "Saved equipment and star-hop settings", true, out bool back);
            if (back || (!_confirmDelete && Ui.KeyPressed(Keys.Escape))) Nav.Pop();

            Ui.Blocked = _confirmDelete;

            int pad = 24;
            int top = content.Y + pad;
            int height = content.Height - pad * 2;
            var listPanel = new Rectangle(content.X + pad, top, 360, height);
            int formX = listPanel.Right + pad;
            DrawList(listPanel);
            DrawForm(new Rectangle(formX, top, content.Right - formX - pad, height));

            if (_confirmDelete) DrawDeleteDialog(view);
        }

        private void DrawList(Rectangle panel)
        {
            var inner = Ui.Panel(panel, "Your telescopes");

            var newRect = new Rectangle(inner.X, inner.Y, inner.Width, 38);
            if (Ui.Button(newRect, "New telescope", BtnKind.Normal, true, null, Glyph.Plus))
            {
                NewForm();
                Ui.Blur();
            }

            var all = App.Scopes.All;
            var area = new Rectangle(inner.X - 4, inner.Y + 50, inner.Width + 8, inner.Height - 50);
            if (all.Count == 0)
            {
                Ui.DrawWrapped(Ui.Small, "Nothing saved yet. Fill in the form and press Save.",
                    new Rectangle(area.X + 4, area.Y + 6, area.Width - 8, 60), Palette.TextDim);
                return;
            }

            const int cardH = 64;
            const int spacing = cardH + 8;
            float contentH = all.Count * spacing;
            Ui.BeginScroll("scopelist", area, contentH, ref _scroll);
            for (int i = 0; i < all.Count; i++)
            {
                var card = new Rectangle(area.X + 4, (int)(area.Y + i * spacing - _scroll), area.Width - 16, cardH);
                bool hover = Ui.Hover(card) && area.Contains(Ui.Mouse);
                DrawCard(card, all[i], i, hover);

                if (hover && Ui.ClickPending && card.Contains(Ui.PressPos))
                {
                    Ui.ConsumeClick();
                    Load(all[i]);
                }
            }
            Ui.EndScroll("scopelist", area, contentH, ref _scroll);
        }

        private void DrawCard(Rectangle card, TelescopeProfile p, int index, bool hover)
        {
            bool selected = string.Equals(p.Name, _editingName, StringComparison.OrdinalIgnoreCase);
            float h = Ui.Smooth(HashCode.Combine("card", index, card.Width), hover || selected ? 1f : 0f);

            G.Rect(card, Color.Lerp(Palette.PanelLo, Palette.PanelHi, h));
            G.Outline(card, Color.Lerp(Palette.Border, selected ? Palette.White : Palette.BorderHi, h));
            if (selected) G.Rect(new Rectangle(card.X, card.Y, 3, card.Height), Palette.White);

            bool active = App.IsActive(p);
            string name = G.Fit(Ui.Body, p.Name, card.Width - 24 - (active ? 66 : 0));
            string specs = G.Fit(Ui.Small, NightmapApp.Describe(p), card.Width - 32);
            G.Text(Ui.Body, name, new Vector2(card.X + 16, card.Y + 10), Palette.Text);
            G.Text(Ui.Small, specs, new Vector2(card.X + 16, card.Y + 12 + Ui.Body.LineHeight), Palette.TextDim);

            if (active)
            {
                var badge = new Rectangle(card.Right - 70, card.Y + 10, 58, 20);
                G.Rect(badge, Palette.White);
                G.TextCentered(Ui.Small, "ACTIVE", badge, Palette.Ink);
            }
        }

        private void DrawForm(Rectangle panel)
        {
            var f = Ui.Panel(panel, _editingName == null ? "New telescope" : "Edit telescope");

            int colGap = 16;
            int colW = (f.Width - colGap) / 2;
            int col2 = f.X + colW + colGap;
            int y = f.Y + 4;

            Ui.LabelledField("Name", new Rectangle(f.X, y, f.Width, 58), "scope-name", ref _name,
                "e.g. 8-inch Dob, Travel refractor", TextFilter.Any, 40);
            y += 70;

            Ui.LabelledField("Aperture (mm)", new Rectangle(f.X, y, colW, 58), "scope-ap", ref _aperture,
                "130", TextFilter.Number, 8);
            Ui.LabelledField("Focal length (mm)", new Rectangle(col2, y, colW, 58), "scope-fl", ref _focal,
                "650", TextFilter.Number, 8);
            y += 70;

            Ui.SectionLabel("Optical design", new Vector2(f.X, y));
            _design = Ui.Segmented(new Rectangle(f.X, y + 22, f.Width, 36), Designs, _design);
            y += 70;

            Ui.SectionLabel("Star-hop convenience  (GOTO = don't consider hops at all)", new Vector2(f.X, y));
            _hop = Ui.Segmented(new Rectangle(f.X, y + 22, f.Width, 36), Hops, _hop);
            y += 70;

            Ui.LabelledField("Widest eyepiece (mm)", new Rectangle(f.X, y, colW, 58), "scope-eye", ref _eyeMm,
                "24", TextFilter.Number, 6);
            Ui.LabelledField("Eyepiece apparent field (deg)", new Rectangle(col2, y, colW, 58), "scope-efov", ref _eyeFov,
                "68", TextFilter.Number, 6);
            y += 72;

            DrawSpecs(new Rectangle(f.X, y, f.Width, 62));
            DrawFormButtons(f);
        }

        private void DrawFormButtons(Rectangle f)
        {
            int y = f.Bottom - 40;
            bool save = Ui.Button(new Rectangle(f.X, y, 140, 40), "Save", BtnKind.Primary, true, null, Glyph.Check);
            if (save || Ui.EnterPressed) Save();

            int x = f.X + 152;
            var existing = _editingName != null ? App.Scopes.Find(_editingName) : null;
            if (existing != null && !App.IsActive(existing))
            {
                if (Ui.Button(new Rectangle(x, y, 190, 40), "Use this telescope"))
                {
                    App.UseTelescope(existing.Name);
                    Ui.Toast($"'{existing.Name}' is now your active telescope.");
                }
                x += 202;
            }

            if (existing != null && Ui.Button(new Rectangle(f.Right - 120, y, 120, 40), "Delete", BtnKind.Danger))
                _confirmDelete = true;

            if (_error.Length > 0)
                G.Text(Ui.Small, G.Fit(Ui.Small, _error, f.Right - x - 140), new Vector2(x, y - 22), Palette.Bad);
        }

        private void DrawDeleteDialog(Rectangle view)
        {
            Ui.Blocked = false;
            string message = $"'{_editingName}' will be removed from your saved telescopes. This can't be undone.";
            int choice = Ui.Dialog(view, "Delete telescope?", message, "Delete", "Keep", true);
            if (choice == 0) return;

            _confirmDelete = false;
            if (choice == 2) return;

            string gone = _editingName;
            App.DeleteTelescope(gone);
            Ui.Toast($"Deleted '{gone}'.");
            LoadOrNew(App.Scopes.Active ?? App.Scopes.All.FirstOrDefault());
        }

        private void Save()
        {
            if (!TryBuild(out var profile, out string err))
            {
                _error = err;
                return;
            }

            if (!App.SaveTelescope(_editingName, profile, out string saveErr))
            {
                _error = saveErr ?? "Couldn't save that telescope.";
                return;
            }

            bool wasNew = _editingName == null;
            _editingName = profile.Name;
            _error = "";
            Ui.Toast(wasNew ? $"Saved '{profile.Name}'." : $"Updated '{profile.Name}'.");
        }

        private void DrawSpecs(Rectangle r)
        {
            G.Rect(r, Palette.PanelLo);
            G.Outline(r, Palette.Border);

            string ratio = "-";
            string fov = "-";
            string pupil = "-";
            string lim = "-";
            if (Num(_aperture, out double ap) && Num(_focal, out double fl))
            {
                ratio = $"f/{fl / ap:F1}";
                if (Num(_eyeMm, out double em))
                {
                    double magnification = fl / em;
                    pupil = $"{ap / magnification:F1} mm";
                    if (Num(_eyeFov, out double ef))
                        fov = $"{ef / magnification:F2} deg";
                }
                var scope = new TelescopeProfile { ApertureMm = ap, FocalLengthMm = fl };
                lim = $"mag {App.LimitingMagnitude(scope):F1}";
            }

            string[] labels = { "Focal ratio", "Widest true field", "Exit pupil", "Limiting magnitude" };
            string[] values = { ratio, fov, pupil, lim };
            int cw = r.Width / 4;
            for (int i = 0; i < 4; i++)
            {
                int x = r.X + i * cw;
                if (i > 0) G.Rect(new Rectangle(x, r.Y + 10, 1, r.Height - 20), Palette.Border);
                G.Text(Ui.Small, labels[i], new Vector2(x + 14, r.Y + 10), Palette.TextDim);
                G.Text(Ui.Big, values[i], new Vector2(x + 14, r.Y + 28), Palette.White);
            }
        }
    }
}
