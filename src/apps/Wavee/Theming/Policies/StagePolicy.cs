// ── Theming/Policies/StagePolicy.cs — what a structure decides about the full-screen player (themes plan 5.5, 3.2) ──────
//
// The full-screen player has three fixed parts in every theme: a PICTURE, a PANEL beside it and the CONTROLS under both. The core allocator
// (`Stage.Layout.Resolve`) places them from one unit of the window, so a 4K stage is a 1440 stage drawn larger and nothing changes form at a
// width. What a structure decides is the PLAN: how wide the picture's column is beside a panel, whether the title keeps to that column or runs
// under both, how tall it is, and the lyrics' type. Everything else a theme draws differently (corners, type, the progress line) is its
// `StageStyle` (Theming\Contracts\StageStyle.cs), which the shared views read.

namespace Wavee.Theming;

/// <summary>A size that follows the stage: <paramref name="Units"/> of the stage's unit, never under <paramref name="Min"/> nor over <paramref name="Max"/> (DIP).</summary>
public readonly record struct StageSize(float Units, float Min, float Max)
{
    /// <summary>The size at the stage's <paramref name="unit"/> (<c>Stage.Layout.U</c>), in whole DIPs: the advances of type at a whole size add up
    /// exactly, so a box that hugs a word is never a hair too narrow for it.</summary>
    public float At(float unit) => MathF.Round(Math.Clamp(Units * unit, Min, Max));

    /// <summary>The same size times <paramref name="scale"/>, ends included.</summary>
    public StageSize Times(float scale) => new(Units * scale, Min * scale, Max * scale);
}

/// <summary>How a structure arranges the stage's three parts. Lengths are units of the stage unless they say DIP.</summary>
public sealed record StagePlan
{
    /// <summary>The picture's column beside an open panel (a square cover fits it, or the height that is left).</summary>
    public float PictureColumn { get; init; } = 36.4f;

    /// <summary>The title runs under the picture AND the panel, which then ends above it (Zune's large title); otherwise it keeps to the
    /// picture's column and the panel runs down to the controls.</summary>
    public bool TitleAcross { get; init; }

    /// <summary>The height kept for the title and the artist, whatever the song: the picture never changes size between songs.</summary>
    public StageSize TitleBlock { get; init; } = new(8f, 72f, 260f);

    /// <summary>Between the picture and the title's block, and between that block and the controls.</summary>
    public float TitleGap { get; init; } = 1.5f;

    public float DockGap { get; init; } = 2.5f;

    /// <summary>A square picture without a panel stands in the middle, its title centred under it; otherwise both keep to the left.</summary>
    public bool Centred { get; init; } = true;

    /// <summary>The lyrics' type: beside a picture, and in the narrower panel beside a video.</summary>
    public StageSize Lyrics { get; init; } = new(2.8f, 21f, 84f);

    public StageSize LyricsBesideVideo { get; init; } = new(1.95f, 20f, 56f);

    /// <summary>Everything wrong with the plan.</summary>
    public IReadOnlyList<string> Validate()
    {
        var problems = new List<string>();
        if (!(PictureColumn >= 10f) || PictureColumn > 42f) problems.Add($"Stage.Plan.PictureColumn must leave the panel its place (10 to 42 units, was {PictureColumn})");
        Check(problems, nameof(TitleBlock), TitleBlock);
        Check(problems, nameof(Lyrics), Lyrics);
        Check(problems, nameof(LyricsBesideVideo), LyricsBesideVideo);
        if (!float.IsFinite(TitleGap) || TitleGap < 0f) problems.Add($"Stage.Plan.TitleGap must be zero or more (was {TitleGap})");
        if (!float.IsFinite(DockGap) || DockGap < 0f) problems.Add($"Stage.Plan.DockGap must be zero or more (was {DockGap})");
        return problems;
    }

    static void Check(List<string> problems, string name, StageSize s)
    {
        if (!(s.Units > 0f) || !(s.Min > 0f) || !(s.Max >= s.Min)) problems.Add($"Stage.Plan.{name} must be positive with its ends in order (was {s})");
    }
}

/// <summary>What a structure decides about the full-screen player.</summary>
public sealed record StagePolicy
{
    /// <summary>The shell before themes: the plan Classic and WinUI share, without the video.</summary>
    public static StagePolicy Default { get; } = new();

    /// <summary>The arrangement.</summary>
    public StagePlan Plan { get; init; } = new();

    /// <summary>The structure draws a music video as the stage's picture, so there is ONE full screen: with a video on, full screen opens the
    /// stage on it, and "video in full screen" opens the same stage. False: a video has a full screen of its own. Appended (contract 1.95).</summary>
    public bool VideoStage { get; init; }

    /// <summary>Everything wrong with the policy (the registry's check).</summary>
    public IReadOnlyList<string> Validate() => Plan.Validate();
}
