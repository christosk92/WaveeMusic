using FluentGpu.Controls;
using FluentGpu.Dsl;
using FluentGpu.Localization;
using FluentGpu.Signals;
using Wavee.Sdk.Host;
using static FluentGpu.Dsl.Ui;
using K = Wavee.SettingsRowKind;

namespace Wavee;

public static partial class SettingsSpec
{
    internal const string HostClientsSlug = "clients-and-agents";

    static SettingsCategory HostClientsCategory() => new(HostClientsSlug, "hostClients.title",
        "hostClients.shortTitle", "hostClients.description", "Link",
    [
        Group("command-line", "hostClients.commandLine", null,
            Make("agents.cli", K.Toggle, "hostClients.allowCLI", SettingsWriter.OfToggle("agents.cli", on =>
                { HostGrants.SetCliAllowed(on); return true; }), value: static _ => HostGrants.CliAllowed)),
        Group("agent-access", "hostClients.agentAccess", "hostClients.localUser",
            Make("agents.enabled", K.Toggle, "hostClients.agentEnabled", SettingsWriter.OfToggle("agents.enabled", on =>
                { HostGrants.SetAgentEnabled(on); return true; }), value: static _ => HostGrants.AgentEnabled),
            ScopeDial(HostScope.ReadState, "readState"),
            ScopeDial(HostScope.SongDetails, "songDetails", "hostClients.songDetailsDescription"),
            ScopeDial(HostScope.LocalSearch, "localSearch"),
            ScopeDial(HostScope.Playback, "playback"),
            ScopeDial(HostScope.Queue, "queue"),
            ScopeDial(HostScope.LibraryEdits, "libraryEdits"),
            ScopeDial(HostScope.AutomationRules, "automationRules"),
            Make("agents.config", K.Action, "hostClients.copyConfig", SettingsWriter.OfAction("agents.config",
                SettingsVerbs.OpenAgentConfiguration))),
        Group("paired-apps", "hostClients.pairedApps", null,
            Make("agents.pair", K.Action, "hostClients.pairApp", SettingsWriter.OfAction("agents.pair",
                SettingsVerbs.OpenPairing))) with { Live = PairedApps },
        Group("background", "hostClients.background", null,
            Make("system.startOnLogin", K.Toggle, Strings.Settings.General.StartOnLogin,
                SettingsWriter.OfToggle("tray.startOnLogin", SettingsVerbs.SetStartOnLogin), legacy: ["startOnLogin"],
                value: BoolOf(Platform.Keys.StartOnLogin), aliases: ["autostart"]),
            Make("agents.startupMode", K.Choice, "hostClients.startupMode",
                SettingsWriter.OfChoice("agents.startupMode", SettingsVerbs.SetHostStartupMode),
                legacy: ["startHidden", "system.startHidden"], value: static _ => HostRuntime.StartupSelection() switch
                { "tray" => 1, "headless" => 2, _ => 0 },
                choices: ["hostClients.modeWindow", "hostClients.modeTray", "hostClients.modeHeadless"]),
            Make("agents.closeToHost", K.Toggle, "hostClients.closeToHost",
                SettingsWriter.OfToggle("agents.closeToHost", WriteBool(HostRuntime.CloseToService)),
                value: BoolOf(HostRuntime.CloseToService), captionKey: "hostClients.closeToHostDescription"),
            Make("agents.background", K.Toggle, "hostClients.onDemand",
                SettingsWriter.OfToggle("agents.background", SettingsVerbs.SetHostBackgroundStart),
                value: BoolOf(HostRuntime.AllowBackgroundStart))),
        new SettingsGroup("recent-requests", "hostClients.recent", null, []) { Live = RecentHostRequests },
    ]);

    static SettingsDial ScopeDial(HostScope scope, string suffix, string? caption = null)
        => Make("agents.scope." + suffix, K.Toggle, "hostClients.scope." + suffix,
            SettingsWriter.OfToggle("agents.scope." + suffix, on =>
            {
                HostScope current = HostGrants.AgentScopes;
                HostGrants.SetAgentScopes(on ? current | scope : current & ~scope);
                return true;
            }), value: _ => HostGrants.AgentScopes.HasFlag(scope), captionKey: caption);

    static IReadOnlyList<SettingsDial> PairedApps()
    {
        _ = Platform.SettingsChanged.Value;
        return HostGrants.List().Select(client => Make("agents.paired." + client.Id, K.Action, client.Name,
            SettingsWriter.OfAction("agents.revoke", () => SettingsVerbs.ConfirmClientRevoke(client)),
            caption: _ => SettingsVerbs.ScopeNames(client.Scopes) + " / " + Loc.Get("hostClients.revoke"))).ToArray();
    }

    static IReadOnlyList<SettingsDial> RecentHostRequests()
    {
        _ = HostGrants.RequestEpoch.Value;
        var requests = HostGrants.Recent();
        if (requests.Count == 0)
            return [Make("agents.recent.empty", K.Fact, "hostClients.recentEmpty", SettingsWriter.ReadOnly)];
        return requests.Take(10).Select((request, i) => Make("agents.recent." + i, K.Fact, request.Method,
            SettingsWriter.ReadOnly, caption: _ => Loc.Format("hostClients.audit", ("actor", request.Actor),
                ("outcome", request.Outcome), ("time", request.Time.ToLocalTime().ToString("t"))))).ToArray();
    }
}

public static partial class SettingsVerbs
{
    static readonly string[] StartupModes = ["desktop", "tray", "headless"];

    internal static bool SetHostStartupMode(int index)
    {
        if ((uint)index >= (uint)StartupModes.Length) return false;
        Platform.Settings.Set(HostRuntime.StartupMode, StartupModes[index]);
        HostStartup.SyncRunEntry();
        return true;
    }

    internal static bool SetHostBackgroundStart(bool enabled)
    {
        try
        {
            if (!Platform.Args.Fake && InstanceIdRules.OwnsOsIntegration(Platform.ProfileRoot))
                HostClientConfiguration.WriteBackgroundStart(enabled);
            Platform.Settings.Set(HostRuntime.AllowBackgroundStart, enabled);
            return true;
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Notify.Say(Loc.Get("hostClients.backgroundError"), InfoBarSeverity.Error);
            return false;
        }
    }

    internal static bool OpenAgentConfiguration()
    {
        if (SettingsContext.Overlay is not { } overlay) return false;
        Element[] choices =
        [
            ConfigButton("Claude Code", "claude-code"),
            ConfigButton("Claude Desktop", "claude-desktop"),
            ConfigButton("VS Code", "vscode"),
            ConfigButton(Loc.Get("hostClients.otherClient"), "generic"),
        ];
        Controls.Sheet(overlay, Loc.Get("hostClients.copyConfig"), VStack(Spacing.S, choices) with { Key = "host-config-dialog-body" }, Controls.DialogWidthWide);
        return false;

        static Element ConfigButton(string label, string id) => Button.Standard(label, () =>
        {
            SettingsContext.Hooks?.Clipboard?.SetText(HostClientConfiguration.Render(id));
            Notify.Say(Loc.Get("hostClients.configCopied"), InfoBarSeverity.Success);
        });
    }

    internal static bool OpenPairing()
    {
        if (SettingsContext.Overlay is not { } overlay) return false;
        var name = new Signal<string>("");
        var options = HostScopes.All.Select(pair =>
            (pair.Value, Choice: new Signal<bool>(pair.Value == HostScope.ReadState))).ToArray();
        var controls = new List<Element>
        {
            TextBox.Create(name, options: new TextBox.TextBoxOptions { Header = Loc.Get("hostClients.clientName"), MaxLength = 80 }),
        };
        foreach (var (scope, choice) in options) controls.Add(CheckBox.Create(ScopeName(scope), choice));

        ContentDialog.Show(overlay, dialog =>
        {
            dialog.Title = Loc.Get("hostClients.pairApp");
            dialog.PrimaryText = Loc.Get("hostClients.createToken");
            dialog.CloseText = Loc.Get(Strings.Auth.Cancel);
            dialog.DefaultButton = ContentDialog.DefaultBtn.Close;
            OverlayFit.Dialog(dialog, Controls.DialogWidthWide);
            dialog.Content = VStack(Spacing.S, controls.ToArray()) with { Key = "host-pair-dialog-body" };
            dialog.PrimaryClick = () =>
            {
                HostScope scopes = HostScope.None;
                foreach (var (scope, choice) in options)
                    if (choice.Peek()) scopes |= scope;
                if (HostGrants.Pair(name.Peek(), scopes) is not { } pairing)
                {
                    Notify.Say(Loc.Get("hostClients.pairError"), InfoBarSeverity.Error);
                    return;
                }
                // The raw token is available only in this completion dialog.
                var token = new Signal<string>(pairing.Token);
                ContentDialog.Show(overlay, receipt =>
                {
                    receipt.Title = Loc.Get("hostClients.token");
                    receipt.Message = Loc.Get("hostClients.tokenDescription");
                    receipt.PrimaryText = Loc.Get("hostClients.copyToken");
                    receipt.CloseText = Loc.Get(Strings.Common.Close);
                    receipt.DefaultButton = ContentDialog.DefaultBtn.Close;
                    OverlayFit.Dialog(receipt, Controls.DialogWidthWide);
                    receipt.Content = TextBox.Create(token, options: new TextBox.TextBoxOptions { IsReadOnly = true }) with { Key = "host-pair-token" };
                    receipt.PrimaryClick = () => SettingsContext.Hooks?.Clipboard?.SetText(pairing.Token);
                });
            };
        });
        return false;
    }

    internal static bool ConfirmClientRevoke(HostGrants.PairedClient client)
    {
        if (SettingsContext.Overlay is not { } overlay) return false;
        Controls.Confirm(overlay, Loc.Get("hostClients.revoke"), Loc.Format("hostClients.revokeDescription", ("name", client.Name)),
            Loc.Get("hostClients.revoke"), () => HostGrants.Revoke(client.Id));
        return false;
    }

    internal static string ScopeNames(HostScope value)
        => string.Join(", ", HostScopes.All.Where(pair => value.HasFlag(pair.Value)).Select(pair => ScopeName(pair.Value)));

    static string ScopeName(HostScope scope) => Loc.Get(scope switch
    {
        HostScope.ReadState => "hostClients.scope.readState",
        HostScope.SongDetails => "hostClients.scope.songDetails",
        HostScope.LocalSearch => "hostClients.scope.localSearch",
        HostScope.Playback => "hostClients.scope.playback",
        HostScope.Queue => "hostClients.scope.queue",
        HostScope.LibraryEdits => "hostClients.scope.libraryEdits",
        HostScope.AutomationRules => "hostClients.scope.automationRules",
        HostScope.Approve => "hostClients.scope.approve",
        _ => "hostClients.scope.manageClients",
    });
}
