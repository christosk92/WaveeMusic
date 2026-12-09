// ── Transfers/Transfers.Disk.cs ──────────────────────────────────────────────────────────────────────────────────────
// TransferDisk (staging paths, the marker, the staged file's open / size / rebuild / flush / verify / delete, the local
// ladder, the orphan sweep, the volume probe), VolumeLedger, RootAccount, DiskClaim, DiskAdmit, DiskBook, HashShelf,
// TransferLock, RootMovePhase, RootMoveRecord, RootMoveFile, RootMovePrepare, IRootMoveSink, RootMoveJob, SweepResult,
// RebuildResult
//
// Role: ENGINE, disk half (plan offline-transfer-engine-implementation.md §6.1, §6.2 steps 2-5 and 9-10, §6.5, §8, §9.1
// step 1, §10 `root_moves`)
//
//   scheduler thread   owns the DiskBook: one VolumeLedger per volume, one RootAccount per root. Admission is
//                      TryReserve (the run's step 2); OnSized after the staged file is sized; Commit / Release at the end;
//                      Tick on every scheduler tick re-probes what is due and says when a storage gate flipped.
//   worker (pool)      TransferDisk's static file calls: OpenStaged, PrepareLength, RebuildAsync, Flush, Matches,
//                      DeleteAsync. A worker adds the bytes it writes to its claim's ledger (AddWritten, Interlocked).
//   move job (pool)    RootMoveJob.RunAsync: copy, verify, swap (through the engine's sink), delete.
//
// Nothing here touches the database or a signal: persistence arrives through IRootMoveSink, gates through the book's
// answers. The reserve rule is TransferRules.VolumeFloor (its one home).

using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Wavee;

// ══ staging, the staged file, the ladder, the sweep, the probe (§6) ═════════════════════════════════════════════════

internal static partial class TransferDisk
{
    /// <summary>The engine's log category.</summary>
    public const string LogCategory = "transfers";
    /// <summary>&lt;root&gt;\.staging: always on the root's volume, so a commit is a rename.</summary>
    public const string StagingFolder = ".staging";
    /// <summary>&lt;root&gt;\.wavee-downloads: this folder is Wavee's. Nothing is ever deleted from a root without it.</summary>
    public const string MarkerFile = ".wavee-downloads";
    const string MarkerText = "Wavee downloads v1";
    /// <summary>The marker of the audio cache (ChunkDiskCache): a folder that holds it is not a download root.</summary>
    const string AudioCacheMarker = ".wavee-audio-cache";
    public const string PartExtension = ".part";
    public const string MoveExtension = ".move";
    /// <summary>Reads, writes and hash blocks: 1 MiB.</summary>
    public const int BlockBytes = 1 << 20;
    /// <summary>A staged file younger than this is never an orphan (plan §8.5).</summary>
    public static readonly TimeSpan OrphanGrace = TimeSpan.FromHours(24);

    // ── paths (§6.1) ─────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The first 32 hex characters of SHA-256(transfer id): no illegal character, no path-length surprise and
    /// nothing about the content in the name.</summary>
    public static string Id32(TransferId id)
    {
        Span<byte> digest = stackalloc byte[32];
        SHA256.HashData(Encoding.UTF8.GetBytes(id.Value ?? ""), digest);
        return Convert.ToHexStringLower(digest[..16]);
    }

    public static string StagingDir(string rootPath) => Path.Combine(rootPath, StagingFolder);

    /// <summary>&lt;root&gt;\.staging\&lt;id32&gt;.part</summary>
    public static string StagedPath(string rootPath, TransferId id) => Path.Combine(rootPath, StagingFolder, Id32(id) + PartExtension);

    /// <summary>&lt;root&gt;\.staging\&lt;id32&gt;.move: a cross-volume root move's copy before its rename.</summary>
    public static string MovePath(string rootPath, TransferId id) => Path.Combine(rootPath, StagingFolder, Id32(id) + MoveExtension);

    /// <summary>The volume a path resolves to: "C:\" or "\\server\share\" (always with the trailing separator). A root on
    /// a mounted folder is attributed to the drive letter it hangs under (plan §8.1, open question 6).</summary>
    public static string VolumeOf(string path)
    {
        string root = Path.GetPathRoot(Path.GetFullPath(path)) ?? "";
        return root.Length > 0 && root[^1] != Path.DirectorySeparatorChar ? root + Path.DirectorySeparatorChar : root;
    }

    /// <summary>What the banner and the free tile name: "C:" for "C:\".</summary>
    public static string VolumeName(string volume) => volume.TrimEnd(Path.DirectorySeparatorChar);

    public static bool SameVolume(string a, string b) => string.Equals(VolumeOf(a), VolumeOf(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>A file path under <paramref name="rootPath"/> for a provider's relative <paramref name="relative"/>; null
    /// when it is empty, rooted, or climbs out of the root.</summary>
    public static string? UnderRoot(string rootPath, string relative)
    {
        if (string.IsNullOrEmpty(relative) || Path.IsPathRooted(relative)) return null;
        string root = Path.GetFullPath(rootPath);
        string full = Path.GetFullPath(Path.Combine(root, relative));
        string prefix = Path.EndsInDirectorySeparator(root) ? root : root + Path.DirectorySeparatorChar;
        return full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? full : null;
    }

    /// <summary><paramref name="inner"/> is <paramref name="outer"/> or lies under it.</summary>
    public static bool IsInside(string inner, string outer)
    {
        string a = Path.TrimEndingDirectorySeparator(Path.GetFullPath(inner));
        string b = Path.TrimEndingDirectorySeparator(Path.GetFullPath(outer));
        return a.Equals(b, StringComparison.OrdinalIgnoreCase)
            || a.StartsWith(b + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    // ── the marker (§6.1, §8.4) ──────────────────────────────────────────────────────────────────────────────────────

    public static bool HasMarker(string rootPath) => File.Exists(Path.Combine(rootPath, MarkerFile));

    /// <summary>Movable roots only: create the folder and its marker. False when the folder cannot be made.</summary>
    public static bool EnsureMarker(string rootPath)
    {
        try
        {
            Directory.CreateDirectory(rootPath);
            string marker = Path.Combine(rootPath, MarkerFile);
            if (!File.Exists(marker)) File.WriteAllText(marker, MarkerText);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // ── the staged file (§6.2 steps 3-5, 7, 9) ────────────────────────────────────────────────────────────────────────

    /// <summary>Step 3. Creates .staging when needed. FileShare.Read lets an indexer or a scanner read the file without
    /// our write failing. A sharing violation surfaces as an IOException: run it through <see cref="LadderAsync{T}"/>.</summary>
    public static SafeFileHandle OpenStaged(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return File.OpenHandle(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
    }

    /// <summary>Step 3 on the local ladder.</summary>
    public static ValueTask<SafeFileHandle> OpenStagedAsync(string path, CancellationToken ct)
        => LadderAsync(static p => OpenStaged(p), path, ct);

    /// <summary>Step 4. Returns the resume offset the file supports. Known length: a file of exactly that length keeps
    /// <paramref name="durable"/>; a new, replaced or truncated one is sized to the plan (ERROR_DISK_FULL surfaces here
    /// as an IOException, <see cref="TransferFault.DiskFull"/>) and resumes from 0. Unknown length: no preallocation,
    /// the file is cut to the bytes that are durable. Either way the claim is sized after this: call
    /// <see cref="DiskBook.OnSized"/>.</summary>
    public static long PrepareLength(SafeFileHandle handle, long planLength, long durable)
    {
        long have = RandomAccess.GetLength(handle);
        if (planLength < 0)
        {
            long keep = Math.Clamp(durable, 0, have);
            if (have != keep) RandomAccess.SetLength(handle, keep);
            return keep;
        }
        if (have == planLength) return Math.Clamp(durable, 0, planLength);
        RandomAccess.SetLength(handle, planLength);
        return 0;
    }

    /// <summary>Step 7 and 9: the bytes are on the disk before the number is recorded, never the other way round.</summary>
    public static void Flush(SafeFileHandle handle) => RandomAccess.FlushToDisk(handle);

    /// <summary>A hash of <paramref name="kind"/>; null for <see cref="HashKind.None"/>. SHA-1 and MD5 exist for providers
    /// that publish nothing else (logged as weak by the worker).</summary>
    public static IncrementalHash? NewHash(HashKind kind) => kind switch
    {
        HashKind.Sha256 => IncrementalHash.CreateHash(HashAlgorithmName.SHA256),
        HashKind.Sha1 => IncrementalHash.CreateHash(HashAlgorithmName.SHA1),
        HashKind.Md5 => IncrementalHash.CreateHash(HashAlgorithmName.MD5),
        _ => null,
    };

    /// <summary>The digest so far equals <paramref name="want"/>, compared without allocating. <paramref name="reset"/>:
    /// the hash starts again empty (a finished part, the whole file).</summary>
    public static bool Matches(IncrementalHash hash, in Integrity want, bool reset)
    {
        if (!want.IsSet) return true;
        Span<byte> digest = stackalloc byte[64];
        int n = reset ? hash.GetHashAndReset(digest) : hash.GetCurrentHash(digest);
        Span<char> hex = stackalloc char[128];
        return Convert.TryToHexStringLower(digest[..n], hex, out int written)
            && hex[..written].Equals(want.Hex.AsSpan(), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The digest so far as lower-case hex, for a log line ("the two digests"). Allocates: failures only.</summary>
    public static string HexOf(IncrementalHash hash) => Convert.ToHexStringLower(hash.GetCurrentHash());

    /// <summary>Step 5, a cold resume: read [0, <paramref name="durable"/>) back in 1 MiB blocks into
    /// <paramref name="whole"/> (null: the plan has no whole-file digest) and check every complete part of a source with
    /// <see cref="SourceUrl.Part"/>. The first part that fails cuts the resume offset back to its start and
    /// <paramref name="whole"/> is rebuilt to there (it is reset and read again: the same instance stays the caller's).
    /// The part the offset lands in comes back as a running hash of its bytes so far, so the worker keeps checking it
    /// as it writes. A file shorter than <paramref name="durable"/> resumes from where its bytes end.</summary>
    public static async ValueTask<RebuildResult> RebuildAsync(SafeFileHandle handle, long durable, IncrementalHash? whole,
        IReadOnlyList<SourceUrl> sources, byte[] buffer, CancellationToken ct)
    {
        long pos = 0;
        int si = 0, failed = -1;
        IncrementalHash? part = null;
        int partIndex = -1;
        bool anyPart = false;
        for (int i = 0; i < sources.Count; i++) anyPart |= sources[i].Part.IsSet;
        if (whole is null && !anyPart) return new RebuildResult(durable, -1, null, -1);

        while (pos < durable)
        {
            while (si < sources.Count && sources[si].Length >= 0 && pos >= sources[si].Offset + sources[si].Length) si++;
            SourceUrl? s = si < sources.Count ? sources[si] : null;
            long sEnd = s is { Length: >= 0 } ? s.Offset + s.Length : long.MaxValue;
            bool check = s is not null && s.Part.IsSet;
            if (check && partIndex != si)
            {
                part?.Dispose();
                part = NewHash(s!.Part.Kind);
                partIndex = si;
            }
            int n = (int)Math.Min(buffer.Length, Math.Min(durable, sEnd) - pos);
            int got = await ReadFullyAsync(handle, buffer.AsMemory(0, n), pos, ct).ConfigureAwait(false);
            whole?.AppendData(buffer, 0, got);
            if (check) part!.AppendData(buffer, 0, got);
            pos += got;
            if (got < n) { durable = pos; break; }                                     // the file ends early
            if (check && pos == sEnd)
            {
                if (!Matches(part!, s!.Part, reset: true)) { failed = si; break; }
                part!.Dispose(); part = null; partIndex = -1;
            }
        }

        if (failed < 0) return new RebuildResult(Math.Min(pos, durable), -1, part, partIndex);

        // cut back to the failed part's start: rebuild the whole hash to there, hand back an empty hash of that part
        long cut = sources[failed].Offset;
        if (whole is not null)
        {
            Span<byte> scratch = stackalloc byte[64];
            whole.GetHashAndReset(scratch);
            long p = 0;
            while (p < cut)
            {
                int n = (int)Math.Min(buffer.Length, cut - p);
                int got = await ReadFullyAsync(handle, buffer.AsMemory(0, n), p, ct).ConfigureAwait(false);
                if (got <= 0) break;
                whole.AppendData(buffer, 0, got);
                p += got;
            }
        }
        part?.Dispose();
        return new RebuildResult(cut, failed, NewHash(sources[failed].Part.Kind), failed);
    }

    static async ValueTask<int> ReadFullyAsync(SafeFileHandle handle, Memory<byte> into, long offset, CancellationToken ct)
    {
        int total = 0;
        while (total < into.Length)
        {
            int n = await RandomAccess.ReadAsync(handle, into[total..], offset + total, ct).ConfigureAwait(false);
            if (n <= 0) break;
            total += n;
        }
        return total;
    }

    /// <summary>Recovery of a Committing row (plan §9.1) and the root move: the file at <paramref name="path"/> has
    /// <paramref name="length"/> bytes (-1: any) and hashes to <paramref name="want"/> (none: the length only).</summary>
    public static async ValueTask<bool> VerifyFileAsync(string path, Integrity want, long length, byte[] buffer, CancellationToken ct)
    {
        try
        {
            using SafeFileHandle h = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                FileOptions.Asynchronous | FileOptions.SequentialScan);
            long have = RandomAccess.GetLength(h);
            if (length >= 0 && have != length) return false;
            using IncrementalHash? hash = want.IsSet ? NewHash(want.Kind) : null;
            if (hash is null) return true;
            long pos = 0;
            while (pos < have)
            {
                int n = await RandomAccess.ReadAsync(h, buffer.AsMemory(0, (int)Math.Min(buffer.Length, have - pos)), pos, ct).ConfigureAwait(false);
                if (n <= 0) return false;
                hash.AppendData(buffer, 0, n);
                pos += n;
            }
            return Matches(hash, want, reset: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Delete a staged file on the local ladder (plan §6.5). True when it is gone (or was never there).</summary>
    public static async ValueTask<bool> DeleteAsync(string path, CancellationToken ct)
    {
        try
        {
            await LadderAsync(static p => { File.Delete(p); return true; }, path, ct).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return !File.Exists(path); }
    }

    /// <summary>Best effort, no ladder: the next sweep tries again.</summary>
    public static bool TryDelete(string path)
    {
        try { File.Delete(path); return true; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }
    }

    // ── the local ladder (§6.5) ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Sharing and lock violations, retried in place after 100, 200, 400, 800 and 1,600 ms; access denied once
    /// (a scanner can answer that too). The sixth failure is thrown: the run ends as a local fault with backoff.</summary>
    public static async ValueTask<T> LadderAsync<T>(Func<string, T> op, string arg, CancellationToken ct)
    {
        for (int attempt = 0; ; attempt++)
        {
            int wait;
            try { return op(arg); }
            catch (Exception ex) when ((wait = LadderWait(ex, attempt)) >= 0) { }
            await Task.Delay(wait, ct).ConfigureAwait(false);
        }
    }

    /// <summary>The wait before the next try of a failed file call, -1 when it is not retried in place.</summary>
    public static int LadderWait(Exception ex, int attempt) => ex switch
    {
        UnauthorizedAccessException => attempt == 0 ? TransferRules.LadderMs(0) : -1,
        IOException io when TransferRules.ClassifyHResult(io.HResult) == TransferFault.Sharing => TransferRules.LadderMs(attempt),
        _ => -1,
    };

    // ── the orphan sweep (§8.5) ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>List &lt;root&gt;\.staging. A file is an orphan when <paramref name="live"/> (the <see cref="Id32"/> of every
    /// Queued, Active and Committing row) does not hold its name AND its last write is older than
    /// <see cref="OrphanGrace"/>. Orphans are deleted; the count and bytes go to the log.</summary>
    public static SweepResult Sweep(string rootId, string rootPath, IReadOnlySet<string> live, DateTime nowUtc)
    {
        int orphans = 0, kept = 0;
        long bytes = 0;
        string staging = StagingDir(rootPath);
        if (!Directory.Exists(staging)) return new SweepResult(0, 0, 0, nowUtc);
        try
        {
            foreach (string file in Directory.EnumerateFiles(staging))
            {
                var info = new FileInfo(file);
                string stem = Path.GetFileNameWithoutExtension(file);
                bool old = nowUtc - info.LastWriteTimeUtc > OrphanGrace;
                if (live.Contains(stem) || !old) { kept++; continue; }
                long length = info.Length;
                if (TryDelete(file)) { orphans++; bytes += length; }
                else kept++;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn(LogCategory, "sweep root=" + rootId + " failed: " + ex.GetType().Name);
        }
        Log.Info(LogCategory, string.Create(CultureInfo.InvariantCulture,
            $"sweep root={rootId} orphans={orphans} bytes={bytes} kept={kept}"));
        return new SweepResult(orphans, bytes, kept, nowUtc);
    }

    /// <summary>Remove <paramref name="dir"/>'s empty folders bottom-up, and <paramref name="dir"/> itself when it ends
    /// empty. Never a file.</summary>
    public static void RemoveEmptyFolders(string dir)
    {
        try
        {
            if (!Directory.Exists(dir)) return;
            foreach (string sub in Directory.EnumerateDirectories(dir)) RemoveEmptyFolders(sub);
            if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>A folder that is not ours to take: the audio cache's, or one that holds a .staging without our marker.</summary>
    public static bool OwnedElsewhere(string path)
    {
        try
        {
            if (!Directory.Exists(path)) return false;
            if (File.Exists(Path.Combine(path, AudioCacheMarker))) return true;
            return Directory.Exists(Path.Combine(path, StagingFolder)) && !HasMarker(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
    }

    // ── the volume probe (§8.1) ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Free (for this user) and total bytes of a volume. DriveInfo calls the same API; this one also takes a UNC
    /// root and allocates nothing.</summary>
    public static bool ReadVolume(string volume, out long free, out long total)
    {
        if (GetDiskFreeSpaceEx(volume, out ulong avail, out ulong size, out _))
        {
            free = (long)Math.Min(avail, long.MaxValue);
            total = (long)Math.Min(size, long.MaxValue);
            return true;
        }
        free = 0; total = 0;
        return false;
    }

    /// <summary>The volume's cluster size, read once per volume; 4,096 when the call fails.</summary>
    public static int ClusterBytes(string volume)
    {
        if (GetDiskFreeSpace(volume, out uint sectorsPerCluster, out uint bytesPerSector, out _, out _))
        {
            ulong c = (ulong)sectorsPerCluster * bytesPerSector;
            if (c is > 0 and <= int.MaxValue) return (int)c;
        }
        return 4_096;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceEx(string directory, out ulong freeBytesAvailable, out ulong totalBytes, out ulong totalFreeBytes);

    [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpace(string rootPath, out uint sectorsPerCluster, out uint bytesPerSector,
        out uint freeClusters, out uint totalClusters);
}

/// <summary>What <see cref="TransferDisk.RebuildAsync"/> found.</summary>
/// <param name="Durable">The offset to resume from: the given one, or the start of the first part that failed.</param>
/// <param name="FailedPart">The source whose part digest failed (a <see cref="TransferFault.PartHashMismatch"/>); -1 none.</param>
/// <param name="Part">The running hash of the part <paramref name="Durable"/> lands in, its bytes so far; null when
/// that source has no part digest. The caller owns and disposes it.</param>
/// <param name="PartIndex">The source <paramref name="Part"/> belongs to; -1 with no part.</param>
internal readonly record struct RebuildResult(long Durable, int FailedPart, IncrementalHash? Part, int PartIndex);

/// <summary>One sweep of one root (plan §8.5) and the snapshot's `sweep` object.</summary>
internal readonly record struct SweepResult(int Orphans, long Bytes, int Kept, DateTime AtUtc);

// ══ the ledgers (§8.1-8.3) ═══════════════════════════════════════════════════════════════════════════════════════════

/// <summary>Why admission said no. The detail text of the Storage gate is <see cref="DiskBook.Detail"/>.</summary>
internal enum DiskAdmit : byte { Fits, Short, Quota, Missing }

/// <summary>One volume. Scheduler thread, apart from <see cref="AddWritten"/> (workers, Interlocked).</summary>
internal sealed class VolumeLedger
{
    /// <summary>Drive facts are cached this long (the cache's own interval).</summary>
    public const long ProbeMs = 5_000;
    /// <summary>Bytes written across the volume between two forced reads of free space.</summary>
    public const long RecheckBytes = 64L << 20;

    readonly DiskBook _book;
    long _probedAt, _written, _writtenAtProbe, _fullFree = -1, _fullUntil;
    bool _toastShown;

    internal VolumeLedger(DiskBook book, string volume)
    {
        _book = book;
        Volume = volume;
        Name = TransferDisk.VolumeName(volume);
        Cluster = TransferDisk.ClusterBytes(volume);
    }

    /// <summary>"C:\"</summary>
    public string Volume { get; }
    /// <summary>"C:"</summary>
    public string Name { get; }
    public int Cluster { get; }
    public long Free { get; private set; }
    public long Total { get; private set; }
    /// <summary>The volume answered its last probe.</summary>
    public bool Present { get; private set; }
    /// <summary>What running and committing rows will still allocate (plan §8.1).</summary>
    public long Outstanding { get; internal set; }
    public long Floor => TransferRules.VolumeFloor(Total);
    public long Headroom => TransferRules.Headroom(Free, Total, Outstanding);
    /// <summary>Free space is under the floor: every running row on the volume parks with Storage (plan §8.3).</summary>
    public bool BelowFloor => Present && Free < Floor;
    /// <summary>A DiskFull fault holds the volume until free space changes or the next probe interval passes.</summary>
    public bool Full => _fullFree >= 0;
    /// <summary>The volume blocks its rows now.</summary>
    public bool Blocks => !Present || BelowFloor || Full;

    /// <summary>A worker wrote <paramref name="bytes"/> on this volume. Any thread.</summary>
    public void AddWritten(long bytes) => Interlocked.Add(ref _written, bytes);

    /// <summary>The next <see cref="Probe"/> reads the drive (after a SetLength, a commit, a DiskFull).</summary>
    public void Invalidate() => _probedAt = 0;

    /// <summary>Read free and total when the cache is older than 5 s, 64 MiB were written since, or
    /// <paramref name="force"/>. The inspector's staged facts stand in for the drive. Returns <see cref="Present"/>.</summary>
    public bool Probe(long nowTicks, bool force)
    {
        long written = Volatile.Read(ref _written);
        if (!force && _probedAt != 0 && Ms(nowTicks - _probedAt) < ProbeMs && written - _writtenAtProbe < RecheckBytes) return Present;
        _probedAt = nowTicks;
        _writtenAtProbe = written;
        bool ok = TransferDisk.ReadVolume(Volume, out long free, out long total);
        if (_book.StagedFree >= 0)
        {
            free = _book.StagedFree;
            total = _book.StagedTotal > 0 ? _book.StagedTotal : ok ? total : free;
            ok = true;
        }
        Present = ok;
        if (ok) { Free = free; Total = total; }
        if (Full && (Free != _fullFree || nowTicks >= _fullUntil)) _fullFree = -1;      // re-evaluated when free space changes
        return ok;
    }

    /// <summary>A DiskFull fault on this volume: read the drive again at once and hold its rows until free space moves.</summary>
    public void OnDiskFull(long nowTicks)
    {
        Probe(nowTicks, force: true);
        _fullFree = Free;
        _fullUntil = nowTicks + ProbeMs * Stopwatch.Frequency / 1_000;
    }

    /// <summary>True once each time the volume starts blocking: the engine's one toast per volume (Notify.Say with a key
    /// per volume). Cleared when the volume takes rows again.</summary>
    public bool TakeToast()
    {
        if (!Blocks) { _toastShown = false; return false; }
        if (_toastShown) return false;
        _toastShown = true;
        return true;
    }

    static long Ms(long ticks) => ticks * 1_000 / Stopwatch.Frequency;
}

/// <summary>One registered root. Scheduler thread.</summary>
internal sealed class RootAccount
{
    internal RootAccount(string id, string path, bool movable, VolumeLedger ledger)
    {
        Id = id; Path = path; Movable = movable; Ledger = ledger;
    }

    public string Id { get; }
    public string Path { get; internal set; }
    public bool Movable { get; }
    /// <summary>The path whose marker this process wrote or found (§6.1: a movable root carries it, so a later move may
    /// delete the old folder); "" until the first run writes into the root.</summary>
    public string MarkedPath { get; set; } = "";
    public VolumeLedger Ledger { get; internal set; }
    /// <summary>The user's limit on finished, quota-counted files under this root; 0: none.</summary>
    public long QuotaBytes { get; set; }
    /// <summary>Σ stored_bytes of the Done rows that count against the quota. The engine sets it at load.</summary>
    public long StoredBytes { get; set; }
    /// <summary>What running quota-counted rows will add.</summary>
    public long QuotaReserved { get; internal set; }
    /// <summary>A root move holds the root (gate Moving).</summary>
    public bool Moving { get; set; }
    /// <summary>The root's folder or volume is gone (gate Storage, detail "missing"). Polled every 10 s.</summary>
    public bool Missing { get; internal set; }
    internal long MissingPolledAt;
}

/// <summary>A running row's hold on its volume and root. The engine keeps one per running row and hands it back by ref.</summary>
internal struct DiskClaim
{
    public VolumeLedger? Volume;
    public RootAccount? Root;
    /// <summary>Bytes in <see cref="VolumeLedger.Outstanding"/>.</summary>
    public long Reserved;
    /// <summary>The CommitExtraBytes part of <see cref="Reserved"/>.</summary>
    public long Extra;
    /// <summary>Bytes in <see cref="RootAccount.QuotaReserved"/>.</summary>
    public long QuotaReserved;
    /// <summary>The staged file has its final size: its clusters are no longer free, so only the extra is outstanding.</summary>
    public bool Sized;
    public readonly bool IsHeld => Volume is not null;
}

/// <summary>Every volume and root the engine writes to. One per engine, scheduler thread.</summary>
internal sealed class DiskBook
{
    /// <summary>What a row of unknown length holds at a time.</summary>
    public const long UnknownStep = 8L << 20;
    /// <summary>A missing root is looked for this often.</summary>
    public const long MissingPollMs = 10_000;

    readonly Dictionary<string, VolumeLedger> _volumes = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, RootAccount> _roots = new(StringComparer.Ordinal);

    public DiskBook(IReadOnlyList<TransferRoot> roots)
    {
        foreach (TransferRoot r in roots) AddRoot(r);
    }

    /// <summary>The inspector's `downloads do=env free= total=`: every volume reports these; negative free: the drive again.</summary>
    internal long StagedFree { get; private set; } = -1;
    internal long StagedTotal { get; private set; } = -1;

    /// <summary>The last orphan sweep (the snapshot's `sweep`).</summary>
    public SweepResult LastSweep { get; private set; }

    public Dictionary<string, VolumeLedger>.ValueCollection Volumes => _volumes.Values;
    public Dictionary<string, RootAccount>.ValueCollection Roots => _roots.Values;

    public RootAccount AddRoot(TransferRoot root)
    {
        if (_roots.TryGetValue(root.Id, out RootAccount? have)) { SetRootPath(root.Id, root.Path); return have; }
        var account = new RootAccount(root.Id, root.Path, root.Movable, LedgerFor(root.Path));
        _roots[root.Id] = account;
        return account;
    }

    public RootAccount? Root(string rootId) => _roots.TryGetValue(rootId, out RootAccount? r) ? r : null;

    /// <summary>The ledger of the volume <paramref name="path"/> is on, created at first use.</summary>
    public VolumeLedger LedgerFor(string path)
    {
        string volume = TransferDisk.VolumeOf(path);
        if (!_volumes.TryGetValue(volume, out VolumeLedger? ledger)) _volumes[volume] = ledger = new VolumeLedger(this, volume);
        return ledger;
    }

    /// <summary>After a root move's swap. Claims already held stay with the ledger they were taken on and are released there.</summary>
    public void SetRootPath(string rootId, string path)
    {
        if (!_roots.TryGetValue(rootId, out RootAccount? r)) return;
        r.Path = path;
        r.Ledger = LedgerFor(path);
        r.Missing = false;
    }

    /// <summary>The policy's quota, applied to every root.</summary>
    public void SetQuota(long quotaBytes)
    {
        foreach (RootAccount r in _roots.Values) r.QuotaBytes = Math.Max(0, quotaBytes);
    }

    /// <summary>`downloads do=env free= total=`. Negative <paramref name="free"/>: the drive's own facts again.</summary>
    public void Stage(long free, long total)
    {
        StagedFree = free < 0 ? -1 : free;
        StagedTotal = free < 0 ? -1 : total > 0 ? total : StagedTotal;
        long now = Stopwatch.GetTimestamp();
        foreach (VolumeLedger v in _volumes.Values) v.Probe(now, force: true);
    }

    // ── admission (§8.2) ─────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>What a run still allocates on its volume: the extra alone when the staged file is already sized; the
    /// cluster-rounded length plus the extra when it is not (SetLength takes the whole file at once); one
    /// <see cref="UnknownStep"/> plus the extra when the length is unknown.</summary>
    public static long Need(long planLength, bool stagedSized, long commitExtra, int cluster)
    {
        long extra = Math.Max(0, commitExtra);
        if (planLength < 0) return TransferRules.ClusterRound(UnknownStep, cluster) + extra;
        return stagedSized ? extra : TransferRules.ClusterRound(planLength, cluster) + extra;
    }

    /// <summary>Would a run fit, without reserving (the per-tick re-evaluation of a row waiting with Storage).</summary>
    public DiskAdmit Check(string rootId, long planLength, bool stagedSized, long commitExtra, bool countsAgainstQuota, out long shortBy)
    {
        shortBy = 0;
        RootAccount? root = Root(rootId);
        if (root is null || root.Missing) return DiskAdmit.Missing;
        VolumeLedger v = root.Ledger;
        if (!v.Probe(Stopwatch.GetTimestamp(), force: false)) { MarkMissing(root); return DiskAdmit.Missing; }
        long need = Need(planLength, stagedSized, commitExtra, v.Cluster);
        long diskShort = v.Full ? Math.Max(need, 1) : need - v.Headroom;
        long quotaShort = long.MinValue;
        if (countsAgainstQuota && root.QuotaBytes > 0)
            quotaShort = QuotaNeed(planLength) - (root.QuotaBytes - root.StoredBytes - root.QuotaReserved);
        if (diskShort <= 0 && quotaShort <= 0) return DiskAdmit.Fits;
        shortBy = Math.Max(diskShort, quotaShort);
        return diskShort >= quotaShort ? DiskAdmit.Short : DiskAdmit.Quota;
    }

    /// <summary>The run's step 2. A row that does not fit gets Storage with <see cref="Detail"/>; the scheduler tries the
    /// next row, so one large file does not block the small ones behind it. Queued rows reserve nothing.</summary>
    public DiskAdmit TryReserve(string rootId, long planLength, bool stagedSized, long commitExtra, bool countsAgainstQuota,
        ref DiskClaim claim, out long shortBy)
    {
        Release(ref claim);
        DiskAdmit verdict = Check(rootId, planLength, stagedSized, commitExtra, countsAgainstQuota, out shortBy);
        if (verdict != DiskAdmit.Fits) return verdict;
        RootAccount root = _roots[rootId];
        VolumeLedger v = root.Ledger;
        long need = Need(planLength, stagedSized, commitExtra, v.Cluster);
        long quota = countsAgainstQuota ? QuotaNeed(planLength) : 0;
        claim = new DiskClaim
        {
            Volume = v, Root = root, Reserved = need, Extra = Math.Min(Math.Max(0, commitExtra), need),
            QuotaReserved = quota, Sized = stagedSized,
        };
        v.Outstanding += need;
        root.QuotaReserved += quota;
        return DiskAdmit.Fits;
    }

    /// <summary>The staged file has its size (after <see cref="TransferDisk.PrepareLength"/>): only the commit's extra
    /// stays outstanding, and the next probe reads the drive, which now shows the clusters as taken.</summary>
    public void OnSized(ref DiskClaim claim)
    {
        if (claim.Volume is not { } v || claim.Sized) return;
        v.Outstanding -= claim.Reserved - claim.Extra;
        claim.Reserved = claim.Extra;
        claim.Sized = true;
        v.Invalidate();
    }

    /// <summary>A managed run's <see cref="ITransferTicket.Reserve"/>: the true size is known. False: the volume or the
    /// quota cannot take it, stop (the claim is unchanged).</summary>
    public bool Resize(ref DiskClaim claim, long totalBytes, bool countsAgainstQuota)
    {
        if (claim.Volume is not { } v || claim.Root is not { } root) return false;
        long need = Need(totalBytes, false, claim.Extra, v.Cluster);
        long quota = countsAgainstQuota ? QuotaNeed(totalBytes) : 0;
        v.Probe(Stopwatch.GetTimestamp(), force: false);
        long grow = need - claim.Reserved;
        if (grow > 0 && (v.Full || grow > v.Headroom)) return false;
        long quotaGrow = quota - claim.QuotaReserved;
        if (quotaGrow > 0 && root.QuotaBytes > 0 && quotaGrow > root.QuotaBytes - root.StoredBytes - root.QuotaReserved) return false;
        v.Outstanding += grow;
        root.QuotaReserved += quotaGrow;
        claim.Reserved = need;
        claim.QuotaReserved = quota;
        return true;
    }

    /// <summary>The run ended without a commit (a fault, a gate, a cancel): give the reservation back.</summary>
    public void Release(ref DiskClaim claim)
    {
        if (claim.Volume is { } v) v.Outstanding = Math.Max(0, v.Outstanding - claim.Reserved);
        if (claim.Root is { } r) r.QuotaReserved = Math.Max(0, r.QuotaReserved - claim.QuotaReserved);
        claim = default;
    }

    /// <summary>The commit succeeded: release, and count what the provider stored (quota-counted providers).</summary>
    public void Commit(ref DiskClaim claim, long storedBytes, bool countsAgainstQuota)
    {
        RootAccount? root = claim.Root;
        VolumeLedger? v = claim.Volume;
        Release(ref claim);
        if (root is not null && countsAgainstQuota) root.StoredBytes += Math.Max(0, storedBytes);
        v?.Invalidate();
    }

    /// <summary>A Done row was forgotten: its stored bytes leave the quota.</summary>
    public void RemoveStored(string rootId, long storedBytes)
    {
        if (Root(rootId) is { } r) r.StoredBytes = Math.Max(0, r.StoredBytes - Math.Max(0, storedBytes));
    }

    /// <summary>Before every commit (plan §8.3): read free space now. False: below the floor, park the row with Storage.</summary>
    public bool BeforeCommit(ref DiskClaim claim)
    {
        if (claim.Volume is not { } v) return true;
        return v.Probe(Stopwatch.GetTimestamp(), force: true) && !v.BelowFloor;
    }

    /// <summary>The fault table's DiskFull: the volume holds every row on it, staged bytes kept.</summary>
    public void OnDiskFull(VolumeLedger volume) => volume.OnDiskFull(Stopwatch.GetTimestamp());

    /// <summary>The fault table's VolumeGone: the root holds its rows with Storage "missing" and is polled every 10 s.</summary>
    public void OnVolumeGone(string rootId)
    {
        if (Root(rootId) is { } r) MarkMissing(r);
    }

    void MarkMissing(RootAccount r)
    {
        if (!r.Missing) r.MissingPolledAt = Stopwatch.GetTimestamp();
        r.Missing = true;
    }

    // ── while writing (§8.3) ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Every scheduler tick: re-probe the volumes that are due (5 s, 64 MiB written), look for missing roots
    /// every 10 s. True when a storage gate opened or closed, so the scheduler re-gates its rows. No allocation.</summary>
    public bool Tick(long nowTicks)
    {
        bool changed = false;
        foreach (VolumeLedger v in _volumes.Values)
        {
            bool before = v.Blocks;
            v.Probe(nowTicks, force: false);
            changed |= before != v.Blocks;
        }
        foreach (RootAccount r in _roots.Values)
        {
            if (!r.Missing || (nowTicks - r.MissingPolledAt) * 1_000 / Stopwatch.Frequency < MissingPollMs) continue;
            r.MissingPolledAt = nowTicks;
            bool back;
            try { back = Directory.Exists(r.Path) && r.Ledger.Probe(nowTicks, force: true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { back = false; }
            if (back) { r.Missing = false; changed = true; }
        }
        return changed;
    }

    /// <summary>The root's rows may not run now (missing, the volume full or under the floor). Gate Storage.</summary>
    public bool Blocks(string rootId)
    {
        RootAccount? r = Root(rootId);
        return r is null || r.Missing || r.Ledger.Blocks;
    }

    /// <summary>The page's projection (plan §8.2): bytes the eligible queue on <paramref name="volume"/>
    /// (Σ LengthHint) needs beyond the headroom; 0 when it fits. The banner shows before the first row fails.</summary>
    public static long ProjectShortBy(VolumeLedger volume, long queuedBytes)
        => Math.Max(0, TransferRules.ClusterRound(Math.Max(0, queuedBytes), volume.Cluster) - Math.Max(0, volume.Headroom));

    /// <summary>The Storage gate's detail (`transfers.block_detail`): "missing", "quota:&lt;bytes&gt;" or the bytes short.
    /// Allocates: on events only.</summary>
    public static string Detail(DiskAdmit verdict, long shortBy) => verdict switch
    {
        DiskAdmit.Missing => "missing",
        DiskAdmit.Quota => "quota:" + Math.Max(0, shortBy).ToString(CultureInfo.InvariantCulture),
        DiskAdmit.Short => Math.Max(0, shortBy).ToString(CultureInfo.InvariantCulture),
        _ => "",
    };

    static long QuotaNeed(long planLength) => planLength < 0 ? UnknownStep : planLength;

    // ── the orphan sweep (§8.5) ──────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Sweep every root not being moved. <paramref name="live"/>: the <see cref="TransferDisk.Id32"/> of every
    /// Queued, Active and Committing row. Run it off the scheduler thread only with a copy of the set; it touches no
    /// ledger. 60 s after start, then daily, at Repair class, only when nothing runs (the engine's timing).</summary>
    public SweepResult Sweep(IReadOnlySet<string> live, DateTime nowUtc)
    {
        int orphans = 0, kept = 0;
        long bytes = 0;
        foreach (RootAccount r in _roots.Values)
        {
            if (r.Moving || r.Missing) continue;
            SweepResult one = TransferDisk.Sweep(r.Id, r.Path, live, nowUtc);
            orphans += one.Orphans; bytes += one.Bytes; kept += one.Kept;
        }
        return LastSweep = new SweepResult(orphans, bytes, kept, nowUtc);
    }

    // ── the snapshot (§13.3) ─────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The snapshot's `volumes` array and `sweep` object.</summary>
    public void WriteSnapshot(Utf8JsonWriter w)
    {
        w.WriteStartArray("volumes");
        foreach (VolumeLedger v in _volumes.Values)
        {
            long quota = 0, stored = 0;
            foreach (RootAccount r in _roots.Values)
                if (ReferenceEquals(r.Ledger, v)) { quota += r.QuotaBytes; stored += r.StoredBytes; }
            w.WriteStartObject();
            w.WriteString("volume", v.Volume);
            w.WriteNumber("total", v.Total);
            w.WriteNumber("free", v.Free);
            w.WriteNumber("floor", v.Floor);
            w.WriteNumber("outstanding", v.Outstanding);
            w.WriteNumber("cluster", v.Cluster);
            w.WriteNumber("quota", quota);
            w.WriteNumber("stored", stored);
            w.WriteBoolean("present", v.Present);
            w.WriteBoolean("belowFloor", v.BelowFloor);
            w.WriteBoolean("full", v.Full);
            w.WriteBoolean("staged", StagedFree >= 0);
            w.WriteEndObject();
        }
        w.WriteEndArray();
        w.WriteStartObject("sweep");
        w.WriteString("lastUtc", LastSweep.AtUtc == default ? "" : LastSweep.AtUtc.ToString("O", CultureInfo.InvariantCulture));
        w.WriteNumber("orphans", LastSweep.Orphans);
        w.WriteNumber("bytes", LastSweep.Bytes);
        w.WriteNumber("kept", LastSweep.Kept);
        w.WriteEndObject();
    }
}

// ══ the live hash of a paused transfer (§6.2 step 5) ═════════════════════════════════════════════════════════════════

/// <summary>The hash state of paused transfers, at most 32 (oldest dropped), so pause and resume inside one session read
/// nothing back. Any thread. It owns what it holds: <see cref="Take"/> hands ownership back, a drop disposes.</summary>
internal sealed class HashShelf
{
    public const int Capacity = 32;

    readonly List<Entry> _items = new(Capacity);

    readonly record struct Entry(TransferId Id, string Stamp, long Durable, IncrementalHash? Whole, IncrementalHash? Part, int PartIndex);

    /// <summary>Keep the state of <paramref name="id"/> at <paramref name="durable"/> (the flushed offset the hashes cover).</summary>
    public void Put(TransferId id, string stamp, long durable, IncrementalHash? whole, IncrementalHash? part, int partIndex)
    {
        lock (_items)
        {
            DropLocked(id);
            if (_items.Count >= Capacity) { Dispose(_items[0]); _items.RemoveAt(0); }
            _items.Add(new Entry(id, stamp, durable, whole, part, partIndex));
        }
    }

    /// <summary>The state of <paramref name="id"/> when it was kept at exactly <paramref name="durable"/> under the same
    /// plan stamp; false otherwise (a mismatch is dropped). On true the caller owns both hashes.</summary>
    public bool Take(TransferId id, string stamp, long durable, out IncrementalHash? whole, out IncrementalHash? part, out int partIndex)
    {
        lock (_items)
        {
            for (int i = 0; i < _items.Count; i++)
            {
                Entry e = _items[i];
                if (e.Id != id) continue;
                _items.RemoveAt(i);
                if (e.Durable == durable && string.Equals(e.Stamp, stamp, StringComparison.Ordinal))
                {
                    whole = e.Whole; part = e.Part; partIndex = e.PartIndex;
                    return true;
                }
                Dispose(e);
                break;
            }
        }
        whole = null; part = null; partIndex = -1;
        return false;
    }

    public void Drop(TransferId id)
    {
        lock (_items) DropLocked(id);
    }

    public void Clear()
    {
        lock (_items)
        {
            foreach (Entry e in _items) Dispose(e);
            _items.Clear();
        }
    }

    void DropLocked(TransferId id)
    {
        for (int i = 0; i < _items.Count; i++)
        {
            if (_items[i].Id != id) continue;
            Dispose(_items[i]);
            _items.RemoveAt(i);
            return;
        }
    }

    static void Dispose(in Entry e) { e.Whole?.Dispose(); e.Part?.Dispose(); }
}

// ══ the lock file (§9.1 step 1, D11) ════════════════════════════════════════════════════════════════════════════════

/// <summary>&lt;DbFolder&gt;\offline.lock, held with FileShare.None and DeleteOnClose for the life of the process. Not taken:
/// the engine is read-only (BlockReason.ReadOnly on every row, verbs refused, the snapshot says "lock":"refused").</summary>
internal sealed class TransferLock : IDisposable
{
    public const string FileName = "offline.lock";

    FileStream? _file;

    TransferLock(FileStream file) => _file = file;

    /// <summary>The lock, or null when another process holds it (or the folder cannot be written).</summary>
    public static TransferLock? TryTake(string dbFolder)
    {
        try
        {
            Directory.CreateDirectory(dbFolder);
            var fs = new FileStream(Path.Combine(dbFolder, FileName), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None,
                bufferSize: 1, FileOptions.DeleteOnClose);
            try
            {
                fs.SetLength(0);
                fs.Write(Encoding.ASCII.GetBytes(Environment.ProcessId.ToString(CultureInfo.InvariantCulture)));
                fs.Flush();
            }
            catch (IOException) { }                                     // the pid is a courtesy; the handle is the lock
            return new TransferLock(fs);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Info(TransferDisk.LogCategory, "lock refused: " + ex.GetType().Name);
            return null;
        }
    }

    public bool Held => _file is not null;

    public void Dispose()
    {
        _file?.Dispose();
        _file = null;
    }
}

// ══ the root move job (§8.4) ═════════════════════════════════════════════════════════════════════════════════════════

/// <summary>`root_moves.state`. Stored as an integer: append only.</summary>
internal enum RootMovePhase : byte { Copying = 0, Verifying = 1, Deleting = 2, Done = 3, Failed = 4, Cancelled = 5 }

/// <summary>One `root_moves` row.</summary>
/// <param name="Cursor">The last transfer id moved (ordinal order); "" before the first.</param>
internal sealed record RootMoveRecord(
    long MoveId, string RootId, string FromPath, string ToPath, RootMoveMode Mode, RootMovePhase Phase,
    string Cursor, int FilesDone, long BytesDone, long BytesTotal, string Error)
{
    public bool IsOpen => Phase is RootMovePhase.Copying or RootMovePhase.Verifying or RootMovePhase.Deleting;
}

/// <summary>A Done row of the root being moved: its id, where its file sits under the root (`final_path`; "" when the
/// provider does not let it move) and its digest (none: the length is the check).</summary>
internal readonly record struct RootMoveFile(TransferId Id, string FinalPath, Integrity Integrity);

/// <summary>Why <see cref="RootMoveJob.Prepare"/> refused a target.</summary>
internal enum RootMovePrepare : byte { Ready, SamePath, InsideOld, OverlapsRoot, OwnedElsewhere, Unwritable, NoSpace }

/// <summary>The engine's persistence for a move, on the database thread (WP-6 wires it to offline.db).</summary>
internal interface IRootMoveSink
{
    /// <summary>Every 32 files or 256 MiB, and at each phase change. May be batched: a cursor that lags only means a file
    /// is moved again, which is idempotent.</summary>
    void Checkpoint(RootMoveRecord record);

    /// <summary>ONE transaction: roots.path = record.ToPath, root_moves.state = Deleting. Completes true once durable.
    /// The setting key is written after it. False: nothing changed, the old root stays in charge.</summary>
    ValueTask<bool> SwapAsync(RootMoveRecord record, CancellationToken ct);

    /// <summary>The move reached Done, Failed or Cancelled.</summary>
    void Ended(RootMoveRecord record);
}

/// <summary>A resumable move of a movable root: Prepare (scheduler thread), then Park (the engine: gate Moving, workers
/// stopped), then <see cref="RunAsync"/> on the pool: Copy, Verify, Swap, Delete, Done. A crash resumes from the stored
/// record: Copying from its cursor, Verifying again, Deleting again.
/// <list type="bullet">
/// <item>Queued and partial rows are not copied: the engine zeroes their durable_bytes; their staged files go with the
/// old .staging in Delete (a worker that finds no file at the new root starts at 0 anyway).</item>
/// <item>A failure before Swap leaves the old root in charge and undoes what was copied. A failure in Delete leaves the
/// new root in charge and the record in Deleting: run the job again on the next start.</item>
/// <item>Cancel is honoured during Copy only. Nothing is ever deleted from a folder without the marker.</item>
/// <item>Start-empty modes copy nothing; their Done rows are the engine's to forget once the job is Done.</item>
/// </list></summary>
internal sealed class RootMoveJob
{
    const int CheckpointFiles = 32;
    const long CheckpointBytes = 256L << 20;

    readonly List<RootMoveFile> _files;
    readonly IRootMoveSink _sink;
    readonly bool _sameVolume;
    RootMoveRecord _record;

    /// <param name="files">Every Done row of the root (any order; the job sorts by id, ordinal).</param>
    public RootMoveJob(RootMoveRecord record, IReadOnlyList<RootMoveFile> files, IRootMoveSink sink)
    {
        _record = record;
        _sink = sink;
        _files = new List<RootMoveFile>(files.Count);
        foreach (RootMoveFile f in files) if (f.Id.IsValid) _files.Add(f);
        _files.Sort(static (a, b) => string.CompareOrdinal(a.Id.Value, b.Id.Value));
        _sameVolume = TransferDisk.SameVolume(record.FromPath, record.ToPath);
    }

    /// <summary>The job's record as it stands (any thread): the page's progress and the snapshot's `move`.</summary>
    public RootMoveRecord Record => Volatile.Read(ref _record);

    // ── Prepare ──────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Scheduler thread, before the root_moves row is written. The target exists or can be created, is not
    /// inside the old root, overlaps no other root, is not owned by something else, and (another volume, Move mode)
    /// has headroom for every file of the root. Stats each file once. <paramref name="record"/> is the row to insert
    /// (MoveId 0: the database assigns it).</summary>
    public static RootMovePrepare Prepare(DiskBook book, RootAccount root, string toPath, RootMoveMode mode,
        IReadOnlyList<RootMoveFile> files, out RootMoveRecord? record, out long shortBy)
    {
        record = null;
        shortBy = 0;
        string from = root.Path;
        string to;
        try { to = Path.TrimEndingDirectorySeparator(Path.GetFullPath(toPath)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return RootMovePrepare.Unwritable; }

        if (string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(from)), to, StringComparison.OrdinalIgnoreCase))
            return RootMovePrepare.SamePath;
        if (TransferDisk.IsInside(to, from)) return RootMovePrepare.InsideOld;
        foreach (RootAccount other in book.Roots)
            if (!ReferenceEquals(other, root) && (TransferDisk.IsInside(to, other.Path) || TransferDisk.IsInside(other.Path, to)))
                return RootMovePrepare.OverlapsRoot;
        if (TransferDisk.OwnedElsewhere(to)) return RootMovePrepare.OwnedElsewhere;
        try
        {
            Directory.CreateDirectory(to);
            string probe = Path.Combine(to, TransferDisk.MarkerFile + ".probe");
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return RootMovePrepare.Unwritable; }

        long bytes = 0;
        if (mode == RootMoveMode.Move)
            foreach (RootMoveFile f in files)
                if (TransferDisk.UnderRoot(from, f.FinalPath) is { } src)
                {
                    try { var info = new FileInfo(src); if (info.Exists) bytes += info.Length; }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
                }

        if (mode == RootMoveMode.Move && !TransferDisk.SameVolume(from, to))
        {
            VolumeLedger target = book.LedgerFor(to);
            if (!target.Probe(Stopwatch.GetTimestamp(), force: true)) return RootMovePrepare.Unwritable;
            long need = bytes + files.Count * (long)target.Cluster;                      // rounding, one cluster a file at most
            if (target.Headroom < need) { shortBy = need - target.Headroom; return RootMovePrepare.NoSpace; }
        }
        record = new RootMoveRecord(0, root.Id, from, to, mode, RootMovePhase.Copying, "", 0, 0, bytes, "");
        return RootMovePrepare.Ready;
    }

    // ── Run ──────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Copy, Verify, Swap, Delete. Returns the final record: Done; Failed or Cancelled (the old root is in
    /// charge); or Deleting when Delete failed (the new root is in charge, run again on the next start).</summary>
    public async Task<RootMoveRecord> RunAsync(CancellationToken cancel)
    {
        byte[] buffer = new byte[TransferDisk.BlockBytes];
        RootMoveRecord r = Record;
        if (r.Phase is RootMovePhase.Copying or RootMovePhase.Verifying)
        {
            try
            {
                if (r.Phase == RootMovePhase.Copying)
                {
                    await CopyAsync(buffer, cancel).ConfigureAwait(false);
                    Set(Record with { Phase = RootMovePhase.Verifying }, checkpoint: true);
                }
                if (!Verify(out string why)) throw new IOException("verify: " + why);
                RootMoveRecord swapped = Record with { Phase = RootMovePhase.Deleting };
                if (!await _sink.SwapAsync(swapped, CancellationToken.None).ConfigureAwait(false))
                    throw new IOException("swap: the database did not take it");
                Set(swapped, checkpoint: false);
                Log.Info(TransferDisk.LogCategory, string.Create(CultureInfo.InvariantCulture,
                    $"move root={r.RootId} swapped files={swapped.FilesDone} bytes={swapped.BytesDone}"));
            }
            catch (Exception ex) when (ex is OperationCanceledException && cancel.IsCancellationRequested)
            {
                Undo();
                return End(Record with { Phase = RootMovePhase.Cancelled, Error = "" });
            }
            catch (Exception ex)
            {
                Undo();
                Log.Warn(TransferDisk.LogCategory, "move root=" + r.RootId + " failed before swap: " + TransferRules.Classify(ex), ex);
                return End(Record with { Phase = RootMovePhase.Failed, Error = TransferRules.Classify(ex) + ": " + ex.Message });
            }
        }

        if (Record.Phase == RootMovePhase.Deleting)
        {
            try { DeleteOld(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn(TransferDisk.LogCategory, "move root=" + r.RootId + " delete deferred to the next start", ex);
                return Record;
            }
            return End(Record with { Phase = RootMovePhase.Done, Error = "" });
        }
        return Record;
    }

    RootMoveRecord End(RootMoveRecord final)
    {
        Set(final, checkpoint: false);
        _sink.Ended(final);
        return final;
    }

    void Set(RootMoveRecord r, bool checkpoint)
    {
        Volatile.Write(ref _record, r);
        if (checkpoint) _sink.Checkpoint(r);
    }

    // ── Copy ─────────────────────────────────────────────────────────────────────────────────────────────────────────

    async Task CopyAsync(byte[] buffer, CancellationToken cancel)
    {
        RootMoveRecord r = Record;
        if (!TransferDisk.EnsureMarker(r.ToPath)) throw new IOException("the target cannot be written");
        if (r.Mode != RootMoveMode.Move) return;

        int sinceFiles = 0;
        long sinceBytes = 0;
        foreach (RootMoveFile f in _files)
        {
            if (r.Cursor.Length > 0 && string.CompareOrdinal(f.Id.Value, r.Cursor) <= 0) continue;
            cancel.ThrowIfCancellationRequested();
            long moved = await MoveOneAsync(f, buffer, cancel).ConfigureAwait(false);
            r = r with
            {
                Cursor = f.Id.Value, FilesDone = r.FilesDone + (moved >= 0 ? 1 : 0), BytesDone = r.BytesDone + Math.Max(0, moved),
            };
            sinceFiles++;
            sinceBytes += Math.Max(0, moved);
            bool due = sinceFiles >= CheckpointFiles || sinceBytes >= CheckpointBytes;
            Set(r, checkpoint: due);
            if (due) { sinceFiles = 0; sinceBytes = 0; }
        }
        Set(r, checkpoint: true);
    }

    /// <summary>Bytes moved; -1 when the row's file is not there to move (already moved by an earlier run counts as moved)
    /// or did not survive the copy's check twice (left behind, logged).</summary>
    async ValueTask<long> MoveOneAsync(RootMoveFile f, byte[] buffer, CancellationToken cancel)
    {
        RootMoveRecord r = Record;
        string? src = TransferDisk.UnderRoot(r.FromPath, f.FinalPath);
        string? dst = TransferDisk.UnderRoot(r.ToPath, f.FinalPath);
        if (src is null || dst is null) return -1;                                    // the provider does not let it move
        if (!File.Exists(src)) return File.Exists(dst) ? new FileInfo(dst).Length : -1;

        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
        if (_sameVolume)
        {
            long length = new FileInfo(src).Length;
            await TransferDisk.LadderAsync(s => { File.Move(s, dst, overwrite: true); return true; }, src, cancel).ConfigureAwait(false);
            return length;
        }

        for (int attempt = 0; attempt < 2; attempt++)
        {
            long copied = await CopyAcrossAsync(f, src, dst, buffer, cancel).ConfigureAwait(false);
            if (copied >= 0) return copied;
        }
        Log.Warn(TransferDisk.LogCategory, "move root=" + r.RootId + " left " + f.Id + " behind: its copy failed the check twice");
        return -1;
    }

    /// <summary>Copy to &lt;new&gt;\.staging\&lt;id32&gt;.move while hashing, compare with the row's digest (the length when it has
    /// none), FlushToDisk, rename to the final path. -1 when the copy does not match.</summary>
    async ValueTask<long> CopyAcrossAsync(RootMoveFile f, string src, string dst, byte[] buffer, CancellationToken cancel)
    {
        string tmp = TransferDisk.MovePath(Record.ToPath, f.Id);
        Directory.CreateDirectory(Path.GetDirectoryName(tmp)!);
        using IncrementalHash? hash = f.Integrity.IsSet ? TransferDisk.NewHash(f.Integrity.Kind) : null;
        long length, pos = 0;
        using (SafeFileHandle s = await TransferDisk.LadderAsync(static p => File.OpenHandle(p, FileMode.Open, FileAccess.Read,
                   FileShare.Read, FileOptions.Asynchronous | FileOptions.SequentialScan), src, cancel).ConfigureAwait(false))
        using (SafeFileHandle d = File.OpenHandle(tmp, FileMode.Create, FileAccess.ReadWrite, FileShare.None, FileOptions.Asynchronous))
        {
            length = RandomAccess.GetLength(s);
            RandomAccess.SetLength(d, length);
            while (pos < length)
            {
                int n = await RandomAccess.ReadAsync(s, buffer.AsMemory(0, (int)Math.Min(buffer.Length, length - pos)), pos, cancel).ConfigureAwait(false);
                if (n <= 0) break;
                hash?.AppendData(buffer, 0, n);
                await RandomAccess.WriteAsync(d, buffer.AsMemory(0, n), pos, cancel).ConfigureAwait(false);
                pos += n;
            }
            RandomAccess.FlushToDisk(d);
        }
        if (pos != length || (hash is not null && !TransferDisk.Matches(hash, f.Integrity, reset: true)))
        {
            TransferDisk.TryDelete(tmp);
            return -1;
        }
        await TransferDisk.LadderAsync(t => { File.Move(t, dst, overwrite: true); return true; }, tmp, cancel).ConfigureAwait(false);
        return length;
    }

    // ── Verify ───────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>Count and byte sum: every row's file that reached the target has the length of its source (where the
    /// source is still there, another volume). The record's counts become the target's.</summary>
    bool Verify(out string why)
    {
        why = "";
        RootMoveRecord r = Record;
        if (r.Mode != RootMoveMode.Move) return true;
        int files = 0;
        long bytes = 0;
        foreach (RootMoveFile f in _files)
        {
            string? src = TransferDisk.UnderRoot(r.FromPath, f.FinalPath);
            string? dst = TransferDisk.UnderRoot(r.ToPath, f.FinalPath);
            if (src is null || dst is null) continue;
            var target = new FileInfo(dst);
            if (!target.Exists) continue;                                             // missing or left behind: logged
            if (!_sameVolume && File.Exists(src) && new FileInfo(src).Length != target.Length)
            {
                why = f.Id + " differs in length";
                return false;
            }
            files++;
            bytes += target.Length;
        }
        Set(r with { FilesDone = files, BytesDone = bytes }, checkpoint: false);
        if (bytes != r.BytesTotal)
            Log.Info(TransferDisk.LogCategory, string.Create(CultureInfo.InvariantCulture,
                $"move root={r.RootId} verified files={files} bytes={bytes} of {r.BytesTotal} measured at prepare"));
        return true;
    }

    // ── Undo (a failure or a cancel before Swap) ─────────────────────────────────────────────────────────────────────

    void Undo()
    {
        RootMoveRecord r = Record;
        foreach (RootMoveFile f in _files)
        {
            string? src = TransferDisk.UnderRoot(r.FromPath, f.FinalPath);
            string? dst = TransferDisk.UnderRoot(r.ToPath, f.FinalPath);
            if (src is null || dst is null || !File.Exists(dst)) continue;
            try
            {
                if (_sameVolume)
                {
                    if (File.Exists(src)) continue;                                   // not ours: a file that was there before
                    Directory.CreateDirectory(Path.GetDirectoryName(src)!);
                    File.Move(dst, src);
                }
                else if (File.Exists(src)) File.Delete(dst);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn(TransferDisk.LogCategory, "move root=" + r.RootId + " could not undo " + f.Id, ex);
            }
        }
        string staging = TransferDisk.StagingDir(r.ToPath);
        try
        {
            if (Directory.Exists(staging))
                foreach (string tmp in Directory.EnumerateFiles(staging, "*" + TransferDisk.MoveExtension)) TransferDisk.TryDelete(tmp);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        TransferDisk.RemoveEmptyFolders(staging);
        // the marker goes only when nothing else is left in the target
        try
        {
            TransferDisk.RemoveEmptyFolders(r.ToPath);
            if (Directory.Exists(r.ToPath))
            {
                bool onlyMarker = true;
                foreach (string entry in Directory.EnumerateFileSystemEntries(r.ToPath))
                    if (!string.Equals(Path.GetFileName(entry), TransferDisk.MarkerFile, StringComparison.OrdinalIgnoreCase)) { onlyMarker = false; break; }
                if (onlyMarker)
                {
                    TransferDisk.TryDelete(Path.Combine(r.ToPath, TransferDisk.MarkerFile));
                    TransferDisk.RemoveEmptyFolders(r.ToPath);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    // ── Delete (after Swap) ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The files the rows name under the old path, then its .staging, then the marker, then empty folders. A file
    /// the rows do not name stays. Start empty and keep: nothing. Without the marker: nothing, logged.</summary>
    void DeleteOld()
    {
        RootMoveRecord r = Record;
        if (r.Mode == RootMoveMode.StartEmptyKeepOld || !Directory.Exists(r.FromPath)) return;
        if (!TransferDisk.HasMarker(r.FromPath))
        {
            Log.Warn(TransferDisk.LogCategory, "move root=" + r.RootId + " old folder has no marker: nothing deleted");
            return;
        }
        foreach (RootMoveFile f in _files)
        {
            string? src = TransferDisk.UnderRoot(r.FromPath, f.FinalPath);
            if (src is null || !File.Exists(src)) continue;
            File.Delete(src);
        }
        string staging = TransferDisk.StagingDir(r.FromPath);
        if (Directory.Exists(staging))
        {
            foreach (string file in Directory.EnumerateFiles(staging)) File.Delete(file);
            TransferDisk.RemoveEmptyFolders(staging);
        }
        File.Delete(Path.Combine(r.FromPath, TransferDisk.MarkerFile));
        TransferDisk.RemoveEmptyFolders(r.FromPath);
        Log.Info(TransferDisk.LogCategory, "move root=" + r.RootId + " old folder cleared");
    }
}
