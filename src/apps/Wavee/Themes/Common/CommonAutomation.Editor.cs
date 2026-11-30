using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Signals;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

internal static partial class CommonAutomation
{
    internal static Element Editor(AutomationEditorProps props, in ViewContext ctx)
    {
        var hooks = ctx.Hooks;
        var grouping = hooks.UseSignal(0);
        var schedule = hooks.UseSignal(0);
        var genreOnly = hooks.UseSignal(false);
        var destination = hooks.UseSignal(0);
        var folderHandle = hooks.UseSignal<string?>(null);
        var name = hooks.UseSignal(props.DefaultFolder);
        var below = hooks.UseSignal("10");
        var fill = hooks.UseSignal("30");
        _ = props.Epoch.Value;
        float target = CommonTiers.Target(ctx.Tier().Content);
        bool enabled = !props.Busy.Value;
        bool hasFolder = false;
        List<Element> fields = [];
        if (props.Queue)
        {
            fields.Add(Ui.Body(Copy("queueScope")));
            fields.Add(CommonTouch.TextField(below, Copy("belowMinutes"), float.NaN, target));
            fields.Add(CommonTouch.TextField(fill, Copy("fillMinutes"), float.NaN, target));
        }
        else
        {
            fields.Add(Choices("groupBy", ["byFilters", "byDecade"], grouping, target));
            if (grouping.Value == 0)
                fields.Add(CommonTouch.Check(Copy("genreOnly"), genreOnly, target));
            fields.Add(Choices("mode", ["once", "continuous"], schedule, target));
            fields.Add(Choices("destination", ["newFolder", "existingFolder"], destination, target));
            if (destination.Value == 0)
                fields.Add(CommonTouch.TextField(name, Copy("folderName"), float.NaN, target));
            else
            {
                var model = props.ReadFolders();
                hasFolder = Array.Exists(model.Folders, folder => folder.Handle == folderHandle.Value);
                if (model.Loading) fields.Add(Ui.Body(Copy("status.loading")));
                else if (model.Folders.Length == 0) fields.Add(Ui.Body(Copy("emptyFolders")));
                else fields.Add(HandlePicker(model.Folders, folderHandle, target, nested: true));
            }
        }
        if (props.Error.Value is { } error) fields.Add(Ui.Body(error));
        fields.Add(CommonTouch.Button(Copy("preview"), () => props.Preview(new AutomationDraft(props.Queue,
            grouping.Peek() == 1, genreOnly.Peek(), schedule.Peek() == 1,
            destination.Peek() == 1 ? folderHandle.Peek() : null, name.Peek(), below.Peek(), fill.Peek())),
            target, accent: true, enabled: enabled && (props.Queue || destination.Value == 0 || hasFolder))
            with { Key = "automation-preview" });
        return Dialog(fields);
    }

    internal static Element Repair(AutomationRepairProps props, in ViewContext ctx)
    {
        var query = ctx.Hooks.UseSignal("");
        var selected = ctx.Hooks.UseSignal<string?>(null);
        float target = CommonTiers.Target(ctx.Tier().Content);
        bool enabled = !props.Busy.Value;
        List<Element> rows = [Ui.Subtitle(props.Target), Ui.BodyStrong(Copy("repair." + props.Action))];
        if (props.Reason is { Length: > 0 } reason) rows.Add(Ui.Body(reason));
        if (props.RequiresReplacement)
        {
            rows.Add(Ui.Body(Copy("replacementInstruction")));
            rows.Add(CommonTouch.TextField(query, Copy("replacementSearch"), float.NaN, target));
            rows.Add(CommonTouch.Button(Copy("findPlaylists"), () => props.Search(query.Peek()), target, enabled: enabled));
            if (props.Replacements.Value is { } replacements)
            {
                if (replacements.Length == 0) rows.Add(Ui.Body(Copy("emptyPlaylists")));
                else rows.Add(HandlePicker(replacements, selected, target, nested: false));
                enabled &= Array.Exists(replacements, item => item.Handle == selected.Value);
            }
            else enabled = false;
        }
        if (props.Error.Value is { } error) rows.Add(Ui.Body(error));
        rows.Add(CommonTouch.Button(Copy("preview"), () => props.Preview(selected.Peek()), target,
            accent: true, enabled: enabled));
        return Dialog(rows);
    }

    static Element Choices(string label, string[] items, Signal<int> selected, float target)
        => Stack(Spacing.XS, [Ui.BodyStrong(Copy(label)),
            CommonTouch.Picker(items.Select(Copy).ToArray(), selected, float.NaN, target)]);

    static Element HandlePicker(AutomationFolder[] choices, Signal<string?> selected, float target, bool nested)
    {
        var current = new Signal<int>(Array.FindIndex(choices, choice => choice.Handle == selected.Value) + 1);
        string[] labels = [Copy(nested ? "selectFolder" : "selectPlaylist"), .. choices.Select(choice =>
            nested ? new string('　', Math.Clamp(choice.Depth, 0, 8)) + choice.Title : choice.Title)];
        return CommonTouch.Picker(labels, current, float.NaN, target,
            index => selected.Value = index > 0 && index <= choices.Length ? choices[index - 1].Handle : null);
    }
}
