using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Nightmap
{
    //one font pretending to be several
    public sealed class UiFont
    {
        public readonly SpriteFont Font;
        public readonly float Scale;
        public UiFont(SpriteFont font, float scale)
        {
            Font = font;
            Scale = scale;
            //weird characters become ? instead of crashing
            if (Font.DefaultCharacter == null && Font.Characters.Contains('?')) Font.DefaultCharacter = '?';
        }
        public Vector2 Measure(string s) => string.IsNullOrEmpty(s) ? Vector2.Zero : Font.MeasureString(s) * Scale;
        public float LineHeight => Font.LineSpacing * Scale;
    }

    //everything that gets drawn goes through here
    //to fade something, Color * alpha
    public sealed class Gfx
    {
        public readonly GraphicsDevice Device;
        public readonly SpriteBatch Sb;
        public readonly Texture2D Pixel;

        private readonly Texture2D _glow;
        private readonly Dictionary<int, Texture2D> _discs = new();
        private readonly Dictionary<long, Texture2D> _rings = new();
        private readonly RasterizerState _scissor = new RasterizerState { ScissorTestEnable = true, CullMode = CullMode.None };
        private readonly Stack<Rectangle> _clips = new();

        public Gfx(GraphicsDevice device)
        {
            Device = device;
            Sb = new SpriteBatch(device);
            Pixel = new Texture2D(device, 1, 1);
            Pixel.SetData(new[] { Color.White });
            _glow = MakeGlow(128);
        }

        public Rectangle Viewport => new Rectangle(0, 0, Device.Viewport.Width, Device.Viewport.Height);

        //batch / clipping

        public void Begin()
        {
            Device.ScissorRectangle = _clips.Count > 0 ? _clips.Peek() : Viewport;
            Sb.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend, SamplerState.LinearClamp, null, _scissor);
        }

        public void End() => Sb.End();

        public void PushClip(Rectangle r)
        {
            var outer = _clips.Count > 0 ? _clips.Peek() : Viewport;
            var clipped = Rectangle.Intersect(outer, r);
            Sb.End();
            _clips.Push(clipped);
            Begin();
        }

        public void PopClip()
        {
            Sb.End();
            _clips.Pop();
            Begin();
        }

        //shapes

        public void Rect(Rectangle r, Color c) => Sb.Draw(Pixel, r, c);

        public void Outline(Rectangle r, Color c, int t = 1)
        {
            Sb.Draw(Pixel, new Rectangle(r.X, r.Y, r.Width, t), c);
            Sb.Draw(Pixel, new Rectangle(r.X, r.Bottom - t, r.Width, t), c);
            Sb.Draw(Pixel, new Rectangle(r.X, r.Y + t, t, r.Height - t * 2), c);
            Sb.Draw(Pixel, new Rectangle(r.Right - t, r.Y + t, t, r.Height - t * 2), c);
        }

        //fancy little corner brackets
        public void Corners(Rectangle r, Color c, int len = 8, int t = 1)
        {
            int right = r.Right - t;
            int bottom = r.Bottom - t;

            //top left
            Rect(new Rectangle(r.X, r.Y, len, t), c);
            Rect(new Rectangle(r.X, r.Y, t, len), c);
            //top right
            Rect(new Rectangle(r.Right - len, r.Y, len, t), c);
            Rect(new Rectangle(right, r.Y, t, len), c);
            //bottom left
            Rect(new Rectangle(r.X, bottom, len, t), c);
            Rect(new Rectangle(r.X, r.Bottom - len, t, len), c);
            //bottom right
            Rect(new Rectangle(r.Right - len, bottom, len, t), c);
            Rect(new Rectangle(right, r.Bottom - len, t, len), c);
        }

        public void Line(Vector2 a, Vector2 b, Color c, float t = 1f)
        {
            var d = b - a;
            float len = d.Length();
            if (len < 0.01f) return;
            float angle = (float)Math.Atan2(d.Y, d.X);
            Sb.Draw(Pixel, a, null, c, angle, new Vector2(0f, 0.5f), new Vector2(len, t), SpriteEffects.None, 0f);
        }

        public void Dashed(Vector2 a, Vector2 b, Color c, float dash, float gap, float phase, float t = 1.5f)
        {
            var d = b - a;
            float len = d.Length();
            if (len < 1f) return;
            var dir = d / len;
            float period = dash + gap;
            float off = phase % period;
            if (off < 0) off += period;
            //growing phase makes the dashes march from a to b
            for (float s = off - period; s < len; s += period)
            {
                float start = Math.Max(0f, s);
                float end = Math.Min(len, s + dash);
                if (end > start) Line(a + dir * start, a + dir * end, c, t);
            }
        }

        public void Polyline(IList<Vector2> pts, Color c, float t = 1f, bool closed = false)
        {
            for (int i = 0; i + 1 < pts.Count; i++) Line(pts[i], pts[i + 1], c, t);
            if (closed && pts.Count > 2) Line(pts[pts.Count - 1], pts[0], c, t);
        }

        public void Disc(Vector2 center, float radius, Color c)
        {
            if (radius <= 0.05f) return;
            float diameter = radius * 2f;
            if (diameter < 2f)
            {
                //tiny stars get dimmer instead of smaller
                var tiny = DiscTex(2);
                float k = diameter * diameter / 4f;
                Sb.Draw(tiny, center, null, c * k, 0f, new Vector2(1f, 1f), 1f, SpriteEffects.None, 0f);
                return;
            }
            int size = (int)Math.Min(128, Math.Max(2, Math.Round(diameter)));
            var tex = DiscTex(size);
            Sb.Draw(tex, center, null, c, 0f, new Vector2(size / 2f), diameter / size, SpriteEffects.None, 0f);
        }

        public void Glow(Vector2 center, float radius, Color c)
        {
            if (radius < 1f) return;
            float scale = radius * 2f / _glow.Width;
            Sb.Draw(_glow, center, null, c, 0f, new Vector2(_glow.Width / 2f), scale, SpriteEffects.None, 0f);
        }

        //small rings are cached, big ones are just a lot of lines
        public void Ring(Vector2 center, float radius, Color c, float thickness = 1.25f)
        {
            if (radius < 1f) return;
            if (radius <= 60f)
            {
                int d = (int)Math.Round(radius * 2f);
                int t = 3;
                if (thickness < 1.7f) t = 1;
                else if (thickness < 2.7f) t = 2;

                var tex = RingTex(d, t);
                Sb.Draw(tex, center, null, c, 0f, new Vector2(tex.Width / 2f), 1f, SpriteEffects.None, 0f);
                return;
            }
            int seg = (int)MathHelper.Clamp(radius / 3f, 48, 360);
            var prev = center + new Vector2(radius, 0);
            for (int i = 1; i <= seg; i++)
            {
                var p = center + Direction(MathHelper.TwoPi * i / seg) * radius;
                Line(prev, p, c, thickness);
                prev = p;
            }
        }

        public static Vector2 Direction(float angle) =>
            new Vector2((float)Math.Cos(angle), (float)Math.Sin(angle));

        //radians, 0 = east, goes clockwise
        public void Arc(Vector2 center, float radius, float a0, float a1, Color c, float thickness = 2f)
        {
            int seg = Math.Max(4, (int)(Math.Abs(a1 - a0) * radius / 4f));
            var prev = center + Direction(a0) * radius;
            for (int i = 1; i <= seg; i++)
            {
                float a = a0 + (a1 - a0) * i / seg;
                var p = center + Direction(a) * radius;
                Line(prev, p, c, thickness);
                prev = p;
            }
        }

        //squished ring, for galaxies
        public void Ellipse(Vector2 center, float rx, float ry, float rotation, Color c)
        {
            var tex = RingTex(64, 2);
            Sb.Draw(tex, center, null, c, rotation, new Vector2(tex.Width / 2f),
                new Vector2(rx * 2f / tex.Width, ry * 2f / tex.Height), SpriteEffects.None, 0f);
        }

        public void Diamond(Vector2 center, float r, Color c, float t = 1.25f)
        {
            var top = center + new Vector2(0, -r);
            var right = center + new Vector2(r, 0);
            var bottom = center + new Vector2(0, r);
            var left = center + new Vector2(-r, 0);
            Polyline(new[] { top, right, bottom, left }, c, t, true);
        }

        public void Square(Vector2 center, float r, Color c, float t = 1.25f)
        {
            var topLeft = center + new Vector2(-r, -r);
            var topRight = center + new Vector2(r, -r);
            var bottomRight = center + new Vector2(r, r);
            var bottomLeft = center + new Vector2(-r, r);
            Polyline(new[] { topLeft, topRight, bottomRight, bottomLeft }, c, t, true);
        }

        //sparkly
        public void Sparkle(Vector2 center, float r, Color c, float t = 1.25f)
        {
            Line(center + new Vector2(-r, 0), center + new Vector2(r, 0), c, t);
            Line(center + new Vector2(0, -r), center + new Vector2(0, r), c, t);
        }

        public void Arrowhead(Vector2 tip, Vector2 dir, float size, Color c, float t = 1.5f)
        {
            if (dir.LengthSquared() < 1e-6f) return;
            dir.Normalize();
            var n = new Vector2(-dir.Y, dir.X);
            var back = tip - dir * size;
            Line(tip, back + n * size * 0.55f, c, t);
            Line(tip, back - n * size * 0.55f, c, t);
        }

        //text

        public void Text(UiFont f, string s, Vector2 pos) => Text(f, s, pos, Palette.Text, 1f);

        public void Text(UiFont f, string s, Vector2 pos, Color c, float extraScale = 1f)
        {
            if (string.IsNullOrEmpty(s)) return;
            pos = new Vector2((float)Math.Round(pos.X), (float)Math.Round(pos.Y));
            Sb.DrawString(f.Font, s, pos, c, 0f, Vector2.Zero, f.Scale * extraScale, SpriteEffects.None, 0f);
        }

        public void TextCentered(UiFont f, string s, Rectangle r, Color c, float extraScale = 1f)
        {
            var m = f.Measure(s) * extraScale;
            float x = r.X + (r.Width - m.X) / 2f;
            float y = r.Y + (r.Height - m.Y) / 2f;
            Text(f, s, new Vector2(x, y), c, extraScale);
        }

        public void TextRight(UiFont f, string s, float rightX, float y, Color c)
        {
            var m = f.Measure(s);
            Text(f, s, new Vector2(rightX - m.X, y), c);
        }

        //s p a c e d  o u t  text
        public void TextTracked(UiFont f, string s, Vector2 pos, Color c, float tracking, float extraScale = 1f)
        {
            float x = pos.X;
            foreach (char ch in s)
            {
                string one = ch.ToString();
                Text(f, one, new Vector2(x, pos.Y), c, extraScale);
                x += f.Measure(one).X * extraScale + tracking;
            }
        }

        public float MeasureTracked(UiFont f, string s, float tracking, float extraScale = 1f)
        {
            float w = 0;
            foreach (char ch in s) w += f.Measure(ch.ToString()).X * extraScale + tracking;
            return w - tracking;
        }

        //chops text off with ... so it fits
        public string Fit(UiFont f, string s, float maxWidth)
        {
            if (string.IsNullOrEmpty(s) || f.Measure(s).X <= maxWidth) return s;
            for (int n = s.Length - 1; n > 0; n--)
            {
                string t = s.Substring(0, n).TrimEnd() + "...";
                if (f.Measure(t).X <= maxWidth) return t;
            }
            return "...";
        }

        //generated textures

        //square white texture, alphaAt decides how solid each pixel is (from its distance to the middle)
        private Texture2D MakeRoundTexture(int size, Func<float, float> alphaAt)
        {
            var data = new Color[size * size];
            float center = size / 2f;
            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float dx = x + 0.5f - center;
                    float dy = y + 0.5f - center;
                    float distance = (float)Math.Sqrt(dx * dx + dy * dy);
                    data[y * size + x] = Color.White * alphaAt(distance);
                }
            }

            var texture = new Texture2D(Device, size, size);
            texture.SetData(data);
            return texture;
        }

        private Texture2D DiscTex(int size)
        {
            if (_discs.TryGetValue(size, out var cached)) return cached;

            float radius = size / 2f;
            var disc = MakeRoundTexture(size, d => MathHelper.Clamp(radius - d + 0.5f, 0f, 1f));
            _discs[size] = disc;
            return disc;
        }

        private Texture2D RingTex(int diameter, int thickness)
        {
            diameter = Math.Max(4, diameter);
            long key = ((long)diameter << 8) | (uint)thickness;
            if (_rings.TryGetValue(key, out var cached)) return cached;
            if (_rings.Count > 400) _rings.Clear();

            float halfThick = thickness / 2f;
            float middle = diameter / 2f - halfThick;
            var ring = MakeRoundTexture(diameter + 2,
                d => MathHelper.Clamp(halfThick + 0.5f - Math.Abs(d - middle), 0f, 1f));
            _rings[key] = ring;
            return ring;
        }

        private Texture2D MakeGlow(int size)
        {
            float radius = size / 2f;
            return MakeRoundTexture(size, d =>
            {
                float a = Math.Max(0f, 1f - d / radius);
                return a * a * a;
            });
        }
    }
}
