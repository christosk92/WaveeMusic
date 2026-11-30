using System.Globalization;
using System.Text.Json.Nodes;
using FluentGpu.Localization;
using Wavee.Sdk.Host;
using Wavee.Theming.Contracts;

namespace Wavee;

internal static partial class AutomationScreen
{
    static AutomationOverview ReadOverview()
    {
        var actor = HostAutomationActor.Desktop;
        var review = HostAutomation.Read(HostWire.ReviewUri, actor);
        var rules = HostAutomation.Read(HostWire.RulesUri, actor);
        var operations = HostAutomation.Read(HostWire.OperationsUri, actor);
        return new(IsLoading(review) || IsLoading(rules), Text(rules, "code") is not null,
            List(review, "approvals"), List(rules, "rules"),
            List(operations, "operations"));
    }

    static AutomationListItem[] List(JsonObject source, string property)
        => Rows(source, property).Where(row => Text(row, "id") is not null)
            .OrderByDescending(row => Numeric(row, "updatedAtMs")).Select(row =>
                new AutomationListItem(Text(row, "id")!, Title(row), Status(row), ListSummary(row))).ToArray();

    static string ListSummary(JsonObject row)
    {
        if (Text(row, "reason") is { Length: > 0 } reason) return Reason(reason);
        if (row["progress"] is JsonObject progress)
        {
            string? Count(string field, string label) => Numeric(progress, field) is { } value
                ? Loc.Get("automation." + label) + " " + value.ToString("N0", CultureInfo.CurrentCulture) : null;
            string? verifiedAt = LastVerified(progress);
            return string.Join(" · ", new[] { Count("verified", "verified"), Count("managedPlaylists", "managedPlaylists"),
                Count("totalAddedCount", "entriesAdded"),
                verifiedAt is null ? null : Loc.Get("automation.lastVerified") + " " + verifiedAt }.OfType<string>());
        }
        return Text(row, "requestedBy") ?? "";
    }

    static AutomationFolderView ReadFolders()
    {
        var result = HostAutomation.Read("wavee://state/library/folders", HostAutomationActor.Desktop);
        return new(IsLoading(result), Rows(result, "folders")
            .Where(row => Text(row, "handle") is not null && Text(row, "title") is not null)
            .Select(row => new AutomationFolder(Text(row, "handle")!, Text(row, "title")!, Number(row, "depth"))).ToArray());
    }

    static AutomationDetails ReadDetails(string uri, bool rule, bool canSubmit)
    {
        var source = HostAutomation.Read(uri, HostAutomationActor.Desktop);
        string status = Text(source, "status") ?? "unavailable";
        bool hasRevision = Text(source, "revision") is { Length: > 0 };
        bool control = rule && hasRevision && status is not ("completed" or "expired" or "stopped" or "revoked");
        bool paused = status is "paused" or "suspended";
        var effects = Rows(source, "buckets").Select(row => new AutomationEffect(
            Text(row, "title") == "Other" ? Loc.Get("automation.other") : Text(row, "title") ?? "",
            (int)(Numeric(row, "tracks") ?? -1), Number(row, "pending"), (int)(Numeric(row, "parts") ?? -1))).ToArray();
        string effectsLabel = Loc.Get(Text(source, "repair") == "adopt_filters" ? "automation.viewFilters"
            : effects.Length != 0 ? "automation.effects" : "automation.affectedItems");
        string[] items = Rows(source, "items").Select(row => Text(row, "title") is { Length: > 0 } title
            ? title : Loc.Get("automation.unknownItem")).ToArray();
        var repairs = rule ? Rows(source, "repairs")
            .Where(row => Text(row, "targetId") is not null)
            .Select(row => new AutomationRepairItem(Text(row, "targetId")!,
                Text(row, "title") ?? Loc.Get(Text(row, "reason") switch
                {
                    "new_filters_available" => "automation.byFilters",
                    "track_excluded" => "automation.excludedTrack",
                    _ => "automation.managedPlaylist",
                }),
                Text(row, "reason") is { } repairReason ? Reason(repairReason) : null,
                row["actions"] is JsonArray values ? values.OfType<JsonValue>()
                    .Select(value => value.TryGetValue<string>(out var name) ? name : null)
                    .OfType<string>().Where(IsRepairAction).ToArray() : []))
            .ToArray() : [];
        return new(Text(source, "id") ?? "", Text(source, "revision") ?? "", Title(source), Status(source),
            Text(source, "reason") is { } reason ? Reason(reason) : Text(source, "message"),
            Metrics(source), effects, items, effectsLabel, repairs, IsLoading(source),
            canSubmit && hasRevision && status == "preview",
            hasRevision && !rule && status is ("awaiting_approval" or "needs_review"),
            control && !paused && status != "waiting_for_repair", control && paused,
            control, control && !paused);
    }

    static AutomationMetric[] Metrics(JsonObject source)
    {
        var rows = new List<AutomationMetric>();
        void Copy(string property, string label)
        {
            if (Text(source, property) is { Length: > 0 } text)
                rows.Add(new(Loc.Get("automation." + label), text));
        }
        void Counts(JsonObject obj, string property, string label)
        {
            if (Numeric(obj, property) is { } value)
                rows.Add(new(Loc.Get("automation." + label), value.ToString("N0", CultureInfo.CurrentCulture)));
        }
        void Duration(JsonObject obj, string property, string label)
        {
            if (Numeric(obj, property) is { } value)
                rows.Add(new(Loc.Get("automation." + label), TimeSpan.FromMilliseconds(value).ToString(
                    value >= 3_600_000 ? @"h\:mm\:ss" : @"m\:ss", CultureInfo.CurrentCulture)));
        }

        Copy("requestedBy", "requestedBy");
        Copy("destinationName", "destination");
        if (Numeric(source, "retryAtMs") is long retryAt && retryAt is >= 0 and <= 253402300799999L)
            rows.Add(new(Loc.Get("automation.retryAt"), DateTimeOffset.FromUnixTimeMilliseconds(retryAt)
                .ToLocalTime().ToString("g", CultureInfo.CurrentCulture)));
        if (Text(source, "action") is { } action)
        {
            rows.Add(new(Loc.Get("automation.change"), ActionTitle(action)));
            if (Text(source, "name") is { } destination) rows.Add(new(Loc.Get("automation.destination"), destination));
        }
        if (Text(source, "repair") is { } repair && IsRepairAction(repair))
            rows.Add(new(Loc.Get("automation.change"), Loc.Get("automation.repair." + repair)));
        if (Text(source, "groupBy") is { } grouping)
        {
            rows.Add(new(Loc.Get("automation.source"), Loc.Get("automation.allLikedSongs")));
            rows.Add(new(Loc.Get("automation.groupBy"), Loc.Get(grouping == "release_decade" ?
                "automation.byDecade" : Flag(source, "genreOnly") ? "automation.genreFilters" : "automation.byFilters")));
        }
        if (Text(source, "mode") is { } mode)
            rows.Add(new(Loc.Get("automation.mode"), Loc.Get(mode == "continuous" ?
                "automation.continuous" : "automation.once")));
        if (Flag(source, "private"))
            rows.Add(new(Loc.Get("automation.visibility"), Loc.Get("automation.private")));
        if (Flag(source, "preserveManualRows"))
            rows.Add(new(Loc.Get("automation.manualRows"), Loc.Get("automation.preserved")));
        Counts(source, "affected", "affected");
        Counts(source, "tracks", "tracks");
        if (source["buckets"] is JsonArray { Count: > 0 } buckets &&
            buckets.OfType<JsonObject>().All(bucket => Numeric(bucket, "parts") is not null))
            rows.Add(new(Loc.Get("automation.playlists"), buckets.OfType<JsonObject>()
                .Sum(bucket => Number(bucket, "parts")).ToString("N0", CultureInfo.CurrentCulture)));
        Counts(source, "metadataPending", "metadataPending");
        Counts(source, "unresolved", "unresolved");
        Counts(source, "belowMinutes", "belowMinutes");
        Counts(source, "fillToMinutes", "fillMinutes");
        Duration(source, "upcomingMs", "upcoming");
        Duration(source, "estimatedAdditionalMs", "estimatedAdditional");
        if (source["progress"] is JsonObject progress)
        {
            if (LastVerified(progress) is { } verifiedAt)
                rows.Add(new(Loc.Get("automation.lastVerified"), verifiedAt));
            Counts(progress, "verified", "verified");
            Counts(progress, "managedPlaylists", "managedPlaylists");
            Counts(progress, "needsRepair", "needsRepair");
            Counts(progress, "metadataPending", "metadataPending");
            Counts(progress, "unresolved", "unresolved");
            Counts(progress, "totalAddedCount", "entriesAdded");
            Duration(progress, "upcomingMs", "upcoming");
            Duration(progress, "totalAddedMs", "durationAdded");
            if (Flag(progress, "newFiltersAvailable"))
                rows.Add(new(Loc.Get("automation.byFilters"), Loc.Get("automation.newFilters")));
        }
        return rows.ToArray();
    }

    static string? LastVerified(JsonObject progress)
        => DateTimeOffset.TryParse(Text(progress, "lastVerifiedAt"), CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var date) ? date.ToLocalTime().ToString("g", CultureInfo.CurrentCulture) : null;

    static bool IsRepairAction(string action) => action is "refile" or "rebind" or "replace" or "adopt_filters" or "include_again";

    static string Title(JsonObject item)
    {
        if (Text(item, "name") is { Length: > 0 } name) return name;
        if (Text(item, "action") is { } action) return ActionTitle(action);
        string kind = Text(item, "template") ?? "";
        return Loc.Get(kind switch
        {
            "group_tracks" => "automation.organizer",
            "maintain_queue" => "automation.newQueue",
            "repair_managed_target" => "automation.repairReview",
            _ => "automation.reviewDetails",
        });
    }

    static string ActionTitle(string action) => Loc.Get(action switch
    {
        "create_playlist" => "automation.createPlaylist",
        "rename_playlist" => "automation.renamePlaylist",
        "file_playlists" => "automation.movePlaylist",
        "add_playlist_items" => "automation.appendSongs",
        "remove_playlist_items" => "automation.removeSongs",
        "create_folder" => "automation.createFolder",
        "save_tracks" => "automation.saveSongs",
        "unsave_tracks" => "automation.unsaveSongs",
        _ => "automation.reviewDetails",
    });

    static string Status(JsonObject row)
    {
        string? status = Text(row, "status");
        return Loc.Get(status switch
        {
            "loading" or "preview" or "awaiting_approval" or "needs_review" or "approved" or "applying"
                or "completed" or "active" or "ready" or "paused" or "stopped" or "expired" or "rejected" or "revoked"
                or "failed" or "waiting_for_queue" or "waiting_for_source" or "waiting_for_repair" or "needs_attention"
                or "waiting_for_playback" or "no_candidates" or "settled" or "suspended" or "pool_exhausted"
                or "waiting_for_local_index" or "working" or "retrying" => "automation.status." + status,
            _ => "automation.status.unavailable",
        });
    }

    static string Reason(string reason) => reason switch
    {
        "requested_pause" or "permission_revoked" or "managed_entry_removed" or "ownership_settling"
            or "upcoming_duration_unknown" or "queue_limit" or "no_eligible_tracks" or "reconcile_failed"
            or "moved" or "missing" or "public" or "new_filters_available" or "track_excluded" =>
            Loc.Get("automation.reason." + reason),
        _ => reason,
    };

    static bool IsLoading(JsonObject row) => Text(row, "status") == "loading";

    static IEnumerable<JsonObject> Rows(JsonObject obj, string name)
        => obj[name] is JsonArray array ? array.OfType<JsonObject>() : [];

    static string? Text(JsonObject obj, string name)
        => obj[name] is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    static long? Numeric(JsonObject obj, string name)
    {
        if (obj[name] is not JsonValue value) return null;
        if (value.TryGetValue<long>(out long wide)) return wide;
        return value.TryGetValue<int>(out int number) ? number : null;
    }

    static int Number(JsonObject obj, string name) => (int)(Numeric(obj, name) ?? 0);

    static bool Flag(JsonObject obj, string name)
        => obj[name] is JsonValue value && value.TryGetValue<bool>(out var flag) && flag;
}
