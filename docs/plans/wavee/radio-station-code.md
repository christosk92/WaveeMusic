# Make your own radio station: the code

Companion of `radio-station-implementation.md` (31 December 2026). The code itself is in two patches, made from the draft that compiles and ran:

| File | On | What |
|---|---|---|
| `radio-station/draft-app.patch` | WaveeMusic `5c9e97a4c` (`release/0.4.5`) | 41 new files, 28 changed (+314 −31) |
| `radio-station/draft-engine.patch` | fluent-gpu `b7526606` | 1 changed (+16 −2) |

```powershell
# in a worktree of each repo, on a new branch
git apply --3way --index <plans>\radio-station\draft-app.patch
git apply --3way --index <plans>\radio-station\draft-engine.patch
dotnet build src/apps/Wavee/Wavee.csproj -c Debug -p:EngineRoot=<the engine worktree>\
```

Both were applied to a clean copy and gave back exactly the draft. It is **one piece**, written to prove the plan. A slice takes its own files out of it and leaves out the calls into later slices;
every line still gets a normal review. Paths below are under `src/apps/Wavee/`.

- [1. New files](#1-new-files), per slice: what each is for, and what it offers to the others
- [2. Changes in existing files](#2-changes-in-existing-files), in full
- [3. The engine](#3-the-engine), in full
- [4. S7: stations for your own assistant](#4-s7-stations-for-your-own-assistant), place by place. Not drafted

## 1. New files

### S1: a station that plays

#### `Stations/Station.cs` · 390 lines

```text
A radio station of the listener's own: the document its file holds. Immutable: an edit is a `with` and a Stations.Save.

Role: CORE (values only; no clock, no IO, no Playback, no Entities)
Spec: docs/plans/wavee/radio-station-implementation.md §4
```

```csharp
internal sealed record StationDoc
    public int Format
    public string Id
    public string Name
    public string[] Syllables
    public StationTune Tune
    public uint Color
    public string Wish
    public StationRule[] Rules
    public StationEvening Evening
    public StationHour Hour
    public string Host
    public string Language
    public StationCountdown? Countdown
    public DateTimeOffset Created
    public DateTimeOffset Changed
    public Dictionary<string, JsonElement>? Extra
internal sealed record StationTune
    public byte[] Steps
    public byte Key
    public byte Long
internal enum SongSource : byte
internal abstract record StationRule
    public string Id
    public string Said
    public bool On
internal sealed record SongsRule : StationRule
    public SongSource From
    public string Ref
    public string Query
    public string[] Tags
    public int YearFrom
    public int YearTo
    public float Share
internal sealed record WithoutRule : StationRule
    public string[] Tags
    public string[] Uris
    public bool Explicit
internal sealed record BendRule : StationRule
    public TimeOnly At
    public bool FromThen
    public float To
internal sealed record StationEvening
    public TimeOnly From
    public int Minutes
    public byte[] Line
    public StationBox[] Boxes
internal sealed record StationBox
    public string Id
    public TimeOnly At
    public byte Songs
    public required SongsRule Source
internal enum LightKind : byte
internal sealed record StationHour
    public byte Jingles
    public byte Talk
    public StationLight[] Lights
    public TimeOnly QuietFrom
    public TimeOnly QuietTo
internal sealed record StationLight
    public string Id
    public LightKind Kind
    public byte Minute
    public string Clip
    public StationNewsItems News
    public string Source
internal enum StationNewsItems : byte
internal sealed record StationCountdown
    public string Title
    public string[] Songs
    public int[] Plays
    public string Basis
    public DateTimeOffset EndsAt
    public byte Talk
    public bool KeepTopTenSecret
    public Dictionary<string, string> Lines
internal sealed partial class StationJson : JsonSerializerContext
internal sealed class SmallNumbers : JsonConverter<byte[]>
internal sealed class HexColor : JsonConverter<uint>
internal static class StationIds
    public static string New()
    public static ulong Stable(ReadOnlySpan<char> text)
    public static bool IsValid(ReadOnlySpan<char> id)
internal static class StationLimits
    public static StationDoc? Read(ReadOnlyMemory<byte> bytes, out bool tooNew)
    public static int FormatIn(ReadOnlyMemory<byte> bytes, string inside)
    public static StationDoc? Admit(StationDoc? doc)
    public static string OneLine(string text, int max)
internal static class StationName
    public static string[] Split(string name)
```

#### `Stations/Station.Store.cs` · 207 lines

```text
The listener's stations and hosts on disk. One small file each, so a broken one costs one station and never the shelf.

  %LOCALAPPDATA%\Wavee\stations\<account>\<id>.json      a station (Station.cs)
  %LOCALAPPDATA%\Wavee\stations\hosts\<id>.md            a host (Station.Host.cs): plain text, to read, change and share
  %LOCALAPPDATA%\Wavee\stations\clips\…                  made sounds (Station.Clips.cs): a cache, may be thrown away
  %LOCALAPPDATA%\Wavee\plays\<account>\<year-month>.tsv  what was listened to (Station.Log.cs)

Never in the library database: that is a cache, and an update that changes a column starts it empty (Entities/Store.cs).

Role: SHELL (files), UI thread; writes go through SidebarFileStore (300 ms debounce, temp file, fsync, .bak)
Spec: docs/plans/wavee/radio-station-implementation.md §4.5
```

```csharp
internal enum StationFileState : byte
internal static class Stations
        public required SidebarFileStore File
        public required StationDoc Doc
        public StationFileState State
    public static IReadSignal<int> Changed
    internal static string DataFolder
    public static string Root
    public static void EnsureAccount(string key)
    public static StationDoc[] All()
    public static StationDoc? Of(string id)
    public static StationFileState StateOf(string id)
    public static bool Save(StationDoc doc)
    public static bool Delete(string id)
    public static bool Undelete(string id)
    public static byte[] Export(StationDoc doc, StationHost? host)
    public static (StationDoc Station, StationHost? Host)? Import(ReadOnlyMemory<byte> bytes, out bool tooNew)
    public static void FlushNow()
internal sealed record StationParcel
    public string Kind
    public int Format
    public StationDoc? Station
    public string Host
internal static class StationKeys
    public static readonly string[] Names
    public static IReadSignal<int> Changed
    public static bool Has(string name)
    public static string Get(string name)
    public static void Set(string name, string key)
```

#### `Stations/Station.Pool.cs` · 233 lines

```text
From "what Wavee heard" to the songs a station may play: read each source from the tables, ask for what is missing, leave out what the
listener does not want, and hand the picker a plain array.

Role: SHELL (reads the entity tables, UI thread only; the array it returns is safe on any thread)
Spec: docs/plans/wavee/radio-station-implementation.md §5.1, §5.2

  rule ─► slots (Liked, a playlist, an artist, a search, the log, near what is there)
       ─► Entities.Ensure(what a pick needs)          300 songs a request; a big library is there in a few seconds and grows meanwhile
       ─► out: unplayable, banned, "without", wrong years, wrong chips, the same recording twice
       ─► StationSong[], ranked by how lively they are
```

```csharp
internal enum PoolRowState : byte
internal readonly record struct PoolRow(string RuleId, int Songs, PoolRowState State)
internal sealed record StationPool(StationSong[] Songs, float[] Shares, SongsRule[] Sources, PoolRow[] Rows, bool Complete)
    public static readonly StationPool None
    public long LengthMs
internal static class StationPools
    public static StationPool Build(StationDoc doc, IReadOnlyDictionary<ulong, long> heard, IReadOnlyList<string> playedUris)
    internal static ulong Recording(Track t, EntityId id)
    internal static int RecordedIn(Track t)
```

#### `Stations/Station.Picker.cs` · 385 lines

```text
Which song comes next. PURE: the same pool, line, history and seed give the same songs, so a run can be replayed from its log.

Role: CORE
Spec: docs/plans/wavee/radio-station-implementation.md §5

  hard rules first (they relax in ONE order when nothing is left, and the relaxation is logged):
    1 not on the listener's "never" list                         never relaxed
    2 the same recording not within RepeatMinutes                relaxed 4th
    3 the same artist not within ArtistMinutes                   relaxed 3rd (half the time first)
    4 never two songs new to the listener in a row               relaxed 2nd
    5 the box's own source while a box runs                      relaxed 1st
  then the cheapest song: how far from the line, how well it follows the last one, what each source is owed.
```

```csharp
internal readonly record struct StationSong( EntityId Id, ulong Recording, ulong Artist, int DurationMs, float Energy, ushort TempoX10, byte Camelot, byte Source,
internal readonly record struct StationPick(int Index, float Cost, float Line, StationRelax Relaxed)
internal enum StationRelax : byte
internal sealed class StationMemory
    public readonly record struct Heard(ulong Recording, ulong Artist, long AtMs, byte Source, bool New)
    public int Count
    public ref readonly Heard this[int back]
    public void Add(in StationSong song, long atMs)
    public StationMemory Copy()
internal static class StationPicker
    internal static class W
    public static StationPick Next(ReadOnlySpan<StationSong> pool, StationMemory heard, long atMs, float line, int box, ReadOnlySpan<float> shares, ulong seed)
    public static int Cheapest(ReadOnlySpan<StationSong> pool, StationMemory heard, long atMs, float line, int box, ReadOnlySpan<float> shares, ulong seed, Span<int> into, Span<float> costs)
    internal static float TempoJump(ushort a, ushort b)
    internal static float KeyClash(byte a, byte b)
internal static class StationEnergy
    public static float Raw(ushort tempoX10, IEnumerable<string> tags, float fullness)
    public static void Rank(Span<float> raw)
internal static class StationLine
    public static float At(StationEvening e, TimeOnly at)
    public static byte[] Near(ReadOnlySpan<byte> line, double t, double width, float to)
    public static byte[] After(ReadOnlySpan<byte> line, double t, float to)
internal sealed record PickOrder(StationSong[] Pool, float[] Shares, StationMemory Heard, StationEvening Evening, (TimeOnly At, int Songs, int Source)[] Boxes, DateTime From, DateTime[] News, int Count, ulong Seed)
internal readonly record struct PickedSong(EntityId Song, DateTime At, StationPick Pick)
internal static class StationBlock
    public static List<PickedSong> Pick(PickOrder o)
```

#### `Stations/Station.Log.cs` · 133 lines

```text
What was listened to on this PC, from the day this ships: one line per play that ended, only ever added to. It is what an honest Top 50, "not
heard for years" and "you played this last Christmas" stand on. Wavee keeps no such thing today: PlayLog holds the last 200 STARTS.

  2026-12-31T17:42:03Z <tab> spotify:track:… <tab> 1a2b…(recording) <tab> 187000 (heard) <tab> 214000 (length) <tab> s

The last column says how it came: s = a station chose it, u = the listener did. A private session writes nothing. It never leaves the PC; the
page that shows it has "Delete my listening log".

Role: SHELL (files, a worker), Top and Counts are PURE
Spec: docs/plans/wavee/radio-station-implementation.md §11
```

```csharp
internal readonly record struct StationPlay(DateTimeOffset At, string Uri, ulong Recording, int HeardMs, int LengthMs, bool ByStation)
    public bool Counts
internal readonly record struct TopSong(string Uri, ulong Recording, int Plays, long HeardMs, DateTimeOffset Last)
internal static class ListeningLog
    public static void Open(string accountKey)
    public static void Note(in StationPlay p)
    public static void Flush()
    public static List<StationPlay> Read(DateTimeOffset from)
    public static void DeleteAll()
    public static TopSong[] Top(IReadOnlyList<StationPlay> plays, int count)
```

#### `Stations/Station.Fake.cs` · 84 lines

```text
`--fake` only: three stations on the shelf, a voice that hums, and a made-up bulletin. No network, and no file outside the demo's own folder
(Sidebar.ProfileDir: one per process, deleted at exit).

Role: FIXTURE
Spec: docs/plans/wavee/radio-station-implementation.md §16.2
```

```csharp
internal static class StationFixture
    public static StationDoc[] Docs()
    public static StationReport Report(StationNewsItems want, DateTime at)
    public sealed class Hum : IStationVoice
        public static readonly Hum Voice
        public string Id
        public string Name
        public string Language
        public bool LeavesThisPc
        public VoiceState State
        public Task<Sound?> Say(string text, string language, CancellationToken ct)
```

#### `Entities/Entities.Fake.Station.cs` · 52 lines

```text
`--fake`: what a station reads of a song that the demo catalogue does not have: where it ends and where they sing. Asked for by the inspector's
`station do=seed`, not at the seed: the Mix fixtures' pages show which songs have cues.

Role: FIXTURE
Spec: docs/plans/wavee/radio-station-implementation.md §16.2
```

```csharp
public static partial class Entities
    internal static partial class LibrarySeed
        public static int SeedStationSongs()
```

#### `Playback/Playback.Station.cs` · 314 lines

```text
A station of the listener's own on the deck: a context whose rows Wavee picks itself, a page at a time, for as long as it plays.

Role: HOST (UI thread; picking runs on a worker over copies)
Spec: docs/plans/wavee/radio-station-implementation.md §7

  "Go on air" ─► PlayStation ─► the pool, twelve picks (worker) ─► StartStation: rows in the queue, Input.PlayFrom, the locks, "more pages"
  the refill (Playback.Refill.cs: fewer than eight songs ahead) ─► RequestPage ─► PageStation: twelve more picks ─► Input.Paged(n, more)
  every drain ─► PlanStation (Playback.Station.Breaks.cs): what goes between the next three pairs of songs

The reducer knows nothing of stations: no new input, effect or field. It never sees a page that failed: "no more" is for good there
(Playback.Transitions.cs, DoPaged), so an empty answer first relaxes the picker's rules and only an empty pool ends the station.
```

```csharp
public static partial class Playback
    internal static partial class Air
        internal sealed partial class Show
        public static Show? Current
        public static IReadSignal<int> Changed
        internal static void Touch(Show show)
        internal static Show? Of(EntityId context)
        public static EntityId IdOf(string stationId)
        internal static bool Is(EntityId context)
        internal static string StationIdOf(EntityId context)
        internal static int PagesAhead(EntityId context, ReadOnlySpan<QueueEdge> rows, int cursor)
        internal static void Begin(Show show)
        internal static void Leave(EntityId context)
        internal static void Reload(string stationId)
        internal static string LanguageOf(StationDoc doc)
        internal static IReadOnlyDictionary<ulong, long> LastHeard
        internal static string[] PlayedUris
        internal static DateTimeOffset CountedSince
        internal static PlayedBefore? BeforeOf(ulong recording)
        internal static void ReadLog()
        internal static void NotePlay(EntityId id, int heardMs, bool byStation)
        internal static StationPool PoolOf(StationDoc doc)
        internal static PickOrder Order(Show show, DateTime from, int count)
    internal static void PlayStation(EntityId context)
```

#### `Theming/Contracts/StationProps.cs` · 576 lines

```text
What the station's screens draw and which verbs they may call. The core hosts (Entities/Station.*.cs) fold the station's file, the show on
air, the deck and the queue into these values; a theme draws them. Every text is final (localized, formatted). Every number a drawing needs is
here, so no theme measures, snaps or decides.

Spec: docs/plans/wavee/radio-station-implementation.md §13
```

```csharp
public sealed record StationSign
    public static readonly StationSign Empty
    public required string Name
    public required ImmutableArray<string> Pieces
    public required ImmutableArray<byte> Steps
    public required int Long
    public required ColorF Color
    public required ColorF Ink
    public required ColorF Ball
    public required ColorF BallInk
public sealed record StationSignProps
    public required StationSign Sign
    public required float Size
    public IReadSignal<int>? Singing
public enum StationPhase : byte
public enum StationPlace : byte
public sealed record StationSongCard(string Key, string Title, string Artist, string Art, string When, StationPlace Place)
    public Action? OpenArtist
    public Action? Play
    public string Why
    public Func<ContextMenuModel?>? Menu
public enum StationJoinKind : byte
public enum StationJoinState : byte
public sealed record StationJoinCard(string Key, StationJoinKind Kind, StationJoinState State, string Title, string Line)
    public string Note
    public Action? Hear
    public Action? Change
    public Action? MoreLikeThis
    public Action? NotToday
    public string Name
public enum StationNewsKind : byte
public sealed record StationNewsCard(string Key, StationNewsKind Kind, string Title, string Detail, string Look, int FromMs, int ToMs)
public sealed record StationAir
    public static readonly StationAir Empty
    public ImmutableArray<StationSongCard> Songs
    public ImmutableArray<StationJoinCard> Joins
    public string Line
    public string Mood
    public ImmutableArray<StationNewsCard> News
    public string Caption
    public string CaptionKey
    public int CaptionMs
    public string Credit
    public ImmutableArray<StationLink> Credits
    public string VoiceNote
public sealed record StationLink(string Label, Action Open)
public enum StationStep : byte
public interface IStationPageHost
public sealed record StationPageProps
    public required IStationPageHost Host
    public required string RouteKey
public sealed record StationStepTab(StationStep Step, string Label, bool On)
public sealed record StationEditorProps
    public required string RouteKey
    public required StationStep Step
    public required string Title
    public required string Subtitle
    public required ImmutableArray<StationStepTab> Steps
    public required Action<StationStep> Go
    public required StationSign Sign
    public required bool CanUndo
    public required bool CanRedo
    public required Action Undo
    public required Action Redo
    public required string DoneLabel
    public required Action Done
    public StationWishModel? Wish
    public StationLineModel? Evening
    public StationHourModel? Hour
    public StationTuneModel? Tune
    public StationHostModel? Host
public sealed record StationHeard(string Key, string Title, string Detail, bool On, Action<bool> Set)
    public bool Reading
    public Action? Edit
    public Action? Remove
public sealed record StationWishModel
    public required Func<Signal<string>> Text
    public required int TextMax
    public required string Placeholder
    public required Action Read
    public required ImmutableArray<StationHeard> Heard
    public required string Reader
    public required string Count
    public required ImmutableArray<StationSongCard> OpensWith
    public required Action FromPlaylist
    public required Action FromArtist
    public required bool CanHearName
    public required Action HearName
    public required Action AnotherName
public readonly record struct StationTick(float X, string Label)
public enum StationDotKind : byte
public sealed record StationDot(string Key, StationDotKind Kind, float X, float Y, string Title, string Artist, string Art)
    public bool New
    public bool Named
public sealed record StationToken(string Key, StationDotKind Kind, string Label, string Art)
public sealed record StationIdea(ImmutableArray<float> Heights, string Question, Action Yes, Action No)
public sealed record StationLineModel
    public required ImmutableArray<float> Heights
    public required ImmutableArray<StationTick> Ticks
    public required string High
    public required string Middle
    public required string Low
    public required ImmutableArray<StationDot> Dots
    public required ImmutableArray<StationToken> Tokens
    public StationIdea? Idea
    public required Func<float, float, ImmutableArray<float>> Pull
    public required Action<float, float> Commit
    public required int Handles
    public required Action<int, int> Nudge
    public required Action<string, float> Drop
    public required Action<string, float> MoveDot
    public required Action<string> Remove
    public required Func<Signal<string>> Say
    public required Action Sketch
    public required string HearLabel
    public required Action Hear
    public required Func<float> HearAt
public enum StationLightKind : byte
public sealed record StationGapSpot(int Index, float X, string Time, bool Quarter)
public sealed record StationLightCard(string Key, StationLightKind Kind, string Label, string Glyph, int Gap)
    public bool Selected
    public string Name
public sealed record StationSwitch(string Label, bool On, Action<bool> Set)
public sealed record StationNewsChoice(string Title, string Detail, ImmutableArray<StationSwitch> Items, ImmutableArray<string> Sources, int Source, Action<int> PickSource, string Promise)
    public Func<Signal<string>>? Town
    public Action? FindTown
    public string TownNote
public sealed record StationHourModel
    public required ImmutableArray<StationTick> Marks
    public required ImmutableArray<StationGapSpot> Gaps
    public required ImmutableArray<string> Covers
    public required ImmutableArray<StationLightCard> Lights
    public required ImmutableArray<StationLightCard> Box
    public required Action<string> Select
    public required Func<string, int, bool> CanHang
    public required Action<string, int> Hang
    public required Action<string> TakeOff
    public StationNewsChoice? News
    public required string Sentence
    public required string HearLabel
    public required Action Hear
    public required Func<float> HearAt
public sealed record StationVoiceChoice(string Id, string Label, string Detail, bool On)
public sealed record StationUse(string Key, string Title, string When, ColorF Color, Action Hear)
    public Action? Remove
public sealed record StationTuneModel
    public required StationSign Sign
    public required Action<int, int> SetStep
    public required Action<int, string> SetPiece
    public required ImmutableArray<string> Skins
    public required int Skin
    public required Action<int> PickSkin
    public required ImmutableArray<StationVoiceChoice> Voices
    public required Action<string> PickVoice
    public required string VoiceNote
    public required IReadSignal<bool> Playing
    public required IReadSignal<int> Singing
    public required Action Play
    public required Action AnotherTune
    public required Action FirstTune
    public required ImmutableArray<StationUse> Uses
    public required Action Record
    public required Action AddFile
public readonly record struct StationFace(ColorF Ground, ColorF Skin, ColorF Hair, byte HairShape, byte Eyes, byte Mouth, bool Glasses, bool Moustache)
public sealed record StationHostCard(string Key, string Name, string Word, StationFace Face, bool On, Action Pick)
public sealed record StationDial(string Low, string High, int Value, Action<int> Set)
public sealed record StationHostModel
    public required ImmutableArray<StationHostCard> Hosts
    public required Action Invent
    public required string Line
    public required Action Hear
    public required ImmutableArray<StationDial> Dials
    public required string FileName
    public required Func<Signal<string>> File
    public required Action SaveFile
    public required string FileProblem
    public required string PutLabel
    public required Action PutOnAir
    public required Action HowLinesAreMade
    public required Action TestIt
    public required Action Share
    public required Action Paste
public sealed record StationJoinChoice(StationJoinKind Kind, string Title, string Detail, bool On, string Why)
public sealed record StationJoinLanes
    public required float[] LevelsA
    public required float[] LevelsB
    public required int StepMs
    public required long FromMs
    public required long SpanMs
    public required long LastNoteMs
    public required long ClipMs
    public required long ClipLengthMs
    public required long BStartMs
    public required long FirstWordMs
    public required float[] GainA
    public required float[] GainB
    public required Func<long, long> SnapClip
    public required Func<long, StationJoinLanes> Preview
    public required Action<long> CommitClip
public sealed record StationBreakProps
    public required string RouteKey
    public required string Title
    public required StationSongCard A
    public required StationSongCard B
    public required string ClipTitle
    public required string ClipDetail
    public required ImmutableArray<StationJoinChoice> Kinds
    public required Action<StationJoinKind> Pick
    public required StationJoinLanes Lanes
    public required ImmutableArray<string> Promises
    public Func<Signal<string>>? Words
    public string WordsLabel
    public Action? WriteAnother
    public required Func<string> Fit
    public required IReadSignal<bool> Playing
    public required Action Hear
    public required Func<float> HearAt
    public required Action Back
public sealed record StationFactCard(string Text, string Source)
public enum StationCheckState : byte
public sealed record StationTry(string Key, string Text, ImmutableArray<StationCheckState> Checks, string Why, bool OnAir)
public sealed record StationMakerChoice(string Id, string Label, bool On)
public sealed record StationPipelineModel
    public required ImmutableArray<StationHostCard> Hosts
    public required ImmutableArray<StationFactCard> Facts
    public required ImmutableArray<StationTry> Tries
    public required ImmutableArray<string> CheckNames
    public required ImmutableArray<StationMakerChoice> Writers
    public required Action<string> PickWriter
    public required string WriterNote
    public required ImmutableArray<StationMakerChoice> Checkers
    public required Action<string> PickChecker
    public required string CheckerNote
    public required bool CheckerWarns
    public required ImmutableArray<StationMakerChoice> Voices
    public required Action<string> PickVoice
    public required string VoiceNote
    public required string Cost
    public required IReadSignal<bool> Working
    public required Action Again
    public required Action HearIt
    public required Action Test
public sealed record StationRound(int Index, int Count, string Moment, Action HearOne, Action HearTwo, Action PickOne, Action PickTwo, Action CannotTell)
public sealed record StationPicked(string Art, string Line, string Side)
public sealed record StationScore(string Name, int Passed, int Count, ImmutableArray<bool> Dots, string Stopped)
public sealed record StationTestModel
    public required IReadSignal<int> Hearing
    public StationRound? Round
    public string Outcome
    public string Advice
    public ImmutableArray<(string Old, string New)> Changes
    public ImmutableArray<StationPicked> Picked
    public ImmutableArray<StationScore> Scores
    public string KeepLabel
    public Action? Keep
    public string BackLabel
    public Action? GoBack
    public Action? FiveMore
public sealed record StationWorkshopProps
    public required string RouteKey
    public required string Title
    public required string Subtitle
    public StationPipelineModel? Pipeline
    public StationTestModel? Test
public sealed record StationCountRow(int Place, string Title, string Artist, string Art, string Plays, string Line, bool Secret)
    public Action? Hear
    public Action<string>? SetLine
public sealed record StationCountdownProps
    public required string RouteKey
    public required string Title
    public required string When
    public required string Basis
    public required ImmutableArray<StationTick> Times
    public required ImmutableArray<StationCountRow> Rows
    public required ImmutableArray<StationHostCard> Hosts
    public required int Talk
    public required ImmutableArray<string> TalkLabels
    public required Action<int> SetTalk
    public required StationSwitch Secret
    public required ImmutableArray<StationMakerChoice> Voices
    public required Action<string> PickVoice
    public required string Cost
    public required Func<string> RecordLabel
    public required Action Record
    public required Action SeeItLive
    public required IReadSignal<int> OnAir
    public required IStationPageHost Host
```

#### `Theming/Contracts/ViewKeys.Station.cs` · 31 lines

```text
The listener's own radio station: its page, its editor, one join between two songs, the count-down, and its sign.

Spec: docs/plans/wavee/radio-station-implementation.md §13
```

```csharp
public static partial class ViewKeys
    public static readonly ViewKey<StationPageProps> StationPage
    public static readonly ViewKey<StationEditorProps> StationEditor
    public static readonly ViewKey<StationBreakProps> StationBreak
    public static readonly ViewKey<StationWorkshopProps> StationWorkshop
    public static readonly ViewKey<StationCountdownProps> StationCountdown
    public static readonly ViewKey<StationSignProps> StationSign
```

#### `Entities/Station.Page.cs` · 362 lines

```text
The page of the listener's own station (ViewKeys.StationPage), route `station:<id>`.

  the host (StationScreen.View, a [CoreHost]) folds on an edge, never per frame: the station's file, the show on air, the deck, the queue and every
  break become one StationAir value and one phase; it hands the template the reads a frame needs (the clock, the song's progress, how far the voice is).

Role: UI (a core host: hooks, effects, verbs; no element of its own)
Spec: docs/plans/wavee/radio-station-implementation.md §13.3
```

```csharp
public static class StationScreen
    internal static readonly Signal<string> InspectPhase
    public static void Install()
    internal static StationSign SignOf(StationDoc doc)
        public IReadSignal<StationPhase> Phase
        public IReadSignal<StationSign> Sign
        public IReadSignal<StationAir> Air
        public IReadSignal<string> Selected
        public IReadSignal<int> Talk
        public IReadSignal<int> Jingles
        public IReadSignal<bool> Moving
        public IReadSignal<int> Singing
        public Func<string> Clock
        public Func<float> Progress
        public Func<int> CaptionElapsedMs
        public Action<string> Select
        public Action<int> SetTalk
        public Action<int> SetJingles
        public Action GoOnAir
        public Action Stop
        public Action<string> Rename
        public Action<StationStep> Edit
        public Func<ContextMenuModel?>? Menu
        public IReadSignal<string> Note
        public string NoteActionLabel
        public Action? NoteAction
```

#### `Themes/Common/CommonStationPage.cs` · 377 lines

```text
  ┌ band, in the station's colour ──────────────────────────────────────────┐
  │          ( F )                                    17:41                                                                    │
  │   (chen)      (   M   )                           On air: Lovely Day, Bill Withers                                          │
  │ (Kit)                                             Talk     [ Off | A little | More ]                                        │
  │                                                   Jingles  [ Off |  Some    | More ]                                        │
  └────────────────────────────────────────────────────────────────────────────
   [song] → [song] ⋯ [ NOW ] ● [song] → [song] ⋯                 the round marks are the joins; the filled one is open below
  ┌ the chosen join: what happens, what is said, why it was left out ─────────────────── More like this · Not here ─────────────┐

The band, the row and the card keep their heights in every phase, so going on air, talking and the news swap what is in them and move nothing.
```

#### `Themes/Common/CommonStationMark.cs` · 75 lines

#### `Themes/Common/Rules/CommonStationRules.cs` · 85 lines

```text
One page (Themes/Common/CommonStationPage.cs) in two voices: Fluent (WinUI and Classic: the sign and the facts on a band in the station's colour) and
Metro (Zune: the name in display type, the balls bare on the page). Each theme builds a `CommonStationLook` per tier in its own Rules.
```

#### `Themes/Classic/Structure/Rules/ClassicStationRules.cs` · 48 lines

#### `Themes/WinUi/Structure/Rules/WinUiStationRules.cs` · 54 lines

#### `Themes/Zune/Structure/Rules/ZuneStationRules.cs` · 54 lines

#### `Themes/Classic/Structure/Views/Station/ClassicStationPage.cs` · 15 lines

#### `Themes/WinUi/Structure/Views/Station/WinUiStationPage.cs` · 15 lines

#### `Themes/Zune/Structure/Views/Station/ZuneStationPage.cs` · 15 lines

#### `Screens/Diagnostics.Inspect.Station.cs` · 200 lines

```text
the `station` verb: the shelf, the station on air, what it put between the songs and why, and a real-time run of it.

  station                          the shelf; on air: the pool, the queue ahead, every break with its state, its clip and its times
  station do=seed jingles=2 talk=2 news=1   cues and singing for the demo songs, the demo station's amounts, and a news light `news` minutes from now
  station do=play id=kitchenfm2    go on air as the button does, wait for the load
  station do=run ms=30000 near=25000 until=change|news   first jump to 25 s before the end, then real time in 16 ms frames; the timeline of what changed, and how the shown position kept up with the clock
  station do=choose kind=jingle    what goes between the playing song and the next one

Role: SHELL (UI thread)
Spec: docs/plans/wavee/radio-station-implementation.md §16.3
```

```csharp
public static partial class Diagnostics
    public sealed partial class InspectSession
```

### S2: it sings its name

#### `Stations/Station.Render.cs` · 326 lines

```text
The offline mixer: layers of sound put at a time, a level, a side and a room, summed into one stereo clip. A jingle, a host line and a
whole bulletin are made here, minutes before they are needed, on a pool thread; the player only ever plays the finished file.

Role: CORE (arrays in, arrays out; no IO, no device)
Spec: docs/plans/wavee/radio-station-implementation.md §8.3
```

```csharp
internal readonly record struct Sound(float[] Pcm, int Channels = 1)
    public int Frames
    public double Seconds
internal sealed class StationMix
    public StationMix(double seconds)
    public double Seconds
    public void Add(in Sound s, double at, float gain = 1f, float pan = 0f, float room = 0f)
    public void AddShaped(in Sound s, double at, float gain, ReadOnlySpan<(double At, float Level)> points)
    public Sound Finish(double roomSeconds, float lufs, double fadeOut = 0.25)
internal static class StationLoudness
    public static float Integrated(in Sound s)
    public static float PeakDb(in Sound s)
internal struct Biquad
    public double Step(double x)
    public static Biquad HighShelf(double hz, double db, double q)
    public static Biquad HighPass(double hz, double q = 0.7071)
    public static Biquad LowPass(double hz, double q = 0.7071)
    public static void Run(Biquad f, Span<float> x)
internal static class StationWav
    public static byte[] Write(in Sound s)
    public static Sound? Read(ReadOnlySpan<byte> file)
internal static class StationResample
    public static Sound To(in Sound s, int rate)
```

#### `Stations/Station.Jingle.cs` · 542 lines

```text
The station's name, sung on four notes, with a band that suits the hour. Everything is made here, on this PC, from the voice the
listener chose: the voice says the name once, and that same sound is sung on our notes (a source-filter resynthesis: the colour of every
moment is kept, its pitch and its length are ours). Nothing is sampled from a radio station and nothing is downloaded.

Role: CORE (arrays in, arrays out)
Spec: docs/plans/wavee/radio-station-implementation.md §8.2
```

```csharp
internal enum JingleSkin : byte
internal readonly record struct JingleSpec(StationTune Tune, JingleSkin Skin, byte Key, bool Sung = true)
internal static class StationTunes
    public static int[] Notes(StationTune tune, byte key)
    public static byte KeyFor(byte camelot, byte own)
internal static class StationBand
    public static float Hz(double midi)
    public static Sound Piano(int midi, double seconds, float v)
    public static Sound Bass(int midi, double seconds)
    public static Sound Kick()
    public static Sound Clap()
    public static Sound Hat()
    public static Sound Crash()
    public static Sound Swell(double seconds)
    public static Sound Bell(int midi, double seconds)
    public static Sound Sleigh()
    public static Sound Pluck(int midi, double seconds)
    public static Sound Pad(ReadOnlySpan<int> notes, double seconds, double lowPass)
internal sealed class SungPhrase
    public int Vowels
    public string Marks
    public static SungPhrase? From(in Sound spoken)
    public float[] Sing(ReadOnlySpan<double> notes, double end, ReadOnlySpan<int> pitch, float size, float consonants, float vibrato, ulong seed, out double lead)
internal static class StationJingle
    public static (Sound Clip, ClipMarks Marks) Make(in JingleSpec spec, in Sound spoken)
```

#### `Stations/Station.Clips.cs` · 178 lines

```text
The finished sounds: a jingle, a host's line, a news bulletin. Each is one WAV file with its marks, made once on a pool thread and kept.
The same words in the same voice are the same clip, so a second evening costs nothing.

Role: SHELL (a cache in memory and on disk)
Spec: docs/plans/wavee/radio-station-implementation.md §8.2, §8.4

  disk   stations\clips\<key>-<length>-<hit>-<next>-<kind>.wav      the marks are in the name: no second file that can go missing
         200 MB at most, the least recently used go first. A bulletin is never on disk: it is old news in ten minutes.
```

```csharp
internal sealed record StationClip(string Key, byte[] Wav, ClipMarks Marks, float GainDb, float Peak, (int AtMs, string Text)[] Captions)
    public static StationClip Of(string key, in Sound s, ClipMarks marks, (int, string)[] captions)
internal static class StationClips
    public static string Key(params ReadOnlySpan<string> parts)
    public static Task<StationClip?> Jingle(StationDoc doc, JingleSkin skin, byte camelot, IStationVoice voice, string language, CancellationToken ct)
    public static Task<StationClip?> Line(string text, IStationVoice voice, string language, CancellationToken ct)
    public static async Task<StationClip?> Bulletin(StationDoc doc, bool top, IReadOnlyList<BulletinLine> lines, Dictionary<string, Sound> kept, byte camelot, bool christmas, IStationVoice voice, string language, CancellationToken ct)
```

#### `Stations/Station.Voices.cs` · 157 lines

```text
Who says it out loud. Three kinds, one shape: the voices Windows has, the downloaded voice (a module of its own), and ElevenLabs with the
listener's own key. All of them answer the same thing: mono sound at our rate with the silence cut off, or nothing.

Role: SHELL (workers only; never throws but for cancellation; never logs the words)
Spec: docs/plans/wavee/radio-station-implementation.md §9.4

  windows:Microsoft Frank   there at once, nothing leaves the PC, sounds like a satnav. The start for everybody.
  pc:nl/daan                a 219 MB download per language, nothing leaves the PC, sounds like a person
  elevenlabs:<voice id>     the listener's own account; the words go to ElevenLabs and cost them money
```

```csharp
internal enum VoiceState : byte
internal interface IStationVoice
internal static class StationVoices
    public static List<IStationVoice> All(string language)
    public static IStationVoice? For(string id, string language)
    internal static string Head(string language)
    internal static Sound? Trim(Sound? heard)
        public string Id
        public string Name
        public string Language
        public bool LeavesThisPc
        public VoiceState State
        public Task<Sound?> Say(string text, string spoken, CancellationToken ct)
        public string Id
        public string Name
        public string Language
        public bool LeavesThisPc
        public VoiceState State
        public async Task<Sound?> Say(string text, string spoken, CancellationToken ct)
        public string Id
        public string Name
        public string Language
        public bool LeavesThisPc
        public VoiceState State
        public async Task<Sound?> Say(string text, string spoken, CancellationToken ct)
```

#### `Stations/Station.Voices.Windows.cs` · 174 lines

```text
The voices Windows has (`Windows.Media.SpeechSynthesis`): no download, no key, nothing leaves the PC. Dutch: Frank and Bart.
The way FaceFinder talks to WinRT: hand-written vtable calls, no projection, so it is NativeAOT-safe. IIDs and slots are the
10.0.26100 SDK's (winrt\windows.media.speechsynthesis.h, asyncinfo.h, shcore.h).

Role: SHELL (Windows). Worker thread only: the synthesis is awaited by polling, within a budget. Every failure is "no speech".
Spec: docs/plans/wavee/radio-station-implementation.md §9.4
```

```csharp
internal static unsafe partial class WindowsVoice
    public static (string Name, string Language)[] Installed()
    public static byte[]? Say(string text, string voice, string language, float rate, TimeSpan budget)
```

#### `Stations/Station.Seams.cs` · 157 lines

```text
How a clip sits between two songs. A jingle or a line: ONE MixTiming for the pair, the clip a third voice on it. A bulletin, which is a row
of its own in the queue: one MixTiming in and one out. For the pump the AI DJ and Mix already use. PURE.

Role: CORE
Spec: docs/plans/wavee/radio-station-implementation.md §8.1

  song A ────────────────▁▂                      A plays to its own end; its last bit ducks (voice) or fades (jingle)
  clip          ┊──hit───────────next──────┤     HitMs falls on A's end, NextMs is where B's first frame goes
  song B                          ▂▄▆████████    B starts at full level under a sung tail, or ducked under a voice

The marks are the clip's own (written when it is made or cut), so a jingle sits right whatever songs it lands between.
```

```csharp
internal enum ClipVoice : byte
internal readonly record struct ClipMarks(int LengthMs, int HitMs, int NextMs, ClipVoice Voice)
    public ClipMarks Sound()
internal readonly record struct SongEdges(long LengthMs, long EndCueMs, long LastWordMs, long FirstWordMs, bool FadesOut)
internal static class StationSeams
    public static MixTiming Across(in SongEdges a, in ClipMarks clip, in SongEdges b, byte[] wav, float gainDb, float peak)
    public static MixTiming IntoClip(in SongEdges a, in ClipMarks clip)
    public static MixTiming OutOfClip(in ClipMarks clip, in SongEdges b)
    public static int RoomMs(in SongEdges a, in SongEdges b)
    public static bool Fades(ReadOnlySpan<float> tail, float usual)
    public static (long FirstMs, long LastMs) Words(ReadOnlySpan<byte> frames, float fps, int percent = 55, int holdMs = 260)
```

#### `Stations/Station.Clock.cs` · 201 lines

```text
What hangs in which gap: the news at the top of the hour, a jingle here, the host there. And the count-down that has to end at
midnight. PURE: it is handed the songs with the times they are expected, and answers one break per gap.

Role: CORE
Spec: docs/plans/wavee/radio-station-implementation.md §6

  A GAP is the moment between two songs. The order of say, first match wins:
    1 quiet hours, or the listener switched everything off          → nothing
    2 a news light whose time falls in this gap                      → the bulletin (weather and the rest on it only when asked for)
    3 a light the listener hung nearest to this gap                  → that jingle, or the host
    4 the listener hung nothing by hand: the amounts                 → the host when there is room to talk, else a jingle
  and never of itself: two in one gap, a jingle right after the news or on a song that fades away, the host when their own file says quiet.
```

```csharp
internal enum BreakKind : byte
internal readonly record struct StationGap( DateTime At, int RoomMs, bool SoftEnd, BreakKind? Chosen, bool NoNews = false, bool HostQuiet = false)
internal readonly record struct StationBreak(BreakKind Kind, string Clip = "", StationNewsItems News = StationNewsItems.None, string Source = "", DateTime For = default)
internal static class StationClock
    public static readonly TimeSpan Early
    public static void Plan(StationHour hour, ReadOnlySpan<StationGap> gaps, DateTime told, int sinceJingle, int sinceHost, ulong seed, Span<StationBreak> into)
    public static StationBreak Decide(StationHour hour, ReadOnlySpan<StationGap> gaps, int g, DateTime told, int sinceJingle, int sinceHost, int wait)
    public static void Count(in StationBreak b, ref DateTime told, ref int sinceJingle, ref int sinceHost)
    internal static bool Quiet(StationHour hour, DateTime at)
    public static int FitTo(long roomMs, ReadOnlySpan<int> durations, ReadOnlySpan<float> costs, int max, long closeMs, Span<int> into)
    public static DateTimeOffset CountdownStart(DateTimeOffset end, ReadOnlySpan<int> songMs, ReadOnlySpan<int> sayMs, ReadOnlySpan<int> overlapMs)
    public static (long LineMs, long OverlapMs, long SkipIntroMs) CatchUp(long lateMs, int linesLeft, int songsLeft)
```

#### `Playback/Playback.Station.Breaks.cs` · 536 lines

```text
What goes between the songs: decided for the next three joins, made ahead on a worker, laid on the join when it is ready. What is not ready in
time is left out and the songs simply follow each other: the station never waits.

Role: HOST (UI thread; making runs on workers and comes back through ToUi)
Spec: docs/plans/wavee/radio-station-implementation.md §6, §8.1, §10

  PlanStation (every drain) ─► the next songs ─► StationClock.Decide, one gap at a time
    a jingle, a host's line ─► one Break per join, keyed by the queue row of the song after it
                               Making ─► Ready ─► Mix.Follow asks Air.Timing ─► one MixTiming with the clip as a third voice ─► Heard
    the news                ─► one Bulletin per moment, NOT tied to a song: it is made four minutes ahead and goes on whichever join its time then
                               falls on. Laid 90 to 14 seconds before that join as a row of its own (QueueProvider.Narration).

Nothing being made yet = decided again at every plan, so a skipped, added or removed song moves the news and never loses it.
```

```csharp
public static partial class Playback
    internal static partial class Air
        internal enum BreakState : byte
        internal enum SkipReason : byte
        internal sealed class Break
        internal sealed class Bulletin
        internal sealed partial class Show
        internal static StationClip? ClipOf(EntityId id)
        internal static Bulletin? BulletinOf(ulong itemId)
        internal static void Choose(EntityId a, EntityId b, BreakKind? kind)
        internal static void Plan(Show show, int deck, int positionMs, int durationMs, long now)
        internal static MixTiming Timing(Show show, EntityRef cur, EntityRef next, ulong nextItem, long positionMs, MixTiming given)
        internal static long VersionOf(EntityId context)
        internal static bool TimeToLay(Show show, ulong nextItem, long leftMs, out Bulletin news)
        internal static bool TimeToUnlay(Show show, bool isNext, long leftMs, out Bulletin news)
        internal static void Laid(Show show, Bulletin n, ulong row)
        internal static void Unlaid(Show show, Bulletin n)
        internal static EntityRef StageRow(Show show, Bulletin n, StationClip clip)
```

#### `Stations/Station.Keys.cs` · 27 lines

```text
What every station shares, in the settings store. What belongs to one station is in its own file (Station.cs).

Role: VALUES
Spec: docs/plans/wavee/radio-station-implementation.md §14
```

```csharp
public static partial class Platform
    public static partial class Keys
        public static readonly SettingKey<bool> StationBreaks
        public static readonly SettingKey<string> StationWriter
        public static readonly SettingKey<string> StationChecker
        public static readonly SettingKey<bool> StationPersonal
        public static readonly SettingKey<string> StationNews
        public static readonly SettingKey<string> StationPlace
        public static readonly SettingKey<string> StationPlaceName
```

#### `Screens/Diagnostics.StationBench.cs` · 146 lines

```text
`--mix-bench --scenario station`: a station's joins proved OFFLINE, on the engine's real session and mixer without a sound card. A song, one
clip and the next song, armed as the pump arms them (MixRender.Join + Arm); each carries a click at a known place, and the click must come out
of the mixer on the frame the plan says. Writes a WAV per join so a person can listen.

  Wavee.exe --mix-bench --scenario station [--jingle jingle.wav --hit 620 --next 2719] [--line line.wav] [--wav-out <dir>]

Exit 0 ok, 1 fault (a click off its frame, a NaN, an allocation in a mixed block, the clip refused). Nothing here runs in a normal launch.
```

```csharp
public static partial class Diagnostics
    public static class StationBench
        public static int Run(string[] args)
```

### S3: the news

#### `Stations/Station.News.cs` · 356 lines

```text
The outside world: headlines (RSS or Atom), the weather (Open-Meteo) and the Dutch roads (NDW). Fetched a few minutes before a bulletin,
kept for the next one, never sent to a model. A source that fails is left out of the bulletin; when all fail there is no bulletin.

  what leaves the PC   a request for a public file, and for the weather a place rounded to about ten kilometres. No name, no id, no plays.
  what is never done   opening the articles, rewriting a headline, warning for speed checks.

Role: SHELL (HTTP through Wire.Handler; the parsing is PURE and works on the bytes)
Spec: docs/plans/wavee/radio-station-implementation.md §10
```

```csharp
internal readonly record struct NewsItem(string Title, string Link, DateTimeOffset At)
internal sealed record NewsSource(string Id, string Name, string Say, string Url, string Language, bool Own = false)
    public static readonly NewsSource[] BuiltIn
internal static class StationNews
    public static List<NewsItem> Parse(Stream feed)
    public static List<string> Choose(IReadOnlyList<NewsItem> items, int want, DateTimeOffset now, Func<string, bool> readBefore)
internal sealed record StationWeather(DateTime At, float Now, int Code, float WindKmh, float Low, float High, int EveningCode, int TomorrowCode, float TomorrowHigh)
    public static string Url(double latitude, double longitude)
    public static StationWeather? Parse(ReadOnlyMemory<byte> json)
    public IEnumerable<string> Say(string language, DateTime bulletin)
internal readonly record struct TrafficJam(string Road, string From, string To, string Near, int Metres, bool Standing)
internal sealed class StationRoads
    public static StationRoads Read(TextReader table)
    public int Between(int first, int second)
internal sealed record StationTraffic(TrafficJam[] Jams)
    public IEnumerable<string> Say(string language)
    public static StationTraffic Parse(Stream xml, DateTimeOffset now, StationRoads roads)
internal static class StationFeeds
    public static async Task<byte[]?> Get(string url, string? logPath, CancellationToken ct)
    public static Stream Open(byte[] body)
```

#### `Stations/Station.Report.cs` · 99 lines

```text
One look outside for one bulletin: the headlines, the weather where the listener lives, the queues on the road. Three requests at most, side by
side, none of them with anything about the listener but a place rounded to about ten kilometres.

Role: SHELL (worker)
Spec: docs/plans/wavee/radio-station-implementation.md §10
```

```csharp
internal sealed record StationReport(string Source, List<string> Headlines, StationWeather? Weather, StationTraffic? Traffic)
    public static async Task<StationReport> Read(string language, NewsSource? source, (double Latitude, double Longitude)? place, StationNewsItems want, DateTime at, CancellationToken ct)
internal static class StationSettings
    public static (IStationModel? Writer, IStationModel? Checker, bool Personal) Writers()
    public static NewsSource? NewsSource(string id, string language)
    public static (double Latitude, double Longitude)? Place()
```

#### `Stations/Station.Bulletin.cs` · 196 lines

```text
The news at the hour and at half past, as ONE clip: an opening, a bed, the voice, the weather and the roads flowing out of the last
headline, and an end that falls on the bed's own beat so the next song starts in time.

  0        hit        +0.9        end+0.36        end+0.36 …                    first
  ┊opening─┃bed ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩ ♩┃jingle, song
           "Zes uur. Het nieuws van de NOS." "Kop één." "Kop twee." ♪"Buiten is het drie graden." "Op de A2 …"

Role: CORE (texts and sounds in, one clip out; where the news comes from is Station.News.cs)
Spec: docs/plans/wavee/radio-station-implementation.md §8.4, §10
```

```csharp
internal enum BulletinPart : byte
internal readonly record struct BulletinLine(BulletinPart Part, string Show, string Say)
internal sealed record BulletinPlan(double Hit, double[] At, double[] Stings, double First)
internal static class StationBulletin
    public static BulletinPlan Plan(bool top, ReadOnlySpan<BulletinPart> parts, ReadOnlySpan<double> seconds)
    public static (Sound Clip, ClipMarks Marks, (int AtMs, string Text)[] Captions) Mix(bool top, StationTune tune, byte key, bool christmas, IReadOnlyList<BulletinLine> lines, IReadOnlyList<Sound> voices, in Sound closing, in ClipMarks closingMarks)
    public static List<BulletinLine> Write(string language, DateTime at, string source, IReadOnlyList<string> headlines, StationWeather? weather, StationTraffic? traffic, string nextArtist, bool late = false)
    internal static string Capital(string s)
internal static class StationNewsMusic
    public static Sound Opening(bool top, StationTune tune, byte key, bool christmas)
    public static Sound Bed(byte key, bool christmas)
    public static Sound Sting(byte key)
```

### S4: someone talks

#### `Stations/Station.Host.cs` · 218 lines

```text
A host is a text file: who they are, what they never say, when they keep quiet, what they sound like. A person can write one in
Notepad, share it, and read somebody else's before using it. The three sliders write ONE line each and never touch the rest.

Role: CORE (text in, record out; no IO)
Spec: docs/plans/wavee/radio-station-implementation.md §9.1

  name: Ria
  voice: pc:nl/daan

  # Who
  Thirty years behind the bar of the same café.
  Dry. Never sounds excited.                          ← mood slider
  Short. Seven words is a lot.                        ← talk slider
  Talks about the room, not the music.                ← facts slider

  # Never says
  smooth, vibes, banger

  # Keeps quiet
  When a song ends softly.

  # Sounds like
  That was Bill Withers. Mind the pan.
```

```csharp
internal sealed record StationHost
    public required string Id
    public string Name
    public string Voice
    public string Who
    public string[] Never
    public string[] KeepsQuiet
    public TimeOnly? QuietFrom
    public bool QuietAfterSoftEnd
    public bool IsQuiet(DateTime at, bool softEnd)
    public string[] SoundsLike
    public string Text
    public int MaxWords
    public bool Unread
internal enum HostDial : byte
internal static class StationHostFile
    public static bool IsId(string id)
    public static string IdFor(string name)
    public static StationHost Parse(string id, string text, bool unread = false)
    public static int DialOf(string text, HostDial dial)
    public static string WithDial(string text, HostDial dial, int value)
    public static string WithExample(string text, string line)
```

#### `Stations/Station.Hosts.cs` · 163 lines

```text
The hosts: four that come with Wavee and the listener's own. A host that comes with Wavee is a text like any other; changing one saves the
listener's copy under the same name, and "Back to how it came" deletes that copy.

Role: SHELL (files), UI thread
Spec: docs/plans/wavee/radio-station-implementation.md §9.1
```

```csharp
internal static class StationHosts
    public static IReadSignal<int> Changed
    public static List<StationHost> All()
    public static bool IsOwn(string id)
    public static StationHost? Of(string id)
    public static bool Save(string id, string text)
    public static bool Reset(string id)
```

#### `Stations/Station.Facts.cs` · 65 lines

```text
"Looks around": what is known about this moment, each fact with where it comes from. A host may only say what is on this list.

Role: SHELL (reads the entity tables, UI thread)
Spec: docs/plans/wavee/radio-station-implementation.md §9.2
```

```csharp
internal readonly record struct PlayedBefore(int Times, DateTimeOffset First, DateTimeOffset Last)
internal static class StationFactBook
    public static StationAsk Ask(StationDoc doc, StationHost host, string language, Track last, Track next, DateTime local, int roomMs, string[] said, StationWeather? weather, Func<ulong, PlayedBefore?> before, DateTimeOffset countedSince)
    internal static string Artist(Track t)
    internal static string Plain(string title)
```

#### `Stations/Station.Lines.cs` · 503 lines

```text
What a host says: facts go in, four lines come out, each line is checked, at most one goes on air. When none is good enough the host
says nothing, and the next song simply starts.

  LOOKS AROUND ──► WRITES FOUR ──► CHECKS EACH ─────────────────────────────► SAYS ONE
  StationFacts     IStationModel   True? Fits? Sounds like the host? New?     the best that passed, or nobody
                   or the host's   fixed rules here first (free, exact),
                   own lines       then a second model for what rules can't see

Role: CORE (text in, verdicts out; the calls themselves are in Station.Models.cs)
Spec: docs/plans/wavee/radio-station-implementation.md §9.2
```

```csharp
internal readonly record struct StationFact(string Id, string Text, string From, bool Personal = false)
internal enum StationMoment : byte
internal sealed record StationAsk
    public required StationHost Host
    public required string Station
    public required string Language
    public StationMoment Moment
    public string LastTitle
    public string LastArtist
    public string NextTitle
    public string NextArtist
    public DateTime Local
    public StationFact[] Facts
    public int RoomMs
    public string[] SaidLately
internal readonly record struct StationLineDraft(string Text, string[] Facts)
internal enum LineVerdict : byte
internal readonly record struct StationLineCheck(string Text, LineVerdict Verdict, string Why, float Score)
internal static class StationLines
    public static int SpokenMs(string line, float pace = 1f)
    public static int WordCount(string line)
    public static StationLineCheck Check(in StationLineDraft draft, StationAsk ask, int measuredMs = 0)
    public static string Clean(string raw)
    public static float Alike(string a, string b)
    public static List<StationLineDraft> FromExamples(StationAsk ask, int want = 4)
    public static string WriterSystem(StationAsk ask)
    public static string WriterInput(StationAsk ask, bool leavesThisPc, bool personalAllowed)
    public static string CheckerSystem(StationAsk ask)
    public static string CheckerInput(string line, StationAsk ask)
        public static string TooLong(int ms, int room)
        public static string TooManyWords(string host, int words)
        public static string NeverSays(string host, string word)
        public static string NotTrue(string claim)
internal static class StationWords
    public static string LanguageName(string language)
    public static string Day(DateTime t, string language)
    public static string Say(int n, string language)
    public static string Clock(DateTime t, string language)
    public static TimeOnly? After(string text)
    public static string Spoken(string text, string language)
    internal static string Big(long n, string language)
    public static string Road(string road, string language)
    public static int? Number(string token, string language)
    public static bool IsCalendar(string word, string language)
```

#### `Stations/Station.Models.cs` · 296 lines

```text
The text models a listener can put behind a host with their own key: Claude and OpenAI. One question in, one JSON object out.
No model is needed: without one the host fills in its own example lines (StationLines.FromExamples).

Role: SHELL (HTTP; every call goes through Wire.Handler, never throws but for cancellation)
Spec: docs/plans/wavee/radio-station-implementation.md §9.3

  what a model gets   the host's file, this moment's facts, the last lines. Never the library, never a tool, never a key in a log.
  what it may answer  one object of the asked shape. Anything else is thrown away and the host stays quiet or uses its own lines.
  what it costs       both answers carry their token counts; StationSpend adds them up per provider and month, on this PC.
```

```csharp
internal enum ModelOutcome : byte
internal readonly record struct ModelAsk(string System, string Input, string SchemaName, string Schema, int MaxTokens)
internal readonly record struct ModelAnswer(ModelOutcome Outcome, string Json, int TokensIn, int TokensOut, TimeSpan RetryAfter = default)
    public static ModelAnswer Of(ModelOutcome outcome)
internal interface IStationModel
internal static class StationModels
    public static IReadOnlyList<IStationModel> All(Func<string, string> key)
    public static decimal Cost(IStationModel m, int tokensIn, int tokensOut)
    internal sealed class ClaudeModel(string id, string name, string model, (decimal, decimal) price, bool fallbacks, Func<string, string> key) : IStationModel
        public string Id
        public string Name
        public bool LeavesThisPc
        public async Task<ModelAnswer> Ask(ModelAsk ask, CancellationToken ct)
    internal sealed class OpenAiModel(string id, string name, string model, (decimal, decimal) price, Func<string, string> key) : IStationModel
        public string Id
        public string Name
        public bool LeavesThisPc
        public async Task<ModelAnswer> Ask(ModelAsk ask, CancellationToken ct)
    public static List<StationLineDraft> ReadLines(string json)
    public static (bool True, bool LikeHost, string Why)? ReadCheck(string json)
internal static class StationWriter
    internal sealed record Made(string Said, StationLineCheck[] Lines, string Writer, string Checker, bool OwnHomework, ModelOutcome Outcome, int TokensIn, int TokensOut, int Ms)
    public static async Task<Made> Line(StationAsk ask, IStationModel? writer, IStationModel? checker, bool personal, CancellationToken ct)
```

### V: the free voice

#### `Platform/Modules.Speech.cs` · 50 lines

```csharp
public static partial class Modules
    public static SpeechVoice[] SpeechVoices
    public static async Task ReadSpeechVoicesAsync(CancellationToken ct)
    internal static async Task<string?> SayAsync(SpeechSayRequest request, CancellationToken ct)
```

#### `../Wavee.Sdk/Speech.cs` · 27 lines

```csharp
public static class Speech
public sealed record SpeechVoice(string Id, string Name, string Language, bool Ready, string Credit)
public sealed record SpeechVoicesResult(SpeechVoice[] Voices, string? Error)
public sealed record SpeechSayRequest(string Text, string Voice, string Language)
    public string? OperationId
public sealed record SpeechSayResult(string? File, int SampleRate, int DurationMs, string? Error)
```

## 2. Changes in existing files

### `assets/loc/en-US.json` · +54 −0

```diff
@@ -10,6 +10,60 @@
     "sidebar.sort.recents"
   ],
   "$comment": "Wavee base culture — every user-facing UI string. Other cultures override per-key and fall back here. Keys flatten to a `Wavee.Strings` class via FluentGpu.SourceGen (Strings.Detail.Play == \"detail.play\"); parameterized keys expose a typed format method. `$unusedAllow` is analyzer-only (FLLOC005 keepers).",
+  "station": {
+    "title": "Your station",
+    "onAir": "On air",
+    "onAirLine": "On air: {0}, {1}",
+    "goOnAir": "Go on air",
+    "starting": "Reading your songs…",
+    "talk": "Talk",
+    "jingles": "Jingles",
+    "off": "Off",
+    "aLittle": "A little",
+    "some": "Some",
+    "more": "More",
+    "now": "Now",
+    "voiceNote": "This voice is made by AI.",
+    "nothingFits": "No song fits this station. Switch a rule off, or give it more songs.",
+    "offline": "You’re offline. The station can start again when you’re back.",
+    "gone": "This station is not on this PC.",
+    "moreLikeThis": "More like this",
+    "notHere": "Not here",
+    "hear": "Hear an example",
+    "change": "Change",
+    "joinName": "Between {0} and {1}: {2}",
+    "planned": "Made a few minutes before it airs.",
+    "making": "Being made now.",
+    "straight": {
+      "title": "Straight on",
+      "line": "The last note of one song, the first beat of the next. Nobody says anything."
+    },
+    "jingle": {
+      "title": "Jingle",
+      "line": "The station sings its own name, in the key of the song that follows."
+    },
+    "host": {
+      "title": "{0} over the intro",
+      "line": "{0} says something short, and is done before the singing starts.",
+      "unnamed": "Your host"
+    },
+    "news": {
+      "title": "The news",
+      "line": "Headlines, weather and roads, read word for word.",
+      "from": "News: {0}. Weather data by Open-Meteo.com.",
+      "weather": "Weather",
+      "traffic": "Traffic",
+      "next": "Next"
+    },
+    "skipped": {
+      "noVoice": "Left out: no voice on this PC speaks this language.",
+      "nothingGood": "Left out: none of the lines was good enough.",
+      "noRoom": "Left out: there is no room for it between these two songs.",
+      "noNews": "Left out: there was nothing new to read.",
+      "tooLate": "Left out: it was not ready in time.",
+      "failed": "Left out: making it failed."
+    }
+  },
   "liveRadio": {
     "title": "Live Radio",
     "stations": "Stations",
```

### `Diagnostics/Capture.Redact.cs` · +2 −0

```diff
@@ -50,6 +50,8 @@ public static class Redactor
         string.Equals(headerName, "Cookie", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(headerName, "Set-Cookie", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(headerName, "client-token", StringComparison.OrdinalIgnoreCase) ||
+        string.Equals(headerName, "x-api-key", StringComparison.OrdinalIgnoreCase) ||
+        string.Equals(headerName, "xi-api-key", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(headerName, "Proxy-Authorization", StringComparison.OrdinalIgnoreCase);
 
     // ── query strings ───────────────────────────────────────────────────────────────────────────────────────────
```

### `Entities/Entities.cs` · +3 −0

```diff
@@ -121,6 +121,8 @@ public enum EntityProvider : byte
     WaveePodcast = 6,
     /// <summary><c>wavee:tts:&lt;key&gt;</c> — an AI DJ narration clip (<c>Spotify.DjTts</c>), played through <c>SourceRoute.Tts</c>.</summary>
     Tts = 7,
+    /// <summary><c>wavee:station:&lt;id&gt;</c> — a radio station of the listener's own (<c>Stations</c>): a context Wavee pages itself.</summary>
+    Station = 8,
 }
 
 /// <summary>Who wrote a column group, and therefore who may overwrite it (D16). A LOWER rung never overwrites a higher
@@ -792,6 +794,7 @@ public readonly record struct EntityUri(EntityId Id)
             if (Starts(rest, "show:")) { kind = EntityKind.Show; return EntityProvider.WaveePodcast; }
             if (Starts(rest, "episode:")) { kind = EntityKind.Episode; return EntityProvider.WaveePodcast; }
             if (Starts(rest, "tts:")) { kind = EntityKind.Track; return EntityProvider.Tts; }
+            if (Starts(rest, "station:")) { kind = EntityKind.List; return EntityProvider.Station; }
             kind = EntityKind.Unknown;
             return EntityProvider.None;   // wavee:skeleton:*, wavee:media:*, … — routed by their own owners, not here
         }
```

### `Entities/Mix.Curves.cs` · +31 −4

```diff
@@ -14,18 +14,36 @@ namespace Wavee;
 /// <summary>Where a join's timing came from. <see cref="TalkOver"/> and <see cref="Radio"/> are the AI DJ's (plan-dj §2.4, §2.5): a
 /// narration over the music, and the automix between two DJ tracks. They carry their own curves (<see cref="MixShape"/>) and no
 /// playlist-Mix surface shows them (<see cref="MixTiming.IsPlaylistMix"/>).</summary>
-public enum MixSource : byte { None, Auto, Saved, TalkOver, Radio }
+public enum MixSource : byte { None, Auto, Saved, TalkOver, Radio, Station }
 
 /// <summary>Which curves a join plays: a playlist join's styles and recipe curves (<see cref="MixTiming.Styles"/>,
 /// <see cref="MixTiming.Curves"/>), or one of the AI DJ's (<c>Playback.DjCurves</c>): the music ducked under a voice by the ml rule or
-/// the human-cue rule, the last track ducked under its outro, the radio pair.</summary>
-public enum MixShape : byte { Preset, DuckMl, DuckHuman, DuckOutro, Radio }
+/// the human-cue rule, the last track ducked under its outro, the radio pair. A station's clips (Stations/Station.Seams.cs) add three:
+/// <see cref="Fade"/> (a song gone under a jingle's first note), <see cref="Under"/> (both at full: the next song under a jingle's last
+/// note) and <see cref="Rise"/> (a song ducked from its first frame until the voice over its intro is done).</summary>
+public enum MixShape : byte { Preset, DuckMl, DuckHuman, DuckOutro, Radio, Fade, Under, Rise }
 
 /// <summary>When the incoming row becomes the current item: when A is over (playlist Mix, D14 (b); an intro or a welcome over its
 /// target, plan-dj §1.6), or as soon as B starts (a jump clip's target, an outro over the ducked tail, the radio pair), A then playing on
 /// under it to the end of its own window.</summary>
 public enum MixAnnounceAt : byte { OutEnd, InStart }
 
+/// <summary>One sound of Wavee's own over a join (a station's jingle, a host's line): a third voice whose place is counted on the join's own clock,
+/// so it is locked to both songs to the sample, and goes through the listener's equaliser, limiter and volume like a song. ONE per join: the
+/// mixer holds three voices, so a jingle and a line on one join are one clip. Immutable; made on a worker, whole in memory before it is planned.</summary>
+/// <param name="wav">A WAV of any rate (<see cref="Playback.Audio.PcmAudioDecoder"/> converts it).</param>
+/// <param name="atMs">Where it starts, from the start of A's window.</param>
+/// <param name="gainDb">-14 minus its measured LUFS; the listener's Quiet, Normal or Loud comes on top, as for a song.</param>
+/// <param name="peak">Its highest sample, linear.</param>
+public sealed class MixOverlay(byte[] wav, int lengthMs, int atMs, float gainDb, float peak)
+{
+    public byte[] Wav { get; } = wav;
+    public int LengthMs { get; } = lengthMs;
+    public int AtMs { get; } = Math.Max(0, atMs);
+    public float GainDb { get; } = gainDb;
+    public float Peak { get; } = peak;
+}
+
 /// <summary>What the planner chose beyond the recipe or the rule, for the logs and diagnostics.</summary>
 [Flags]
 public enum MixPlanNotes : byte
@@ -81,9 +99,13 @@ public readonly record struct MixTiming(
     MixCurveOverrides? Curves = null,   // the recipe's hand-drawn curves (2.6 to 2.14): each one plays in place of its style's lane
     MixShape Shape = MixShape.Preset,   // the AI DJ's curves (Playback.DjCurves) in place of the styles; Preset for a playlist join
     MixAnnounceAt AnnounceAt = MixAnnounceAt.OutEnd,
-    uint InDelayMs = 0)   // B starts this long after A's window starts (0: together)
+    uint InDelayMs = 0,   // B starts this long after A's window starts (0: together)
+    MixOverlay? Overlay = null)   // a station's jingle or host's line: Wavee's own sound over the join, a third voice
 {
     public bool Mix => Source != MixSource.None;
+    /// <summary>B starts after A is over and the overlay sounds in between (a jingle between two songs). Without its overlay such a join would be
+    /// silence, so it is refused as a whole when the overlay is.</summary>
+    public bool IsBridged => Overlay is { } o && AnnounceAt == MixAnnounceAt.InStart && InDelayMs >= OutDurationMs && o.AtMs <= OutDurationMs && o.AtMs + o.LengthMs >= InDelayMs;
     /// <summary>A playlist Mix join (Auto or a saved recipe): the joins the Mix surfaces (the rail, "Mixing into", the queue line) show.</summary>
     public bool IsPlaylistMix => Source is MixSource.Auto or MixSource.Saved;
     /// <summary>Where on A's clock B starts.</summary>
@@ -101,6 +123,11 @@ public readonly record struct MixTiming(
         => new(source, MixWhyNot.None, 0, outStartMs, outDurationMs, inStartMs, inDurationMs, default, 0, 1f, 0f, MixPlanNotes.None, null,
                shape, announceAt, inDelayMs);
 
+    /// <summary>A station's join: the songs' curves (<paramref name="shape"/>) under <paramref name="overlay"/>, B current when it starts.</summary>
+    public static MixTiming Station(uint outStartMs, uint outDurationMs, uint inDurationMs, MixShape shape, uint inDelayMs, MixOverlay overlay)
+        => new(MixSource.Station, MixWhyNot.None, 0, outStartMs, outDurationMs, 0, inDurationMs, default, 0, 1f, 0f, MixPlanNotes.None, null,
+               shape, MixAnnounceAt.InStart, inDelayMs, overlay);
+
     /// <summary>A plan for preset <paramref name="presetId"/> with <paramref name="overrides"/> resolved through the style table.</summary>
     public static MixTiming Of(MixSource source, int presetId, in MixStyleOverrides overrides, int bars, uint outStartMs, uint outDurationMs,
         uint inStartMs, uint inDurationMs, float speedB = 1f, float bpmA = 0f, MixPlanNotes notes = MixPlanNotes.None,
```

### `Platform/Platform.cs` · +29 −0

```diff
@@ -1266,6 +1266,35 @@ public static partial class Platform
 
     public static void ClearCredential(ILocalStore store) => store.Remove(CredentialKey);
 
+    // ── the keys of other services (a station's writer and voice), kept the way the login is kept ──
+
+    static readonly Dictionary<string, string> s_secrets = new(StringComparer.Ordinal);
+
+    /// <summary>"" when there is none, or when this Windows account cannot read it (the blob then stays where it is).</summary>
+    internal static string SecretOf(string name)
+    {
+        lock (s_secrets)
+        {
+            if (s_secrets.TryGetValue(name, out string? known)) return known;
+            string value = "";
+            if (s_local?.Get(name) is { Length: > 0 } raw && raw.IndexOf(':') is > 0 and var i && raw[..i] == s_protector.Scheme)
+                try { value = Encoding.UTF8.GetString(s_protector.Unprotect(Convert.FromBase64String(raw[(i + 1)..]))); }
+                catch (Exception e) { Log.Warn("platform", "a stored key could not be read (" + e.GetType().Name + ")"); }
+            return s_secrets[name] = value;
+        }
+    }
+
+    internal static void KeepSecret(string name, string value)
+    {
+        lock (s_secrets)
+        {
+            s_secrets[name] = value;
+            if (s_local is not { } store) return;
+            if (value.Length == 0) store.Remove(name);
+            else store.Set(name, s_protector.Scheme + ":" + Convert.ToBase64String(s_protector.Protect(Encoding.UTF8.GetBytes(value))));
+        }
+    }
+
     /// <summary>Redact an account identifier before it reaches a log: keep a short hint, hide the rest.</summary>
     public static string Redact(string? s)
         => string.IsNullOrEmpty(s) ? "(none)" : s.Length <= 6 ? "***" : s[..3] + "***" + s[^2..];
```

### `Playback/Playback.Audio.cs` · +12 −9

```diff
@@ -3482,6 +3482,7 @@ public static partial class Playback
                 totalFrames = s_joinTotalFrames;
                 outgoing = s_loadEpoch;
                 joined = s_joinId;
+                if (s_overlayInto.Equals(joined)) (s_overlayHeard, s_overlayInto) = (joined, default);
                 s_joinVoice = null;
                 s_crossfadeInFlight = true;
                 s_retiringBytes = s_bytes;
@@ -3500,15 +3501,11 @@ public static partial class Playback
                 // for gapless and a fade); an AI DJ join that announces when B starts, with B at its InStart (−1: not a mix).
                 long mixAtMs = AnnouncedMixLocked(sess.SampleClock);
                 joinedAtMs = Math.Max(0, mixAtMs);
-                // The playhead (raw − s_activeStartMs) starts where B already is: InStart + what B covered over A's window, plus how
-                // late this tick runs past the join frame. A gapless join keeps its start at the announce, as before. A beatmatched B
-                // (#48 E4) covers its own media at its rate plan's pace, so the lateness and B's end are taken along that plan.
+                // Until the engine follows B (below) the playhead stands where B joined. A beatmatched B (#48 E4) covers its own media at its
+                // rate plan's pace, so its end is taken along that plan.
                 int mixRate = Math.Max(1, sess.Format.SampleRate);
                 var bRate = sess.VoiceRatePlanOf(s_joinVoiceId);
-                long lateFrames = Math.Max(0, sess.SampleClock - s_joinFrame);
-                if (mixAtMs >= 0)
-                    s_activeStartMs = rawPos - joinedAtMs - (bRate is null ? lateFrames * 1000 / mixRate
-                        : (long)(bRate.SourceFramesBetween(s_joinFrame, s_joinFrame + lateFrames) * 1000 / mixRate));
+                s_activeStartMs = rawPos - joinedAtMs;
                 long leftFrames = GaplessJoinClock.MsToFrames(Math.Max(0, s_joinDurMs - joinedAtMs), mixRate);
                 s_activeJoinFrame = s_joinFrame + (bRate is null ? leftFrames : (long)Math.Round(bRate.MixerFramesFor(leftFrames, s_joinFrame)));
                 s_anchorClock = s_joinFrame;
@@ -3521,7 +3518,12 @@ public static partial class Playback
             // Post-hand-off seeks must reach B, not the retired primary — that is the whole job of this call.
             if (voice is not null)
             {
-                try { sess.SetActiveVoice(s_activePrimaryId, voice, TimeSpan.FromMilliseconds(s_activeDurMs), totalFrames); }
+                try
+                {
+                    sess.SetActiveVoice(s_activePrimaryId, voice, TimeSpan.FromMilliseconds(s_activeDurMs), totalFrames);
+                    // B's time is read from B: how late this tick runs, a jingle between the songs and a seek in A no longer matter.
+                    lock (s_gate) s_activeStartMs = (long)Math.Round(sess.ActiveOriginFrames * 1000.0 / Math.Max(1, sess.Format.SampleRate));
+                }
                 catch (Exception ex) { Log.Warn("audio", "set active voice failed", ex); }
             }
             // D6: the join names the incoming track from its first frame; a crossfade's tap carries the fade as a transition
@@ -3677,6 +3679,7 @@ public static partial class Playback
             }
 
             if (AbandonPendingJoin(sess, "seek")) lock (s_gate) s_joinLostBySeek = true;   // S-5: owed to the reducer once the seek lands
+            else lock (s_gate) FadeOverlayLocked(sess, liftIncoming: true);                // a station's host still talking over the song that is seeked
             long target = GaplessJoinClock.MsToFrames(ms, sess.Format.SampleRate);
             long achieved = -1;
             bool swapped = false;
@@ -3864,7 +3867,7 @@ public static partial class Playback
                 if (s_session is { } sess)
                 {
                     s_activeJoinFrame = GaplessJoinClock.JoinFrameFor(sess.SampleClock, s_activeDurMs, achievedMs, sess.Format.SampleRate);
-                    s_anchorClock = sess.SampleClock;
+                    s_anchorClock = sess.PositionAnchorFrame;          // where the seek became audible, not where this continuation got to run
                     s_anchorPlayheadMs = Math.Max(0, achievedMs);
                 }
                 // A seek back out of the endgame window re-arms it: the reducer prepares again when it reopens.
```

### `Playback/Playback.Audio.FakeTracks.cs` · +2 −2

```diff
@@ -28,12 +28,12 @@ public static partial class Playback
             lock (s_fakeAudibleGate) s_fakeAudible[id] = durationMs;
         }
 
-        /// <summary>Does <paramref name="id"/> load as bytes under `--fake`: a narration clip, or a DJ fixture track while a DJ session plays
+        /// <summary>Does <paramref name="id"/> load as bytes under `--fake`: a narration clip, or a DJ or station fixture track while a DJ session or a station plays
         /// (the same track played from any other list stays the silent session every other fixture plays)?</summary>
         static bool FakeHasBytes(EntityId id)
         {
             if (id.Provider == EntityProvider.Tts) return true;
-            if (Dj.Current is null) return false;
+            if (Dj.Current is null && Air.Current is null) return false;
             lock (s_fakeAudibleGate) return s_fakeAudible.ContainsKey(id);
         }
```

### `Playback/Playback.Audio.Mix.cs` · +79 −7

```diff
@@ -344,7 +344,8 @@ public static partial class Playback
                 // A at 1: its window is its media length. A still gliding: the mixer frames its plan takes to cover it.
                 outFrames = aRated ? (int)(ActiveFrameAtMsLocked(sess, plan.AudibleEndMs, rate) - startFrame) : (int)outSource;
             }
-            if (outFrames <= 0 || plan.InDurationMs == 0 || inDelayFrames >= outFrames) return false;
+            bool bridged = plan.IsBridged;                             // a station's jingle fills the time between A's end and B's start
+            if (outFrames <= 0 || plan.InDurationMs == 0 || (!bridged && inDelayFrames >= outFrames)) return false;
             // Where the mix meets the crossfade fix (GaplessJoinClock.ScheduleFade): when A's length is decoded truth, the
             // mix-out never runs past A's last sample. A plan whose out-end lies beyond it (a catalogue length longer than
             // the file) is shortened to end on that frame, as a late fade is; a start at or past it is too late.
@@ -354,7 +355,7 @@ public static partial class Playback
             {
                 long activeEnd;
                 lock (s_gate) activeEnd = ActiveEndFrameLocked(sess, exactFrames, rate);
-                if (startFrame + inDelayFrames >= activeEnd) return false;
+                if (startFrame + (bridged ? 0 : inDelayFrames) >= activeEnd) return false;
                 if (startFrame + outFrames > activeEnd)
                 {
                     Log.Info("audio", $"[mix] out shortened to A's exact end: {outFrames} -> {activeEnd - startFrame} frames");
@@ -378,6 +379,9 @@ public static partial class Playback
             {
                 // The loop is armed with the rest, at least MixMinLeadMs before the window (its first block starts at or after it).
                 if (!MixRender.Arm(sess, join, item.AudioVoice!, id, s_activePrimaryId, startFrame, outFrames, rg, out armed)) return false;
+                s_overlayEndFrame = armed.OverlayEndFrame;
+                s_overlayInEnv = armed.OverlayEndFrame > 0 ? armed.InEnv : null;
+                s_overlayInto = armed.OverlayEndFrame > 0 ? s_prepId : default;
                 s_mixLoopVoice = armed.LoopArmed ? s_activePrimaryId : 0;
                 NoteBakedFactor(id, s_prepDecoder, in s_prepOpened);
                 s_joinExact = true;
@@ -408,7 +412,7 @@ public static partial class Playback
                 s_mixInEnv = armed.InEnv;
                 s_mixOutVoice = s_activePrimaryId;
                 s_mixStartFrameValue = inFrame;
-                if (!plan.IsPlaylistMix)
+                if (plan.Source is MixSource.TalkOver or MixSource.Radio)   // the AI DJ's joins only: this record is what its telemetry reads
                 {
                     long anchorPlayhead = s_anchorPlayheadMs, anchorClock = s_anchorClock;
                     long PosAt(long frame) => anchorPlayhead + (frame - anchorClock) * 1000 / Math.Max(1, rate);
@@ -431,7 +435,7 @@ public static partial class Playback
             }
             if (plan.Source == MixSource.Saved) Interlocked.Increment(ref s_mMixSaved);
             else if (plan.IsPlaylistMix) Interlocked.Increment(ref s_mMixAuto);
-            else Interlocked.Increment(ref s_mMixDj);
+            else if (plan.Source != MixSource.Station) Interlocked.Increment(ref s_mMixDj);
             // #154's timeline tap (plan §3.9, decision D14 (b)): the overlap is audible between these two mixer frames and the timecode keeps
             // naming the OUTGOING track until it is over; the announce publishes the incoming identity, which drops the transition.
             EntityId incoming;
@@ -500,6 +504,7 @@ public static partial class Playback
                 sess?.SetVoiceEnvelope(s_mixOutVoice, outgoing);
                 sess?.SetVoiceAutomation(s_mixOutVoice, null);   // A's lanes ramp back to neutral (the stage's declick); effects ring out
                 if (s_mixLoopVoice != 0) sess?.SetVoiceLoop(s_mixLoopVoice, null);   // A's loop ends, a seam back to the original
+                if (sess is not null && !beforeStart) FadeOverlayLocked(sess, liftIncoming: false);   // before it the gate retires the overlay unheard
             }
             catch { }
             if (s_djJoin is { } join) { join.Cancelled = true; join.EndClock = sess?.SampleClock ?? join.InFrame; s_djJoin = null; }
@@ -526,6 +531,33 @@ public static partial class Playback
             Log.Info("audio", "[mix] join dropped with its session");
         }
 
+        // A station's overlay on the last armed join: where it ends on the mixer's clock (0: none), and B's envelope under it. They outlive the
+        // announce: B is the deck's row while the host is still talking.
+        static long s_overlayEndFrame;
+        static GainEnvelope? s_overlayInEnv;
+        // The song the armed clip leads into, and, once its join was announced, the one it led into. A refused or skipped join leaves the second as it was.
+        static EntityId s_overlayInto, s_overlayHeard;
+
+        /// <summary>Was a clip heard on the last join into <paramref name="b"/>? UI thread; set before the join reaches the reducer.</summary>
+        internal static bool HeardInto(EntityId b) { lock (s_gate) return !b.IsEmpty && s_overlayHeard.Equals(b); }
+
+        /// <summary>Under s_gate: the overlay goes silent over 30 ms (a seek: what it announced is no longer there). <paramref name="liftIncoming"/>:
+        /// B is the live voice and comes back to full from where the duck has it. Nothing when no overlay sounds.</summary>
+        static void FadeOverlayLocked(PcmAudioSession sess, bool liftIncoming)
+        {
+            long clock = sess.SampleClock, end = s_overlayEndFrame;
+            GainEnvelope? under = s_overlayInEnv;
+            s_overlayEndFrame = 0;
+            s_overlayInEnv = null;
+            if (end <= clock) return;
+            long at = clock + sess.MixerRef.MaxBlock;
+            int frames = (int)GaplessJoinClock.MsToFrames(MixRender.CancelRampMs, sess.Format.SampleRate);
+            sess.SetVoiceEnvelope(MixRender.OverlayVoiceId, GainEnvelope.FromCurve(FadeKind.Out, at, frames, [1f, 0f]));
+            if (liftIncoming && under is not null && s_activePrimaryId != 0)
+                sess.SetVoiceEnvelope(s_activePrimaryId, GainEnvelope.FromCurve(FadeKind.In, at, frames, [under.GainAt(at), 1f]));
+            Log.Info("audio", "[mix] overlay faded, " + (end - clock) * 1000 / Math.Max(1, sess.Format.SampleRate) + " ms before its end");
+        }
+
         static void ForgetMixJoinLocked()
         {
             s_joinMix = false;
@@ -603,11 +635,14 @@ public static partial class Playback
         public BeatLoopSchedule? OutLoop;
         /// <summary>The lanes armed, as <see cref="MixRender.Lanes"/> spells them (the scheduled line).</summary>
         public string Lanes = "";
+        /// <summary>A station's sound over the join, opened and ready (null: none), and its first mixer frame and length.</summary>
+        public MixOverlay? Overlay;
+        public long OverlayStartFrame;
     }
 
     /// <summary>What <see cref="MixRender.Arm"/> installed: the join's gate and the two envelopes (a cancel ramps from them), and
     /// whether A's loop was admitted.</summary>
-    public readonly record struct MixArm(AudioTransitionGate Gate, GainEnvelope OutEnv, GainEnvelope InEnv, bool LoopArmed);
+    public readonly record struct MixArm(AudioTransitionGate Gate, GainEnvelope OutEnv, GainEnvelope InEnv, bool LoopArmed, long OverlayEndFrame = 0);
 
     /// <summary>MixTiming → the engine's inputs: two gain tables and two automations, sampled from the plan's styles (the style
     /// table, <see cref="MixStyles"/>, at the plan's bars) and mapped to dB, Hz, Q and wet by the official client's value map
@@ -627,6 +662,9 @@ public static partial class Playback
         /// <summary>The reverb's decay (RT60, s). The client's tables give the dry/wet only; the room is Wavee's: 2 s with the engine's
         /// default damping (6 kHz) and low cut (80 Hz), long enough for an "out" to bloom, short enough not to wash over B.</summary>
         public const float ReverbDecaySeconds = 2f;
+        /// <summary>The overlay's voice id, always the same one: the engine keeps a voice's source until its id is used again, so a new id per
+        /// jingle would keep every jingle of the evening in memory. 2 to 100 is free (the first voice is 1, the pump counts from 101).</summary>
+        public const long OverlayVoiceId = 50;
 
         /// <summary>The join for <paramref name="t"/> starting at mixer frame <paramref name="startFrame"/>: A's window is
         /// <paramref name="outFrames"/> mixer frames (and <paramref name="outSourceFrames"/> of its own media from source frame
@@ -642,6 +680,7 @@ public static partial class Playback
             {
                 OutTable = outTable, InTable = inTable, OutAuto = outAuto, InAuto = inAuto, InStartFrame = inStart, InFrames = inFrames, InRate = rate,
                 OutLoop = Loop(in t, sampleRate, outStartSource, outSourceFrames), Lanes = Lanes(in t, rendered: true),
+                Overlay = t.Overlay, OverlayStartFrame = startFrame + GaplessJoinClock.MsToFrames(t.Overlay?.AtMs ?? 0, sampleRate),
             };
         }
 
@@ -658,17 +697,50 @@ public static partial class Playback
             var inEnv = GainEnvelope.FromCurve(FadeKind.In, inStart, join.InFrames, join.InTable).WithTransition(gate);
             var outEnv = GainEnvelope.FromCurve(FadeKind.Out, startFrame, outFrames, join.OutTable).WithTransition(gate);
             armed = new MixArm(gate, outEnv, inEnv, false);
-            if (!sess.TryAddCrossfadeVoice(incoming, inEnv, inStart, replayGain, sess.BuildVoiceChain(), inId, join.InRate)) return false;
+            // The overlay first: a bridged join (a jingle between two songs) without it would be silence, and the base hand-off is better then.
+            long overlayEnd = 0;
+            if (join.Overlay is { } overlay)
+            {
+                if (OverlaySource(overlay, sess.Format, out long length) is { } sound
+                    && sess.TryAddCrossfadeVoice(sound, GainEnvelope.Constant.WithTransition(gate), join.OverlayStartFrame, 1f, sess.BuildVoiceChain(), OverlayVoiceId))
+                    overlayEnd = join.OverlayStartFrame + length;
+                else
+                {
+                    Log.Warn("audio", "[mix] overlay not admitted");
+                    if (inStart >= startFrame + outFrames) return false;
+                }
+            }
+            if (!sess.TryAddCrossfadeVoice(incoming, inEnv, inStart, replayGain, sess.BuildVoiceChain(), inId, join.InRate))
+            {
+                gate.TryCancel();                                  // the overlay retires unheard
+                return false;
+            }
             bool inArmed = join.InAuto is null || sess.SetVoiceAutomation(inId, join.InAuto);
             sess.SetVoiceEnvelope(outId, outEnv);
             bool outArmed = join.OutAuto is null || sess.SetVoiceAutomation(outId, join.OutAuto);
             if (!inArmed || !outArmed) Log.Warn("audio", $"[mix] automation not admitted in={inArmed} out={outArmed}");
             bool loop = join.OutLoop is not null && sess.SetVoiceLoop(outId, join.OutLoop);
             if (join.OutLoop is not null && !loop) Log.Warn("audio", "[mix] loop not admitted");
-            armed = armed with { LoopArmed = loop };
+            armed = armed with { LoopArmed = loop, OverlayEndFrame = overlayEnd };
             return true;
         }
 
+        /// <summary>The overlay as a voice's source: its WAV through the app's own PCM decoder, which folds in the listener's loudness setting and
+        /// converts to the device's rate. Null when it cannot be read.</summary>
+        static IAudioSource? OverlaySource(MixOverlay overlay, MixFormat format, out long frames)
+        {
+            frames = 0;
+            try
+            {
+                var bytes = new BytesByteSource(overlay.Wav);
+                var decoder = new Audio.PcmAudioDecoder(overlay.GainDb, overlay.Peak);
+                if (!decoder.TryOpen(bytes, format, out _)) return null;
+                frames = GaplessJoinClock.MsToFrames(overlay.LengthMs, format.SampleRate);
+                return new DecoderAudioSource(decoder, default, bytes);
+            }
+            catch (Exception ex) { Log.Warn("audio", "[mix] overlay unreadable", ex); return null; }
+        }
+
         /// <summary>B's rate plan for a beatmatched plan (<see cref="MixTiming.SpeedB"/> ≠ 1): <c>speedB</c> over B's window, then
         /// back to 1 in <see cref="GlideStep"/> steps one second apart, the first <see cref="GlideDelayMs"/> after the window ends
         /// (the official player: 0.901696 → 0.906696 → … → 1, each step published; a difference under a step goes in one, 1.00008 →
```

### `Playback/Playback.Audio.Tts.cs` · +6 −0

```diff
@@ -34,6 +34,12 @@ public static partial class Playback
         static IMediaByteSource? TtsSource(EntityId id, out Opened opened, out Fault fault)
         {
             opened = default;
+            if (Air.ClipOf(id) is { } own)                  // a station's news: a finished WAV of ours, whole in memory, its length exact
+            {
+                fault = Fault.None;
+                opened = new Opened(Spotify.Audio.Format.Pcm, own.Marks.LengthMs, own.GainDb, LabelFor(Spotify.Audio.Format.Pcm, 0, 0), 1_411, IsLive: false, Peak: own.Peak);
+                return new BytesByteSource(own.Wav);
+            }
             if (Spotify.DjTts.ClipOf(id) is not { } clip || !clip.AddReader(out bool complete, out byte[] whole, out int length))
             {
                 fault = Fault.Unavailable;              // never ensured, dropped (its fulfil failed twice), or its spill was lost
```

### `Playback/Playback.Dj.TalkOver.cs` · +22 −0

```diff
@@ -70,6 +70,28 @@ public static partial class Playback
                     into[1] = CurveSegment.Flat(knee, 1, Duck);
                     return 2;
                 }
+                case MixShape.Fade when !incoming:       // the song under a jingle: full until the jingle starts, gone by the window's end
+                {
+                    float knee = t.OutDurationMs == 0 ? 0f : Math.Clamp((t.Overlay?.AtMs ?? (int)t.InDelayMs) / (float)t.OutDurationMs, 0f, .95f);
+                    into[0] = CurveSegment.Flat(0, knee, 1);
+                    into[1] = CurveSegment.S(knee, 1, 1, 0);
+                    return 2;
+                }
+                case MixShape.Rise when !incoming:       // the song a host starts to talk over: down before the first word, gone just after the next starts
+                {
+                    float w = Math.Max(1, t.OutDurationMs), down = Math.Clamp((t.Overlay?.AtMs ?? 0) / w, 0f, .9f), off = Math.Clamp((t.InDelayMs) / w, down, .98f);
+                    into[0] = CurveSegment.S(0, down, 1, Duck);
+                    into[1] = CurveSegment.Flat(down, off, Duck);
+                    into[2] = CurveSegment.S(off, 1, Duck, 0);
+                    return 3;
+                }
+                case MixShape.Rise when incoming:        // the song under a voice: 0.25 from its first frame, up over the window's last 1.3 s
+                {
+                    float w = Math.Max(1, t.InDurationMs), up = Math.Clamp((w - 1300f) / w, 0f, .95f);
+                    into[0] = CurveSegment.Flat(0, up, Duck);
+                    into[1] = CurveSegment.S(up, 1, Duck, 1);
+                    return 2;
+                }
                 case MixShape.Radio when !incoming:      // (0,1)(.2,1)(1,0) quadratic = the cubic (0,1)(2/15,1)(7/15,2/3)(1,0)
                     into[0] = new CurveSegment(0, 1, true, 0, 1, 2f / 15, 1, 7f / 15, 2f / 3, 1, 0);
                     return 1;
```

### `Playback/Playback.Host.Context.cs` · +8 −2

```diff
@@ -101,6 +101,7 @@ public static partial class Playback
             PlayLocalList(context, startAt, fromMs);
             return;
         }
+        if (Air.Is(context)) { PlayStation(context); return; }          // a station of the listener's own: Wavee picks its songs (Playback.Station.cs)
         if (context.IsPlayable)
         {
             EntityRef row = Entities.Ref(context);
@@ -164,7 +165,7 @@ public static partial class Playback
     /// <summary>Does this play name a file on this PC (the row, or a list of them when no row is named)? Such a play is never handed to
     /// another device: none can open the file (#240). PURE.</summary>
     static bool PlaysOnlyHere(EntityId context, EntityId startAt)
-        => startAt.Provider == EntityProvider.Local || (startAt.IsEmpty && context.Provider == EntityProvider.Local);
+        => startAt.Provider == EntityProvider.Local || (startAt.IsEmpty && context.Provider is EntityProvider.Local or EntityProvider.Station);
 
     /// <summary>A local list (Local Files) played from its own rows, from <paramref name="startAt"/> when it holds it; a shuffled play with
     /// no row named starts on a random row, as a shuffled context resolve does. UI thread.</summary>
@@ -1467,6 +1468,7 @@ public static partial class Playback
     static void RequestPage(EntityId context)
     {
         long now = FrameNowMs();
+        if (Air.Of(context) is { } show) { PageStation(show, now); return; }
         if (PageHeldRows(context, now)) return;
         string path = context.Equals(s_pageContext) ? RemotePlan.PageRoute(s_pageUrl) : "";
         if (path.Length == 0 || Entities.Current is null) { Post(Input.Paged(context, 0, morePages: false, now)); return; }
@@ -1845,7 +1847,7 @@ public static partial class Playback
         s_pageContext = point.Context;
         s_pageUrl = "";
         ForgetAutoplayPage();
-        Post(Input.ContextPages(point.Context, morePages: false, now));
+        Post(Input.ContextPages(point.Context, morePages: Air.Is(point.Context) && ResumeStation(point.Context, now), now));
     }
 
     /// <summary>How many rows around the deck the restore asks the catalog for at playback priority; the rest of the
@@ -1944,6 +1946,8 @@ public static partial class Playback
     /// <summary>The play registration the host holds for the playing row (the inspector's <c>transport do=telemetry</c>). UI thread.</summary>
     internal static Spotify.Telemetry.Registration RegistrationForInspect => s_registration;
     static EntityId s_registeredId;
+    /// <summary>What the playing row was started from: the listening log tells a station's own choice from the listener's.</summary>
+    static EntityId s_playedFrom;
 
     /// <summary>Run one Step's report, in order: a seek, a pause and a resume belong to the registration that is open;
     /// an end closes it; a start opens the next. Only Spotify rows are registered; every row reaches the play log.
@@ -1988,12 +1992,14 @@ public static partial class Playback
                 Spotify.Telemetry.Ended(ref s_registration, r.EndPosMs, ReasonText(r.EndReason));
             }
             if (IsSpotifyEpisode(r.EndedId)) LeaveEpisode(r.EndedId, r.EndPosMs, unix, "end", r.EndReason);
+            if (!Platform.Settings.Get(Platform.Keys.PrivateSession)) Air.NotePlay(r.EndedId, open ? s_registration.MsPlayed : r.EndPosMs, Air.Is(s_playedFrom));
             s_registration = default;
             s_registeredId = default;
         }
         if ((r.Events & PlayEvents.Started) == 0) return;
 
         EntityId id = r.StartedId;
+        s_playedFrom = r.Context;
         // #48 M5: a Mix preview is a listen in an editor, not a play: no play log, no registration (Playback.MixPreview.cs).
         if (MixPreview.IsPreviewContext(r.Context)) return;
         // An AI DJ narration: registered under its spotify:media: name (plan-dj §2.9, Playback.Dj.Telemetry.cs), never in the play log or the
```

### `Playback/Playback.Host.cs` · +1 −0

```diff
@@ -635,6 +635,7 @@ public static partial class Playback
                     if (FollowsQueue(in s_state, Queue.RefAt(s_state.Cursor.Index)) && Queue.Lap(in s_state.Cursor)) WatchQueue(now);
                 }
                 PlanNarration(now);                        // AI DJ: the narration rows around the deck (Playback.Dj.Narration.cs)
+                PlanStation(now);                          // a station: what goes between the next songs (Playback.Station.Breaks.cs)
                 FollowQueue(now);
                 ObserveVideoFacts(now);                    // the deck row's video facts, before the PUT this drain sends
                 Execute();
```

### `Playback/Playback.Mix.cs` · +3 −1

```diff
@@ -111,7 +111,7 @@ public static partial class Playback
                 next.Kind == EntityKind.Track ? BeatmatchFacts.Version(next.Slot, edges) : 0,
                 pl > 0 ? edges.PlaylistTracks.Version(pl) : 0,
                 pl > 0 && MixOptOut.Is(new global::Wavee.Playlist(pl)),
-                s.Cursor.IsNone ? 0 : Dj.SeamVersion(s.Context, Queue.Rows, s.Cursor.Index));
+                s.Cursor.IsNone ? 0 : Air.Of(s.Context) is not null ? Air.VersionOf(s.Context) : Dj.SeamVersion(s.Context, Queue.Rows, s.Cursor.Index));
             if (key == s_key) return;
             s_key = key;
 
@@ -122,6 +122,8 @@ public static partial class Playback
             var timing = s_bench is { } bench && !next.IsNone ? bench
                 : s_forced is { } forced && forced.A == key.Cur && forced.B == key.Next ? forced.Timing
                 : dj ? (s_djSeam.Timing.Mix || s_djSeam.Timing.WhyNot != MixWhyNot.None ? s_djSeam.Timing : MixTiming.Refused(MixWhyNot.NotMixed))
+                : Air.Of(s.Context) is { } show && !s.Cursor.IsNone && Queue.NextIndex(Queue.Rows, s.Cursor.Index) is var at and >= 0
+                    ? Air.Timing(show, cur, next, Queue.Rows[at].ItemId, s.Position(FrameNowMs()), key.Next == CurrentNext ? Current : default)
                 : PlanPair(in s, cur, next, provider, pl);
             if (timing.IsPlaylistMix && s_ensured != (key.Cur, key.Next))
             {
```

### `Playback/Playback.Refill.cs` · +1 −1

```diff
@@ -94,7 +94,7 @@ public static partial class Playback
     {
         if (!Queue.LocalQueueWritable(s.Own.Kind) || !s.HasCurrent || s.Context.IsEmpty || s.Cursor.IsNone || Entities.Current is null) return;
         switch (Refill.Decide(Queue.Rows, s.Cursor.Index, s.Autoplay, s.PagesKnown, s.MorePages, s.AutoplayPages, s.Repeat,
-                Platform.Settings.Get(Platform.Keys.AutoplayEnabled), Dj.PagesAhead(s.Context, Queue.Rows, s.Cursor.Index)))
+                Platform.Settings.Get(Platform.Keys.AutoplayEnabled), Math.Max(Dj.PagesAhead(s.Context, Queue.Rows, s.Cursor.Index), Air.PagesAhead(s.Context, Queue.Rows, s.Cursor.Index))))
         {
             case RefillKind.PageContext:
                 s.Autoplay = AutoplayPhase.Requested;
```

### `Screens/Diagnostics.Inspect.cs` · +2 −0

```diff
@@ -461,6 +461,8 @@ public static partial class Diagnostics
                     return MixStylesVerb(id, name, a);   // the style table and the reference check: no mount
                 case Inspect.Verb.Lesson:
                     return LessonVerb(id, name, a);   // the lesson's statics and its takes: no mount
+                case Inspect.Verb.Station:
+                    return StationVerb(id, name, a);  // the shelf and the station on air need no mount; play and run do
                 case Inspect.Verb.Usage:
                     return UsageVerb(id, name, a);    // the usage count's statics and settings: no mount, no network
                 case Inspect.Verb.DjTts:
```

### `Screens/Diagnostics.Inspect.Protocol.cs` · +16 −2

```diff
@@ -101,7 +101,7 @@ public static partial class Diagnostics
             None, Help, Status, Mount, Unmount, GoTo, Resize, Frames, Settle, Reset,
             Click, Hover, Key, Type, Scroll, Play, Option, Theme, Find, Dump, Render, Tiers, Lint, Crossing, Trace, State, Dialog,
             Views, Crossings, Setting, Settings, Hint, Recent, Drag, Skeleton, Window, Transport, Home, Hold, Focus, Said, Perf, Film, Pointer, PodcastPages, Nudge, Mix, Dj, Timecode, Drop, LocalScan, LocalIndex, Decode, Friends,
-            MixStyles, DjTts, Lesson, Usage, Quit,   // Quit stays last: the spec table is sized by it
+            MixStyles, DjTts, Lesson, Usage, Station, Quit,   // Quit stays last: the spec table is sized by it
         }
 
         // ── the verb table ──────────────────────────────────────────────────────────────────────────────────────────
@@ -731,6 +731,20 @@ public static partial class Diagnostics
                         Arg("accept", ArgType.Bool, "stamp the policy's acceptance (today) in the in-memory store, as the wizard's Accept does", "false"),
                         Arg("record", ArgType.Bool, "store today's count as the service's 204 would (no network), so Settings shows a last-sent body", "false")],
             },
+            new(Verb.Station, "station", "A station of the listener's own (Stations/, Playback.Station.cs), offline: the shelf, the one on air (its pool, its queue, what it put between the songs and why); seed gives the demo songs cues and singing and the demo station its amounts; play goes on air; run plays it in real time and tells what happened when, and how the shown position kept up with the clock", "station do=run ms=30000 until=change")
+            {
+                Positional = ["do"],
+                Args = Join([Arg("do", ArgType.Enum, "what to do", "status", "status|seed|play|run|choose"),
+                        Arg("id", ArgType.String, "the station's id", StationFixture.Kitchen),
+                        Arg("cues", ArgType.Bool, "with do=seed: where they sing and where they end, for every demo song", "true"),
+                        IntArg("jingles", "with do=seed: 0 off, 1 some, 2 more", null, 0, 2),
+                        IntArg("talk", "with do=seed: 0 off, 1 a little, 2 more", null, 0, 2),
+                        IntArg("news", "with do=seed: a news light this many minutes from now, in place of the station's own", null, 0, 59),
+                        IntArg("ms", "with do=run: how long (wall time)", "30000", 16, 600_000),
+                        Arg("until", ArgType.Enum, "with do=run: stop earlier", "ms", "ms|change|news"),
+                        IntArg("near", "with do=run: first jump to this many ms before the end of the playing song (0: do not)", "0", 0, 600_000),
+                        Arg("kind", ArgType.Enum, "with do=choose: what goes before the next song", "none", "none|jingle|host")], s_settleArgs),
+            },
             new(Verb.Lesson, "lesson", "#48 Learn Mix (the dialog): its state (the chapter, the take-apart's beat, the values and targets, the overlap, the preset, Sunrise's key and tempo, what plays, the playhead) and its takes; do= acts (open, close, go stage= step=, next, set layer= v=, compare before=, play, stop, bars dir=, preset id=, key camelot=, bpm dir=, sheet tab=, closesheet; they need a mount and settle) or exports the chapter's pair as WAV (wav out=); wait= first blocks until the takes in flight are rendered (wall ms)", "lesson do=go stage=build step=2")
             {
                 Positional = ["do"],
@@ -971,7 +985,7 @@ public static partial class Diagnostics
             "perf" => Verb.Perf, "film" => Verb.Film, "pointer" => Verb.Pointer, "podcastpages" => Verb.PodcastPages, "nudge" => Verb.Nudge, "timecode" => Verb.Timecode, "drop" => Verb.Drop, "localscan" => Verb.LocalScan, "localindex" => Verb.LocalIndex, "decode" => Verb.Decode,
             "djtts" => Verb.DjTts,
             "quit" or "exit" => Verb.Quit,
-            "mixstyles" => Verb.MixStyles, "lesson" => Verb.Lesson, "usage" => Verb.Usage,
+            "mixstyles" => Verb.MixStyles, "lesson" => Verb.Lesson, "usage" => Verb.Usage, "station" => Verb.Station,
             "friends" => Verb.Friends,
             _ => Verb.None,
         };
```

### `Screens/Diagnostics.MixBench.cs` · +1 −0

```diff
@@ -46,6 +46,7 @@ public static partial class Diagnostics
             // #48 M4: every preset, ingredient and beatmatched speed armed as the pump arms it, offline (Diagnostics.MixBench.Render.cs).
             int scenario = Array.IndexOf(args, "--scenario");
             if (scenario >= 0 && scenario + 1 < args.Length && args[scenario + 1] == "render") { code = MixRenderBench.Run(args); return true; }
+            if (scenario >= 0 && scenario + 1 < args.Length && args[scenario + 1] == "station") { code = StationBench.Run(args); return true; }
             if (!TryParse(args, out s_o, out string why)) { Console.Error.WriteLine("mix-bench: " + why); code = 64; return true; }
             code = Run();
             return true;
```

### `Shell/Shell.cs` · +8 −1

```diff
@@ -89,6 +89,8 @@ public static partial class Shell
         // the fall-through `PageFor` paints when nothing above claims the key
         NotFound,
         LiveRadio, LibraryStations, RadioStation,
+        // the listener's own station (`station:<id>`); the Arg names the editor's step
+        Station,
     }
 
     /// <summary>The route's identity. <paramref name="Subject"/> is the entity a prefix family addresses (default for
@@ -221,6 +223,7 @@ public static partial class Shell
         new(RouteKind.LiveRadio,          "radio",                false, Strings.LiveRadio.Title,     Icons.RadioTower,  false, false, false),
         new(RouteKind.LibraryStations,    "radio-stations",       false, Strings.LiveRadio.Stations,  Icons.RadioTower,  false, false, false),
         new(RouteKind.RadioStation,       "radio-station",        false, Strings.LiveRadio.Station,   Icons.RadioTower,  false, false, true, PlaceByArg: true),
+        new(RouteKind.Station,            "station:",             true,  Strings.Station.Title,       Icons.RadioTower,  false, false, true, PlaceByArg: true),
     ];
 
     /// <summary>The page factories, parallel to <see cref="s_routes"/> and indexed by the SAME kind — the third read
@@ -295,6 +298,9 @@ public static partial class Shell
             case RouteKind.LiveRadio or RouteKind.LibraryStations or RouteKind.RadioStation:
                 RadioUi.Install();
                 break;
+            case RouteKind.Station:
+                StationScreen.Install();
+                break;
             // RouteKind.Episode joined this group in the podcast rework's wave P2 (plan §5.11): Album.InstallPages()
             // registers its placeholder page the same way it registers Show's real one, so a miss on EITHER must
             // install the SAME group or the episode route's page factory would never resolve.
@@ -378,6 +384,7 @@ public static partial class Shell
         if (!liveTitle.IsWhiteSpace()) return (liveTitle.Trim().ToString(), row.Glyph);
         if (route.Kind == RouteKind.RadioStation && RadioLibrary.Find(Entities.Strings.Resolve(route.Arg)) is { } station)
             return (station.Name, row.Glyph);
+        if (route.Kind == RouteKind.Station && Stations.Of(route.Subject.Text) is { } own) return (own.Name, row.Glyph);
         if (CarriesDisplayName(route.Kind) && !route.Arg.IsEmpty)
         {
             string arg = Entities.Strings.Resolve(route.Arg);
@@ -395,7 +402,7 @@ public static partial class Shell
     static bool CarriesDisplayName(RouteKind k) => k is not (RouteKind.Discography or RouteKind.ProfileList or RouteKind.WhatsNew
         or RouteKind.Home   // Home's arg is a facet id
         or RouteKind.Browse   // Browse's arg is a band id (BrowseBands), never a title
-        or RouteKind.RadioStation
+        or RouteKind.RadioStation or RouteKind.Station
         or RouteKind.Settings);   // Settings' arg, when present, is a tab slug (`route=settings&arg=privacy`), never a display name; it is also the Compact section page (PlaceByArg)
 
     // ── 1.2 the key codec: (name, arg) ⇄ Route ──────────────────────────────────────────────────────────────────────
```

### `Shell/Shell.PageChrome.cs` · +1 −1

```diff
@@ -44,7 +44,7 @@ public static partial class Shell
             RouteKind.Browse or RouteKind.BrowseCategory or RouteKind.BrowseSection
                 or RouteKind.Concerts or RouteKind.ArtistConcerts or RouteKind.Concert or RouteKind.LiveRadio or RouteKind.RadioStation => Browse,
             RouteKind.Liked or RouteKind.LibraryAlbums or RouteKind.LibraryArtists or RouteKind.LibraryPodcasts
-                or RouteKind.LibraryAudiobooks or RouteKind.LibraryPlaylists or RouteKind.Local or RouteKind.LibraryStations => Library,
+                or RouteKind.LibraryAudiobooks or RouteKind.LibraryPlaylists or RouteKind.Local or RouteKind.LibraryStations or RouteKind.Station => Library,
             RouteKind.Recents => Recents,
             _ => -1,
         };
```

### `Shell/Shell.PlayerBar.Host.cs` · +1 −1

```diff
@@ -100,7 +100,7 @@ public static partial class Shell
             {
                 // Read first, every time: the badge changes with every open, so this keeps the bind subscribed to the opened format too.
                 var fmt = Playback.StreamFormat.Value;
-                if (!Prefs.PlayerBar.ShowLosslessBadge()) return null;
+                if (!Prefs.PlayerBar.ShowLosslessBadge() || Playback.ClipCurrent.Value) return null;   // a spoken clip has no quality to show off
                 if (Theming.InspectSwitches.RemoteDevice is not null) return null;
                 _ = Playback.Devices.Changed.Value;
                 var rows = Playback.Devices.Rows;
```

### `Shell/Sidebar.Accounts.cs` · +3 −0

```diff
@@ -35,6 +35,9 @@ public static partial class Sidebar
         if (s_accountLoaded && string.Equals(key, s_account.Key, StringComparison.Ordinal)) return false;
         SwapAccount(key);
         if (HomeBoardStore.Booted) HomeBoardStore.Instance.EnsureAccount(scope);   // Home's document follows the same account edge (design 1.2.2)
+        Stations.EnsureAccount(key);                                               // and so do the listener's stations and their listening log
+        ListeningLog.Open(key);
+        Playback.Air.ReadLog();
         return true;
     }
```

### `Themes/Classic/Structure/ClassicStructure.cs` · +2 −0

```diff
@@ -292,6 +292,8 @@ public sealed class ClassicStructure : IStructureLayer
         views.Add(ViewKeys.MixEditor, ClassicMixEditor.Template, "classic.playlist.mix-editor");
         views.Add(ViewKeys.MixLesson, ClassicMixLesson.Template, "classic.mix.lesson");
         views.Add(ViewKeys.MixTempoKeySheet, ClassicMixLesson.Sheet, "classic.mix.tempo-key");
+        views.Add(ViewKeys.StationPage, ClassicStationPage.Template, "classic.station.page");   // the listener's own station (Themes/Common/CommonStationPage.cs)
+        views.Add(ViewKeys.StationSign, CommonStationMark.Template, "classic.station.sign");
         views.Add(ViewKeys.DjPage, ClassicDjPage.Template, "classic.dj.page");   // the AI DJ's own page: the Common page in Classic's tokens
         views.Add(ViewKeys.MixSeam, ClassicMixEditor.Seam, "classic.playlist.mix-seam");
         views.Add(ViewKeys.PlaylistDaylist, ClassicPlaylist.DaylistTemplate, "classic.playlist.daylist");
```

### `Themes/WinUi/Structure/WinUiStructure.Detail.cs` · +2 −0

```diff
@@ -26,6 +26,8 @@ public sealed partial class WinUiStructure
     {
         // ── the frame ──
         views.Add(ViewKeys.DetailFrame, WinUiDetailFrame.Template, "winui.detail.frame");
+        views.Add(ViewKeys.StationPage, WinUiStationPage.Template, "winui.station.page");   // the listener's own station (Themes/Common/CommonStationPage.cs)
+        views.Add(ViewKeys.StationSign, CommonStationMark.Template, "winui.station.sign");
         views.Add(ViewKeys.DjPage, WinUiDjPage.Template, "winui.dj.page");   // the AI DJ's own page (Themes/Common/CommonDjPage.cs)
         views.Add(ViewKeys.DetailHero, WinUiDetailFrame.HeroTemplate, "winui.detail.hero");
         views.AddStyle(StyleKeys.DetailHero, WinUiDetailFrame.HeroStyle);
```

### `Themes/Zune/Structure/ZuneStructure.PlaylistLiked.cs` · +3 −0

```diff
@@ -23,6 +23,7 @@
 
 using FluentGpu.Theming;
 using Wavee.Theming.Contracts;
+using Wavee.Themes.Common;
 
 namespace Wavee.Themes.Zune;
 
@@ -30,6 +31,8 @@ public sealed partial class ZuneStructure
 {
     static partial void RegisterPlaylistLiked(ViewRegistryBuilder views)
     {
+        views.Add(ViewKeys.StationPage, ZuneStationPage.Template, "zune.station.page");   // the listener's own station (Themes/Common/CommonStationPage.cs)
+        views.Add(ViewKeys.StationSign, CommonStationMark.Template, "zune.station.sign");
         views.Add(ViewKeys.DjPage, ZuneDjPage.Template, "zune.dj.page");   // the AI DJ's own page (Themes/Common/CommonDjPage.cs)
         // ── the playlist ──
         views.Add(ViewKeys.PlaylistCoverArt, ZunePlaylist.CoverArtTemplate, "zune.playlist.cover-art");
```

### `src/apps/Wavee.Sdk/ModuleRunner.cs` · +6 −0

```diff
@@ -221,6 +221,12 @@ public static class ModuleRunner
             (await module.RadioCueAsync(p ?? throw new JsonException("Radio cue parameters are required."), ct)
                 .ConfigureAwait(false))!);
 
+        connection.OnRequest(ModuleMethods.SpeechVoices, SdkJsonContext.Default.RpcUnit, SdkJsonContext.Default.SpeechVoicesResult,
+            (RpcUnit _, CancellationToken ct) => module.SpeechVoicesAsync(ct));
+
+        connection.OnRequest(ModuleMethods.SpeechSay, SdkJsonContext.Default.SpeechSayRequest, SdkJsonContext.Default.SpeechSayResult,
+            (SpeechSayRequest p, CancellationToken ct) => module.SpeechSayAsync(p ?? throw new JsonException("Speech parameters are required."), ct));
+
         connection.OnRequest(ModuleMethods.Diagnostics, SdkJsonContext.Default.RpcUnit,
             SdkJsonContext.Default.DiagnosticsReport,
             (RpcUnit _, CancellationToken ct) => module.GetDiagnosticsAsync(ct));
```

### `src/apps/Wavee.Sdk/WaveeModule.cs` · +7 −0

```diff
@@ -92,6 +92,13 @@ public abstract partial class WaveeModule
     /// <summary>Enrich a heard radio cue when a broadcaster can identify its recording.</summary>
     public virtual ValueTask<RadioCueResult?> RadioCueAsync(RadioCueRequest request, CancellationToken ct) => default;
 
+    /// <summary>The voices this module has. Requires the <c>speech</c> capability.</summary>
+    public virtual ValueTask<SpeechVoicesResult> SpeechVoicesAsync(CancellationToken ct) => new(new SpeechVoicesResult([], Speech.ErrorUnsupported));
+
+    /// <summary>Say a line into a WAV file inside the module's data folder. Requires the <c>speech</c> capability.</summary>
+    public virtual ValueTask<SpeechSayResult> SpeechSayAsync(SpeechSayRequest request, CancellationToken ct)
+        => new(new SpeechSayResult(null, 0, 0, Speech.ErrorUnsupported));
+
     /// <summary>Rows for the app's diagnostics page. The default reports nothing.</summary>
     /// <param name="ct">Cancels the call.</param>
     public virtual ValueTask<DiagnosticsReport> GetDiagnosticsAsync(CancellationToken ct)
```

### `src/apps/Wavee.Sdk/Protocol/ModuleMethods.cs` · +6 −0

```diff
@@ -44,6 +44,12 @@ public static class ModuleMethods
     /// <summary>Confirm and enrich a heard live radio cue.</summary>
     public const string RadioCue = "radio/cue";
 
+    /// <summary>List the voices a speaking module has.</summary>
+    public const string SpeechVoices = "speech/voices";
+
+    /// <summary>Say a line: the module writes a WAV into its data folder and answers its path.</summary>
+    public const string SpeechSay = "speech/say";
+
     /// <summary>Generic diagnostics rows for the app's diagnostics page.</summary>
     public const string Diagnostics = "module/diagnostics";
```

### `src/apps/Wavee.Sdk/Protocol/SdkJsonContext.cs` · +3 −0

```diff
@@ -41,6 +41,9 @@ namespace Wavee.Sdk.Protocol;
 [JsonSerializable(typeof(RadioTuneRequest))]
 [JsonSerializable(typeof(RadioCueRequest))]
 [JsonSerializable(typeof(RadioCueResult))]
+[JsonSerializable(typeof(SpeechVoicesResult))]
+[JsonSerializable(typeof(SpeechSayRequest))]
+[JsonSerializable(typeof(SpeechSayResult))]
 [JsonSerializable(typeof(ModuleActionParams))]
 [JsonSerializable(typeof(ModuleActionResult))]
 [JsonSerializable(typeof(LogNotification))]
```

## 3. The engine

### `src/FluentGpu.Engine/Media/Playback/Audio/PcmAudioPlayer.cs` · +16 −2

```diff
@@ -851,6 +851,9 @@ public sealed partial class PcmAudioSession : IMediaSession
     private WsolaAudioSource? _activeRateSource;
     private readonly System.Collections.Generic.Dictionary<long, WsolaAudioSource> _rateSources = new();
     private long _clockAnchorPosition;
+    // Where on the content clock _position is anchored (0, or the frame a seek became audible at). A voice's start is counted from the session's
+    // first frame, the clock since the anchor: SetActiveVoice brings the start into the clock's count.
+    private long _clockAnchorIndex;
 
     /// <summary>The SESSION's desired pitch-preserving rate (0.5 through 3; the podcast speed); retained while paused. A voice with its
     /// own rate (#48 E4, <see cref="SetVoiceRatePlan"/>) plays at this × its factor.</summary>
@@ -875,6 +878,14 @@ public sealed partial class PcmAudioSession : IMediaSession
         }
     }
 
+    /// <summary>The published position, in frames, at the active voice's own source frame 0: position minus this is where that voice is in its own
+    /// media, whatever joined it, stretched it or was seeked before it. Control thread, after <see cref="SetActiveVoice"/>.</summary>
+    public long ActiveOriginFrames
+        => _clockAnchorPosition + _activeMixerStart - (Volatile.Read(ref _activeRateSource)?.InitialSourceFrame ?? 0);
+
+    /// <summary>The mixer frame the position is counted from: 0, or the frame the last seek became audible at. Control thread.</summary>
+    public long PositionAnchorFrame => _clockAnchorIndex;
+
     private double ContentFrameAt(double clockFrame)
     {
         var source = Volatile.Read(ref _activeRateSource);
@@ -1192,7 +1203,7 @@ public sealed partial class PcmAudioSession : IMediaSession
                 _ratePlans.Remove(previousVoice);
             }
         }
-        _activeMixerStart = _voiceStarts.TryGetValue(voiceId, out long start) ? start : 0;
+        _activeMixerStart = _voiceStarts.TryGetValue(voiceId, out long start) ? Math.Max(0, start - _clockAnchorIndex) : 0;
         if (_rateSources.TryGetValue(voiceId, out var rateSource)) Volatile.Write(ref _activeRateSource, rateSource);
         _voice = voice;
         _duration = duration;
@@ -1373,6 +1384,7 @@ public sealed partial class PcmAudioSession : IMediaSession
             _position.Reset();
             _position.Rebase(0, installedPosition);
             _clockAnchorPosition = installedPosition;
+            _clockAnchorIndex = 0;
             _sink?.Duration(prepared.Duration);
             _sink?.Position(TimeSpan.FromSeconds((double)installedPosition / Format.SampleRate));
             _sink?.SettleTransport();
@@ -2635,7 +2647,8 @@ public sealed partial class PcmAudioSession : IMediaSession
     private void RebaseAtSubmit(long submitIndex, long positionFrames)
     {
         _activeMixerStart = 0;
-        _position.Rebase(ContentIndexAt(submitIndex), positionFrames);
+        _clockAnchorIndex = ContentIndexAt(submitIndex);
+        _position.Rebase(_clockAnchorIndex, positionFrames);
         _clockAnchorPosition = positionFrames;
         _sink?.SettleTransport();
     }
@@ -2701,6 +2714,7 @@ public sealed partial class PcmAudioSession : IMediaSession
             _position.Reset();
             _position.Rebase(0, achieved);
             _clockAnchorPosition = achieved;
+            _clockAnchorIndex = 0;
             _sink?.Position(TimeSpan.FromSeconds((double)achieved / _format.SampleRate));
             _sink?.SettleTransport();
             _seekRebufferActive = false;
```

## 4. S7: stations for your own assistant

Not drafted. A design on top of pull request #371 (head `92120fbc6`, a draft, 110 commits behind `release/0.4.5`); its code was read, not built. Paths in this part are in **that** branch, under `src/apps/`.

**The shape:** four things to read, one way to suggest, one to submit, two commands. The assistant sees three new tools (`wavee_station`, `wavee_station_propose`, `wavee_station_control`) and one new action in an existing one.
The API is a thin layer: `Stations`, `StationPools`, `StationPicker`, `StationClock` and `Playback.Air` do the work and don't know it exists.

"Station", "radio" and "preview" already mean something else there: live radio is in the same app, and `library.preview` stores a suggestion. Every tool text says "the listener's own stations".

### 4.1 `Wavee.Sdk/Host`: declare it once

`HostScope.cs`, one permission. The switches for assistants, the desktop and the command line pick it up by themselves:

```csharp
Stations = 1 << 9,
… HostScope.LibraryEdits | HostScope.AutomationRules | HostScope.Stations;   // Pairable
("stations", HostScope.Stations),                                            // All
```

`HostWire.cs:32-33`: add `HostScope.Stations` to the permissions of `operations`, or an assistant with only this permission can't follow its own request.

`HostOperations.cs`: add it to `ReviewScopes` (`:64`), give `HostArgument` an `ItemMaximum` (256 today; a spoken line may be 600 characters), and these rows:

```csharp
Read("station.list", "List the listener's own stations.", HostScope.Stations, "", "wavee_station"),
Read("station.get", "Read one part of an own station.", HostScope.Stations, "", "wavee_station",
    Text("id", true, 128), Choice("part", false, "summary", "rules", "evening", "hour", "tune", "host", "chart"),
    Text("pageCursor"), Number("limit", 1, 100)),
Read("station.lines", "Read the host's own lines, with their slots.", HostScope.Stations, "", "wavee_station",
    Text("id", true, 128), Text("pageCursor"), Number("limit", 1, 100)),
Read("station.hour", "Lay out the coming minutes without playing them.", HostScope.Stations, "", "wavee_station",
    Text("id", true, 128), Text("previewId", maximum: 128), Number("minutes", 5, 180)),
Read("station.propose", "Suggest one change to an own station. Nothing changes yet.", HostScope.Stations, "", "wavee_station_propose",
    Choice("edit", true, "create", "rename", "set_rule", "remove_rule", "draw_evening", "set_amounts", "hang_light", "remove_light",
        "set_tune", "choose_host", "edit_host", "set_chart"),
    Text("id", maximum: 128), Text("previewId", maximum: 128), Text("expectedRevision"), Text("name", maximum: 60),
    Strings("rules", 20), Strings("handles", 100), Strings("lights", 16), Text("text", maximum: 4000)),
Submit("station.apply", "", HostScope.Stations),
Mutation("station.start", "Start an own station on this device.", HostScope.Stations | HostScope.Playback, "", "wavee_station_control", [Text("id", true, 128)]),
Mutation("station.stop", "Stop the running station on this device.", HostScope.Stations | HostScope.Playback, "", "wavee_station_control", []),
```

No lists of objects are needed: a rule is a few words (`genre:soul`, `year:1975-1985`, `without:sad`), a light is `news@0+weather+traffic`. Wavee checks them and answers with the word it didn't understand.

### 4.2 `Wavee/Api`: answer it

- `HostApi.cs:14-16`: `station.propose` and `station.apply` go the way of approvals.
- `HostApi.cs`, after `:326`: every other `station.*` goes to a new `HostStation.RunAsync(method, args, grant.Display, canCommit, ct)`.
- `HostPlayback.cs:94`: `CheckTarget` becomes internal. It already refuses when another device plays or a phone's command is still open.
- `HostState.Projections.cs:395-397`: a clip gets a kind (`jingle`, `voice`, `news`) in place of `null`.

```csharp
/// <summary>Reads, start and stop for the listener's own stations. Edits go through HostAutomation.</summary>
internal static class HostStation
{
    static JsonObject Start(JsonObject args, Func<bool> canCommit) => Playback.RunLocalCommand(() =>
    {
        if (HostPlayback.CheckTarget("station.start", args, canCommit) is { } refused) return refused;
        if (Stations.Of(HostWire.String(args, "id")!) is not { } doc) return HostApiError.Create("NOT_FOUND", "This station is unavailable.");
        Playback.PlayStation(Playback.Air.IdOf(doc.Id));             // what the page's "Go on air" does
        return Accepted(doc);
    });
}
```

Names and lines are the listener's own text and may always be shown. Song titles only when the assistant has the permission for song details; `station.lines` returns lines **with their slots** (`{artist}`), never filled in, because filled in they hold Spotify's titles.

### 4.3 `Wavee/Automation`: a suggestion, a yes, a change

| Place | Today | Change |
|---|---|---|
| `HostAutomation.cs:201-208` `Required` | anything unknown needs `LibraryEdits` | a station suggestion needs `Stations` |
| `HostAutomation.cs:223-225` `Supports`, `:250-258` `RunOnWriter` | fixed lists | the two new methods |
| `HostAutomation.cs:304-321` `Summary` | removes `name` and `items` | a branch for stations, or their names vanish |
| `HostAutomation.Preview.cs:22`, `:56` | rules or library | a branch: check the words, turn handles into addresses. The helper there takes Spotify songs only; stations also need local files |
| `HostAutomation.Preview.cs:41` | a suggestion lives ten minutes, counted from the suggestion | 24 hours for stations: the listener may be cooking |
| `HostAutomation.Approvals.cs:39` | only `rules.submit` may carry a template | also `station.apply` |
| `HostAutomation.Approvals.cs:92-121` | a queue rule is applied inside the approval | the same for a station: `Stations.Save(doc)`, then the row is `completed` |
| `HostAutomation.Approvals.cs:126-130` | the whole plan is compared | only what the suggestion touches, or every small change in the editor would throw it out |

What a suggestion stores:

```json
{ "template": "station", "station": "k7m2qh4xpa", "base": "41",
  "edits": [ { "edit": "hang_light", "light": { "id": "l_9c", "kind": "News", "minute": 30 } } ],
  "touched": [ { "part": "hour", "was": "<hash of the old value>" } ] }
```

- New ids are made in the suggestion: applying it twice changes nothing the second time.
- Song **addresses**, never handles: handles are gone after a restart.
- `previewId` on `station.propose` adds to a suggestion that wasn't sent yet, so a whole station is **one** question to the listener.

### 4.4 Screens

- The suggestion is shown **in the station's editor**: old and new text, a play button for a tune, *Use these* and *No thanks*. The answer goes through `HostAutomation.RunAsync("approvals.approve", …, HostAutomationActor.Desktop, ct)`.
- `HostResourceLinks.cs:17-32`: a link to such a suggestion opens the editor.
- A message when a request starts waiting (`CoreUiEvents.Say`). Today nobody is told, for any kind of request.
- `SettingsSpec.HostClients.cs:24-30` a switch, **and `:190-201` its name**: an unknown permission is shown as "manage clients" there.
- An inspector command to suggest, send and approve.

### 4.5 `Wavee.Cli`

`McpToolCatalog.cs:154-165`, three rows, and the broken characters in line 67; `McpServer.cs:112` add `station.apply`, so the assistant can wait for the answer; `:19` still says version 0.4.1.

```csharp
new("wavee_station", "Read the listener's own radio stations: rules, evening, hour, host lines, and what the coming minutes would be. " +
    "These are stations made in Wavee, not Spotify radio and not live radio.", true),
new("wavee_station_propose", "Suggest one change to an own station. Nothing changes until the listener approves it. " +
    "Pass previewId to add a change to an open suggestion, so the listener approves once.", true),
new("wavee_station_control", "Start or stop an own station on this device using the latest controlRevision from playback data.", false),
```

### 4.6 Traps

1. A new permission reaches nobody by itself: off for assistants, and paired apps must be paired again.
2. The automation database can't move to a new layout. It doesn't have to: a row is free JSON.
3. An assistant that has a terminal can use the `wavee` command with every permission, whatever the switches say. "Allow the wavee command to control Wavee" turns that off.
4. The queue rule (`MaintainQueue`) and a running station would fight over the queue: one at a time.
5. All assistants share one identity, so a message can't say which one asked.
6. #371 also changes `Drain` and `PlayRows`, the two places the station touches. Expect the conflicts there.

**How big:** a read with its own tool took 140 lines there (artwork), 13 playback commands 375, the queue rule 723. Stations are between the last two.
