using System.Diagnostics;
using Wavee.Sdk.Host;

namespace Wavee.Cli;

internal sealed class CliUsageException(string message) : Exception(message);

internal sealed record CliOptions(bool Json, string? Profile, bool Fake)
{
    internal string Instance => HostWire.InstanceForProfile(Profile);
    internal string? InstalledHost => HostPipeEndpoint.FindInstallHost(Environment.ProcessPath);

    internal static (CliOptions Options, string[] Args) Read(string[] argv)
    {
        bool json = false, fake = false, literals = false;
        string? profile = null;
        var rest = new List<string>(argv.Length);
        for (int i = 0; i < argv.Length; i++)
        {
            string word = argv[i];
            if (!literals && word == "--") literals = true;
            else if (!literals && word == "--json")
            {
                if (json) throw new CliUsageException("Use --json once.");
                json = true;
                continue;
            }
            else if (!literals && word == "--fake")
            {
                if (fake) throw new CliUsageException("Use --fake once.");
                fake = true;
                continue;
            }
            else if (!literals && word == "--profile")
            {
                if (profile is not null || i + 1 == argv.Length || argv[i + 1].StartsWith("--", StringComparison.Ordinal)
                    || string.IsNullOrWhiteSpace(argv[i + 1]))
                    throw new CliUsageException("Use --profile once with a directory.");
                profile = Path.GetFullPath(argv[++i]);
                continue;
            }
            rest.Add(word);
        }
        if (fake && profile is null) throw new CliUsageException("Use --fake with a scratch --profile.");
        return (new CliOptions(json, profile, fake), rest.ToArray());
    }

    internal Task<HostApiClient> ConnectOnlyAsync(bool agent, CancellationToken ct) =>
        HostApiClient.ConnectAsync(Instance, InstalledHost, agent, cancellationToken: ct);

    internal async Task<HostApiClient> ConnectAsync(bool agent, CancellationToken ct)
    {
        try { return await ConnectOnlyAsync(agent, ct).ConfigureAwait(false); }
        catch (HostApiException ex) when (ex.Code == "APP_CLOSED" && !Fake && HostClientConfiguration.ReadBackgroundStart(Profile))
        {
            Start(service: true);
            return await WaitForHostAsync(agent, ct).ConfigureAwait(false);
        }
    }

    internal async Task<HostApiClient> StartHostAsync(CancellationToken ct)
    {
        try { return await ConnectOnlyAsync(agent: false, ct).ConfigureAwait(false); }
        catch (HostApiException ex) when (ex.Code == "APP_CLOSED")
        {
            Start(service: true);
            return await WaitForHostAsync(agent: false, ct).ConfigureAwait(false);
        }
    }

    async Task<HostApiClient> WaitForHostAsync(bool agent, CancellationToken ct)
    {
        long deadline = Environment.TickCount64 + 15_000;
        while (true)
        {
            try { return await ConnectOnlyAsync(agent, ct).ConfigureAwait(false); }
            catch (HostApiException ex) when (ex.Code == "APP_CLOSED" && Environment.TickCount64 < deadline)
            {
                await Task.Delay(150, ct).ConfigureAwait(false);
            }
        }
    }

    internal void Start(bool service, string? uri = null)
    {
        string exe = InstalledHost ?? throw new HostApiException("HOST_IDENTITY_UNKNOWN", "The Wavee host executable is missing from this install.");
        if (!service && Path.GetFileName(exe).Equals("wavee-host.exe", StringComparison.OrdinalIgnoreCase))
            throw new HostApiException("UI_NOT_INSTALLED", "This Wavee install has no desktop app.");
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            WindowStyle = service ? ProcessWindowStyle.Hidden : ProcessWindowStyle.Normal,
        };
        if (service) start.ArgumentList.Add("--host");
        if (Profile is not null)
        {
            start.ArgumentList.Add("--profile");
            start.ArgumentList.Add(Profile);
        }
        if (Fake) start.ArgumentList.Add("--fake");
        if (uri is not null) start.ArgumentList.Add(uri);
        Process.Start(start)?.Dispose();
    }

}

internal sealed class CliArguments
{
    readonly Dictionary<string, string?> _options = new(StringComparer.Ordinal);
    internal List<string> Positionals { get; } = [];

    internal CliArguments(IEnumerable<string> args, string[]? values = null, string[]? flags = null)
    {
        bool literals = false;
        using IEnumerator<string> words = args.GetEnumerator();
        while (words.MoveNext())
        {
            string word = words.Current;
            if (!literals && word == "--") { literals = true; continue; }
            if (literals || !word.StartsWith("--", StringComparison.Ordinal))
            {
                Positionals.Add(word);
                continue;
            }
            if (_options.ContainsKey(word)) throw new CliUsageException($"Use {word} once.");
            if (flags?.Contains(word, StringComparer.Ordinal) == true) { _options.Add(word, null); continue; }
            if (values?.Contains(word, StringComparer.Ordinal) != true)
                throw new CliUsageException($"Unknown option {word}.");
            if (!words.MoveNext() || words.Current.StartsWith("--", StringComparison.Ordinal))
                throw new CliUsageException($"Supply a value for {word}.");
            _options.Add(word, words.Current);
        }
    }

    internal bool Has(string name) => _options.ContainsKey(name);
    internal string? Value(string name) => _options.GetValueOrDefault(name);

    internal void Count(int minimum, int maximum)
    {
        if (Positionals.Count < minimum || Positionals.Count > maximum)
            throw new CliUsageException("Wrong number of arguments. Run wavee help for command syntax.");
    }
}
