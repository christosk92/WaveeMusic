using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

/// <summary>Record Room replaces the frame. All other slots, including the compact player, follow WinUI.</summary>
internal sealed class RecordRoomStructure(WinUiStructure shared) : IStandInStructure
{
    internal const string LayerId = "RecordRoom.Structure";
    public string Id => LayerId;
    public RoleSet RequiredRoles => shared.RequiredRoles;
    public bool UsesStandIn => shared.UsesStandIn;

    internal static readonly ToggleOption Sleeve = new("sleeve", Strings.Theme.Recordroom.Sleeve,
        Strings.Theme.Recordroom.SleeveSub, Strings.Theme.Winui.Options.Group.Window, Default: true);

    public ThemeOptionSchema Options { get; } = ThemeOptionSchema.Of(Sleeve, WinUiStructure.Tabs, WinUiStructure.ArtworkInRows);

    public void Register(ViewRegistryBuilder views) => Compose(views, shared.Register);
    public void RegisterOwnViews(ViewRegistryBuilder views) => Compose(views, WinUiStructure.RegisterOwn);

    private static void Compose(ViewRegistryBuilder views, Action<ViewRegistryBuilder> register)
    {
        views.Add(ViewKeys.ShellFrame, WinUiFrame.RecordRoom, "recordroom.shell.frame");
        var reusable = new ViewRegistryBuilder();
        register(reusable);
        views.AddMissing(reusable.Build());
    }

    public ShellCapabilities Capabilities(OptionValues structure) => shared.Capabilities(structure);

    public ThemePolicies Policies(OptionValues structure, in StyleMetrics metrics)
        => RecordRoomRules.Policies(shared.Policies(structure, in metrics));
}
