using Dalamud.Game.Command;
using Dalamud.Game.Gui.ContextMenu;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using MitRecap.Core;
using MitRecap.Windows;

namespace MitRecap;

public sealed class Plugin : IDalamudPlugin
{
    private const string CommandName = "/mitrecap";

    private readonly WindowSystem windowSystem = new("MitRecap");
    private readonly History history = new();
    private readonly SavedDuties saved;
    private readonly RecapWindow window;
    private readonly ChangelogWindow changelogWindow;
    private DutyTracker? duty;
    private Capture? capture;
    private DevBridge? devBridge;

    public Plugin(IDalamudPluginInterface pluginInterface)
    {
        pluginInterface.Create<Services>();
        var config = Configuration.Load(pluginInterface);
        Diagnostics.Start(config.DebugTrace);
        if (config.Version < Configuration.CurrentVersion)
        {
            if (config.Version < Configuration.StancesShownVersion)
            {
                config.HiddenActions.ExceptWith(Actions.Resolve(Actions.TankStances));
            }

            // Only a fresh config takes every default, so an update never hides again what the player chose to show.
            if (config.Version == 0)
            {
                config.HiddenActions.UnionWith(Configuration.DefaultHidden);
            }

            config.Version = Configuration.CurrentVersion;
            config.Save();
        }

        var current = typeof(Plugin).Assembly.GetName().Version ?? new Version();
        var all = LoadChangelog();
        // Dev builds keep the csproj version, so notes for the next release would otherwise be hidden.
        var releases = pluginInterface.IsDev ? all : Changelog.Shipped(all, current);
        var seenUpTo = releases.Select(r => r.Version).Append(current).Max()!;
        this.changelogWindow = new ChangelogWindow(releases, config, () => MarkSeen(config, seenUpTo));
        var actions = new ActionCache();
        this.saved = new SavedDuties(new DutyStore(Path.Combine(pluginInterface.ConfigDirectory.FullName, "duties")), this.history, actions);
        this.window = new RecapWindow(this.history, config, this.saved, actions);
        this.windowSystem.AddWindow(this.window);
        this.windowSystem.AddWindow(this.changelogWindow);

        var unseen = Changelog.Unseen(releases, config.LastSeenVersion, freshInstall: pluginInterface.Reason == PluginLoadReason.Installer);
        Diagnostics.Event($"changelog: last seen {config.LastSeenVersion ?? "none"}, running {current}, {releases.Count} releases, {unseen.Count} unseen");
        if (unseen.Count > 0)
            this.changelogWindow.Show(unseen);
        else
            MarkSeen(config, seenUpTo);

        // Dalamud never calls Dispose on a plugin whose ctor threw, so tear down ourselves.
        try
        {
            this.duty = new DutyTracker(this.history);
            this.capture = new Capture(this.history, this.duty);
            this.duty.SessionEnded += this.saved.Save;
            this.saved.Load();
            pluginInterface.UiBuilder.Draw += this.windowSystem.Draw;
            pluginInterface.UiBuilder.OpenMainUi += this.OpenWindow;
            pluginInterface.UiBuilder.OpenConfigUi += this.OpenWindow;
            Services.ContextMenu.OnMenuOpened += this.OnMenuOpened;
            Services.CommandManager.AddHandler(CommandName, new CommandInfo((_, _) => this.window.Toggle())
            {
                HelpMessage = "Open the Mit Recap window.",
            });
            this.devBridge = new DevBridge(
                "MitRecap",
                () => this.DevState(config),
                new Dictionary<string, Action>
                {
                    ["open"] = this.OpenWindow,
                    ["close"] = () => this.window.IsOpen = false,
                    ["settings"] = this.window.ToggleSettings,
                    ["collapse"] = this.window.ToggleCollapsed,
                    ["share"] = this.window.Share,
                    ["import"] = this.window.ImportClipboard,
                    ["changelog"] = () => this.changelogWindow.Show(releases),
                    ["close-changelog"] = () => this.changelogWindow.IsOpen = false,
                    ["discord-reset"] = () => config.DiscordNoticeDismissed = false,
                    ["trace-on"] = () => Diagnostics.Enabled = true,
                    ["trace-off"] = () => Diagnostics.Enabled = false,
                });
        }
        catch
        {
            this.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (this.duty != null)
        {
            this.duty.SessionEnded -= this.saved.Save;
        }

        this.devBridge?.Dispose();
        this.devBridge = null;
        Services.CommandManager.RemoveHandler(CommandName);
        Services.ContextMenu.OnMenuOpened -= this.OnMenuOpened;
        Services.PluginInterface.UiBuilder.OpenConfigUi -= this.OpenWindow;
        Services.PluginInterface.UiBuilder.OpenMainUi -= this.OpenWindow;
        Services.PluginInterface.UiBuilder.Draw -= this.windowSystem.Draw;
        this.windowSystem.RemoveAllWindows();
        this.capture?.Dispose();
        this.capture = null;
        this.duty?.Dispose();
        this.duty = null;

        // The game closing or the plugin reloading mid duty never raises the duty end.
        if (this.history.Current.Recording)
        {
            this.saved.Save(this.history.Current);
        }

        this.saved.Flush();
        Windows.BrowserView.Cleanup();
    }

    private static IReadOnlyList<Release> LoadChangelog()
    {
        using var stream = typeof(Plugin).Assembly.GetManifestResourceStream("CHANGELOG.md");
        if (stream is null)
            return [];
        using var reader = new StreamReader(stream);
        return Changelog.Parse(reader.ReadToEnd());
    }

    private static void MarkSeen(Configuration config, Version seen)
    {
        var version = seen.ToString();
        if (config.LastSeenVersion == version)
            return;
        config.LastSeenVersion = version;
        config.Save();
        Diagnostics.Event($"changelog seen up to {version}");
    }

    private void OpenWindow() => this.window.IsOpen = true;

    private object DevState(Configuration config)
    {
        var log = this.history.Current;
        return new
        {
            windowOpen = this.window.IsOpen,
            changelogOpen = this.changelogWindow.IsOpen,
            lastSeen = config.LastSeenVersion,
            discordDismissed = config.DiscordNoticeDismissed,
            trace = Diagnostics.Enabled,
            inDuty = DutyTracker.InDuty,
            logs = this.history.Logs.Count,
            party = this.duty?.Party,
            log.DutyName,
            log.Started,
            log.Recording,
            log.InCombat,
            events = log.Events.Count,
            pulls = log.Pulls.Count,
            wipes = log.Wipes.Count,
            log.Players,
        };
    }

    private void OnMenuOpened(IMenuOpenedArgs args)
    {
        if (!DutyTracker.InDuty || args.Target is not MenuTargetDefault target)
        {
            return;
        }

        var player = this.history.Current.Player((uint)target.TargetObjectId)
                     ?? this.history.Current.Players.FirstOrDefault(p => p.Name == target.TargetName);
        if (player == null)
        {
            return;
        }

        args.AddMenuItem(new MenuItem
        {
            Name = "Mit Recap",
            PrefixChar = 'M',
            OnClicked = _ => this.window.ShowCurrent(player.Id),
        });
    }
}
