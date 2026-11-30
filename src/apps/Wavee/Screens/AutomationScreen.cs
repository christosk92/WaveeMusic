using System.Globalization;
using System.Text.Json.Nodes;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Sdk.Host;
using Wavee.Theming.Contracts;
using Slots = FluentGpu.Theming.Slots;

namespace Wavee;

internal static partial class AutomationScreen
{
    sealed record OverlayBinding(IOverlayService Overlay, Action<Action> Post);

    static readonly RootState<OverlayBinding?> s_overlay = new("Automation.Overlay");
    static readonly RootState<string?> s_pending = new("Automation.PendingResource");
    static readonly AutomationPageProps PageProps = new(HostAutomation.Epoch, ReadOverview,
        static () => ShowEditor(false), static () => ShowEditor(true),
        static id => ShowDetails(HostWire.ReviewUri + "/" + id),
        static id => ShowDetails(HostWire.RulesUri + "/" + id),
        static id => ShowDetails(HostWire.OperationsUri + "/" + id));

    internal static void InstallPages() => Shell.SetPage(Shell.RouteKind.Automation, Page);

    static Element Page(in Shell.Route route) => Slots.View(ViewKeys.AutomationPage, PageProps);

    static void OpenPage() => Shell.GoTo(new Shell.Route(Shell.RouteKind.Automation));

    internal static ContextMenuModel? LikedMenu() =>
        new ContextMenuModel([new MenuFlyoutItem(Loc.Get("automation.manage"), Icons.Equalizer, true, OpenPage)]);

    internal static Action BindOverlay(IOverlayService overlay, Action<Action> post)
    {
        var binding = new OverlayBinding(overlay, post);
        s_overlay.Value = binding;
        if (s_pending.Value is { } pending)
        {
            s_pending.Value = null;
            post(() => ShowDetails(pending));
        }
        return () => { if (s_overlay.Value == binding) s_overlay.Value = null; };
    }

    internal static void OpenResource(string uri)
    {
        OpenPage();
        if (uri is HostWire.RulesUri or HostWire.ReviewUri or HostWire.OperationsUri) return;
        if (s_overlay.Value is null) s_pending.Value = uri;
        else ShowDetails(uri);
    }

    static OverlayHandle ShowSheet(OverlayBinding binding, string title, Element body, Func<string?>? nextReview = null)
        => ContentDialog.Show(binding.Overlay, dialog =>
        {
            dialog.Title = title;
            dialog.PrimaryText = "";
            dialog.CloseText = Loc.Get(Strings.Common.Close);
            dialog.DefaultButton = ContentDialog.DefaultBtn.Close;
            dialog.Content = body;
            if (nextReview is not null)
                dialog.Closed = _ =>
                {
                    if (nextReview() is { } uri && s_overlay.Value == binding)
                        binding.Post(() => ShowDetails(uri, canSubmit: true));
                };
            OverlayFit.Dialog(dialog, Controls.DialogWidthWide);
        });

    static void ShowEditor(bool queue)
    {
        if (s_overlay.Value is not { } binding) return;
        OverlayHandle? handle = null;
        string? nextReview = null;
        var busy = new Signal<bool>(false);
        var error = new Signal<string?>(null);
        var props = new AutomationEditorProps(queue, HostAutomation.Epoch, busy, error, ReadFolders,
            Loc.Get("automation.defaultFolder"), draft =>
            {
                if (!TryDraft(draft, out var args))
                {
                    error.Value = Loc.Get(queue ? "automation.queueThresholds" : "automation.folderRequired");
                    return;
                }
                Invoke(binding, handle, busy, error, "rules.preview", args, reply =>
                {
                    if (Text(reply, "reviewUri") is { } uri)
                    {
                        nextReview = uri;
                        handle?.Close();
                    }
                });
            });
        handle = ShowSheet(binding, Loc.Get(queue ? "automation.newQueue" : "automation.newOrganizer"),
            Slots.View(ViewKeys.AutomationEditor, props), () => nextReview);
    }

    static bool TryDraft(AutomationDraft draft, out JsonObject args)
    {
        if (draft.Queue)
        {
            args = new JsonObject
            {
                ["template"] = "maintain_queue", ["source"] = new JsonObject { ["kind"] = "local_tracks" },
                ["target"] = "this_device", ["lifetime"] = "this_listening_session",
            };
            if (!int.TryParse(draft.BelowMinutes, NumberStyles.None, CultureInfo.InvariantCulture, out int below) ||
                !int.TryParse(draft.FillMinutes, NumberStyles.None, CultureInfo.InvariantCulture, out int fill) ||
                below <= 0 || below >= fill) return false;
            args["belowMinutes"] = below;
            args["fillToMinutes"] = fill;
            return true;
        }

        args = new JsonObject
        {
            ["template"] = "group_tracks", ["source"] = new JsonObject { ["kind"] = "liked_tracks" },
            ["groupBy"] = draft.ByDecade ? "release_decade" : "liked_filters",
            ["mode"] = draft.Continuous ? "continuous" : "once",
            ["destination"] = draft.FolderHandle is { } selected
                ? new JsonObject { ["kind"] = "existing_folder", ["folder"] = selected }
                : new JsonObject { ["kind"] = "new_managed_folder", ["name"] = draft.FolderName.Trim() },
        };
        if (!draft.ByDecade) args["genreOnly"] = draft.GenreOnly;
        return draft.FolderHandle is not null || !string.IsNullOrWhiteSpace(draft.FolderName);
    }

    static void ShowDetails(string address, bool canSubmit = false)
    {
        if (s_overlay.Value is not { } binding) return;
        OverlayHandle? handle = null;
        var uri = new Signal<string>(address);
        var busy = new Signal<bool>(false);
        var error = new Signal<string?>(null);
        bool rule = address.StartsWith(HostWire.RulesUri + "/", StringComparison.Ordinal);
        var props = new AutomationDetailsProps(HostAutomation.Epoch, busy, error,
            () => ReadDetails(uri.Value, rule, canSubmit),
            details =>
            {
                Invoke(binding, handle, busy, error, "rules.submit",
                    new JsonObject { ["previewId"] = details.Id, ["mutationId"] = Mutation() }, reply =>
                    {
                        if (Text(reply, "reviewUri") is { } next) uri.Value = next;
                    });
            },
            (details, approve) => Invoke(binding, handle, busy, error,
                approve ? "approvals.approve" : "approvals.reject", Versioned(details)),
            (details, action) =>
            {
                void Control()
                {
                    var args = Versioned(details);
                    args["mutationId"] = Mutation();
                    Invoke(binding, handle, busy, error, "rules." + action, args);
                }
                if (action == "stop")
                    Controls.Confirm(binding.Overlay, Loc.Get("automation.stop"), Loc.Get("automation.stopConfirm"),
                        Loc.Get("automation.stop"), Control);
                else Control();
            },
            details => Controls.Sheet(binding.Overlay, details.EffectsLabel,
                Slots.View(ViewKeys.AutomationEffects, new AutomationEffectsProps(details.Effects, details.Items)),
                Controls.DialogWidthWide),
            (details, target, action) => ShowRepair(binding, details, target, action));
        handle = ShowSheet(binding, Loc.Get(rule ? "automation.ruleDetails" : "automation.reviewDetails"),
            Slots.View(ViewKeys.AutomationDetails, props));
    }

    static void ShowRepair(OverlayBinding binding, AutomationDetails details, AutomationRepairItem target, string action)
    {
        OverlayHandle? handle = null;
        string? nextReview = null;
        var busy = new Signal<bool>(false);
        var error = new Signal<string?>(null);
        var replacements = new Signal<AutomationFolder[]?>(null);
        var props = new AutomationRepairProps(action, target.Title, target.Reason, action == "rebind",
            replacements, busy, error,
            query =>
            {
                var args = new JsonObject { ["source"] = "library", ["limit"] = 100 };
                if (!string.IsNullOrWhiteSpace(query)) args["text"] = query.Trim();
                Run(binding, handle, busy, error, () => HostSearch.RunAsync("search.playlists", args, true, CancellationToken.None),
                    reply => replacements.Value = Rows(reply, "items")
                        .Where(item => Text(item, "handle") is not null && Text(item, "title") is not null)
                        .Select(item => new AutomationFolder(Text(item, "handle")!, Text(item, "title")!, 0)).ToArray());
            },
            replacement =>
            {
                var args = Versioned(details);
                args["targetId"] = target.TargetId;
                args["repair"] = action;
                if (replacement is not null) args["replacement"] = replacement;
                Invoke(binding, handle, busy, error, "rules.repair_preview", args, reply =>
                {
                    if (Text(reply, "reviewUri") is { } uri)
                    {
                        nextReview = uri;
                        handle?.Close();
                    }
                });
            });
        handle = ShowSheet(binding, Loc.Get("automation.repairReview"), Slots.View(ViewKeys.AutomationRepair, props),
            () => nextReview);
    }

    static JsonObject Versioned(AutomationDetails details)
        => new() { ["id"] = details.Id, ["expectedRevision"] = details.Revision };

    static string Mutation() => Guid.NewGuid().ToString("N");

    static void Invoke(OverlayBinding binding, OverlayHandle? handle, Signal<bool> busy, Signal<string?> error,
        string method, JsonObject args, Action<JsonObject>? success = null)
        => Run(binding, handle, busy, error,
            () => HostAutomation.RunAsync(method, args, HostAutomationActor.Desktop, CancellationToken.None), success);

    static void Run(OverlayBinding binding, OverlayHandle? handle, Signal<bool> busy, Signal<string?> error,
        Func<ValueTask<JsonObject>> operation, Action<JsonObject>? success)
    {
        if (busy.Peek() || handle is not { IsOpen: true }) return;
        var open = handle;
        busy.Value = true;
        error.Value = null;
        _ = CompleteAsync();

        async Task CompleteAsync()
        {
            JsonObject? reply = null;
            try { reply = await operation().ConfigureAwait(false); }
            catch (Exception ex) { Log.Warn("automation", "Desktop automation call failed (" + ex.GetType().Name + ")."); }
            binding.Post(() =>
            {
                if (!open.IsOpen) return;
                busy.Value = false;
                if (reply is null) error.Value = Loc.Get("automation.failed");
                else if (Text(reply, "code") is not null)
                    error.Value = Text(reply, "message") ?? Loc.Get("automation.failed");
                else success?.Invoke(reply);
            });
        }
    }
}
