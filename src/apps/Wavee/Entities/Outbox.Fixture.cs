// ── Entities/Outbox.Fixture.cs ───────────────────────────────────────────────────────────────────────────────────────
// OutboxFixture: the fixture IActionProvider (developer mode / the headless inspector only)
//
// Role: PROVIDER (offline-app-behaviour-implementation.md §11.1 `outbox do=replay`, runs V10 and V18, 7.6.1)
//
// A made-up server: library sets, playlists with item identities and revisions, created playlists and folders. It
// applies what it is sent the way a provider's adapter must (repeat-safe by key: a key it has applied answers
// AlreadyApplied and applies nothing), and it can instead:
//   - answer every action with one outcome (`outcome=`): conflict once per key (the rebase sends it again and it applies),
//     every other outcome for as long as it is set;
//   - apply an action and then drop the answer (`drop-response kinds=`): once per key, the run then throws, so the outbox
//     sees no answer and marks the rows Uncertain (V18);
//   - answer ResolveAsync as Applied, NotApplied or Ambiguous (`resolve=`), or truthfully from its state by the per-kind
//     rules of 7.6.1 (the default): set membership; a create by name and time among the playlists no local id is mapped
//     to yet; an add by the song's occurrences against the count recorded when it was sent; rename by the text.
// Its apply log counts the applies per key, so "nothing is sent twice" can be read off it.
//
// With a state path (a real window, V18) its server survives a restart: the state is written to a JSON file after each
// change. It asserts nothing. Nothing outside developer mode or `--inspect` can construct it.

using System.Globalization;
using System.Text.Json;

namespace Wavee;

internal sealed class OutboxFixture : IActionProvider
{
    public const string Id = "fixture";
    /// <summary>The account the inspector's memory outbox runs as.</summary>
    public const string AccountKey = "fixture:inspector";
    /// <summary>A playlist the server has before anything is sent ("Fixture mix", five songs).</summary>
    public const string ExistingList = "fixture:list:existing";
    /// <summary>The liked-songs set.</summary>
    public const string LibrarySet = "fixture:set:tracks";
    public const string RootList = "fixture:rootlist";

    /// <summary>The last fixture constructed (the inspector's `outbox` verb acts on it).</summary>
    public static OutboxFixture? Current { get; private set; }

    /// <summary>Refused outside developer mode and the headless inspector. <paramref name="statePath"/> null: the server
    /// lives in memory only.</summary>
    public static OutboxFixture Create(string? statePath)
    {
        if (!Platform.Args.Headless && !Platform.Developer.Enabled.Peek())
            throw new InvalidOperationException("the fixture action provider runs in developer mode only");
        var f = new OutboxFixture(statePath);
        if (statePath is null || !f.Load()) f.Reset();
        return Current = f;
    }

    OutboxFixture(string? statePath) => _path = statePath;

    public string ProviderId => Id;

    sealed class FxList(string name, long createdAtUtcMs)
    {
        public string Name = name;
        public string? Description;
        public readonly long CreatedAtUtcMs = createdAtUtcMs;
        public int Revision;
        public readonly List<ListItem> Items = [];
    }

    readonly Lock _lock = new();
    readonly string? _path;

    // ── what it answers ──
    ActionOutcome? _answer;
    int _retryAfterMs;
    Resolved? _resolve;
    readonly HashSet<ActionKind> _drop = [];

    // ── the server ──
    readonly Dictionary<string, HashSet<string>> _sets = new(StringComparer.Ordinal);
    readonly Dictionary<string, FxList> _lists = new(StringComparer.Ordinal);
    /// <summary>Created uris whose answer reached Wavee (a local id is mapped to them).</summary>
    readonly HashSet<string> _mapped = new(StringComparer.Ordinal);
    /// <summary>key → applies (1 for every applied key; the log V18 reads).</summary>
    readonly Dictionary<string, int> _applies = new(StringComparer.Ordinal);
    /// <summary>key → the uri a create got.</summary>
    readonly Dictionary<string, string> _assigned = new(StringComparer.Ordinal);
    /// <summary>key → the song's occurrences in the list when the add was sent (the adapter's pre-send record).</summary>
    readonly Dictionary<string, int> _occurrences = new(StringComparer.Ordinal);
    /// <summary>Keys whose answer was dropped once.</summary>
    readonly HashSet<string> _dropped = new(StringComparer.Ordinal);
    /// <summary>Keys answered Conflict once.</summary>
    readonly HashSet<string> _conflicted = new(StringComparer.Ordinal);
    readonly List<string> _journal = [];
    int _seq, _repeats, _refused;

    static long NowMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    // ══ the knobs ════════════════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>Answer every action with <paramref name="outcome"/>; null: apply truthfully.</summary>
    public void SetAnswer(ActionOutcome? outcome, int retryAfterMs = 0)
    {
        lock (_lock) { _answer = outcome; _retryAfterMs = retryAfterMs; }
    }

    /// <summary>Apply these kinds and drop the answer (once per key). Empty: answer everything.</summary>
    public void SetDrop(IEnumerable<ActionKind> kinds)
    {
        lock (_lock) { _drop.Clear(); foreach (ActionKind k in kinds) _drop.Add(k); }
    }

    /// <summary>ResolveAsync answers <paramref name="resolved"/> for every row; null: truthfully.</summary>
    public void SetResolve(Resolved? resolved)
    {
        lock (_lock) _resolve = resolved;
    }

    /// <summary>The server as it starts: "Fixture mix" with five songs, two liked songs, nothing applied.</summary>
    public void Reset()
    {
        lock (_lock)
        {
            _answer = null; _retryAfterMs = 0; _resolve = null; _drop.Clear();
            _sets.Clear(); _lists.Clear(); _mapped.Clear(); _applies.Clear(); _assigned.Clear(); _occurrences.Clear();
            _dropped.Clear(); _conflicted.Clear(); _journal.Clear();
            _seq = 0; _repeats = 0; _refused = 0;
            var mix = new FxList("Fixture mix", NowMs() - 86_400_000);
            for (int i = 1; i <= 5; i++) mix.Items.Add(new ListItem("fx-e" + i.ToString(CultureInfo.InvariantCulture), "fixture:track:" + i.ToString(CultureInfo.InvariantCulture)));
            _lists[ExistingList] = mix;
            _mapped.Add(ExistingList);
            _sets[LibrarySet] = new HashSet<string>(StringComparer.Ordinal) { "fixture:track:1", "fixture:track:2" };
            Save();
        }
    }

    // ══ IActionProvider ══════════════════════════════════════════════════════════════════════════════════════════════

    public ActionSupport Supports(ActionKind kind, string target) => ActionSupport.Deferrable;

    public ValueTask<ActionResult[]> ApplyAsync(ReadOnlyMemory<PendingAction> run, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ReadOnlySpan<PendingAction> actions = run.Span;
        var results = new ActionResult[actions.Length];
        bool drop = false;
        lock (_lock)
        {
            var createdThisRun = new List<string>();
            for (int i = 0; i < actions.Length; i++)
            {
                PendingAction a = actions[i];
                if (_answer is ActionOutcome forced && forced is not (ActionOutcome.Applied or ActionOutcome.AlreadyApplied)
                    && (forced != ActionOutcome.Conflict || _conflicted.Add(a.Key)))
                {
                    _refused++;
                    results[i] = new ActionResult(forced, forced == ActionOutcome.Conflict ? "fixture-rev-" + (++_seq).ToString(CultureInfo.InvariantCulture) : null,
                        null, forced == ActionOutcome.RetryLater ? _retryAfterMs : 0, "fixture: answered " + forced);
                    _journal.Add($"{a.Kind} {a.Target} -> {forced} (forced)");
                    continue;
                }
                results[i] = ApplyOne(a);
                if (results[i].AssignedUri is { } uri && OutboxRules.IsCreate(a.Kind)) createdThisRun.Add(uri);
                if (_drop.Contains(a.Kind) && _dropped.Add(a.Key)) drop = true;
            }
            if (drop)
            {
                // The answer never reached Wavee: nothing it made is mapped to a local id yet.
                foreach (string uri in createdThisRun) _mapped.Remove(uri);
                _journal.Add($"run of {actions.Length}: answer dropped");
            }
            Trim();
            Save();
        }
        if (drop) throw new IOException("fixture: the action was applied and its answer dropped");
        return ValueTask.FromResult(results);
    }

    public ValueTask<ResolveResult[]> ResolveAsync(ReadOnlyMemory<PendingAction> uncertain, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        ReadOnlySpan<PendingAction> actions = uncertain.Span;
        var results = new ResolveResult[actions.Length];
        lock (_lock)
        {
            for (int i = 0; i < actions.Length; i++)
            {
                PendingAction a = actions[i];
                if (_resolve is Resolved forced)
                {
                    string? uri = null;
                    if (forced == Resolved.Applied && OutboxRules.IsCreate(a.Kind) && _assigned.TryGetValue(a.Key, out string? made))
                    {
                        uri = made;
                        _mapped.Add(made);
                    }
                    results[i] = new ResolveResult(forced, uri, null);
                }
                else results[i] = Truth(a);
                _journal.Add($"resolve {a.Kind} {a.Target} -> {results[i].State}");
            }
            Trim();
            Save();
        }
        return ValueTask.FromResult(results);
    }

    // ══ the server's rules ═══════════════════════════════════════════════════════════════════════════════════════════

    ActionResult ApplyOne(PendingAction a)
    {
        if (_applies.ContainsKey(a.Key))
        {
            // Repeat-safe: the same key is never applied twice.
            _repeats++;
            _journal.Add($"{a.Kind} {a.Target} -> AlreadyApplied (key seen)");
            return new ActionResult(ActionOutcome.AlreadyApplied, null, _assigned.GetValueOrDefault(a.Key), 0, null);
        }
        ActionPayload p = a.Read();
        ActionResult result;
        switch (a.Kind)
        {
            case ActionKind.LibraryAdd or ActionKind.LibraryRemove or ActionKind.PinAdd or ActionKind.PinRemove or ActionKind.RootAdd or ActionKind.RootRemove:
            {
                if (!_sets.TryGetValue(a.Target, out HashSet<string>? set)) _sets[a.Target] = set = new(StringComparer.Ordinal);
                bool changed = OutboxRules.IsSetAdd(a.Kind) ? set.Add(a.Subject ?? "") : set.Remove(a.Subject ?? "");
                result = ActionResult.Of(changed ? ActionOutcome.Applied : ActionOutcome.AlreadyApplied);
                break;
            }
            case ActionKind.ListCreate or ActionKind.FolderCreate:
            {
                string uri = (a.Kind == ActionKind.ListCreate ? "fixture:list:" : "fixture:folder:") + (++_seq).ToString(CultureInfo.InvariantCulture);
                _lists[uri] = new FxList(p.Name ?? "", NowMs());
                _assigned[a.Key] = uri;
                _mapped.Add(uri);
                result = new ActionResult(ActionOutcome.Applied, "fixture-rev-0", uri, 0, null);
                break;
            }
            case ActionKind.ListAdd:
            {
                if (!_lists.TryGetValue(a.Target, out FxList? list)) { result = ActionResult.Of(ActionOutcome.Gone, "no such playlist"); break; }
                string song = a.Subject ?? "";
                _occurrences[a.Key] = Occurrences(list, song);
                int at = list.Items.Count;
                if (p.Anchor is not null) { int ai = IndexOf(list, p.Anchor); if (ai >= 0) at = ai + 1; }
                else if (p.Position is int pos && pos >= 0 && pos <= list.Items.Count) at = pos;
                for (int c = 0; c < p.CountOrOne; c++) list.Items.Insert(at + c, new ListItem("fx" + (++_seq).ToString(CultureInfo.InvariantCulture), song));
                result = new ActionResult(ActionOutcome.Applied, Bump(list), null, 0, null);
                break;
            }
            case ActionKind.ListRemove:
            {
                if (!_lists.TryGetValue(a.Target, out FxList? list)) { result = ActionResult.Of(ActionOutcome.Gone, "no such playlist"); break; }
                int i = p.ItemId is not null ? IndexOf(list, p.ItemId) : list.Items.FindIndex(x => x.Uri == a.Subject);
                if (i < 0) { result = ActionResult.Of(ActionOutcome.Gone, "no such item"); break; }
                list.Items.RemoveAt(i);
                result = new ActionResult(ActionOutcome.Applied, Bump(list), null, 0, null);
                break;
            }
            case ActionKind.ListMove:
            {
                if (!_lists.TryGetValue(a.Target, out FxList? list)) { result = ActionResult.Of(ActionOutcome.Gone, "no such playlist"); break; }
                int i = p.ItemId is not null ? IndexOf(list, p.ItemId) : -1;
                if (i < 0) { result = ActionResult.Of(ActionOutcome.AlreadyApplied, "item gone: move dropped"); break; }
                ListItem item = list.Items[i];
                list.Items.RemoveAt(i);
                int to = list.Items.Count;
                if (p.Anchor is not null) { int ai = IndexOf(list, p.Anchor); if (ai >= 0) to = ai + 1; }
                else if (p.To is int t && t >= 0 && t <= list.Items.Count) to = t;
                list.Items.Insert(to, item);
                result = new ActionResult(ActionOutcome.Applied, Bump(list), null, 0, null);
                break;
            }
            case ActionKind.ListRename or ActionKind.ListDescribe or ActionKind.FolderRename:
            {
                if (!_lists.TryGetValue(a.Target, out FxList? list)) { result = ActionResult.Of(ActionOutcome.Gone, "no such playlist"); break; }
                if (a.Kind == ActionKind.ListDescribe) list.Description = p.Name; else list.Name = p.Name ?? list.Name;
                result = new ActionResult(ActionOutcome.Applied, Bump(list), null, 0, null);
                break;
            }
            case ActionKind.FolderRemove:
                result = ActionResult.Of(_lists.Remove(a.Target) ? ActionOutcome.Applied : ActionOutcome.Gone);
                break;
            default:   // RootMove, ShowRate: recorded, nothing to model
                result = ActionResult.Of(ActionOutcome.Applied);
                break;
        }
        if (result.Outcome is ActionOutcome.Applied or ActionOutcome.AlreadyApplied) _applies[a.Key] = 1;
        _journal.Add($"{a.Kind} {a.Target}{(a.Subject is null ? "" : " " + a.Subject)} -> {result.Outcome}");
        return result;
    }

    /// <summary>7.6.1, per kind, from the server's state. Reads only.</summary>
    ResolveResult Truth(PendingAction a)
    {
        ActionPayload p = a.Read();
        switch (a.Kind)
        {
            case var k when OutboxRules.IsSetKind(k):
            {
                bool present = _sets.TryGetValue(a.Target, out HashSet<string>? set) && set.Contains(a.Subject ?? "");
                return new ResolveResult(present == OutboxRules.IsSetAdd(k) ? Resolved.Applied : Resolved.NotApplied, null, null);
            }
            case ActionKind.ListCreate or ActionKind.FolderCreate:
            {
                string prefix = a.Kind == ActionKind.ListCreate ? "fixture:list:" : "fixture:folder:";
                string? found = null;
                int n = 0;
                foreach ((string uri, FxList list) in _lists)
                    if (uri.StartsWith(prefix, StringComparison.Ordinal) && !_mapped.Contains(uri) && list.Name == (p.Name ?? "")
                        && list.CreatedAtUtcMs >= a.SentAtUtcMs) { found = uri; n++; }
                if (n == 1) { _mapped.Add(found!); return new ResolveResult(Resolved.Applied, found, null); }
                return new ResolveResult(n == 0 ? Resolved.NotApplied : Resolved.Ambiguous, null, null);
            }
            case ActionKind.ListAdd:
            {
                if (!_lists.TryGetValue(a.Target, out FxList? list) || !_occurrences.TryGetValue(a.Key, out int before))
                    return new ResolveResult(Resolved.NotApplied, null, null);
                int grown = Occurrences(list, a.Subject ?? "") - before;
                Resolved r = grown == p.CountOrOne ? Resolved.Applied : grown == 0 ? Resolved.NotApplied : Resolved.Ambiguous;
                return new ResolveResult(r, null, Rev(list));
            }
            case ActionKind.ListRemove:
            {
                bool gone = !_lists.TryGetValue(a.Target, out FxList? list) || (p.ItemId is not null ? IndexOf(list, p.ItemId) < 0 : !list.Items.Exists(x => x.Uri == a.Subject));
                return new ResolveResult(gone ? Resolved.Applied : Resolved.NotApplied, null, null);
            }
            case ActionKind.ListMove:
            {
                if (!_lists.TryGetValue(a.Target, out FxList? list) || p.ItemId is null) return new ResolveResult(Resolved.Applied, null, null);
                int i = IndexOf(list, p.ItemId);
                bool there = i < 0 || (p.Anchor is not null ? i > 0 && list.Items[i - 1].ItemId == p.Anchor : p.To == i);
                return new ResolveResult(there ? Resolved.Applied : Resolved.NotApplied, null, Rev(list));
            }
            case ActionKind.ListRename or ActionKind.ListDescribe or ActionKind.FolderRename:
            {
                if (!_lists.TryGetValue(a.Target, out FxList? list)) return new ResolveResult(Resolved.Ambiguous, null, null);
                string? now = a.Kind == ActionKind.ListDescribe ? list.Description : list.Name;
                Resolved r = now == p.Name ? Resolved.Applied : now == p.Seen ? Resolved.NotApplied : Resolved.Ambiguous;
                return new ResolveResult(r, null, Rev(list));
            }
            default:
                return new ResolveResult(_applies.ContainsKey(a.Key) ? Resolved.Applied : Resolved.NotApplied, null, null);
        }
    }

    static int Occurrences(FxList list, string song)
    {
        int n = 0;
        foreach (ListItem it in list.Items) if (it.Uri == song) n++;
        return n;
    }

    static int IndexOf(FxList list, string itemId) => list.Items.FindIndex(x => x.ItemId == itemId);

    static string Bump(FxList list) => "fixture-rev-" + (++list.Revision).ToString(CultureInfo.InvariantCulture);

    static string Rev(FxList list) => "fixture-rev-" + list.Revision.ToString(CultureInfo.InvariantCulture);

    void Trim()
    {
        if (_journal.Count > 200) _journal.RemoveRange(0, _journal.Count - 200);
    }

    // ══ the inspector's view ═════════════════════════════════════════════════════════════════════════════════════════

    /// <summary>The server as JSON properties: the knobs, the lists (name, items), the sets, the apply log (applies per
    /// key, repeats refused by key, forced answers) and the journal's last lines.</summary>
    public void Write(Utf8JsonWriter w)
    {
        lock (_lock)
        {
            w.WriteString("answer", _answer?.ToString() ?? "apply");
            w.WriteString("resolve", _resolve?.ToString() ?? "truth");
            w.WriteStartArray("drop");
            foreach (ActionKind k in _drop) w.WriteStringValue(k.ToString());
            w.WriteEndArray();
            w.WriteStartArray("lists");
            foreach ((string uri, FxList list) in _lists)
            {
                w.WriteStartObject();
                w.WriteString("uri", uri);
                w.WriteString("name", list.Name);
                if (list.Description is not null) w.WriteString("description", list.Description);
                w.WriteBoolean("mapped", _mapped.Contains(uri));
                w.WriteNumber("revision", list.Revision);
                w.WriteStartArray("items");
                foreach (ListItem it in list.Items) w.WriteStringValue(it.ItemId + " " + it.Uri);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
            w.WriteStartObject("sets");
            foreach ((string target, HashSet<string> set) in _sets)
            {
                w.WriteStartArray(target);
                foreach (string s in set) w.WriteStringValue(s);
                w.WriteEndArray();
            }
            w.WriteEndObject();
            int max = 0;
            foreach (int n in _applies.Values) max = Math.Max(max, n);
            w.WriteNumber("appliedKeys", _applies.Count);
            w.WriteNumber("maxAppliesPerKey", max);
            w.WriteNumber("repeatsRefusedByKey", _repeats);
            w.WriteNumber("forcedAnswers", _refused);
            w.WriteStartArray("journal");
            for (int i = Math.Max(0, _journal.Count - 30); i < _journal.Count; i++) w.WriteStringValue(_journal[i]);
            w.WriteEndArray();
        }
    }

    /// <summary>How many playlists named <paramref name="name"/> the server holds (V18: "Road trip" exactly once).</summary>
    public int CountNamed(string name)
    {
        lock (_lock)
        {
            int n = 0;
            foreach (FxList list in _lists.Values) if (list.Name == name) n++;
            return n;
        }
    }

    // ══ the state file (a real window: the server survives a restart) ════════════════════════════════════════════════

    void Save()
    {
        if (_path is null) return;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string tmp = _path + ".tmp";
            using (FileStream stream = File.Create(tmp))
            using (var w = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                w.WriteNumber("seq", _seq);
                w.WriteNumber("repeats", _repeats);
                w.WriteStartObject("sets");
                foreach ((string target, HashSet<string> set) in _sets)
                {
                    w.WriteStartArray(target);
                    foreach (string s in set) w.WriteStringValue(s);
                    w.WriteEndArray();
                }
                w.WriteEndObject();
                w.WriteStartObject("lists");
                foreach ((string uri, FxList list) in _lists)
                {
                    w.WriteStartObject(uri);
                    w.WriteString("name", list.Name);
                    if (list.Description is not null) w.WriteString("description", list.Description);
                    w.WriteNumber("createdAt", list.CreatedAtUtcMs);
                    w.WriteNumber("revision", list.Revision);
                    w.WriteStartArray("items");
                    foreach (ListItem it in list.Items) { w.WriteStartArray(); w.WriteStringValue(it.ItemId); w.WriteStringValue(it.Uri); w.WriteEndArray(); }
                    w.WriteEndArray();
                    w.WriteEndObject();
                }
                w.WriteEndObject();
                WriteSet(w, "mapped", _mapped);
                WriteSet(w, "dropped", _dropped);
                WriteSet(w, "conflicted", _conflicted);
                w.WriteStartObject("applies");
                foreach ((string k, int n) in _applies) w.WriteNumber(k, n);
                w.WriteEndObject();
                w.WriteStartObject("assigned");
                foreach ((string k, string uri) in _assigned) w.WriteString(k, uri);
                w.WriteEndObject();
                w.WriteStartObject("occurrences");
                foreach ((string k, int n) in _occurrences) w.WriteNumber(k, n);
                w.WriteEndObject();
                w.WriteEndObject();
            }
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("outbox", "fixture state not written", ex);
        }

        static void WriteSet(Utf8JsonWriter w, string name, HashSet<string> set)
        {
            w.WriteStartArray(name);
            foreach (string s in set) w.WriteStringValue(s);
            w.WriteEndArray();
        }
    }

    bool Load()
    {
        if (_path is null || !File.Exists(_path)) return false;
        try
        {
            using JsonDocument doc = JsonDocument.Parse(File.ReadAllBytes(_path));
            JsonElement root = doc.RootElement;
            lock (_lock)
            {
                _seq = root.GetProperty("seq").GetInt32();
                _repeats = root.GetProperty("repeats").GetInt32();
                foreach (JsonProperty set in root.GetProperty("sets").EnumerateObject())
                {
                    var s = new HashSet<string>(StringComparer.Ordinal);
                    foreach (JsonElement e in set.Value.EnumerateArray()) s.Add(e.GetString() ?? "");
                    _sets[set.Name] = s;
                }
                foreach (JsonProperty l in root.GetProperty("lists").EnumerateObject())
                {
                    var list = new FxList(l.Value.GetProperty("name").GetString() ?? "", l.Value.GetProperty("createdAt").GetInt64())
                    {
                        Revision = l.Value.GetProperty("revision").GetInt32(),
                        Description = l.Value.TryGetProperty("description", out JsonElement d) ? d.GetString() : null,
                    };
                    foreach (JsonElement it in l.Value.GetProperty("items").EnumerateArray())
                        list.Items.Add(new ListItem(it[0].GetString() ?? "", it[1].GetString() ?? ""));
                    _lists[l.Name] = list;
                }
                ReadSet(root, "mapped", _mapped);
                ReadSet(root, "dropped", _dropped);
                ReadSet(root, "conflicted", _conflicted);
                foreach (JsonProperty a in root.GetProperty("applies").EnumerateObject()) _applies[a.Name] = a.Value.GetInt32();
                foreach (JsonProperty a in root.GetProperty("assigned").EnumerateObject()) _assigned[a.Name] = a.Value.GetString() ?? "";
                foreach (JsonProperty a in root.GetProperty("occurrences").EnumerateObject()) _occurrences[a.Name] = a.Value.GetInt32();
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            Log.Warn("outbox", "fixture state unreadable; starting fresh", ex);
            return false;
        }

        static void ReadSet(JsonElement root, string name, HashSet<string> set)
        {
            if (!root.TryGetProperty(name, out JsonElement arr)) return;
            foreach (JsonElement e in arr.EnumerateArray()) set.Add(e.GetString() ?? "");
        }
    }
}
