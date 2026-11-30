using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Wavee.Sdk.Host;
using Provider = Wavee.Spotify.Library.Automation;

namespace Wavee;

internal static partial class HostAutomation
{
    sealed record Review(JsonObject Plan, JsonObject Summary, MaintainQueue.Binding? QueueBinding = null);
    sealed class ReviewFailure(string code, string message) : Exception(message)
    {
        internal string Code { get; } = code;
    }

    static async ValueTask<JsonObject> PreviewAsync(AccountState state, string method, JsonObject args,
        HostAutomationActor actor, CancellationToken ct)
    {
        try
        {
            var request = method == "rules.repair_preview" ? NormalizeRepair(state, args, actor) : Normalize(args, method);
            if (!actor.HasCurrentGrant(Required(request)))
                return Error("PERMISSION_DENIED", "Enable the scopes this operation needs.");
            int pending = state.In(AutomationTable.Preview).Count(value => Long(value, "expiresAtMs") > Now
                && SameActor(value, actor));
            if (pending >= MaxPendingReviews) return Error("LIMIT_EXCEEDED", "Too many reviews are waiting.");
            var review = await PrepareAsync(state, request, ct).ConfigureAwait(false);
            string? expected = method == "rules.repair_preview" ? null : Text(args, "expectedRevision");
            if (expected is not null && expected != Text(review.Summary, "sourceRevision"))
                return Error("STALE_REVISION", "The source or destination changed. Read it again before previewing.");
            string previewId = NewId();
            if (Text(request, "action") == "remove_playlist_items")
            {
                request.Remove("rowHandles");
                request["rows"] = review.Plan["rows"]?.DeepClone();
            }
            var entry = new JsonObject
            {
                ["id"] = previewId, ["status"] = "preview", ["revision"] = Revision(),
                ["expiresAtMs"] = Now + (long)PreviewLifetime.TotalMilliseconds, ["request"] = request,
                ["plan"] = review.Plan, ["summary"] = review.Summary,
            };
            Attribute(entry, actor);
            await SaveAsync(state, ct, new AutomationWrite(AutomationTable.Preview, previewId, entry)).ConfigureAwait(false);
            if (review.QueueBinding is { } binding)
                await HostRuntime.OnWriterAsync(() => state.QueueReviews.TryAdd(previewId, binding), ct).ConfigureAwait(false);
            var result = Summary(entry, actor);
            result["previewId"] = previewId;
            result["reviewUri"] = "wavee://review/" + previewId;
            return result;
        }
        catch (ReviewFailure ex) { return Error(ex.Code, ex.Message); }
    }

    static JsonObject Normalize(JsonObject args, string method)
    {
        if (method == "rules.preview")
        {
            var request = Clone(args);
            string? kind = Text(args["source"] as JsonObject, "kind");
            if (Text(args, "template") == "maintain_queue" && kind == "local_tracks" &&
                Text(args, "target") == "this_device" && Text(args, "lifetime") == "this_listening_session")
                return request;
            if (Text(args, "template") != "group_tracks" || kind != "liked_tracks" ||
                Text(args, "groupBy") is not ("liked_filters" or "release_decade") ||
                Text(args, "mode") is not ("once" or "continuous") || request["destination"] is not JsonObject destination)
                throw Invalid("Provide a supported rule and its source, grouping and destination.");
            if (Text(destination, "kind") == "existing_folder")
                destination["folder"] = Folder(Text(destination, "folder"));
            else if (Text(destination, "kind") == "new_managed_folder")
                destination["name"] = Name(Text(destination, "name") ?? "Liked Songs");
            else throw Invalid("Select an existing folder or name a new managed folder.");
            return request;
        }

        string action = Text(args, "action") ?? "";
        var plan = new JsonObject { ["action"] = action };
        switch (action)
        {
            case "create_folder":
            case "create_playlist":
                plan["name"] = Name(Text(args, "name"));
                if (Text(args, "parent") is { } parent) plan["parent"] = Folder(parent);
                break;
            case "file_playlists":
                plan["parent"] = Folder(Text(args, "parent"));
                plan["playlists"] = HostOperations.StringsArray(ResolveMany(args, "playlists", PlaylistId));
                break;
            case "add_playlist_items":
                plan["playlist"] = PlaylistId(Text(args, "playlist"));
                plan["tracks"] = HostOperations.StringsArray(ResolveMany(args, "handles", TrackUri, preserveDuplicates: true));
                break;
            case "remove_playlist_items":
                plan["playlist"] = PlaylistId(Text(args, "playlist"));
                plan["rowHandles"] = HostOperations.StringsArray(ResolveMany(args, "rows", value => value ?? ""));
                break;
            case "save_tracks":
            case "unsave_tracks":
                plan["tracks"] = HostOperations.StringsArray(ResolveMany(args, "handles", TrackUri));
                break;
            default: throw Invalid("Choose a supported library edit.");
        }
        return plan;
    }

    static async Task<Review> PrepareAsync(AccountState state, JsonObject request, CancellationToken ct)
    {
        string? template = Text(request, "template");
        if (template == "maintain_queue")
        {
            return await HostRuntime.OnWriterAsync(() =>
            {
                var spec = QueueSpec(request);
                if (!MaintainQueue.TryPreview(spec, out var binding, out var summary, out var failure))
                    throw new ReviewFailure(Text(failure, "code") ?? "NOT_AVAILABLE",
                        Text(failure, "message") ?? "Start a local listening session first.");
                summary["template"] = template;
                return new Review(Clone(request), summary, binding);
            }, ct).ConfigureAwait(false);
        }

        var plan = Clone(request);
        if (template == "repair_managed_target")
            return await PrepareRepairAsync(state, plan, ct).ConfigureAwait(false);
        if (template == "group_tracks")
        {
            var root = await RootAsync(state, ct).ConfigureAwait(false);
            var liked = await LikedAsync(state, ct).ConfigureAwait(false);
            var destination = (JsonObject)plan["destination"]!;
            bool selected = Text(destination, "kind") == "existing_folder";
            string? folder = Text(destination, "folder");
            string? name = Text(destination, "name");
            if (selected) RequireFolder(root, folder!);
            else if (root.Entries.Any(row => FolderStart(row) && row.Depth == 0 &&
                string.Equals(row.GroupName, name, StringComparison.OrdinalIgnoreCase)))
                throw new ReviewFailure("AMBIGUOUS_TARGET", "A folder already has this name. Select it or choose a distinct name.");
            (GroupTracks.Facts[] facts, GroupTracks.Filter[] filters) = await HostRuntime.OnWriterAsync(
                () => (GroupTracks.Capture(liked.Tracks), GroupTracks.Filters()), ct).ConfigureAwait(false);
            if (Text(plan, "groupBy") == "liked_filters" && filters.Length == 0 && !Platform.Args.Fake)
                throw new ReviewFailure("SOURCE_INCOMPLETE", "Wavee is still waiting for the account's Liked Songs filters.");
            var assignments = GroupTracks.Assign(facts, filters, Text(plan, "groupBy")!, Flag(plan, "genreOnly"));
            plan["rootHead"] = root.Head;
            plan["likedHead"] = liked.Head;
            plan["filters"] = Objects(filters.Select(filter => new JsonObject { ["token"] = filter.Token, ["title"] = filter.Title }));
            plan["membershipDigest"] = Fingerprint(assignments.Select(x => x.Uri + "|" + x.Bucket +
                "|" + (x.Playable ? "playable" : "unresolved")));
            var titles = filters.ToDictionary(filter => filter.Token, filter => filter.Title, StringComparer.OrdinalIgnoreCase);
            var summary = new JsonObject
            {
                ["template"] = template, ["name"] = name ?? root.Entries.FirstOrDefault(row => FolderStart(row)
                    && RowFolder(row) == folder).GroupName,
                ["groupBy"] = Text(plan, "groupBy"), ["genreOnly"] = Flag(plan, "genreOnly"),
                ["mode"] = Text(plan, "mode"), ["tracks"] = assignments.Length,
                ["private"] = true, ["preserveManualRows"] = true, ["metadataPending"] = assignments.Count(x => x.Pending),
                ["unresolved"] = assignments.Count(x => !x.Playable), ["sourceRevision"] = OpaqueRevision("liked", liked.Head),
                ["buckets"] = Objects(assignments.GroupBy(x => x.Bucket, StringComparer.OrdinalIgnoreCase)
                    .OrderBy(group => group.Key, StringComparer.OrdinalIgnoreCase).Select(group => new JsonObject
                    {
                        ["token"] = group.Key, ["title"] = titles.GetValueOrDefault(group.Key) ??
                            (group.Key == GroupTracks.Other ? "Other" : group.Key),
                        ["tracks"] = group.Count(), ["pending"] = group.Count(item => item.Pending),
                        ["parts"] = (group.Count(item => item.Playable) + TargetCapacity - 1) / TargetCapacity,
                    })),
            };
            return new Review(plan, summary);
        }

        string action = Text(plan, "action")!;
        string? head;
        string? subject = Text(plan, "name");
        int affected = 1;
        if (action is "create_folder" or "create_playlist" or "file_playlists")
        {
            var root = await RootAsync(state, ct).ConfigureAwait(false);
            if (Text(plan, "parent") is { } folder) RequireFolder(root, folder);
            if (action == "file_playlists")
            {
                string[] targets = ArrayOf(plan, "playlists");
                foreach (string id in targets)
                    if (!root.Entries.Any(row => row.Kind == 0 && row.Uri == "spotify:playlist:" + id))
                        throw Invalid("A requested playlist is missing from the source folder list.");
                affected = targets.Length;
            }
            plan["rootHead"] = head = root.Head;
        }
        else if (action is "add_playlist_items" or "remove_playlist_items")
        {
            var playlist = await PlaylistAsync(state, Text(plan, "playlist")!, ct).ConfigureAwait(false);
            if (!playlist.CanEdit || !playlist.VisibilityKnown)
                throw new ReviewFailure("PERMISSION_DENIED", "Wavee needs an editable playlist and confirmed visibility.");
            plan["private"] = playlist.IsPrivate;
            plan["playlistHead"] = head = playlist.Head;
            subject = playlist.Title;
            if (action == "add_playlist_items") affected = ArrayOf(plan, "tracks").Length;
            else
            {
                string[] raw = ArrayOf(plan, "rowHandles");
                var selected = new HashSet<string>(raw, StringComparer.Ordinal);
                if (plan["rows"] is JsonArray approved)
                    foreach (var row in approved.OfType<JsonObject>())
                        selected.Add(Text(row, "uid")! + "/" + Text(row, "uri"));
                var rows = playlist.Items.Where(row => row.ItemId.Length != 0 && (raw.Length != 0 ?
                    selected.Contains(RowHandle(state, playlist.Id, playlist.Head, row.ItemId)) :
                    selected.Contains(row.ItemId + "/" + row.Uri))).ToArray();
                if (rows.Length != selected.Count) throw new ReviewFailure("STALE_REVISION", "Those playlist rows changed. Read the playlist again.");
                plan.Remove("rowHandles");
                plan["rows"] = Objects(rows.Select(row => new JsonObject { ["uri"] = row.Uri, ["uid"] = row.ItemId }));
                affected = rows.Length;
            }
        }
        else
        {
            var liked = await LikedAsync(state, ct).ConfigureAwait(false);
            plan["likedHead"] = head = liked.Head;
            affected = ArrayOf(plan, "tracks").Length;
        }
        var result = new JsonObject
        {
            ["action"] = action, ["name"] = subject, ["affected"] = affected,
            ["sourceRevision"] = OpaqueRevision(RevisionTopic(action), head),
            ["private"] = action == "create_playlist" || Flag(plan, "private"),
        };
        string[] rowsForReview = action switch
        {
            "file_playlists" => ArrayOf(plan, "playlists").Select(id => "spotify:playlist:" + id).ToArray(),
            "remove_playlist_items" => ((JsonArray)plan["rows"]!).OfType<JsonObject>().Select(row => Text(row, "uri")!).ToArray(),
            _ => ArrayOf(plan, "tracks"),
        };
        if (rowsForReview.Length != 0)
            result["items"] = await HostRuntime.OnWriterAsync(() => Objects(rowsForReview.Select((uri, index) =>
            {
                EntityRef entity = Entities.Ref(EntityId.Parse(uri));
                string? title = entity.Kind switch
                {
                    EntityKind.Track when !entity.IsNone => new Track(entity.Slot).Title,
                    EntityKind.Playlist when !entity.IsNone => Entities.Strings.Resolve(new Playlist(entity.Slot).TitleId),
                    _ => null,
                };
                return new JsonObject { ["title"] = title, ["position"] = index + 1 };
            })), ct).ConfigureAwait(false);
        return new Review(plan, result);
    }

    static string RevisionTopic(string action) => action is "save_tracks" or "unsave_tracks" ? "liked"
        : action is "add_playlist_items" or "remove_playlist_items" ? "playlist" : "folders";

    static string OpaqueRevision(string topic, string head) => topic + ":" + Fingerprint([head]);
    static string Fingerprint(IEnumerable<string> values) => Convert.ToHexStringLower(SHA256.HashData(
        Encoding.UTF8.GetBytes(string.Join('\n', values))));

    static string RowHandle(AccountState state, string id, string head, string uid) => "row:" +
        Convert.ToHexStringLower(HMACSHA256.HashData(state.RowKey, Encoding.UTF8.GetBytes(id + "\n" + head + "\n" + uid)))[..32];

    static string[] ResolveMany(JsonObject args, string key, Func<string?, string> resolve, bool preserveDuplicates = false)
    {
        string[] input = ArrayOf(args, key);
        if (input.Length is < 1 or > 100) throw Invalid("Select between 1 and 100 items for a library edit.");
        var mapped = input.Select(value => resolve(value)).ToArray();
        return preserveDuplicates ? mapped : mapped.Distinct(StringComparer.Ordinal).ToArray();
    }

    static string[] ArrayOf(JsonObject? obj, string name) => obj?[name] is JsonArray array
        ? array.OfType<JsonValue>().Select(item => item.TryGetValue<string>(out var value) ? value : "").ToArray()
        : [];

    static string Name(string? title)
    {
        string result = title?.Trim() ?? "";
        if (result.Length is < 1 or > 120) throw Invalid("Enter a name from 1 to 120 characters.");
        return result;
    }

    static EntityId Entity(string? handle)
    {
        if (handle is null || !HostHandles.TryEntity(handle, out var id))
            throw new ReviewFailure("STALE_REVISION", "Make a fresh search and select a current handle.");
        return id;
    }

    static string PlaylistId(string? handle)
    {
        string uri = Entity(handle).Text;
        const string prefix = "spotify:playlist:";
        if (!uri.StartsWith(prefix, StringComparison.Ordinal)) throw Invalid("Choose a Spotify playlist.");
        return uri[prefix.Length..];
    }

    static string TrackUri(string? handle)
    {
        string uri = Entity(handle).Text;
        if (!uri.StartsWith("spotify:track:", StringComparison.Ordinal)) throw Invalid("Choose a Spotify track.");
        return uri;
    }

    static string Folder(string? handle)
    {
        var id = Entity(handle);
        if (id.Kind != EntityKind.List || id.Provider != EntityProvider.Spotify) throw Invalid("Choose a Spotify folder.");
        string text = id.Text;
        string folder = Spotify.Encode.GroupIdOf(text);
        if (string.IsNullOrEmpty(folder)) folder = text[(text.LastIndexOf(':') + 1)..];
        if (folder.Length is < 1 or > 32 || !folder.All(char.IsAsciiHexDigit))
            throw Invalid("Choose a current Spotify folder.");
        return folder;
    }

    static bool FolderStart(RootlistEntry row) => row.Kind == (int)RootlistKind.FolderStart;
    static string RowFolder(RootlistEntry row) => Spotify.Encode.GroupIdOf(row.Uri);
    static void RequireFolder(Provider.RootlistSnapshot root, string folder)
    {
        if (!root.Entries.Any(row => FolderStart(row) && RowFolder(row) == folder))
            throw new ReviewFailure("REPAIR_REQUIRED", "The chosen folder is missing. Select a current folder.");
    }

    static ReviewFailure Invalid(string message) => new("INVALID_ARGUMENTS", message);
    static MaintainQueue.Spec QueueSpec(JsonObject plan) => new(Int(plan, "belowMinutes"), Int(plan, "fillToMinutes"));
}
