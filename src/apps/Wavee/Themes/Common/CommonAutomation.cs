using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Theming;
using Wavee.Theming;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

internal static partial class CommonAutomation
{
    internal static Element Page(AutomationPageProps props, in ViewContext ctx)
    {
        _ = props.Epoch.Value;
        var model = props.Read();
        var tier = ctx.Tier().Content;
        float gutter = CommonTiers.WideGutter(tier);
        float target = CommonTiers.Target(tier);
        var entries = new List<Element>
        {
            Ui.Title(Copy("title")),
            Actions(CommonTouch.Button(Copy("newOrganizer"), props.NewOrganizer, target, accent: true,
                    enabled: !model.Unavailable) with { Key = "automation-new-organizer" },
                CommonTouch.Button(Copy("newQueue"), props.NewQueue, target,
                    enabled: !model.Unavailable) with { Key = "automation-new-queue" }),
        };
        if (model.Loading) entries.Add(Ui.Body(Copy("status.loading")));
        else if (model.Unavailable) entries.Add(Ui.Body(Copy("status.unavailable")));
        else
        {
            entries.Add(Section(Copy("pendingReviews"), model.Reviews, props.Review, target, "emptyReviews"));
            entries.Add(Section(Copy("rules"), model.Rules, props.OpenRule, target, "emptyRules"));
            if (model.Operations.Length != 0)
                entries.Add(Section(Copy("recentOperations"), model.Operations, props.OpenOperation, target));
        }
        var column = Stack(Spacing.L, entries) with
        {
            Grow = 1f, Shrink = 1f, Basis = 0f, MaxWidth = CommonTiers.ColumnMax,
            Padding = new Edges4(gutter, Spacing.M, gutter, Spacing.XXL),
        };
        return Ui.ScrollView(new BoxEl { Direction = 0, Children = [column] }) with
            { Key = "automation-page", Grow = 1f, MinHeight = 0f };
    }

    static Element Section(string title, AutomationListItem[] items, Action<string> open, float target, string? empty = null)
    {
        var rows = new List<Element> { Ui.BodyStrong(title) };
        if (items.Length == 0 && empty is not null) rows.Add(Ui.Body(Copy(empty)));
        foreach (var item in items)
        {
            var facts = new List<Element> { CommonTouch.Link(item.Title, () => open(item.Id), target), Ui.Body(item.Status) };
            if (item.Summary.Length != 0) facts.Add(Ui.Body(item.Summary));
            rows.Add(Stack(Spacing.XS, facts) with { Key = item.Id, Padding = Edges4.All(Spacing.S) });
        }
        return Stack(Spacing.S, rows);
    }

    internal static Element Details(AutomationDetailsProps props, in ViewContext ctx)
    {
        _ = props.Epoch.Value;
        var model = props.Read();
        bool enabled = !props.Busy.Value;
        float target = CommonTiers.Target(ctx.Tier().Content);
        List<Element> fields = [Ui.Subtitle(model.Title), Ui.BodyStrong(model.Status)];
        if (model.Loading) return Dialog(fields);
        if (model.Reason is { Length: > 0 } reason) fields.Add(Ui.Body(reason));
        foreach (var metric in model.Metrics) fields.Add(Metric(metric.Label, metric.Value));
        if (model.Effects.Length != 0 || model.Items.Length != 0)
            fields.Add(CommonTouch.Button(model.EffectsLabel, () => props.ViewEffects(model), target));
        if (props.Error.Value is { } error) fields.Add(Ui.Body(error));
        var decisions = new List<Element>();
        if (model.CanSubmit)
            decisions.Add(CommonTouch.Button(Copy("submit"), () => props.Submit(model), target, accent: true,
                enabled: enabled) with { Key = "automation-submit" });
        if (model.CanDecide)
        {
            decisions.Add(CommonTouch.Button(Copy("approve"), () => props.Decide(model, true), target, accent: true, enabled: enabled));
            decisions.Add(CommonTouch.Button(Copy("reject"), () => props.Decide(model, false), target, enabled: enabled));
        }
        if (model.CanPause) decisions.Add(Control("pause"));
        if (model.CanResume) decisions.Add(Control("resume"));
        if (model.CanStop) decisions.Add(Control("stop"));
        if (model.CanReconcile) decisions.Add(Control("reconcile"));
        if (decisions.Count > 0) fields.Add(Actions(decisions.ToArray()));
        foreach (var repair in model.Repairs)
        {
            var rows = new List<Element> { Ui.BodyStrong(repair.Title) };
            if (repair.Reason is { Length: > 0 } repairReason) rows.Add(Ui.Body(repairReason));
            rows.Add(Actions(repair.Actions.Select(action =>
                CommonTouch.Button(Copy("repair." + action), () => props.Repair(model, repair, action), target,
                    enabled: enabled)).Cast<Element>().ToArray()));
            fields.Add(Stack(Spacing.XS, rows) with { Key = repair.TargetId });
        }
        return Dialog(fields);

        Element Control(string action) => CommonTouch.Button(Copy(action), () => props.Control(model, action), target,
            enabled: enabled);
    }

    internal static Element Effects(AutomationEffectsProps props, in ViewContext ctx)
    {
        List<Element> rows = [];
        foreach (var effect in props.Effects)
        {
            List<Element> facts = [Ui.BodyStrong(effect.Title)];
            if (effect.Tracks >= 0) facts.Add(Metric(Copy("tracks"), effect.Tracks.ToString("N0")));
            if (effect.Pending > 0) facts.Add(Metric(Copy("metadataPending"), effect.Pending.ToString("N0")));
            if (effect.Parts >= 0) facts.Add(Metric(Copy("playlists"), effect.Parts.ToString("N0")));
            rows.Add(Stack(Spacing.XS, facts));
        }
        foreach (var item in props.Items) rows.Add(Ui.Body(item));
        return Dialog(rows);
    }

    static string Copy(string name) => Loc.Get("automation." + name);

    static BoxEl Stack(float gap, List<Element> children)
        => new() { Direction = 1, Gap = gap, MinWidth = 0f, Children = children.ToArray() };

    static Element Dialog(List<Element> fields) => Stack(Spacing.M, fields) with { Key = "automation-fields" };

    static Element Actions(params Element[] children)
        => new BoxEl { Direction = 0, Wrap = true, Gap = Spacing.S, MinWidth = 0f, Children = children };

    static Element Metric(string label, string value)
        => new BoxEl { Direction = 0, Wrap = true, Gap = Spacing.S, MinWidth = 0f,
            Children = [Ui.BodyStrong(label), Ui.Body(value)] };
}
