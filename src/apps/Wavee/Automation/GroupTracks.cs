using System.Globalization;
using System.Runtime.CompilerServices;
using Google.Protobuf;
using Wavee.Protocol.DescriptorExtension;

namespace Wavee;

/// <summary>The organizer uses the same kind-6 answers as the Liked Songs chips.</summary>
internal static class GroupTracks
{
    internal const string Other = "other";

    internal readonly record struct Descriptor(string Token, float Weight, int[] Types);
    internal readonly record struct Filter(string Token, string Title);
    internal readonly record struct Facts(string Uri, ushort Year, bool YearKnown, bool Playable, Descriptor[]? Descriptors);
    internal readonly record struct Assignment(string Uri, string Bucket, bool Pending, bool Playable);

    static readonly ConditionalWeakTable<Scope, Dictionary<int, Descriptor[]>> Descriptors = new();

    internal static event Action? FactsChanged;

    internal static void Stage(Staging staging, StagedId track, ReadOnlySpan<byte> data)
    {
        ref var run = ref staging.TraitRuns.Add();
        run.Parent = track;
        run.Relation = TraitRelation.TrackOrganizerDescriptors;
        run.Start = staging.Traits.Count;
        run.Length = 0;
        run.Bytes = staging.AddText(data);
    }

    internal static void Land(Scope scope, int slot, ReadOnlySpan<byte> body)
    {
        Descriptor[] value;
        try
        {
            var response = ExtensionDescriptorData.Parser.ParseFrom(body);
            value = response.Descriptors
                .Where(row => !string.IsNullOrWhiteSpace(row.Text) && float.IsFinite(row.Weight))
                .Select(row => new Descriptor(row.Text, Math.Clamp(row.Weight, 0f, 1f),
                    row.Types_.Select(type => (int)type).ToArray()))
                .ToArray();
        }
        catch (InvalidProtocolBufferException)
        {
            return;
        }
        Descriptors.GetOrCreateValue(scope)[slot] = value;
        FactsChanged?.Invoke();
    }

    internal static Filter[] Filters()
    {
        User me = User.Me;
        if (!me.IsValid) return [];
        if (!me.Knows(UserFields.ContentFilters)) Entities.Ensure(me, UserFields.ContentFilters);
        var titles = me.ContentFilterTitles;
        var tokens = me.ContentFilterTokens;
        var filters = new List<Filter>(Math.Min(titles.Length, tokens.Length));
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < Math.Min(titles.Length, tokens.Length); i++)
        {
            string title = Entities.Strings.Resolve(titles[i]);
            string token = Entities.Strings.Resolve(tokens[i]);
            if (!string.IsNullOrEmpty(title) && !string.IsNullOrEmpty(token) && seen.Add(token))
                filters.Add(new Filter(token, title));
        }
        return filters.ToArray();
    }

    internal static Facts[] Capture(IReadOnlyList<string> tracks)
    {
        Scope scope = Entities.Current;
        Descriptors.TryGetValue(scope, out var known);
        var needs = new List<Track>();
        var facts = new Facts[tracks.Count];
        for (int i = 0; i < tracks.Count; i++)
        {
            string uri = tracks[i];
            EntityRef next = Entities.Ref(EntityId.Parse(uri));
            var track = new Track(next.Slot);
            bool valid = next.Kind == EntityKind.Track && track.IsValid;
            bool yearKnown = valid && track.Knows(TrackFields.Year);
            Descriptor[]? tags = null;
            if (valid)
            {
                known?.TryGetValue(track.Slot, out tags);
                if (tags is null && Platform.Args.Fake && track.Knows(TrackFields.Tags))
                    tags = track.Tags.ToArray().Select(id => new Descriptor(Entities.Strings.Resolve(id), 1f, [1])).ToArray();
                if (!yearKnown || tags is null) needs.Add(track);
            }
            facts[i] = new Facts(uri, yearKnown ? track.Year : (ushort)0, yearKnown, !valid || track.IsPlayable, tags);
        }
        if (needs.Count != 0)
            Entities.Ensure(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(needs), TrackFields.Year | TrackFields.Tags);
        return facts;
    }

    internal static Assignment[] Assign(IReadOnlyList<Facts> tracks, IReadOnlyList<Filter> filters, string grouping, bool genreOnly)
    {
        var orders = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < filters.Count; i++) orders.TryAdd(filters[i].Token, i);
        var result = new Assignment[tracks.Count];
        for (int i = 0; i < tracks.Count; i++)
        {
            var facts = tracks[i];
            string bucket;
            bool pending;
            if (grouping == "release_decade")
            {
                bucket = facts.Year >= 1000 ? (facts.Year / 10 * 10).ToString(CultureInfo.InvariantCulture) + "s" : Other;
                pending = !facts.YearKnown;
            }
            else
            {
                pending = facts.Descriptors is null;
                bucket = BestFilter(facts.Descriptors, orders, genreOnly);
            }
            result[i] = new Assignment(facts.Uri, bucket, pending, facts.Playable);
        }
        return result;
    }

    static string BestFilter(Descriptor[]? facts, Dictionary<string, int> orders, bool genreOnly)
    {
        if (facts is null) return Other;
        int rank = int.MaxValue;
        float weight = 0;
        string token = Other;
        foreach (var descriptor in facts)
        {
            if (descriptor.Weight <= 0 || (genreOnly && !descriptor.Types.Contains(1)) ||
                !orders.TryGetValue(descriptor.Token, out int next)) continue;
            if (descriptor.Weight < weight || descriptor.Weight == weight && next >= rank) continue;
            weight = descriptor.Weight;
            rank = next;
            token = descriptor.Token;
        }
        return token;
    }
}
