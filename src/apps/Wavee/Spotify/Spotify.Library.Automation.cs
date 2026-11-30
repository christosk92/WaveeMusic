namespace Wavee;

public static partial class Spotify
{
    public static partial class Library
    {
        /// <summary>Settled library operations for durable automation. Capture grants and persist intent before calling.</summary>
        internal static partial class Automation
        {
            internal enum MembershipDisposition : byte { VerifiedDelta, VerifiedSnapshot, NeedsConfirmation, Incomplete }
            internal sealed record Account(string Username, uint ScopeEpoch, uint SessionEpoch, bool Fake = false);
            internal sealed record LikedSnapshot(string Head, string[] Tracks, MembershipDisposition Disposition)
            {
                internal int[]? AddedAt { get; init; }
            }
            internal sealed record RootlistSnapshot(string Head, RootlistEntry[] Entries)
            {
                internal byte[]? Answer { get; init; }
            }
            internal sealed record PlaylistSnapshot(string Id, string Head, string Title, bool IsPrivate, bool CanEdit,
                PlaylistMember[] Items, bool IsOwner = true, bool VisibilityKnown = true)
            {
                internal byte[]? Answer { get; init; }
                internal byte[]? Permission { get; init; }
            }
            internal sealed record Receipt<T>(string Code, T? Value, int HttpStatus) where T : class
            {
                internal bool Ok => Code == "ok" && Value is not null;
            }

            const int MaxBatch = 100;
            const string Stale = "STALE_REVISION", Unavailable = "SOURCE_INCOMPLETE", Unknown = "OUTCOME_UNKNOWN",
                Repair = "REPAIR_REQUIRED", Denied = "PERMISSION_DENIED", NotFound = "NOT_FOUND", Invalid = "INVALID_ARGUMENTS";

            internal static event Action<string, string?>? Dirty;
            internal static void NoteDirty(string relation, string? id = null) => Dirty?.Invoke(relation, id);

            internal static Account? Capture()
            {
                if (Entities.Current is not { } scope || scope.MeSlot <= Table.None) return null;
                Session session = Current;
                if (Platform.Args.Fake) return new Account(scope.Key.Account, scope.Epoch, session.Epoch, Fake: true);
                if (!IsAccountScope(scope) || !session.IsOnline || !session.LoggedIn) return null;
                return new Account(scope.Key.Account, scope.Epoch, session.Epoch);
            }

            internal static string NewPlaylistId() => Api.NewPlaylistId();
            internal static string NewFolderId() => Encode.NewGroupId();
            internal static string NewItemId() => Api.NewItemId();

            internal static Task<Receipt<LikedSnapshot>> ReadLikedAsync(Account account, LikedSnapshot? baseline, CancellationToken ct) =>
                RunAsync(account, provider => ReadLiked(provider, baseline, ct), ct, "liked");

            internal static Task<Receipt<RootlistSnapshot>> ReadRootlistAsync(Account account, CancellationToken ct) =>
                RunAsync(account, provider => provider.Rootlist(ct), ct, "folders");

            internal static Task<Receipt<PlaylistSnapshot>> ReadPlaylistAsync(Account account, string id, CancellationToken ct) =>
                !ValidPlaylist(id, account.Fake) ? InvalidAsync<PlaylistSnapshot>()
                    : RunAsync(account, provider => provider.Playlist(id, ct), ct, "playlist", id);

            internal static Task<Receipt<PlaylistSnapshot>> CreatePlaylistAsync(Account account, string id, string name, CancellationToken ct) =>
                !ValidPlaylist(id, account.Fake) || !ValidName(name) ? InvalidAsync<PlaylistSnapshot>()
                    : RunAsync(account, provider => CreatePlaylist(provider, id, name, ct), ct, "playlist", id);

            internal static Task<Receipt<PlaylistSnapshot>> SetPrivateAsync(Account account, string id, string expectedHead, CancellationToken ct) =>
                !ValidPlaylist(id, account.Fake) || string.IsNullOrEmpty(expectedHead) ? InvalidAsync<PlaylistSnapshot>()
                    : RunAsync(account, provider => SetPrivate(provider, id, expectedHead, ct), ct, "playlist", id);

            internal static Task<Receipt<RootlistSnapshot>> CreateFolderAsync(Account account, string expectedHead, string folderId,
                string title, string? parentFolderId, CancellationToken ct) =>
                !ValidFolder(folderId) || !ValidName(title) || parentFolderId is not null && !ValidFolder(parentFolderId)
                    ? InvalidAsync<RootlistSnapshot>()
                    : RunAsync(account, provider => CreateFolder(provider, expectedHead, folderId, title, parentFolderId, ct), ct, "folders");

            internal static Task<Receipt<RootlistSnapshot>> PlacePlaylistAsync(Account account, string expectedHead, string id,
                string? folderId, CancellationToken ct) =>
                !ValidPlaylist(id, account.Fake) || folderId is not null && !ValidFolder(folderId) ? InvalidAsync<RootlistSnapshot>()
                    : RunAsync(account, provider => PlacePlaylist(provider, expectedHead, id, folderId, ct), ct, "folders");

            internal static Task<Receipt<RootlistSnapshot>> PlacePlaylistsAsync(Account account, string expectedHead,
                IReadOnlyList<string> ids, string folderId, CancellationToken ct)
            {
                if (!ValidFolder(folderId) || ids.Count is < 1 or > MaxBatch ||
                    ids.Any(id => !ValidPlaylist(id, account.Fake)) || ids.Distinct(StringComparer.Ordinal).Count() != ids.Count)
                    return InvalidAsync<RootlistSnapshot>();
                string[] frozen = ids.ToArray();
                return RunAsync(account, provider => PlacePlaylists(provider, expectedHead, frozen, folderId, ct), ct, "folders");
            }

            internal static Task<Receipt<PlaylistSnapshot>> AddRowsAsync(Account account, string expectedHead, string id,
                IReadOnlyList<PlaylistMember> items, CancellationToken ct) =>
                WriteRowsAsync(account, expectedHead, id, items, add: true, requireOwner: true, expectedPrivate: true, ct);

            internal static Task<Receipt<PlaylistSnapshot>> RemoveRowsAsync(Account account, string expectedHead, string id,
                IReadOnlyList<PlaylistMember> items, CancellationToken ct) =>
                WriteRowsAsync(account, expectedHead, id, items, add: false, requireOwner: true, expectedPrivate: true, ct);

            internal static Task<Receipt<PlaylistSnapshot>> EditReviewedRowsAsync(Account account, string expectedHead,
                string id, IReadOnlyList<PlaylistMember> rows, bool add, bool expectedPrivate, CancellationToken ct) =>
                WriteRowsAsync(account, expectedHead, id, rows, add, requireOwner: false, expectedPrivate, ct);

            static Task<Receipt<PlaylistSnapshot>> WriteRowsAsync(Account account, string expectedHead, string id,
                IReadOnlyList<PlaylistMember> items, bool add, bool requireOwner, bool expectedPrivate, CancellationToken ct)
            {
                if (!ValidPlaylist(id, account.Fake) || !ValidItems(items, account.Fake, allowEpisodes: !requireOwner))
                    return InvalidAsync<PlaylistSnapshot>();
                var frozen = items.ToArray();
                return RunAsync(account, provider => WriteRows(provider, expectedHead, id, frozen, add, requireOwner,
                    expectedPrivate, ct), ct, "playlist", id);
            }

            internal static Task<Receipt<LikedSnapshot>> SaveTracksAsync(Account account, string expectedHead,
                IReadOnlyList<string> tracks, bool saved, string operationId, CancellationToken ct)
            {
                if (tracks.Count is < 1 or > MaxBatch || string.IsNullOrEmpty(expectedHead)
                    || operationId.Length is < 1 or > 128 || tracks.Any(uri => !ValidTrack(uri, account.Fake)))
                    return InvalidAsync<LikedSnapshot>();
                string[] frozen = tracks.Distinct(StringComparer.Ordinal).ToArray();
                return RunAsync(account, provider => SaveTracks(provider, expectedHead, frozen, saved, operationId, ct), ct, "liked");
            }

            internal static string? ParentOf(RootlistSnapshot root, string playlistId)
            {
                int at = UniquePlaylistIndex(root.Entries, PlaylistUri(playlistId));
                return ParentAt(root.Entries, at);
            }

            static int UniquePlaylistIndex(RootlistEntry[] entries, string uri)
            {
                int index = -1;
                for (int i = 0; i < entries.Length; i++)
                {
                    if (entries[i].Kind != (int)RootlistKind.Item || entries[i].Uri != uri) continue;
                    if (index >= 0) return -2;
                    index = i;
                }
                return index;
            }

            static string? ParentAt(RootlistEntry[] entries, int at)
            {
                if (at < 0) return null;
                int parentDepth = entries[at].Depth - 1;
                for (int i = at - 1; i >= 0; i--)
                    if (entries[i].Depth == parentDepth && entries[i].Kind == (int)RootlistKind.FolderStart)
                        return Encode.GroupIdOf(entries[i].Uri);
                return null;
            }

            static bool ValidPlaylist(string id, bool fake = false)
            {
                if (fake) return id.Length is >= 1 and <= 22 && id.All(char.IsAsciiLetterOrDigit);
                return Base62.TryDecode(id.AsSpan(), out _);
            }

            static bool ValidTrack(string uri, bool fake = false) => uri.StartsWith("spotify:track:", StringComparison.Ordinal)
                && ValidPlaylist(uri["spotify:track:".Length..], fake);

            static bool ValidFolder(string id) => id.Length is >= 1 and <= 32 && id.All(char.IsAsciiHexDigit);
            static bool ValidName(string title) => title.Length <= 120 && !string.IsNullOrWhiteSpace(title);

            static bool ValidItems(IReadOnlyList<PlaylistMember> items, bool fake, bool allowEpisodes)
            {
                var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                return items.Count is >= 1 and <= MaxBatch && items.All(item =>
                    (ValidTrack(item.Uri, fake) || allowEpisodes && item.Uri.StartsWith("spotify:episode:", StringComparison.Ordinal)
                        && ValidPlaylist(item.Uri["spotify:episode:".Length..], fake))
                    && item.ItemId.Length is >= 2 and <= 128 && item.ItemId.Length % 2 == 0
                    && item.ItemId.All(char.IsAsciiHexDigit) && ids.Add(item.ItemId));
            }

            static string PlaylistUri(string id) => "spotify:playlist:" + id;
            static Receipt<T> Ok<T>(T value, int status = 200) where T : class => new("ok", value, status);
            static Receipt<T> Error<T>(string code, int status = 0, T? value = null) where T : class => new(code, value, status);
            static Task<Receipt<T>> InvalidAsync<T>() where T : class => Task.FromResult(Error<T>(Invalid));

            static bool CurrentAccount(Account account)
            {
                var scope = Entities.Current;
                var session = Current;
                return scope is not null && scope.Epoch == account.ScopeEpoch && session.Epoch == account.SessionEpoch
                    && scope.Key.Account.Equals(account.Username, StringComparison.Ordinal)
                    && (account.Fake ? Platform.Args.Fake : session.LoggedIn && session.IsOnline);
            }

            static readonly SemaphoreSlim ProviderGate = new(1, 1);

            static async Task<Receipt<T>> RunAsync<T>(Account account, Func<IAutomationTransport, Receipt<T>> work, CancellationToken ct,
                string relation, string? id = null) where T : class
            {
                await ProviderGate.WaitAsync(ct).ConfigureAwait(false);
                try
                {
                    return await HostRuntime.OnWriterAsync<Receipt<T>>(
                        () => new ValueTask<Receipt<T>>(RunOnWriter(account, work, ct, relation, id)), CancellationToken.None)
                        .ConfigureAwait(false);
                }
                finally { ProviderGate.Release(); }
            }

            internal static IAutomationTransport MakeProvider(Account account) =>
                account.Fake ? FakeTransport.For(account) : new LiveTransport(account.Username);

            static Task<Receipt<T>> RunOnWriter<T>(Account account, Func<IAutomationTransport, Receipt<T>> work,
                CancellationToken ct, string relation, string? id) where T : class
            {
                if (ct.IsCancellationRequested) return Task.FromCanceled<Receipt<T>>(ct);
                if (!CurrentAccount(account)) return Task.FromResult(Error<T>(Denied));
                ulong version = CommittedVersion(relation, id);
                if (account.Fake)
                {
                    var receipt = work(Net.AutomationSource(account));
                    Publish(account, receipt, relation, id, version);
                    return Task.FromResult(receipt);
                }

                var done = new TaskCompletionSource<Receipt<T>>(TaskCreationOptions.RunContinuationsAsynchronously);
                if (!Net.Run(() =>
                {
                    if (ct.IsCancellationRequested) { done.TrySetCanceled(ct); return; }
                    if (!CurrentAccount(account)) { done.TrySetResult(Error<T>(Denied)); return; }
                    try
                    {
                        using var guard = Api.ForAccount(account.Username);
                        if (!CurrentAccount(account)) { done.TrySetResult(Error<T>(Denied)); return; }
                        Receipt<T> receipt = work(Net.AutomationSource(account));
                        Post(() =>
                        {
                            if (!CurrentAccount(account)) { done.TrySetResult(Error<T>(Denied)); return; }
                            try
                            {
                                Publish(account, receipt, relation, id, version);
                                done.TrySetResult(receipt);
                            }
                            catch (Exception ex)
                            {
                                Log.Warn("library", "could not publish automation receipt (" + ex.GetType().Name + ")");
                                done.TrySetResult(receipt);
                            }
                        });
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { done.TrySetCanceled(ct); }
                    catch (Exception ex)
                    {
                        Log.Warn("library", "automation provider operation failed (" + ex.GetType().Name + ")");
                        done.TrySetResult(Error<T>(Unavailable));
                    }
                })) done.TrySetResult(Error<T>(Unavailable));
                return done.Task;
            }

            static readonly Dictionary<(string Relation, string? Id), string> s_heads = [];
            static readonly Dictionary<(string Relation, string? Id), string> s_landed = [];
            static uint s_headScope;
            static void Publish<T>(Account account, Receipt<T> receipt, string relation, string? id, ulong version) where T : class
            {
                if (!receipt.Ok) return;
                if (s_headScope != account.ScopeEpoch)
                {
                    s_heads.Clear();
                    s_landed.Clear();
                    s_headScope = account.ScopeEpoch;
                }
                string? head = receipt.Value switch
                {
                    LikedSnapshot liked => liked.Head,
                    RootlistSnapshot root => root.Head,
                    PlaylistSnapshot playlist => playlist.Head + ":" + playlist.IsPrivate + ":" + playlist.CanEdit + ":" + playlist.VisibilityKnown,
                    _ => null,
                };
                if (head is null) return;
                var key = (relation, id);
                bool changed = !s_heads.TryGetValue(key, out string? known) || known != head;
                if (changed && s_heads.Count >= 4096) { s_heads.Clear(); s_landed.Clear(); }
                s_heads[key] = head;
                if ((!s_landed.TryGetValue(key, out string? committed) || committed != head)
                    && version == CommittedVersion(relation, id) && LandVerified(account, receipt.Value))
                    s_landed[key] = head;
                if (changed) NoteDirty(relation, id);
            }
        }
    }
}
