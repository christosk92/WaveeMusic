using System.Buffers;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.Json.Serialization;
using Wavee.Sdk;

namespace Wavee.Module.Radio;

/// <summary>Confirms a heard cue against the main stations' public broadcaster playlists.</summary>
internal sealed class TalpaRadioCues(HttpClient http, ProductInfoHeaderValue userAgent, Action<ModuleLogLevel, string> log)
{
    private const int MaxPageBytes = 1024 * 1024;
    private const int MaxFieldLength = 256;
    private static readonly TimeSpan RefreshInterval = TimeSpan.FromSeconds(20);
    private static readonly TimeSpan FailureCooldown = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan RequestTimeout = TimeSpan.FromSeconds(4);
    private static readonly TimeSpan TitleOnlyAge = TimeSpan.FromMinutes(8);
    private static readonly TimeSpan ArtistAndTitleAge = TimeSpan.FromMinutes(12);
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromSeconds(10);

    private readonly Feed _sky = new("sky-radio", "https://www.skyradio.nl/playlist/sky-radio");
    private readonly Feed _radio538 = new("radio-538", "https://www.538.nl/playlist/radio-538");

    private sealed class Feed(string slug, string url)
    {
        public readonly string Slug = slug;
        public readonly string Url = url;
        public readonly object Gate = new();
        public PlaylistCue[] Entries = [];
        public DateTimeOffset RefreshAfter;
        public Task<PlaylistCue[]>? Pending;
    }

    private sealed record PlaylistCue(RadioCueResult Result, DateTimeOffset BroadcastAt, string TitleKey,
        string ArtistKey, string RecordingKey);

    public async ValueTask<RadioCueResult?> MatchAsync(RadioCueRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (FeedOf(request.StreamUrl) is not { } feed || Key(request.Title) is not { Length: > 0 } titleKey) return null;
        string artistKey = Key(request.Artist);
        if (!string.IsNullOrWhiteSpace(request.Artist) && artistKey.Length == 0) return null;

        DateTimeOffset heardAt = DateTimeOffset.UtcNow;
        Task<PlaylistCue[]> snapshot;
        lock (feed.Gate)
        {
            if (heardAt < feed.RefreshAfter) snapshot = Task.FromResult(feed.Entries);
            else if (feed.Pending is { IsCompleted: false } pending) snapshot = pending;
            else snapshot = feed.Pending = RefreshAsync(feed);
        }

        var entries = await snapshot.WaitAsync(ct).ConfigureAwait(false);
        DateTimeOffset earliest = heardAt - (artistKey.Length == 0 ? TitleOnlyAge : ArtistAndTitleAge);
        DateTimeOffset latest = heardAt + ClockTolerance;
        PlaylistCue? confirmed = null;
        foreach (var cue in entries)
        {
            if (cue.BroadcastAt < earliest || cue.BroadcastAt > latest || cue.TitleKey != titleKey) continue;
            if (artistKey.Length > 0 && cue.ArtistKey != artistKey) continue;
            if (confirmed is not null && confirmed.RecordingKey != cue.RecordingKey) return null;
            if (confirmed is null || cue.BroadcastAt > confirmed.BroadcastAt) confirmed = cue;
        }
        return confirmed?.Result;
    }

    private Feed? FeedOf(string? url)
    {
        if (url is not { Length: <= 4096 } || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || uri.Scheme is not ("http" or "https")) return null;

        string mount;
        const string redirect = "/api/livestream-redirect/";
        if (uri.Host is "playerservices.streamtheworld.com" or "nl-playerservices.streamtheworld.com"
            && uri.AbsolutePath.StartsWith(redirect, StringComparison.OrdinalIgnoreCase))
            mount = uri.AbsolutePath[redirect.Length..];
        else if (uri.Host.EndsWith(".live.streamtheworld.com", StringComparison.OrdinalIgnoreCase))
            mount = uri.AbsolutePath[1..];
        else return null;

        return mount.ToUpperInvariant() switch
        {
            "SKYRADIO" or "SKYRADIO.MP3" or "SKYRADIO_SC" or "SKYRADIOAAC2" or "SKYRADIOAAC2.AAC" => _sky,
            "RADIO538" or "RADIO538.MP3" or "RADIO538_SC" or "RADIO538AAC2" or "RADIO538AAC2.AAC" => _radio538,
            _ => null,
        };
    }

    private async Task<PlaylistCue[]> RefreshAsync(Feed feed)
    {
        PlaylistCue[]? loaded = null;
        try
        {
            using var timeout = new CancellationTokenSource(RequestTimeout);
            using var request = new HttpRequestMessage(HttpMethod.Get, feed.Url);
            request.Headers.UserAgent.Add(userAgent);
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("text/html"));
            request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                .ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                loaded = await ReadPlaylistAsync(response.Content, feed.Slug, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or JsonException or OperationCanceledException
            or ObjectDisposedException)
        {
            // Publisher metadata is optional. Leave the ICY cue and any still-recent last-good data intact.
        }

        log(ModuleLogLevel.Debug, $"radio.metadata.publisher station={feed.Slug} outcome={(loaded is null ? "unavailable" : "success")}");
        lock (feed.Gate)
        {
            if (loaded is not null) feed.Entries = loaded;
            feed.RefreshAfter = DateTimeOffset.UtcNow + (loaded is null ? FailureCooldown : RefreshInterval);
            return feed.Entries;
        }
    }

    private static async Task<PlaylistCue[]?> ReadPlaylistAsync(HttpContent content, string slug, CancellationToken ct)
    {
        if (content.Headers.ContentLength is > MaxPageBytes) return null;
        await using var stream = await content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        byte[] buffer = ArrayPool<byte>.Shared.Rent(MaxPageBytes);
        try
        {
            int count = 0;
            while (count < MaxPageBytes)
            {
                int read = await stream.ReadAsync(buffer.AsMemory(count, MaxPageBytes - count), ct).ConfigureAwait(false);
                if (read == 0) break;
                count += read;
            }
            return ParsePlaylist(buffer.AsSpan(0, count), slug);
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    private static PlaylistCue[]? ParsePlaylist(ReadOnlySpan<byte> html, string slug)
    {
        int marker = html.IndexOf("<script id=\"__NEXT_DATA__\""u8);
        if (marker < 0) return null;
        var script = html[marker..];
        int open = script.IndexOf((byte)'>');
        if (open < 0) return null;
        script = script[(open + 1)..];
        int close = script.IndexOf("</script>"u8);
        if (close < 0) return null;

        var document = JsonSerializer.Deserialize(script[..close], TalpaPlaylistJson.Default.TalpaPage);
        if (document?.Props?.PageProps is not { InitialPlaylist: { } groups } page
            || !string.Equals(page.InitialStationSourceSlug, slug, StringComparison.Ordinal)) return null;

        var entries = new List<PlaylistCue>();
        foreach (var group in groups)
        {
            if (group is null) continue;
            foreach (var row in group)
            {
                if (row is not { Type: "playout", BroadcastDate: { } date, Track: { Type: "track", Title: { } title } track }
                    || !DateTimeOffset.TryParse(date, System.Globalization.CultureInfo.InvariantCulture,
                        System.Globalization.DateTimeStyles.None, out var broadcastAt)) continue;
                string titleKey = Key(title);
                string artistKey = Key(track.ArtistName);
                if (titleKey.Length == 0 || artistKey.Length == 0) continue;

                string? spotifyUri = SpotifyUri(track.SpotifyLink);
                string? isrc = ValidIdentifier(track.Isrc, 12) ? track.Isrc!.ToUpperInvariant() : null;
                string? artwork = Uri.TryCreate(track.ImageUrl, UriKind.Absolute, out var image)
                    && image.Scheme == "https" && image.Host == "img.talparad.io" ? image.AbsoluteUri : null;
                string? recording = isrc ?? spotifyUri ?? (track.Id is { Length: > 0 and <= 128 } id ? id : null);
                if (recording is null) continue;

                var result = new RadioCueResult(title.Trim(), track.ArtistName!.Trim(), artwork, spotifyUri, isrc,
                    broadcastAt.ToUnixTimeMilliseconds());
                entries.Add(new PlaylistCue(result, broadcastAt, titleKey, artistKey, recording));
            }
        }
        return entries.ToArray();
    }

    private static string Key(string? text)
    {
        if (text is not { Length: > 0 and <= MaxFieldLength }) return "";
        Span<char> buffer = stackalloc char[text.Length];
        int length = 0;
        foreach (char c in text)
            if (char.IsLetterOrDigit(c)) buffer[length++] = char.ToUpperInvariant(c);
        return new string(buffer[..length]);
    }

    private static string? SpotifyUri(string? link)
    {
        const string prefix = "/track/";
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != "https" || uri.Host != "open.spotify.com"
            || !uri.AbsolutePath.StartsWith(prefix, StringComparison.Ordinal)) return null;
        string id = uri.AbsolutePath[prefix.Length..];
        return ValidIdentifier(id, 22) ? "spotify:track:" + id : null;
    }

    private static bool ValidIdentifier(string? value, int width)
        => value?.Length == width && value.All(char.IsAsciiLetterOrDigit);
}

internal sealed record TalpaPage(TalpaProps? Props);
internal sealed record TalpaProps(TalpaPageProps? PageProps);
internal sealed record TalpaPageProps(string? InitialStationSourceSlug, TalpaPlaylistRow?[]?[]? InitialPlaylist);
internal sealed record TalpaPlaylistRow(string? Type, string? BroadcastDate, TalpaTrack? Track);
internal sealed record TalpaTrack(string? Type, string? Id, string? Title, string? ArtistName, string? ImageUrl,
    string? SpotifyLink, string? Isrc);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase)]
[JsonSerializable(typeof(TalpaPage))]
internal sealed partial class TalpaPlaylistJson : JsonSerializerContext;
