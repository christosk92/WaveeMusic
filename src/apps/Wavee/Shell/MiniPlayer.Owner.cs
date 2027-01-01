// ── Shell/MiniPlayer.Owner.cs ───────────────────────────────────────────────────────────────────────────────────────────
// the mini player's window: how it opens and closes, the swap with the full window, the hot key
//
// Role: SHELL

using FluentGpu;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Hosting;
using FluentGpu.Pal;
using FluentGpu.Pal.Windows;
using FluentGpu.Signals;

namespace Wavee;

public static partial class MiniPlayer
{
    /// <summary>THE single owner of the mini window's lifecycle, mounted once in the shell's top layer; renders nothing. It opens the window
    /// on the <see cref="IsOpen"/> edge (posted out of the reactive flush), swaps the two windows in ONE motion (the open and the return,
    /// below), persists the card's rect where the user leaves it, follows keep-on-top and the theme's material, and holds the global hot key. (A
    /// picked shape and an opened drawer resize it through <see cref="WindowFrame"/>.)
    /// <para>THE SWAP. Both windows move as a whole on the compositor (<see cref="WindowPresentationMotion"/>), never by stepping a window
    /// rect. Open: the mini window is created at its own rect holding invisible and small; when its first frame is on screen it fades in
    /// and grows out of the side that faces the main window's player bar art while the main window fades and settles toward that art,
    /// and the main window is hidden once it has faded. Return: the mini window fades and shrinks back toward the art's side while the
    /// main window is shown holding invisible and, the moment it is on screen, fades in and grows back from its art; the mini window
    /// closes once it has faded. What Windows draws around a window (its frame, shadow and backdrop) keeps the system's own show and hide.
    /// Reduced motion is the same swap as a short cross-fade (<see cref="Rules.ReducedFadeMs"/>, no scale).</para></summary>
    public sealed class Owner : Component
    {
        static readonly Action<FrameStats> s_shellTick = Shell.FrameTick;
        IDetachedVideoWindow? _window;
        bool _openQueued, _unmounted;
        long _deepWas = -1;
        Action<int>? _onHotKey;
        Action<WindowStateChange>? _onMainState;
        bool _mainHidden;
        Action<Action>? _post;
        /// <summary>Bumps on every swap step: a delayed step of an earlier swap (a hide, a close, an effect cleared) finds it moved on.</summary>
        int _swapGen;
        /// <summary>The mini window is fading out on the return; it closes when the fade has landed.</summary>
        bool _leaving;
        /// <summary>The main window was asked to come back and waits for its show edge to start its arrival.</summary>
        bool _mainArrivalPending;
        /// <summary>The main window has left (its departure was started, it may be hidden): its return is an arrival.</summary>
        bool _mainDeparted;
        /// <summary>The main window came back by itself, and its one show edge is what closes the mini player.</summary>
        bool _mainBack;
        /// <summary>The side of the mini window that faces the main window's bar art (fractions of the mini window).</summary>
        Point2 _artSide = new(Rules.ArtX, Rules.ArtY);

        public override Element Render()
        {
            var hooks = UseContext(InputHooks.Current);
            var post = UsePost();
            _post = post;
            UseEffect(() =>
            {
                _onMainState = change =>
                {
                    // The main window is on screen again (our return's show, or any other route): its arrival starts now, from the hold
                    // the return gave it, so the whole of the motion is seen.
                    if (_mainArrivalPending && change.Shown && !change.Current.Parked) StartMainArrival();
                    // The full window coming back by ANY route (the tray, a relaunch, a wavee:// link, a jump-list task, a toast) closes the
                    // mini player: the two never show at once. Our own hide and show pass through here too, harmlessly (closed already, or
                    // not shown).
                    if (!_mainHidden || !IsOpen.Peek() || !(change.Shown || change.Unparked) || change.Current.Parked) return;
                    _mainBack = true;
                    Close("main-shown");
                };
                FluentApp.WindowStateChanged += _onMainState;
                return () => FluentApp.WindowStateChanged -= _onMainState;
            }, DepKey.Empty);

            UseEffect(() =>
            {
                _onHotKey = id => { if (id == Rules.HotKeyId) Toggle("hotkey"); };
                Win32App.HotKeyPressed += _onHotKey;
                bool ok = Win32App.TryRegisterHotKey(FluentApp.WindowHandle, Rules.HotKeyId, Rules.HotKeyMods, Rules.HotKeyVk);
                Log.Info(LogCategory, "hotkey ctrl+alt+m registered=" + ok);
                return () =>
                {
                    _unmounted = true;
                    Win32App.HotKeyPressed -= _onHotKey;
                    Win32App.UnregisterHotKey(Rules.HotKeyId);
                    CloseWindow(animate: false);
                };
            }, DepKey.Empty);

            UseSignalEffect(() =>
            {
                bool open = IsOpen.Value;
                bool alive = _window is { IsOpen: true };
                if (open && (!alive || _leaving))
                {
                    // Opened again while the last return is still fading: that window goes now, the new one opens as usual.
                    if (_leaving) FinishClose();
                    QueueOpen(hooks, post);
                }
                else if (!open && alive && !_leaving) CloseWindow(animate: true);
            });
            UseSignalEffect(() =>
            {
                bool onTop = s_onTop.Value;
                if (_window is { IsOpen: true } w) w.SetTopmost(onTop);
            });
            UseSignalEffect(() =>
            {
                var (m, dark) = s_material.Value;
                if (_window is { IsOpen: true } w) w.SetMaterial(m, dark);
            });
            UseSignalEffect(() =>
            {
                _ = Playback.Current.Value;
                if (_window is { IsOpen: true } w) w.SetTitle(Title());
            });
            return new BoxEl { Width = 0f, Height = 0f, HitTestVisible = false };
        }

        static string Title() => Shell.PlayerBarHost.Props.TitleText() is { Length: > 0 } t ? t + " · Wavee" : "Wavee";

        void QueueOpen(InputHooks hooks, Action<Action> post)
        {
            if (_openQueued) return;
            _openQueued = true;
            post(() =>
            {
                _openQueued = false;
                if (_unmounted || !IsOpen.Peek() || _window is { IsOpen: true }) return;
                Open(hooks);
            });
        }

        void Open(InputHooks hooks)
        {
            EnsurePrefs();
            var restored = default(RectF);
            if (Video.PlacementPersistence.TryLoadRect(Platform.Settings.Get(Platform.Keys.MiniPlayerRect), out float x, out float y, out float w, out float h))
                restored = new RectF(x, y, w, h);
            var (material, dark) = s_material.Peek();
            var request = new DetachedWindowRequest("Wavee", Rules.SizeOf(Rules.Default), new Root(), AlwaysOnTop: s_onTop.Peek(),
                InitialBoundsPx: restored, MinClientSizeDip: new Size2(Rules.MinW, Rules.MinH), NoActivate: true,
                Material: material, MaterialDark: dark, DragAnywhere: true,
                // The form IS the size, so the content follows an edge drag step by step (the engine's default for a composited
                // window holds the old layout until mouse-up); the limits are a floor and a ceiling, nothing else.
                LiveResize: true, MaxClientSizeDip: new Size2(Rules.MaxW, Rules.MaxH),
                // Its whole surface drags it, so a double-click on the picture would be one on a title bar and fill the screen.
                Maximizable: false);
            ResetFrame(null, fresh: true);
            var window = hooks.OpenDetachedWindow?.Invoke(request);
            if (window is null)
            {
                Log.Warn(LogCategory, "open refused (no detached window support)");
                IsOpen.Value = false;
                return;
            }
            _window = window;
            s_live = window;
            s_frame = new WindowFrame(window);
            Track(s_clientDip, s_scale);   // its content may have been laid out before there was a window to move
            _leaving = false;
            int gen = ++_swapGen;
            // The mini window holds invisible and small from its first composed frame: its reveal is the start of the swap, not a pop.
            _artSide = Rules.TowardArt(window.BoundsPx, FluentApp.WindowBoundsPx);
            window.AnimatePresentation(Rules.MiniHold(Motion.ReducedMotion, _artSide));
            s_windowUp.Value = true;
            window.SetTitle(Title());
            window.OnClosed = () =>
            {
                // The OS closed it (Alt+F4, the taskbar): the full window comes back, exactly as "back to Wavee".
                _window = null;
                s_live = null;
                ResetFrame(null, fresh: false);
                _leaving = false;
                s_windowUp.Value = false;
                if (IsOpen.Peek()) IsOpen.Value = false;
                ShowMain();
            };
            window.BoundsChanged = OnBoundsSettled;
            window.OnRevealed = timing =>
            {
                Log.Info(LogCategory, "revealed firstPresentMs=" + timing.FirstPresentMs.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
                if (gen != _swapGen || _window is not { IsOpen: true } live) return;
                // The swap: the mini window arrives while the main window leaves; the main window is hidden once it has faded, so there is
                // never a moment with no Wavee window and never one where the main window vanishes.
                bool reduced = Motion.ReducedMotion;
                var arrive = Rules.MiniIn(reduced, _artSide);
                live.AnimatePresentation(arrive);
                After(arrive.EndMs, () => { if (_window is { IsOpen: true } w && !_leaving) w.AnimatePresentation(WindowPresentationMotion.Identity); });
                if (IsOpen.Peek())
                {
                    var leave = Rules.MainOut(reduced);
                    _mainDeparted = true;
                    FluentApp.AnimateWindowPresentation(leave);
                    After(leave.EndMs, () => { if (IsOpen.Peek()) HideMain(); });
                }
            };
        }

        /// <summary>Run <paramref name="step"/> on the UI thread once <paramref name="motionMs"/> of motion time has passed (stretched by the
        /// engine's animation scale, as the compositor stretches the motion) and the compositor has shown the landing, unless the swap moved
        /// on meanwhile (<paramref name="ofThisSwap"/> false: a window's own landing, which no later swap step cancels).</summary>
        void After(float motionMs, Action step, bool ofThisSwap = true)
        {
            int gen = _swapGen;
            var post = _post;
            if (post is null) { step(); return; }
            float scale = EngineSwitches.AnimScale > 0f ? EngineSwitches.AnimScale : 1f;
            int ms = (int)MathF.Ceiling(motionMs / scale) + Rules.SwapLandMs;
            _ = Task.Delay(ms).ContinueWith(_ => post(() => { if ((!ofThisSwap || gen == _swapGen) && !_unmounted) step(); }), TaskScheduler.Default);
        }

        /// <summary>The window's rect came to rest after a move or a resize: it stays exactly there, and its card's is what reopens. A glide's own steps are
        /// not gestures (it saves where it lands).</summary>
        void OnBoundsSettled(RectF outer)
        {
            if (_window is not { IsOpen: true } || _leaving || s_fresh || s_gliding.Peek()) return;
            Persist(CardOf(outer, s_scale));
        }

        /// <summary>Back to the full window. Animated: the mini window fades and shrinks toward the art's side while the main window comes
        /// back (its arrival starts on its show edge); the mini window closes once it has faded. Not animated (the owner unmounting): at
        /// once.</summary>
        void CloseWindow(bool animate)
        {
            var w = _window;
            if (w is null) { ShowMain(); return; }
            // A close mid-glide saves where the glide was going; otherwise the window reopens exactly where it was left.
            if (!s_fresh) Persist(s_gliding.Peek() ? s_rest : CardOf(w.BoundsPx, s_scale));
            s_gliding.SetIfChanged(false);
            if (!animate || !w.IsOpen) { FinishClose(); ShowMain(); return; }
            _leaving = true;
            ++_swapGen;
            _artSide = Rules.TowardArt(w.BoundsPx, FluentApp.WindowBoundsPx);
            var leave = Rules.MiniOut(Motion.ReducedMotion, _artSide);
            w.AnimatePresentation(leave);
            ShowMain();
            After(leave.EndMs, () => { if (_leaving) FinishClose(); });
        }

        /// <summary>The mini window goes (its return's fade has landed, or at once).</summary>
        void FinishClose()
        {
            var w = _window;
            _window = null;
            s_live = null;
            ResetFrame(null, fresh: false);
            _leaving = false;
            _swapGen++;
            s_windowUp.Value = false;
            if (w is null) return;
            w.FrameCompleted = null;
            w.OnClosed = null;
            w.BoundsChanged = null;
            w.Close();
        }

        void HideMain()
        {
            if (_mainHidden) return;
            if (_deepWas < 0) { _deepWas = HiddenMemoryBudget.DeepDelayMs; HiddenMemoryBudget.DeepDelayMs = Rules.DeepAfterMs; }
            FluentApp.SetWindowVisible(false);
            _mainHidden = true;
            // The shell's frame tick (the fetch drain, the palette's grading debounce, the publish cadence) rides the MAIN window's
            // rendered frames, and a hidden main window renders none: a cover first played while the mini player is the only surface
            // was never graded, so "Colour from the cover" fell back to the system accent. While the main window is hidden, this
            // window's frames are the clock.
            if (_window is { IsOpen: true } w) w.FrameCompleted = s_shellTick;
            Log.Info(LogCategory, "main window hidden");
        }

        /// <summary>The main window comes back. After a departure: shown holding invisible and settled toward its art, then, on its show
        /// edge, it arrives. With no such edge to come it arrives at once: it is still on screen (a return before the open's fade landed), or
        /// it came back by itself (the tray, a link, a second launch), and that was its edge. Otherwise (it never left) only shown and
        /// brought to the front.</summary>
        void ShowMain()
        {
            if (_deepWas >= 0) { HiddenMemoryBudget.DeepDelayMs = _deepWas; _deepWas = -1; }
            if (_window is { } w) w.FrameCompleted = null;
            bool departed = _mainDeparted, atOnce = _mainBack || FluentApp.WindowVisible;
            _mainHidden = _mainDeparted = _mainBack = false;
            if (departed)
            {
                FluentApp.AnimateWindowPresentation(Rules.MainHold(Motion.ReducedMotion));
                _mainArrivalPending = true;
            }
            Tray.Host.ShowWindow();   // un-hide, restore and bring to the front through the engine seam (the tray's door)
            if (departed && atOnce) StartMainArrival();
            Log.Info(LogCategory, "main window shown");
        }

        void StartMainArrival()
        {
            _mainArrivalPending = false;
            var arrive = Rules.MainIn(Motion.ReducedMotion);
            FluentApp.AnimateWindowPresentation(arrive);
            // The main window's own step: the mini window closing meanwhile (which moves the swap on) must not keep it from landing clean.
            After(arrive.EndMs, () => { if (!_mainHidden && !_mainDeparted && !_mainArrivalPending && !IsOpen.Peek()) FluentApp.AnimateWindowPresentation(WindowPresentationMotion.Identity); }, ofThisSwap: false);
        }
    }
}
