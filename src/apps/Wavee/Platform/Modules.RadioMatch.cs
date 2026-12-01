using System.Globalization;
using System.Text;
using FluentGpu.Signals;

namespace Wavee;

public static partial class Modules
{
    const int RadioSearchLimit = 12;

    static async Task<Track> MatchRadioTrackAsync(string title, string? artist, string? spotifyUri, string? isrc,
        CancellationToken ct)
    {
        var session = Spotify.Current;
        if (!session.IsOnline) return default;

        EntityId direct = RadioSpotifyTrackId(spotifyUri);
        string titleKey = RadioCreditKey(title);
        string artistKey = RadioCreditKey(artist);
        bool canSearch = titleKey.Length != 0 && artistKey.Length != 0;
        if (!direct.IsValid && !canSearch) return default;

        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(TimeSpan.FromSeconds(8));
        CancellationToken lookup = budget.Token;
        var capture = new TaskCompletionSource<Scope?>(TaskCreationOptions.RunContinuationsAsynchronously);
        Playback.ToUi(() => capture.TrySetResult(lookup.IsCancellationRequested ? null : Entities.Current));

        try
        {
            Scope? scope = await capture.Task.WaitAsync(lookup).ConfigureAwait(false);
            if (scope is null) return default;
            string expectedIsrc = RadioIsrc(isrc);
            if (direct.IsValid)
            {
                Track track = default;
                Track match = await WatchRadioCatalog(scope, session.Epoch, () =>
                {
                    track = Entities.Track(direct);
                    Entities.Ensure(track, TrackFields.Identity);
                }, () => ReadRadioDirectTrack(scope, track, expectedIsrc), lookup).ConfigureAwait(false);
                if (match.Slot != Table.None || !canSearch) return match;
            }

            string query = $"{title.Trim()} {artist!.Trim()}";
            Search search = default;
            Track[]? candidates = await WatchRadioCatalog<Track[]?>(scope, session.Epoch, () =>
            {
                search = Entities.Search(query.AsSpan(), SearchFacet.Tracks);
                Entities.Ensure(search, SearchFields.Results);
            }, () => ReadRadioCandidates(scope, search, titleKey), lookup).ConfigureAwait(false);
            if (candidates is not { Length: > 0 }) return default;

            return await WatchRadioCatalog(scope, session.Epoch,
                () => Entities.Ensure(candidates, TrackFields.Identity | TrackFields.Isrc),
                () => ReadRadioRecording(scope, candidates, titleKey, artistKey, expectedIsrc), lookup).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && lookup.IsCancellationRequested)
        {
            return default;
        }
    }

    static (bool Ready, Track Value) ReadRadioDirectTrack(Scope scope, Track track, string expectedIsrc)
    {
        if (!track.IsValid || !track.IsPlayable) return (true, default);
        var identity = scope.Tracks.Observe(track.Slot, (uint)TrackFields.Identity);
        if (RadioCatalogPending(identity)) return default;
        if (track.TitleId.IsEmpty || track.ArtistLineId.IsEmpty) return (true, default);

        if (expectedIsrc.Length != 0 && track.Knows(TrackFields.Isrc))
        {
            string actual = RadioIsrc(Entities.Strings.Resolve(track.IsrcId));
            if (actual.Length != 0 && actual != expectedIsrc) return (true, default);
        }

        HydrateRadioAlbum(track);
        return (true, track);
    }

    static (bool Ready, Track[]? Value) ReadRadioCandidates(Scope scope, Search search, string titleKey)
    {
        var state = scope.Searches.Observe(search.Slot, (uint)SearchFields.Results);
        if (state != GroupState.Known) return (PageReadiness.Stopped(state), null);

        List<Track> candidates = [];
        int count = Math.Min(search.ResultCount, RadioSearchLimit);
        for (int i = 0; i < count; i++)
        {
            EntityRef hit = search.ResultRef(i);
            if (hit.IsNone || hit.Kind != EntityKind.Track) continue;
            Track track = new(hit.Slot);
            if (!track.IsValid || track.Id.Provider != EntityProvider.Spotify || candidates.Contains(track)) continue;
            if (track.TitleId.IsEmpty || RadioCreditKey(track.Title) == titleKey) candidates.Add(track);
        }
        return (true, candidates.ToArray());
    }

    static (bool Ready, Track Value) ReadRadioRecording(Scope scope, Track[] candidates, string titleKey,
        string artistKey, string expectedIsrc)
    {
        _ = scope.Tracks.Changed.Value;
        _ = scope.Artists.Changed.Value;
        Track winner = default;
        string winnerIsrc = "";

        foreach (Track track in candidates)
        {
            if (!track.IsPlayable) continue;
            var credits = scope.Tracks.StateOf(track.Slot, (uint)(TrackFields.Title | TrackFields.Artists));
            if (RadioCatalogPending(credits)) return default;
            if (credits != GroupState.Known || RadioCreditKey(track.Title) != titleKey) continue;

            string billed = Entities.Strings.Resolve(track.ArtistLineId);
            var artistSlots = track.ArtistSlots;
            Artist lead = artistSlots.IsEmpty ? default : new(artistSlots[0]);
            if (RadioCreditKey(billed) != artistKey && (!lead.IsValid || RadioCreditKey(lead.Name) != artistKey)) continue;

            var recording = scope.Tracks.StateOf(track.Slot, (uint)TrackFields.Isrc);
            if (RadioCatalogPending(recording)) return default;
            string actualIsrc = RadioIsrc(Entities.Strings.Resolve(track.IsrcId));
            if (expectedIsrc.Length != 0 && actualIsrc != expectedIsrc) continue;

            // Different releases may list the same recording. Their ISRC must corroborate it.
            if (winner.IsValid && (actualIsrc.Length == 0 || actualIsrc != winnerIsrc)) return (true, default);
            if (winner.IsValid && (!winner.ImageId.IsEmpty || track.ImageId.IsEmpty)) continue;
            winner = track;
            winnerIsrc = actualIsrc;
        }

        if (winner.IsValid) HydrateRadioAlbum(winner);
        return (true, winner);
    }

    static void HydrateRadioAlbum(Track track)
    {
        var album = track.Album;
        if (album.IsValid && !album.Knows(AlbumFields.Title | AlbumFields.Image))
            Entities.Ensure(album, AlbumFields.Title | AlbumFields.Image);
    }

    static bool RadioCatalogPending(GroupState state) => state is GroupState.Unasked or GroupState.Inflight;

    static async Task<T> WatchRadioCatalog<T>(Scope scope, uint sessionEpoch, Action request,
        Func<(bool Ready, T Value)> inspect, CancellationToken ct)
    {
        var result = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        Effect? watch = null;

        AttachWatcher();
        try
        {
            return await result.Task.WaitAsync(ct).ConfigureAwait(false);
        }
        finally
        {
            result.TrySetCanceled();
            Playback.ToUi(() => watch?.Dispose());
        }

        void AttachWatcher() => Playback.ToUi(() =>
        {
            try
            {
                if (ct.IsCancellationRequested || result.Task.IsCompleted) return;
                if (!IsCurrent()) { result.TrySetResult(default!); return; }
                request();

                var runtime = new ReactiveRuntime();
                bool posted = false;
                runtime.FrameRequested = () =>
                {
                    if (posted || result.Task.IsCompleted) return;
                    posted = true;
                    Playback.ToUi(() =>
                    {
                        posted = false;
                        if (!result.Task.IsCompleted) runtime.Flush();
                    });
                };
                watch = new Effect(runtime, () =>
                {
                    _ = Entities.ScopeEpoch.Value;
                    if (ct.IsCancellationRequested || result.Task.IsCompleted) return;
                    if (!IsCurrent()) { result.TrySetResult(default!); return; }
                    try
                    {
                        var answer = inspect();
                        if (answer.Ready) result.TrySetResult(answer.Value);
                    }
                    catch (Exception ex) { result.TrySetException(ex); }
                });
            }
            catch (Exception ex) { result.TrySetException(ex); }
        });

        bool IsCurrent() => ReferenceEquals(scope, Entities.Current) && Spotify.Current is { IsOnline: true } active
            && active.Epoch == sessionEpoch;
    }

    static EntityId RadioSpotifyTrackId(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return default;
        const string prefix = "spotify:track:";
        value = value.Trim();
        ReadOnlySpan<char> id;
        if (value.StartsWith(prefix, StringComparison.Ordinal)) id = value.AsSpan(prefix.Length);
        else if (Uri.TryCreate(value, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps
            && url.Host == "open.spotify.com" && url.IsDefaultPort && url.UserInfo.Length == 0)
        {
            id = url.AbsolutePath.AsSpan().TrimEnd('/');
            if (id.StartsWith("/intl-", StringComparison.Ordinal))
            {
                int slash = id[1..].IndexOf('/');
                if (slash < 0) return default;
                id = id[(slash + 1)..];
            }
            if (!id.StartsWith("/track/", StringComparison.Ordinal)) return default;
            id = id[7..];
        }
        else return default;

        if (id.Length != 22) return default;
        foreach (char c in id) if (!char.IsAsciiLetterOrDigit(c)) return default;
        return EntityId.TryParse(string.Concat(prefix.AsSpan(), id), out var entity) ? entity : default;
    }

    static string RadioIsrc(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 20) return "";
        string code = value.Trim().Replace("-", "", StringComparison.Ordinal).ToUpperInvariant();
        if (code.Length != 12 || !char.IsAsciiLetter(code[0]) || !char.IsAsciiLetter(code[1])) return "";
        foreach (char c in code.AsSpan(2, 3)) if (!char.IsAsciiLetterOrDigit(c)) return "";
        foreach (char c in code.AsSpan(5)) if (!char.IsAsciiDigit(c)) return "";
        return code;
    }

    static string RadioCreditKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > 200) return "";
        string exact = LocalMatch.Exact(value);
        var key = new StringBuilder(exact.Length);
        Span<char> utf16 = stackalloc char[2];
        bool separator = false;
        // Keep version words, word boundaries and script marks, while allowing different punctuation around a credit.
        foreach (Rune rune in exact.EnumerateRunes())
        {
            if (rune.Value is '\'' or 0x2019) continue;
            var category = Rune.GetUnicodeCategory(rune);
            if (Rune.IsLetterOrDigit(rune) || rune.Value == '&' || category is UnicodeCategory.NonSpacingMark
                or UnicodeCategory.SpacingCombiningMark or UnicodeCategory.EnclosingMark)
            {
                if (separator && key.Length != 0) key.Append(' ');
                key.Append(utf16[..rune.EncodeToUtf16(utf16)]);
                separator = false;
            }
            else separator = true;
        }
        return key.ToString();
    }
}
