using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;

namespace Nightmap
{
    public sealed class UiContext
    {
        public NightmapApp App;
        public Ui Ui;
        public Gfx G;
        public StarField Stars;
        public Navigator Nav;
        public Action Quit;
    }

    public abstract class Screen
    {
        protected UiContext C;
        public void Bind(UiContext c) => C = c;

        protected NightmapApp App => C.App;
        protected Ui Ui => C.Ui;
        protected Gfx G => C.G;
        protected Navigator Nav => C.Nav;

        public virtual float StarIntensity => 0.3f;
        public virtual bool StarLinks => true;

        public virtual void OnEnter() { }
        public virtual void OnResume() { }          // a screen above this one was popped
        public virtual void Update(float dt) { }
        public abstract void Draw(Rectangle view);
    }

    //stack of screens, changes wait for the next frame so nothing breaks mid-draw
    public sealed class Navigator
    {
        private readonly UiContext _c;
        private readonly List<Screen> _stack = new();
        private readonly Queue<Action> _pending = new();

        public float Fade { get; private set; } = 0f;     // 0 = just switched, 1 = fully visible
        public Screen Current => _stack.Count > 0 ? _stack[_stack.Count - 1] : null;

        public Navigator(UiContext c) { _c = c; }

        public void Push(Screen s) => _pending.Enqueue(() => Add(s));
        public void Replace(Screen s) => _pending.Enqueue(() =>
        {
            if (_stack.Count > 0) _stack.RemoveAt(_stack.Count - 1);
            Add(s);
        });

        public void Pop() => _pending.Enqueue(() =>
        {
            if (_stack.Count <= 1) return;
            _stack.RemoveAt(_stack.Count - 1);
            Fade = 0f;
            Current.OnResume();
        });

        public void Home() => _pending.Enqueue(() =>
        {
            while (_stack.Count > 1) _stack.RemoveAt(_stack.Count - 1);
            Fade = 0f;
            Current.OnResume();
        });

        public T Find<T>() where T : Screen
        {
            for (int i = _stack.Count - 1; i >= 0; i--)
                if (_stack[i] is T t) return t;
            return null;
        }

        private void Add(Screen s)
        {
            s.Bind(_c);
            _stack.Add(s);
            Fade = 0f;
            s.OnEnter();
        }

        public void ApplyPending()
        {
            while (_pending.Count > 0) _pending.Dequeue()();
        }

        public void Tick(float dt) => Fade = Math.Min(1f, Fade + dt * 5f);
    }
}
