// ── Entities/Detail.Stamp.Library.cs ─────────────────────────────────────────────────────────────────────────────────
// The library count lines' stamp (offline-app-behaviour-implementation.md 6.3, 10.4; package O7's row in 12.2).
//
// Role: CORE (UI thread; a bound text's thunk)
//
// Library pages have no status line: the stamp joins the existing count line ("128 albums · Updated 3 days ago", "8 playlists · 2 folders ·
// Updated yesterday"). The age is the account's: the oldest of its row's fetched_at and its rootlist's written_at (Fetch.AnsweredAt, the
// detail pages' one age door), in the status line's coarse words (StampWords), shown under the same rule as a detail page's stamp: only while
// the app is not online (6.3), never for a copy under an hour old, never on a timer. The inspector's `state kind=stale age=…` stages it.

using FluentGpu.Signals;

namespace Wavee;

public static partial class Detail
{
    /// <summary>The count line's stamp with its joiner (" · Updated 3 days ago"), or "" when the line carries none. TRACKED (the connectivity
    /// state, the staged age, the scope and the account's row): a bound text's thunk, so the count line re-reads it on a connectivity change and
    /// nothing re-renders.</summary>
    public static string LibraryStampTail()
    {
        _ = Entities.ScopeEpoch.Value;
        int now = Entities.Now;
        int staged = StagedStaleAge.Value;
        string words;
        if (staged >= 0) words = StampWords(now - staged is var at0 && at0 != 0 ? at0 : -1, now);   // 0 is "never answered"
        else if (!StampsByState()) return "";
        else
        {
            int me = Entities.Current.MeSlot;
            if (me <= Table.None || Entities.TableFor(EntityKind.User) is not { } users) return "";
            _ = users.Changed.Value;
            words = StampWords(Fetch.AnsweredAt(users.Id[me], out _), now);
        }
        return words.Length > 0 ? StatusJoin + words : "";
    }

    /// <summary><see cref="LibraryStampTail"/> as the one bound prop the library pages hand their views
    /// (<see cref="Theming.Contracts.LibraryPageProps.StampTail"/>).</summary>
    public static readonly Prop<string> LibraryStamp = Prop.Of(static () => LibraryStampTail());
}
