// ── Shell/StageModel.cs ────────────────────────────────────────────────────────────────────────────────────────────
// the full-screen player's verbs: what a press of a word, a tile, a button or a key decides (StageState, StageVerbs), over two ports: the stored
// choices (IStagePrefsPort) and the mounted surface (IStageHost)
//
// Role: CORE
//
// A press decides on what is DRAWN (`StageState`), never on what is stored: a song without lyrics draws no panel while Lyrics stays the choice, and
// the press on Lyrics must then mean "open", not "close what nobody sees". Every verb is here once, so the words, the tiles, the menus and the
// keys cannot differ.
//
// The window, the focus scope and the idle machine's lifetime are `ImmersiveService` (`ImmersiveService.cs`).

using PaneKind = Wavee.Stage.PaneKind;
using PictureGroup = Wavee.Stage.PictureGroup;
using PictureKind = Wavee.Stage.PictureKind;

namespace Wavee;

/// <summary>The slice of the stage the verbs decide on: the picture and the panel as drawn, the picture the word Cover returns to, the visualizer.</summary>
public readonly record struct StageState(PictureKind Shown, PictureKind CoverPicture, PaneKind Pane, Visualizer.Kind Face)
{
    /// <summary>The slice off the stage's context, read without subscribing.</summary>
    public static StageState Of(Stage.StageCtx ctx) => new(ctx.PictureNow.Peek(), ctx.CoverPicked.Peek(), ctx.Pane.Peek(), ctx.Kind.Peek());

    /// <summary>The picture a word stands for: the last one of its group.</summary>
    public PictureKind PictureOf(PictureGroup group) => group switch
    {
        PictureGroup.Video => PictureKind.Video,
        PictureGroup.Visualizer => PictureKind.Visualizer,
        _ => CoverPicture,
    };

    /// <summary>The panel after its word is pressed: the open one closes, any other (and any over the list of pictures) opens.</summary>
    public PaneKind PanelAfter(PaneKind pressed) => Stage.PaneRules.Toggle(Pane, pressed);
}

/// <summary>The stage's stored choices, as the verbs write them.</summary>
public interface IStagePrefsPort
{
    void SetPicture(PictureKind picture);
    /// <summary>The panel beside the picture; <paramref name="video"/>: the one beside a music video, a choice of its own.</summary>
    void SetPanel(PaneKind pane, bool video);
    void SetVisualizer(int face);
}

/// <summary>The production port: <c>Prefs.Stage</c>.</summary>
public sealed class StagePrefsPort : IStagePrefsPort
{
    public static readonly StagePrefsPort Shared = new();

    public void SetPicture(PictureKind picture) => Prefs.Stage.SetPicture(picture);
    public void SetPanel(PaneKind pane, bool video) => Prefs.Stage.SetPanel(pane, video);
    public void SetVisualizer(int face) => Prefs.Stage.SetVisualizer(face);
}

/// <summary>What the stage's verbs reach outside the preferences: the surface that is mounted.</summary>
public interface IStageHost
{
    /// <summary>Close the stage (the shared-element flight back to the bar is the host's).</summary>
    void Close(string cause);

    /// <summary>The user acted (the idle machine's reveal).</summary>
    void Activity();

    /// <summary>Go to a route (the shell's).</summary>
    void GoTo(Shell.Route route);

    /// <summary>Show the playing music video while the stage is open (turning it on where it is off), or stop wanting it (it plays on).</summary>
    void WantVideo(bool on);

    /// <summary>Open or close the list of all pictures.</summary>
    void OpenPictures(bool open);

    /// <summary>A visualizer was picked (the always-on diagnostics line).</summary>
    void NotePick(Visualizer.Kind face);
}

/// <summary>What a view can ask of the stage.</summary>
public interface IStageVerbs
{
    /// <summary>Choose a picture.</summary>
    void SetPicture(PictureKind picture);

    /// <summary>A word of the picture's row: its group's last picture.</summary>
    void SetGroup(PictureGroup group);

    /// <summary>A panel's word: opens it, or closes the open one.</summary>
    void TogglePanel(PaneKind pane);

    /// <summary>Open or close the list of all pictures (closing it brings back the panel it stood over).</summary>
    void TogglePictures();

    /// <summary>The previous (−1) or next (+1) visualizer while one is drawn (<paramref name="group"/>: the previous / next group of them).</summary>
    void StepFace(int step, bool group);

    void SetFace(Visualizer.Kind face);

    void Exit();

    void Activity();

    /// <summary>Leave the stage BEFORE navigating (V-U29): the shell's body is collapsed under it.</summary>
    void Navigate(Shell.Route route);
}

public sealed class StageVerbs(IStagePrefsPort prefs, Func<StageState> state, IStageHost host) : IStageVerbs
{
    public void SetPicture(PictureKind picture)
    {
        bool video = picture == PictureKind.Video;
        host.WantVideo(video);
        if (!video) prefs.SetPicture(picture);
        host.Activity();
    }

    public void SetGroup(PictureGroup group) => SetPicture(state().PictureOf(group));

    public void TogglePanel(PaneKind pane)
    {
        var s = state();
        host.OpenPictures(false);
        prefs.SetPanel(s.PanelAfter(pane), video: s.Shown == PictureKind.Video);
        host.Activity();
    }

    public void TogglePictures()
    {
        host.OpenPictures(state().Pane != PaneKind.Pictures);
        host.Activity();
    }

    public void StepFace(int step, bool group)
    {
        var s = state();
        if (step == 0 || s.Shown != PictureKind.Visualizer) return;
        SetFace(group ? Visualizer.Catalog.StepGroup(s.Face, step) : Visualizer.Catalog.Step(s.Face, step));
    }

    public void SetFace(Visualizer.Kind face)
    {
        prefs.SetVisualizer((int)face);
        host.NotePick(face);
    }

    public void Exit() => host.Close("exit-button");

    public void Activity() => host.Activity();

    public void Navigate(Shell.Route route)
    {
        host.Close("navigate");
        host.GoTo(route);
    }

    /// <summary>The same close-then-navigate for a caller that holds only the shared-element <paramref name="begin"/> (a panel's component, a
    /// link) and not the stage's verbs.</summary>
    public static void NavigateClosingStage(Action<string>? begin, Shell.Route route)
    {
        Stage.Close(begin, "navigate");
        Shell.GoTo(route);
    }
}
