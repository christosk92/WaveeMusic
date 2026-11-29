using System.Text.Json.Nodes;
using RepeatMode = Wavee.Spotify.Decode.RepeatMode;

namespace Wavee;

internal static class HostPlayback
{
    const int MaxInteractiveItems = 100;
    const int MaxQueuedItems = 500;

    internal static async ValueTask<JsonObject> RunAsync(string method, JsonObject args, bool display, CancellationToken ct,
        Func<bool>? canCommit = null)
    {
        if (HostState.Arg<string>(args, "target") != "this_device")
            return Error("INVALID_ARGUMENTS", "Set target to this_device.");

        EntityId target = default;
        if (method == "playback.play")
        {
            string? handle = HostState.Arg<string>(args, "handle");
            string? link = HostState.Arg<string>(args, "link");
            if (string.IsNullOrWhiteSpace(handle) == string.IsNullOrWhiteSpace(link))
                return Error("INVALID_ARGUMENTS", "Supply one handle or one Spotify link.");
            if (!string.IsNullOrWhiteSpace(handle))
            {
                var checkedGuard = Playback.RunLocalCommand(() => CheckTarget(method, args, canCommit));
                if (checkedGuard is not null) return checkedGuard;
                target = await HostSearch.ResolvePlayHandleAsync(handle, ct).ConfigureAwait(false);
                return await HostRuntime.OnWriterAsync<JsonObject>(() => CommitAsync(method, args, target, canCommit, ct), ct).ConfigureAwait(false);
            }
            target = ReadLink(link!);
        }
        return await CommitAsync(method, args, target, canCommit, ct).ConfigureAwait(false);
    }

    static async ValueTask<JsonObject> CommitAsync(string method, JsonObject args, EntityId target, Func<bool>? canCommit, CancellationToken ct)
    {
        bool queue = method.StartsWith("queue.", StringComparison.Ordinal);
        JsonObject? error = null;
        Task<Playback.LocalPlayResult>? pending = null;
        var result = Playback.RunLocalCommand(() =>
        {
            ct.ThrowIfCancellationRequested();
            error = CheckTarget(method, args, canCommit);
            if (error is not null) return error;
            Playback.State current = Playback.Snap();
            var change = queue ? QueueCommand(method, args, in current, out error)
                : Transport(method, args, target, canCommit, in current, out error, out pending);
            if (error is not null) return error;
            error = Playback.LocalCommandRefusal switch
            {
                Playback.Refusal.ContextLocked or Playback.Refusal.Narration => Error("LOCKED", "The current context locks this control."),
                Playback.Refusal.VolumeFixed => Error("LOCKED", "This output has fixed volume."),
                Playback.Refusal.NoNext or Playback.Refusal.NoPrev => Error("NOT_AVAILABLE", "The queue has no entry in that direction."),
                Playback.Refusal.None => null,
                _ => Error("NOT_AVAILABLE", "Playback refused this operation.")
            };
            return error ?? change;
        });
        if (error is not null) return result;
        if (pending is not null)
        {
            Playback.LocalPlayResult resolution;
            try { resolution = await pending.WaitAsync(TimeSpan.FromSeconds(20), ct).ConfigureAwait(false); }
            catch (TimeoutException)
            {
                return await HostRuntime.OnWriterAsync(() =>
                {
                    if (pending.IsCompletedSuccessfully) return ContextResult(pending.Result);
                    Playback.CancelLocalContext(pending);
                    return Error("SOURCE_INCOMPLETE", "The playback context did not resolve in time.");
                }, ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                await HostRuntime.OnWriterAsync(() => { Playback.CancelLocalContext(pending); return true; }, CancellationToken.None)
                    .ConfigureAwait(false);
                throw;
            }
            return await HostRuntime.OnWriterAsync(() => ContextResult(resolution), ct).ConfigureAwait(false);
        }
        result["revision"] = RevisionOf(method);
        return result;
    }

    static JsonObject ContextResult(Playback.LocalPlayResult result) => result switch
    {
        Playback.LocalPlayResult.Applied => new JsonObject { ["status"] = "accepted", ["revision"] = HostState.PlaybackRevision },
        Playback.LocalPlayResult.ForeignOwner => Error("FOREIGN_OWNER", "Playback transferred while the context was resolving."),
        Playback.LocalPlayResult.Stale => Error("STALE_REVISION", "Playback changed while the context was resolving."),
        Playback.LocalPlayResult.PermissionDenied => Error("PERMISSION_DENIED", "This client no longer has permission."),
        _ => Error("TARGET_UNAVAILABLE", "The context could not supply a playable item.")
    };

    static JsonObject? CheckTarget(string method, JsonObject args, Func<bool>? canCommit)
    {
        if (canCommit is not null && !canCommit()) return Error("PERMISSION_DENIED", "This client no longer has permission.");
        var revisionError = HostState.CheckRevision(HostState.Arg<string>(args, "expectedRevision"), RevisionOf(method), RevisionKind(method));
        if (revisionError is not null && HostState.Arg<string>(revisionError, "code") == "OUTCOME_UNKNOWN")
            return revisionError;
        var state = Playback.Snap();
        if (Playback.LocalCommandBlocked)
            return Error("SOURCE_INCOMPLETE", "A Connect operation is still resolving. Read state and retry.");
        if (state.Owner == Playback.Owner.Foreign)
            return Error("FOREIGN_OWNER", "Playback belongs to another device.");
        if (Entities.Current is null)
            return Error("SOURCE_INCOMPLETE", "The playback catalog is still opening.");
        return revisionError;
    }

    static string RevisionOf(string method) => RevisionKind(method) switch
    {
        "q" => HostState.QueueRevision, "o" => HostState.OutputRevision, _ => HostState.PlaybackRevision
    };

    static string RevisionKind(string method) => method == "playback.set_volume" ? "o"
        : method.StartsWith("queue.", StringComparison.Ordinal) ? "q" : "p";

    static JsonObject Transport(string method, JsonObject args, EntityId target, Func<bool>? canCommit,
        in Playback.State current, out JsonObject? error, out Task<Playback.LocalPlayResult>? pending)
    {
        error = null;
        pending = null;
        switch (method)
        {
            case "playback.play":
            {
                if (!target.IsPlayable && !target.IsContainer)
                    return Fail("TARGET_UNAVAILABLE", "Supply a current playable handle or a Spotify track, episode or context link.", out error);
                if (target.IsPlayable && !TryPlayable(target, out _))
                    return Fail("TARGET_UNAVAILABLE", "This item is unavailable on this device.", out error);
                if (target.Provider == EntityProvider.Local && target.Kind == EntityKind.Playlist
                    && (Entities.Ref(target) is { IsNone: true } || new Playlist(Entities.Ref(target).Slot).TrackSlots.IsEmpty))
                    return Fail("TARGET_UNAVAILABLE", "This local collection has no available items.", out error);
                pending = Playback.PlayContextForLocalCommand(target, canCommit);
                return Accepted();
            }
            case "playback.pause":
                if (!current.HasCurrent) return NoItem(out error);
                Playback.Pause("host-api");
                break;
            case "playback.resume":
                if (!current.HasCurrent) return NoItem(out error);
                Playback.Resume("host-api");
                break;
            case "playback.skip":
                if (!current.CanSkipNext) return Fail("NOT_AVAILABLE", "Next is unavailable for this item.", out error);
                Playback.Next("host-api");
                break;
            case "playback.previous":
                if (!current.CanSkipPrev) return Fail("NOT_AVAILABLE", "Previous is unavailable for this item.", out error);
                Playback.Previous("host-api");
                break;
            case "playback.seek":
            {
                if (!current.CanSeek) return Fail("NOT_AVAILABLE", "This item has no seekable position.", out error);
                int position = HostState.Arg(args, "positionMs", -1);
                long first = current.Live.IsLive ? current.Live.SeekableStartMs : 0;
                long last = current.Live.IsLive ? current.Live.SeekableEndMs : current.DurationMs;
                if (position < first || position > last)
                    return Fail("INVALID_ARGUMENTS", "positionMs is outside the seekable range.", out error);
                Playback.SeekTo(position);
                var after = Playback.Snap();
                bool landed = after.SeekGen == current.SeekGen || after.SeekGen == after.LastSeekLandedGen;
                return new JsonObject
                {
                    ["status"] = landed ? "landed" : "accepted", ["seekGeneration"] = after.SeekGen,
                    ["landed"] = landed
                };
            }
            case "playback.set_shuffle":
                if (current.ShuffleLocked) return Fail("LOCKED", "The current context locks shuffle.", out error);
                Playback.SetShuffle(HostState.Arg(args, "value", false));
                break;
            case "playback.set_repeat":
            {
                RepeatMode? requested = HostState.Arg<string>(args, "value") switch
                {
                    "off" => RepeatMode.Off, "context" => RepeatMode.Context, "track" => RepeatMode.Track, _ => null
                };
                if (requested is not { } repeat) return Fail("INVALID_ARGUMENTS", "Use off, context or track for repeat.", out error);
                if (current.RepeatLocked(repeat)) return Fail("LOCKED", "The current context locks this repeat mode.", out error);
                Playback.SetRepeat(repeat);
                break;
            }
            case "playback.set_volume":
            {
                if (current.VolumeFixed) return Fail("LOCKED", "This output has fixed volume.", out error);
                double volume = HostState.Arg(args, "value", double.NaN);
                if (!double.IsFinite(volume) || volume is < 0 or > 100)
                    return Fail("INVALID_ARGUMENTS", "Use a volume between 0 and 100.", out error);
                HostState.VolumeSetByApi();
                Playback.SetVolume((float)(volume / 100d));
                break;
            }
            case "playback.set_sleep_timer":
                return SetTimer(args, in current, out error);
            default:
                return Fail("METHOD_NOT_FOUND", "Unknown playback operation.", out error);
        }
        return Accepted();
    }

    static JsonObject SetTimer(JsonObject args, in Playback.State state, out JsonObject? error)
    {
        error = null;
        string? mode = HostState.Arg<string>(args, "mode");
        int minutes = HostState.Arg(args, "minutes", 0);
        switch (mode)
        {
            case "off" when minutes == 0:
                SleepTimer.Off();
                break;
            case "minutes" when SleepTimer.Presets.Contains(minutes):
                SleepTimer.SetForHost(minutes);
                break;
            case "end_of_item" when minutes == 0:
                if (!state.HasCurrent) return NoItem(out error);
                SleepTimer.SetForHost(0);
                break;
            default:
                return Fail("INVALID_ARGUMENTS", "Choose off, end_of_item or a 15, 30, 45 or 60 minute timer.", out error);
        }
        var result = Accepted();
        result["sleepTimer"] = HostState.SleepData();
        if (mode == "end_of_item") result["firesOnSkip"] = true;
        return result;
    }

    static JsonObject QueueCommand(string method, JsonObject args, in Playback.State state, out JsonObject? error)
    {
        error = null;
        if (method == "queue.append") return Append(args, in state, out error);
        var rows = Queue.Rows;
        int divider = Queue.Divider(rows, state.Cursor.Index);
        if (!HostState.TryEntry(HostState.Arg<string>(args, "entry"), out ulong item)
            || !Queue.IsUpcoming(rows, divider, Queue.IndexOfItem(item)))
        {
            return Fail("TARGET_UNAVAILABLE", "Choose an upcoming queue entry from the current state.", out error);
        }

        if (method == "queue.remove")
        {
            if (!Queue.RemoveItem(item, state.Cursor))
                return Fail("TARGET_UNAVAILABLE", "This queue entry is no longer upcoming.", out error);
            Shell.QueueVerbs.Changed();
            return Accepted();
        }

        if (method != "queue.move") return Fail("METHOD_NOT_FOUND", "Unknown queue operation.", out error);
        int at = Queue.IndexOfItem(item);
        QueueSection section = Queue.SectionOf(rows[at]);
        int from = Queue.PositionInSection(rows, divider, at, out int count);
        string? before = HostState.Arg<string>(args, "before");
        int to = count - 1;
        if (before is not null)
        {
            if (!HostState.TryEntry(before, out ulong anchor) || !Queue.IsUpcoming(rows, divider, Queue.IndexOfItem(anchor)))
                return Fail("TARGET_UNAVAILABLE", "The queue position is no longer upcoming.", out error);
            int anchorAt = Queue.IndexOfItem(anchor);
            if (Queue.SectionOf(rows[anchorAt]) != section)
                return Fail("INVALID_ARGUMENTS", "Move an entry within its queue section.", out error);
            to = Queue.PositionInSection(rows, divider, anchorAt, out _);
            if (from < to) to--;
        }
        if (from != to)
        {
            if (!Queue.MoveInSection(section, from, to, state.Cursor))
                return Fail("TARGET_UNAVAILABLE", "This queue section changed before the move.", out error);
            Shell.QueueVerbs.Changed();
        }
        return new JsonObject { ["status"] = "accepted", ["moved"] = from != to };
    }

    static JsonObject Append(JsonObject args, in Playback.State state, out JsonObject? error)
    {
        error = null;
        if (args["handles"] is not JsonArray requested || requested.Count is < 1 or > MaxInteractiveItems)
            return Fail("INVALID_ARGUMENTS", "Supply from 1 through 100 playable handles.", out error);
        if (Queue.State == EdgeState.Unknown && state.HasCurrent)
            return Fail("SOURCE_INCOMPLETE", "The upcoming queue is still opening. Read it and retry.", out error);

        var rows = Queue.Rows;
        int divider = Queue.Divider(rows, state.Cursor.Index);
        bool skipAlreadyUpcoming = HostState.Arg(args, "skipAlreadyUpcoming", true);
        var known = new HashSet<EntityId>();
        int queued = 0;
        for (int i = 0; i < rows.Length; i++)
        {
            if (!Queue.IsUpcoming(rows, divider, i)) continue;
            if (Queue.SectionOf(rows[i]) == QueueSection.Queue) queued++;
            if (skipAlreadyUpcoming) known.Add(Queue.RefAt(i).Id);
        }

        Span<EntityRef> additions = stackalloc EntityRef[requested.Count];
        int count = 0, skipped = 0;
        long duration = 0;
        int unknownDuration = 0;
        foreach (JsonNode? node in requested)
        {
            if (node is not JsonValue value || !value.TryGetValue(out string? handle) || handle is null
                || !HostHandles.TryEntity(handle, out EntityId id) || !TryPlayable(id, out EntityRef row))
                return Fail("TARGET_UNAVAILABLE", "At least one requested handle is expired or unavailable.", out error);
            if (skipAlreadyUpcoming && !known.Add(id))
            {
                skipped++;
                continue;
            }
            additions[count++] = row;
            int ms = row.Kind == EntityKind.Track ? new Track(row.Slot).DurationMs : new Episode(row.Slot).DurationMs;
            if (ms > 0) duration += ms;
            else unknownDuration++;
        }
        if (count > 0 && queued + count > MaxQueuedItems)
            return Fail("LIMIT_EXCEEDED", "The requested batch would exceed 500 explicitly queued entries.", out error);
        if (count > 0)
        {
            int added = Queue.AddToQueue(additions[..count], state.Cursor);
            if (added > 0) Shell.QueueVerbs.Changed();
            if (added != count)
                return Fail("SOURCE_INCOMPLETE", "The upcoming queue could not accept the batch. Read state and retry.", out error);
        }
        return new JsonObject
        {
            ["status"] = "accepted", ["accepted"] = count, ["skipped"] = skipped,
            ["durationMs"] = duration, ["unknownDurationCount"] = unknownDuration
        };
    }

    static bool TryPlayable(EntityId id, out EntityRef row)
    {
        row = default;
        if (!id.IsPlayable || id.Provider == EntityProvider.Tts) return false;
        if (id.Provider == EntityProvider.Local)
        {
            long localId = LocalLibrary.LocalIdOf(id);
            if (localId > 0 && (!LocalLibrary.Index.TryGet(localId, out LocalEntry? file) || !file.Playable || file.State == LocalState.Missing))
                return false;
            if (LocalLibrary.PathOf(id) is null) return false;
        }
        row = Entities.Ref(id);
        return Queue.Pack(row) != 0 && (row.Kind switch
        {
            EntityKind.Track => new Track(row.Slot) is { IsValid: true, IsPlayable: true },
            EntityKind.Episode => new Episode(row.Slot) is { IsValid: true } episode
                && (episode.Flags & EpisodeFlags.Unplayable) == 0,
            _ => false
        });
    }

    static EntityId ReadLink(string link)
    {
        if (link.Length is < 1 or > 512) return default;
        if (link.StartsWith("spotify:", StringComparison.Ordinal))
        {
            var direct = EntityId.Parse(link.AsSpan());
            return direct.Provider == EntityProvider.Spotify ? direct : default;
        }
        if (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps
            || !uri.Host.Equals("open.spotify.com", StringComparison.OrdinalIgnoreCase) || uri.UserInfo.Length != 0
            || !uri.IsDefaultPort) return default;
        string[] parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        int offset = parts.Length == 3 && parts[0].StartsWith("intl-", StringComparison.Ordinal) ? 1 : 0;
        if (parts.Length != offset + 2 || parts[offset + 1].Length != 22
            || !parts[offset + 1].All(char.IsAsciiLetterOrDigit))
            return default;
        return EntityId.Parse(("spotify:" + parts[offset] + ":" + parts[offset + 1]).AsSpan());
    }

    static JsonObject Accepted(string status = "accepted") => new() { ["status"] = status };
    static JsonObject Error(string code, string message) => HostApiError.Create(code, message);

    static JsonObject NoItem(out JsonObject? error) => Fail("NOT_AVAILABLE", "There is no current playable item.", out error);

    static JsonObject Fail(string code, string message, out JsonObject? error) => error = Error(code, message);
}

