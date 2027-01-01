// ── Themes/Common/CommonRowsLanding.cs — a podcast's list in the moment Spotify says what its episodes are (every structure's show page) ────────
//
// The list is there before its episodes' words. When they land, months head it, and a place says another thing than a frame before:
//
//   before   [blank label] [card] [row] [row] [row] [row]                [row]    [row] …
//   after    [December]    [card] [row] [row] [row] [November's heading] [card]   [row] …
//
//   · A ROW THAT STAYS A ROW keeps its slot and its place. Where its words need more room it grows to them (each structure's own recipe), and the rows under it
//     ride along.
//   · A ROW THAT BECOMES ITS MONTH'S CARD, or a card that becomes a row: the slot swaps what it holds, as the parts of two tiers do, and eases its height.
//   · A ROW THAT GIVES WAY TO A HEADING: the list draws its places by kind, so another slot takes this one, as tall as a heading at once, and all under it
//     would step up. They start from where they stood and glide; the heading fades in.
//   · THE END OF THE LIST goes down by the headings: a row that has a place there now fades in, "Load more" and the page's foot glide from where they stood.
//   · A ROW THAT HAS ITS WORDS ALREADY can get another place: the listener's own episode is known first, and then the months come in above it; or the list shows the
//     unplayed ones, and an episode leaves it as it turns out to be under way. Its words must not hop to another row. Then the rows go by their EPISODE: each starts
//     from where its episode stood, a new heading fades in once they have made room, and no slot swaps what it holds.
//   · WHAT IS SCROLLED OUT ABOVE changes at once. The list holds the first row that is wholly in view where it is and takes up what changes above it. It is told the
//     new heights there in one go: finding them out as it draws those places again, it would correct its scroll in the middle of the frame. The row the top edge cuts
//     is still in view: it eases as the ones under it do, upwards. Where the rows go by their episode, it is that row's episode the list holds.
//   · SCROLLED TO THE END, the list cannot follow at once what grows above (the scroll still ends where the shorter list did): its rows come down by what is lacking,
//     and glide there.
//
// The list reads this ahead of its rows (MembershipOptions.Observe), so a slot that draws in the same frame can ask it (<see cref="Lands"/>).

using System.Collections.Immutable;
using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Scene;
using FluentGpu.Scroll.Motion;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Wavee.Theming.Contracts;

namespace Wavee.Themes.Common;

/// <summary>What moves in a podcast's list when its episodes' facts land (see the file header). One per list; <see cref="On"/> hands it to the list.</summary>
/// <param name="prefix">The page's own parts at the head of the list, before its first item.</param>
internal sealed class CommonRowsLanding(IReadSignal<PodcastShowView> view, MeasuredStackVirtualLayout extents, ScrollHandle scroll, int prefix)
{
    /// <summary>Under this a place did not change (DIP).</summary>
    const float Still = 0.5f;

    /// <summary>The title of a row, or another part under it, that glides to its new place (<paramref name="turn"/>; null: it is there at once).</summary>
    public static Element Glides(string key, Element part, LayoutTransition? turn) => new BoxEl { Key = key, Direction = 1, MinWidth = 0f, Layout = turn, Children = [part] };

    /// <summary>The line a row gets above its title as it turns into its month's card: it fades in once the title has made room. (A line that opened would push the row's
    /// buttons too: what stands after a part that opens is put down at once.)</summary>
    public static Element Joins(Element line) => new BoxEl { Key = "row:joins", Direction = 1, MinWidth = 0f, Layout = s_joins, Children = [line] };

    static readonly LayoutTransition s_joins = Design.Reveal.Join with { Exit = default };

    readonly Signal<int> _moved = new(0);
    /// <summary>The places on screen that hold another kind of item now, and how tall each was.</summary>
    readonly Dictionary<int, float> _stood = [];
    /// <summary>The first place in view, this tall, and the first wholly in view (the list's own anchor), which stood this far under the top edge.</summary>
    int _seen, _first;
    float _cut, _under;
    /// <summary>Nothing scrolls the list as the words land.</summary>
    bool _rests;
    PodcastShowView? _was, _is;
    /// <summary>The list had places up to here and has them up to there, without what closes it.</summary>
    int _had, _has;
    /// <summary>How tall the places were that it has no more.</summary>
    float _gone;
    /// <summary>The words land in this frame.</summary>
    bool _now;
    /// <summary>The rows go by their episode: where every place of the list before began, and its end. Null: they go by their place.</summary>
    float[]? _began;
    /// <summary>Then: the place an episode or a month had, and the one the list holds (<see cref="_first"/> is where that is now).</summary>
    readonly Dictionary<string, int> _places = [];
    int _held;

    /// <summary>Whether the words of the row at <paramref name="place"/> land in this frame, on a row that stood there: it eases to what it needs. A slot that only comes
    /// to this place (the list scrolls, the list got longer) draws its row as it is.</summary>
    public bool Lands(int place)
        => _now && _was is { } was && _is is { } now && place - prefix is var k && k >= 0 && place >= _seen && place < _had
           && k < now.Items.Length && was.Items[k].Kind == PodcastItemKind.Row && now.Items[k].Kind == PodcastItemKind.Row && !Leaves(k);

    /// <summary>Whether such a row swaps what it holds where it turns into its month's card, or back. Not where the rows go by their episode: the slot is drawn at another
    /// place then, and what it held would leave from there.</summary>
    public bool Swaps(int place) => _began is null && Lands(place);

    /// <summary>Whether a slot takes the height of what it holds at once, for a structure whose slots ease theirs in any case: where the rows go by their episode, one that
    /// comes to <paramref name="place"/> starts where its episode stood, as tall as it is.</summary>
    public bool AtOnce(int place) => _now && _began is not null && !Lands(place);

    /// <summary>The slot of item <paramref name="k"/> held a month's card, and a row that was none before comes to it: it is a row at once.</summary>
    bool Leaves(int k) => _began is not null && _was!.Items[k].Lead && !_is!.Items[k].Lead;

    /// <summary><paramref name="options"/> of the list this is for.</summary>
    public ListOptions<T> On<T>(ListOptions<T> options) => options with
    {
        Membership = new MembershipOptions { Observe = Observe },
        Reorder = new ReorderOptions { DisplacementVersion = _moved },
        Entrance = new EntranceOptions { ItemFlipFrom = From, ItemFadeFrom = Fade },
    };

    void Observe()
    {
        var now = view.Value;
        (_was, _is) = (_is, now);
        if (_was is not { } was || !Lands(was, now)) return;
        _now = true;
        _stood.Clear();
        int tail = Tail(was, now);
        (_had, _has) = (prefix + was.Items.Length - tail, prefix + now.Items.Length - tail);
        _gone = _has < _had ? extents.OffsetOf(_had, 0f) - extents.OffsetOf(_has, 0f) : 0f;
        float top = (float)scroll.OffsetNow;
        _seen = _first = extents.IndexAt(top, 0f);
        if (extents.OffsetOf(_first, 0f) < top) _first++;
        int end = extents.IndexAt(top + (float)scroll.Viewport, 0f) + 1;
        _held = _first;
        Follow(was, now, end);
        int by = _first - _held;
        (_seen, end) = (_seen + by, Math.Min(end + by, Math.Min(_had, _has)));
        for (int i = Math.Max(prefix, _first); i < end; i++)
            if (was.Items[i - prefix].Kind != now.Items[i - prefix].Kind || Leaves(i - prefix)) _stood[i] = extents.ItemRect(i, 0f).H;
        float above = extents.OffsetOf(_held, 0f);
        (_cut, _under) = (extents.ItemRect(_seen, 0f).H, above - top);
        _rests = scroll.Plan.Kind == MotionKind.Idle;
        for (int i = prefix; i < Math.Min(_first, Math.Min(_had, _has)); i++)
            if (was.Items[i - prefix].Kind != now.Items[i - prefix].Kind || i < _seen && was.Items[i - prefix].Lead != now.Items[i - prefix].Lead) extents.Splice(i, 1, 1);
        double shift = extents.OffsetOf(_first, 0f) - above;
        scroll.ShiftFrame(_rests ? Math.Min(shift, scroll.MaxOffset - top) : shift);
        _moved.Value = _moved.Peek() + 1;
    }

    /// <summary>An episode of the list has words that had none, or left it with them: the list is filtered, and the filters count otherwise now. Another filter (they count
    /// the same), another order and other headings alone (all of them marked as played) are the list's own business.</summary>
    static bool Lands(PodcastShowView was, PodcastShowView now)
    {
        int next = 0;
        bool left = false;
        foreach (var ep in now.Episodes)
        {
            int at = next;
            while (at < was.Episodes.Length && was.Episodes[at].Id != ep.Id) at++;
            if (at == was.Episodes.Length) continue;
            if (was.Episodes[at].Title.Length == 0 && ep.Title.Length > 0) return true;
            for (; next < at; next++) left |= was.Episodes[next].Title.Length == 0;
            next = at + 1;
        }
        for (; next < was.Episodes.Length; next++) left |= was.Episodes[next].Title.Length == 0;
        return left && !was.Filters.AsSpan().SequenceEqual(now.Filters.AsSpan());
    }

    /// <summary>Decides whether the rows go by their episode: one in view has its words, and another place than before or none. A list that is scrolled holds the first whole
    /// row that is still in it.</summary>
    void Follow(PodcastShowView was, PodcastShowView now, int end)
    {
        _began = null;
        end = Math.Min(end, _had);
        bool goes = false;
        for (int i = Math.Max(prefix, _seen); i < end && !goes; i++)
            goes = was.Items[i - prefix] is { Kind: PodcastItemKind.Row } it && was.Episodes[it.Episode].Title.Length > 0 && Place(now, Key(was, i)) != i;
        if (!goes) return;
        _began = new float[_had - prefix + 1];
        _places.Clear();
        for (int i = prefix; i <= _had; i++)
        {
            _began[i - prefix] = extents.OffsetOf(i, 0f);
            if (i < _had && Key(was, i) is { } key) _places[key] = i;
        }
        if (_first <= prefix) return;
        for (int i = _first; i < end; i++)
            if (Place(now, Key(was, i)) is var at && at >= 0)
            {
                (_held, _first) = (i, at);
                return;
            }
    }

    /// <summary>What an item is, wherever it stands: a row's episode, a heading's group.</summary>
    string? Key(PodcastShowView v, int place) => v.Items[place - prefix] switch
    {
        { Kind: PodcastItemKind.Row } it => v.Episodes[it.Episode].Id,
        { Kind: PodcastItemKind.Group } it => v.Groups[it.Group].Key,
        _ => null,
    };

    int Place(PodcastShowView v, string? key)
    {
        for (int i = 0; key is not null && i < v.Items.Length; i++)
            if (Key(v, prefix + i) == key) return prefix + i;
        return -1;
    }

    /// <summary>How many items close the list as they did ("Load more", the empty line).</summary>
    static int Tail(PodcastShowView was, PodcastShowView now)
    {
        int n = 0;
        while (n < was.Items.Length && n < now.Items.Length && now.Items[^(n + 1)].Kind is PodcastItemKind.More or PodcastItemKind.Empty
               && was.Items[^(n + 1)].Kind == now.Items[^(n + 1)].Kind) n++;
        return n;
    }

    /// <summary>How far the item at <paramref name="place"/> stands from there as the words land: what the headings above it are lower than the rows they took over from,
    /// and for what closes the list the places it has moved down by. Read after layout, when the new slots have their heights; a row that eases its own adds nothing yet.</summary>
    (float dx, float dy)? From(int place)
    {
        _now = false;
        float dy = 0f;
        foreach (var (at, tall) in _stood)
            if (at < place) dy += tall - extents.ItemRect(at, 0f).H;
        if (place >= _has)
        {
            dy += _gone;
            for (int i = _had; i < _has; i++) dy -= extents.ItemRect(i, 0f).H;
        }
        else if (_began is not null && place >= prefix) dy += Way(place);
        if (_began is not null && place >= prefix && _first > prefix) dy += Began(_first) - Began(_held);
        if (place >= prefix && _first > prefix && _rests) dy -= Lacks();
        return MathF.Abs(dy) > Still ? (0f, dy) : null;
    }

    /// <summary>How far from <paramref name="place"/> its episode or its month began in the list before. What was not in it goes with what stands above it.</summary>
    float Way(int place)
    {
        for (int i = place; i >= prefix; i--)
            if (Key(_is!, i) is { } key && _places.TryGetValue(key, out int old)) return Began(old) - Began(i);
        return 0f;
    }

    /// <summary>Where a place of the list before began. What the list has more goes on from its end.</summary>
    float Began(int place)
    {
        float at = _began![Math.Min(place, _had) - prefix];
        for (int i = _had; i < place; i++) at += extents.ItemRect(i, 0f).H;
        return at;
    }

    /// <summary>How far the list is from where its first whole row would stand as it did.</summary>
    float Lacks()
    {
        float now = (float)scroll.OffsetNow, lacks = extents.OffsetOf(_first, 0f) - _under - now;
        // The row that was cut by the edge is whole then: the list holds that one, and what it still grows by pushes the others down.
        return lacks > Still && _seen < _first && extents.OffsetOf(_seen, 0f) >= now ? lacks - (extents.ItemRect(_seen, 0f).H - _cut) : lacks;
    }

    /// <summary>What was not there a frame before fades in: a heading in a row's place, a row in a place the list did not have. Where the rows go by their episode: what the
    /// list did not hold, once the others have made room.</summary>
    (float from, float delayMs)? Fade(int place)
    {
        if (_began is null) return _stood.ContainsKey(place) || place >= _had && place < _has ? (0f, 0f) : null;
        bool heading = place >= prefix && place < Math.Min(_had, _has) && _was!.Items[place - prefix].Kind == PodcastItemKind.Group && _is!.Items[place - prefix].Kind == PodcastItemKind.Group;
        return place < prefix || place >= _has || heading || Key(_is!, place) is { } key && _places.ContainsKey(key) ? null : (0f, Design.Motion.Fast);
    }
}
