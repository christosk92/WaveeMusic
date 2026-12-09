// ── AiLyrics/AiLyrics.Pack.cs ────────────────────────────────────────────────────────────────────────────────────────
// PackManifest, PackFile, SetupError, SetupException, DownloadProgress, Pack, PackProvider
//
// Role: HOST (the provider's calls run on the transfer engine's threads; nothing here touches UI state)
//
// The one-time download (plan §5) runs on the transfer engine (transfer plan §14.3): each pack file is one transfer of
// the "ai-lyrics" provider, under the "ai-lyrics" root (the AI folder itself, so the engine's .staging folder is on the
// same volume as the models). Everything is pinned by the embedded manifest (AiLyrics.PackManifest.cs): sizes and
// SHA-256 of the two runtime wheels (PyPI) and every model file (models.cproducts.dev, 64 MiB parts).
//
//   the engine  fetches, resumes (HTTP Range from the last durable point), checks each 64 MiB part's SHA-256 as it
//               completes and the whole file's before the commit, waits behind its gates (offline, disk, battery
//               saver) and retries; the plan below tells it the parts and the digests
//   commit      PackProvider.CommitAsync moves a model into place or unpacks a wheel (InstallOne), then records it
//   atomic      installed.json records what is verified; a file is "installed" only when listed there with its hash

using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

namespace Wavee;

public static partial class AiLyrics
{
    public sealed class SetupException(SetupError kind, string detail) : Exception(detail)
    {
        public SetupError Kind { get; } = kind;

        /// <summary>The pack file (<see cref="PackFile.Name"/>) being fetched or installed when it failed; "" = before any
        /// file (offline, no room on the disk). The host maps it to a language (<see cref="PackManifest.LanguageOfFile"/>).</summary>
        public string FileName { get; init; } = "";
    }

    public enum DownloadPhase { Checking, Downloading, Verifying, Installing }

    /// <summary>Overall progress across every file being fetched. <see cref="Label"/> names the part in plain words.
    /// <see cref="Waiting"/> says why nothing moves (the engine's gate in words: "No connection", "Not enough space"); ""
    /// while bytes move.</summary>
    public readonly record struct DownloadProgress(DownloadPhase Phase, long Done, long Total, double BytesPerSecond, string Label,
        string Waiting = "");

    public sealed record PackPart(string Path, long Bytes, string Sha256);

    /// <summary>One downloadable unit: a model file (one or more parts on the model host) or a runtime wheel (one URL,
    /// unpacked after verification).</summary>
    public sealed record PackFile(string Name, long Bytes, string Sha256, IReadOnlyList<PackPart> Parts, string? Url = null,
        IReadOnlyList<string>? Extract = null, string? ExtractDir = null, string Label = "")
    {
        public bool IsWheel => Url is not null;
    }

    public sealed class PackManifest
    {
        public int Version { get; init; }
        public string Base { get; init; } = "";
        public IReadOnlyList<PackFile> Runtime { get; init; } = [];
        public IReadOnlyList<PackFile> Common { get; init; } = [];
        public IReadOnlyDictionary<string, IReadOnlyList<PackFile>> Languages { get; init; } = new Dictionary<string, IReadOnlyList<PackFile>>();

        /// <summary>The pack's languages in the manifest's order (en, es, nl, ko, ja). The ONE language order: the Settings
        /// list of every theme and the installed-languages setting (whose first is the language loaded first) follow it.</summary>
        public IReadOnlyList<string> LanguageOrder { get; init; } = [];

        /// <summary>The language whose files include <paramref name="fileName"/>; "" for a shared file (a runtime wheel,
        /// the separator) or an unknown name.</summary>
        public string LanguageOfFile(string fileName)
        {
            if (fileName.Length == 0) return "";
            foreach (string l in LanguageOrder)
                foreach (var f in Languages[l])
                    if (string.Equals(f.Name, fileName, StringComparison.OrdinalIgnoreCase)) return l;
            return "";
        }

        static PackManifest? s_embedded;
        public static PackManifest Embedded => s_embedded ??= Parse(PackManifestJson);

        public static PackManifest Parse(string json)
        {
            using var d = JsonDocument.Parse(json);
            var r = d.RootElement;
            static IReadOnlyList<PackFile> Files(JsonElement arr)
            {
                var list = new List<PackFile>();
                foreach (var f in arr.EnumerateArray())
                {
                    var parts = new List<PackPart>();
                    foreach (var p in f.GetProperty("parts").EnumerateArray())
                        parts.Add(new PackPart(p.GetProperty("path").GetString()!, p.GetProperty("bytes").GetInt64(), p.GetProperty("sha256").GetString()!));
                    list.Add(new PackFile(f.GetProperty("name").GetString()!, f.GetProperty("bytes").GetInt64(), f.GetProperty("sha256").GetString()!, parts));
                }
                return list;
            }
            var runtime = new List<PackFile>();
            foreach (var w in r.GetProperty("runtime").EnumerateArray())
            {
                List<string>? extract = null;
                if (w.TryGetProperty("extract", out var ex)) { extract = []; foreach (var e in ex.EnumerateArray()) extract.Add(e.GetString()!); }
                string? dir = w.TryGetProperty("extractDir", out var ed) ? ed.GetString() : null;
                runtime.Add(new PackFile(w.GetProperty("id").GetString()!, w.GetProperty("bytes").GetInt64(), w.GetProperty("sha256").GetString()!,
                    [], w.GetProperty("url").GetString(), extract, dir, w.GetProperty("label").GetString() ?? ""));
            }
            var langs = new Dictionary<string, IReadOnlyList<PackFile>>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>();
            foreach (var l in r.GetProperty("languages").EnumerateObject())
            {
                string code = l.Name.ToLowerInvariant();
                if (!langs.ContainsKey(code)) order.Add(code);
                langs[code] = Files(l.Value.GetProperty("files"));
            }
            return new PackManifest
            {
                Version = r.GetProperty("version").GetInt32(), Base = r.GetProperty("base").GetString()!,
                Runtime = runtime, Common = Files(r.GetProperty("common")), Languages = langs, LanguageOrder = order,
            };
        }

        /// <summary>The pack file named <paramref name="name"/> (a runtime id or a model file name); null when the manifest
        /// has none.</summary>
        public PackFile? Find(string name)
        {
            foreach (var f in Runtime) if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
            foreach (var f in Common) if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
            foreach (string l in LanguageOrder)
                foreach (var f in Languages[l])
                    if (string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)) return f;
            return null;
        }

        /// <summary>What a set of languages needs, runtime first.</summary>
        public IReadOnlyList<PackFile> FilesFor(IEnumerable<string> languages)
        {
            var all = new List<PackFile>(Runtime);
            all.AddRange(Common);
            foreach (string l in languages) if (Languages.TryGetValue(l, out var fs)) all.AddRange(fs);
            return all;
        }
    }

    public static class Pack
    {
        static string InstalledPath => Path.Combine(Root, "installed.json");

        /// <summary>file name (or runtime id) -> SHA-256 of what is verified and in place.</summary>
        public static Dictionary<string, string> Installed()
        {
            try
            {
                if (!File.Exists(InstalledPath)) return new(StringComparer.OrdinalIgnoreCase);
                using var d = JsonDocument.Parse(File.ReadAllText(InstalledPath));
                var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var p in d.RootElement.EnumerateObject()) map[p.Name] = p.Value.GetString() ?? "";
                return map;
            }
            catch (Exception ex) when (ex is IOException or JsonException or UnauthorizedAccessException) { return new(StringComparer.OrdinalIgnoreCase); }
        }

        /// <summary>Two pack files commit at once on the engine (its host window starts at 2): installed.json is read,
        /// changed and written under this lock.</summary>
        static readonly object s_installedLock = new();

        /// <summary>Records <paramref name="f"/> as verified and in place.</summary>
        internal static void MarkInstalled(PackFile f)
        {
            lock (s_installedLock)
            {
                var installed = Installed();
                installed[f.Name] = f.Sha256;
                SaveInstalled(installed);
            }
        }

        static void SaveInstalled(Dictionary<string, string> map)
        {
            Directory.CreateDirectory(Root);
            string tmp = InstalledPath + ".tmp";
            using (var fs = File.Create(tmp))
            using (var w = new Utf8JsonWriter(fs, new JsonWriterOptions { Indented = true }))
            {
                w.WriteStartObject();
                foreach (var (k, v) in map) w.WriteString(k, v);
                w.WriteEndObject();
            }
            File.Move(tmp, InstalledPath, overwrite: true);
        }

        /// <summary>Files of <paramref name="needed"/> that are not verified and in place.</summary>
        public static List<PackFile> Missing(IReadOnlyList<PackFile> needed)
        {
            var installed = Installed();
            var missing = new List<PackFile>();
            foreach (var f in needed)
            {
                bool ok = installed.TryGetValue(f.Name, out var sha) && sha == f.Sha256;
                if (ok && !f.IsWheel) ok = File.Exists(Path.Combine(ModelsDir, f.Name)) && new FileInfo(Path.Combine(ModelsDir, f.Name)).Length == f.Bytes;
                if (ok && f.IsWheel) ok = File.Exists(Path.Combine(RuntimeDir, "onnxruntime.dll")) || f.Name != "onnxruntime";
                if (!ok) missing.Add(f);
            }
            return missing;
        }

        public static long DownloadBytes(IReadOnlyList<PackFile> files) { long n = 0; foreach (var f in files) n += f.Bytes; return n; }

        /// <summary>Puts a verified file in place: a model moves into <see cref="ModelsDir"/>, a wheel unpacks into
        /// <see cref="RuntimeDir"/> and its archive is deleted. <paramref name="partial"/> is the engine's staged file.</summary>
        internal static void InstallOne(PackFile f, string partial)
        {
            if (!f.IsWheel)
            {
                string dst = Path.Combine(ModelsDir, f.Name);
                Directory.CreateDirectory(ModelsDir);
                LoadedModels.DeleteCompiled(dst);                           // a new file needs a new NPU compile
                File.Move(partial, dst, overwrite: true);
                return;
            }
            Directory.CreateDirectory(RuntimeDir);
            using (var zip = System.IO.Compression.ZipFile.OpenRead(partial))
            {
                foreach (var e in zip.Entries)
                {
                    if (e.FullName.EndsWith('/')) continue;
                    bool take = f.Extract is not null ? f.Extract.Contains(e.FullName)
                        : f.ExtractDir is not null && e.FullName.StartsWith(f.ExtractDir, StringComparison.Ordinal)
                          && !e.FullName.EndsWith(".py", StringComparison.Ordinal) && !e.FullName.Contains("__pycache__", StringComparison.Ordinal);
                    if (!take) continue;
                    string dst = Path.Combine(RuntimeDir, Path.GetFileName(e.FullName));
                    string tmp = dst + ".tmp";
                    e.ExtractToFile(tmp, overwrite: true);
                    try { File.Move(tmp, dst, overwrite: true); }
                    catch (IOException) when (SameContent(tmp, dst))
                    {
                        // a download again after a deferred remove: this runtime DLL is still loaded in this process,
                        // and it is byte-for-byte the file just unpacked, so the loaded copy stays
                        File.Delete(tmp);
                    }
                }
            }
            File.Delete(partial);
        }

        /// <summary>Same length and SHA-256. A file this process has loaded (a runtime DLL) is still readable; anything
        /// that cannot be read counts as different.</summary>
        public static bool SameContent(string a, string b)
        {
            try
            {
                if (!File.Exists(a) || !File.Exists(b) || new FileInfo(a).Length != new FileInfo(b).Length) return false;
                return HashOf(a).AsSpan().SequenceEqual(HashOf(b));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return false; }

            static byte[] HashOf(string path)
            {
                using var s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 20);
                return SHA256.HashData(s);
            }
        }

        /// <summary>Deletes one language's model files, their compiled NPU caches and their installed.json entries. Runs
        /// on the worker once that language's sessions are unloaded. A file that cannot be deleted is logged and left;
        /// it is no longer listed as installed, so a later download replaces it.</summary>
        public static void RemoveLanguage(string language)
        {
            if (!PackManifest.Embedded.Languages.TryGetValue(language, out var files)) return;
            lock (s_installedLock) RemoveLanguageFiles(files);
            Log.Info("ai-lyrics", $"ai.remove.language language={language} files={files.Count}");
        }

        static void RemoveLanguageFiles(IReadOnlyList<PackFile> files)
        {
            var installed = Installed();
            foreach (var f in files)
            {
                string path = Path.Combine(ModelsDir, f.Name);
                try
                {
                    if (Directory.Exists(ModelsDir)) LoadedModels.DeleteCompiled(path);
                    File.Delete(path);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("ai-lyrics", $"ai.remove.language file={f.Name} failed", ex); }
                installed.Remove(f.Name);
            }
            try { SaveInstalled(installed); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("ai-lyrics", "ai.remove.language installed.json not saved", ex); }
        }

        /// <summary>Deletes every downloaded file and result. A runtime DLL already loaded in this process cannot be
        /// deleted: the folder is then marked and cleared on the next start (<see cref="FinishPendingRemoval"/>).</summary>
        public static bool Remove()
        {
            try { if (Directory.Exists(Root)) Directory.Delete(Root, recursive: true); return true; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                try { File.Delete(InstalledPath); } catch (IOException) { }
                try { Directory.CreateDirectory(Root); File.WriteAllText(Path.Combine(Root, ".remove"), "1"); } catch (IOException) { }
                return false;
            }
        }

        /// <summary>Completes a removal that a loaded runtime blocked last session. Call before anything loads it.</summary>
        public static void FinishPendingRemoval()
        {
            try
            {
                if (File.Exists(Path.Combine(Root, ".remove"))) Directory.Delete(Root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("ai-lyrics", "pending removal failed", ex); }
        }

        /// <summary>Bytes the downloaded files and caches use now.</summary>
        public static long DiskUsed()
        {
            try
            {
                if (!Directory.Exists(Root)) return 0;
                long n = 0;
                foreach (var f in new DirectoryInfo(Root).EnumerateFiles("*", SearchOption.AllDirectories)) n += f.Length;
                return n;
            }
            catch (IOException) { return 0; }
        }
    }

    /// <summary>The pack on the transfer engine (transfer plan §14.3). Each <see cref="PackFile"/> is one transfer: a
    /// model's parts are its sources (contiguous, each with its own digest), a wheel is one source, and the whole file's
    /// SHA-256 is the plan's integrity. The engine fetches, resumes, verifies and waits; the commit puts the file in place
    /// exactly as the old downloader did once its last byte was checked.</summary>
    internal sealed class PackProvider : ITransferProvider
    {
        public const string ProviderId = "ai-lyrics", RootId = "ai-lyrics";

        /// <summary>The one group of the pack's transfers: one download at a time (the host's rule).</summary>
        public const string GroupId = "ai-lyrics";

        public string Id => ProviderId;

        public TransferProviderFacts Facts { get; } = new()
        {
            WireClient = "ai-lyrics",                 // the Wire log's client name of the pack's downloads
            CountsAgainstQuota = false,               // a pack is not offline music
            ResumesAfterRestart = false,              // a restart shows the card's Paused state: the user resumes it
        };

        public static TransferRequest RequestOf(PackFile f, string groupLabel, GateOverride gates) => new()
        {
            Id = new TransferId("ai-lyrics:" + f.Sha256), ProviderId = ProviderId, RootId = RootId,
            GroupId = GroupId, GroupLabel = groupLabel, Label = f.IsWheel ? f.Label : f.Name,
            LengthHint = f.Bytes, Override = gates, Payload = f.Name,
        };

        public ValueTask<TransferPlan> PlanTransferAsync(TransferRequest request, CancellationToken ct)
        {
            PackManifest m = PackManifest.Embedded;
            PackFile f = m.Find(request.Payload)
                ?? throw new TransferFaultException(TransferFault.Gone, "not in the manifest: " + request.Payload);
            var sources = new List<SourceUrl>(f.IsWheel ? 1 : f.Parts.Count);
            if (f.IsWheel) sources.Add(new SourceUrl { Url = new Uri(f.Url!), Offset = 0, Length = f.Bytes });
            else
            {
                long at = 0;
                foreach (PackPart p in f.Parts)
                {
                    sources.Add(new SourceUrl { Url = new Uri(m.Base + p.Path), Offset = at, Length = p.Bytes, Part = Integrity.Sha256(p.Sha256) });
                    at += p.Bytes;
                }
            }
            return new(new TransferPlan
            {
                Length = f.Bytes, Integrity = Integrity.Sha256(f.Sha256), Sources = sources, Stamp = f.Sha256,
                // on disk once installed: a wheel unpacks to about 2.5x (3x counted), a model gets its compiled NPU cache
                // (2x); the file itself is one of them
                CommitExtraBytes = f.IsWheel ? f.Bytes * 2 : f.Bytes,
            });
        }

        public ValueTask<CommitResult> CommitAsync(TransferRequest request, StagedFile staged, CancellationToken ct)
        {
            if (PackManifest.Embedded.Find(request.Payload) is not { } f)
                return new(new CommitResult(CommitOutcome.Rejected, Detail: "not in the manifest: " + request.Payload));
            try
            {
                // the user downloads again: a removal deferred by a loaded runtime DLL no longer applies
                try { File.Delete(Path.Combine(Root, ".remove")); } catch (IOException) { } catch (UnauthorizedAccessException) { }
                Pack.InstallOne(f, staged.Path);
                Pack.MarkInstalled(f);
                return new(new CommitResult(CommitOutcome.Committed, StoredBytes: f.Bytes));
            }
            catch (InvalidDataException ex) { return new(new CommitResult(CommitOutcome.Corrupt, Detail: ex.Message)); }   // a wheel that does not open
            catch (IOException ex) when ((uint)ex.HResult is 0x80070020 or 0x80070021)                                     // sharing or lock violation
            {
                return new(new CommitResult(CommitOutcome.Busy, Detail: ex.Message));
            }
        }

        public ValueTask<bool> IsCommittedAsync(TransferRequest request, CancellationToken ct)
            => new(Pack.Installed().TryGetValue(request.Payload, out string? sha) && sha.Length > 0
                   && request.Id.Value.EndsWith(sha, StringComparison.OrdinalIgnoreCase));
    }
}
