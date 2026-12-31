// ── Themes/Common/CommonStageSheet.cs — the two menus of the full-screen player ─────────────────────────────────────
//
// THE PANEL'S SETTINGS open from the button at the end of the panel's words, for the two panels that have any: the lyrics (their size, the second line,
// their timing, the blur) and what plays next (autoplay, crossfade). The sheet stays open while its rows are used; a press beside it closes it, and so
// does another panel. Its button keeps its place beside a panel without settings, unseen.
//
// THE "…" MENU is the song's own menu, the one a right-click on the title opens, with the two switches of the player after it. On a narrow stage it also
// holds the controls the row has no room for.
//
// Both keep the controls on screen while they are open (`StageCtx.MenuOpen`).

using FluentGpu.Animation;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;

using N = Wavee.Themes.Common.CommonPlayerSettingsRules;
using P = Wavee.Themes.Common.CommonStageParts;
using S = Wavee.Themes.Common.CommonStageRules;

namespace Wavee.Themes.Common;

internal static class CommonStageSheet
{
    sealed record Props(StageForegroundProps P);

    // ══ THE PANEL'S SETTINGS ═══════════════════════════════════════════════════════════════

    /// <summary>The button at the end of the panel's words.</summary>
    public static Element Button(StageForegroundProps p) => Embed.Comp(new Props(p), static () => new SettingsButton()) with { Key = "top:settings" };

    sealed class SettingsButton : Component
    {
        readonly Action<NodeHandle> _realized;
        readonly Action _toggle;
        readonly Signal<bool> _up = new(false);   // the sheet is open: its button is lit
        NodeHandle _node;
        OverlayHandle? _open;
        IOverlayService? _overlay;
        StageForegroundProps? _p;

        public SettingsButton()
        {
            _realized = h => _node = h;
            _toggle = Toggle;
        }

        public override Element Render()
        {
            var p = _p = UseProps<Props>().P;
            var st = p.Stage;
            _overlay = UseContext(Overlay.Service);
            var k = StageLook.Of(st);
            var pane = st.Pane.Value;
            UseEffect(() => { if (!Stage.PaneRules.HasSettings(pane)) _open?.Close(); }, DepKey.From((int)pane));
            UseEffect(() => () => _open?.Close(), DepKey.Empty);
            return P.Fades(() => Stage.PaneRules.HasSettings(st.Pane.Value), new BoxEl
            {
                Width = k.L.B, Height = k.L.B, Shrink = 0f,
                Children = [P.Button(in k, Icons.Equalizer, Loc.Get(Strings.Stage.Panel.Settings), _toggle, new StageButton { Soft = true, On = _up.Value, Realized = _realized })],
            });
        }

        void Toggle()
        {
            if (_open is { IsOpen: true } open) { open.Close(); return; }
            if (_overlay is not { } overlay || _p is not { } p) return;
            var opened = overlay.Open(() => _node, () => Embed.Comp(new Props(p), static () => new Settings()), FlyoutPlacement.BottomEdgeAlignedRight,
                new PopupOptions(FocusTrap: true, DismissBehavior: DismissBehavior.LightDismiss, Chrome: PopupChrome.Raw) { ConstrainToRootBounds = true });
            _up.Value = true;
            p.Stage.MenuOpen(true);
            opened.ClosedAction = () =>
            {
                p.Stage.MenuOpen(false);
                if (_open is { } now && !ReferenceEquals(now, opened)) return;   // it was still fading out when the button opened the next one
                _open = null;
                _up.Value = false;
            };
            _open = opened;
        }
    }

    /// <summary>The sheet. It is mounted over the window, so everything it needs comes with its props; its plate is its own, in the song's colours, and
    /// follows them to the next song.</summary>
    sealed class Settings : Component
    {
        static readonly Slider.SliderOptions s_blur = new()
        {
            Min = 0f, Max = 100f, Step = BlurStep, IsThumbToolTipEnabled = true, ThumbToolTipValueConverter = static v => BlurWords((int)MathF.Round(v)),
        };
        const int BlurStep = 5;

        Stage.PaneKind _pane;   // a sheet that closes because its panel went keeps its rows

        static string BlurWords(int v) => v <= 0 ? Loc.Get(Strings.Stage.Options.BlurOff) : v.ToString(System.Globalization.CultureInfo.InvariantCulture);

        public override Element Render()
        {
            var p = UseProps<Props>().P;
            var st = p.Stage;
            var c = st.Colours.Value;
            var style = StageStyle.Active;
            var pane = st.Pane.Value;
            if (Stage.PaneRules.HasSettings(pane)) _pane = pane;
            var face = new PlayerSettingsFace(st.Colours, N.Text, N.Row, N.RowPad, style.ButtonCorner(N.Button), style.Sliders);
            return new BoxEl
            {
                Key = "stage:sheet", Width = S.SheetW, Direction = 1, Margin = new Edges4(0f, S.SheetGap, 0f, 0f), Padding = Edges4.All(S.SheetPad), Corners = CornerRadius4.All(style.SheetCorner),
                Fill = c.Sheet, BorderWidth = 1f, BorderColor = c.Wash, Shadow = Elevation.Flyout, BrushTransitionMs = S.GroundMs, BlocksBackgroundScroll = true,
                Children = _pane == Stage.PaneKind.Queue ? QueueRows(p, face) : LyricRows(p, face, style),
            };
        }

        static Element[] LyricRows(StageForegroundProps p, PlayerSettingsFace face, StageStyle style)
        {
            var st = p.Stage;
            var verbs = p.Settings;
            int layers = Lyrics.Prefs.Available.Value;
            bool translated = (layers & Lyrics.Prefs.HasTranslation) != 0, romanized = (layers & Lyrics.Prefs.HasRomanization) != 0;
            var rows = new List<Element>(6)
            {
                CommonPlayerSettings.Choice(face, "set:size", Loc.Get(Strings.Stage.Panel.TextSize),
                    [Loc.Get(Strings.Stage.Panel.Small), Loc.Get(Strings.Stage.Panel.Medium), Loc.Get(Strings.Stage.Panel.Large)], () => st.LyricsSize.Value, verbs.SetLyricsSize),
                SecondLine(face, "set:translation", translated ? Strings.Stage.Panel.Translation : Strings.Stage.Panel.TranslationNone, Lyrics.Prefs.Translation, Lyrics.Prefs.HasTranslation),
            };
            if (romanized) rows.Add(SecondLine(face, "set:romanization", Strings.Stage.Panel.Romanization, Lyrics.Prefs.Romanization, Lyrics.Prefs.HasRomanization));
            rows.Add(CommonPlayerSettings.Step(face, "set:timing", Loc.Get(Strings.Stage.Panel.Timing), static () => TimingWords(Lyrics.Shift.OffsetMs()),
                Loc.Get(Strings.Stage.Panel.TimingEarlier), Loc.Get(Strings.Stage.Panel.TimingLater), static step => Lyrics.Shift.Nudge(step * Lyrics.Shift.StepMs)));
            if (ThemeHost.Registry.TryGetStyle(StyleKeys.PlayerLyrics, out var lyrics) && lyrics!.Player?.Sigma is not null)
                rows.Add(CommonPlayerSettings.Slide(face, "set:blur", Loc.Get(Strings.Stage.Options.BackgroundBlur), static () => Lyrics.Prefs.BlurStrength(),
                    v => verbs.SetLyricsBlur((int)MathF.Round(v / BlurStep) * BlurStep), s_blur, S.SheetLine));
            rows.Add(CommonPlayerSettings.Command(face, "set:resync", Loc.Get(Strings.Player.ResyncLyrics), st.ResyncLyrics));
            return rows.ToArray();
        }

        /// <summary>One of the two texts a song may bring under its own words: turning one on turns the other off. Whether it is on reads both facts every time, the
        /// song's (<paramref name="bit"/>) and the choice: the sheet stays open into the next song.</summary>
        static Element SecondLine(PlayerSettingsFace face, string key, string label, int mode, int bit)
            => CommonPlayerSettings.Switch(face, key, Loc.Get(label), () => (Lyrics.Prefs.Available.Value & bit) != 0 & Lyrics.Prefs.SecondaryLine() == mode,
                on => Lyrics.Prefs.SetSecondaryLine(on ? mode : Lyrics.Prefs.None), (Lyrics.Prefs.Available.Value & bit) != 0);

        static string TimingWords(int ms)
        {
            string number = (Math.Abs(ms) / 1000f).ToString("0.0", System.Globalization.CultureInfo.CurrentCulture);
            return Strings.Stage.Panel.TimingValue(ms == 0 ? number : (ms > 0 ? "+" : "\u2212") + number);
        }

        static Element[] QueueRows(StageForegroundProps p, PlayerSettingsFace face)
        {
            var queue = p.Queue;
            string length = queue.CrossfadeLength(), note = queue.CrossfadeNote();
            var rows = new List<Element>(3)
            {
                CommonPlayerSettings.Switch(face, "set:autoplay", Loc.Get(Strings.Player.Autoplay), queue.Autoplay, queue.SetAutoplay),
                CommonPlayerSettings.Switch(face, "set:crossfade", Loc.Get(Strings.Player.Crossfade), queue.Crossfade, queue.SetCrossfade, note: note),
            };
            if (length.Length > 0) rows.Add(CommonPlayerSettings.Command(face, "set:length", Loc.Get(Strings.Player.CrossfadeLengthTip), queue.OpenCrossfadeLength, length));
            return rows.ToArray();
        }
    }

    // ══ THE "…" MENU ═══════════════════════════════════════════════════════════════════

    /// <summary>The dots at the start of the controls (at their end on a narrow stage).</summary>
    public static Element More(StageForegroundProps p, in StageLook k) => Embed.Comp(new Props(p), static () => new MoreButton()) with { Key = "dock:more" };

    sealed class MoreButton : Component
    {
        readonly Signal<bool> _up = new(false);

        public override Element Render()
        {
            var p = UseProps<Props>().P;
            var st = p.Stage;
            var k = StageLook.Of(st);
            var overlay = UseContext(Overlay.Service);
            return ToolTip.Wrap((P.Plain(in k, Icons.More, null, new StageButton { On = _up.Value }) with { ClickRequestsContext = true })
                .WithContextMenu(overlay, () => { _up.Value = true; return Menu(p); }, new ContextMenuOptions
                {
                    PointerPlacement = FlyoutPlacement.TopEdgeAlignedLeft, KeyboardPlacement = FlyoutPlacement.TopEdgeAlignedLeft, OnClosed = _ => { _up.Value = false; st.MenuOpen(false); },
                }), Loc.Get(Strings.Stage.Controls.More));
        }

        /// <summary>Asked when it opens: the song's menu as it is now, and the player's own rows after it.</summary>
        static ContextMenuModel? Menu(StageForegroundProps p)
        {
            var st = p.Stage;
            var verbs = p.Settings;
            var song = p.Title.NowPlayingMenu();
            var rows = new List<MenuFlyoutItem>();
            if (song is { } model) rows.AddRange(model.Rows);
            if (st.Layout.Peek().Narrow) NarrowRows(p.Transport, rows);
            if (rows.Count > 0) rows.Add(MenuFlyoutItem.Separator);
            bool colour = MiniPlayer.ColourFromCover(), keep = st.KeepControls.Peek();
            rows.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Mini.ArtColour), colour, () => verbs.SetCoverColour(!colour)));
            rows.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Stage.Controls.Keep), keep, () => verbs.SetKeepControls(!keep)));
            st.MenuOpen(true);
            return new ContextMenuModel(song?.Primary ?? [], rows, song?.Header);
        }

        static void NarrowRows(StageTransportProps t, List<MenuFlyoutItem> rows)
        {
            var f = t.Facts();
            if (rows.Count > 0) rows.Add(MenuFlyoutItem.Separator);
            rows.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Player.Shuffle), f.Shuffle, t.Verbs.ToggleShuffle, Icons.Shuffle, enabled: f.CanTransport && f.ShuffleLock is null));
            rows.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Player.Repeat), f.RepeatOn, t.Verbs.CycleRepeat, f.RepeatOne ? Icons.RepeatOne : Icons.RepeatAll, enabled: f.CanTransport && f.RepeatLock is null));
            bool muted = t.Muted();
            if (VolumeSlider.Settable) rows.Add(MenuFlyoutItem.Toggle(Loc.Get(Strings.Player.Mute), muted, t.ToggleMute, Icons.Mute));
            var device = t.Device();
            t.OpenDevicePicker();
            rows.Add(MenuFlyoutItem.SubMenu(Strings.Player.PlayingOn(device.Name), t.DeviceItems(), device.Glyph));
        }
    }
}
