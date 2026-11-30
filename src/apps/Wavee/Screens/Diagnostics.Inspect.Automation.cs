namespace Wavee;

public static partial class Diagnostics
{
    public sealed partial class InspectSession
    {
        Spotify.Library.Automation.LikedSnapshot? _automationLiked;
        uint _automationScope;

        string AutomationProvider(int id, string name, Inspect.Args args)
        {
            string operation = args.Str("do", "snapshot");
            if (Spotify.Library.Automation.Capture() is not { Fake: true } account)
                return Inspect.Reply.Fail(id, name, "The automation provider is only available on a fake profile.");
            if (_automationScope != account.ScopeEpoch)
            {
                _automationScope = account.ScopeEpoch;
                _automationLiked = null;
            }
            if (operation == "read")
            {
                var response = Spotify.Library.Automation.ReadLikedAsync(account, _automationLiked, CancellationToken.None);
                if (!response.IsCompletedSuccessfully)
                    return Inspect.Reply.Fail(id, name, "The simulated provider is busy.");
                var receipt = response.Result;
                if (receipt.Ok) _automationLiked = receipt.Value;
                return Inspect.Reply.Ok(id, name, writer =>
                {
                    writer.WriteString("status", receipt.Code);
                    writer.WriteString("disposition", receipt.Code == "NEEDS_CONFIRMATION" ? "needs_confirmation" :
                        receipt.Ok && receipt.Value!.Disposition == Spotify.Library.Automation.MembershipDisposition.VerifiedDelta
                            ? "verified_delta" : receipt.Ok ? "verified_snapshot" : "incomplete");
                    writer.WriteNumber("retainedTracks", _automationLiked?.Tracks.Length ?? 0);
                });
            }
            if (operation == "stage" && !Spotify.Library.Automation.StageFakeFault(args.Str("fault")))
                return Inspect.Reply.Fail(id, name, "Could not stage that outcome on the fake provider.");
            if (Spotify.Library.Automation.FakeFacts() is not { } facts)
                return Inspect.Reply.Fail(id, name, "The automation provider is only available on a fake profile.");
            return Inspect.Reply.Ok(id, name, writer =>
            {
                writer.WriteNumber("tracks", facts.Tracks);
                writer.WriteNumber("folders", facts.Folders);
                writer.WriteNumber("playlists", facts.Playlists);
                writer.WriteNumber("items", facts.Items);
                if (facts.Fault is { } fault) writer.WriteString("fault", fault);
            });
        }
    }
}
