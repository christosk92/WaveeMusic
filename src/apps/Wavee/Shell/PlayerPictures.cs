// ── Shell/PlayerPictures.cs ──────────────────────────────────────────────────────────────
// PlayerPicture: one picture of a player, and the one list both players offer
//
// Role: CORE
//
// The full-screen and the mini player show the same pictures under the same names in the same order: the cover and what it can stand in, the Canvas, the
// artist's photo, then the visualizers. Each player remembers its own choice (`Prefs.Stage`, `MiniPlayer`).

namespace Wavee;

/// <summary>One picture; a visualizer names which.</summary>
public readonly record struct PlayerPicture(Stage.PictureKind Kind, Visualizer.Kind Face = default)
{
    public bool IsFace => Kind == Stage.PictureKind.Visualizer;

    /// <summary>Its name, as a word key.</summary>
    public string NameKey => IsFace ? Visualizer.NameKey(Face) : Stage.PictureRules.NameKey(Kind);

    /// <summary>The key of the part that draws it.</summary>
    public string Key => IsFace ? "viz:" + (int)Face : "picture:" + (int)Kind;
}

/// <summary>The list of pictures.</summary>
public static class PlayerPictures
{
    static readonly Stage.PictureKind[] s_covers =
        [Stage.PictureKind.Cover, Stage.PictureKind.Vinyl, Stage.PictureKind.Cd, Stage.PictureKind.Cassette, Stage.PictureKind.Reel, Stage.PictureKind.Canvas, Stage.PictureKind.Artist];

    static readonly PlayerPicture[] s_all = Build(video: false), s_withVideo = Build(video: true);

    /// <summary>How many stand before the visualizers.</summary>
    public static int Covers(bool video) => s_covers.Length + (video ? 1 : 0);

    /// <summary>The most pictures there are.</summary>
    public static int Most => s_withVideo.Length;

    /// <summary>Every picture in its order; with <paramref name="video"/> the song's music video stands after the photo. The caller only reads it.</summary>
    public static PlayerPicture[] List(bool video) => video ? s_withVideo : s_all;

    /// <summary>Where <paramref name="picture"/> stands in the list without a video; -1 = not in it.</summary>
    public static int IndexOf(PlayerPicture picture) => Array.IndexOf(s_all, picture.IsFace ? new PlayerPicture(picture.Kind, Visualizer.Catalog.Successor(picture.Face)) : picture);

    /// <summary>The names as word keys, in the list's order: the Settings page's choices.</summary>
    public static string[] NameKeys() => Array.ConvertAll(s_all, static p => p.NameKey);

    // ── the mini player's stored number (`Platform.Keys.MiniPlayerFace`) ───────────────────────────────────────────
    // The first eight are the pictures the mini player had of its own; 1 was the lyrics, which have the drawer now, and 3 its own spectrum, which is the
    // Bars visualizer. An older version reads a number it does not know as the cover.

    const int StoredLyrics = 1, StoredSpectrum = 3, StoredArtist = 8, StoredFaces = 16;

    static readonly Stage.PictureKind[] s_stored =
        [Stage.PictureKind.Cover, Stage.PictureKind.Cover, Stage.PictureKind.Canvas, Stage.PictureKind.Visualizer, Stage.PictureKind.Vinyl, Stage.PictureKind.Cd, Stage.PictureKind.Cassette, Stage.PictureKind.Reel, Stage.PictureKind.Artist];

    /// <summary>The stored number was the lyrics picture: they open in the drawer.</summary>
    public static bool WasLyrics(int stored) => stored == StoredLyrics;

    public static PlayerPicture FromStored(int stored)
        => stored >= StoredFaces ? new PlayerPicture(Stage.PictureKind.Visualizer, (Visualizer.Kind)Visualizer.Catalog.Coerce(stored - StoredFaces))
            : stored == StoredSpectrum ? new PlayerPicture(Stage.PictureKind.Visualizer, Visualizer.Kind.Bars)
            : new PlayerPicture((uint)stored < (uint)s_stored.Length ? s_stored[stored] : Stage.PictureKind.Cover);

    public static int ToStored(PlayerPicture picture)
        => picture.IsFace ? StoredFaces + (int)picture.Face : picture.Kind == Stage.PictureKind.Artist ? StoredArtist : Math.Max(0, Array.IndexOf(s_stored, picture.Kind));

    static PlayerPicture[] Build(bool video)
    {
        var list = new List<PlayerPicture>(s_covers.Length + 1 + Visualizer.Catalog.ShownCount);
        foreach (var kind in s_covers) list.Add(new PlayerPicture(kind));
        if (video) list.Add(new PlayerPicture(Stage.PictureKind.Video));
        foreach (var face in Visualizer.Catalog.Shown) list.Add(new PlayerPicture(Stage.PictureKind.Visualizer, face));
        return list.ToArray();
    }
}
