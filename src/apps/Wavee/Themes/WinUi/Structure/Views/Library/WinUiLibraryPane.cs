// ── Themes/WinUi/Structure/Views/Library/WinUiLibraryPane.cs — the column of a picked podcast or book around its list (owner, 2026-12-30: "album head") ──
//
// What Library > Podcasts (`WinUiLibraryShow.cs`) and Library > Audiobooks (`WinUiLibraryBook.cs`) share; each brings its words, its verbs and its list.
//
//   SkelRegionEl (pending until the rows land; the shimmer is the list over placeholder rows, the parts already known as themselves)
//   └─ ONE virtualised list, whose first item is the head: pinned to the list's top, it folds into WinUI's 48 bar as the list scrolls, as every page's head does
//      (`ShyHeadHost`; the parts and what becomes of each: `WinUiLibraryPaneKit`)

using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Scroll.Runtime;
using FluentGpu.Signals;
using Wavee.Theming;
using Wavee.Theming.Contracts;
using Wavee.Themes.Common;
using static FluentGpu.Dsl.Ui;
using K = Wavee.Themes.WinUi.WinUiLibraryPaneKit;
using P = Wavee.Themes.WinUi.WinUiLibraryPaneRules;

namespace Wavee.Themes.WinUi;

/// <summary>The library's column for a picked podcast or book. A subject's own class reads its props in <c>Render</c> and returns <see cref="Column"/>.</summary>
/// <param name="key">The column's key family ("lib-eps", "lib-book").</param>
internal abstract class WinUiLibraryPaneHost(string key) : Component
{
    Action? _openFull, _back;
    Memo<WinUiLibraryPaneHead>? _head;
    Memo<WinUiLibraryPaneUp?>? _up;
    Func<WinUiLibraryPaneHead>? _headOf;
    Func<WinUiLibraryPaneUp?>? _upOf;
    Func<bool>? _pending, _failed;
    Func<Element>? _content, _shimmer, _onFailed;
    WinUiLibraryPaneVerbs? _verbs;

    // What every item reads beside its own words: written by this render, so a crossing re-pads the items in place.
    public readonly Signal<WinUiLibraryPaneLayout> Lay = new(WinUiLibraryPaneTiers.Of(default));
    public readonly Signal<float> Lead = new(0f), Trail = new(0f);
    /// <summary>The loading state showed the head as itself, and the rows landed around it. What is new to the list then (the live head, a row decided after the others)
    /// is not new to the eye: the page's entrance, if it still runs, must not bring it in from below. On the next visit the whole column comes in with the page.</summary>
    public readonly Signal<bool> Stood = new(false);
    public readonly ScrollHandle ScrollTo = new();
    WinUiLibraryRowReach? _reach;

    public string Key => key;
    public WinUiLibraryRowReach Reach => _reach ??= new WinUiLibraryRowReach(ScrollTo);
    public IReadSignal<WinUiLibraryPaneHead> Head => _head!;
    public IReadSignal<WinUiLibraryPaneUp?> Up => _up!;
    public WinUiLibraryPaneVerbs Verbs => _verbs!;

    // ── what the subject says (the words and the two states are read where they are tracked) ──
    protected abstract bool Pending { get; }
    protected abstract bool Failed { get; }
    protected abstract WinUiLibraryPaneHead HeadWords();
    protected abstract WinUiLibraryPaneUp? UpWords();
    protected abstract WinUiLibraryPaneVerbs VerbsOf(Action open);
    /// <summary>The list with the head first: over the subject's rows, or (<paramref name="live"/> false) over the loading state's.</summary>
    protected abstract Element List(bool live);
    protected abstract Action? Retry { get; }
    /// <summary>The words that only size the loading state's bars.</summary>
    public abstract WinUiLibraryPaneHead SeedHead { get; }
    public abstract WinUiLibraryPaneUp SeedUp { get; }

    protected Element Column()
    {
        var facts = TierContext.DrawnIn(UseContext(ThemeFactsContext.Signal)).Value.Tiers;
        Lay.SetIfChanged(WinUiLibraryPaneTiers.Of(in facts));
        Lead.SetIfChanged(WinUiLibraryPaneTiers.LeadOf(in facts));
        Trail.SetIfChanged(WinUiTiers.InsetOf(in facts));
        _openFull = UseContext(PodcastPagePlace.OpenFull);
        (Reach.Scene, Reach.Input) = (Context.Scene, UseContext(InputHooks.Current));
        UseActivation(onActivated: _back ??= () => { if (!Pending) Stood.Value = false; });

        _headOf ??= HeadWords;
        _head = UseComputed(_headOf);
        _upOf ??= UpWords;
        _up = UseComputed(_upOf);
        _verbs ??= VerbsOf(() => _openFull?.Invoke());
        _pending ??= () => Pending;
        _failed ??= () => Failed;
        _content ??= () => List(live: true);
        _shimmer ??= () => List(live: false);
        _onFailed ??= FailedColumn;
        return new BoxEl
        {
            Key = key, Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f, ClipToBounds = true,
            Children =
            [
                new SkelRegionEl(_pending, _failed, _content, _shimmer, _onFailed, SkelReveal.FadeOnly, SkeletonStyle.Default with { DeriveComponents = true },
                    Group: null, SmoothResize: false),
            ],
        };
    }

    /// <summary>The rows did not come: the subject still stands over the line that says so, with the way to its page and to try again.</summary>
    Element FailedColumn() => new BoxEl
    {
        Direction = 1, Grow = 1f, Basis = 0f, MinWidth = 0f, MinHeight = 0f,
        Children =
        [
            Embed.Comp(() => new HeadSlot(this, live: true)) with { Key = key + ":failed-head" },
            Controls.Vacancy(Controls.VacancyVoice.Error, Controls.VacancyScale.Compact, onAction: Retry),
        ],
    };

    /// <summary>The list's first item. The live one is pinned to the list's top: its box is the slot itself (a component's root never pins). It is also the list's
    /// first tab stop, before the head's own pieces: its ring stands inside the column, which would cut one around it.</summary>
    public Element HeadItem(bool live) => live
        ? CommonShyHead.Pin("lib-head:pin", Embed.Comp(() => new HeadFrame(this))) with { FocusVisualMargin = Design.FocusInsetRow }
        : Embed.Comp(() => new HeadSlot(this, live: false));

    /// <summary>The pinned head between the column's lines. It reaches as far past them as its plate does.</summary>
    sealed class HeadFrame(WinUiLibraryPaneHost host) : Component
    {
        // A head that stood there already takes no part in the page's entrance (`ShyPlace.Stood`), nor do the boxes around it: the host is the entrance's group then, and
        // all it has to offer is its root, whose pose is the scroll's.
        public override Element Render()
            => K.Guttered("lib-head", host.Lead.Value, host.Trail.Value,
                Embed.Comp(() => new HeadHost(host)) with { Key = "lib-head:host", EntranceGroup = host.Stood.Value }, hang: true);
    }

    /// <summary>The head, open and in the bar.</summary>
    sealed class HeadHost(WinUiLibraryPaneHost host) : ShyHeadHost
    {
        WinUiLibraryPaneHead _head = null!;
        WinUiLibraryPaneUp? _up;
        WinUiLibraryPaneLayout _lay = null!;
        IOverlayService? _overlay;
        WinUiLibraryBarEnd _end;
        string _line = "";

        protected override ShyPlace Place()
        {
            (_head, _up, _lay, _overlay) = (host.Head.Value, host.Up.Value, host.Lay.Value, UseContext(Overlay.Service));
            _line = K.BarLine(_up, host.Verbs.Pausing());
            return new ShyPlace("lib-head", host.ScrollTo, Height: _lay.HeadH, Stood: host.Stood.Value);
        }

        protected override ShyBar BarAt(float width)
        {
            var bar = K.BarAt(width);
            _end = K.EndOf(in bar, _up, host.Verbs, _lay, _end);
            return bar;
        }

        protected override ShyHead Brings(ShyStage stage) => K.Brings(stage, _head, _lay, _line, _end);

        protected override Element Open(ShyStage stage)
            => K.Open(K.Head(_head, host.Verbs, _lay, _overlay, live: true, stage), K.Commands(_up, host.Verbs, _lay, live: true, stage, _end), _lay, stage);

        protected override Element Bar(ShyStage stage) => K.Bar(stage, _head, _up, host.Verbs, _lay, _line, _end);
    }

    /// <summary>The head where nothing scrolls under it: the loading state's, and over the line that says the rows did not come.</summary>
    sealed class HeadSlot(WinUiLibraryPaneHost host, bool live) : Component
    {
        public override Element Render()
        {
            var lay = host.Lay.Value;
            var overlay = UseContext(Overlay.Service);
            var known = host.Head.Value;
            BoxEl head = K.Head(live ? known : host.SeedHead, host.Verbs, lay, overlay, live, ShyStage.AtRest);
            // Loading, a subject the library already names stands as itself from the first frame, and stays put when its rows land.
            bool asItself = !live && known.Name.Length > 0;
            if (asItself) head = head.SkelHeld(K.Head(known, host.Verbs, lay, overlay, live: true, ShyStage.AtRest));
            if (!live) host.Stood.SetIfChanged(asItself);
            Element commands = K.Commands(live ? host.Up.Value : host.SeedUp, host.Verbs, lay, live, ShyStage.AtRest, WinUiLibraryBarEnd.Row);
            return K.Guttered("lib-head", host.Lead.Value, host.Trail.Value, K.Open(head, commands, lay, ShyStage.AtRest), hang: true) with { Grow = 1f, Basis = 0f };
        }
    }
}
