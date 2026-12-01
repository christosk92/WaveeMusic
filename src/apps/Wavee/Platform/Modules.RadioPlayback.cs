using FluentGpu.Controls;
using FluentGpu.Localization;
using Wavee.Sdk;

namespace Wavee;

public static partial class Modules
{
    const string RadioPlaybackModuleId = "wavee.radio";
    const int RadioPresentationLimit = 256;
    static readonly Lock s_radioPresentationLock = new();
    static readonly Dictionary<string, RadioStationResult> s_radioPresentations = new(StringComparer.Ordinal);
    static readonly Queue<string> s_radioPresentationOrder = new();
    static CancellationTokenSource? s_pendingRadioTune;
    static string? s_pendingRadioUri;
    static long s_liveRadioGeneration;

    /// <summary>Registers a directory or locally saved station with the existing URL playback route.</summary>
    public static string RegisterRadioStation(RadioStationResult station)
    {
        if (!Actions.PlayLinkRules.IsWebUrl(station.StreamUrl)) return "";
        string playable = ModuleUri.Encode(RadioPlaybackModuleId, station.StreamUrl);
        EntityId current = Playback.CurrentId.Peek();
        if (current.Provider == EntityProvider.Module && RadioPresentation(current.Text)?.Id == station.Id)
            return current.Text;
        RememberRadioPresentation(playable, station);
        return playable;
    }

    static void RememberRadioPresentation(string playable, RadioStationResult station)
    {
        lock (s_radioPresentationLock)
        {
            if (s_radioPresentations.TryAdd(playable, station))
            {
                s_radioPresentationOrder.Enqueue(playable);
                if (s_radioPresentationOrder.Count > RadioPresentationLimit)
                    s_radioPresentations.Remove(s_radioPresentationOrder.Dequeue());
            }
            else s_radioPresentations[playable] = station;
        }
    }

    public static bool RadioIsCurrentStation(RadioStationResult station)
    {
        EntityId current = Playback.CurrentId.Value;
        return current.Provider == EntityProvider.Module
            && ModuleUri.TryDecode(current.Text, out string module, out string source)
            && string.Equals(module, RadioPlaybackModuleId, StringComparison.Ordinal)
            && (RadioPresentation(current.Text)?.Id == station.Id || string.Equals(source, station.StreamUrl, StringComparison.Ordinal));
    }

    static RadioStationResult? RadioPresentation(string playable)
    {
        lock (s_radioPresentationLock) return s_radioPresentations.GetValueOrDefault(playable);
    }

    static ResolvedPlayable RadioDisplay(string playable, ResolvedPlayable resolved)
    {
        if (!resolved.IsLive || RadioPresentation(playable) is not { } station) return resolved;
        string entity = "station:" + station.StreamUrl;
        return resolved with
        {
            Title = Trimmed(station.Name) ?? resolved.Title,
            ArtworkUrl = Actions.PlayLinkRules.IsWebUrl(station.ArtworkUrl) ? station.ArtworkUrl : resolved.ArtworkUrl,
            PageEntityId = entity,
            SubtitleEntityId = entity,
        };
    }

    static ModulePageDoc RadioPageDisplay(string entityId, ModulePageDoc page)
    {
        const string prefix = "station:";
        if (page.Hero is not { } hero || !entityId.StartsWith(prefix, StringComparison.Ordinal)) return page;
        string playable = ModuleUri.Encode(RadioPlaybackModuleId, entityId[prefix.Length..]);
        if (RadioPresentation(playable) is not { } station) return page;
        return page with
        {
            Hero = hero with
            {
                Title = Trimmed(station.Name) ?? hero.Title,
                ImageUrl = Actions.PlayLinkRules.IsWebUrl(station.ArtworkUrl) ? station.ArtworkUrl : hero.ImageUrl,
            },
        };
    }

    internal static bool IsRadioPlayable(string? uri) => ModuleUri.TryDecode(uri, out string moduleId, out _)
        && string.Equals(moduleId, RadioPlaybackModuleId, StringComparison.Ordinal);

    static async Task<ResolvedPlayable> ResolveRadioSourceAsync(string playable, RadioStationResult station,
        Func<string, CancellationToken, Task<ResolvedPlayable>> resolve, CancellationToken ct)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(ct);
        budget.CancelAfter(ModuleTimeouts.Resolve);
        var token = budget.Token;
        try { return await resolve(station.StreamUrl, token).ConfigureAwait(false); }
        catch (ModuleException ex) when (RadioSourceUnavailable(ex) && !token.IsCancellationRequested)
        {
            if (NewRadioSource(station.ResolvedUrl, station.StreamUrl))
            {
                try { return await resolve(station.ResolvedUrl!, token).ConfigureAwait(false); }
                catch (ModuleException alternate) when (RadioSourceUnavailable(alternate) && !token.IsCancellationRequested) { }
            }
            if (Guid.TryParseExact(station.Id, "D", out _) && RadioDirectoryAvailable)
            {
                RadioStationLookupResult lookup = await RadioStationAsync(new RadioStationRequest(station.Id) { ForceRefresh = true }, token)
                    .ConfigureAwait(false);
                if (lookup.Error is null && lookup.Station is { } updated && updated.Id == station.Id)
                {
                    string? source = NewRadioSource(updated.StreamUrl, station.StreamUrl, station.ResolvedUrl) ? updated.StreamUrl
                        : NewRadioSource(updated.ResolvedUrl, station.StreamUrl, station.ResolvedUrl) ? updated.ResolvedUrl : null;
                    if (source is not null)
                    {
                        ResolvedPlayable resolved = await resolve(source, token).ConfigureAwait(false);
                        RememberRadioPresentation(playable, updated);
                        RememberRadioPresentation(ModuleUri.Encode(RadioPlaybackModuleId, updated.StreamUrl), updated);
                        return resolved;
                    }
                }
            }
            throw;
        }
    }

    static bool NewRadioSource(string? candidate, string current, string? alternate = null)
        => Actions.PlayLinkRules.IsWebUrl(candidate) && !string.Equals(candidate, current, StringComparison.Ordinal)
            && !string.Equals(candidate, alternate, StringComparison.Ordinal);

    static bool RadioSourceUnavailable(ModuleException error)
        => error.Code is ModuleErrorCode.Offline or ModuleErrorCode.Unavailable;

    // Called on the UI thread, including the completion posted back by the resolve.
    static void BeginRadioTune(ModuleHost host, string playableUri)
    {
        if (string.Equals(s_pendingRadioUri, playableUri, StringComparison.Ordinal)) return;
        CancelRadioTune();
        var tune = new CancellationTokenSource();
        s_pendingRadioTune = tune;
        s_pendingRadioUri = playableUri;
        var previous = Playback.CurrentId.Peek();
        _ = ResolveRadioTuneAsync(host, playableUri, previous, tune);
    }

    static void CancelRadioTune()
    {
        var pending = s_pendingRadioTune;
        s_pendingRadioTune = null;
        s_pendingRadioUri = null;
        pending?.Cancel();
    }

    static async Task ResolveRadioTuneAsync(ModuleHost host, string uri, EntityId previous, CancellationTokenSource tune)
    {
        ResolvedPlayable? resolved = null;
        string? failure = null;
        try
        {
            var ct = tune.Token;
            resolved = await Task.Run(() => host.ResolveAsync(uri, force: false, ct), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (tune.IsCancellationRequested) { }
        catch (Exception ex)
        {
            failure = ex is ModuleException moduleError ? moduleError.Code.ToString() : ex.GetType().Name;
        }

        Playback.ToUi(() =>
        {
            bool apply = ReferenceEquals(s_pendingRadioTune, tune) && !tune.IsCancellationRequested
                && Playback.CurrentId.Peek().Equals(previous);
            if (ReferenceEquals(s_pendingRadioTune, tune))
            {
                s_pendingRadioTune = null;
                s_pendingRadioUri = null;
            }
            tune.Dispose();
            if (!apply) return;
            if (resolved is not null) { Play(uri, resolved); return; }
            Log.Info("radio", "radio.stream.resolve outcome=failed fault=" + (failure ?? "cancelled"));
            Notify.Say(Loc.Get(Strings.Play.Failed), InfoBarSeverity.Error,
                Loc.Get(Strings.Play.TryAgain), () => PlayUri(uri), Actions.PlayLinkRules.FailureToastKey);
        });
    }

    static LiveHttpStream OpenRegisteredRadio(ModuleHost host, string playableUri, ResolvedPlayable resolved, CancellationToken ct)
    {
        long generation = Interlocked.Increment(ref s_liveRadioGeneration);
        RadioStationResult? station = RadioPresentation(playableUri);
        var recovery = new LiveRadioRecovery(Guid.NewGuid().ToString("N"),
            Guid.TryParse(station?.Id, out Guid stationId) ? stationId.ToString("N") : null,
            station?.ResolvedUrl,
            async token =>
            {
                ResolvedPlayable fresh = await host.ResolveAsync(playableUri, force: true, token).ConfigureAwait(false);
                return AudioShapeOf(fresh) == AudioShape.Live ? fresh.Media.Url : null;
            });
        try
        {
            return LiveHttpStream.OpenRadio(resolved.Media.Url!, LiveHttpOptions.Default, recovery,
                title => OnLiveTitle(playableUri, title, generation), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Log.Event(WaveeLogLevel.Warning, "radio", "radio.stream.open", "", recovery.TuneId, fields:
                [WaveeLogField.Of("outcome", "exhausted"), WaveeLogField.Of("fault", ex.GetType().Name)]);
            throw;
        }
    }
}
