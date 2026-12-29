using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using static FluentGpu.Dsl.Ui;

namespace Wavee.Themes.WinUi;

/// <summary>The sidebar is occupied. Keep the library's real route choices above its current page.</summary>
internal sealed class RecordRoomLibrary : Component
{
    // The full library strip takes the place of the narrower in-page kind switcher.
    internal static readonly Context<Func<bool>?> Hosted = new(null);
    readonly Signal<int> _selected = new(0);

    public override Element Render()
    {
        var band = UseProps<BandProps>();
        var chrome = band.Chrome.Value;
        if (chrome is null || band.ChromeIsDetail?.Invoke() == true || !chrome.Views.Any(v => v.Id == "liked"))
            return new BoxEl { Height = 0f, Shrink = 0f };
        var tabs = chrome.Views;
        var labels = new string[tabs.Count];
        int current = 0;
        for (int i = 0; i < tabs.Count; i++)
        {
            labels[i] = tabs[i].Label;
            if (tabs[i].Current) current = i;
        }
        UseEffect(() => _selected.SetIfChanged(current), DepKey.From(current));
        var selector = SelectorBar.Create(labels, _selected, onChange: i =>
        {
            if ((uint)i < (uint)tabs.Count) tabs[i].Go();
        }, style: R.Type.FacetCompactStyle with { ShowPill = true });
        return ScrollView(new BoxEl
        {
            Direction = 0, AlignItems = FlexAlign.Center, Padding = RecordRoomRules.Sides, Children = [selector],
        }, horizontal: true) with
        {
            Grow = 0f, Height = WinUiTiers.ToolbarH, AutoEdgeFade = true, SuppressScrollBar = true,
            ScrollKey = "room.library.tabs", MinWidth = 0f,
        };
    }
}
