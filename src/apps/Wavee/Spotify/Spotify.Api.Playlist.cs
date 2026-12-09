// ── Spotify/Spotify.Api.Playlist.cs ────────────────────────────────────────────────────────────────────────────────────
// the playlist page's edit host (remove · move · rename · description · collaborative · visibility · invite · delete ·
// tune · cover · recommendations) and the three provider answers the PlaylistRead / ContentFilters routes need
//
// Role: SHELL
// Owner: O (WP-5.O stream A)
// Wave: 5
// Budget: 550 lines
// Spec: ch 06 §6 / §0.12 ("optimistic, then honest"), W16, W17, W18, W22b, W24, W10; WP-5.O contract §4 A.4
//
// THE SHAPE OF EVERY ROW AND HEADER VERB (add · remove · move · rename · description), WITH THE OUTBOX (offline plan
// §7, package O11):
//
//     UI thread                                  offline.db (Library.Record)               the outbox's worker
//     ─────────                                  ───────────────────────────               ───────────────────
//     gate (CanEdit: an account scope — NOT      the actions are written down, in order;   Library.PlaylistActions:
//     online; keyed rows)                        coalesced against the lane (§7.4)         read the head, POST the SAME
//     snapshot + OPTIMISTIC write + Publish ──▶  recorded → the toast, settled(true)   ──▶  /changes as before, then the
//                                                refused  → REVERT + why (§7.3)            refresh the old verbs did
//
// A verb no longer fails because the network is down: the action waits (§7.6), and a lost answer is resolved, never
// blindly resent (7.6.1). What stays ONLINE-ONLY and is refused offline with the plan's sentence (§7.3): delete
// ("Deleting a playlist needs a connection." — except a playlist that exists only on this PC: its create and every action
// behind it are cancelled), the sharing settings (collaborative, visibility, invite: "Sharing settings need a
// connection.") and the cover ("Changing the cover needs a connection."); tune, recommendations and invites need the
// server's answer to show anything. Those keep the direct runner at the bottom of this file.
//
// The Local Files playlist has no remote: its row writes settle in place. Nothing here holds a span across a post.
//
// THE HELD REVISION (wave D3). Every optimistic ROW write here — a remove, a move, the revert of either — lands through
// ONE door, `LandOptimistic`, which forgets the playlist's held revision with the rows (`Entities.ForgetListRevision`):
// the settle's refresh is then a full read, never a `/diff` from the pre-edit head replayed over rows that already hold
// the edit. An add is not optimistic (the rows move only when the server's answer lands), and a header write keeps the
// revision (a header op replays onto rows nobody touched). The delete's rootlist half goes through the library host's
// own door (`Library.LandRootlistTree` / `ReadRootlistBack`).

using System.Text;
using System.Text.Json;
using FluentGpu.Controls;
using FluentGpu.Foundation;
using FluentGpu.Localization;
using Google.Protobuf;
using Pl = Wavee.Protocol.Playlist;

namespace Wavee;

public static partial class Spotify
{
    public static partial class Api
    {
        // ── the provider answers (the shared patches call these; see the report) ──────────────────────────────────

        /// <summary>A PlaylistRead answer, both halves: the header + membership, and the format attributes.</summary>
        internal static void PlaylistAnswer(ReadOnlySpan<byte> selectedListContent, string uri, Staging s)
        {
            byte[] utf8 = Encoding.UTF8.GetBytes(uri);
            Decode.PlaylistRevision(selectedListContent, utf8, s);
            Decode.PlaylistFormatAttributes(selectedListContent, utf8, s);
        }

        /// <summary>The membership relation's read, REVISION-GATED (B1b gap 8) and REPLAYED (wave D3): a held head asks the
        /// /diff first (<see cref="ReadList"/>) — an unchanged list stages nothing, ops replayed over the batch's
        /// <paramref name="baseline"/> land as the whole list at the new revision (<c>Decode.PlaylistReplay</c>), and
        /// anything to decode is decoded as the full read it is. A replay the staging refuses — which the decision's own
        /// checks make unreachable — is read in full.</summary>
        static void PlaylistEdge(string uri, string? revision, ListRow[]? baseline, Staging s, ref FetchOutcome outcome)
        {
            string id = IdOf(uri);
            ListRead read = ReadList(ListKind.Playlist, id, revision, baseline, ref outcome);
            byte[]? body = read.Body;
            if (read.Rows is { } rows && !Decode.PlaylistReplay(rows, uri, read.Revision!, read.Attrs, s))
            {
                Log.Warn("library", "a replayed playlist did not stage; reading it in full");
                body = FullRead(ListKind.Playlist, id, ref outcome);
            }
            if (body is not null) PlaylistAnswer(body, uri, s);
        }

        /// <summary><see cref="UserFields.ContentFilters"/>: 404 is "no chip set" — the known-empty publish.</summary>
        static void ContentFiltersAnswer(string uri, Staging s, ref FetchOutcome outcome)
        {
            Result result = LikedContentFilters(null, CancellationToken.None);
            outcome.Note(in result);
            if (result.Ok || result.Status == 404)
                Decode.LikedContentFilters(result.Ok ? result.Bytes : default, Encoding.UTF8.GetBytes(uri), s);
        }

        // ── the extender (0.2.9 PlaylistExtenderClient) ─────────────────────────────────────────────────────────────

        /// <summary>POST spclient-wg <c>/playlistextender/extendp/</c> (JSON in, zstd JSON out). PURE.</summary>
        public static Route ExtenderRoute
            => new(Verb.Post, ApiHost.SpclientWg, "/playlistextender/extendp/", CommonJson | HeaderSet.ContentJson,
                   RequestKind.Custom, Zstd: true);

        /// <summary><c>{"playlistURI", "trackSkipIDs": [...], "numResults"}</c>. PURE.</summary>
        public static byte[] ExtenderBody(string playlistUri, IReadOnlyList<string> skipIds, int count)
        {
            var buffer = new System.Buffers.ArrayBufferWriter<byte>(256);
            using (var w = new Utf8JsonWriter(buffer))
            {
                w.WriteStartObject();
                w.WriteString("playlistURI", playlistUri);
                w.WriteStartArray("trackSkipIDs");
                for (int i = 0; i < skipIds.Count; i++) w.WriteStringValue(skipIds[i]);
                w.WriteEndArray();
                w.WriteNumber("numResults", count);
                w.WriteEndObject();
            }
            return buffer.WrittenSpan.ToArray();
        }

        public static Result PlaylistExtend(string playlistUri, IReadOnlyList<string> skipIds, int count, CancellationToken ct)
            => Send(ExtenderRoute, ExtenderBody(playlistUri, skipIds, count), ct);

        /// <summary>The ApplyPlaylistSignals body (0.2.9 PlaylistSignalsClient): the 24-byte head + ONE signal with a fresh
        /// interaction uuid. PURE but for the uuid.</summary>
        public static byte[] SignalsBody(ReadOnlySpan<byte> revision, string identifier)
            => new Pl.ApplyPlaylistSignals
            {
                Revision = ByteString.CopyFrom(revision),
                Signals = { new Pl.AvailableSignal { Identifier = identifier, Interaction = new Pl.PlaylistSignalInteraction { Uuid = Guid.NewGuid().ToString("D") } } },
            }.ToByteArray();
    }

    /// <summary>THE playlist edit host (file header). UI thread unless a member says otherwise.</summary>
    public static class PlaylistEdits
    {
        /// <summary>The recommendations batch (0.2.9 RecBatch).</summary>
        public const int RecBatch = 20;
        /// <summary>An invite link's lifetime, 0.2.9's 7 days.</summary>
        public const long InviteTtlMs = 604_800_000;

        static Library.Transport Net => Library.Net;

        /// <summary>An ONLINE-ONLY write may go out now: an account scope and a session that can send (delete, sharing,
        /// cover, tune, recommendations, invites).</summary>
        public static bool CanWrite(out Scope scope, out string username)
            => CanEdit(out scope, out username) && Current.IsOnline;

        /// <summary>A deferrable edit may be written down: an account scope. The outbox's own gate decides when it goes
        /// (§7.3: the online term is the outbox's, not the verb's).</summary>
        public static bool CanEdit(out Scope scope, out string username)
        {
            scope = Entities.Current;
            username = scope is not null && scope.Key.Provider == "spotify" && scope.MeSlot > Table.None ? scope.Key.Account : "";
            return username.Length > 0;
        }

        /// <summary>Why an online-only verb is refused: offline (the plan's sentence for <paramref name="verb"/>) or not
        /// signed in.</summary>
        static PlaylistMutationFailure RefusedNow() => CanEdit(out _, out _) ? PlaylistMutationFailure.Offline : PlaylistMutationFailure.NotSupported;

        /// <summary>The target an action on <paramref name="p"/> names (its local uri while its create waits).</summary>
        static string TargetOf(Playlist p) => Library.TargetOf(p.Uri.Text);

        static bool IsLocal(Playlist p) => p.Uri.Provider == EntityProvider.Local;
        static string IdOf(Playlist p) => new(EntityUri.IdOf(p.Uri.Text.AsSpan()));
        static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        static void Fail(PlaylistMutationFailure kind, PlaylistEditVerb verb) => PlaylistEditErrors.Raise(kind, verb);

        // ── the membership snapshot (the revert) ──────────────────────────────────────────────────────────────────

        readonly record struct Membership(int[] Targets, PlaylistTrackEdge[] Payload, EdgeState State, int Total);

        static Membership Snapshot(Playlist p)
        {
            var e = Entities.Current.Edges.PlaylistTracks;
            return new Membership(e.Targets(p.Slot).ToArray(), e.Payload(p.Slot).ToArray(), e.State(p.Slot), e.Total(p.Slot));
        }

        /// <summary>The revert: the pre-edit rows go back through <see cref="LandOptimistic"/>, so the revision stays
        /// FORGOTTEN — deliberately not put back. A landing may have moved the head while the write was out, and the
        /// pre-edit rows would then sit under a head that does not describe them; forgotten, the next ask reads in full.</summary>
        static void Restore(Scope scope, Playlist p, in Membership m)
        {
            if (!ReferenceEquals(scope, Entities.Current)) return;
            LandOptimistic(p, m.Targets, m.Payload, m.State, m.Total);
            p.Refold();
            Entities.Publish();
        }

        /// <summary>THE ONE DOOR every optimistic membership write of this host lands through — a remove, a move and the
        /// revert of either (file header): the rows replace the live list, and the playlist's held revision is FORGOTTEN
        /// with them (<see cref="Entities.ForgetListRevision"/>). Left in place, the settle's refresh would ask the
        /// <c>/diff</c> FROM the pre-edit head over rows that already hold the edit, the server's positional echo of it
        /// would be applied a second time, and that list written to disk at the new head; the dealer's echo would do the
        /// same through the in-place apply. Forgotten, the refresh is a full read, the echo can only dirty the list, and
        /// the disk keeps its pre-edit pair until the full read replaces it. UI thread; the caller refolds and publishes.
        /// Public for the facts (this assembly has no <c>InternalsVisibleTo</c>).</summary>
        public static void LandOptimistic(Playlist p, ReadOnlySpan<int> targets, ReadOnlySpan<PlaylistTrackEdge> payload,
                                          EdgeState state, int total)
        {
            var scope = Entities.Current;
            scope.Edges.PlaylistTracks.Replace(p.Slot, targets, payload, state, total);
            Entities.ForgetListRevision(scope, EdgeRelation.PlaylistTracks, p.Slot);
        }

        /// <summary>The member's own uri, off the table its <see cref="PlaylistTrackEdge.Kind"/> actually names (plan
        /// §3.1): a mixed playlist's episode row's <c>Targets</c> slot indexes <c>Current.Episodes</c>, and reading it
        /// as a <c>Track</c> would format some UNRELATED track's uri into the REM/MOV op — a wrong-item edit, not just
        /// a wrong string.</summary>
        static PlaylistMember MemberAt(in Membership m, int index)
        {
            int slot = m.Targets[index];
            string uri = m.Payload[index].Kind == PlaylistItemKind.Episode ? new Episode(slot).Id.Text : new Track(slot).Id.Text;
            return new(uri, Entities.Strings.Resolve(m.Payload[index].ItemId));
        }

        // ── remove rows (Track.MenuSeams.RemoveRows / TableProfile.RemoveRows) ────────────────────────────────────

        /// <summary>Remove membership rows by ORIGINAL index: ONE keyed REM. A row whose item id has not landed cannot be
        /// addressed (no positional fallback) and refuses the whole edit as Pending.</summary>
        public static void RemoveRows(Playlist p, IReadOnlyList<int> rows)
        {
            if (!p.IsValid || rows is not { Count: > 0 } || !p.Editable) return;
            var before = Snapshot(p);
            var drop = new bool[before.Targets.Length];
            var members = new List<PlaylistMember>(rows.Count);
            for (int i = 0; i < rows.Count; i++)
            {
                int at = rows[i];
                if ((uint)at >= (uint)drop.Length || drop[at]) continue;
                if (!IsLocal(p) && before.Payload[at].ItemId.IsEmpty) { Fail(PlaylistMutationFailure.Pending, PlaylistEditVerb.Remove); return; }
                drop[at] = true;
                members.Add(MemberAt(in before, at));
            }
            if (members.Count == 0) return;
            if (!IsLocal(p) && !CanEdit(out _, out _)) { Fail(PlaylistMutationFailure.NotSupported, PlaylistEditVerb.Remove); return; }

            var scope = Entities.Current;
            int kept = before.Targets.Length - members.Count;
            var targets = new int[kept];
            var payload = new PlaylistTrackEdge[kept];
            for (int i = 0, k = 0; i < drop.Length; i++)
                if (!drop[i]) { targets[k] = before.Targets[i]; payload[k++] = before.Payload[i]; }
            LandOptimistic(p, targets, payload, before.State, Math.Max(0, before.Total - members.Count));
            p.Refold();
            Entities.Publish();
            int count = members.Count;
            if (IsLocal(p)) { Removed(count); return; }

            // ONE action per row, by item identity; sent as ONE keyed REM (Library.PlaylistActions).
            string target = TargetOf(p);
            var drafts = new List<ActionDraft>(count);
            foreach (PlaylistMember m in members)
                drafts.Add(new ActionDraft(ActionKind.ListRemove, target, m.Uri, new ActionPayload { ItemId = m.ItemId }));
            Library.Record(drafts, refusal =>
            {
                if (refusal == OutboxRefusal.None) { Removed(count); return; }
                Restore(scope, p, in before);
                Library.SayRefusal(refusal);
            });

            static void Removed(int n) => Notify.Say(Strings.Detail.Edit.RemovedFromPlaylist(n), InfoBarSeverity.Success);
        }

        // ── move rows (TableProfile.MoveRows): ONE keyed MOV, PRE-move index ──────────────────────────────────────

        /// <summary>Move <paramref name="rows"/> (original indices + item ids) to insert before the row currently at
        /// <paramref name="preMoveIndex"/>. Answers whether the gesture was taken (a refusal is already toasted).</summary>
        public static bool MoveRows(Playlist p, ReadOnlySpan<RowRef> rows, int preMoveIndex)
        {
            if (!p.IsValid || rows.IsEmpty || !p.Editable) return false;
            var before = Snapshot(p);
            int n = before.Targets.Length;
            var moving = new bool[n];
            var order = new List<int>(rows.Length);
            for (int i = 0; i < rows.Length; i++)
                if ((uint)rows[i].Index < (uint)n && !moving[rows[i].Index]) { moving[rows[i].Index] = true; order.Add(rows[i].Index); }
            order.Sort();
            if (order.Count == 0) return false;
            int at = Math.Clamp(preMoveIndex, 0, n);

            // The new order: the unmoved rows above the slot, the block (in original order), the rest.
            var targets = new int[n];
            var payload = new PlaylistTrackEdge[n];
            int k = 0, anchor = -1;
            for (int i = 0; i < at; i++) if (!moving[i]) { anchor = i; targets[k] = before.Targets[i]; payload[k++] = before.Payload[i]; }
            foreach (int i in order) { targets[k] = before.Targets[i]; payload[k++] = before.Payload[i]; }
            for (int i = at; i < n; i++) if (!moving[i]) { targets[k] = before.Targets[i]; payload[k++] = before.Payload[i]; }

            bool same = true;
            for (int i = 0; i < n && same; i++) same = targets[i] == before.Targets[i] && payload[i].ItemId.Value == before.Payload[i].ItemId.Value;
            if (same) { Fail(PlaylistMutationFailure.NoOp, PlaylistEditVerb.Reorder); return false; }

            bool local = IsLocal(p);
            var members = new List<PlaylistMember>(order.Count);
            foreach (int i in order)
            {
                if (!local && before.Payload[i].ItemId.IsEmpty) { Fail(PlaylistMutationFailure.Pending, PlaylistEditVerb.Reorder); return false; }
                members.Add(MemberAt(in before, i));
            }
            if (!local && anchor >= 0 && before.Payload[anchor].ItemId.IsEmpty) { Fail(PlaylistMutationFailure.Pending, PlaylistEditVerb.Reorder); return false; }
            if (!local && !CanEdit(out _, out _)) { Fail(PlaylistMutationFailure.NotSupported, PlaylistEditVerb.Reorder); return false; }

            var scope = Entities.Current;
            LandOptimistic(p, targets, payload, before.State, before.Total);
            Entities.Publish();
            if (local) return true;

            // ONE action per moved row, chained: the first goes after the anchor row (or first), each next after the one
            // before it — sent as ONE keyed MOV (Library.PlaylistActions). A reorder whose item or anchor is gone by then
            // is dropped with one notice (§7.7); one that loses a race is rebased once by the outbox.
            string target = TargetOf(p);
            string? after = anchor < 0 ? null : Entities.Strings.Resolve(before.Payload[anchor].ItemId);
            int to = anchor + 1;
            var drafts = new List<ActionDraft>(members.Count);
            foreach (PlaylistMember m in members)
            {
                drafts.Add(new ActionDraft(ActionKind.ListMove, target, m.Uri, new ActionPayload { ItemId = m.ItemId, Anchor = after, To = to++ }));
                after = m.ItemId;
            }
            Library.Record(drafts, refusal =>
            {
                if (refusal == OutboxRefusal.None) return;
                Restore(scope, p, in before);
                Library.SayRefusal(refusal);
            });
            return true;
        }

        // ── list attributes: rename · description · collaborative ─────────────────────────────────────────────────

        /// <summary>Rename (ch 06 §6.1): an empty or unchanged trimmed name is discarded by the caller. The title flips
        /// now; a refusal puts back the title as it stood when editing STARTED (<paramref name="previous"/>).</summary>
        public static void Rename(Playlist p, string name, string previous, Action<bool>? settled)
        {
            if (!Gate(p, PlaylistEditVerb.Rename, settled)) return;
            var scope = Entities.Current;
            WriteTitle(p, name);
            // The text the user saw goes with it: a rename is applied only while the server still has it (§7.7, 7.6.1).
            Library.Record([new ActionDraft(ActionKind.ListRename, TargetOf(p), null, new ActionPayload { Name = name, Seen = previous })], refusal =>
            {
                if (refusal == OutboxRefusal.None) { settled?.Invoke(true); return; }
                if (ReferenceEquals(scope, Entities.Current)) WriteTitle(p, previous);
                settled?.Invoke(false);
                Library.SayRefusal(refusal);
            });
        }

        /// <summary>The description; an empty string clears it (0.2.9 wrote <c>null</c>).</summary>
        public static void SetDescription(Playlist p, string description, string previous, Action<bool>? settled)
        {
            if (!Gate(p, PlaylistEditVerb.Generic, settled)) return;
            var scope = Entities.Current;
            WriteDescription(p, description);
            Library.Record([new ActionDraft(ActionKind.ListDescribe, TargetOf(p), null, new ActionPayload { Name = description, Seen = previous })], refusal =>
            {
                if (refusal == OutboxRefusal.None) { settled?.Invoke(true); return; }
                if (ReferenceEquals(scope, Entities.Current)) WriteDescription(p, previous);
                settled?.Invoke(false);
                Library.SayRefusal(refusal);
            });
        }

        /// <summary>Collaborative on/off — optimistic-only (W17): the ack or a dealer push re-publishes in place.
        /// <para><b>NO SETTLE REFRESH</b> (the toggle-bounce fix). The generic runner ends a successful op with
        /// <c>Entities.RefreshEdge(PlaylistTracks)</c>, and that read re-decodes the list's ATTRIBUTES at
        /// <see cref="Authority.Full"/> — <c>collaborative</c> among them (<c>Spotify.Decode</c>'s
        /// <c>Attributes</c> arm, field 4). A read issued a millisecond after its own write routinely comes back on a
        /// replica that has not seen it, and it then lands the PRE-write flag over the flag the write just set: the
        /// eyebrow went back to "Private" and the switch flipped itself off, with the server having agreed all along.
        /// This op MOVES NO ROWS, so there is nothing for a membership read to bring: the ack is the answer, and the
        /// dealer's own push (or the next open's <c>/diff</c>) is what converges the head.</para></summary>
        public static void SetCollaborative(Playlist p, bool on, Action<bool>? settled = null)
        {
            if (!GateOnline(p, PlaylistEditVerb.Sharing, settled)) return;
            var scope = Entities.Current;
            WriteCaps(p, PlaylistCaps.IsCollaborative, on);
            Post(p, scope, new PlaylistOp(PlaylistOpKind.UpdateList, Patch: new PlaylistListPatch(Collaborative: on)), retry409: true,
                 ok: () => settled?.Invoke(true),
                 failed: kind => { if (ReferenceEquals(scope, Entities.Current)) WriteCaps(p, PlaylistCaps.IsCollaborative, !on); settled?.Invoke(false); Fail(kind, PlaylistEditVerb.Generic); },
                 refreshRows: false);
        }

        /// <summary>A deferrable header edit (rename, description): an account scope and the capability.</summary>
        static bool Gate(Playlist p, PlaylistEditVerb verb, Action<bool>? settled)
        {
            if (p.IsValid && p.EditableMetadata && CanEdit(out _, out _)) return true;
            settled?.Invoke(false);
            if (p.IsValid) Fail(PlaylistMutationFailure.NotSupported, verb);
            return false;
        }

        /// <summary>An online-only header edit (the sharing settings): refused offline with the plan's sentence (§7.3) —
        /// the answer decides who can see or change the playlist, so the UI must not show a state that is not true for
        /// other people.</summary>
        static bool GateOnline(Playlist p, PlaylistEditVerb verb, Action<bool>? settled)
        {
            if (p.IsValid && p.EditableMetadata && CanWrite(out _, out _)) return true;
            settled?.Invoke(false);
            if (p.IsValid) Fail(p.EditableMetadata ? RefusedNow() : PlaylistMutationFailure.NotSupported, verb);
            return false;
        }

        static void WriteTitle(Playlist p, string name)
        {
            var t = Entities.Current.Playlists;
            t.SetText(ref t.Title, p.Slot, Entities.Intern(Encoding.UTF8.GetBytes(name)));
            t.Bump(p.Slot);
            Entities.Publish();
        }

        static void WriteDescription(Playlist p, string text)
        {
            var t = Entities.Current.Playlists;
            t.SetText(ref t.Description, p.Slot, text.Length == 0 ? StringId.Empty : Entities.Intern(Encoding.UTF8.GetBytes(text)));
            t.Bump(p.Slot);
            Entities.Publish();
        }

        static void WriteCaps(Playlist p, PlaylistCaps bit, bool on)
        {
            var t = Entities.Current.Playlists;
            t.Caps[p.Slot] = on ? (byte)(t.Caps[p.Slot] | (byte)bit) : (byte)(t.Caps[p.Slot] & ~(byte)bit);
            t.Bump(p.Slot);
            Entities.Publish();
        }

        // ── visibility (W17's second switch) ──────────────────────────────────────────────────────────────────────

        public static void SetVisibility(Playlist p, bool isPublic, Action<bool>? settled = null)
        {
            if (!GateOnline(p, PlaylistEditVerb.Sharing, settled)) return;
            var scope = Entities.Current;
            WritePublic(p, isPublic);
            string id = IdOf(p);
            var net = Net;
            if (!net.Run(() =>
                {
                    Api.Result r = Api.PlaylistVisibility(id, isPublic, CancellationToken.None);
                    int status = r.Status;
                    Post(() =>
                    {
                        if (r.Ok) { settled?.Invoke(true); return; }
                        if (ReferenceEquals(scope, Entities.Current)) WritePublic(p, !isPublic);
                        settled?.Invoke(false);
                        Fail(PlaylistEditErrorKinds.KindOfStatus(status), PlaylistEditVerb.Generic);
                    });
                }))
            { WritePublic(p, !isPublic); settled?.Invoke(false); Fail(PlaylistMutationFailure.Unknown, PlaylistEditVerb.Generic); }
        }

        static void WritePublic(Playlist p, bool isPublic)
        {
            var t = Entities.Current.Playlists;
            uint flags = t.Flags[p.Slot];
            t.Flags[p.Slot] = isPublic ? flags | (uint)PlaylistFlags.Public : flags & ~(uint)PlaylistFlags.Public;
            t.Bump(p.Slot, (uint)PlaylistFields.Visibility);
            Entities.Publish();
        }

        // ── the invite link (W17's CTA) ───────────────────────────────────────────────────────────────────────────

        /// <summary>Mint a contributor invite; <paramref name="done"/> gets the link (<c>{share url}?pt={token}</c>) or null.
        /// A non-collaborative list is made collaborative first (0.2.9 EnsureCollaborativeForInvite).</summary>
        public static void CreateInvite(Playlist p, Action<string?> done)
        {
            if (!p.IsValid || !p.Live || !CanWrite(out _, out string username)) { done(null); return; }
            if (!p.IsCollaborative && p.EditableMetadata) SetCollaborative(p, true);
            string id = IdOf(p);
            string share = !p.ShareUrlId.IsEmpty ? Entities.Strings.Resolve(p.ShareUrlId) : "https://open.spotify.com/playlist/" + id;
            _ = username;
            if (!Net.Run(() =>
                {
                    Api.Result r = Api.PlaylistInvite(id, InviteTtlMs, CancellationToken.None);
                    string? token = r.Ok ? JsonString(r.Body, "token") : null;
                    int status = r.Status;
                    Post(() =>
                    {
                        if (token is { Length: > 0 }) { done(share + "?pt=" + Uri.EscapeDataString(token)); return; }
                        done(null);
                        Fail(r.Ok ? PlaylistMutationFailure.Unknown : PlaylistEditErrorKinds.KindOfStatus(status), PlaylistEditVerb.Generic);
                    });
                }))
                done(null);
        }

        static string? JsonString(byte[] body, string name)
        {
            try
            {
                using var doc = JsonDocument.Parse(body);
                return doc.RootElement.ValueKind == JsonValueKind.Object && doc.RootElement.TryGetProperty(name, out var v)
                       && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
            }
            catch (JsonException) { return null; }
        }

        // ── delete (W18): the rootlist REM, then home when its page is shown ──────────────────────────────────────

        /// <summary>Remove the playlist from the account's rootlist (a delete IS an unfollow of one's own list), leave its page for
        /// home when that page is the one shown (a delete from the library, the sidebar or a card stays where it is), and put the
        /// row back if the server refuses. The caller has already confirmed.</summary>
        public static void Delete(Playlist p)
        {
            if (p.IsValid && p.IsOwner && CanEdit(out var local, out _) && Library.IsLocalOnly(p.Uri.Text)) { DeleteLocal(local, p); return; }
            if (!p.IsValid || !p.IsOwner || !CanWrite(out var scope, out string username)) { Fail(p.IsValid && p.IsOwner ? RefusedNow() : PlaylistMutationFailure.NotSupported, PlaylistEditVerb.Delete); return; }
            var me = new User(scope.MeSlot);
            var entries = new List<RootlistEntry>();
            Encode.RootlistEntries(me, entries);
            string uri = p.Uri.Text;
            var removal = Encode.RootlistRemove(entries, uri);
            string revisionText = "";
            if (removal is { } optimistic)
            {
                revisionText = Library.LandRootlistTree(scope, Encode.ApplyLocally(entries, [optimistic])).Base;
                Entities.Publish();
            }
            if (Actions.Services.CurrentRoute?.Invoke() is { Kind: Shell.RouteKind.Playlist } shown && shown.Subject == p.Uri)
                Actions.Services.Go?.Invoke(new Shell.Route(Shell.RouteKind.Home));

            var net = Net;
            long now = NowMs();
            if (!net.Run(() =>
                {
                    Api.Result r = DeleteRootlistEntry(net, username, uri, removal, revisionText, now);
                    int status = r.Status;
                    bool ok = r.Ok;
                    if (!ok) Log.Warn("library", "playlist delete refused (status " + status + ")");
                    Post(() =>
                    {
                        if (!ReferenceEquals(scope, Entities.Current)) return;
                        Library.ReadRootlistBack(scope);   // converge either way, in full: the reply names no head we keep
                        if (!ok) Fail(PlaylistEditErrorKinds.KindOfStatus(status), PlaylistEditVerb.Generic);
                    });
                }))
            {
                Library.ReadRootlistBack(scope);
                Fail(PlaylistMutationFailure.Offline, PlaylistEditVerb.Generic);
            }
        }

        /// <summary>A playlist that exists only on this PC (its create has not left): the create and every action behind
        /// it are cancelled, nothing is sent (§7.3, §7.4), and its row leaves the sidebar now.</summary>
        static void DeleteLocal(Scope scope, Playlist p)
        {
            string uri = p.Uri.Text;
            Outbox.CancelLocal(Library.LocalPlaylistPrefix + EntityUri.IdOf(uri.AsSpan()).ToString()).ContinueWith(t =>
            {
                bool cancelled = t.IsCompletedSuccessfully && t.Result;
                Post(() =>
                {
                    if (!ReferenceEquals(scope, Entities.Current)) return;
                    if (!cancelled) { Fail(RefusedNow(), PlaylistEditVerb.Delete); return; }   // it left meanwhile: a real delete
                    var entries = new List<RootlistEntry>();
                    Encode.RootlistEntries(new User(scope.MeSlot), entries);
                    if (Encode.RootlistRemove(entries, uri) is { } removal)
                    {
                        Library.LandRootlistTree(scope, Encode.ApplyLocally(entries, [removal]));
                        Entities.Publish();
                    }
                    if (Actions.Services.CurrentRoute?.Invoke() is { Kind: Shell.RouteKind.Playlist } shown && shown.Subject == p.Uri)
                        Actions.Services.Go?.Invoke(new Shell.Route(Shell.RouteKind.Home));
                });
            }, TaskScheduler.Default);
        }

        static Api.Result DeleteRootlistEntry(Library.Transport net, string username, string uri, PlaylistOp? removal, string revisionText, long now)
        {
            Span<byte> head = stackalloc byte[Encode.MaxRevisionBytes];
            int length = Encode.RevisionBytes(revisionText, head);
            Api.Result result = Api.Result.Transport;
            for (int attempt = 0; attempt < 2; attempt++)
            {
                if (attempt != 0 || length == 0 || removal is null)
                {
                    // The index and revision must describe the same server list.
                    Api.Result read = net.Rootlist(username);
                    if (!read.Ok) return read;
                    length = Encode.ResultingRevision(read.Bytes, head);
                    if (length == 0 || Pl.SelectedListContent.Parser.ParseFrom(read.Bytes).Contents is not { } contents)
                        return Api.Result.Transport;

                    int at = 0;
                    while (at < contents.Items.Count && !string.Equals(contents.Items[at].Uri, uri, StringComparison.Ordinal)) at++;
                    if (at == contents.Items.Count) return read; // already absent
                    removal = new PlaylistOp(PlaylistOpKind.Remove, FromIndex: at, Length: 1, Items: [new PlaylistMember(uri)]);
                }

                result = net.RootlistChanges(username, Encode.RootlistChanges(head[..length], [removal.Value], username, now, Encode.NewNonce()));
                if (result.Status != 409) break;
            }
            return result;
        }

        // ── tune (W24): POST /signals, the reply IS the rebuilt list ──────────────────────────────────────────────

        /// <summary>Tune <paramref name="p"/> to <paramref name="identifier"/> (a choice, or the reset). <paramref name="settled"/> hears whether the rebuilt
        /// list landed; the Tune strip shows the result in place (the direction lit, or its failure line), so nothing toasts. <c>--fake</c> rebuilds the
        /// seed's mix itself (<c>Entities.FakeTune</c>): there is no account to write with.</summary>
        public static void Tune(Playlist p, string identifier, Action<bool>? settled)
        {
            if (Platform.Args.Fake) { Entities.FakeTune(p, identifier, settled); return; }
            if (!p.IsValid || identifier.Length == 0 || !CanWrite(out var scope, out _)) { settled?.Invoke(false); return; }
            string id = IdOf(p), uri = p.Uri.Text;
            if (!Net.Run(() =>
                {
                    Span<byte> head = stackalloc byte[Encode.MaxRevisionBytes];
                    Api.Result read = Api.Playlist(id, CancellationToken.None);
                    int length = read.Ok ? Encode.ResultingRevision(read.Bytes, head) : 0;
                    Api.Result r = length == 0 ? read : Api.PlaylistSignals(id, Api.SignalsBody(head[..length], identifier), CancellationToken.None);
                    Staging? staging = null;
                    if (length > 0 && r.Ok && r.Body.Length > 0)
                    {
                        staging = Staging.Rent();
                        staging.Epoch = scope.Epoch;
                        Api.PlaylistAnswer(r.Bytes, uri, staging);
                    }
                    Post(() =>
                    {
                        bool ok = staging is not null;
                        if (ok && ReferenceEquals(scope, Entities.Current)) { Entities.Commit(staging!); Entities.Publish(); }
                        if (staging is not null) Staging.Return(staging);
                        settled?.Invoke(ok);
                    });
                }))
                settled?.Invoke(false);
        }

        // ── cover (W16, #155): THREE hops — the desktop's captured sequence (research 09-CAPTURES-playlist.md, notable 1)
        //
        //     POST image-upload.spotify.com/v4/playlist   (the JPEG)              → {"uploadToken": …}
        //     POST spclient.wg/…/playlist/{id}/register-image {"uploadToken"}      → {"picture": base64(20 bytes)}
        //     POST /playlist/v2/playlist/{id}/changes  UPDATE_LIST_ATTRIBUTES values.picture = those 20 bytes
        //
        // 0.2.x sent all three; the 0.3 port (0.3.0-0.3.3) stopped after hop two and re-read the header, so a successful
        // "upload" never changed the cover. The optimistic preview, its rollback and the toasts are the caller's
        // (PlaylistCover); this is the wire only.

        /// <summary>Set <paramref name="p"/>'s cover to <paramref name="jpeg"/>. UI thread in, UI thread out:
        /// <paramref name="ok"/> gets the new cover's CDN url, <paramref name="failed"/> the mapped failure kind.</summary>
        public static void SetCover(Playlist p, byte[] jpeg, Action<string> ok, Action<PlaylistMutationFailure> failed)
        {
            // Online only (§7.3): the caller rolls the preview back and says "Changing the cover needs a connection.".
            if (!p.IsValid || !p.EditableMetadata || !CanWrite(out var scope, out _)) { failed(p.IsValid && p.EditableMetadata ? RefusedNow() : PlaylistMutationFailure.NotSupported); return; }
            string id = IdOf(p);
            int slot = p.Slot;
            var net = Net;
            if (net.Run(() =>
                {
                    Api.Result up = net.CoverUpload(jpeg);
                    string? token = up.Ok ? JsonString(up.Body, "uploadToken") : null;
                    Api.Result reg = token is { Length: > 0 } ? net.CoverRegister(id, token) : up;
                    byte[]? picture = reg.Ok ? PlaylistCoverRules.RegisteredPicture(reg.Body) : null;
                    // Which hop failed, for the log: the image service and register-image are not playlist writes, so a
                    // 401/403 there says nothing about the user's rights on the playlist — the toast stays the cover's own.
                    string hop = token is not { Length: > 0 } ? "upload" : "register";
                    int status = token is not { Length: > 0 } ? up.Status : reg.Status;
                    Post(() =>
                    {
                        if (picture is null || !ReferenceEquals(scope, Entities.Current))
                        {
                            if (picture is null) Log.Warn("playlist", "cover " + hop + " failed status=" + status + " bytes=" + jpeg.Length);
                            failed(PlaylistMutationFailure.Unknown);
                            return;
                        }
                        var playlist = new Playlist(slot);
                        Post(playlist, scope, new PlaylistOp(PlaylistOpKind.UpdateList, Patch: new PlaylistListPatch(Picture: picture)),
                             retry409: true, ok: () => ok(PlaylistCoverRules.CdnUrlOf(picture)), failed: failed, refreshRows: false);
                    });
                }))
                return;
            failed(PlaylistMutationFailure.Unknown);
        }

        /// <summary>Remove <paramref name="p"/>'s own cover (the mosaic of its first albums comes back): the same op with
        /// an empty <c>values</c> and <c>no_value = [LIST_PICTURE]</c>, as captured.</summary>
        public static void ClearCover(Playlist p, Action ok, Action<PlaylistMutationFailure> failed)
        {
            if (!p.IsValid || !p.EditableMetadata || !CanWrite(out var scope, out _)) { failed(p.IsValid && p.EditableMetadata ? RefusedNow() : PlaylistMutationFailure.NotSupported); return; }
            Post(p, scope, new PlaylistOp(PlaylistOpKind.UpdateList, Patch: new PlaylistListPatch(ClearPicture: true)), retry409: true,
                 ok: ok, failed: failed, refreshRows: false);
        }

        // ── recommendations (W10): extend, add ────────────────────────────────────────────────────────────────────

        static readonly Dictionary<int, HashSet<string>> s_skip = new();
        static Scope? s_skipScope;

        /// <summary>Ask the extender for <see cref="RecBatch"/> tracks that are neither members nor already offered, and land
        /// them on <c>Edges.PlaylistRecs</c>. The relation's fetch marks carry loading / failed.</summary>
        public static void Extend(Playlist p)
        {
            var scope = Entities.Current;
            var recs = scope.Edges.PlaylistRecs;
            if (!p.IsValid || IsLocal(p) || !CanWrite(out _, out _)) return;
            if (!ReferenceEquals(s_skipScope, scope)) { s_skip.Clear(); s_skipScope = scope; }
            if (!s_skip.TryGetValue(p.Slot, out var skip)) s_skip[p.Slot] = skip = new HashSet<string>(StringComparer.Ordinal);
            // The extender answers TRACKS only ("recommendedTracks", Spotify.Decode.Playlist.cs §3), so an episode
            // member (plan §3.1: its slot indexes Current.Episodes, not Current.Tracks) is skipped here — reading it
            // as a Track would read some UNRELATED track row into the skip set.
            var trackEdges = p.TrackEdges;
            var trackSlots = p.TrackSlots;
            for (int i = 0; i < trackSlots.Length; i++)
                if (i >= trackEdges.Length || trackEdges[i].Kind != PlaylistItemKind.Episode) AddSkip(skip, trackSlots[i]);
            foreach (int t in p.RecommendationSlots) AddSkip(skip, t);
            var skipIds = new List<string>(skip);
            string uri = p.Uri.Text;
            recs.MarkAsked(p.Slot, 0);
            if (!Net.Run(() =>
                {
                    Api.Result r = Api.PlaylistExtend(uri, skipIds, RecBatch, CancellationToken.None);
                    var uris = new List<string>(RecBatch);
                    Staging? staging = null;
                    if (r.Ok && r.Body.Length > 0)
                    {
                        staging = Staging.Rent();
                        staging.Epoch = scope.Epoch;
                        staging.Authority = Authority.Thin;
                        Decode.PlaylistExtender(r.Bytes, staging, uris);
                    }
                    int status = r.Status;
                    Post(() => Extended(scope, p, staging, uris, status));
                }))
                recs.MarkFailed(p.Slot, 0, 0);

            static void AddSkip(HashSet<string> skip, int trackSlot)
            {
                if (trackSlot <= Table.None) return;
                var id = new Track(trackSlot).Id;
                if (id.Provider == EntityProvider.Spotify) skip.Add(new string(EntityUri.IdOf(id.Text.AsSpan())));
            }
        }

        static void Extended(Scope scope, Playlist p, Staging? staging, List<string> uris, int status)
        {
            if (!ReferenceEquals(scope, Entities.Current)) { if (staging is not null) Staging.Return(staging); return; }
            if (staging is null) { scope.Edges.PlaylistRecs.MarkFailed(p.Slot, 0, status); Entities.Publish(); return; }
            Entities.Commit(staging);
            Staging.Return(staging);
            var slots = new int[uris.Count];
            for (int i = 0; i < uris.Count; i++) slots[i] = scope.Tracks.Slot(uris[i].AsSpan());
            scope.Edges.PlaylistRecs.MarkAnswered(p.Slot);
            p.ApplyRecommendations(slots);
            Entities.Publish();
        }

        /// <summary>The rec row's [+]: an add (sent as ADD add_last with a client item id); the row appears in the list
        /// now and the card leaves the batch once the action is written down (the batch refills when it empties — the
        /// section's own effect). Recommendations themselves need a connection; the add does not.</summary>
        public static void AddRecommendation(Playlist p, Track track, Action<bool>? settled)
        {
            if (!p.IsValid || !track.IsValid || !p.Editable || !CanEdit(out var scope, out _))
            { settled?.Invoke(false); Fail(PlaylistMutationFailure.NotSupported, PlaylistEditVerb.Add); return; }
            int trackSlot = track.Slot;
            AddMembers(p, scope, [track], null, null, ok =>
            {
                settled?.Invoke(ok);
                if (!ok || !ReferenceEquals(scope, Entities.Current)) return;
                var recs = scope.Edges.PlaylistRecs.Targets(p.Slot).ToArray();
                p.ApplyRecommendations(Array.FindAll(recs, s => s != trackSlot));
                Entities.Publish();
            });
        }

        // ── deposits at a slot, and the cross-playlist move ───────────────────────────────────────────────────────

        /// <summary>Add tracks at a PRE-move insertion slot (<paramref name="at"/> null = append): the rows appear now,
        /// pending (§7.3), with a client-minted item id each (a046); then "Added to {name}" and the MRU remember once the
        /// actions are written down. Sent as ONE ADD (Library.PlaylistActions), after the row above the slot when it is
        /// still there, otherwise at the end (§7.7).</summary>
        public static void AddTracks(Playlist p, IReadOnlyList<Track> tracks, int? at, Action<bool>? settled = null, IReadOnlyList<string>? episodes = null)
        {
            if (!p.IsValid || !p.Editable || !CanEdit(out var scope, out _)) { settled?.Invoke(false); Fail(PlaylistMutationFailure.NotSupported, PlaylistEditVerb.Add); return; }
            string name = Entities.Strings.Resolve(p.TitleId), uri = p.Uri.Text;
            AddMembers(p, scope, tracks, at, episodes, ok =>
            {
                settled?.Invoke(ok);
                if (!ok) return;
                Playlist.RememberDeposit(uri);
                Notify.Say(Loc.Format("detail.addedToPlaylist", ("name", name)), InfoBarSeverity.Success);
            });
        }

        /// <summary>The add itself: one action per item, chained (each after the one before it, the first after the row
        /// above <paramref name="at"/>), the optimistic rows on a complete list, and the revert of those rows when the
        /// actions are refused. <paramref name="done"/> hears whether they were written down (UI thread).</summary>
        static void AddMembers(Playlist p, Scope scope, IReadOnlyList<Track> tracks, int? at, IReadOnlyList<string>? episodes, Action<bool> done)
        {
            long now = NowMs();
            var members = new List<PlaylistMember>(tracks.Count);
            var slots = new List<int>(tracks.Count);
            for (int i = 0; i < tracks.Count; i++)
                if (global::Wavee.Playlist.PlaylistItemUriOf(tracks[i]) is { } itemUri)   // a local file: its spotify:local: name (D12)
                {
                    members.Add(new PlaylistMember(itemUri, Api.NewItemId(), now));
                    slots.Add(tracks[i].Slot);
                }
            // A podcast row's episodes (their uris, read by the caller on the UI thread) after the tracks, in drop order.
            if (episodes is not null) foreach (string ep in episodes) { members.Add(new PlaylistMember(ep, Api.NewItemId(), now)); slots.Add(Table.None); }
            if (members.Count == 0)
            {
                done(false);
                Notify.Say(Loc.Get("library.nothingToAdd"), InfoBarSeverity.Informational, dedupeKey: "library.nothing-to-add");
                return;
            }

            var before = Snapshot(p);
            int n = before.Targets.Length;
            int? slot = at is { } a && a < p.TrackSlots.Length ? Math.Max(0, a) : null;
            int insert = slot is { } s0 ? Math.Min(s0, n) : n;
            string? after = slot is { } s1 && s1 > 0 && s1 - 1 < n && !before.Payload[s1 - 1].ItemId.IsEmpty
                ? Entities.Strings.Resolve(before.Payload[s1 - 1].ItemId) : null;

            // The rows appear now, on a list that is held whole (a partial one would show them in the wrong place).
            bool landed = false;
            if (before.State == EdgeState.Complete && !slots.Contains(Table.None))
            {
                var targets = new int[n + members.Count];
                var payload = new PlaylistTrackEdge[n + members.Count];
                before.Targets.AsSpan(0, insert).CopyTo(targets);
                before.Payload.AsSpan(0, insert).CopyTo(payload);
                int addedAt = (int)(now / 1000);
                for (int k = 0; k < members.Count; k++)
                {
                    targets[insert + k] = slots[k];
                    payload[insert + k] = new PlaylistTrackEdge(Entities.Intern(Encoding.UTF8.GetBytes(members[k].ItemId)), addedAt, scope.MeSlot, 0, 0, 0, 0);
                }
                before.Targets.AsSpan(insert).CopyTo(targets.AsSpan(insert + members.Count));
                before.Payload.AsSpan(insert).CopyTo(payload.AsSpan(insert + members.Count));
                LandOptimistic(p, targets, payload, before.State, before.Total + members.Count);
                p.Refold();
                Entities.Publish();
                landed = true;
            }

            string target = TargetOf(p);
            var drafts = new List<ActionDraft>(members.Count);
            foreach (PlaylistMember m in members)
            {
                drafts.Add(new ActionDraft(ActionKind.ListAdd, target, m.Uri, new ActionPayload { ItemId = m.ItemId, Anchor = after, Position = slot }));
                after = m.ItemId;
                slot = null;
            }
            Library.Record(drafts, refusal =>
            {
                if (refusal == OutboxRefusal.None) { done(true); return; }
                if (landed) Restore(scope, p, in before);
                done(false);
                Library.SayRefusal(refusal);
            });
        }

        /// <summary><c>Track.MenuSeams.MoveRows</c>: add to the target, THEN remove from the source — a failed add leaves
        /// the source untouched (Spotify has no cross-playlist move). A default target is "a new playlist": that path
        /// copies (the create seam reports no completion to remove against — see the report).</summary>
        public static void MoveToPlaylist(PlaylistHost host, Actions.Menu.DepositTarget target, IReadOnlyList<Track> tracks)
        {
            var scope = Entities.Current;
            if (!scope.Playlists.TryGetSlot(host.Playlist.Id, out int sourceSlot)) return;
            var source = new Playlist(sourceSlot);
            var rows = host.Rows;
            if (!target.Uri.IsValid)
            {
                var payload = new DragPayload(DragKind.Track, "", "", "", Tracks: [.. tracks]);
                Sidebar.LibraryWrites?.CreatePlaylistWith?.Invoke(payload);
                return;
            }
            var destination = Entities.Playlist(target.Uri);
            AddTracks(destination, tracks, null, ok => { if (ok && ReferenceEquals(scope, Entities.Current)) RemoveRows(source, rows); });
        }

        // ── the online-only /changes runner (collaborative, cover) ─────────────────────────────────────────────────
        //
        // The deferrable edits (rows, name, description) do not come here: they are written down and sent by the outbox's
        // adapter (Library.PlaylistActions), which runs this same read-the-head-then-POST shape.

        /// <summary>API THREAD for the work, UI thread for the verdict: read the head, POST the op, retry ONCE on 409 when
        /// the op is keyed-exact. <paramref name="ok"/> then a membership refresh; <paramref name="failed"/> gets the kind.
        /// <para><paramref name="refreshRows"/> false for an op that moves NO rows and whose own optimistic write the
        /// refresh's answer could contradict (see <see cref="SetCollaborative"/>).</para></summary>
        static void Post(Playlist p, Scope scope, PlaylistOp op, bool retry409, Action? ok, Action<PlaylistMutationFailure> failed,
                         bool refreshRows = true)
        {
            if (!Egress.Admits(p.Uri.Id) || !CanWrite(out _, out string username)) { failed(PlaylistMutationFailure.NotSupported); return; }
            string id = IdOf(p);
            int slot = p.Slot;
            long now = NowMs();
            var net = Net;
            if (net.Run(() =>
                {
                    Span<byte> head = stackalloc byte[Encode.MaxRevisionBytes];
                    int status = 0;
                    for (int attempt = 0; attempt < (retry409 ? 2 : 1); attempt++)
                    {
                        Api.Result read = net.Playlist(id);
                        int length = read.Ok ? Encode.ResultingRevision(read.Bytes, head) : 0;
                        if (length == 0) { status = read.Status; break; }
                        Api.Result r = net.PlaylistChanges(id, Encode.PlaylistChanges(head[..length], [op], username, now, Encode.NewNonce()));
                        status = r.Status;
                        if (r.Ok || status != 409) break;
                    }
                    int final = status;
                    Spotify.Post(() =>
                    {
                        if (final is >= 200 and < 300)
                        {
                            ok?.Invoke();
                            if (refreshRows && ReferenceEquals(scope, Entities.Current)) Entities.RefreshEdge(FetchEdge.PlaylistTracks, slot);
                        }
                        else failed(PlaylistEditErrorKinds.KindOfStatus(final));
                    });
                }))
                return;
            failed(PlaylistMutationFailure.Unknown);
        }

        static void Post(Action work) => Spotify.Post(work);
    }
}
