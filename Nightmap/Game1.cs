using System;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;

namespace Nightmap
{
    //window + main loop, the actual work happens everywhere else
    public class Game1 : Game
    {
        private readonly GraphicsDeviceManager _graphics;
        private NightmapApp _app;
        private Gfx _gfx;
        private Ui _ui;
        private StarField _stars;
        private Navigator _nav;
        private UiContext _ctx;
        private bool _prevMouseDown;
        private bool _resizing;

        public Game1()
        {
            _graphics = new GraphicsDeviceManager(this)
            {
                PreferredBackBufferWidth = 1280,
                PreferredBackBufferHeight = 800,
                PreferMultiSampling = true     // smooth edges on all the lines and rings
            };
            Content.RootDirectory = "Content";
            IsMouseVisible = true;
            Window.AllowUserResizing = true;
            Window.Title = "Nightmap";
        }

        protected override void Initialize()
        {
            base.Initialize();
            Window.TextInput += (s, e) => _ui?.OnTextInput(e.Character);
            Window.ClientSizeChanged += (s, e) => EnforceMinimumSize();
        }

        //any smaller and the buttons start fighting
        private void EnforceMinimumSize()
        {
            if (_resizing) return;
            var b = Window.ClientBounds;
            if (b.Width >= 1100 && b.Height >= 680) return;
            _resizing = true;
            _graphics.PreferredBackBufferWidth = Math.Max(1100, b.Width);
            _graphics.PreferredBackBufferHeight = Math.Max(680, b.Height);
            _graphics.ApplyChanges();
            _resizing = false;
        }

        //uses the nice fonts if they're there, otherwise just scales ConsoleFont
        private FontSet LoadFonts()
        {
            SpriteFont Try(string name)
            {
                try { return Content.Load<SpriteFont>(name); }
                catch { return null; }
            }

            var console = Content.Load<SpriteFont>("ConsoleFont");
            UiFont Pick(string name, float fallbackScale)
            {
                var f = Try(name);
                return f != null ? new UiFont(f, 1f) : new UiFont(console, fallbackScale);
            }

            return new FontSet
            {
                Body = Pick("UiFont", 1f),
                Small = Pick("UiFontSmall", 0.82f),
                Big = Pick("UiFontBig", 1.45f),
                Title = Pick("UiFontTitle", 3.4f)
            };
        }

        protected override void LoadContent()
        {
            _gfx = new Gfx(GraphicsDevice);
            _ui = new Ui(_gfx, LoadFonts());
            _stars = new StarField(210);
            _app = new NightmapApp();

            _ctx = new UiContext { App = _app, Ui = _ui, G = _gfx, Stars = _stars, Quit = Exit };
            _nav = new Navigator(_ctx);
            _ctx.Nav = _nav;
            _nav.Push(new TitleScreen());

            _ = _app.RunStartupAsync();
        }

        protected override void Update(GameTime gameTime)
        {
            float dt = (float)gameTime.ElapsedGameTime.TotalSeconds;
            var mouse = Mouse.GetState();
            _ui.Update(dt, mouse, Keyboard.GetState());

            _nav.ApplyPending();
            _nav.Tick(dt);

            var screen = _nav.Current;
            if (screen != null)
            {
                screen.Update(dt);

                var view = _gfx.Viewport;
                bool inside = IsActive && view.Contains(_ui.Mouse);
                bool pressed = _ui.MouseDown && !_prevMouseDown;
                if (screen.StarIntensity > 0f) _stars.Update(dt, view, _ui.Mouse, inside, pressed);
            }
            _prevMouseDown = _ui.MouseDown;

            base.Update(gameTime);
        }

        protected override void Draw(GameTime gameTime)
        {
            GraphicsDevice.Clear(Palette.Bg);

            var screen = _nav.Current;
            if (screen != null)
            {
                var view = _gfx.Viewport;
                _ui.Blocked = false;

                _gfx.Begin();
                bool inside = IsActive && view.Contains(_ui.Mouse);
                if (screen.StarIntensity > 0f)
                    _stars.Draw(_gfx, screen.StarIntensity, screen.StarLinks, _ui.Mouse, inside);

                screen.Draw(view);

                _ui.Blocked = false;
                _ui.DrawToasts(view);

                // quick fade-in whenever the screen changes
                if (_nav.Fade < 1f) _gfx.Rect(view, Palette.Bg * (1f - _nav.Fade * _nav.Fade));
                _gfx.End();
            }

            _ui.EndFrame();
            base.Draw(gameTime);
        }
    }
}
