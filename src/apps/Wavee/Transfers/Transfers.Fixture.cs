// ── Transfers/Transfers.Fixture.cs ───────────────────────────────────────────────────────────────────────────────────
// Transfers.Fixture: the fixture provider, its in-process transport (host fixture.local), its tone generator and its
// fault list
//
// Role: PROVIDER (developer mode / the headless inspector only; plan offline-transfer-engine-implementation.md §13.4)
//
// A fixture file is a WAV: a 44-byte header and 16-bit mono PCM of a sine whose period comes from the file's number (and
// its version, which an `etag@` fault bumps). Its bytes are a pure function of (number, version, length, offset), so the
// handler serves any range without holding the file, and the plan's SHA-256 is computed by streaming the generator once.
// The host `fixture.local` exists only inside the handler: no socket is opened, so Wire.GoOffline does not refuse it and
// the inspector's `networkLeaks` stays 0. It honours Range and If-Range and sends a strong ETag, Last-Modified and
// Accept-Ranges: bytes. CommitAsync re-reads the staged file, checks it is the WAV it generated, and moves it to
// <root>\<name>.
//
// Faults are a comma list, each `kind[@offset][xN][:arg]` (`@` a byte offset such as 4m or 512k, `x` a count, default 1,
// `:` an argument): reset stall short long 500 503 404 403 408 429:s 416 norange etag html badhash badpart:k expire:s
// planfail slow:rate percon:rate rtt:ms connect diskfull sharing corrupt crashcommit. A file's own list (`downloads
// do=add fault=`) is asked first, then the fixture's list for every file (`wavee://diag?cmd=downloads&mode=fault`).
// The rate shapers (slow, percon, rtt) hold for as long as they are listed; every other fault fires its count and is spent.
//
// It asserts nothing: it serves bytes. Nothing outside developer mode or `--inspect` can construct it.

using System.Buffers;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Wavee;

internal static partial class Transfers
{
    /// <summary>The fixture provider (plan §13.4). One process-wide fault book and file table; an instance carries the root.</summary>
    internal sealed class Fixture : ITransferProvider
    {
        public const string ProviderId = "fixture";
        public const string HostName = "fixture.local";
        public const string RootId = "fixture";
        public const string DefaultGroup = "fixture";

        /// <summary>Where the files land.</summary>
        public string RootPath { get; }
        public TransferRoot Root => new(RootId, RootPath, Movable: true);
        public string Id => ProviderId;
        public TransferProviderFacts Facts { get; }

        /// <summary>The last fixture constructed (the inspector's `downloads` verb and the diag link act on it).</summary>
        public static Fixture? Current { get; private set; }

        /// <summary>`crashcommit`: called after the commit moved the file, so the inspector can drop the engine without its
        /// database write (WP-6 wires it). Null: the commit just answers Committed.</summary>
        public static Action? AfterCrashCommit { get; set; }

        /// <summary>UI thread. Refused outside developer mode, the headless host and `--inspect`.</summary>
        public static Fixture Create(string rootPath)
        {
            if (!Platform.Args.Headless && !Platform.Developer.Enabled.Peek() && Array.IndexOf(Environment.GetCommandLineArgs(), "--inspect") < 0)
                throw new InvalidOperationException("the fixture provider runs in developer mode or --inspect only");
            return Current = new Fixture(rootPath);
        }

        Fixture(string rootPath)
        {
            RootPath = rootPath;
            Facts = new TransferProviderFacts
            {
                WireClient = ProviderId,
                Transport = new Handler(),
                TransportIsInProcess = true,
                MaxConnectionsPerHost = 4,
                CountsAgainstQuota = true,
                ResumesAfterRestart = true,
                AllowsUnverified = false,
                WriteFault = s_writeFault,
            };
        }

        // ══ the file table ═══════════════════════════════════════════════════════════════════════════════════════════

        sealed class FileState(int number, long length, int parts)
        {
            public readonly int Number = number;
            public readonly long Length = length;
            public readonly int Parts = parts;
            public int Version;
            public long Served;
        }

        static readonly ConcurrentDictionary<int, FileState> s_files = new();
        static int s_next;

        /// <summary>Requests answered, faults fired and 429s sent since the last <see cref="Clear"/>.</summary>
        public static long Requests => Interlocked.Read(ref s_requests);
        public static long FaultsFired => Interlocked.Read(ref s_faultsFired);
        public static long Throttles => Interlocked.Read(ref s_throttles);
        static long s_requests, s_faultsFired, s_throttles;

        /// <summary>Files the fixture knows (added and not cleared).</summary>
        public static int FileCount => s_files.Count;

        /// <summary>`downloads do=add files= bytes= group= class= parts= fault=`: <paramref name="files"/> new files named
        /// tone-&lt;n&gt;.wav, each with its own fault list. The caller enqueues the requests.</summary>
        public static bool TryAdd(int files, long bytes, string group, TransferClass cls, int parts, string faults,
            out IReadOnlyList<TransferRequest> requests, out string error)
        {
            requests = [];
            if (files < 1) { error = "files= wants 1 or more"; return false; }
            if (bytes < HeaderBytes + 2) { error = "bytes= wants at least 46 (a header and one sample)"; return false; }
            if (parts < 1 || parts > 64 || parts > bytes) { error = "parts= wants 1..64"; return false; }
            if (!TryParseFaults(faults, out List<FaultRule> rules, out error)) return false;
            if (group.Length == 0) group = DefaultGroup;
            var list = new TransferRequest[files];
            for (int i = 0; i < files; i++)
            {
                int n = Interlocked.Increment(ref s_next);
                s_files[n] = new FileState(n, bytes, parts);
                lock (s_gate)
                {
                    if (rules.Count > 0)
                    {
                        var own = new List<FaultRule>(rules.Count);
                        foreach (FaultRule r in rules) own.Add(r.Clone());
                        s_own[n] = own;
                    }
                    else s_own.Remove(n);
                }
                list[i] = new TransferRequest
                {
                    Id = IdOf(n), ProviderId = ProviderId, GroupId = group, GroupLabel = group, RootId = RootId,
                    Label = NameOf(n), LengthHint = bytes, Class = cls,
                    Payload = string.Create(CultureInfo.InvariantCulture, $"{n}|{bytes}|{parts}"),
                };
            }
            requests = list;
            error = "";
            return true;
        }

        /// <summary>`cmd=downloads&amp;mode=fault&amp;kinds=`: the list every file's requests consult after their own.</summary>
        public static bool TrySetFaults(string faults, out string error)
        {
            if (!TryParseFaults(faults, out List<FaultRule> rules, out error)) return false;
            lock (s_gate) { s_global.Clear(); s_global.AddRange(rules); }
            return true;
        }

        /// <summary>`cmd=downloads&amp;mode=clear`: forget every file and fault, delete <paramref name="rootPath"/>.</summary>
        public static void Clear(string rootPath)
        {
            s_files.Clear();
            lock (s_gate) { s_global.Clear(); s_own.Clear(); }
            Interlocked.Exchange(ref s_requests, 0);
            Interlocked.Exchange(ref s_faultsFired, 0);
            Interlocked.Exchange(ref s_throttles, 0);
            if (rootPath.Length > 0 && Directory.Exists(rootPath)) Directory.Delete(rootPath, recursive: true);
        }

        public static TransferId IdOf(int n) => new(string.Create(CultureInfo.InvariantCulture, $"fixture:tone-{n}"));
        public static string NameOf(int n) => string.Create(CultureInfo.InvariantCulture, $"tone-{n}.wav");

        static bool TryNumberOf(TransferId id, out int n)
        {
            n = 0;
            const string prefix = "fixture:tone-";
            string v = id.Value ?? "";
            return v.StartsWith(prefix, StringComparison.Ordinal)
                && int.TryParse(v.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out n);
        }

        static bool TryPayload(TransferRequest request, out FileState file)
        {
            file = null!;
            string[] p = request.Payload.Split('|');
            if (p.Length != 3
                || !int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                || !long.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out long length)
                || !int.TryParse(p[2], NumberStyles.None, CultureInfo.InvariantCulture, out int parts)) return false;
            // A row recovered after a restart: the fixture's table is in memory, the file is a pure function, so rebuild it.
            file = s_files.GetOrAdd(n, _ => new FileState(n, length, parts));
            return file.Length == length;
        }

        // ══ ITransferProvider ════════════════════════════════════════════════════════════════════════════════════════

        public ValueTask<TransferPlan> PlanTransferAsync(TransferRequest request, CancellationToken ct)
        {
            if (!TryPayload(request, out FileState file))
                throw new TransferFaultException(TransferFault.PlanFailed, "fixture: not a fixture request '" + request.Payload + "'");
            if (Take(file.Number, FaultKind.PlanFail) is not null)
                throw new TransferFaultException(TransferFault.PlanFailed, "fixture: planfail");

            int version = Volatile.Read(ref file.Version);
            (string whole, string[] parts) = Digest(file.Number, version, file.Length, file.Parts);
            if (Take(file.Number, FaultKind.BadHash) is not null) whole = Wrong(whole);
            if (file.Parts > 1 && Take(file.Number, FaultKind.BadPart, r => r.Arg >= 1 && r.Arg <= file.Parts) is { } bad)
            {
                parts = (string[])parts.Clone();
                parts[(int)bad.Arg - 1] = Wrong(parts[(int)bad.Arg - 1]);
            }
            DateTimeOffset? expires = Take(file.Number, FaultKind.Expire) is { } exp
                ? DateTimeOffset.UtcNow.AddSeconds(Math.Max(1, exp.Arg)) : null;

            var sources = new SourceUrl[file.Parts];
            long offset = 0;
            for (int i = 0; i < sources.Length; i++)
            {
                long size = PartLength(file.Length, file.Parts, i);
                sources[i] = new SourceUrl
                {
                    Url = UrlOf(file, offset, size, expires),
                    Offset = offset,
                    Length = size,
                    Part = file.Parts > 1 ? Integrity.Sha256(parts[i]) : Integrity.None,
                    ExpiresUtc = expires,
                };
                offset += size;
            }
            return ValueTask.FromResult(new TransferPlan
            {
                Length = file.Length,
                Integrity = Integrity.Sha256(whole),
                Sources = sources,
                Stamp = string.Create(CultureInfo.InvariantCulture, $"v{version}"),
                BinaryBody = true,
            });
        }

        public async ValueTask<CommitResult> CommitAsync(TransferRequest request, StagedFile staged, CancellationToken ct)
        {
            if (!TryPayload(request, out FileState file)) return new CommitResult(CommitOutcome.Rejected, Detail: "not a fixture request");
            if (Take(file.Number, FaultKind.Sharing) is not null) return new CommitResult(CommitOutcome.Busy, Detail: "fixture: sharing");
            if (Take(file.Number, FaultKind.Corrupt) is not null) return new CommitResult(CommitOutcome.Corrupt, Detail: "fixture: corrupt");
            if (!await IsTheToneAsync(staged.Path, file, ct).ConfigureAwait(false))
                return new CommitResult(CommitOutcome.Corrupt, Detail: "fixture: the staged file is not the tone it served");

            string name = NameOf(file.Number);
            try
            {
                Directory.CreateDirectory(RootPath);
                File.Move(staged.Path, Path.Combine(RootPath, name), overwrite: true);
            }
            catch (IOException ex) when (TransferRules.ClassifyHResult(ex.HResult) == TransferFault.Sharing)
            {
                return new CommitResult(CommitOutcome.Busy, Detail: ex.Message);
            }
            if (Take(file.Number, FaultKind.CrashCommit) is not null) AfterCrashCommit?.Invoke();
            return new CommitResult(CommitOutcome.Committed, file.Length, name);
        }

        public ValueTask<bool> IsCommittedAsync(TransferRequest request, CancellationToken ct)
        {
            if (!TryPayload(request, out FileState file)) return ValueTask.FromResult(false);
            var info = new FileInfo(Path.Combine(RootPath, NameOf(file.Number)));
            return ValueTask.FromResult(info.Exists && info.Length == file.Length);
        }

        /// <summary>Re-read the staged file in 1 MiB blocks against the generator (the current version: an `etag@` fault
        /// bumped it, and the plan that followed described the new content).</summary>
        static async ValueTask<bool> IsTheToneAsync(string path, FileState file, CancellationToken ct)
        {
            const int Block = 1 << 20;
            int version = Volatile.Read(ref file.Version);
            byte[] got = ArrayPool<byte>.Shared.Rent(Block), want = ArrayPool<byte>.Shared.Rent(Block);
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.Asynchronous | FileOptions.SequentialScan);
                if (stream.Length != file.Length) return false;
                for (long at = 0; at < file.Length;)
                {
                    int n = (int)Math.Min(Block, file.Length - at);
                    await stream.ReadExactlyAsync(got.AsMemory(0, n), ct).ConfigureAwait(false);
                    Fill(file.Number, version, file.Length, at, want.AsSpan(0, n));
                    if (!got.AsSpan(0, n).SequenceEqual(want.AsSpan(0, n))) return false;
                    at += n;
                }
                return true;
            }
            catch (IOException) { return false; }
            finally
            {
                ArrayPool<byte>.Shared.Return(got);
                ArrayPool<byte>.Shared.Return(want);
            }
        }

        // ══ the tone (pure) ══════════════════════════════════════════════════════════════════════════════════════════

        const int HeaderBytes = 44, SampleRate = 44_100;

        /// <summary>The sine's period in samples: 64..263, from the number and the version.</summary>
        static int PeriodOf(int number, int version) => 64 + (int)(((uint)number * 37u + (uint)version * 11u) % 200u);

        static readonly ConcurrentDictionary<int, short[]> s_periods = new();

        static short[] Wave(int period) => s_periods.GetOrAdd(period, static p =>
        {
            var wave = new short[p];
            for (int s = 0; s < p; s++) wave[s] = (short)Math.Round(Math.Sin(2 * Math.PI * s / p) * 9_830);
            return wave;
        });

        /// <summary>The bytes [<paramref name="offset"/>, offset + dest.Length) of file <paramref name="number"/>.</summary>
        internal static void Fill(int number, int version, long length, long offset, Span<byte> dest)
        {
            int i = 0;
            if (offset < HeaderBytes)
            {
                Span<byte> header = stackalloc byte[HeaderBytes];
                Header(length, header);
                int n = (int)Math.Min(HeaderBytes - offset, dest.Length);
                header.Slice((int)offset, n).CopyTo(dest);
                i = n;
            }
            short[] wave = Wave(PeriodOf(number, version));
            int period = wave.Length;
            long pcm = offset + i - HeaderBytes;
            long sample = pcm >> 1;
            int phase = (int)(sample % period);
            bool high = (pcm & 1) != 0;
            for (; i < dest.Length; i++)
            {
                ushort v = (ushort)wave[phase];
                if (high)
                {
                    dest[i] = (byte)(v >> 8);
                    if (++phase == period) phase = 0;
                }
                else dest[i] = (byte)v;
                high = !high;
            }
        }

        static void Header(long length, Span<byte> h)
        {
            uint riff = (uint)Math.Min(uint.MaxValue, length - 8), data = (uint)Math.Min(uint.MaxValue, length - HeaderBytes);
            "RIFF"u8.CopyTo(h);
            BitConverter.TryWriteBytes(h[4..], riff);
            "WAVEfmt "u8.CopyTo(h[8..]);
            BitConverter.TryWriteBytes(h[16..], 16u);                 // fmt chunk size
            BitConverter.TryWriteBytes(h[20..], (ushort)1);           // PCM
            BitConverter.TryWriteBytes(h[22..], (ushort)1);           // mono
            BitConverter.TryWriteBytes(h[24..], (uint)SampleRate);
            BitConverter.TryWriteBytes(h[28..], (uint)SampleRate * 2);
            BitConverter.TryWriteBytes(h[32..], (ushort)2);           // block align
            BitConverter.TryWriteBytes(h[34..], (ushort)16);          // bits
            "data"u8.CopyTo(h[36..]);
            BitConverter.TryWriteBytes(h[40..], data);
        }

        static long PartLength(long length, int parts, int index)
        {
            long each = length / parts;
            return index == parts - 1 ? length - each * (parts - 1) : each;
        }

        static readonly ConcurrentDictionary<(int, int, long, int), (string, string[])> s_digests = new();

        /// <summary>The whole file's SHA-256 and each part's, by streaming the generator once. Cached.</summary>
        static (string Whole, string[] Parts) Digest(int number, int version, long length, int parts)
            => s_digests.GetOrAdd((number, version, length, parts), static key =>
            {
                (int number, int version, long length, int parts) = key;
                const int Block = 1 << 20;
                byte[] buffer = ArrayPool<byte>.Shared.Rent(Block);
                try
                {
                    using var whole = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                    var partHex = new string[parts];
                    long at = 0;
                    for (int p = 0; p < parts; p++)
                    {
                        using var part = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                        long end = at + PartLength(length, parts, p);
                        while (at < end)
                        {
                            int n = (int)Math.Min(Block, end - at);
                            Span<byte> span = buffer.AsSpan(0, n);
                            Fill(number, version, length, at, span);
                            whole.AppendData(span);
                            part.AppendData(span);
                            at += n;
                        }
                        partHex[p] = Convert.ToHexStringLower(part.GetHashAndReset());
                    }
                    return (Convert.ToHexStringLower(whole.GetHashAndReset()), partHex);
                }
                finally { ArrayPool<byte>.Shared.Return(buffer); }
            });

        /// <summary>A digest that is not this one (its first hex digit turned).</summary>
        static string Wrong(string hex) => (hex[0] == '0' ? '1' : '0') + hex[1..];

        static string ETagOf(FileState file, int version, long from)
            => string.Create(CultureInfo.InvariantCulture, $"\"tone-{file.Number}-{file.Length}-v{version}-{from}\"");

        static DateTimeOffset LastModifiedOf(int version) => new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero).AddHours(version);

        static Uri UrlOf(FileState file, long from, long size, DateTimeOffset? expires)
        {
            var url = new StringBuilder("https://").Append(HostName).Append('/').Append(NameOf(file.Number))
                .Append("?len=").Append(file.Length.ToString(CultureInfo.InvariantCulture));
            if (file.Parts > 1)
                url.Append("&from=").Append(from.ToString(CultureInfo.InvariantCulture)).Append("&size=").Append(size.ToString(CultureInfo.InvariantCulture));
            if (expires is { } e) url.Append("&exp=").Append(e.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture));
            return new Uri(url.ToString());
        }

        // ══ faults ═══════════════════════════════════════════════════════════════════════════════════════════════════

        internal enum FaultKind : byte
        {
            Reset, Stall, Short, Long, Status, Throttle, RangeNotSatisfiable, NoRange, ETag, Html, BadHash, BadPart, Expire,
            PlanFail, Slow, PerCon, Rtt, Connect, DiskFull, Sharing, Corrupt, CrashCommit,
        }

        /// <summary>One parsed fault. <see cref="At"/>: the byte offset (`@`), -1 when none. <see cref="Arg"/>: the status, the
        /// Retry-After seconds, the part, the expiry seconds, the rate (bytes per second) or the delay (ms).</summary>
        internal sealed class FaultRule(FaultKind kind, long at, int remaining, long arg, string text)
        {
            public readonly FaultKind Kind = kind;
            public readonly long At = at;
            public int Remaining = remaining;
            public readonly long Arg = arg;
            public readonly string Text = text;
            public bool Holds => Kind is FaultKind.Slow or FaultKind.PerCon or FaultKind.Rtt;
            public FaultRule Clone() => new(Kind, At, Remaining, Arg, Text);
        }

        static readonly object s_gate = new();
        static readonly List<FaultRule> s_global = [];
        static readonly Dictionary<int, List<FaultRule>> s_own = [];

        /// <summary>Spend one of the first live rule of <paramref name="kind"/> (the file's own list first, then the fixture's)
        /// that <paramref name="when"/> accepts. Null: none fires.</summary>
        static FaultRule? Take(int file, FaultKind kind, Func<FaultRule, bool>? when = null) => Take(file, kind, when, spend: true);

        /// <summary>The rule <see cref="Take(int, FaultKind, Func{FaultRule, bool}?)"/> would fire, left unspent (an `etag@`
        /// answer arms it; its stream spends it when the served bytes cross the offset).</summary>
        static FaultRule? Armed(int file, FaultKind kind, Func<FaultRule, bool>? when = null) => Take(file, kind, when, spend: false);

        static FaultRule? Take(int file, FaultKind kind, Func<FaultRule, bool>? when, bool spend)
        {
            lock (s_gate)
            {
                FaultRule? hit = Find(s_own.TryGetValue(file, out List<FaultRule>? own) ? own : null, kind, when) ?? Find(s_global, kind, when);
                if (hit is null || !spend) return hit;
                if (!hit.Holds) hit.Remaining--;
                Interlocked.Increment(ref s_faultsFired);
                return hit;
            }

            static FaultRule? Find(List<FaultRule>? rules, FaultKind kind, Func<FaultRule, bool>? when)
            {
                if (rules is null) return null;
                foreach (FaultRule r in rules)
                    if (r.Kind == kind && r.Remaining > 0 && (when is null || when(r))) return r;
                return null;
            }
        }

        /// <summary>A rate shaper or a delay that holds, without spending it.</summary>
        static long Shaper(int file, FaultKind kind)
        {
            lock (s_gate)
            {
                if (s_own.TryGetValue(file, out List<FaultRule>? own))
                    foreach (FaultRule r in own) if (r.Kind == kind) return r.Arg;
                foreach (FaultRule r in s_global) if (r.Kind == kind) return r.Arg;
                return 0;
            }
        }

        /// <summary>Parse a fault list. "" is the empty list. Spaces are ignored (`badhash x2` is `badhashx2`).</summary>
        internal static bool TryParseFaults(string list, out List<FaultRule> rules, out string error)
        {
            rules = [];
            error = "";
            foreach (string raw in list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                string item = raw.Replace(" ", "", StringComparison.Ordinal).ToLowerInvariant();
                int stop = NextMark(item, 0);
                string word = stop < 0 ? item : item[..stop];
                long at = -1; int count = 1; string arg = "";
                for (int i = stop; i >= 0 && i < item.Length;)
                {
                    char mark = item[i];
                    int next = mark == ':' ? item.Length : NextMark(item, i + 1);
                    if (next < 0) next = item.Length;
                    string value = item[(i + 1)..next];
                    switch (mark)
                    {
                        case '@':
                            if (!TryParseBytes(value, out at)) { error = "fault '" + raw + "': @ wants a byte offset (4m, 512k)"; return false; }
                            break;
                        case 'x':
                            if (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out count) || count < 1) { error = "fault '" + raw + "': x wants a count"; return false; }
                            break;
                        default:
                            arg = value;
                            break;
                    }
                    i = next;
                }
                if (!TryRule(word, at, count, arg, raw, out FaultRule? rule, out error)) return false;
                rules.Add(rule!);
            }
            return true;
        }

        /// <summary>The next `@`, `:` or count `x` (an x followed by a digit: `expire` keeps its own x) at or after
        /// <paramref name="from"/>; -1 when none.</summary>
        static int NextMark(string item, int from)
        {
            for (int i = from; i < item.Length; i++)
            {
                char c = item[i];
                if (c is '@' or ':' || (c == 'x' && i + 1 < item.Length && char.IsAsciiDigit(item[i + 1]))) return i;
            }
            return -1;
        }

        static bool TryRule(string word, long at, int count, string arg, string raw, out FaultRule? rule, out string error)
        {
            rule = null;
            error = "";
            long n = 0;
            bool needsAt = false, needsArg = false;
            FaultKind kind;
            switch (word)
            {
                case "reset": kind = FaultKind.Reset; needsAt = true; break;
                case "stall": kind = FaultKind.Stall; needsAt = true; break;
                case "short": kind = FaultKind.Short; needsAt = true; break;
                case "etag": kind = FaultKind.ETag; needsAt = true; break;
                case "diskfull": kind = FaultKind.DiskFull; needsAt = true; break;
                case "long": kind = FaultKind.Long; break;
                case "416": kind = FaultKind.RangeNotSatisfiable; break;
                case "429":
                    kind = FaultKind.Throttle;
                    n = 5;
                    if (arg.Length > 0 && !long.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out n)) { error = "fault '" + raw + "': 429:<seconds>"; return false; }
                    break;
                case "500" or "503" or "404" or "403" or "408":
                    kind = FaultKind.Status;
                    n = long.Parse(word, CultureInfo.InvariantCulture);
                    break;
                case "norange": kind = FaultKind.NoRange; break;
                case "html": kind = FaultKind.Html; break;
                case "badhash": kind = FaultKind.BadHash; break;
                case "badpart":
                    kind = FaultKind.BadPart; needsArg = true;
                    if (!long.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1) { error = "fault '" + raw + "': badpart:<part, from 1>"; return false; }
                    break;
                case "expire":
                    kind = FaultKind.Expire; needsArg = true;
                    if (!long.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1) { error = "fault '" + raw + "': expire:<seconds>"; return false; }
                    break;
                case "planfail": kind = FaultKind.PlanFail; break;
                case "slow" or "percon":
                    kind = word == "slow" ? FaultKind.Slow : FaultKind.PerCon; needsArg = true;
                    if (!TryParseBytes(arg, out n) || n < 1) { error = "fault '" + raw + "': " + word + ":<bytes per second> (256k, 1m)"; return false; }
                    break;
                case "rtt":
                    kind = FaultKind.Rtt; needsArg = true;
                    if (!long.TryParse(arg, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1) { error = "fault '" + raw + "': rtt:<ms>"; return false; }
                    break;
                case "connect": kind = FaultKind.Connect; break;
                case "sharing": kind = FaultKind.Sharing; break;
                case "corrupt": kind = FaultKind.Corrupt; break;
                case "crashcommit": kind = FaultKind.CrashCommit; break;
                default:
                    error = "unknown fault '" + raw + "' (reset@ stall@ short@ etag@ diskfull@ long 416 429:s 500 503 404 403 408 norange html badhash badpart:k expire:s planfail slow:rate percon:rate rtt:ms connect sharing corrupt crashcommit)";
                    return false;
            }
            if (needsAt && at < 0) { error = "fault '" + raw + "' wants @<offset> (" + word + "@4m)"; return false; }
            if (needsArg && arg.Length == 0) { error = "fault '" + raw + "' wants :<arg>"; return false; }
            rule = new FaultRule(kind, at, count, n, raw);
            return true;
        }

        /// <summary>A byte count: digits with an optional binary suffix k, m or g ("4m" is 4 MiB).</summary>
        internal static bool TryParseBytes(string text, out long bytes)
        {
            bytes = 0;
            string t = text.Trim().ToLowerInvariant();
            if (t.Length == 0) return false;
            int shift = t[^1] switch { 'k' => 10, 'm' => 20, 'g' => 30, _ => 0 };
            if (shift > 0) t = t[..^1];
            if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) || !double.IsFinite(v) || v < 0) return false;
            bytes = (long)Math.Round(v * (1L << shift));
            return true;
        }

        // ══ the write seam: diskfull@ ════════════════════════════════════════════════════════════════════════════════

        static readonly Func<TransferId, long, Exception?> s_writeFault = static (id, offset) =>
        {
            if (!TryNumberOf(id, out int n)) return null;
            return Take(n, FaultKind.DiskFull, r => offset >= r.At) is null
                ? null
                : new IOException("fixture: there is not enough space on the disk", unchecked((int)0x80070070));   // ERROR_DISK_FULL
        };

        // ══ the transport ════════════════════════════════════════════════════════════════════════════════════════════

        /// <summary>The bucket every connection shares under `slow:` (the fixture's total rate).</summary>
        static readonly Bucket s_slow = new();

        sealed class Handler : HttpMessageHandler
        {
            protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken ct)
                => SendAsync(request, ct).GetAwaiter().GetResult();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
            {
                Uri? uri = request.RequestUri;
                if (uri is null || !string.Equals(uri.Host, HostName, StringComparison.OrdinalIgnoreCase))
                    throw new HttpRequestException(HttpRequestError.NameResolutionError, "fixture: only " + HostName + " exists here");
                Interlocked.Increment(ref s_requests);

                string path = uri.AbsolutePath.TrimStart('/');
                const string prefix = "tone-", suffix = ".wav";
                if (!path.StartsWith(prefix, StringComparison.Ordinal) || !path.EndsWith(suffix, StringComparison.Ordinal)
                    || !int.TryParse(path.AsSpan(prefix.Length, path.Length - prefix.Length - suffix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                    || !s_files.TryGetValue(number, out FileState? file))
                    return Answer(request, HttpStatusCode.NotFound);

                Query(uri.Query, out long from, out long size, out long expires);
                if (size < 0) { from = 0; size = file.Length; }
                if (from < 0 || from + size > file.Length) return Answer(request, HttpStatusCode.NotFound);

                if (Take(number, FaultKind.Connect) is not null)
                    throw new HttpRequestException(HttpRequestError.ConnectionError, "fixture: connection refused", new SocketException((int)SocketError.ConnectionRefused));
                long rtt = Shaper(number, FaultKind.Rtt);
                if (rtt > 0) await Task.Delay(TimeSpan.FromMilliseconds(rtt), ct).ConfigureAwait(false);
                if (expires > 0 && DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() > expires) return Answer(request, HttpStatusCode.Forbidden);
                if (Take(number, FaultKind.Status) is { } status) return Answer(request, (HttpStatusCode)status.Arg);
                if (Take(number, FaultKind.Throttle) is { } throttle)
                {
                    Interlocked.Increment(ref s_throttles);
                    HttpResponseMessage busy = Answer(request, HttpStatusCode.TooManyRequests);
                    busy.Headers.RetryAfter = new RetryConditionHeaderValue(TimeSpan.FromSeconds(throttle.Arg));
                    return busy;
                }
                if (Take(number, FaultKind.Html) is not null)
                {
                    HttpResponseMessage portal = Answer(request, HttpStatusCode.OK);
                    portal.Content = new StringContent("<!doctype html><html><body>Sign in to use this network</body></html>", Encoding.UTF8, "text/html");
                    return portal;
                }

                int version = Volatile.Read(ref file.Version);
                string etag = ETagOf(file, version, from);
                DateTimeOffset modified = LastModifiedOf(version);

                // The range, pinned by If-Range: a validator that no longer matches gets the whole object (RFC 9110 13.1.5).
                long start = 0, end = size;
                bool ranged = false;
                if (request.Headers.Range is { Unit: "bytes" } range && range.Ranges.Count == 1)
                {
                    RangeItemHeaderValue item = range.Ranges.First();
                    bool pinned = request.Headers.IfRange is not { } ifRange
                        || (ifRange.EntityTag is { } tag ? !tag.IsWeak && tag.Tag == etag : ifRange.Date == modified);
                    if (pinned && item.From is { } f)
                    {
                        ranged = true;
                        start = f;
                        end = item.To is { } to ? Math.Min(to + 1, size) : size;
                    }
                }
                if (ranged)
                {
                    if (Take(number, FaultKind.RangeNotSatisfiable) is not null || start >= size || end <= start)
                    {
                        HttpResponseMessage refused = Answer(request, HttpStatusCode.RequestedRangeNotSatisfiable);
                        refused.Content = new ByteArrayContent([]);
                        refused.Content.Headers.ContentRange = new ContentRangeHeaderValue(size);
                        return refused;
                    }
                    if (Take(number, FaultKind.NoRange) is not null) { ranged = false; start = 0; end = size; }
                }
                long extra = !ranged && Take(number, FaultKind.Long) is not null ? 1_024 : 0;

                // A body cut at an absolute file offset inside what this answer serves: reset, stall or short.
                long absStart = from + start, absEnd = from + end;
                FaultRule? cut = Take(number, FaultKind.Reset, r => r.At > absStart && r.At < absEnd)
                    ?? Take(number, FaultKind.Stall, r => r.At > absStart && r.At < absEnd)
                    ?? Take(number, FaultKind.Short, r => r.At > absStart && r.At < absEnd);
                FaultRule? changes = Armed(number, FaultKind.ETag);

                var body = new ToneStream(file, version, absStart, absEnd, extra, cut, changes,
                    Shaper(number, FaultKind.PerCon), Shaper(number, FaultKind.Slow));
                HttpResponseMessage answer = Answer(request, ranged ? HttpStatusCode.PartialContent : HttpStatusCode.OK);
                answer.Headers.ETag = new EntityTagHeaderValue(etag);
                answer.Headers.AcceptRanges.Add("bytes");
                answer.Content = new StreamContent(body, 64 * 1024);
                answer.Content.Headers.ContentType = new MediaTypeHeaderValue("audio/wav");
                answer.Content.Headers.ContentLength = end - start + extra;
                answer.Content.Headers.LastModified = modified;
                if (ranged) answer.Content.Headers.ContentRange = new ContentRangeHeaderValue(start, end - 1, size);
                return answer;
            }

            static HttpResponseMessage Answer(HttpRequestMessage request, HttpStatusCode status)
                => new(status) { RequestMessage = request, Content = new ByteArrayContent([]) };

            static void Query(string query, out long from, out long size, out long expires)
            {
                from = 0; size = -1; expires = 0;
                foreach (string pair in query.TrimStart('?').Split('&', StringSplitOptions.RemoveEmptyEntries))
                {
                    int eq = pair.IndexOf('=');
                    if (eq < 0 || !long.TryParse(pair.AsSpan(eq + 1), NumberStyles.None, CultureInfo.InvariantCulture, out long v)) continue;
                    switch (pair[..eq])
                    {
                        case "from": from = v; break;
                        case "size": size = v; break;
                        case "exp": expires = v; break;
                    }
                }
            }
        }

        /// <summary>The body of one answer: the tone's bytes [start, end) of the file, then <c>extra</c> zero bytes (`long`),
        /// cut where a fault says, paced by the rate shapers.</summary>
        sealed class ToneStream(FileState file, int version, long start, long end, long extra, FaultRule? cut, FaultRule? changes,
            long perConnection, long total) : Stream
        {
            const int MaxRead = 64 * 1024;
            long _pos = start, _extra = extra;
            readonly Bucket? _perConnection = Make(perConnection);

            static Bucket? Make(long rate)
            {
                if (rate <= 0) return null;
                var bucket = new Bucket();
                bucket.SetRate(rate);
                return bucket;
            }

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            public override int Read(byte[] buffer, int offset, int count)
                => ReadAsync(buffer.AsMemory(offset, count), CancellationToken.None).AsTask().GetAwaiter().GetResult();

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
                => ReadAsync(buffer.AsMemory(offset, count), ct).AsTask();

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            {
                if (buffer.IsEmpty) return 0;
                if (_pos >= end)
                {
                    if (_extra <= 0) return 0;
                    int z = (int)Math.Min(Math.Min(buffer.Length, MaxRead), _extra);
                    buffer.Span[..z].Clear();
                    _extra -= z;
                    return z;
                }
                int n = (int)Math.Min(Math.Min(buffer.Length, MaxRead), end - _pos);
                if (cut is not null)
                {
                    if (_pos >= cut.At)
                    {
                        switch (cut.Kind)
                        {
                            case FaultKind.Reset:
                                throw new IOException("fixture: connection reset", new SocketException((int)SocketError.ConnectionReset));
                            case FaultKind.Stall:
                                await Task.Delay(Timeout.Infinite, ct).ConfigureAwait(false);   // holds the connection until the reader gives up
                                return 0;
                            default:
                                return 0;                                                       // short: Content-Length promised more
                        }
                    }
                    n = (int)Math.Min(n, cut.At - _pos);
                }
                if (total > 0 || _perConnection is not null)
                {
                    long now = Stopwatch.GetTimestamp();
                    if (total > 0) s_slow.SetRate(total);
                    long wait = Math.Max(total > 0 ? s_slow.Reserve(n, now) : 0, _perConnection?.Reserve(n, now) ?? 0);
                    if (wait > 0) await Task.Delay(TimeSpan.FromSeconds(wait / (double)Stopwatch.Frequency), ct).ConfigureAwait(false);
                }
                Fill(file.Number, version, file.Length, _pos, buffer.Span[..n]);
                _pos += n;
                long served = Interlocked.Add(ref file.Served, n);
                if (changes is not null && served >= changes.At)
                {
                    lock (s_gate)
                    {
                        if (changes.Remaining > 0)
                        {
                            changes.Remaining--;
                            Interlocked.Increment(ref file.Version);
                            Interlocked.Increment(ref s_faultsFired);
                        }
                    }
                    changes = null;
                }
                return n;
            }
        }
    }
}
