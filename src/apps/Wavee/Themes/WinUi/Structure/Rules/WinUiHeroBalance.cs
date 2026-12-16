// ── Themes/WinUi/Structure/Rules/WinUiHeroBalance.cs — the horizontal detail hero's balance and its action fold (concept 1, owner 2026-11-29) ─────────────
//
// THE PROBLEM (owner, 2026-11-29: "its so ugly the space below the image like this and the extra row"). The cover was a fixed 168 (232 at Huge) beside a words
// column that holds up to six rows (eyebrow, a two-line title, the description, the facts, a daylist's strip, the actions): 252 DIP for a daylist at 887, so the
// cover, allowed to sink only by the eyebrow's row, left 64 DIP empty under it; and the action row WRAPPED at the words' measure (a second row of Share and "…" at
// 620), which grew the hole to 104.
//
// THE BALANCE. The cover follows the words: its edge E = clamp(words height, the form's cover, the cap), the cap the smaller of the form's CoverMax and
// CoverShare of the words' row. The words' measure is the row less E and the gap, so E is solved from the form's cover upward: E → measure → the title's lines →
// the words' height → E. A bigger cover only narrows the measure, and a narrower measure only adds lines, so the height only grows: the loop climbs to its fixed
// point in a few passes and never oscillates. The title is Title Large in up to two lines; where it would need a third (or would leave the words taller than the
// cap) it steps to Title 28/36. Words shorter than the form's cover stand on its foot, as before (W-Album). The hero is never taller than the words, which already
// set its height: the hole becomes art and nothing under the hero moves.
//
// THE FOLD. The action row never wraps: as the measure narrows, Share folds into "…", then Shuffle, Save and Tune drop their words for their glyphs (the filled heart
// still says Saved at rest), then Tune folds into "…" as its first item. Play, Shuffle and Save never fold (the priority Play › Shuffle › Saved › Tune › Share).
// Every width-driven switch (a fold mode, the title's step) goes back to its roomier form only FoldHold past its edge, so a drag never flickers; a switch eases
// (the cover's HeroGeometryMotion, the words' HeroReflowMotion).
//
// Pure arithmetic over numbers the view probes (the title's lines at a width, the labels' widths: `FluentGpu.Hooks.TextProbe`), so it is data, not a decision a
// view takes with a literal (WVTH003).

using Wavee.Theming.Contracts;

namespace Wavee.Themes.WinUi;

/// <summary>The horizontal detail hero's balance (the cover matches the words) and its action fold (one row, never two).</summary>
public static class WinUiHeroBalance
{
    /// <summary>The title's most lines (Title Large or its step).</summary>
    public const int TitleLines = 2;

    /// <summary>How many passes the edge's climb may take (it settles in two or three).</summary>
    const int Passes = 6;

    /// <summary>The words column's rows other than the title, each 0 where the page draws none: the eyebrow, the description, the facts, the daylist strip and the
    /// action block (its top air and its one row).</summary>
    public readonly record struct Rows(float Eyebrow, float Description, float Facts, float Pulse, float Actions);

    /// <summary>The balance: the cover's <paramref name="Cover"/> edge, the title's size and line, how many lines it takes, the words' height, and whether the
    /// title stepped down the ramp.</summary>
    public readonly record struct Result(float Cover, float TitleSize, float TitleLine, int Lines, float Words, bool Stepped);

    /// <summary>The cover's cap over a words row <paramref name="row"/> wide: the form's <see cref="WinUiHeroForm.CoverMax"/> under
    /// <see cref="WinUiDetailRules.CoverShare"/> of the row, never under the form's cover; the form's cover where the form does not balance.</summary>
    public static float Cap(WinUiHeroForm form, float row)
        => form.CoverMax > form.Cover ? MathF.Max(form.Cover, MathF.Min(form.CoverMax, MathF.Floor(row * WinUiDetailRules.CoverShare))) : form.Cover;

    /// <summary>The height of a title of <paramref name="lines"/> lines at <paramref name="size"/>/<paramref name="line"/>: each line the larger of its line height
    /// and the face's natural box (Segoe UI Variable's 1.3301 em: Title Large draws 53.2 a line).</summary>
    public static float TitleHeight(int lines, float size, float line)
        => Math.Max(1, lines) * MathF.Max(line, size * Wavee.Detail.VerticalLayout.NaturalLineRatio);

    /// <summary>Solve the balance over a words row <paramref name="row"/> wide (the page column less the inset). <paramref name="linesAt"/> answers the title's
    /// lines at a size and a measure (0: no title yet, one line's box; negative: the title cannot be measured, the form's cover and title are kept).
    /// <paramref name="wasStepped"/>: the title stepped last time, so Title Large comes back only <see cref="WinUiDetailRules.FoldHold"/> past its edge.</summary>
    public static Result Solve(WinUiHeroForm form, float row, in Rows rows, Func<float, float, int> linesAt, bool wasStepped)
    {
        float cap = Cap(form, row);
        float edge = form.Cover;
        var result = new Result(edge, form.TitleSize, form.TitleLine, 1, 0f, false);
        for (int pass = 0; pass < Passes; pass++)
        {
            float measure = MathF.Max(0f, row - edge - form.Gap);
            int large = linesAt(form.TitleSize, measure);
            if (large < 0)
            {
                int known = Math.Clamp(large, 1, TitleLines);
                return new Result(form.Cover, form.TitleSize, form.TitleLine, known, Words(form, in rows, TitleHeight(known, form.TitleSize, form.TitleLine)), false);
            }
            // Title Large comes back from its step only when it fits two lines with the hold to spare.
            int largeHeld = wasStepped ? linesAt(form.TitleSize, MathF.Max(0f, measure - WinUiDetailRules.FoldHold)) : large;
            bool stepped = largeHeld > TitleLines;
            int lines = Math.Clamp(large, 1, TitleLines);
            float words = Words(form, in rows, TitleHeight(lines, form.TitleSize, form.TitleLine));
            if (!stepped && words > cap + 0.5f && form.StepTitleSize < form.TitleSize)
            {
                // Title Large leaves the words taller than the cover may grow: the step closes the gap if it is shorter.
                int small = Math.Clamp(linesAt(form.StepTitleSize, measure), 1, TitleLines);
                float stepWords = Words(form, in rows, TitleHeight(small, form.StepTitleSize, form.StepTitleLine));
                if (stepWords < words) stepped = true;
            }
            if (stepped)
            {
                lines = Math.Clamp(linesAt(form.StepTitleSize, measure), 1, TitleLines);
                words = Words(form, in rows, TitleHeight(lines, form.StepTitleSize, form.StepTitleLine));
            }
            result = new Result(edge, stepped ? form.StepTitleSize : form.TitleSize, stepped ? form.StepTitleLine : form.TitleLine, lines, words, stepped);
            float next = MathF.Min(cap, MathF.Max(form.Cover, MathF.Round(words)));
            if (MathF.Abs(next - edge) < 0.5f) break;
            edge = next;
        }
        return result;
    }

    /// <summary>The words column's height with a title <paramref name="title"/> tall: its rows and the form's gap between each two.</summary>
    public static float Words(WinUiHeroForm form, in Rows rows, float title)
    {
        float sum = title;
        int count = 1;
        Add(rows.Eyebrow); Add(rows.Description); Add(rows.Facts); Add(rows.Pulse); Add(rows.Actions);
        return sum + form.InfoGap * (count - 1);

        void Add(float h)
        {
            if (h <= 0f) return;
            sum += h;
            count++;
        }
    }

    // ── the title's breaks ───────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>The widths where a title stops needing more lines: from <see cref="One"/> it takes one line, from <see cref="Two"/> two, under that three or
    /// more. Greedy wrapping only ever takes fewer lines at a wider measure, so two widths answer every measure.</summary>
    public readonly record struct Breaks(float One, float Two);

    /// <summary>How many halvings find <see cref="Breaks.Two"/> (a quarter of a DIP over a 4000-DIP title).</summary>
    const int BreakSearch = 14;

    /// <summary>The breaks of a title one line <paramref name="one"/> wide whose lines at a measure <paramref name="linesAt"/> answers (probed once per title and
    /// size, never per frame).</summary>
    public static Breaks BreaksOf(float one, Func<float, int> linesAt)
    {
        if (!(one > 0f)) return new(0f, 0f);
        float lo = 1f, hi = one;
        for (int i = 0; i < BreakSearch; i++)
        {
            float mid = 0.5f * (lo + hi);
            if (linesAt(mid) <= TitleLines) hi = mid; else lo = mid;
        }
        return new(one, hi);
    }

    /// <summary>The lines a title with <paramref name="b"/> takes at <paramref name="measure"/> (three standing for "more than two").</summary>
    public static int LinesOf(in Breaks b, float measure)
        => measure + BreakTolerance >= b.One ? 1 : measure + BreakTolerance >= b.Two ? TitleLines : TitleLines + 1;

    /// <summary>The breaks' rounding slack: a measure this close under a break still fits (the probe's widths are fractional DIP).</summary>
    const float BreakTolerance = 0.01f;

    /// <summary>A label's width where no text seam can measure it (a tree with no host): 8 DIP a character, generous for the action row's 14 DIP type.</summary>
    public static float LabelFallback(string label) => label.Length * LabelFallbackPerChar;

    const float LabelFallbackPerChar = 8f;

    // ── the fold ─────────────────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>One form of the action row: the bordered actions carry their <paramref name="Words"/>, and Share or Tune folded into "…".</summary>
    public readonly record struct Fold(bool Words, bool Share, bool Tune);

    /// <summary>The forms, roomiest first: everything worded; Share in "…"; glyphs; Tune in "…" too.</summary>
    static readonly Fold[] s_worded = [new(true, false, false), new(true, true, false), new(false, true, false), new(false, true, true)];

    /// <summary>The stacked (Compact) hero's forms: its actions are glyphs already.</summary>
    static readonly Fold[] s_glyphs = [new(false, false, false), new(false, true, false), new(false, true, true)];

    /// <summary>The forms a hero steps through (<paramref name="worded"/>: the horizontal hero, whose roomiest form carries words).</summary>
    public static ReadOnlySpan<Fold> Forms(bool worded) => worded ? s_worded : s_glyphs;

    /// <summary>The widths of the row's parts (the labels probed, the chrome added by the view) and which parts the page has.</summary>
    /// <param name="Play">The Play split.</param>
    /// <param name="Shuffle">Shuffle worded (0: the page has none).</param>
    /// <param name="Save">Save worded (0: none).</param>
    /// <param name="Invite">Invite worded (0: none).</param>
    /// <param name="Tune">Tune worded (0: none).</param>
    /// <param name="Share">The page has Share.</param>
    /// <param name="More">The page has the "…" (where a folded action goes; without it nothing folds).</param>
    /// <param name="Target">A glyph button's edge (32; 40 at Compact).</param>
    public readonly record struct Parts(float Play, float Shuffle, float Save, float Invite, float Tune, bool Share, bool More, float Target);

    /// <summary>The row's width in <paramref name="fold"/>.</summary>
    public static float Width(in Parts p, Fold fold)
    {
        float sum = p.Play;
        int n = 1;
        if (p.Shuffle > 0f) Add(fold.Words ? p.Shuffle : p.Target);
        if (p.Save > 0f) Add(fold.Words ? p.Save : p.Target);
        if (p.Invite > 0f) Add(fold.Words ? p.Invite : p.Target);
        if (p.Tune > 0f && !(fold.Tune && p.More)) Add(fold.Words ? p.Tune : p.Target);
        if (p.Share && !(fold.Share && p.More)) Add(p.Target);
        if (p.More) Add(p.Target);
        return sum + WinUiDetailRules.ActionGap * (n - 1);

        void Add(float w)
        {
            sum += w;
            n++;
        }
    }

    /// <summary>Do the words beside the cover hold the row in its tightest form (glyphs, Share and Tune in the "…") in <paramref name="measure"/>?
    /// No: the side-by-side hero stacks instead (a short window too narrow for the short hero). <paramref name="stacked"/> (the last answer was
    /// stacked) asks <see cref="WinUiDetailRules.FoldHold"/> more to come back beside, so the hero never flips on a pixel.</summary>
    public static bool FitsBeside(in Parts p, float measure, bool stacked)
        => Width(in p, s_worded[^1]) <= measure - WinUiDetailRules.FoldSlack - (stacked ? WinUiDetailRules.FoldHold : 0f);

    /// <summary>The roomiest form whose row fits <paramref name="measure"/> (with <see cref="WinUiDetailRules.FoldSlack"/>); a form roomier than
    /// <paramref name="previous"/> (the last answer, -1: none) must fit <see cref="WinUiDetailRules.FoldHold"/> more. The last form when none fits.</summary>
    public static int Choose(in Parts p, float measure, bool worded, int previous)
    {
        var forms = Forms(worded);
        for (int i = 0; i < forms.Length; i++)
        {
            float room = measure - WinUiDetailRules.FoldSlack - (previous >= 0 && i < previous ? WinUiDetailRules.FoldHold : 0f);
            if (Width(in p, forms[i]) <= room) return i;
        }
        return forms.Length - 1;
    }
}
