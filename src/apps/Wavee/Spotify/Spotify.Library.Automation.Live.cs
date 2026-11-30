using System.Globalization;
using Google.Protobuf;
using Col = Wavee.Protocol.Collection;
using Pl = Wavee.Protocol.Playlist;

namespace Wavee;

public static partial class Spotify
{
    public static partial class Api
    {
        internal static Result AutomationListPage(ListKind kind, string id, int offset, CancellationToken ct)
        {
            Route route = ListRoute(kind, id);
            if (offset != 0)
                route = route with { Path = route.Path + "&from=" + offset.ToString(CultureInfo.InvariantCulture) };
            return Send(route, [], ct);
        }
    }

    public static partial class Library
    {
        internal static partial class Automation
        {
            sealed class LiveTransport(string username) : IAutomationTransport
            {
                const int MaxPages = 200;

                public Receipt<LikedSnapshot> LikedWalk(CancellationToken ct)
                {
                    string pageToken = "", head = "";
                    HashSet<string> pages = new(StringComparer.Ordinal);
                    Dictionary<string, int> membership = new(StringComparer.Ordinal);
                    for (int page = 0; page < MaxPages; page++)
                    {
                        ct.ThrowIfCancellationRequested();
                        using var bodies = Bodies.Lend();
                        Api.Result result = Api.CollectionPage(Api.CollectionPageBody(username, Api.WireSet(LibraryEdgeKind.Liked),
                            pageToken, Api.CollectionPageSize), ct);
                        if (!result.Ok) return FailedRead<LikedSnapshot>(result.Status);
                        if (result.Length == 0) return Error<LikedSnapshot>(Unavailable);
                        var response = Col.PageResponse.Parser.ParseFrom(result.Bytes);
                        if (response.SyncToken.Length > 0)
                        {
                            if (head.Length > 0 && head != response.SyncToken) return Error<LikedSnapshot>(Unavailable);
                            head = response.SyncToken;
                        }
                        foreach (var item in response.Items)
                        {
                            if (!item.Uri.StartsWith("spotify:track:", StringComparison.Ordinal)) continue;
                            if (!ValidTrack(item.Uri) || item.IsRemoved) return Error<LikedSnapshot>(Unavailable);
                            if (membership.TryGetValue(item.Uri, out int stamp) && stamp != item.AddedAt)
                                return Error<LikedSnapshot>(Unavailable);
                            membership[item.Uri] = item.AddedAt;
                        }
                        pageToken = response.NextPageToken;
                        if (pageToken.Length == 0)
                            return head.Length > 0 && response.SyncToken == head
                                ? Ok(Snapshot(head, membership, MembershipDisposition.VerifiedSnapshot))
                                : Error<LikedSnapshot>(Unavailable);
                        if (!pages.Add(pageToken)) return Error<LikedSnapshot>(Unavailable);
                    }
                    return Error<LikedSnapshot>(Unavailable);
                }

                public Receipt<LikedSnapshot> LikedDelta(LikedSnapshot baseline, CancellationToken ct)
                {
                    ct.ThrowIfCancellationRequested();
                    using var bodies = Bodies.Lend();
                    byte[] body = new Col.DeltaRequest { Username = username, Set = Api.WireSet(LibraryEdgeKind.Liked),
                        LastSyncToken = baseline.Head }.ToByteArray();
                    var result = Api.CollectionDelta(body, ct);
                    if (result.Status is 304) return Ok(baseline with { Disposition = MembershipDisposition.VerifiedDelta });
                    if (result.Status is 400 or 404 or 409 or 410 or 509) return Error<LikedSnapshot>(Stale, result.Status);
                    if (!result.Ok) return FailedRead<LikedSnapshot>(result.Status);

                    List<CollectionDeltaItem> delta = [];
                    if (!Decode.LibraryDelta(result.Bytes, delta, out string head) || head.Length == 0)
                        return Error<LikedSnapshot>(Stale, result.Status);
                    return ApplyLikedDelta(baseline, head, delta);
                }

                public Receipt<RootlistSnapshot> Rootlist(CancellationToken ct)
                {
                    var result = List(Api.ListKind.Rootlist, username, ct);
                    if (!result.Ok) return Error<RootlistSnapshot>(result.Code, result.HttpStatus);
                    var list = result.Value!;
                    var entries = Encode.EntriesFromUris(list.Contents.Items.Select(item => item.Uri).ToArray(),
                        list.Contents.Items.Select(item => item.Attributes?.Timestamp ?? 0).ToArray()).ToArray();
                    if (!Balanced(entries)) return Error<RootlistSnapshot>(Unavailable);
                    return Ok(new RootlistSnapshot(Revision(list), entries) { Answer = list.ToByteArray() });
                }

                public Receipt<PlaylistSnapshot> Playlist(string id, CancellationToken ct)
                {
                    var result = List(Api.ListKind.Playlist, id, ct);
                    if (!result.Ok) return Error<PlaylistSnapshot>(result.Code, result.HttpStatus);
                    Pl.SelectedListContent list = result.Value!;
                    ct.ThrowIfCancellationRequested();
                    using var bodies = Bodies.Lend();
                    var visibility = Api.PlaylistPermissionBase(id, ct);
                    Pl.Permission? permission = visibility.Ok && visibility.Length > 0
                        ? Pl.Permission.Parser.ParseFrom(visibility.Bytes) : null;
                    bool known = permission is { HasPermissionLevel: true } && (int)permission.PermissionLevel > 0;
                    bool own = list.OwnerUsername.Equals(username, StringComparison.Ordinal);
                    bool edit = list.Capabilities?.CanEditItems == true;
                    var members = list.Contents.Items.Select(item => new PlaylistMember(item.Uri,
                        item.Attributes is { } attributes ? Convert.ToHexStringLower(attributes.ItemId.Span) : "",
                        item.Attributes?.Timestamp ?? 0)).ToArray();
                    return Ok(new PlaylistSnapshot(id, Revision(list), list.Attributes?.Name ?? "", known && (int)permission!.PermissionLevel == 1,
                        edit, members, own, known)
                    {
                        Answer = list.ToByteArray(), Permission = known ? visibility.Bytes.ToArray() : null,
                    });
                }

                static Receipt<Pl.SelectedListContent> List(Api.ListKind kind, string id, CancellationToken ct)
                {
                    Pl.SelectedListContent? combined = null;
                    int offset = 0;
                    for (int page = 0; page < MaxPages; page++)
                    {
                        ct.ThrowIfCancellationRequested();
                        using var bodies = Bodies.Lend();
                        Api.Result result = Api.AutomationListPage(kind, id, offset, ct);
                        if (!result.Ok) return FailedRead<Pl.SelectedListContent>(result.Status);
                        if (result.Length == 0) return Error<Pl.SelectedListContent>(Unavailable);
                        var answer = Pl.SelectedListContent.Parser.ParseFrom(result.Bytes);
                        if (answer.MultipleHeads || answer.ChangesRequireResync || answer.Contents is not { } part
                            || part.Pos != offset || !ListWrite.IsWellFormedRevision(Revision(answer)))
                            return Error<Pl.SelectedListContent>(Unavailable);
                        if (combined is null) combined = answer;
                        else
                        {
                            if (!answer.Revision.Equals(combined.Revision)) return Error<Pl.SelectedListContent>(Stale);
                            if (combined.HasLength && answer.HasLength && answer.Length != combined.Length) return Error<Pl.SelectedListContent>(Unavailable);
                            combined.Contents.Items.Add(part.Items);
                            combined.Contents.MetaItems.Add(part.MetaItems);
                        }

                        int before = offset;
                        offset += part.Items.Count;
                        if (combined.HasLength && offset > combined.Length)
                            return Error<Pl.SelectedListContent>(Unavailable);
                        if (!part.Truncated && (!combined.HasLength || offset == combined.Length))
                        {
                            combined.Contents.Truncated = false;
                            return Ok(combined);
                        }
                        if (offset == before) return Error<Pl.SelectedListContent>(Unavailable);
                    }
                    return Error<Pl.SelectedListContent>(Unavailable);
                }

                public int CreatePlaylist(string id, string name, CancellationToken ct)
                {
                    using var bodies = Bodies.Lend();
                    return Api.PlaylistCreate(id, Encode.CreateChanges(name, username,
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Encode.NewNonce()), ct).Status;
                }

                public int MakePrivate(string id, CancellationToken ct)
                {
                    using var bodies = Bodies.Lend();
                    return Api.PlaylistVisibility(id, false, ct).Status;
                }

                public int ChangeRootlist(string head, PlaylistOp[] operations, CancellationToken ct)
                {
                    Span<byte> bytes = stackalloc byte[Encode.MaxRevisionBytes];
                    int length = Encode.RevisionBytes(head, bytes);
                    if (length == 0) return 409;
                    using var bodies = Bodies.Lend();
                    return Api.RootlistChanges(username, Encode.RootlistChanges(bytes[..length], operations, username,
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Encode.NewNonce()), ct).Status;
                }

                public int ChangePlaylist(string id, string head, PlaylistOp operation, CancellationToken ct)
                {
                    Span<byte> bytes = stackalloc byte[Encode.MaxRevisionBytes];
                    int length = Encode.RevisionBytes(head, bytes);
                    if (length == 0) return 409;
                    using var bodies = Bodies.Lend();
                    return Api.PlaylistChanges(id, Encode.PlaylistChanges(bytes[..length], [operation], username,
                        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(), Encode.NewNonce()), ct).Status;
                }

                public int SaveTracks(string[] tracks, bool saved, string operationId, CancellationToken ct)
                {
                    using var bodies = Bodies.Lend();
                    return Api.CollectionWrite(Api.CollectionWriteBody(username, LibraryEdgeKind.Liked, tracks,
                        saved, DateTimeOffset.UtcNow.ToUnixTimeSeconds(), operationId), ct).Status;
                }

                static string Revision(Pl.SelectedListContent response)
                {
                    Span<char> text = stackalloc char[160];
                    int length = Api.FormatRevision(response.Revision.Span, text);
                    return new string(text[..length]);
                }

                static Receipt<T> FailedRead<T>(int status) where T : class => Error<T>(status switch
                {
                    401 or 403 => Denied, 404 => NotFound, 409 => Stale, _ => Unavailable,
                }, status);
            }

            static LikedSnapshot Snapshot(string head, Dictionary<string, int> rows, MembershipDisposition disposition)
            {
                var ordered = rows.OrderByDescending(static pair => pair.Value).ToArray();
                return new LikedSnapshot(head, ordered.Select(static row => row.Key).ToArray(), disposition)
                {
                    AddedAt = ordered.Select(static row => row.Value).ToArray(),
                };
            }

            static Receipt<LikedSnapshot> ApplyLikedDelta(LikedSnapshot baseline, string head,
                IEnumerable<CollectionDeltaItem> changes, bool fake = false)
            {
                var membership = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = 0; i < baseline.Tracks.Length; i++)
                    membership[baseline.Tracks[i]] = baseline.AddedAt is { } stamps && i < stamps.Length ? stamps[i] : 0;
                var applied = new Dictionary<string, CollectionDeltaItem>(StringComparer.Ordinal);
                foreach (var item in changes)
                {
                    // The shared wire set carries albums too. Conflicting duplicate track updates require a new baseline.
                    if (!item.Uri.StartsWith("spotify:track:", StringComparison.Ordinal)) continue;
                    if (!ValidTrack(item.Uri, fake)) return Error<LikedSnapshot>(Unavailable);
                    if (applied.TryGetValue(item.Uri, out var prior))
                    {
                        if (prior != item) return Error<LikedSnapshot>(Stale);
                        continue;
                    }
                    applied.Add(item.Uri, item);
                    if (item.Removed) membership.Remove(item.Uri);
                    else membership[item.Uri] = item.AddedAt;
                }
                if (head == baseline.Head && !membership.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(baseline.Tracks))
                    return Error<LikedSnapshot>(Stale);
                return Ok(Snapshot(head, membership, MembershipDisposition.VerifiedDelta));
            }

            static bool Balanced(RootlistEntry[] entries)
            {
                var open = new Stack<string>();
                var folders = new HashSet<string>(StringComparer.Ordinal);
                foreach (RootlistEntry row in entries)
                {
                    if (row.Kind == (int)RootlistKind.FolderStart)
                    {
                        string id = Encode.GroupIdOf(row.Uri);
                        if (!ValidFolder(id) || !folders.Add(id)) return false;
                        open.Push(id);
                    }
                    else if (row.Kind == (int)RootlistKind.FolderEnd)
                    {
                        if (!open.TryPop(out string? id) || id != Encode.GroupIdOf(row.Uri)) return false;
                    }
                }
                return open.Count == 0;
            }
        }
    }
}
