using System.Text.Json;
using System.Text.Json.Serialization;
using FluentGpu.Signals;
using Wavee.Sdk;

namespace Wavee;

internal sealed record SavedRadioStation(RadioStationResult Station, bool Saved, long LastTunedAt);
internal sealed record RadioLibraryDocument(int Version, SavedRadioStation[] Entries);

/// <summary>Station identity, favorites and listening history on this PC. Directory availability never gates this file.</summary>
internal static class RadioLibrary
{
    const int DocumentVersion = 1;
    const int RecentLimit = 40;
    const int FileLimit = 8 * 1024 * 1024;

    static readonly Signal<SavedRadioStation[]> s_entries = new([]);
    static readonly Dictionary<string, RadioStationResult> s_opened = new(StringComparer.Ordinal);
    static string? s_profile;

    public static IReadOnlyList<SavedRadioStation> Entries => s_entries.Value;

    public static void Load()
    {
        string profile = Platform.LocalFolder;
        if (s_profile == profile) return;
        s_profile = profile;
        s_opened.Clear();
        string path = FilePath;
        try
        {
            if (Platform.Args.Fake || !File.Exists(path) || new FileInfo(path).Length > FileLimit)
            {
                s_entries.Value = [];
                return;
            }
            using var stream = File.OpenRead(path);
            var document = JsonSerializer.Deserialize(stream, RadioLibraryJsonContext.Default.RadioLibraryDocument);
            s_entries.Value = document is { Version: DocumentVersion, Entries: { } entries }
                ? entries.Where(x => x?.Station is { } station && Valid(station)).DistinctBy(x => x.Station.Id).ToArray()
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warn("radio.library", "read failed " + ex.GetType().Name);
            s_entries.Value = [];
        }
    }

    static string FilePath => Path.Combine(Platform.LocalFolder, "radio-stations.json");

    public static RadioStationResult? Find(string id)
        => s_opened.GetValueOrDefault(id) ?? s_entries.Peek().FirstOrDefault(x => x.Station.Id == id)?.Station;

    public static bool IsSaved(string id)
        => Array.Exists(s_entries.Value, x => x.Station.Id == id && x.Saved);

    public static void Remember(RadioStationResult station)
    {
        if (s_opened.Count >= 128 && !s_opened.ContainsKey(station.Id)) s_opened.Remove(s_opened.Keys.First());
        s_opened[station.Id] = station;
    }

    public static bool ToggleSaved(RadioStationResult station)
        => Update(station, saved: !IsSaved(station.Id), tunedAt: null);

    public static bool Save(RadioStationResult station) => Update(station, saved: true, tunedAt: null);

    public static void RecordPlayingStation(RadioStationResult station)
    {
        Load();
        _ = Update(station, saved: null, tunedAt: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
    }

    public static RadioStationResult Create(string text, string name)
    {
        Uri url = new(text.Trim(), UriKind.Absolute);
        string address = url.AbsoluteUri;
        RadioStationResult? previous = s_entries.Peek().FirstOrDefault(x => x.Station.StreamUrl == address)?.Station;
        string title = string.IsNullOrWhiteSpace(name) ? previous?.Name ?? url.Host : name.Trim();
        return previous is not null ? previous with { Name = title }
            : new RadioStationResult("local-" + Guid.NewGuid().ToString("D"), title, address, null, null, null, null, null, null, null);
    }

    public static bool Valid(RadioStationResult station)
        => !string.IsNullOrWhiteSpace(station.Name) && ValidId(station.Id) && IsWebUrl(station.StreamUrl);

    public static bool ValidId(string? id)
        => Guid.TryParseExact(id, "D", out _) || (id?.StartsWith("local-", StringComparison.Ordinal) == true && Guid.TryParseExact(id.AsSpan(6), "D", out _));

    public static bool IsWebUrl(string? text)
        => text is { Length: > 0 and <= 4096 } && Uri.TryCreate(text.Trim(), UriKind.Absolute, out var u)
            && u.Scheme is "http" or "https" && u.Host.Length > 0 && u.UserInfo.Length == 0;

    static bool Update(RadioStationResult station, bool? saved, long? tunedAt)
    {
        if (!Valid(station)) return false;
        var old = s_entries.Peek();
        var prior = Array.Find(old, x => x.Station.Id == station.Id);
        var next = new SavedRadioStation(station, saved ?? prior?.Saved ?? false, tunedAt ?? prior?.LastTunedAt ?? 0);
        List<SavedRadioStation> entries = [next, .. old.Where(x => x.Station.Id != next.Station.Id)];
        int recent = 0;
        var updated = entries.OrderByDescending(x => x.LastTunedAt)
            .Where(x => x.Saved || (x.LastTunedAt > 0 && recent++ < RecentLimit)).ToArray();
        if (!Persist(updated)) return false;
        Remember(station);
        s_entries.Value = updated;
        return true;
    }

    static bool Persist(SavedRadioStation[] entries)
    {
        if (Platform.Args.Fake) return true;
        string path = FilePath;
        string temp = path + ".tmp";
        try
        {
            Directory.CreateDirectory(Platform.LocalFolder);
            using (var stream = File.Create(temp))
            {
                JsonSerializer.Serialize(stream, new RadioLibraryDocument(DocumentVersion, entries), RadioLibraryJsonContext.Default.RadioLibraryDocument);
                if (stream.Length > FileLimit) return false;
                stream.Flush(flushToDisk: true);
            }
            File.Move(temp, path, overwrite: true);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Warn("radio.library", "write failed " + ex.GetType().Name);
            return false;
        }
        finally
        {
            try { File.Delete(temp); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Log.Warn("radio.library", "temp cleanup failed " + ex.GetType().Name);
            }
        }
    }
}

[JsonSerializable(typeof(RadioLibraryDocument))]
internal partial class RadioLibraryJsonContext : JsonSerializerContext;
