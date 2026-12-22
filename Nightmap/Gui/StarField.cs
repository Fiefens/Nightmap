using System;
using Microsoft.Xna.Framework;

namespace Nightmap
{
    //stars that run away from your mouse and then come back
    public sealed class StarField
    {
        private struct Star
        {
            public Vector2 Home;      // 0..1 in the field area
            public Vector2 Pos, Vel;  // pixels
            public float Size, Phase, TwinkleSpeed, Depth;
        }

        private readonly Star[] _stars;
        private Rectangle _area = new Rectangle(0, 0, 1280, 720);
        private Vector2 _parallax;
        private float _time;

        private const float PushRadius = 150f;
        private const float LinkDistance = 96f;

        public StarField(int count, int seed = 7)
        {
            var rng = new Random(seed);
            _stars = new Star[count];
            for (int i = 0; i < count; i++)
            {
                _stars[i] = MakeStar(rng);
            }
        }

        private static Star MakeStar(Random rng)
        {
            float Next() => (float)rng.NextDouble();

            //mostly tiny ones, a few big ones
            float roll = Next();
            var home = new Vector2(Next(), Next());
            float size;
            if (roll < 0.70f) size = 0.7f + Next() * 0.5f;
            else if (roll < 0.95f) size = 1.3f + Next() * 0.6f;
            else size = 2.1f + Next() * 0.8f;

            return new Star
            {
                Home = home,
                Pos = new Vector2(home.X * 1280f, home.Y * 720f),
                Size = size,
                Phase = Next() * MathHelper.TwoPi,
                TwinkleSpeed = 0.6f + Next() * 1.6f,
                Depth = 0.35f + Next() * 0.65f
            };
        }

        public void Update(float dt, Rectangle area, Point mouse, bool mouseInside, bool clicked)
        {
            dt = Math.Min(dt, 1f / 20f);
            _time += dt;
            _area = area;

            var m = new Vector2(mouse.X, mouse.Y);
            var center = new Vector2(area.X + area.Width / 2f, area.Y + area.Height / 2f);
            var wantParallax = mouseInside ? (m - center) / Math.Max(1f, area.Width) : Vector2.Zero;
            _parallax = Vector2.Lerp(_parallax, wantParallax, 1f - (float)Math.Exp(-2f * dt));

            for (int i = 0; i < _stars.Length; i++)
            {
                ref var s = ref _stars[i];

                //keeps them drifting even if you do nothing
                float driftX = (float)Math.Sin(_time * 0.15f + s.Phase) * 6f * s.Depth;
                float driftY = (float)Math.Cos(_time * 0.12f + s.Phase * 1.7f) * 6f * s.Depth;
                var home = new Vector2(
                    area.X + s.Home.X * area.Width + driftX,
                    area.Y + s.Home.Y * area.Height + driftY);
                home += _parallax * 60f * s.Depth;

                var accel = (home - s.Pos) * 5.5f - s.Vel * 3.2f;

                if (mouseInside)
                {
                    var away = s.Pos - m;
                    float d = away.Length();
                    if (d < PushRadius)
                    {
                        if (d < 0.5f) away = new Vector2(1, 0);
                        else away /= d;
                        float k = 1f - d / PushRadius;
                        accel += away * (k * k * 5200f * s.Depth);
                    }

                    if (clicked && d < 320f)
                    {
                        if (d > 0.5f) away = (s.Pos - m) / d;
                        s.Vel += away * (1f - d / 320f) * 700f * s.Depth;
                    }
                }

                s.Vel += accel * dt;
                s.Pos += s.Vel * dt;
            }
        }

        private void DrawLinks(Gfx g, float intensity)
        {
            var color = new Color(150, 152, 162);
            for (int i = 0; i < _stars.Length; i++)
            {
                for (int j = i + 1; j < _stars.Length; j++)
                {
                    var a = _stars[i].Pos;
                    var b = _stars[j].Pos;
                    float distSq = (a - b).LengthSquared();
                    if (distSq > LinkDistance * LinkDistance) continue;

                    float closeness = 1f - (float)Math.Sqrt(distSq) / LinkDistance;
                    g.Line(a, b, color * (closeness * closeness * 0.30f * intensity), 1f);
                }
            }
        }

        public void Draw(Gfx g, float intensity, bool links, Point mouse, bool mouseInside)
        {
            if (intensity <= 0.01f) return;

            if (links) DrawLinks(g, intensity);

            for (int i = 0; i < _stars.Length; i++)
            {
                var s = _stars[i];
                float tw = 0.62f + 0.38f * (float)Math.Sin(_time * s.TwinkleSpeed + s.Phase);
                float bright = tw * (0.45f + 0.55f * s.Depth) * intensity;
                var col = new Color(232, 233, 238);
                if (s.Size > 2f) g.Glow(s.Pos, s.Size * 5f, col * (0.35f * bright));
                g.Disc(s.Pos, s.Size, col * bright);
                if (s.Size > 2.1f)
                    g.Sparkle(s.Pos, s.Size * 3.2f, col * (0.55f * bright), 1f);
            }

            if (mouseInside)
            {
                var m = new Vector2(mouse.X, mouse.Y);
                g.Glow(m, PushRadius, Color.White * (0.045f * intensity));
            }
        }
    }
}
