using FluentGpu.Signals;
using Wavee.Sdk;
using Wavee.Sdk.Protocol;

namespace Wavee;

public static partial class Modules
{
    public sealed record RadioSongFace(string Title, string? Artist, string StationName, string? ArtworkUrl, Track MatchedTrack);

    readonly record struct LiveCueKey(string StreamUri, long Generation, uint Scope, uint Sequence);
    sealed record LiveCue(LiveCueKey Key, RadioSongFace Face);

    static readonly Signal<LiveCue?> s_radioSong = new(null);
    static CancellationTokenSource? s_pendingRadioCue;
    static uint s_radioCueSequence;

    /// <summary>The current song displayed for this stream. Transport uses the module URI throughout.</summary>
    public static RadioSongFace? RadioSongFor(string? playableUri)
    {
        if (playableUri is null) return null;
        var cue = s_radioSong.Value;
        if (cue is null || cue.Key.Scope != Entities.ScopeEpoch.Value || cue.Key.StreamUri != playableUri
            || Playback.CurrentId.Value.Text != playableUri) return null;
        RadioSongFace face = cue.Face;
        if (!face.MatchedTrack.IsValid) return face;
        _ = Entities.Current.Tracks.Changed.Value;
        _ = Entities.Current.Albums.Changed.Value;
        return RadioFaceWithMatch(face, face.MatchedTrack);
    }

    static void OnRadioTimelineChanged()
    {
        if (s_radioSong.Peek() is not null) Playback.ToUi(ClearInactiveRadioSong);
    }

    static void ClearInactiveRadioSong()
    {
        if (s_radioSong.Peek() is { } cue && (cue.Key.StreamUri != Playback.CurrentId.Peek().Text
            || cue.Key.Scope != Entities.ScopeEpoch.Peek())) CancelRadioCue();
    }

    static void CancelRadioCue()
    {
        var pending = s_pendingRadioCue;
        s_pendingRadioCue = null;
        pending?.Cancel();
        if (s_radioSong.Peek() is not null) s_radioSong.Value = null;
    }

    static void ReceiveRadioCue(string playableUri, long generation, ResolvedPlayable resolved, string raw)
    {
        CancelRadioCue();
        resolved = RadioDisplay(playableUri, resolved);
        if (raw.Length == 0) { CommitRow(playableUri, resolved, artistLine: resolved.Title); return; }
        (string title, string? artist) = Playback.Audio.SplitIcyTitle(raw);
        if (Trimmed(title) is null || !ModuleUri.TryDecode(playableUri, out _, out string source)) return;
        var key = new LiveCueKey(playableUri, generation, Entities.ScopeEpoch.Peek(), ++s_radioCueSequence);
        var face = new RadioSongFace(title, artist, resolved.Title, resolved.ArtworkUrl, default);
        PublishRadioSong(key, face, resolved);
        var pending = new CancellationTokenSource(artist is null ? TimeSpan.FromSeconds(45) : TimeSpan.FromSeconds(15));
        s_pendingRadioCue = pending;
        _ = ResolveRadioSongAsync(key, face, resolved, resolved.Media.Url ?? source, pending);
    }

    static void PublishRadioSong(LiveCueKey key, RadioSongFace face, ResolvedPlayable resolved)
    {
        s_radioSong.Value = new LiveCue(key, face);
        CommitRow(key.StreamUri, resolved, face.Title, face.Artist ?? face.StationName, face.ArtworkUrl);
    }

    static bool IsActiveRadioCue(LiveCueKey key) => s_radioSong.Peek()?.Key == key
        && Playback.CurrentId.Peek().Text == key.StreamUri && Entities.ScopeEpoch.Peek() == key.Scope
        && Interlocked.Read(ref s_liveRadioGeneration) == key.Generation;

    static async Task ResolveRadioSongAsync(LiveCueKey key, RadioSongFace raw, ResolvedPlayable resolved,
        string source, CancellationTokenSource pending)
    {
        CancellationToken ct = pending.Token;
        try
        {
            var request = new RadioCueRequest(source, raw.Title, raw.Artist);
            RadioCueResult? cue = await PublisherRadioCueAsync(request, ct).ConfigureAwait(false);
            if (cue is null && raw.Artist is null)
            {
                // The live audio can reach the listener before the broadcaster's cached playlist advances.
                await Task.Delay(TimeSpan.FromSeconds(22), ct).ConfigureAwait(false);
                cue = await PublisherRadioCueAsync(request, ct).ConfigureAwait(false);
            }
            RadioSongFace face = raw;
            if (cue is not null)
            {
                face = raw with
                {
                    Title = Trimmed(cue.Title) ?? raw.Title,
                    Artist = Trimmed(cue.Artist) ?? raw.Artist,
                    ArtworkUrl = SafeRadioSongArtwork(cue.ArtworkUrl) ?? raw.ArtworkUrl,
                };
                Playback.ToUi(() =>
                {
                    if (IsActiveRadioCue(key) && !ct.IsCancellationRequested) PublishRadioSong(key, face, resolved);
                });
            }
            Track match = await MatchRadioTrackAsync(face.Title, face.Artist, cue?.SpotifyTrackUri, cue?.Isrc, ct).ConfigureAwait(false);
            Playback.ToUi(() =>
            {
                if (!IsActiveRadioCue(key) || ct.IsCancellationRequested || !match.IsValid) return;
                PublishRadioSong(key, RadioFaceWithMatch(face, match), resolved);
                Log.Event(WaveeLogLevel.Debug, "radio", "radio.metadata.match", "", fields:
                    [WaveeLogField.Of("cue", (long)key.Sequence), WaveeLogField.Of("source", cue?.SpotifyTrackUri is null ? "catalog" : "publisher")]);
            });
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        catch (Exception ex)
        {
            Log.Event(WaveeLogLevel.Debug, "radio", "radio.metadata.lookup.failed", "", fields:
                [WaveeLogField.Of("cue", (long)key.Sequence), WaveeLogField.Of("fault", ex.GetType().Name)]);
        }
        finally
        {
            Playback.ToUi(() =>
            {
                if (ReferenceEquals(s_pendingRadioCue, pending)) s_pendingRadioCue = null;
                pending.Dispose();
            });
        }
    }

    static string? SafeRadioSongArtwork(string? url) => Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && uri.Scheme == "https" && uri.UserInfo.Length == 0 ? uri.AbsoluteUri : null;

    static RadioSongFace RadioFaceWithMatch(RadioSongFace face, Track track)
    {
        Album album = track.Album;
        string? art = (album.IsValid ? Controls.ArtUrl(album.ImageId) : null) ?? Controls.ArtUrl(track.ImageId) ?? face.ArtworkUrl;
        string? artist = face.Artist ?? Trimmed(Entities.Strings.Resolve(track.ArtistLineId));
        return face.MatchedTrack.Slot == track.Slot && face.ArtworkUrl == art && face.Artist == artist
            ? face : face with { Artist = artist, ArtworkUrl = art, MatchedTrack = track };
    }

    static async Task<RadioCueResult?> PublisherRadioCueAsync(RadioCueRequest request, CancellationToken ct)
    {
        ModuleHost? host = s_host;
        InstalledModule? module = host?.Installed.FirstOrDefault(m => m.Id == RadioPlaybackModuleId
            && ModuleCapabilities.Declares(m.Manifest, RadioCues.Capability));
        if (host is null || module is null) return null;
        try
        {
            return await host.Process(module).RequestAsync(ModuleMethods.RadioCue, request, SdkJsonContext.Default.RadioCueRequest,
                SdkJsonContext.Default.RadioCueResult, TimeSpan.FromSeconds(5), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            Log.Event(WaveeLogLevel.Debug, "radio", "radio.metadata.publisher.failed", "", fields:
                [WaveeLogField.Of("fault", ex.GetType().Name)]);
            return null;
        }
    }
}
