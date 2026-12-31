// ── Screens/SettingsSpec.Lyrics.cs — Lyrics & Now playing: the screens you watch while music plays (the dials and their verbs) ────
//
// Role: CORE (settings rework phase 1). Lyrics (the blur, the seek rail's tip, on-device AI lyrics) · Now playing (the player style and
// its finish) · Full screen (the picture, the panel beside it, the controls, the visualizers' settings) · Mini player (its Options).
//
// Every write goes through the epoch it always bumped: the lyrics rows → `Prefs.Lyrics`; the player style and finish → `Prefs.NpvPlayer`
// (the page reads that epoch, no page re-read); the full screen → `Prefs.Stage` through the stage surfaces' own verbs, so a pick made on
// the stage shows here live (and these writes wake the stage); the mini player's options → its own signals, persisted.

using K = Wavee.SettingsRowKind;

namespace Wavee;

public static partial class SettingsSpec
{
    static SettingsCategory LyricsCategory() => new("lyrics", Strings.Settings.Categories.Lyrics.Title,
        Strings.Settings.Categories.Lyrics.Strip, Strings.Settings.Categories.Lyrics.Subtitle, "Microphone",
    [
        Group("lyrics", Strings.Settings.Groups.Lyrics.Text, Strings.Settings.Lyrics.Subtitle,
            // The 0..100 slider (0 turns the blur off); there is no Auto choice.
            Make("lyrics.blur", K.Slider, Strings.Settings.Appearance.LyricsBlur,
                SettingsWriter.OfSlider("lyrics.blur", SettingsVerbs.SetLyricsBlur), legacy: ["lyricsBlur"], glyph: "Filter",
                captionKey: Strings.Settings.Appearance.LyricsBlurSub,
                value: s => (float)Prefs.Lyrics.FromStored(s.Get(Platform.Keys.LyricsBlurStrength)),
                contexts: [SettingsSurfaces.StageOptions, SettingsSurfaces.LyricsPane]),
            // The seek rail's lyric tip (the line sung at the time under the pointer); the rails read `Prefs.Lyrics`' epoch.
            Make("lyrics.seekTip", K.Toggle, Strings.Settings.Appearance.LyricsSeekTip,
                SettingsWriter.OfToggle("lyrics.seekTip", SettingsVerbs.SetLyricsSeekTip), legacy: ["lyricsSeekTip"], glyph: "MusicNote",
                captionKey: Strings.Settings.Appearance.LyricsSeekTipSub, value: BoolOf(Platform.Keys.LyricsSeekTip)),
            // On-device AI lyrics (AiLyrics.UI.Settings.cs): the card is the AI module's own state machine; its switches are dials
            // here, its per-language and per-file verbs stay the module's.
            Make("lyrics.ai", K.Toggle, Strings.Settings.Lyrics.Ai.Title,
                SettingsWriter.OfToggle("ai.enabled", SettingsVerbs.SetAiLyricsEnabled), legacy: ["aiLyrics"], glyph: "RefineSparkle",
                aliases: ["ai", "npu"]),
            Make("lyrics.ai.wordSync", K.Toggle, Strings.Settings.Lyrics.Ai.WordSync,
                SettingsWriter.OfToggle("ai.wordSync", on => SettingsVerbs.SetAiPref(Platform.Keys.AiLyricsWordSync, on)),
                legacy: ["aiWordSync"], parent: "lyrics.ai", glyph: "Font",
                captionKey: Strings.Settings.Lyrics.Ai.WordSyncSub, value: BoolOf(Platform.Keys.AiLyricsWordSync)),
            Make("lyrics.ai.plainText", K.Toggle, Strings.Settings.Lyrics.Ai.PlainText,
                SettingsWriter.OfToggle("ai.plainText", on => SettingsVerbs.SetAiPref(Platform.Keys.AiLyricsPlainText, on)),
                legacy: ["aiPlainText"], parent: "lyrics.ai", glyph: "Document",
                captionKey: Strings.Settings.Lyrics.Ai.PlainTextSub, value: BoolOf(Platform.Keys.AiLyricsPlainText)),
            Make("lyrics.ai.batterySaver", K.Toggle, Strings.Settings.Lyrics.Ai.BatterySaver,
                SettingsWriter.OfToggle("ai.batterySaver", on => SettingsVerbs.SetAiPref(Platform.Keys.AiLyricsOnBatterySaver, on)),
                legacy: ["aiBatterySaver"], parent: "lyrics.ai", glyph: "Clock",
                captionKey: Strings.Settings.Lyrics.Ai.BatterySaverSub, value: BoolOf(Platform.Keys.AiLyricsOnBatterySaver)),
            Make("lyrics.ai.languages", K.Composite, Strings.Settings.Lyrics.Ai.Languages,
                SettingsWriter.Owned("AiLyrics.InstallLanguage/RemoveLanguage"), legacy: ["aiLanguages"], parent: "lyrics.ai", glyph: "LocaleLanguage"),
            Make("lyrics.ai.files", K.Composite, Strings.Settings.Lyrics.Ai.Files,
                SettingsWriter.Owned("AiLyrics.OpenFolder/RemoveFiles"), legacy: ["aiFiles"], parent: "lyrics.ai", glyph: "Folder")),

        Group("nowPlaying", Strings.Settings.Groups.Lyrics.NowPlaying, Strings.Settings.NowPlaying.Subtitle,
            // The player style, the same setting the now-playing style chip changes.
            Make("lyrics.playerStyle", K.Choice, Strings.Settings.Appearance.NpvStyle,
                SettingsWriter.OfChoice("npv.style", SettingsVerbs.SetNpvStyle), legacy: ["npvStyle"], glyph: "Settings",
                captionKey: Strings.Settings.Appearance.NpvStyleSub, value: _ => Rail.PlayerPrefs.Style(),
                contexts: [SettingsSurfaces.NowPlayingPicker], choices: Array.ConvertAll(Rail.PlayerCatalog.Styles, static s => s.NameKey)),
            // The style's finish (Vinyl, Pocket): the style picker's swatches, composed only for a style that has one.
            Make("lyrics.playerStyle.finish", K.Choice, Strings.Settings.NowPlaying.Finish,
                SettingsWriter.OfChoice("npv.finish", SettingsVerbs.SetNpvFinish), parent: "lyrics.playerStyle", glyph: "Brush",
                captionKey: Strings.Settings.NowPlaying.FinishSub, value: _ => Rail.PlayerPrefs.Finish(Rail.PlayerPrefs.Style()),
                visible: static _ => Rail.PlayerCatalog.ById(Rail.PlayerPrefs.StylePeek()).HasFinish,
                contexts: [SettingsSurfaces.NowPlayingPicker], liveChoices: FinishNames)),

        Group("fullScreen", Strings.Settings.Groups.Lyrics.FullScreen, Strings.Stage.Settings.Subtitle,
            Make("lyrics.stage.picture", K.Choice, Strings.Stage.Pictures.Title,
                SettingsWriter.OfChoice("stage.picture", SettingsVerbs.SetStagePicture), legacy: ["stageLayout"], glyph: "Picture",
                captionKey: Strings.Stage.Settings.PictureSub, value: _ => (int)Prefs.Stage.Picture(),
                contexts: [SettingsSurfaces.StageGallery], choices: PictureNames()),
            Make("lyrics.stage.visualizer", K.Choice, Strings.Stage.Settings.Visualizer,
                SettingsWriter.OfChoice("stage.visualizer", SettingsVerbs.SetStageVisualizer), legacy: ["stageVisualizer"], glyph: "Equalizer",
                captionKey: Strings.Stage.Settings.VisualizerSub, value: _ => Settings.VisualizerIndex(),
                contexts: [SettingsSurfaces.StageGallery], aliases: ["visualiser"], choices: VisualizerChoices()),
            // The picture's own options, under it in the list of pictures: the spectrum of a cover or the photo, the photo's pan and zoom and its
            // dimming. Each is composed only for the pictures that use it.
            Make("lyrics.stage.spectrum", K.Segmented, Strings.Stage.Pictures.Spectrum,
                SettingsWriter.OfChoice("stage.spectrum", SettingsVerbs.SetStageSpectrum), parent: "lyrics.stage.picture", glyph: "Volume",
                value: _ => (int)Prefs.Stage.Spectrum(), visible: static _ => Stage.PictureRules.TakesSpectrum(Prefs.Stage.Picture()),
                contexts: [SettingsSurfaces.StageGallery]),
            Make("lyrics.stage.heroMotion", K.Toggle, Strings.Stage.Options.HeroMotion,
                SettingsWriter.OfToggle("stage.heroMotion", SettingsVerbs.SetStageHeroMotion), parent: "lyrics.stage.picture", glyph: "Zoom",
                value: BoolOf(Platform.Keys.StageHeroMotion), visible: static _ => Prefs.Stage.Picture() == Stage.PictureKind.Artist,
                enabled: static _ => Design.Reduced ? SettingsEnablement.Off(Strings.Stage.Options.HeroMotionReduced) : SettingsEnablement.On,
                contexts: [SettingsSurfaces.StageGallery]),
            Make("lyrics.stage.heroDim", K.Slider, Strings.Stage.Options.HeroDim,
                SettingsWriter.OfSlider("stage.heroDim", SettingsVerbs.SetStageHeroDim), parent: "lyrics.stage.picture", glyph: "Sun",
                value: _ => (float)Prefs.Stage.HeroDim(), visible: static _ => Prefs.Stage.Picture() == Stage.PictureKind.Artist,
                contexts: [SettingsSurfaces.StageGallery]),
            Make("lyrics.stage.panel", K.Choice, Strings.Stage.Panel.Title,
                SettingsWriter.OfChoice("stage.panel", SettingsVerbs.SetStagePanel), glyph: "SplitView",
                captionKey: Strings.Stage.Settings.PanelSub, value: _ => (int)Prefs.Stage.Panel(), contexts: [SettingsSurfaces.StageOptions],
                choices: [Strings.Stage.Panel.None, Strings.Stage.Mode.Lyrics, Strings.Stage.Mode.Queue, Strings.Stage.Mode.Artist]),
            Make("lyrics.stage.lyricsSize", K.Segmented, Strings.Stage.Panel.TextSize,
                SettingsWriter.OfChoice("stage.lyricsSize", SettingsVerbs.SetStageLyricsSize), glyph: "Font",
                captionKey: Strings.Stage.Settings.LyricsSizeSub, value: _ => Prefs.Stage.LyricsSize(), contexts: [SettingsSurfaces.StageOptions],
                choices: [Strings.Stage.Panel.Small, Strings.Stage.Panel.Medium, Strings.Stage.Panel.Large]),
            Make("lyrics.stage.keepControls", K.Toggle, Strings.Stage.Controls.Keep,
                SettingsWriter.OfToggle("stage.keepControls", SettingsVerbs.SetStageKeepControls), glyph: "Pin",
                captionKey: Strings.Stage.Settings.KeepControlsSub, value: BoolOf(Platform.Keys.StageKeepControls), contexts: [SettingsSurfaces.StageOptions]),
            Make("lyrics.stage.sensitivity", K.Slider, Strings.Stage.Settings.Sensitivity,
                SettingsWriter.OfSlider("stage.sensitivity", SettingsVerbs.SetStageSensitivity), legacy: ["stageSensitivity"], glyph: "Audio",
                captionKey: Strings.Stage.Settings.SensitivitySub, value: _ => Prefs.Stage.Sensitivity(),
                contexts: [SettingsSurfaces.StageGallery]),
            Make("lyrics.stage.lyricsOverlay", K.Toggle, Strings.Stage.Settings.LyricsOverlay,
                SettingsWriter.OfToggle("stage.lyricsOverlay", on => SettingsVerbs.SetStageToggle(Platform.Keys.StageLyricsOverlay, on)),
                legacy: ["stageLyricsOverlay"], glyph: "Document",
                captionKey: Strings.Stage.Settings.LyricsOverlaySub, value: BoolOf(Platform.Keys.StageLyricsOverlay),
                contexts: [SettingsSurfaces.StageGallery]),
            Make("lyrics.stage.syncOffset", K.Slider, Strings.Stage.Settings.SyncOffset,
                SettingsWriter.OfSlider("stage.syncOffset", SettingsVerbs.SetStageSyncOffset), legacy: ["stageSyncOffset"], glyph: "Clock",
                captionKey: Strings.Stage.Settings.SyncOffsetSub, value: _ => (float)Prefs.Stage.SyncOffsetMs(),
                contexts: [SettingsSurfaces.StageGallery]),
            Make("lyrics.stage.calm", K.Toggle, Strings.Stage.Settings.Calm,
                SettingsWriter.OfToggle("stage.calm", on => SettingsVerbs.SetStageToggle(Platform.Keys.StageCalm, on)),
                legacy: ["stageCalm"], glyph: "RefineSparkle",
                captionKey: Strings.Stage.Settings.CalmSub, value: BoolOf(Platform.Keys.StageCalm),
                contexts: [SettingsSurfaces.StageGallery]),
            Make("lyrics.stage.moments", K.Toggle, Strings.Stage.Settings.Moments,
                SettingsWriter.OfToggle("stage.moments", on => SettingsVerbs.SetStageToggle(Platform.Keys.StageMoments, on)),
                legacy: ["stageMoments"], glyph: "Brush",
                captionKey: Strings.Stage.Settings.MomentsSub, value: BoolOf(Platform.Keys.StageMoments),
                contexts: [SettingsSurfaces.StageGallery])),

        // The mini player's Options panel: the same writers (each loads the mini player's prefs first, so a write from here before the
        // window ever opened keeps the other two).
        Group("miniPlayer", Strings.Settings.Groups.Lyrics.MiniPlayer, null,
            Make("lyrics.mini.face", K.Picker, Strings.Mini.Face,
                SettingsWriter.OfChoice("mini.face", SettingsVerbs.SetMiniFace), glyph: "Picture",
                value: s => PlayerPictures.IndexOf(PlayerPictures.FromStored(s.Get(Platform.Keys.MiniPlayerFace))), contexts: [SettingsSurfaces.MiniPlayerOptions],
                aliases: ["pip"], choices: PlayerPictures.NameKeys()),
            Make("lyrics.mini.onTop", K.Toggle, Strings.Mini.OnTop,
                SettingsWriter.OfToggle("mini.onTop", SettingsVerbs.SetMiniOnTop), glyph: "Pin",
                value: BoolOf(Platform.Keys.MiniPlayerOnTop), contexts: [SettingsSurfaces.MiniPlayerOptions], aliases: ["pip"]),
            // Both players' colours, per theme: the active theme's slot of the mask, with that theme's default (its mini player style).
            Make("lyrics.mini.artColour", K.Toggle, Strings.Mini.ArtColour,
                SettingsWriter.OfToggle("mini.artColour", SettingsVerbs.SetMiniArtColour), glyph: "Brush",
                value: s => MiniPlayer.ArtColourForActiveTheme(s.Get(Platform.Keys.MiniPlayerArtColour)), contexts: [SettingsSurfaces.MiniPlayerOptions, SettingsSurfaces.StageOptions])),
    ]);

    /// <summary>The finish dial's words: the chosen player style's finishes, in their persisted order (the indexes its value and writer use; none for a
    /// style without one, where the dial is not composed).</summary>
    static IReadOnlyList<string> FinishNames()
    {
        var finishes = Rail.PlayerCatalog.ById(Rail.PlayerPrefs.StylePeek()).Finishes;
        var names = new string[finishes.Length];
        for (int i = 0; i < names.Length; i++) names[i] = FluentGpu.Localization.Loc.Get(finishes[i].LabelKey);
        return names;
    }

    /// <summary>The faces the visualizer dial offers (the gallery's shown faces, in gallery order), as loc keys.</summary>
    static string[] VisualizerChoices()
    {
        var shown = Visualizer.Catalog.Shown;
        var keys = new string[shown.Length];
        for (int i = 0; i < keys.Length; i++) keys[i] = Visualizer.NameKey(shown[i]);
        return keys;
    }

    /// <summary>The pictures the picture dial offers (the full screen's list, without the music video, which is no stored choice), as loc keys.</summary>
    static string[] PictureNames()
    {
        var names = new string[Stage.PictureRules.Stored];
        for (int i = 0; i < names.Length; i++) names[i] = Stage.PictureRules.NameKey((Stage.PictureKind)i);
        return names;
    }
}

public static partial class SettingsVerbs
{
    // ── Lyrics ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Writes the 0..100 value (0 = off). An unchanged value writes nothing.</summary>
    public static bool SetLyricsBlur(float v)
    {
        int strength = Math.Clamp((int)MathF.Round(v), 0, 100);
        if (Platform.Settings.Get(Platform.Keys.LyricsBlurStrength) == strength) return false;
        Prefs.Lyrics.SetBlurStrength(strength);
        return true;
    }

    /// <summary>The seek rail's lyric tip: persist and bump the lyrics epoch (the rails re-read it); the page re-reads.</summary>
    public static bool SetLyricsSeekTip(bool on)
    {
        Prefs.Lyrics.SetSeekTip(on);
        return true;
    }

    /// <summary>The on-device AI lyrics master switch (the host answers; the card swaps its arm).</summary>
    public static bool SetAiLyricsEnabled(bool on)
    {
        AiLyrics.SetEnabled(on);
        return false;
    }

    /// <summary>An AI behaviour switch, written through <c>Prefs.AiLyrics.Set</c> so the driver's epoch re-evaluates the song.</summary>
    public static bool SetAiPref(SettingKey<bool> key, bool on)
    {
        Prefs.AiLyrics.Set(key, on);
        return false;
    }

    // ── Now playing (the rail's adapter logs the source; the page reads its epoch) ───────────────────────────────────

    public static bool SetNpvStyle(int index)
    {
        Shell.DeckPrefs.SetStyle(index, Shell.DeckPrefSource.Settings);
        return false;
    }

    /// <summary>The stored style's finish (the style picker's swatch writer); a style without a finish ignores it.</summary>
    public static bool SetNpvFinish(int index)
    {
        Shell.DeckPrefs.SetFinish(Rail.PlayerPrefs.StylePeek(), index, Shell.DeckPrefSource.Settings);
        return false;
    }

    // ── Full screen (every write wakes the stage through `Prefs.Stage`) ─────────────────────────────────────────────

    public static bool SetStageVisualizer(int index)
    {
        if ((uint)index < (uint)Visualizer.Catalog.ShownCount) Prefs.Stage.SetVisualizer((int)Visualizer.Catalog.Shown[index]);
        return false;
    }

    /// <summary>The picture (one of the cover's kind is also what the word Cover returns to).</summary>
    public static bool SetStagePicture(int index)
    {
        if ((uint)index < Stage.PictureRules.Stored) Prefs.Stage.SetPicture((Stage.PictureKind)index);
        return true;
    }

    /// <summary>The panel beside it. A music video keeps a panel of its own, chosen on the full screen.</summary>
    public static bool SetStagePanel(int index)
    {
        if ((uint)index < Stage.PaneRules.Stored) Prefs.Stage.SetPanel((Stage.PaneKind)index, video: false);
        return false;
    }

    public static bool SetStageLyricsSize(int size)
    {
        StageSettingsVerbs.Shared.SetLyricsSize(size);
        return false;
    }

    public static bool SetStageKeepControls(bool on)
    {
        StageSettingsVerbs.Shared.SetKeepControls(on);
        return true;
    }

    public static bool SetStageSensitivity(float v)
    {
        Prefs.Stage.SetSensitivity(v);
        return false;
    }

    /// <summary>Lyrics overlay · Calm motion · Change with the music: persist, wake the stage, re-read the page.</summary>
    public static bool SetStageToggle(SettingKey<bool> key, bool on)
    {
        Platform.Settings.Set(key, on);
        Prefs.Stage.Bump();
        return true;
    }

    /// <summary>The spectrum offset snaps to 10 ms, persists, and is pushed to the audio host.</summary>
    public static bool SetStageSyncOffset(float v)
    {
        int ms = (int)MathF.Round(v / 10f) * 10;
        Prefs.Stage.SetSyncOffsetMs(ms);
        Playback.Audio.SetSpectrumOffsetMs(ms);
        return false;
    }

    /// <summary>The spectrum with a cover or the photo (Bars · Ring · Line · Off): the picture list's writer.</summary>
    public static bool SetStageSpectrum(int style)
    {
        StageSettingsVerbs.Shared.SetSpectrum(style);
        return false;
    }

    /// <summary>The photo's "Slow pan and zoom": the picture list's writer; the page re-reads.</summary>
    public static bool SetStageHeroMotion(bool on)
    {
        StageSettingsVerbs.Shared.SetHeroMotion(on);
        return true;
    }

    /// <summary>The photo's dimming (0..100 %): the picture list's writer.</summary>
    public static bool SetStageHeroDim(float percent)
    {
        StageSettingsVerbs.Shared.SetHeroDim((int)MathF.Round(percent));
        return false;
    }

    // ── Mini player (its Options panel's writers) ────────────────────────────────────────────────────────────────────

    /// <summary>The mini player's picture, by its place in the list both players offer.</summary>
    public static bool SetMiniFace(int index)
    {
        MiniPlayer.ChoosePicture(PlayerPictures.List(video: false)[index]);
        return true;
    }

    public static bool SetMiniOnTop(bool on)
    {
        MiniPlayer.SetOnTop(on);
        return true;
    }

    /// <summary>"Colour from the cover" for the ACTIVE theme (its slot of the mask), both players; the page re-reads.</summary>
    public static bool SetMiniArtColour(bool on)
    {
        MiniPlayer.SetArtColourForActiveTheme(on);
        return true;
    }
}
