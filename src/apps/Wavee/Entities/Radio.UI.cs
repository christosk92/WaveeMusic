using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Foundation;
using FluentGpu.Hooks;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Theming.Roles;
using Wavee.Sdk;
using static FluentGpu.Dsl.Ui;
using Words = Wavee.Strings.LiveRadio;

namespace Wavee;

internal static class RadioUi
{
    static readonly Shell.Route s_browse = new(Shell.RouteKind.LiveRadio);
    static readonly Shell.Route s_library = new(Shell.RouteKind.LibraryStations);
    static readonly Action s_openBrowse = () => Shell.GoTo(s_browse);
    static readonly Action s_openLibrary = () => Shell.GoTo(s_library);

    public static Element BrowseEntry() => new BoxEl
    {
        Direction = 0, MinWidth = 0f, Wrap = true,
        Children = [Button.Create(Loc.Get(Words.Title), s_openBrowse, glyph: Icons.RadioTower) with { Key = "browse-live-radio" }],
    };

    public static void Install()
    {
        Shell.SetPage(Shell.RouteKind.LiveRadio, static (in Shell.Route _) =>
            Embed.Comp(static () => new DirectoryPage()) with { Key = "live-radio" });
        Shell.SetPage(Shell.RouteKind.LibraryStations, static (in Shell.Route _) =>
            Embed.Comp(static () => new LibraryPage()) with { Key = "radio-library" });
        Shell.SetPage(Shell.RouteKind.RadioStation, static (in Shell.Route route) =>
        {
            string id = Entities.Strings.Resolve(route.Arg);
            return Embed.Comp(() => new StationPage(id)) with { Key = "radio-station:" + id };
        });
    }

    static Element Page(string scrollKey, params Element[] children) => ScrollView(new BoxEl
    {
        Direction = 1, MinWidth = 0f, Gap = Spacing.L, Padding = Edges4.All(Spacing.XL), Children = children,
    }) with { ScrollKey = scrollKey, Grow = 1f, MinWidth = 0f };

    static Element Heading(string title) => R.Type.DetailHero(title) with { MinWidth = 0f, Wrap = TextWrap.Wrap };

    static Element ActionRow(params Element[] actions) => new BoxEl
    {
        Direction = 0, MinWidth = 0f, Wrap = true, Gap = Spacing.S, AlignItems = FlexAlign.Center, Children = actions,
    };

    static Element Field(string key, Signal<string> value, string label, string hint, int length, float width, Action<string>? change = null)
        => TextBox.Create(value, change, new TextBox.TextBoxOptions
        {
            Header = label, Placeholder = hint, Width = width, MaxLength = length,
        }) with { Key = key };

    static string Details(RadioStationResult station) => string.Join(" · ", new[]
        { station.CountryCode, station.Language, station.Codec }.Where(x => !string.IsNullOrWhiteSpace(x)));

    static Element Cover(RadioStationResult station, float size)
        => Cover(station.ArtworkUrl, size);

    static Element Cover(string? artwork, float size)
    {
        return new BoxEl
        {
            Width = size, Height = size, Shrink = 0f, ZStack = true, ClipToBounds = true,
            Fill = Tok.FillControlDefault, Corners = CornerRadius4.All(Radii.Card),
            Children = RadioLibrary.IsWebUrl(artwork)
                ? [Glyph(), new ImageEl { Key = artwork, Source = artwork!, Fit = ImageFit.Contain, Placeholder = ColorF.Transparent }]
                : [Glyph()],
        };

        Element Glyph() => new BoxEl
        {
            AlignItems = FlexAlign.Center, Justify = FlexJustify.Center,
            Children = [Icon(Icons.RadioTower, size * 0.4f, Tok.TextSecondary)],
        };
    }

    internal static Element? OnAir(string? playableUri)
    {
        if (Modules.RadioSongFor(playableUri) is not { } song) return null;
        Album album = song.MatchedTrack.IsValid ? song.MatchedTrack.Album : default;
        var metadata = new List<Element> { R.Type.TrackTitle(song.Title) with { Key = "radio-on-air-title", MinWidth = 0f, Wrap = TextWrap.Wrap } };
        if (song.Artist is { Length: > 0 } artist) metadata.Add(Caption(artist).Secondary() with { Key = "radio-on-air-artist" });
        if (album.IsValid && album.Title.Length > 0)
            metadata.Add(HyperlinkButton.Create(album.Title, () => Shell.OpenLink(album.Id.Text)) with { Key = "radio-on-air-album" });
        return new BoxEl
        {
            Key = "radio-on-air", Direction = 1, MinWidth = 0f, Gap = Spacing.S,
            Children = [
                R.Type.RailHeader(Loc.Get(Words.OnAir)) with { MinWidth = 0f, Wrap = TextWrap.Wrap },
                new BoxEl
                {
                    Direction = 0, MinWidth = 0f, Gap = Spacing.M, AlignItems = FlexAlign.Center,
                    Children = [Cover(song.ArtworkUrl, 64f), new BoxEl
                    {
                        Direction = 1, Grow = 1f, Shrink = 1f, MinWidth = 0f, Children = metadata.ToArray(),
                    }],
                },
            ],
        };
    }

    static void Open(RadioStationResult station)
    {
        RadioLibrary.Remember(station);
        Shell.GoTo(Shell.Parse("radio-station", station.Id));
    }

    static bool IsTuned(RadioStationResult station)
        => Modules.RadioIsCurrentStation(station);

    static void Tune(RadioStationResult station)
    {
        if (Platform.Args.Fake || !RadioLibrary.Valid(station)) return;
        string uri = Modules.RegisterRadioStation(station);
        bool alreadyTuned = string.Equals(Playback.CurrentId.Peek().Text, uri, StringComparison.Ordinal);
        Modules.PlayOrToggle(uri);
        if (!alreadyTuned && Guid.TryParseExact(station.Id, "D", out _))
            _ = Modules.RadioTuneAsync(new RadioTuneRequest(station.Id), CancellationToken.None);
    }

    static Element TuneButton(RadioStationResult station, bool accent = false)
    {
        bool pause = IsTuned(station);
        return Button.Create(Loc.Get(pause ? Words.Pause : Words.Tune), () => Tune(station),
            accent ? ButtonAppearance.Accent : ButtonAppearance.Standard, glyph: pause ? Icons.Pause : Icons.Play,
            isEnabled: !Platform.Args.Fake) with { Key = "radio-station-tune" };
    }

    static Element SaveButton(RadioStationResult station)
    {
        bool saved = RadioLibrary.IsSaved(station.Id);
        return Button.Create(Loc.Get(saved ? Words.Remove : Words.Save), () =>
        {
            if (!RadioLibrary.ToggleSaved(station))
                Notify.Say(Loc.Get(Words.SaveFailed), InfoBarSeverity.Error);
        }, ButtonAppearance.Subtle) with { Key = "radio-station-save" };
    }

    static Element StationRows(IEnumerable<RadioStationResult> stations, string key)
    {
        return new BoxEl { Key = key, Direction = 1, MinWidth = 0f, Gap = Spacing.XS, Children = stations.Select(Row).ToArray() };
    }

    static Element Row(RadioStationResult station) => new BoxEl
    {
        Key = "radio-row:" + station.Id, Direction = 0, Wrap = true, MinWidth = 0f, Gap = Spacing.S,
        AlignItems = FlexAlign.Center, Padding = Edges4.All(Spacing.S), Corners = CornerRadius4.All(6f),
        Fill = Tok.FillControlDefault,
        Children = [
            Cover(station, 44f),
            new BoxEl
            {
                Direction = 1, Grow = 1f, Shrink = 1f, Basis = 110f, MinWidth = 0f,
                Children = [HyperlinkButton.Create(station.Name, () => Open(station)) with
                { Key = "radio-open-station", AlignSelf = FlexAlign.Start, MinWidth = 0f }, Caption(Details(station)).Secondary()],
            },
            ActionRow(TuneButton(station), SaveButton(station)),
        ],
    };

    sealed class DirectoryPage : Component
    {
        readonly Signal<string> _query = new("");
        readonly Signal<string> _country = new("");
        readonly Signal<string> _language = new("");
        readonly Signal<string> _genre = new("");
        readonly Signal<SearchPage> _view = new(new SearchPage([], true, false, false, false, null));
        readonly Stack<int> _previous = new();
        CancellationTokenSource? _request;
        RadioSearchRequest? _issued;
        int _offset;

        sealed record SearchPage(RadioStationResult[] Stations, bool Loading, bool Cached, bool Failed, bool RateLimited, int? Next);

        public override Element Render()
        {
            var active = UseIsActive();
            string scrollKey = UseContext(Shell.PageScrollScope);
            UseEffect(() =>
            {
                if (!active.Value) { Cancel(); return; }
                RadioLibrary.Load();
                Search(_offset, debounce: false);
            });
            UseEffect(() => (Action)Cancel, DepKey.From(0));

            var page = _view.Value;
            var children = new List<Element>
            {
                Heading(Loc.Get(Words.Title)),
                ActionRow(Button.Create(Loc.Get(Words.Stations), s_openLibrary, glyph: Icons.Heart) with { Key = "radio-saved" },
                    Embed.Comp(static () => new AddPanel()) with { Key = "radio-add-panel" }),
                Field("radio-search", _query, Loc.Get(Words.Search), Loc.Get(Words.SearchHint), 120, 420f, Change),
                ActionRow(
                    Field("radio-country", _country, Loc.Get(Words.Country), Loc.Get(Words.CountryHint), 2, 112f, Change),
                    Field("radio-language", _language, Loc.Get(Words.Language), Loc.Get(Words.Any), 48, 132f, Change),
                    Field("radio-genre", _genre, Loc.Get(Words.Genre), Loc.Get(Words.Any), 48, 132f, Change)),
            };

            if (page.Cached)
                children.Add(Caption(Loc.Get(Words.Cached)).Secondary() with { Key = "radio-cached" });
            if (page.Failed)
            {
                children.Add(ActionRow(Caption(Loc.Get(page.RateLimited ? Words.Busy : Words.Unavailable)).Secondary(),
                    Button.Create(Loc.Get(Words.Retry), () => Search(_offset, false, force: true)) with { Key = "radio-retry" }));
            }
            if (page.Loading && page.Stations.Length == 0)
                children.Add(Caption(Loc.Get(Words.Loading)).Secondary() with { Key = "radio-loading" });
            if (!page.Loading && !page.Failed && page.Stations.Length == 0)
                children.Add(Caption(Loc.Get(Words.Empty)).Secondary() with { Key = "radio-empty" });
            if (page.Stations.Length > 0) children.Add(StationRows(page.Stations, "radio-results"));
            if (_previous.Count > 0 || page.Next.HasValue)
                children.Add(ActionRow(
                    Button.Create(Loc.Get(Words.Previous), Previous, isEnabled: !page.Loading && _previous.Count > 0) with { Key = "radio-previous" },
                    Button.Create(Loc.Get(Words.Next), Next, isEnabled: !page.Loading && page.Next.HasValue) with { Key = "radio-next" }));

            return Page(scrollKey + "radio", children.ToArray());
        }

        void Change(string _)
        {
            string country = _country.Peek().Trim();
            if (country.Length != 0 && (country.Length != 2 || !char.IsAsciiLetter(country[0]) || !char.IsAsciiLetter(country[1])))
            {
                Cancel();
                _view.Value = _view.Peek() with { Loading = false };
                return;
            }
            _previous.Clear();
            Search(0, debounce: true);
        }

        void Previous()
        {
            if (_previous.TryPop(out int offset)) Search(offset, debounce: false);
        }

        void Next()
        {
            if (_view.Peek().Next is not { } offset) return;
            _previous.Push(_offset);
            Search(offset, debounce: false);
        }

        void Search(int offset, bool debounce, bool force = false)
        {
            Cancel();
            _offset = offset;
            var query = new RadioSearchRequest(_query.Peek().Trim(), _country.Peek().Trim().ToUpperInvariant(),
                _language.Peek().Trim(), _genre.Peek().Trim(), offset);
            bool same = Equals(query, _issued);
            _issued = query;
            var current = _view.Peek();
            _view.Value = same ? current with { Loading = true, Failed = false } : new SearchPage([], true, false, false, false, null);
            var request = new CancellationTokenSource();
            _request = request;
            _ = Load(query, debounce, force, request, request.Token);
        }

        async Task Load(RadioSearchRequest query, bool debounce, bool force, CancellationTokenSource request, CancellationToken ct)
        {
            try
            {
                if (debounce) await Task.Delay(280, ct).ConfigureAwait(false);
                if (Platform.Args.Fake)
                {
                    Publish(FakeDirectory.Search(query));
                    return;
                }

                var result = await Modules.RadioSearchAsync(query with { ForceRefresh = force, PreferCache = !force }, ct).ConfigureAwait(false);
                bool refresh = !force && result.Cached && result.Error is not null
                    && result.RetryAtUnixMs.GetValueOrDefault() <= DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                Publish(result, refresh);
                if (refresh)
                    Publish(await Modules.RadioSearchAsync(query, ct).ConfigureAwait(false));
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }

            void Publish(RadioSearchResult result, bool loading = false) => Playback.ToUi(() =>
            {
                if (_request != request || ct.IsCancellationRequested) return;
                var previous = _view.Peek();
                var stations = result.Stations.Where(RadioLibrary.Valid).DistinctBy(x => x.Id).ToArray();
                if (stations.Length == 0 && result.Error is not null && previous.Stations.Length > 0)
                    _view.Value = previous with { Loading = loading, Cached = true, Failed = true, RateLimited = result.Error == RadioDirectory.ErrorRateLimited };
                else
                    _view.Value = new SearchPage(stations, loading, result.Cached && result.Error is not null,
                        result.Error is not null, result.Error == RadioDirectory.ErrorRateLimited, result.NextOffset);
            });
        }

        void Cancel()
        {
            if (_request is not { } request) return;
            _request = null;
            request.Cancel();
            request.Dispose();
        }
    }

    sealed class LibraryPage : Component
    {
        public override Element Render()
        {
            UseEffect(RadioLibrary.Load, DepKey.From(0));
            string scrollKey = UseContext(Shell.PageScrollScope);
            var entries = RadioLibrary.Entries;
            var saved = entries.Where(x => x.Saved).Select(x => x.Station).ToArray();
            var recent = entries.Where(x => x.LastTunedAt > 0).Take(20).Select(x => x.Station);
            return Page(scrollKey + "radio-library", Heading(Loc.Get(Words.Stations)),
                Button.Create(Loc.Get(Words.Title), s_openBrowse, glyph: Icons.RadioTower) with { Key = "radio-find", AlignSelf = FlexAlign.Start },
                Embed.Comp(static () => new AddPanel()) with { Key = "radio-add-panel" },
                saved.Length == 0 ? Caption(Loc.Get(Words.SavedEmpty)).Secondary() : StationRows(saved, "radio-favorites"),
                R.Type.ModuleHeader(Loc.Get(Words.Recent)), StationRows(recent, "radio-recent"));
        }
    }

    sealed class AddPanel : Component
    {
        readonly Signal<bool> _expanded = new(false);
        readonly Signal<string> _url = new("");
        readonly Signal<string> _name = new("");
        readonly Signal<string?> _error = new(null);

        public override Element Render()
        {
            if (!_expanded.Value)
                return Button.Create(Loc.Get(Words.AddByUrl), () => _expanded.Value = true, glyph: Icons.Link)
                    with { Key = "radio-add", AlignSelf = FlexAlign.Start };
            return new BoxEl
            {
                Direction = 1, MinWidth = 0f, Gap = Spacing.S, AlignItems = FlexAlign.Start,
                Children = [
                    Field("radio-add-url", _url, Loc.Get(Words.StreamUrl), "https://", 4096, 420f),
                    Field("radio-add-name", _name, Loc.Get(Words.Name), Loc.Get(Words.Optional), 120, 420f),
                    Caption(_error.Value ?? "").Secondary() with { Visible = _error.Value is not null },
                    ActionRow(Button.Create(Loc.Get(Words.Save), Save, ButtonAppearance.Accent) with { Key = "radio-add-save" },
                        Button.Create(Loc.Get(Words.Cancel), () => _expanded.Value = false) with { Key = "radio-add-cancel" }),
                ],
            };
        }

        void Save()
        {
            string input = _url.Peek();
            if (!RadioLibrary.IsWebUrl(input)) { _error.Value = Loc.Get(Words.InvalidUrl); return; }
            var station = RadioLibrary.Create(input, _name.Peek());
            if (!RadioLibrary.Save(station)) { _error.Value = Loc.Get(Words.SaveFailed); return; }
            _expanded.Value = false;
            _error.Value = null;
            _url.Value = _name.Value = "";
            Open(station);
        }
    }

    sealed class StationPage(string id) : Component
    {
        readonly Signal<RadioStationResult?> _station = new(null);
        readonly Signal<bool> _loading = new(true);
        CancellationTokenSource? _request;

        public override Element Render()
        {
            string scrollKey = UseContext(Shell.PageScrollScope);
            var active = UseIsActive();
            UseEffect(() =>
            {
                if (!active.Value) { Cancel(); return; }
                RadioLibrary.Load();
                if (RadioLibrary.Find(id) is { } known)
                {
                    _station.Value = known;
                    _loading.Value = false;
                }
                else if (Guid.TryParseExact(id, "D", out _) && Modules.RadioDirectoryAvailable)
                {
                    _loading.Value = true;
                    var request = new CancellationTokenSource();
                    _request = request;
                    _ = Lookup(request, request.Token);
                }
                else _loading.Value = false;
            });
            UseEffect(() => (Action)Cancel, DepKey.From(0));

            var station = _station.Value;
            if (station is null)
                return Page(scrollKey + "radio-station", Heading(Loc.Get(Words.Station)),
                    Caption(Loc.Get(_loading.Value ? Words.Loading : Words.StationUnavailable)).Secondary(),
                    Button.Create(Loc.Get(Words.Title), s_openBrowse) with { AlignSelf = FlexAlign.Start });

            var actions = new List<Element> { TuneButton(station, accent: true), SaveButton(station) };
            if (RadioLibrary.IsWebUrl(station.Homepage))
                actions.Add(Button.Create(Loc.Get(Words.Website), () => Shell.OpenBrowser(station.Homepage), glyph: Icons.Globe));
            string stationStatus = Loc.Get(Words.Station);
            if (IsTuned(station))
                stationStatus += " · " + Loc.Get(Words.Live);
            Element hero = new BoxEl
            {
                Direction = 0, MinWidth = 0f, Wrap = true, Gap = Spacing.L, AlignItems = FlexAlign.Center,
                Children = [Cover(station, 136f), new BoxEl
                {
                    Direction = 1, MinWidth = 0f, Grow = 1f, Shrink = 1f, Basis = 164f, Gap = Spacing.S,
                    Children = [Caption(stationStatus).Secondary(), Heading(station.Name), Caption(Details(station)).Secondary(), ActionRow(actions.ToArray())],
                }],
            };
            if (IsTuned(station) && OnAir(Playback.CurrentId.Value.Text) is { } song)
                return Page(scrollKey + "radio-station:" + id, hero, song);
            return Page(scrollKey + "radio-station:" + id, hero);
        }

        async Task Lookup(CancellationTokenSource request, CancellationToken ct)
        {
            try
            {
                var result = await Modules.RadioStationAsync(new RadioStationRequest(id), ct).ConfigureAwait(false);
                Playback.ToUi(() =>
                {
                    if (_request != request || ct.IsCancellationRequested) return;
                    if (result.Station is { } station && RadioLibrary.Valid(station))
                    {
                        RadioLibrary.Remember(station);
                        _station.Value = station;
                    }
                    _loading.Value = false;
                });
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { }
        }

        void Cancel()
        {
            if (_request is not { } request) return;
            _request = null;
            request.Cancel();
            request.Dispose();
        }
    }

    static class FakeDirectory
    {
        static readonly RadioStationResult[] s_stations =
        [
            new("44fa4151-40c4-48d3-9734-14077e2979d1", "Sky Radio", "https://example.test/sky", null, null, null, "NL", "Dutch", "pop", "MP3"),
            new("ae96454a-c668-4597-90ce-2c2d506a15dc", "Radio 538", "https://example.test/538", null, null, null, "NL", "Dutch", "hits", "MP3"),
            new("04d752a1-c4d7-4761-8c8d-4c12e129412f", "Jazz Sakura", "https://example.test/jazz", null, null, null, "JP", "Japanese", "jazz", "AAC"),
        ];

        public static RadioSearchResult Search(RadioSearchRequest q) => new(
            s_stations.Where(x => Has(x.Name, q.Query) && Has(x.CountryCode, q.CountryCode)
                && Has(x.Language, q.Language) && Has(x.Tags, q.Tag)).ToArray(), null, false, null, null);

        static bool Has(string? value, string? filter) => string.IsNullOrEmpty(filter) || value?.Contains(filter, StringComparison.OrdinalIgnoreCase) == true;
    }
}
