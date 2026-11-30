using FluentGpu.Signals;
using FluentGpu.Theming;

namespace Wavee.Theming.Contracts;

public static partial class ViewKeys
{
    public static readonly ViewKey<AutomationPageProps> AutomationPage = new("Pages.Automation");
    public static readonly ViewKey<AutomationEditorProps> AutomationEditor = new("Dialog.AutomationEditor");
    public static readonly ViewKey<AutomationDetailsProps> AutomationDetails = new("Dialog.AutomationDetails");
    public static readonly ViewKey<AutomationEffectsProps> AutomationEffects = new("Dialog.AutomationEffects");
    public static readonly ViewKey<AutomationRepairProps> AutomationRepair = new("Dialog.AutomationRepair");
}

public sealed record AutomationPageProps(IReadSignal<int> Epoch, Func<AutomationOverview> Read,
    Action NewOrganizer, Action NewQueue, Action<string> Review, Action<string> OpenRule, Action<string> OpenOperation);

public sealed record AutomationOverview(bool Loading, bool Unavailable, AutomationListItem[] Reviews, AutomationListItem[] Rules,
    AutomationListItem[] Operations);

public sealed record AutomationListItem(string Id, string Title, string Status, string Summary);

public sealed record AutomationFolder(string Handle, string Title, int Depth);

public sealed record AutomationFolderView(bool Loading, AutomationFolder[] Folders);

public sealed record AutomationDraft(bool Queue, bool ByDecade, bool GenreOnly, bool Continuous,
    string? FolderHandle, string FolderName, string BelowMinutes, string FillMinutes);

public sealed record AutomationEditorProps(bool Queue, IReadSignal<int> Epoch,
    IReadSignal<bool> Busy, IReadSignal<string?> Error, Func<AutomationFolderView> ReadFolders,
    string DefaultFolder, Action<AutomationDraft> Preview);

public sealed record AutomationEffect(string Title, int Tracks, int Pending, int Parts);

public sealed record AutomationMetric(string Label, string Value);

public sealed record AutomationRepairItem(string TargetId, string Title, string? Reason, string[] Actions);

public sealed record AutomationDetails(string Id, string Revision, string Title, string Status, string? Reason,
    AutomationMetric[] Metrics, AutomationEffect[] Effects, string[] Items, string EffectsLabel, AutomationRepairItem[] Repairs,
    bool Loading, bool CanSubmit, bool CanDecide, bool CanPause, bool CanResume, bool CanStop, bool CanReconcile);

public sealed record AutomationDetailsProps(IReadSignal<int> Epoch, IReadSignal<bool> Busy, IReadSignal<string?> Error,
    Func<AutomationDetails> Read, Action<AutomationDetails> Submit, Action<AutomationDetails, bool> Decide,
    Action<AutomationDetails, string> Control, Action<AutomationDetails> ViewEffects,
    Action<AutomationDetails, AutomationRepairItem, string> Repair);

public sealed record AutomationEffectsProps(AutomationEffect[] Effects, string[] Items);

public sealed record AutomationRepairProps(string Action, string Target, string? Reason, bool RequiresReplacement,
    IReadSignal<AutomationFolder[]?> Replacements, IReadSignal<bool> Busy, IReadSignal<string?> Error,
    Action<string> Search, Action<string?> Preview);
