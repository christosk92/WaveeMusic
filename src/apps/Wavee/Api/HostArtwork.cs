using System.Text.Json.Nodes;
using FluentGpu.Foundation;
using FluentGpu.Media;
using Wavee.Sdk.Host;

namespace Wavee;

/// <summary><c>artwork.read</c>: one item's cover as base64 bytes, for a client that cannot load the CDN url the
/// <c>display</c> projection carries (a sandboxed page whose content policy blocks external images). The bytes come through
/// the same fetcher the image pipeline uses, disk-first over the app's image cache, so a cover already on screen is a disk
/// hit. A Spotify album or artist image is asked at its smallest rendition that covers the requested edge (at most 300 or
/// 320 pixels), and any answer is capped in bytes so it fits one Host API line.</summary>
internal static class HostArtwork
{
    /// <summary>Base64 grows this by a third; the Host API caps a line at 256 KiB.</summary>
    const int MaxBytes = 160 * 1024;
    const string Cdn = "https://i.scdn.co/image/";

    static readonly Lazy<DefaultImageFetcher> s_fetcher = new(static () => new DefaultImageFetcher(
        http: DefaultImageFetcher.CreateClient(static inner => Wire.Handler("images", inner, storms: false)),
        diskCache: new DiskImageCache(Settings.ImageCacheDirectory())));

    /// <summary>Resolves the handle on the writer, then fetches off it.</summary>
    internal static ValueTask<JsonObject> RunAsync(JsonObject args, CancellationToken ct)
    {
        string handle = HostWire.String(args, "handle")!;
        int edge = HostWire.Integer(args, "size") ?? 300;
        EntityRef row = HostHandles.TryEntity(handle, out EntityId id) ? Entities.Ref(id) : default;
        if (row.IsNone) return Fail("TARGET_UNAVAILABLE", "The handle is expired or unavailable. Read current state and retry.");

        string? source = Controls.ArtUrl(ImageOf(row));
        if (source is null) return Fail("NO_ARTWORK", "This item has no artwork.");
        return new ValueTask<JsonObject>(FetchAsync(Rendition(source, edge), ct));
    }

    static StringId ImageOf(EntityRef row) => row.Kind switch
    {
        EntityKind.Track => new Track(row.Slot) is { IsValid: true } track ? track.ImageId : default,
        EntityKind.Episode => new Episode(row.Slot) is { IsValid: true } episode ? episode.ImageId : default,
        EntityKind.Album => new Album(row.Slot) is { IsValid: true } album ? album.ImageId : default,
        EntityKind.Artist => new Artist(row.Slot) is { IsValid: true } artist ? artist.ImageId : default,
        EntityKind.Playlist => new Playlist(row.Slot) is { IsValid: true } playlist ? playlist.ImageId : default,
        EntityKind.Show => new Show(row.Slot) is { IsValid: true } show ? show.ImageId : default,
        _ => default,
    };

    /// <summary>A Spotify CDN url names its family and size in the id's first 16 hex characters
    /// (the ranks the detail page's cover rule compares). Albums come at 64/300/640 and artist portraits at 160/320/640; any
    /// other url passes through and is held to <see cref="MaxBytes"/>.</summary>
    static string Rendition(string url, int edge)
    {
        if (!url.StartsWith(Cdn, StringComparison.Ordinal) || url.Length != Cdn.Length + CoverToken.ImageIdLength) return url;
        ReadOnlySpan<char> id = url.AsSpan(Cdn.Length);
        string? size = id[..8] switch
        {
            "ab67616d" => edge <= 64 ? "00004851" : "00001e02",
            "ab676161" => edge <= 160 ? "0000f178" : "00005174",
            _ => null,
        };
        return size is null ? url : string.Concat(Cdn, id[..8], size, id[16..]);
    }

    static async Task<JsonObject> FetchAsync(string source, CancellationToken ct)
    {
        DefaultImageFetcher fetcher = s_fetcher.Value;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(15));
        FetchResult fetched;
        try { fetched = await fetcher.FetchAsync(source, timeout.Token).ConfigureAwait(false); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return Unavailable(); }
        catch (Exception ex) when (ex is HttpRequestException or IOException or UnauthorizedAccessException) { return Unavailable(); }

        if (!fetched.Ok || fetched.Buffer is not { } buffer) return Unavailable();
        try
        {
            ReadOnlySpan<byte> bytes = fetched.Span;
            string? mime = MimeOf(bytes);
            if (mime is null || bytes.Length > MaxBytes) return Unavailable();
            return new JsonObject { ["mimeType"] = mime, ["bytes"] = bytes.Length, ["data"] = Convert.ToBase64String(bytes) };
        }
        finally { fetcher.ReturnBuffer(buffer); }
    }

    static string? MimeOf(ReadOnlySpan<byte> data)
    {
        if (data.StartsWith((ReadOnlySpan<byte>)[0xFF, 0xD8, 0xFF])) return "image/jpeg";
        if (data.StartsWith((ReadOnlySpan<byte>)[0x89, (byte)'P', (byte)'N', (byte)'G'])) return "image/png";
        if (data.Length >= 12 && data.StartsWith("RIFF"u8) && data[8..12].SequenceEqual("WEBP"u8)) return "image/webp";
        if (data.StartsWith("GIF8"u8)) return "image/gif";
        return null;
    }

    static JsonObject Unavailable() =>
        HostApiError.Create("ARTWORK_UNAVAILABLE", "The artwork could not be loaded in a supported size or format.");

    static ValueTask<JsonObject> Fail(string code, string message) => ValueTask.FromResult(HostApiError.Create(code, message));
}
