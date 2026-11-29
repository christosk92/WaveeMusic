using System.Globalization;
using System.Text;
using FluentGpu.Localization;

namespace Wavee;

internal static partial class HostSearch
{
    enum Shortcut : byte
    {
        None, Liked, Daylist, Dj, DiscoverWeekly, ReleaseRadar, OnRepeat, RepeatRewind, DailyMix, Recent, MostPlayed,
    }

    // Exact phrases recognized by the resolver in the three shipped languages. Provider display names are
    // considered separately from this vocabulary, so a localized shortcut does not depend on account locale.
    static readonly (Shortcut Shortcut, string[] Names)[] s_shortcuts =
    [
        (Shortcut.Liked, ["liked songs", "my liked songs", "nummers die je leuk vindt", "mijn favoriete nummers", "좋아요 표시한 곡", "내가 좋아요 표시한 곡"]),
        (Shortcut.Daylist, ["daylist", "my daylist", "your daylist", "mijn daylist", "jouw daylist", "데이리스트", "내 데이리스트"]),
        (Shortcut.Dj, ["dj", "my dj", "your dj", "ai dj", "mijn dj", "jouw dj", "내 dj", "ai 디제이"]),
        (Shortcut.DiscoverWeekly, ["discover weekly", "ontdekkingslijst", "디스커버 위클리", "주간 추천곡"]),
        (Shortcut.ReleaseRadar, ["release radar", "releaseradar", "릴리스 레이더", "신곡 레이더"]),
        (Shortcut.OnRepeat, ["on repeat", "op herhaling", "반복 재생", "온 리핏"]),
        (Shortcut.RepeatRewind, ["repeat rewind", "terugspoelen en herhalen", "리핏 리와인드", "다시 듣기"]),
        (Shortcut.Recent, ["recently played", "what i was just playing", "last played", "onlangs afgespeeld", "wat ik net afspeelde", "최근 재생한 항목", "방금 재생한 곡"]),
        (Shortcut.MostPlayed, ["most played playlist", "my most played playlist", "that playlist i keep playing",
            "meest afgespeelde afspeellijst", "mijn meest afgespeelde afspeellijst", "가장 많이 재생한 플레이리스트", "내가 가장 많이 들은 플레이리스트"]),
    ];

    static string LikedTitle() => Loc.Get(Strings.Detail.LikedSongs);

    static string NameOf(string text)
    {
        string words = text.Normalize(NormalizationForm.FormKC).Trim();
        if (words.StartsWith("play ", StringComparison.OrdinalIgnoreCase)) words = words[5..].Trim();
        if (words.StartsWith("speel ", StringComparison.OrdinalIgnoreCase)) words = words[6..].Trim();
        if (words.EndsWith(" 재생", StringComparison.Ordinal)) words = words[..^3].Trim();
        return words.Length == 0 ? text : words;
    }

    static (Shortcut Role, int Mix) RoleOf(string text)
    {
        string words = NameOf(text);
        foreach (var (shortcut, names) in s_shortcuts)
            foreach (string name in names)
                if (Equal(words, name)) return (shortcut, 0);

        ReadOnlySpan<string> prefixes = ["daily mix ", "my daily mix ", "dagelijkse mix ", "데일리 믹스 ", "데일리 믹스"];
        foreach (string prefix in prefixes)
            if (words.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                && int.TryParse(words.AsSpan(prefix.Length), NumberStyles.None, CultureInfo.InvariantCulture, out int n)
                && n is >= 1 and <= 6)
                return (Shortcut.DailyMix, n);

        return (Shortcut.None, 0);
    }
}
