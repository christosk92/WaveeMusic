using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Scroll.Runtime;
using Wavee.Theming;
using Wavee.Theming.Colours;
using Wavee.Theming.Contracts;
using Wavee.Theming.Roles;
using E = Wavee.Themes.Common.CommonColourEditorRules;

namespace Wavee.Themes.Common;

internal sealed class CommonPalettePicker : Component
{
    private sealed record Props(SettingsBodyRow Row, bool Plain);
    private readonly NodeHandle[] _nodes = new NodeHandle[Math.Max(ColourCatalog.For(ThemeKind.Dark).Length, ColourCatalog.For(ThemeKind.Light).Length) + 2];

    public static bool Matches(SettingsBodyRow row) => row.Id is "appearance.colours.light" or "appearance.colours.dark";

    public static Element Create(SettingsBodyRow row, bool plain = false)
        => Embed.Comp(new Props(row, plain), static () => new CommonPalettePicker());

    public override Element Render()
    {
        var (row, plain) = UseProps<Props>();
        var overlay = UseContext(Overlay.Service);
        var hooks = UseContext(InputHooks.Current);
        var kind = row.Id == "appearance.colours.light" ? ThemeKind.Light : ThemeKind.Dark;
        var specs = ColourCatalog.For(kind);
        _ = ColourChoice.Epoch.Value;
        int selected = SettingsVerbs.ColoursIndex(kind);
        var tiles = new Element[row.Choices.Length];
        var own = ThemeHost.DefinitionFor(ColourPair.None) ?? Tok.Definition;
        var tokens = kind == ThemeKind.Light ? own.Light : own.Dark;
        var stored = ColourChoice.StoredCustom(kind);
        var standard = new ColourSeeds(tokens.FillSolidBase, tokens.FillSolidSecondary, tokens.TextPrimary, tokens.TextSecondary, tokens.AccentDefault);
        for (int i = 0; i < tiles.Length; i++)
        {
            int at = i;
            bool custom = i == tiles.Length - 1;
            var seeds = i == 0 ? standard : custom ? stored ?? ColourChoice.EditorSeeds(kind) : specs[i - 1].Seeds;
            string name = custom && stored is null ? Loc.Get(Strings.Settings.Appearance.ColoursCreate) : row.Choices[i];
            tiles[i] = new BoxEl
            {
                Key = row.Id + ":" + (custom ? "custom" : i == 0 ? "default" : specs[i - 1].Id),
                Direction = 1, Width = E.TileWidth, Gap = Spacing.XS, Padding = Edges4.All(Spacing.S),
                Corners = Radii.ControlAll, BorderWidth = E.SelectedRing,
                BorderColor = i == selected ? Tok.AccentDefault : Tok.StrokeControlDefault,
                Fill = Tok.FillControlDefault, HoverFill = Tok.FillControlSecondary, PressedFill = Tok.FillControlTertiary,
                Focusable = true, Role = AutomationRole.RadioButton, AutomationName = row.Label + ", " + name,
                Cursor = CursorId.Hand, OnRealized = h => _nodes[at] = h,
                OnClick = () =>
                {
                    if (custom) ColourEditor.Open(overlay, kind);
                    else if (row.Writer.Choose!(at)) Settings.Bump();
                },
                OnKeyDown = e =>
                {
                    int step = e.KeyCode switch { 0x25 or 0x26 => -1, 0x27 or 0x28 => 1, _ => 0 };
                    if (step == 0) return;
                    e.Handled = true;
                    var target = _nodes[(at + tiles.Length + step) % tiles.Length];
                    hooks.FocusNode?.Invoke(target, true);
                    Context.Scene?.BringIntoView(target);
                },
                Children =
                [
                    new BoxEl
                    {
                        Height = E.StripHeight, Corners = Radii.ControlAll, ClipToBounds = true,
                        Children = [Swatch(seeds.Ground), Swatch(seeds.Surface), Swatch(seeds.Ink), Swatch(seeds.InkMuted), Swatch(seeds.Accent)],
                    },
                    new TextEl(name) { Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label), Wrap = TextWrap.Wrap },
                ],
            };
        }
        return new BoxEl
        {
            Direction = 1, Gap = Spacing.S, MinWidth = 0f, AlignSelf = FlexAlign.Stretch,
            Padding = plain ? default : Edges4.All(Spacing.M), Corners = Radii.CardAll,
            Fill = plain ? ColorF.Transparent : Tok.FillCardDefault,
            Children =
            [
                new TextEl(row.Label) { Weight = 600, Color = Tok.TextPrimary, Case = R.Case.For(LabelKind.Label) },
                new BoxEl { Wrap = true, Gap = Spacing.S, MinWidth = 0f, Children = tiles },
            ],
        };
    }

    private static BoxEl Swatch(ColorF colour) => new() { Grow = 1f, Fill = colour };
}
