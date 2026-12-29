using FluentGpu.Dsl;
using FluentGpu.Foundation;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

internal static class RecordRoomRules
{
    // Use the real sidebar splitter and per-theme width store. Below Standard the usual
    // WinUI rail/drawer and bottom transport take over. A floating auxiliary pane never
    // subtracts a second column from the page while lyrics or queue occupy the first.
    private const float MinPane = 352f;
    private static readonly PanelTierRule Floating = new(PanelPlacement.Float);

    public static ThemePolicies Policies(ThemePolicies basis) => basis with
    {
        NavPane = basis.NavPane with
        {
            Resizable = true, ContentFloorW = WinUiTiers.ContentFloorW,
            MinWidth = MinPane, DefaultWidth = MinPane, MaxWidth = NavPanePolicy.Default.MaxWidth,
            HugeWidth = 416f,
        },
        Panel = basis.Panel with { Tiers = [new(PanelPlacement.Sheet), Floating, Floating, Floating] },
    };

    public static bool Expanded(in TierFacts tier, float pane) =>
        tier.Window >= WidthTier.Standard && tier.ViewportHeight >= 560f && pane >= MinPane;

    public const float Pad = 20f, Gap = 8f, Play = 48f, Thumb = 48f, Title = 28f, TitleLine = 36f;
    public const float CoverRatio = 1.35f, DiscRatio = .97f;
    public static readonly Edges4 Inset = new(Pad, Gap, Pad, Gap);
    public static readonly Edges4 Sides = new(Pad, 0f, Pad, 0f);
    public static GradientSpec? Wash(string? source)
    {
        if (string.IsNullOrEmpty(source)) return null;
        var ink = WinUiHeroWash.Of(source);
        return new GradientSpec(GradientShape.Radial, 0f,
            [new(0f, ink with { A = .14f }), new(.54f, ink with { A = .055f }), new(1f, ink with { A = 0f })])
        {
            RadialCenter = new Point2(.5f, .43f), RadialRadius = new Point2(.85f, .46f),
        };
    }
    public static float StageWidth(float width, float height, bool picking) =>
        MathF.Floor(Math.Clamp(height - (picking ? 398f : 370f), 120f, MathF.Max(120f, width - Pad * 2f)));

    private static ColorF Grey(float level) => new(level, level, level, 1f);
    private static readonly string Grooves = System.IO.Path.Combine(AppContext.BaseDirectory, "assets", "deck", "grooves-1024.png");
    public static readonly ShadowSpec PaperShadow = new(18f, 6f, 0f, new ColorF(0f, 0f, 0f, .32f));

    // The grooves are Wavee's own deck texture. One image keeps the cover cheap during a splitter drag.
    public static BoxEl Disc(float d) => new()
    {
        Width = d, Height = d, AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.End,
        Corners = Radii.Circle(d), ClipToBounds = true, BorderWidth = 2f, BorderColor = Grey(.045f),
        Gradient = new(GradientShape.Linear, 90f, [new(0f, Grey(.05f)), new(.3f, Grey(.1f)), new(.43f, Grey(.06f)),
            new(.49f, Grey(.24f)), new(.56f, Grey(.08f)), new(.76f, Grey(.025f)), new(1f, Grey(.13f))]),
        Shadow = new(14f, 5f, 0f, new ColorF(0f, 0f, 0f, .23f)),
        ZStack = true, HitTestVisible = false,
        Children =
        [
            new BoxEl
            {
                Opacity = .15f, Children = [new ImageEl
                {
                    Source = Grooves, Width = d, Height = d, Corners = Radii.Circle(d), Fit = ImageFit.Cover,
                    ColorOverlay = Grey(1f), Placeholder = ColorF.Transparent,
                }],
            },
            new BoxEl
            {
                AlignSelf = FlexAlign.Center, JustifySelf = FlexAlign.Center, Width = d * .31f, Height = d * .31f,
                Corners = Radii.Circle(d), Fill = Tok.AccentDefault, BorderColor = Grey(.03f), BorderWidth = 3f,
            },
        ],
    };

    public static bool InPlayer(PanelView panel) => !panel.DockedHere &&
        panel.Body is PanelMode.Queue or PanelMode.Lyrics or PanelMode.NowPlaying;
}
