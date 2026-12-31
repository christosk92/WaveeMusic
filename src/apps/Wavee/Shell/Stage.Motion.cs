// ── Shell/Stage.Motion.cs ──────────────────────────────────────────────────────────────────────────────────────────
// Stage.Choreo: the full screen's entrance and its exit as ONE calm motion
//
// Role: CORE
//
// ──────────────────────────────────────────────────────────────────────────────────────────────────────────────────
// The owner (2026-11-11, the What's New footage): moving a video between the docked panel and the full screen must read as one continuous motion,
// "smooth", "soothing", never "sudden", nothing that "stops" mid-way.
//
//   ENTRY. The page under the stage stays laid out and painted until the stage's ground is opaque and the picture has landed (`Covers`, CoverMs: then
//   it collapses, so nothing under the stage costs GPU at rest). On a music video the stage's content comes in BEATS after the video has mostly
//   landed (`StageCtx.Entrance`: beat 1 at ArriveMs, one more every BeatMs; the structure gates each part on its beat, so each mounts on its own
//   frame and plays its own Enter): the open's frames carry the ground and the hollow reservation only, and the glide runs from the first frame.
//   Without a video there is nothing to wait for: the content is there at once, so the cover receives its flight from the bar.
//
//   EXIT. With a video staged Close leaves in two steps: the content fades out first (`Leaving`, LeaveMs), then the video flies home while the ground
//   fades to reveal the page (laid out at its restored size: Close restores the window before the page comes back).
//
// THE VIDEO HOLE (Video.UI.cs rule 1) is untouched: the video is never inside the stage's subtree (it follows a hollow reservation from the video
// layer), so every fade here is on the stage's ground and content, never on an ancestor of the video.
//
// Reduced motion is a value: every delay is 0, the beats land at once.

using FluentGpu.Hooks;
using FluentGpu.Signals;

namespace Wavee;

public static partial class Stage
{
    /// <summary>The full screen's choreography (see the file header): the beats the content enters on, when the page under the stage may collapse, and
    /// the two-step exit.</summary>
    public static class Choreo
    {
        /// <summary>The content's beats: 1 (the title, the shades behind the text, the end card), 2 (the controls and the panel), 3 (the top row). The
        /// first lands when the video's glide has covered most of its way (the stage's entrance spring, response 0.30 s: about 90 % at 180 ms), each
        /// next one BeatMs later: a soft stagger.</summary>
        public const int Beats = 3;
        public const float ArriveMs = 180f, BeatMs = 80f;

        /// <summary>The stage's ground is opaque (its entrance spring has landed) and the video has landed: the page under it collapses.</summary>
        public const float CoverMs = 480f;

        /// <summary>The content's exit before the video flies home (the house exits run 250 ms on FluentStandard: most of it is gone by then).</summary>
        public const float LeaveMs = 150f;

        static readonly Signal<bool> s_covers = new(false), s_leaving = new(false);

        /// <summary>The stage covers the page now (subscribes): mounted, its ground opaque and the video landed. The frame collapses its chrome, content
        /// region and player bar on it (<c>FrameFacts.ChromeMounted</c>); before it the page stays under the fading ground, after Close it is back at
        /// once (laid out at the window's restored size).</summary>
        public static IReadSignal<bool> Covers => s_covers;

        /// <summary>The stage is leaving (subscribes): the content's exit, before the video flies home and the ground fades.</summary>
        public static IReadSignal<bool> Leaving => s_leaving;

        static Machine? s_live;

        /// <summary>The first step of a close while a video is staged: the content leaves now, the rest after <see cref="LeaveMs"/>. False when there is no
        /// such step (no stage mounted, no video, reduced motion): the caller closes at once.</summary>
        internal static bool TryLeave(Action<string>? begin, string cause)
        {
            if (s_leaving.Peek()) return true;
            if (s_live is not { } m || !Picture.ShownPeek() || Design.Reduced) return false;
            s_leaving.Value = true;
            m.ArmLeave(begin, cause);
            return true;
        }

        /// <summary>The close itself (the second step): the page comes back under the stage before the stage unmounts.</summary>
        internal static void Closed() => s_covers.Value = false;

        /// <summary>The mounted stage's machine (SurfaceCore owns it; its two timers are SurfaceCore's hooks).</summary>
        internal sealed class Machine
        {
            readonly StageCtx _ctx;
            readonly Action<Action<string>?, string> _close;
            TimerHandle _beat, _leave;
            double _openedMs = double.NaN;
            bool _staged;             // it opened on a video: the content waits for its beats
            Action<string>? _begin;
            string _cause = "";

            public readonly Action OnBeat, OnLeave;

            public Machine(StageCtx ctx, Action<Action<string>?, string> close)
            {
                _ctx = ctx;
                _close = close;
                OnBeat = Beat;
                OnLeave = () => { if (s_leaving.Peek()) _close(_begin, _cause); };   // the hook's own first arming fires with nothing to close
            }

            /// <summary>The timers, re-bound every render (the handles are the hooks').</summary>
            public void Bind(TimerHandle beat, TimerHandle leave) { _beat = beat; _leave = leave; }

            static float Scale => Design.Reduced ? 0f : 1f;

            /// <summary>The stage mounted: over a video the content waits for its beats; the page stays under the ground until it covers.</summary>
            public void Mount()
            {
                s_live = this;
                s_leaving.Value = false;
                _openedMs = _beat.NowMs;
                _staged = Picture.ShownPeek();
                _ctx.Entrance.Value = _staged ? 0 : Beats;
                s_covers.Value = false;
                Beat();
            }

            public void Unmount()
            {
                if (!ReferenceEquals(s_live, this)) return;
                s_live = null;
                s_covers.Value = false;
                s_leaving.Value = false;
            }

            /// <summary>Advance to every beat that is due, cover the page when its time has come, and arm the timer for what is next.</summary>
            void Beat()
            {
                if (double.IsNaN(_openedMs)) return;
                float k = Scale;
                double t = _beat.NowMs - _openedMs;
                int beat = _staged ? 0 : Beats;
                for (int i = beat + 1; i <= Beats; i++) if (t >= k * (ArriveMs + (i - 1) * BeatMs)) beat = i;
                _ctx.Entrance.SetIfChanged(beat);
                if (t >= k * CoverMs) s_covers.SetIfChanged(true);
                double next = beat < Beats ? k * (ArriveMs + beat * BeatMs) : k * CoverMs;
                if (beat < Beats || !s_covers.Peek()) _beat.RestartIn((float)Math.Max(1.0, next - t));
            }

            public void ArmLeave(Action<string>? begin, string cause)
            {
                _begin = begin;
                _cause = cause;
                _leave.RestartIn(LeaveMs);
            }
        }
    }

    public sealed partial class StageCtx
    {
        /// <summary>The entrance's beat (<see cref="Choreo"/>): 0 when the stage opens on a video, <see cref="Choreo.Beats"/> once all of its content is
        /// in (at once without a video).</summary>
        public readonly Signal<int> Entrance = new(Choreo.Beats);

        /// <summary>A part that enters on <paramref name="beat"/> is in (subscribes): its beat has come and the stage is not leaving. A structure gates each
        /// part of its content on it (the part's Show then plays its own Enter, and its Exit as the stage leaves).</summary>
        public bool In(int beat) => Entrance.Value >= beat && !Choreo.Leaving.Value;
    }
}
