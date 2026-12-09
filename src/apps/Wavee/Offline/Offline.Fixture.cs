// ── Offline/Offline.Fixture.cs ───────────────────────────────────────────────────────────────────────────────────────
// Offline.Fixture: the fixture offline provider (its catalogue, its local binding, its receipts, its verdicts, its drops)
//
// Role: PROVIDER (developer mode and `--inspect` only; offline-app-behaviour-implementation.md section 14, M4)
//
// It proves the manager's chain without any real service:
//   catalogue    fixture:playlist:<n>  tracks fixture:track:1 .. fixture:track:<n> (so playlist:5 and playlist:12 share five
//                                      renditions: the sharing case)
//                fixture:album:<n>     tracks fixture:track:501 .. fixture:track:500+<n>
//                fixture:episode:<n>   one item, itself
//   lengths      a track is a 16-bit mono 44.1 kHz WAV of 45 s to 4 min; track 6 is 40 MiB (so a progress bar shows); an
//                episode is 5 to 12 min. Pure functions of the item, so a restart plans the same file.
//   bytes        the transfer fixture's tone (Transfers/Transfers.Fixture.cs) served by its in-process host fixture.local:
//                PlanTransferAsync asks that fixture for the plan of file number 1,000,000 + 8 x track (+ quality), so its
//                fault list (`downloads` diag mode=fault) reaches these files too.
//   commit       the verified staged file is renamed to <root>\<acquisition hex>.wav beside a receipt
//                (<hex>.receipt: binding, item, rendition, length). The receipt is how InspectLocal recovers an object
//                committed before the database said Ready, and how it maps an acquisition back to its item.
//   verdicts     `offline do=verdict item= value=ready|renew|revoked|missing|corrupt|unsupported|clear`, per item,
//                kept in <root>\verdicts.tsv so they survive a restart; the grant expires 30 days after the last renewal on
//                the manager's clock (`offline do=clock`).
//   drops        `offline do=drop item= what=transfer|commit n=`: the next n plans of the item throw a transient fault
//                (the engine retries), or the next n commits place the file and lose the answer (Busy: the retry, or a
//                restart's InspectLocal, finds it committed).
//
// Nothing here is service-specific: no licence, no key, no wire protocol. It asserts nothing.

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using FluentGpu.Media;

namespace Wavee;

internal static partial class Offline
{
    internal sealed class Fixture : IOfflineProvider
    {
        public const string ProviderId = "fixture";
        public const string RootId = "offline-fixture";
        const string Category = "offline-fixture";
        const int HeaderBytes = 44, BytesPerSecond = 44_100 * 2;
        const long GrantMs = 30L * 24 * 60 * 60 * 1000;

        /// <summary>Where the committed files, the receipts, the binding and the verdicts live.</summary>
        public string RootPath { get; }
        public string Id => ProviderId;

        /// <summary>The root the transfer engine stages under, so the commit's rename never crosses a volume.</summary>
        public TransferRoot Root => new(RootId, RootPath, Movable: false);

        /// <summary>The last fixture constructed (the inspector's `offline` verb acts on it).</summary>
        public static Fixture? Current { get; private set; }

        /// <summary>Refused outside developer mode and the inspector.</summary>
        public static Fixture Create(string rootPath)
        {
            if (!Platform.Developer.Enabled.Peek() && !Platform.Args.Headless && Array.IndexOf(Environment.GetCommandLineArgs(), "--inspect") < 0)
                throw new InvalidOperationException("the fixture offline provider runs in developer mode or --inspect only");
            return Current = new Fixture(rootPath);
        }

        Fixture(string rootPath)
        {
            RootPath = rootPath;
            Directory.CreateDirectory(rootPath);
            LoadVerdicts();
        }

        // ══ the transfer engine's view ═══════════════════════════════════════════════════════════════════════════════

        Transfers.Fixture? _bytes;

        /// <summary>The transfer fixture that serves the bytes: the one already made (the downloads verb's), or a new one under
        /// &lt;LocalFolder&gt;\Offline\fixture. Null when its own gate refuses (it asks for developer mode or a headless run).</summary>
        Transfers.Fixture? Bytes
        {
            get
            {
                if (_bytes is not null) return _bytes;
                if (Transfers.Fixture.Current is { } made) return _bytes = made;
                try { return _bytes = Transfers.Fixture.Create(Path.Combine(Platform.LocalFolder, "Offline", "fixture")); }
                catch (InvalidOperationException ex)
                {
                    Log.Warn(Category, "the transfer fixture refused: " + ex.Message);
                    return null;
                }
            }
        }

        /// <summary>The transfer fixture's facts under this provider's Wire client: its in-process transport (host
        /// fixture.local, no socket). Without the transfer fixture, no transport: planning then fails with PlanFailed.</summary>
        public TransferProviderFacts TransferFacts => Bytes is { } bytes
            ? bytes.Facts with { WireClient = TransferProviderId(ProviderId), CountsAgainstQuota = true, ResumesAfterRestart = true, WriteFault = null }
            : new TransferProviderFacts { WireClient = TransferProviderId(ProviderId), CountsAgainstQuota = true };

        // ══ binding (local, kept in <root>\binding.tsv) ══════════════════════════════════════════════════════════════

        string BindingPath => Path.Combine(RootPath, "binding.tsv");
        readonly Lock _gate = new();

        public OfflineCapabilities Capabilities(ProviderBinding account)
            => new(Downloads: true, Collections: true, Episodes: true, Qualities: [OfflineQuality.Normal, OfflineQuality.High],
                DefaultQuality: OfflineQuality.Normal, MaxConcurrent: 2, Unavailable: "");

        public LocalBindingStatus RestoreLocalBinding(ProviderProfile profile)
        {
            if (!TryReadBinding(out string account, out long expiry, out bool closed) || closed || account != profile.AccountRef)
                return new LocalBindingStatus(BindingState.None, null, "no local binding");
            return new LocalBindingStatus(NowUtcMs > expiry ? BindingState.NeedsRenewal : BindingState.Ready,
                DateTimeOffset.FromUnixTimeMilliseconds(expiry), "restored");
        }

        public ValueTask<BindingStatus> RenewBindingAsync(ProviderBinding account, CancellationToken ct)
        {
            long expiry = NowUtcMs + GrantMs;
            WriteBinding(account.AccountRef, expiry, closed: false);
            return ValueTask.FromResult(new BindingStatus(BindingState.Ready, DateTimeOffset.FromUnixTimeMilliseconds(expiry), "renewed"));
        }

        public ValueTask CloseLocalBindingAsync(ProviderBinding account, CancellationToken ct)
        {
            if (TryReadBinding(out string held, out long expiry, out _) && held == account.AccountRef) WriteBinding(held, expiry, closed: true);
            return ValueTask.CompletedTask;
        }

        bool TryReadBinding(out string account, out long expiryUtcMs, out bool closed)
        {
            account = ""; expiryUtcMs = 0; closed = false;
            lock (_gate)
            {
                if (!File.Exists(BindingPath)) return false;
                string[] p = File.ReadAllText(BindingPath).Trim().Split('\t');
                if (p.Length != 3 || !long.TryParse(p[1], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out expiryUtcMs)) return false;
                account = p[0];
                closed = p[2] == "closed";
                return true;
            }
        }

        void WriteBinding(string account, long expiryUtcMs, bool closed)
        {
            lock (_gate) WriteAtomically(BindingPath, string.Join('\t', account, expiryUtcMs.ToString(CultureInfo.InvariantCulture), closed ? "closed" : "open"));
        }

        /// <summary>The grant's expiry on the manager's clock; 0 when there is no binding.</summary>
        long GrantExpiryUtcMs => TryReadBinding(out _, out long expiry, out bool closed) && !closed ? expiry : 0;

        // ══ the catalogue ════════════════════════════════════════════════════════════════════════════════════════════

        enum Kind : byte { Track, Episode }

        static bool TryCollection(CollectionKey key, out string kind, out int first, out int count, out Kind itemKind)
        {
            kind = ""; first = 0; count = 0; itemKind = Kind.Track;
            string[] p = (key.Value ?? "").Split(':');
            if (p.Length != 3 || p[0] != "fixture" || !int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out int n) || n < 1) return false;
            switch (p[1])
            {
                case "playlist" when n <= 5_000: kind = "playlist"; first = 1; count = n; return true;
                case "album" when n <= 400: kind = "album"; first = 501; count = n; return true;
                case "episode" when n <= 100_000: kind = "episode"; first = n; count = 1; itemKind = Kind.Episode; return true;
                default: return false;
            }
        }

        /// <summary>fixture:track:&lt;n&gt; or fixture:episode:&lt;n&gt;.</summary>
        static bool TryItem(ItemKey item, out Kind kind, out int number)
        {
            kind = Kind.Track; number = 0;
            string[] p = (item.Value ?? "").Split(':');
            if (p.Length != 3 || p[0] != "fixture" || !int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out number) || number < 1) return false;
            switch (p[1])
            {
                case "track" when number <= 100_000: kind = Kind.Track; return true;
                case "episode" when number <= 100_000: kind = Kind.Episode; return true;
                default: return false;
            }
        }

        static ItemKey ItemOf(Kind kind, int number)
            => new(string.Create(CultureInfo.InvariantCulture, $"fixture:{(kind == Kind.Track ? "track" : "episode")}:{number}"));

        /// <summary>The file's length: a header and whole 16-bit samples. Track 6 is 40 MiB.</summary>
        static long LengthOf(Kind kind, int number)
        {
            if (kind == Kind.Track && number == 6) return 40L << 20;
            int seconds = kind == Kind.Track ? 45 + number * 53 % 196 : 300 + number * 97 % 421;
            return HeaderBytes + (long)seconds * BytesPerSecond;
        }

        static long DurationMsOf(long length) => (length - HeaderBytes) * 1000 / BytesPerSecond;

        /// <summary>The transfer fixture's file number: per item and quality, far above the numbers its `downloads do=add` hands out.</summary>
        static int FileNumberOf(Kind kind, int number, OfflineQuality quality)
            => (kind == Kind.Track ? 1_000_000 : 2_000_000) + number * 8 + (int)quality;

        static OfflineQuality Nearest(OfflineQuality q) => q <= OfflineQuality.Normal ? OfflineQuality.Normal : OfflineQuality.High;

        public ValueTask<CollectionSnapshot> ReadCollectionAsync(ProviderBinding account, CollectionKey collection, CancellationToken ct)
        {
            if (!TryCollection(collection, out string kind, out int first, out int count, out Kind itemKind))
                throw new InvalidOperationException("fixture: no collection '" + collection + "' (fixture:playlist:<n>, fixture:album:<n>, fixture:episode:<n>)");
            var entries = new SnapshotEntry[count];
            for (int i = 0; i < count; i++)
            {
                int n = first + i;
                string title = itemKind == Kind.Track
                    ? string.Create(CultureInfo.InvariantCulture, $"Tone {n}")
                    : string.Create(CultureInfo.InvariantCulture, $"Episode {n}");
                entries[i] = new SnapshotEntry(ItemOf(itemKind, n), title, "Fixture", DurationMsOf(LengthOf(itemKind, n)), ItemOutcome.Available);
            }
            string label = char.ToUpperInvariant(kind[0]) + kind[1..];
            return ValueTask.FromResult(new CollectionSnapshot(collection, "r1", kind,
                string.Create(CultureInfo.InvariantCulture, $"Fixture {kind} {collection.Value[(collection.Value.LastIndexOf(':') + 1)..]}"),
                label + " · fixture", entries));
        }

        public ValueTask<RenditionPlan> PlanAsync(ProviderBinding account, CollectionKey collection, ItemKey item, OfflineQuality quality, CancellationToken ct)
        {
            if (!TryItem(item, out Kind kind, out int number))
                return ValueTask.FromResult(new RenditionPlan(item, "", quality, "", -1, ItemOutcome.Unavailable, "fixture: not a fixture item"));
            OfflineQuality q = Nearest(quality);
            return ValueTask.FromResult(new RenditionPlan(item, string.Create(CultureInfo.InvariantCulture, $"{item.Value}#q{(int)q}"), q, "wav",
                LengthOf(kind, number)));
        }

        // ══ transfer ═════════════════════════════════════════════════════════════════════════════════════════════════

        public async ValueTask<TransferPlan> PlanTransferAsync(AcquisitionRequest request, CancellationToken ct)
        {
            ItemKey item = request.Plan.Item;
            if (!TryItem(item, out Kind kind, out int number))
                throw new TransferFaultException(TransferFault.PlanFailed, "fixture: not a fixture item '" + item + "'");
            if (TakeDrop(item, commit: false))
                throw new TransferFaultException(TransferFault.Reset, "fixture: transfer dropped");
            if (Bytes is not { } bytes)
                throw new TransferFaultException(TransferFault.PlanFailed, "fixture: the transfer fixture is not available (developer mode or a headless run)");
            long length = LengthOf(kind, number);
            var tone = new TransferRequest
            {
                Id = request.Id.AsTransfer, ProviderId = Transfers.Fixture.ProviderId, GroupId = Transfers.Fixture.DefaultGroup,
                RootId = Transfers.Fixture.RootId, Label = item.Value, LengthHint = length,
                Payload = string.Create(CultureInfo.InvariantCulture, $"{FileNumberOf(kind, number, request.Plan.Quality)}|{length}|1"),
            };
            return await bytes.PlanTransferAsync(tone, ct).ConfigureAwait(false);
        }

        public async ValueTask<CommitResult> CommitAsync(AcquisitionRequest request, StagedFile staged, CancellationToken ct)
        {
            if (!TryItem(request.Plan.Item, out Kind kind, out int number)) return new CommitResult(CommitOutcome.Rejected, Detail: "fixture: not a fixture item");
            long length = LengthOf(kind, number);
            string final = MediaPath(request.Id), receipt = ReceiptPath(request.Id);

            // A second call after a lost answer: the file is already ours.
            if (!File.Exists(staged.Path))
            {
                return ReadReceipt(request.Id) is { } held && held.Length == length && new FileInfo(final) is { Exists: true } f && f.Length == length
                    ? new CommitResult(CommitOutcome.Committed, length, "", "fixture: already committed")
                    : new CommitResult(CommitOutcome.Corrupt, Detail: "fixture: the staged file is gone and nothing was committed");
            }
            if (staged.Length != length || !await IsWaveAsync(staged.Path, ct).ConfigureAwait(false))
                return new CommitResult(CommitOutcome.Corrupt, Detail: "fixture: not the tone it planned");

            try
            {
                Directory.CreateDirectory(RootPath);
                File.Move(staged.Path, final, overwrite: true);
            }
            catch (IOException ex) when (TransferRules.ClassifyHResult(ex.HResult) == TransferFault.Sharing)
            {
                return new CommitResult(CommitOutcome.Busy, Detail: ex.Message);
            }
            WriteAtomically(receipt, string.Join('\t', "r1", request.Binding.Id, request.Plan.Item.Value, request.Plan.RenditionKey,
                length.ToString(CultureInfo.InvariantCulture)));
            s_receipts.TryRemove(request.Id.Value, out _);
            if (TakeDrop(request.Plan.Item, commit: true))
            {
                Log.Info(Category, $"commit {request.Id}: placed, answer dropped");
                return new CommitResult(CommitOutcome.Busy, Detail: "fixture: the commit's answer was dropped");
            }
            return new CommitResult(CommitOutcome.Committed, length, "");
        }

        public ValueTask<CommitResult> AcquireManagedAsync(AcquisitionRequest request, ITransferTicket ticket, CancellationToken ct)
            => throw new NotSupportedException("the fixture plans Wavee-managed transfers only");

        static async ValueTask<bool> IsWaveAsync(string path, CancellationToken ct)
        {
            var head = new byte[12];
            try
            {
                await using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.Asynchronous);
                await stream.ReadExactlyAsync(head, ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException) { return false; }
            return head.AsSpan(0, 4).SequenceEqual("RIFF"u8) && head.AsSpan(8, 4).SequenceEqual("WAVE"u8);
        }

        // ══ local: receipts, verdicts, open, remove ══════════════════════════════════════════════════════════════════

        sealed record Receipt(Guid BindingId, ItemKey Item, string RenditionKey, long Length);

        static readonly ConcurrentDictionary<string, Receipt?> s_receipts = new(StringComparer.Ordinal);

        string MediaPath(AcquisitionId id) => Path.Combine(RootPath, id.Hex + ".wav");
        string ReceiptPath(AcquisitionId id) => Path.Combine(RootPath, id.Hex + ".receipt");

        Receipt? ReadReceipt(AcquisitionId id)
        {
            if (!id.IsValid || id.Hex.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            if (s_receipts.TryGetValue(id.Value, out Receipt? cached) && cached is not null) return cached;
            Receipt? receipt = null;
            try
            {
                string path = ReceiptPath(id);
                if (File.Exists(path))
                {
                    string[] p = File.ReadAllText(path).Trim().Split('\t');
                    if (p.Length == 5 && p[0] == "r1" && Guid.TryParse(p[1], out Guid binding)
                        && long.TryParse(p[4], NumberStyles.None, CultureInfo.InvariantCulture, out long length))
                        receipt = new Receipt(binding, new ItemKey(p[2]), p[3], length);
                }
            }
            catch (IOException) { return null; }
            if (receipt is not null) s_receipts[id.Value] = receipt;
            return receipt;
        }

        public LocalAssetStatus InspectLocal(ProviderBinding account, AcquisitionId id)
        {
            if (ReadReceipt(id) is not { } receipt) return new LocalAssetStatus(LocalVerdict.None, 0, "no receipt");
            if (receipt.BindingId != account.BindingId) return new LocalAssetStatus(LocalVerdict.Revoked, 0, "another binding's object");
            var file = new FileInfo(MediaPath(id));
            if (!file.Exists) return new LocalAssetStatus(LocalVerdict.Missing, 0, "file missing");
            if (file.Length != receipt.Length) return new LocalAssetStatus(LocalVerdict.Corrupt, file.Length, "length differs from the receipt");
            if (VerdictOf(receipt.Item) is { } forced && forced != LocalVerdict.Ready) return new LocalAssetStatus(forced, file.Length, "fixture verdict");
            long expiry = GrantExpiryUtcMs;
            if (expiry == 0) return new LocalAssetStatus(LocalVerdict.Revoked, file.Length, "no local binding");
            if (NowUtcMs > expiry) return new LocalAssetStatus(LocalVerdict.NeedsRenewal, file.Length, "grant expired");
            return new LocalAssetStatus(LocalVerdict.Ready, file.Length, "");
        }

        public LocalOpenResult OpenLocal(ProviderBinding account, AcquisitionId id, CancellationToken ct)
        {
            LocalAssetStatus status = InspectLocal(account, id);
            if (!status.IsReady) return LocalOpenResult.Refused(status.Verdict == LocalVerdict.None ? LocalVerdict.Missing : status.Verdict, status.Detail);
            return new LocalOpenResult(LocalVerdict.Ready, new FileByteSource(MediaPath(id)), "wav", status.StoredBytes, "");
        }

        public ValueTask RemoveLocalAsync(AcquisitionId id, CancellationToken ct)
        {
            if (!id.IsValid || id.Hex.AsSpan().IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return ValueTask.CompletedTask;
            File.Delete(MediaPath(id));                                       // no file: nothing to do (idempotent)
            File.Delete(ReceiptPath(id));
            s_receipts.TryRemove(id.Value, out _);
            return ValueTask.CompletedTask;
        }

        // ── the verdicts (`offline do=verdict`) ──────────────────────────────────────────────────────────────────────

        static readonly ConcurrentDictionary<string, LocalVerdict> s_verdicts = new(StringComparer.Ordinal);

        string VerdictsPath => Path.Combine(RootPath, "verdicts.tsv");

        static LocalVerdict? VerdictOf(ItemKey item) => s_verdicts.TryGetValue(item.Value, out LocalVerdict v) ? v : null;

        /// <summary>`item=5` is fixture:track:5; a full key (fixture:episode:3) is taken as is.</summary>
        public static ItemKey ResolveItem(string text)
            => int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? ItemOf(Kind.Track, n) : new ItemKey(text);

        public static bool IsItem(ItemKey item) => TryItem(item, out _, out _);

        /// <summary>Set (or with null, clear) the verdict every InspectLocal of <paramref name="item"/> answers. Kept in
        /// verdicts.tsv.</summary>
        public void SetVerdict(ItemKey item, LocalVerdict? verdict)
        {
            if (verdict is { } v) s_verdicts[item.Value] = v;
            else s_verdicts.TryRemove(item.Value, out _);
            var text = new StringBuilder();
            foreach (KeyValuePair<string, LocalVerdict> pair in s_verdicts.OrderBy(static p => p.Key, StringComparer.Ordinal))
                text.Append(pair.Key).Append('\t').Append(pair.Value.ToString()).Append('\n');
            lock (_gate) WriteAtomically(VerdictsPath, text.ToString());
        }

        public static IReadOnlyList<KeyValuePair<string, LocalVerdict>> Verdicts => [.. s_verdicts.OrderBy(static p => p.Key, StringComparer.Ordinal)];

        void LoadVerdicts()
        {
            s_verdicts.Clear();
            if (!File.Exists(VerdictsPath)) return;
            foreach (string line in File.ReadAllLines(VerdictsPath))
            {
                string[] p = line.Split('\t');
                if (p.Length == 2 && Enum.TryParse(p[1], out LocalVerdict v)) s_verdicts[p[0]] = v;
            }
        }

        // ── the drops (`offline do=drop`) ────────────────────────────────────────────────────────────────────────────

        static readonly ConcurrentDictionary<string, (int Transfers, int Commits)> s_drops = new(StringComparer.Ordinal);

        /// <summary>Drop the next <paramref name="count"/> transfers (plans) or commits of <paramref name="item"/>.</summary>
        public static void Drop(ItemKey item, bool commit, int count)
            => s_drops.AddOrUpdate(item.Value, _ => commit ? (0, count) : (count, 0),
                (_, d) => commit ? (d.Transfers, d.Commits + count) : (d.Transfers + count, d.Commits));

        public static IReadOnlyList<KeyValuePair<string, (int Transfers, int Commits)>> Drops
            => [.. s_drops.Where(static p => p.Value.Transfers > 0 || p.Value.Commits > 0).OrderBy(static p => p.Key, StringComparer.Ordinal)];

        static bool TakeDrop(ItemKey item, bool commit)
        {
            while (s_drops.TryGetValue(item.Value, out var d))
            {
                if ((commit ? d.Commits : d.Transfers) <= 0) return false;
                var next = commit ? (d.Transfers, d.Commits - 1) : (d.Transfers - 1, d.Commits);
                if (s_drops.TryUpdate(item.Value, next, d)) return true;
            }
            return false;
        }

        /// <summary>Committed objects on disk (the snapshot's figure).</summary>
        public int FilesOnDisk => Directory.Exists(RootPath) ? Directory.GetFiles(RootPath, "*.wav").Length : 0;

        static void WriteAtomically(string path, string text)
        {
            string temp = path + ".tmp";
            File.WriteAllText(temp, text);
            File.Move(temp, path, overwrite: true);
        }
    }
}
