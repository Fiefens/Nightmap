using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;

namespace Nightmap
{
    public enum BtnKind { Normal, Primary, Ghost, Danger }
    public enum Glyph { Left, Right, Up, Down, Plus, Minus, Close, Check, Home }
    public enum TextFilter { Any, Number, Integer }

    //four sizes of text
    public sealed class FontSet
    {
        public UiFont Body, Small, Big, Title;
    }

    //every widget draws itself and tells you if it got clicked
    public sealed class Ui
    {
        public readonly Gfx G;
        public readonly FontSet Fonts;
        public UiFont Body => Fonts.Body;
        public UiFont Small => Fonts.Small;
        public UiFont Big => Fonts.Big;
        public UiFont Title => Fonts.Title;

        public Point Mouse { get; private set; }
        public Point PressPos { get; private set; }
        public bool MouseDown { get; private set; }
        public bool ClickPending { get; private set; }
        public float Time { get; private set; }
        public float Dt { get; private set; }
        public int Wheel { get; private set; }          // + = scrolling up
        public bool Blocked;                            // a popup is open, ignore the mouse

        public string FocusId { get; private set; }
        public bool EnterPressed { get; private set; }

        private KeyboardState _ks, _prevKs;
        private int _lastWheelRaw;
        private bool _wheelInit;
        private readonly Queue<char> _typed = new();
        private readonly Dictionary<int, float> _anim = new();
        private Rectangle _focusRect;
        private string _dragScroll;
        private float _dragGrab;

        private readonly List<(string Text, Color Color, float Left)> _toasts = new();

        public Ui(Gfx g, FontSet fonts) { G = g; Fonts = fonts; }

        //frame plumbing

        public void Update(float dt, MouseState ms, KeyboardState ks)
        {
            Dt = dt;
            Time += dt;
            Mouse = new Point(ms.X, ms.Y);

            bool down = ms.LeftButton == ButtonState.Pressed;
            if (down && !MouseDown) PressPos = Mouse;
            if (!down && MouseDown) ClickPending = true;
            MouseDown = down;

            if (!_wheelInit)
            {
                _lastWheelRaw = ms.ScrollWheelValue;
                _wheelInit = true;
            }
            Wheel += (ms.ScrollWheelValue - _lastWheelRaw) / 120;
            _lastWheelRaw = ms.ScrollWheelValue;

            _prevKs = _ks;
            _ks = ks;

            for (int i = _toasts.Count - 1; i >= 0; i--)
            {
                var t = _toasts[i];
                t.Left -= dt;
                if (t.Left <= 0) _toasts.RemoveAt(i);
                else _toasts[i] = t;
            }
        }

        public void OnTextInput(char c)
        {
            if (_typed.Count < 64) _typed.Enqueue(c);
        }

        public bool KeyPressed(Keys k) => _ks.IsKeyDown(k) && !_prevKs.IsKeyDown(k);
        public bool KeyHeld(Keys k) => _ks.IsKeyDown(k);

        // call once at the very end of Draw
        public void EndFrame()
        {
            //clicked on nothing, stop typing
            if (ClickPending && FocusId != null && !_focusRect.Contains(PressPos)) FocusId = null;
            ClickPending = false;
            Wheel = 0;
            EnterPressed = false;
            _typed.Clear();
            _focusRect = Rectangle.Empty;
        }

        public void ConsumeClick() => ClickPending = false;
        public void Blur() => FocusId = null;

        public bool Hover(Rectangle r) => !Blocked && r.Contains(Mouse);
        public bool HoverRaw(Rectangle r) => r.Contains(Mouse);
        public bool Clicked(Rectangle r) => Hover(r) && ClickPending && r.Contains(PressPos);

        //was this clicked? if so, nobody else gets that click
        private bool TakeClick(Rectangle r, bool hover)
        {
            if (!hover || !ClickPending || !r.Contains(PressPos)) return false;

            ClickPending = false;
            FocusId = null;
            return true;
        }

        public float Smooth(int id, float target, float speed = 14f)
        {
            _anim.TryGetValue(id, out float v);
            v += (target - v) * (1f - (float)Math.Exp(-speed * Dt));
            if (Math.Abs(v - target) < 0.002f) v = target;
            _anim[id] = v;
            return v;
        }

        public int WheelConsume()
        {
            int notches = Wheel;
            Wheel = 0;
            return notches;
        }

        //containers

        public Rectangle Panel(Rectangle r, string title = null, bool corners = true)
        {
            G.Rect(r, Palette.Panel);
            G.Outline(r, Palette.Border);
            if (corners) G.Corners(r, Palette.BorderHi, 7);
            var inner = new Rectangle(r.X + 16, r.Y + 14, r.Width - 32, r.Height - 28);
            if (title != null)
            {
                G.TextTracked(Small, title.ToUpperInvariant(), new Vector2(r.X + 16, r.Y + 14), Palette.TextDim, 2f);
                G.Rect(new Rectangle(r.X + 16, r.Y + 36, r.Width - 32, 1), Palette.Border);
                inner = new Rectangle(r.X + 16, r.Y + 48, r.Width - 32, r.Height - 62);
            }
            return inner;
        }

        public void SectionLabel(string text, Vector2 pos) =>
            G.TextTracked(Small, text.ToUpperInvariant(), pos, Palette.TextDim, 2f);

        //top bar, gives back the space under it
        public Rectangle Header(Rectangle view, string title, string subtitle, bool showBack, out bool back)
        {
            back = false;
            int h = 64;
            G.Rect(new Rectangle(view.X, view.Y, view.Width, h), Palette.PanelLo * 0.9f);
            G.Rect(new Rectangle(view.X, view.Y + h, view.Width, 1), Palette.Border);

            int x = view.X + 20;
            if (showBack)
            {
                back = Button(new Rectangle(x, view.Y + 16, 92, 32), "Back", BtnKind.Ghost, true, null, Glyph.Left);
                x += 112;
            }
            G.Text(Big, title, new Vector2(x, view.Y + 10));
            if (!string.IsNullOrEmpty(subtitle))
                G.Text(Small, subtitle, new Vector2(x + 2, view.Y + 10 + Big.LineHeight), Palette.TextDim);
            return new Rectangle(view.X, view.Y + h + 1, view.Width, view.Height - h - 1);
        }

        //buttons

        public bool Button(Rectangle r, string label, BtnKind kind = BtnKind.Normal, bool enabled = true,
                           UiFont font = null, Glyph? glyph = null)
        {
            font ??= Body;
            bool hover = enabled && Hover(r);
            bool pressed = hover && MouseDown && r.Contains(PressPos);
            int id = HashCode.Combine(r.X, r.Y, r.Width, label);
            float h = Smooth(id, hover ? 1f : 0f);

            Color fill, border, text;
            switch (kind)
            {
                case BtnKind.Primary:
                    fill = enabled ? LightFill(h) : Palette.Panel;
                    border = enabled ? fill : Palette.Border;
                    text = enabled ? Palette.Ink : Palette.TextFaint;
                    break;
                case BtnKind.Danger:
                    fill = Color.Lerp(Palette.Panel, new Color(54, 28, 30), h);
                    border = enabled ? Color.Lerp(new Color(120, 70, 72), Palette.Bad, h) : Palette.Border;
                    text = enabled ? Color.Lerp(Palette.Text, Palette.Bad, h) : Palette.TextFaint;
                    break;
                case BtnKind.Ghost:
                    fill = Color.Lerp(Color.Transparent, Palette.PanelHi, h);
                    border = Color.Transparent;
                    text = enabled ? Color.Lerp(Palette.TextDim, Palette.White, h) : Palette.TextFaint;
                    break;
                default:
                    fill = Color.Lerp(Palette.Panel, Palette.PanelHi, h);
                    border = enabled ? Color.Lerp(Palette.Border, Palette.BorderHi, h) : Palette.Border;
                    text = enabled ? Palette.Text : Palette.TextFaint;
                    break;
            }
            if (pressed && enabled) fill = Color.Lerp(fill, Color.Black, 0.18f);

            if (fill.A > 0) G.Rect(r, fill);
            if (border.A > 0) G.Outline(r, border);
            if (hover && kind != BtnKind.Ghost)
                G.Corners(r, kind == BtnKind.Primary ? Palette.Ink : Palette.White, 6);

            //glyph and label sit in the middle as a pair
            var size = font.Measure(label);
            float glyphW = glyph.HasValue ? 14f : 0f;
            float gap = glyph.HasValue && label.Length > 0 ? 8f : 0f;
            float startX = r.X + (r.Width - (glyphW + gap + size.X)) / 2f;

            if (glyph.HasValue)
                DrawGlyph(glyph.Value, new Vector2(startX + glyphW / 2f, r.Y + r.Height / 2f), 5f, text);
            if (label.Length > 0)
                G.Text(font, label, new Vector2(startX + glyphW + gap, r.Y + (r.Height - size.Y) / 2f), text);

            return TakeClick(r, hover);
        }

        private static Color LightFill(float hover) => Color.Lerp(new Color(214, 215, 220), Palette.White, hover);

        private static Color LabelColor(bool enabled, bool lit, float hover)
        {
            if (!enabled) return Palette.TextFaint;
            if (lit) return Palette.Ink;
            return Color.Lerp(Palette.TextDim, Palette.White, hover);
        }

        public bool GlyphButton(Rectangle r, Glyph glyph, bool enabled = true, bool filled = false)
        {
            bool hover = enabled && Hover(r);
            int id = HashCode.Combine(r.X, r.Y, (int)glyph, 77);
            float h = Smooth(id, hover ? 1f : 0f);
            var fill = filled ? LightFill(h) : Color.Lerp(Palette.Panel, Palette.PanelHi, h);
            var border = Color.Lerp(Palette.Border, Palette.BorderHi, h);
            G.Rect(r, fill);
            G.Outline(r, filled ? fill : border);
            var middle = new Vector2(r.X + r.Width / 2f, r.Y + r.Height / 2f);
            float glyphSize = Math.Min(r.Width, r.Height) * 0.2f;
            DrawGlyph(glyph, middle, glyphSize, LabelColor(enabled, filled, h));
            if (hover) G.Corners(r, filled ? Palette.Ink : Palette.White, 5);

            return TakeClick(r, hover);
        }

        public void DrawGlyph(Glyph g, Vector2 c, float s, Color col)
        {
            //coordinates go from -1 to 1 around the middle
            void Stroke(float x1, float y1, float x2, float y2, float thickness = 1.8f) =>
                G.Line(c + new Vector2(s * x1, s * y1), c + new Vector2(s * x2, s * y2), col, thickness);

            switch (g)
            {
                case Glyph.Left:
                    Stroke(.6f, -1, -.6f, 0);
                    Stroke(-.6f, 0, .6f, 1);
                    break;
                case Glyph.Right:
                    Stroke(-.6f, -1, .6f, 0);
                    Stroke(.6f, 0, -.6f, 1);
                    break;
                case Glyph.Up:
                    Stroke(-1, .6f, 0, -.6f);
                    Stroke(0, -.6f, 1, .6f);
                    break;
                case Glyph.Down:
                    Stroke(-1, -.6f, 0, .6f);
                    Stroke(0, .6f, 1, -.6f);
                    break;
                case Glyph.Plus:
                    Stroke(-1, 0, 1, 0);
                    Stroke(0, -1, 0, 1);
                    break;
                case Glyph.Minus:
                    Stroke(-1, 0, 1, 0);
                    break;
                case Glyph.Close:
                    Stroke(-1, -1, 1, 1);
                    Stroke(-1, 1, 1, -1);
                    break;
                case Glyph.Check:
                    Stroke(-1, 0, -.3f, .7f, 2f);
                    Stroke(-.3f, .7f, 1, -.7f, 2f);
                    break;
                case Glyph.Home:
                    //roof
                    Stroke(-1, 0, 0, -1);
                    Stroke(0, -1, 1, 0);
                    //walls and floor
                    Stroke(-.7f, 0, -.7f, 1);
                    Stroke(.7f, 0, .7f, 1);
                    Stroke(-.7f, 1, .7f, 1);
                    break;
            }
        }

        public bool Chip(Rectangle r, string label, bool selected, bool enabled = true)
        {
            bool hover = enabled && Hover(r);
            int id = HashCode.Combine(r.X, r.Y, label, 5);
            float h = Smooth(id, hover ? 1f : 0f);
            var fill = selected ? LightFill(h) : Color.Lerp(Palette.PanelLo, Palette.PanelHi, h);
            G.Rect(r, fill);
            G.Outline(r, selected ? fill : Color.Lerp(Palette.Border, Palette.BorderHi, h));
            G.TextCentered(Small, label, r, LabelColor(enabled, selected, h));
            return TakeClick(r, hover);
        }

        //row of buttons stuck together
        public int Segmented(Rectangle r, string[] labels, int selected)
        {
            float w = r.Width / (float)labels.Length;
            G.Rect(r, Palette.PanelLo);
            G.Outline(r, Palette.Border);
            int result = selected;
            for (int i = 0; i < labels.Length; i++)
            {
                var cell = new Rectangle((int)(r.X + w * i), r.Y, (int)Math.Ceiling(w), r.Height);
                bool hover = Hover(cell);
                int id = HashCode.Combine(cell.X, cell.Y, labels[i], 9);
                float h = Smooth(id, hover ? 1f : 0f);
                float sel = Smooth(id + 1, i == selected ? 1f : 0f, 18f);
                if (sel > 0.01f) G.Rect(cell, Palette.PanelHi * sel);
                else if (h > 0.01f) G.Rect(cell, Palette.PanelHi * (0.5f * h));
                if (i > 0) G.Rect(new Rectangle(cell.X, r.Y + 6, 1, r.Height - 12), Palette.Border);
                if (sel > 0.01f)
                    G.Rect(new Rectangle(cell.X + 6, cell.Bottom - 3, cell.Width - 12, 2), Palette.White * sel);

                var hoverColor = Color.Lerp(Palette.TextDim, Palette.White, h);
                G.TextCentered(Small, labels[i], cell, Color.Lerp(hoverColor, Palette.White, sel));
                if (TakeClick(cell, hover)) result = i;
            }
            return result;
        }

        //text field

        public bool TextField(string id, Rectangle r, ref string text, string placeholder = "",
                              TextFilter filter = TextFilter.Any, int maxLen = 48)
        {
            bool changed = false;
            bool hover = Hover(r);
            if (hover && ClickPending && r.Contains(PressPos))
            {
                FocusId = id;
                ClickPending = false;
            }
            bool focused = FocusId == id;
            if (focused)
            {
                _focusRect = r;
                while (_typed.Count > 0)
                    changed |= TypeChar(_typed.Dequeue(), ref text, filter, maxLen);
            }

            float glow = hover ? 0.4f : 0f;
            if (focused) glow = 1f;
            float f = Smooth(HashCode.Combine(id, 3), glow);
            G.Rect(r, Color.Lerp(Palette.PanelLo, Palette.Bg, f));
            G.Outline(r, Color.Lerp(Palette.Border, Palette.White, f));
            if (focused) G.Rect(new Rectangle(r.X, r.Bottom - 2, r.Width, 2), Palette.White);

            float ty = r.Y + (r.Height - Body.LineHeight) / 2f;
            string shown = G.Fit(Body, text, r.Width - 24);
            if (text.Length == 0 && !focused)
                G.Text(Body, placeholder, new Vector2(r.X + 10, ty), Palette.TextFaint);
            else
                G.Text(Body, shown, new Vector2(r.X + 10, ty), Palette.Text);

            bool blinkOn = (int)(Time * 2f) % 2 == 0;
            if (focused && blinkOn)
            {
                float cx = r.X + 10 + Body.Measure(shown).X + 1;
                G.Rect(new Rectangle((int)cx, (int)ty, 2, (int)Body.LineHeight), Palette.White);
            }
            return changed;
        }

        //returns true if the text actually changed
        private bool TypeChar(char c, ref string text, TextFilter filter, int maxLen)
        {
            if (c == '\b')
            {
                if (text.Length == 0) return false;
                text = text.Substring(0, text.Length - 1);
                return true;
            }

            if (c == '\r' || c == '\n')
            {
                EnterPressed = true;
                return false;
            }

            if (char.IsControl(c) || text.Length >= maxLen || !Accepts(filter, c, text)) return false;

            text += c;
            return true;
        }

        private static bool Accepts(TextFilter f, char c, string current) => f switch
        {
            TextFilter.Integer => char.IsDigit(c),
            TextFilter.Number => char.IsDigit(c) || (c == '.' && !current.Contains('.')),
            _ => true
        };

        public void LabelledField(string label, Rectangle r, string id, ref string text, string placeholder,
                                  TextFilter filter = TextFilter.Any, int maxLen = 48)
        {
            SectionLabel(label, new Vector2(r.X, r.Y));
            TextField(id, new Rectangle(r.X, r.Y + 20, r.Width, r.Height - 20), ref text, placeholder, filter, maxLen);
        }

        //scrolling

        //draw your rows at (y - scroll), then call EndScroll
        public void BeginScroll(string id, Rectangle r, float contentHeight, ref float scroll)
        {
            float max = Math.Max(0f, contentHeight - r.Height);
            if (Hover(r) && Wheel != 0) scroll -= WheelConsume() * 48f;

            if (_dragScroll == id)
            {
                if (MouseDown)
                {
                    float thumbH = Math.Max(28f, (float)r.Height * r.Height / Math.Max(1f, contentHeight));
                    float range = Math.Max(1f, r.Height - thumbH);
                    scroll = (Mouse.Y - r.Y - _dragGrab) / range * max;
                }
                else
                {
                    _dragScroll = null;
                }
            }
            scroll = MathHelper.Clamp(scroll, 0f, max);
            G.PushClip(r);
        }

        public void EndScroll(string id, Rectangle r, float contentHeight, ref float scroll)
        {
            G.PopClip();
            float max = Math.Max(0f, contentHeight - r.Height);
            if (max <= 0f) return;

            float thumbH = Math.Max(28f, r.Height * r.Height / contentHeight);
            float range = r.Height - thumbH;
            float ty = r.Y + (scroll / max) * range;
            var track = new Rectangle(r.Right - 6, r.Y, 4, r.Height);
            var thumb = new Rectangle(r.Right - 8, (int)ty, 8, (int)thumbH);

            if (!Blocked && ClickPending && thumb.Contains(PressPos) && thumb.Contains(Mouse))
            {
                _dragScroll = id;
                _dragGrab = Mouse.Y - ty;
                ClickPending = false;
            }

            bool active = _dragScroll == id || Hover(thumb);
            G.Rect(track, Palette.Border * 0.35f);
            G.Rect(new Rectangle(thumb.X + 2, thumb.Y, 4, thumb.Height), active ? Palette.BorderHi : Palette.Border);
        }

        //modal + toasts

        // 0 = still open, 1 = confirmed, 2 = cancelled
        public int Dialog(Rectangle view, string title, string message, string okLabel, string cancelLabel, bool danger)
        {
            bool prevBlocked = Blocked;
            Blocked = false;

            G.Rect(view, Color.Black * 0.68f);
            var card = new Rectangle(view.X + (view.Width - 460) / 2, view.Y + (view.Height - 210) / 2, 460, 210);
            G.Rect(card, Palette.Panel);
            G.Outline(card, Palette.BorderHi);
            G.Corners(card, Palette.White, 10);
            G.Text(Big, title, new Vector2(card.X + 24, card.Y + 20));
            DrawWrapped(Body, message, new Rectangle(card.X + 24, card.Y + 64, card.Width - 48, 70), Palette.TextDim);

            int result = 0;
            var okRect = new Rectangle(card.Right - 144, card.Bottom - 56, 120, 36);
            var cancelRect = new Rectangle(okRect.X - 122, okRect.Y, 110, 36);
            if (Button(okRect, okLabel, danger ? BtnKind.Danger : BtnKind.Primary)) result = 1;
            if (Button(cancelRect, cancelLabel)) result = 2;
            if (KeyPressed(Keys.Escape)) result = 2;

            Blocked = prevBlocked;
            return result;
        }

        public void DrawWrapped(UiFont f, string text, Rectangle r, Color c)
        {
            float y = r.Y;
            foreach (var line in Wrap(f, text, r.Width))
            {
                if (y + f.LineHeight > r.Bottom + 1) break;
                G.Text(f, line, new Vector2(r.X, y), c);
                y += f.LineHeight + 2;
            }
        }

        public List<string> Wrap(UiFont f, string text, float width)
        {
            var lines = new List<string>();
            if (string.IsNullOrEmpty(text)) return lines;
            foreach (var para in text.Split('\n'))
            {
                var words = para.Split(' ');
                string cur = "";
                foreach (var w in words)
                {
                    string trial = cur.Length == 0 ? w : cur + " " + w;
                    bool tooLong = cur.Length > 0 && f.Measure(trial).X > width;
                    if (tooLong) lines.Add(cur);
                    cur = tooLong ? w : trial;
                }
                lines.Add(cur);
            }
            return lines;
        }

        public void Toast(string message, bool bad = false) =>
            _toasts.Add((message, bad ? Palette.Bad : Palette.White, 3.2f));

        public void DrawToasts(Rectangle view)
        {
            float y = view.Bottom - 28;
            for (int i = _toasts.Count - 1; i >= 0; i--)
            {
                var (text, color, left) = _toasts[i];
                float a = Math.Min(1f, left * 2f);
                var size = Body.Measure(text);
                int boxX = (int)(view.X + (view.Width - size.X) / 2 - 18);
                var r = new Rectangle(boxX, (int)(y - 36), (int)size.X + 36, 36);
                G.Rect(r, Palette.PanelHi * a);
                G.Outline(r, Palette.BorderHi * a);
                G.Rect(new Rectangle(r.X, r.Y, 3, r.Height), color * a);
                G.Text(Body, text, new Vector2(r.X + 18, r.Y + (r.Height - size.Y) / 2), Palette.Text * a);
                y -= 44;
            }
        }
    }
}
