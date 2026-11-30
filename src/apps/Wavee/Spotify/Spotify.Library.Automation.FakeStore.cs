using System.Text.Json;
using System.Text.Json.Serialization;
using Provider = Wavee.Spotify.Library.Automation;

namespace Wavee;

internal sealed record FakeAutomationState(uint Counter, uint LikedHead, uint RootHead,
    Dictionary<string, int> Liked, RootlistEntry[] Root, Provider.PlaylistSnapshot[] Playlists);

[JsonSerializable(typeof(FakeAutomationState))]
internal sealed partial class FakeAutomationJson : JsonSerializerContext;

public static partial class Spotify
{
    public static partial class Library
    {
        internal static partial class Automation
        {
            sealed partial class FakeTransport
            {
                const string ProviderFile = "automation-fake-provider-v1.json";
                const long MaxStateBytes = 32 * 1024 * 1024;
                static readonly bool ExplicitFakeProfile = IsExplicitFakeProfile();

                string? FakeFile => ExplicitFakeProfile && Platform.Args.Fake && Platform.ProfileRoot.Length > 0
                    ? Path.Combine(Platform.ProfileRoot, ProviderFile) : null;

                static bool IsExplicitFakeProfile()
                {
                    string[] argv = Environment.GetCommandLineArgs();
                    return argv.Contains("--fake", StringComparer.Ordinal) && argv.Contains("--profile", StringComparer.Ordinal)
                        && !argv.Contains("--inspect", StringComparer.Ordinal);
                }

                bool ReadState()
                {
                    if (FakeFile is not { } path || !File.Exists(path)) return false;
                    using var input = File.OpenRead(path);
                    if (input.Length is < 1 or > MaxStateBytes) throw new InvalidDataException("Fake provider state is invalid.");
                    var state = JsonSerializer.Deserialize(input, FakeAutomationJson.Default.FakeAutomationState);
                    if (state is null || state.Counter == 0 || state.RootHead == 0 || state.LikedHead == 0
                        || state.Liked is null || state.Root is null || state.Playlists is null || !Balanced(state.Root))
                        throw new InvalidDataException("Fake provider state is invalid.");
                    Restore(state);
                    return true;
                }

                FakeAutomationState State() => new(_next, _likedHead, _rootHead,
                    new Dictionary<string, int>(_liked, StringComparer.Ordinal), _root.ToArray(), _playlists.Values.ToArray());

                void Restore(FakeAutomationState state)
                {
                    _next = state.Counter;
                    _likedHead = state.LikedHead;
                    _rootHead = state.RootHead;
                    _root = state.Root.ToList();
                    _liked.Clear();
                    foreach (var row in state.Liked) _liked.Add(row.Key, row.Value);
                    _playlists.Clear();
                    foreach (var list in state.Playlists) _playlists.Add(list.Id, list);
                    _likedHeads.Clear();
                    _likedHeads[LikedHead()] = Snapshot(LikedHead(), _liked, MembershipDisposition.VerifiedSnapshot);
                }

                bool CommitFake(Func<bool> update)
                {
                    if (FakeFile is not { } path) return update();
                    FakeAutomationState before = State();
                    if (!update()) return false;
                    string temp = path + ".pending";
                    try
                    {
                        using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
                        {
                            JsonSerializer.Serialize(output, State(), FakeAutomationJson.Default.FakeAutomationState);
                            output.Flush(flushToDisk: true);
                        }
                        File.Move(temp, path, overwrite: true);
                        return true;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        Restore(before);
                        Log.Warn("library", "fake provider write failed (" + ex.GetType().Name + ")");
                        return false;
                    }
                }
            }
        }
    }
}
