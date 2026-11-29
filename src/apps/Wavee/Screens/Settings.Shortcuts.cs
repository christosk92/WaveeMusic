// ── Screens/Settings.Shortcuts.cs — the keyboard shortcuts reference, as data ─────────────────────────────────────────────────────────
//
// A chord the shell binds as a `KeyAccelerator` is spelled from its binding (`ChordOf`), so the reference and a surface's key hint follow it.
// Role: CORE. Help & about › Keyboard shortcuts lists the chords the shell answers to (`SettingsSpec.Help.cs` makes one fact dial per entry,
// `help.shortcuts.<id>`). The app has no rebinding, so the reference offers none.

using FluentGpu.Foundation;

namespace Wavee;

public static partial class Settings
{
    /// <summary>The keyboard section's reference: the chords the shell defines (`Shell.UI.cs`' chords, `OnShellKey`, and the player's own keys, `Shell.PlayerKey`). It is a READ of
    /// what the app answers to: the app has no rebinding, so the section offers none.</summary>
    public static class Shortcuts
    {
        /// <summary>One shortcut: the row id, its words, the chord as it is spoken ("Ctrl+F"), and whether it exists only under a theme with tabs.</summary>
        public sealed record Entry(string Id, string TitleKey, string? CaptionKey, string Chord, bool NeedsTabs = false);

        /// <summary>"Ctrl+F" as the boards' small cap reads it: "Ctrl F". The plus sign itself ("Ctrl++") is the one chord whose separator is also its key.</summary>
        public static string Words(string chord) => chord == "Ctrl++" ? "Ctrl +" : chord.Replace('+', ' ');

        /// <summary>A binding as the reference spells it ("Ctrl+P"): the modifiers, then the key. What a surface that shows a chord's words reads, so
        /// the words follow the binding (the jump layer's key hint).</summary>
        public static string ChordOf(KeyAccelerator chord)
        {
            var sb = new System.Text.StringBuilder(12);
            if ((chord.Mods & KeyModifiers.Ctrl) != 0) sb.Append("Ctrl+");
            if ((chord.Mods & KeyModifiers.Alt) != 0) sb.Append("Alt+");
            if ((chord.Mods & KeyModifiers.Shift) != 0) sb.Append("Shift+");
            if ((chord.Mods & KeyModifiers.Win) != 0) sb.Append("Win+");
            int k = chord.Key;
            if (k is >= Keys.A and <= Keys.Z) sb.Append((char)k);
            else if (k is >= Keys.D0 and <= Keys.D9) sb.Append((char)('0' + (k - Keys.D0)));
            else if (k is >= Keys.F1 and <= Keys.F12) sb.Append('F').Append(k - Keys.F1 + 1);
            else sb.Append(k switch
            {
                Keys.Left => "←", Keys.Right => "→", Keys.Up => "↑", Keys.Down => "↓", Keys.Space => "Space", Keys.Escape => "Esc",
                Keys.Enter => "Enter", Keys.Tab => "Tab", Keys.OemPlus => "+", Keys.OemMinus => "−",
                _ => "#" + k.ToString(System.Globalization.CultureInfo.InvariantCulture),
            });
            return sb.ToString();
        }

        public static readonly Entry[] All =
        [
            new("playPause", Strings.Settings.Keyboard.PlayPause, Strings.Settings.Keyboard.PlayPauseSub, "Space"),
            new("seekBack", Strings.Settings.Keyboard.SeekBack, Strings.Settings.Keyboard.SeekBackSub, "←"),
            new("seekForward", Strings.Settings.Keyboard.SeekForward, Strings.Settings.Keyboard.SeekForwardSub, "→"),
            new("seekBackFine", Strings.Settings.Keyboard.SeekBackFine, null, "Shift+←"),
            new("seekForwardFine", Strings.Settings.Keyboard.SeekForwardFine, null, "Shift+→"),
            new("volumeUp", Strings.Settings.Keyboard.VolumeUp, Strings.Settings.Keyboard.VolumeUpSub, "↑"),
            new("volumeDown", Strings.Settings.Keyboard.VolumeDown, Strings.Settings.Keyboard.VolumeDownSub, "↓"),
            new("previousTrack", Strings.Settings.Keyboard.PreviousTrack, Strings.Settings.Keyboard.TrackSkipSub, "Ctrl+←"),
            new("nextTrack", Strings.Settings.Keyboard.NextTrack, Strings.Settings.Keyboard.TrackSkipSub, "Ctrl+→"),
            new("search", Strings.Settings.Keyboard.Search, null, "Ctrl+F"),
            new("palette", Strings.Settings.Keyboard.Palette, null, "Ctrl+K"),
            new("playlists", Strings.Settings.Keyboard.Playlists, Strings.Settings.Keyboard.PlaylistsSub, ChordOf(Shell.PlaylistJumpChord)),
            new("settings", Strings.Settings.Keyboard.Settings, null, "Ctrl+,"),
            new("newTab", Strings.Settings.Keyboard.NewTab, null, "Ctrl+T", NeedsTabs: true),
            new("back", Strings.Settings.Keyboard.Back, null, "Alt+←"),
            new("forward", Strings.Settings.Keyboard.Forward, null, "Alt+→"),
            new("fullscreen", Strings.Settings.Keyboard.Fullscreen, null, "F11"),
            new("zoomIn", Strings.Settings.Keyboard.ZoomIn, null, "Ctrl++"),
            new("zoomOut", Strings.Settings.Keyboard.ZoomOut, null, "Ctrl+−"),
            new("zoomReset", Strings.Settings.Keyboard.ZoomReset, null, "Ctrl+0"),
            new("escape", Strings.Settings.Keyboard.Escape, null, "Esc"),
        ];
    }
}
