using System.Globalization;
using System.Text.Json.Nodes;
using FluentGpu.Foundation;

namespace Wavee;

internal static partial class HostState
{
    readonly record struct Occurrence(EntityId Item, uint Load, ulong Row, long OwnerGeneration);

    readonly record struct Control(Occurrence Occurrence, Playback.Phase Phase, bool Buffering, Playback.Fault Fault,
        Playback.RecoveryKind Recovery, float Rate, bool Shuffle, Spotify.Decode.RepeatMode Repeat,
        Playback.ToggleLock Locks, uint Seek, uint Landed, bool CanSeek, bool CanNext, bool CanPrevious,
        bool Live, bool SeekWindow, int Duration, SleepTimer.Mode Sleep, long SleepDeadline, long Fired);

    readonly record struct Output(Playback.Owner Owner, ulong Device, long Generation, float Volume, bool Muted,
        bool Fixed, bool Stale);

    readonly record struct QueueView(uint Version, int Divider, Playback.Owner Owner, long OwnerGeneration,
        EdgeState State, bool More, bool Stale);

    readonly record struct HostView(string Mode, bool Window, string Account, bool SignInRequired);
    readonly record struct LocalView(int Generation, int Restated, int Epoch, bool Scanning, int Tracks, int FilesRead);
    readonly record struct RemoteAnchor(Occurrence Occurrence, int Position, long Frame, bool Advancing, float Rate);

    static Control? s_control;
    static Output? s_output;
    static QueueView? s_queue;
    static HostView? s_host;
    static LocalView? s_local;
    static RemoteAnchor? s_remoteAnchor;
    static uint s_deckMetadata;
    static long s_playbackRevision;
    static long s_instance;
    static string? s_reason;
    static bool s_settledByApi;
    static readonly Dictionary<ulong, string> s_entryHandles = [];
    static readonly Dictionary<string, ulong> s_entryIds = new(StringComparer.Ordinal);
    static readonly Dictionary<ulong, string> s_deviceHandles = [];

    static void ClearProjections()
    {
        s_control = null;
        s_output = null;
        s_queue = null;
        s_host = null;
        s_local = null;
        s_remoteAnchor = null;
        s_deckMetadata = 0;
        s_playbackRevision = 0;
        s_instance = 0;
        s_reason = null;
        s_entryHandles.Clear();
        s_entryIds.Clear();
        s_deviceHandles.Clear();
    }

    internal static string PlaybackRevision => Revision("p", s_playbackRevision);
    internal static string OutputRevision => Revision("o", s_feeds[(int)Topic.Output].Head);
    internal static string QueueRevision => Revision("q", s_feeds[(int)Topic.Queue].Head);
    internal static void VolumeSetByApi() => s_settledByApi = true;

    static void CommitProjections(in Playback.State state)
    {
        bool hasScope = Entities.Current is not null;
        int divider = hasScope ? Queue.Divider(Queue.Rows, state.Owner == Playback.Owner.Foreign ? -1 : state.Cursor.Index) : -1;
        ulong row = hasScope && (uint)divider < (uint)Queue.Rows.Length ? Queue.Rows[divider].ItemId : 0;
        // For a foreign owner the queue may report its stable row UID, but the local decoder load is unrelated.
        var occurrence = new Occurrence(state.Phase == Playback.Phase.Idle ? default : state.CurrentId,
            state.Owner == Playback.Owner.Foreign ? 0u : state.LoadEpoch, row, Playback.LocalOwnershipGeneration);
        var controls = new Control(occurrence, state.Phase, state.Buffering, state.Error, state.Recovery,
            state.PlayRate, state.Shuffle, state.Repeat, state.LiveLocks, state.SeekGen, state.LastSeekLandedGen,
            state.CanSeek, state.CanSkipNext, state.CanSkipPrev, state.Live.IsLive, state.Live.HasWindow,
            state.DurationMs, SleepTimer.Armed.Peek(), SleepTimer.Deadline, SleepTimer.Fired);
        uint metadata = MetadataVersion(hasScope ? state.Current : default);
        bool remotePositionChanged = ObserveRemotePosition(in state, occurrence);
        if (s_control != controls || s_deckMetadata != metadata || remotePositionChanged)
        {
            Control? previous = s_control;
            s_control = controls;
            string change = "updated";
            string? reason = null;
            if (previous is not { } prior || prior.Occurrence != occurrence)
            {
                s_instance++;
                bool hasItem = !occurrence.Item.IsEmpty;
                change = hasItem ? "item_changed" : "item_cleared";
                reason = hasItem ? Reason(in state) : null;
                s_reason = reason;
            }
            else if (prior.Landed != controls.Landed) change = "seek_landed";
            else if (prior.Seek != controls.Seek) change = "seek_accepted";
            else if (prior.Fired != controls.Fired) change = "sleep_timer_fired";
            else if (prior.Sleep != controls.Sleep || prior.SleepDeadline != controls.SleepDeadline)
                change = controls.Sleep == SleepTimer.Mode.Off ? "sleep_timer_cleared" : "sleep_timer_armed";
            else if (prior.Phase != controls.Phase || prior.Buffering != controls.Buffering)
                change = controls.Buffering ? "buffering" : controls.Phase.ToString().ToLowerInvariant();
            else if (remotePositionChanged) change = "position_changed";
            if (previous != controls) s_playbackRevision++;
            s_deckMetadata = metadata;
            CommitChange(Topic.Playback, change, reason, Instance(occurrence));
        }

        bool stale = state.Owner == Playback.Owner.Foreign && Spotify.Status.Peek() != Spotify.SessionPhase.Online;
        bool muted = state.Owner == Playback.Owner.Foreign ? state.SliderVolume <= Playback.MuteFloor
            : state.SinkMuted || state.Volume <= Playback.MuteFloor;
        float settledVolume = state.SliderVolume;
        if (!s_settledByApi && s_output is { } last && last.Generation == Playback.LocalOwnershipGeneration
            && state.VolumeDirtySinceMs != 0 && muted == last.Muted)
            settledVolume = last.Volume;
        s_settledByApi = false;
        var output = new Output(state.Owner, state.Owner == Playback.Owner.Nobody ? 0 : state.ActiveDevice,
            Playback.LocalOwnershipGeneration, settledVolume, muted, state.VolumeFixed, stale);
        if (s_output != output)
        {
            string change = s_output?.Generation != output.Generation ? "owner_changed"
                : s_output?.Stale != stale ? "freshness_changed" : "output_changed";
            s_output = output;
            CommitChange(Topic.Output, change);
        }

        var queue = new QueueView(hasScope ? Queue.Version : 0, divider, state.Owner,
            Playback.LocalOwnershipGeneration, hasScope ? Queue.State : EdgeState.Unknown,
            state.MorePages || state.AutoplayPages, stale);
        if (s_queue != queue)
        {
            string change = s_queue?.OwnerGeneration != queue.OwnerGeneration ? "owner_changed"
                : s_queue?.Divider != divider ? "cursor_advanced" : "queue_changed";
            s_queue = queue;
            CommitChange(Topic.Queue, change);
        }

        Spotify.Session session = Spotify.Current;
        bool signedIn = session.Phase == Spotify.SessionPhase.Online
            || session.Phase is Spotify.SessionPhase.Reconnecting or Spotify.SessionPhase.Minting && session.Tier == Spotify.Tier.Premium;
        bool signInRequired = session.Phase == Spotify.SessionPhase.Offline || session.Fault is Spotify.SessionFault.NoCredential
            or Spotify.SessionFault.CredentialRejected or Spotify.SessionFault.NotPremium;
        bool signingIn = Spotify.SignIn.State.Peek() is
            { Browser: Spotify.SignInStage.Starting or Spotify.SignInStage.Waiting or Spotify.SignInStage.Exchanging }
            or { Code: Spotify.SignInStage.Starting or Spotify.SignInStage.Waiting or Spotify.SignInStage.Exchanging };
        string account = signInRequired ? signingIn ? "signing_in" : "sign_in_required"
            : signedIn ? session.Phase == Spotify.SessionPhase.Online ? "signed_in" : "reconnecting"
            : session.Phase == Spotify.SessionPhase.Failed ? "offline" : "connecting";
        var host = new HostView(HostRuntime.Mode, HostRuntime.WindowShown, account, signInRequired && !signingIn);
        if (s_host != host)
        {
            string change = s_host?.Account != account ? "account_state_changed" : "mode_changed";
            s_host = host;
            CommitChange(Topic.Host, change);
        }

        var local = new LocalView(LocalLibrary.Index.Version, LocalLibrary.Restated.Peek(), LocalLibrary.Epoch.Peek(),
            LocalLibrary.Scanning, LocalLibrary.Index.Count, LocalLibrary.FilesRead);
        if (s_local != local)
        {
            string change = s_local?.Generation != local.Generation || s_local?.Restated != local.Restated
                ? "index_changed" : "scan_state_changed";
            s_local = local;
            CommitChange(Topic.Local, change);
        }
    }

    static bool ObserveRemotePosition(in Playback.State state, Occurrence occurrence)
    {
        if (state.Owner != Playback.Owner.Foreign || occurrence.Item.IsEmpty)
        {
            s_remoteAnchor = null;
            return false;
        }
        bool advancing = state.IsPlaying && !state.Buffering;
        var next = new RemoteAnchor(occurrence, state.PosMs, state.PosQpc, advancing, state.PlayRate);
        var previous = s_remoteAnchor;
        s_remoteAnchor = next;
        if (previous is not { } prior || prior.Occurrence != occurrence || prior.Advancing != advancing
            || next.Frame <= prior.Frame) return false;
        double projected = prior.Position + (advancing ? (next.Frame - prior.Frame) * (double)prior.Rate : 0d);
        if (state.DurationMs > 0) projected = Math.Min(projected, state.DurationMs);
        // A Connect cluster can establish a new anchor. It cannot tell us why the other deck moved.
        return Math.Abs(next.Position - projected) > Playback.RemoteSeekToleranceMs;
    }

    static uint MetadataVersion(EntityRef row)
    {
        if (row.IsNone) return 0;
        Table? table = Entities.TableFor(row.Kind);
        return table is not null && (uint)row.Slot < (uint)table.Count ? table.Version[row.Slot] : 0;
    }

    static string Reason(in Playback.State state) => state.Owner == Playback.Owner.Foreign ? "unknown" : state.StartReason switch
    {
        Playback.PlayReason.TrackDone => "finished",
        Playback.PlayReason.ForwardButton or Playback.PlayReason.BackButton => "skipped",
        Playback.PlayReason.ClickRow or Playback.PlayReason.PlayButton => "started",
        Playback.PlayReason.TrackError => "error",
        _ => "unknown"
    };

    static string? Instance(Occurrence occurrence) => occurrence.Item.IsEmpty ? null : Revision("instance", s_instance);

    static JsonObject Read(JsonObject args, bool display)
    {
        int index = Array.IndexOf(s_uris, Arg<string>(args, "uri"));
        if (index < 0) return HostApiError.Create("RESOURCE_NOT_FOUND", "This state resource is unavailable.");
        var topic = (Topic)index;
        if (topic != Topic.Queue && (args.ContainsKey("pageCursor") || args.ContainsKey("limit")))
            return HostApiError.Create("INVALID_ARGUMENTS", "Pagination is only available for the queue.");
        if (topic == Topic.Queue && Arg(args, "limit", PageSize) is < 1 or > MaxPage)
            return HostApiError.Create("INVALID_ARGUMENTS", "Use a queue page limit from 1 through 100.");
        var state = Playback.Snap();
        JsonObject? data = topic switch
        {
            Topic.Playback => PlaybackData(in state, display),
            Topic.Output => OutputData(),
            Topic.Queue => QueueData(args, display),
            Topic.Host => HostData(),
            Topic.Local => LocalData(),
            _ => null
        };
        if (data is null) return HostApiError.Create("STALE_REVISION", "The queue page changed. Read a fresh page.");
        long head = s_feeds[index].Head;
        bool stale = (topic is Topic.Playback or Topic.Output or Topic.Queue) && (s_output?.Stale ?? false);
        return new JsonObject
        {
            ["uri"] = s_uris[index], ["viewVersion"] = 1, ["epoch"] = Epoch,
            ["revision"] = topic switch
            {
                Topic.Output => OutputRevision, Topic.Queue => QueueRevision, _ => Cursor(topic, head)
            },
            ["cursor"] = Cursor(topic, head), ["freshness"] = stale ? "stale" : "current",
            ["projection"] = display ? "display" : "opaque", ["data"] = data
        };
    }

    static JsonObject PlaybackData(in Playback.State state, bool display)
    {
        Control control = s_control.GetValueOrDefault();
        long? position = null;
        if (!control.Occurrence.Item.IsEmpty && !state.ClipCurrent && !state.RemoteNarrating)
        {
            position = state.Live.IsLive ? state.Live.PositionMs : state.Position(Playback.FrameNowMs());
            if (state.Owner == Playback.Owner.Us && !state.Buffering && (state.SeekGen == state.LastSeekLandedGen || state.SeekGen == 0)
                && Playback.Timeline.TryRead(out var timeline) && timeline.Track.Equals(state.CurrentId)
                && (state.Phase == Playback.Phase.Playing) == timeline.Playing)
                position = timeline.PositionMicrosAt(Playback.Timeline.NowQpc100ns()) / 1000;
        }

        double rate = state.IsPlaying && !state.Buffering ? state.PlayRate : 0;
        bool local = state.Owner != Playback.Owner.Foreign;
        return new JsonObject
        {
            ["controlRevision"] = PlaybackRevision, ["playbackInstance"] = Instance(control.Occurrence),
            ["item"] = Item(control.Occurrence.Item, state.Current, display),
            ["context"] = state.Context.IsEmpty ? null : HostHandles.Entity(state.Context),
            ["reason"] = s_reason, ["phase"] = state.Buffering ? "buffering" : state.Phase.ToString().ToLowerInvariant(),
            ["positionMs"] = position, ["sampledAtUtc"] = DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture),
            ["rate"] = rate, ["durationMs"] = state.DurationMs > 0 && !state.Live.IsLive ? state.DurationMs : (int?)null,
            ["liveWindow"] = state.Live.IsLive ? new JsonObject
            {
                ["liveEdgeMs"] = state.Live.LiveEdgeMs,
                ["seekableStartMs"] = state.Live.HasWindow ? state.Live.SeekableStartMs : (long?)null,
                ["seekableEndMs"] = state.Live.HasWindow ? state.Live.SeekableEndMs : (long?)null
            } : null,
            ["seekGeneration"] = state.SeekGen, ["lastSeekLandedGeneration"] = state.LastSeekLandedGen,
            ["repeat"] = state.Repeat.ToString().ToLowerInvariant(), ["shuffle"] = state.Shuffle,
            ["sleepTimer"] = SleepData(),
            ["controls"] = new JsonObject
            {
                ["play"] = local, ["pause"] = local && state.HasCurrent, ["resume"] = local && state.HasCurrent,
                ["skip"] = local && state.CanSkipNext, ["previous"] = local && state.CanSkipPrev,
                ["seek"] = local && state.CanSeek, ["setShuffle"] = local && !state.ShuffleLocked,
                ["setRepeatContext"] = local && !state.RepeatLocked(Spotify.Decode.RepeatMode.Context),
                ["setRepeatTrack"] = local && !state.RepeatLocked(Spotify.Decode.RepeatMode.Track),
                ["setVolume"] = local && !state.VolumeFixed, ["setSleepTimer"] = local
            }
        };
    }

    internal static JsonObject SleepData() => new()
    {
        ["mode"] = SleepTimer.Armed.Peek() switch
        {
            SleepTimer.Mode.EndOfItem => "end_of_item",
            SleepTimer.Mode.Minutes => "minutes",
            _ => "off"
        },
        ["remainingMs"] = SleepTimer.Deadline > 0 ? Math.Max(0L, SleepTimer.Deadline - Environment.TickCount64) : (long?)null
    };

    static JsonObject OutputData()
    {
        var output = s_output.GetValueOrDefault();
        string? handle = null;
        if (output.Device != 0 && !s_deviceHandles.TryGetValue(output.Device, out handle))
        {
            if (s_deviceHandles.Count >= 128) s_deviceHandles.Clear();
            s_deviceHandles[output.Device] = handle = "device_" + Guid.NewGuid().ToString("N");
        }
        return new JsonObject
        {
            ["owner"] = output.Owner switch
            {
                Playback.Owner.Us => "local", Playback.Owner.Foreign => "remote", _ => "idle"
            },
            ["activeDevice"] = handle, ["volume"] = Math.Round(output.Volume * 100d, 2),
            ["muted"] = output.Muted, ["fixedVolume"] = output.Fixed
        };
    }

    static JsonObject HostData()
    {
        var host = s_host.GetValueOrDefault();
        return new JsonObject
        {
            ["mode"] = host.Mode, ["windowShown"] = host.Window, ["accountState"] = host.Account,
            ["signInRequired"] = host.SignInRequired
        };
    }

    static JsonObject LocalData()
    {
        var local = s_local.GetValueOrDefault();
        return new JsonObject
        {
            ["generation"] = local.Generation, ["scanning"] = local.Scanning,
            ["tracks"] = local.Tracks, ["filesRead"] = local.FilesRead
        };
    }

    static JsonObject? QueueData(JsonObject args, bool display)
    {
        int limit = Arg(args, "limit", PageSize);
        var queue = s_queue.GetValueOrDefault();
        string? token = Arg<string>(args, "pageCursor");
        int offset = 0;
        string prefix = QueueRevision + ".";
        if (token is not null && (!token.StartsWith(prefix, StringComparison.Ordinal)
            || !int.TryParse(token.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out offset)))
            return null;

        ReadOnlySpan<QueueEdge> rows = Entities.Current is null ? [] : Queue.Rows;
        int[] positions = new int[rows.Length];
        int count = Queue.Split(rows, queue.Divider, positions, out int user, out int context, out int autoplay);
        if (offset > count) return null;
        int end = Math.Min(count, offset + limit);
        var entries = new JsonArray();
        for (int index = offset; index < end; index++)
        {
            int at = positions[index];
            EntityRef row = Queue.RefAt(at);
            QueueEdge edge = rows[at];
            entries.Add((JsonNode)new JsonObject
            {
                ["entry"] = EntryHandle(edge.ItemId), ["item"] = Item(row.Id, row, display),
                ["section"] = Queue.SectionOf(edge) switch
                {
                    QueueSection.Queue => "user", QueueSection.Autoplay => "autoplay", _ => "context"
                },
                ["editable"] = queue.Owner != Playback.Owner.Foreign && edge.ItemId != 0
            });
        }
        return new JsonObject
        {
            ["queueRevision"] = QueueRevision, ["entries"] = entries,
            ["counts"] = new JsonObject { ["user"] = user, ["context"] = context, ["autoplay"] = autoplay },
            ["completeness"] = queue.State == EdgeState.Complete && !queue.More ? "complete"
                : queue.State == EdgeState.Unknown ? "pending" : "partial",
            ["nextCursor"] = end < count ? prefix + end.ToString(CultureInfo.InvariantCulture) : null
        };
    }

    static string? EntryHandle(ulong id)
    {
        if (id == 0) return null;
        if (s_entryHandles.TryGetValue(id, out var handle)) return handle;
        if (s_entryHandles.Count >= 8192)
        {
            foreach (ulong old in s_entryHandles.Keys.ToArray())
                if (Queue.IndexOfItem(old) < 0 && s_entryHandles.Remove(old, out string? removed))
                    s_entryIds.Remove(removed);
            if (s_entryHandles.Count >= 8192 && s_entryHandles.Remove(s_entryHandles.Keys.First(), out string? oldest))
                s_entryIds.Remove(oldest);
        }
        handle = "entry_" + Guid.NewGuid().ToString("N");
        s_entryHandles.Add(id, handle);
        s_entryIds.Add(handle, id);
        return handle;
    }

    internal static bool TryEntry(string? handle, out ulong id)
    {
        id = 0;
        return handle is not null && s_entryIds.TryGetValue(handle, out id);
    }

    static JsonObject? Item(EntityId id, EntityRef row, bool display)
    {
        if (id.IsEmpty || id.Provider == EntityProvider.Tts) return null;
        var item = new JsonObject { ["handle"] = HostHandles.Entity(id), ["kind"] = id.Kind.ToString().ToLowerInvariant() };
        if (row.Kind == EntityKind.Track && new Track(row.Slot) is { IsValid: true } track)
        {
            item["durationMs"] = track.DurationMs > 0 ? track.DurationMs : (int?)null;
            if (display)
            {
                item["title"] = Clip(track.Title);
                item["artists"] = Clip(track.CreditLine);
                item["album"] = track.Album.IsValid ? Clip(track.Album.Title) : null;
                item["releaseYear"] = track.Year > 0 ? track.Year : (int?)null;
                item["artwork"] = SafeArtwork(track.ImageId);
            }
        }
        else if (row.Kind == EntityKind.Episode && new Episode(row.Slot) is { IsValid: true } episode)
        {
            item["durationMs"] = episode.DurationMs > 0 ? episode.DurationMs : (int?)null;
            if (display)
            {
                item["title"] = Clip(episode.Title);
                item["album"] = episode.Show.IsValid ? Clip(episode.Show.Title) : null;
                item["artwork"] = SafeArtwork(episode.ImageId);
            }
        }
        return item;
    }

    static string Clip(string text) => text.Length <= 128 ? text : text[..128];

    static string? SafeArtwork(StringId image)
    {
        string? url = Controls.ArtUrl(image);
        return url is { Length: <= 512 } && Uri.TryCreate(url, UriKind.Absolute, out var uri)
            && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo.Length == 0 && uri.Query.Length == 0 ? url : null;
    }
}
