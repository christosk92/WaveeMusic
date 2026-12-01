namespace Wavee.Sdk;

/// <summary>Optional matching of live stream metadata to recent broadcaster playout data.</summary>
public static class RadioCues
{
    public const string Capability = "radio-cues";
}

/// <summary>A cue taken from the audio stream the listener is hearing.</summary>
public sealed record RadioCueRequest(string StreamUrl, string Title, string? Artist);

/// <summary>A matching broadcaster playout, including any verified catalog and artwork links.</summary>
public sealed record RadioCueResult(string Title, string? Artist, string? ArtworkUrl, string? SpotifyTrackUri,
    string? Isrc, long? BroadcastAtUnixMs);
