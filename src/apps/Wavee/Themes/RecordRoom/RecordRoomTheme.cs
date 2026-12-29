using Wavee.Themes.Classic;
using Wavee.Themes.WinUi;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.RecordRoom;

/// <summary>A listening-first composition of the WinUI family with its own settings and pane state.</summary>
public static class RecordRoomTheme
{
    public const string Id = "recordroom";

    public static ThemeManifest Manifest { get; } = new(
        Id, Strings.Theme.Recordroom.Name, ContractVersion.Major, ContractVersion.Minor,
        RecordRoomStructure.LayerId, WinUiStyle.LayerId, InheritsFrom: null, ThemeAvailability.Public,
        new ThemePreview("themes/recordroom-light.jpg", "themes/recordroom-dark.jpg"),
        Strings.Theme.Recordroom.Description);

    public static ThemeComposition Create()
    {
        ThemeInspection.RegisterLintGuide(Id, new WinUiLintGuide());
        var shared = new WinUiStructure(standIn: static views => new ClassicStructure().Register(views));
        return new ThemeComposition(Manifest, new RecordRoomStructure(shared), WinUiStyle.Create(),
            DefaultOverrides: new Dictionary<string, object> { [WinUiStructure.Tabs.Id] = false });
    }
}
