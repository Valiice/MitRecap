using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Components;
using Dalamud.Interface.ImGuiNotification;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Interface.Windowing;
using MitRecap.Core;

namespace MitRecap.Windows;

internal sealed class RecapWindow : Window
{
    private const string Title = "MIT RECAP";
    private static readonly Vector2 DefaultSize = new(800, 350);
    private static readonly Vector2 MinimumSize = new(560, 240);
    private static readonly WindowSizeConstraints Resizable = new() { MinimumSize = MinimumSize, MaximumSize = new Vector2(float.MaxValue) };

    private readonly History history;
    private readonly Configuration config;
    private readonly ActionCache actions = new();
    private readonly RecapTable table;

    // Null follows the current duty.
    private RecapLog? viewed;
    private int? selectedPull;
    private bool showSettings;
    private bool collapsed;
    private bool restoreSize;
    private Vector2 expandedSize = DefaultSize;
    private Task<string?>? linkTask;
    private Action<string?>? whenLinkDone;
    private List<HiddenAction> hidden = [];
    private int hiddenCount = -1;

    public RecapWindow(History history, Configuration config)
        : base("Mit Recap###MitRecap", Theme.CardFlags & ~ImGuiWindowFlags.AlwaysAutoResize)
    {
        this.history = history;
        this.config = config;
        this.table = new RecapTable(config, this.actions);
        this.Size = DefaultSize;
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = Resizable;
    }

    // 0 shows everyone.
    public uint SelectedPlayer { get; set; }

    private RecapLog Log => this.viewed ?? this.history.Current;

    public void ToggleSettings() => this.showSettings = !this.showSettings;

    public void ShowCurrent(uint playerId)
    {
        this.viewed = null;
        this.SelectedPlayer = playerId;
        this.IsOpen = true;
    }

    public void ToggleCollapsed() => this.collapsed = !this.collapsed;

    public override void PreDraw()
    {
        Theme.PushWindow();
        if (this.collapsed)
        {
            var scale = ImGuiHelpers.GlobalScale;
            this.Size = new Vector2(this.expandedSize.X, (ImGui.GetFrameHeight() / scale) + (ImGui.GetStyle().WindowPadding.Y * 2 / scale));
            this.SizeCondition = ImGuiCond.Always;
            this.SizeConstraints = null;
            this.Flags |= ImGuiWindowFlags.NoResize;
            this.restoreSize = true;
        }
        else if (this.restoreSize)
        {
            this.Size = this.expandedSize;
            this.SizeConstraints = Resizable;
            this.Flags &= ~ImGuiWindowFlags.NoResize;
            this.restoreSize = false;
        }
        else
        {
            this.Size = DefaultSize;
            this.SizeCondition = ImGuiCond.FirstUseEver;
        }
    }

    public override void PostDraw() => Theme.PopWindow();

    public override void Draw()
    {
        var open = this.IsOpen;
        if (Theme.Header(Title, ref open, "Hide. /mitrecap brings it back.", this.config.ShowHeaderLinks))
        {
            this.ToggleSettings();
        }

        this.IsOpen = open;
        this.FinishLinkTask();

        // The card has no title bar, so a double-click on the header row stands in for the stock collapse.
        if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && ImGui.IsWindowHovered() && !ImGui.IsAnyItemHovered()
            && ImGui.GetMousePos().Y < ImGui.GetCursorScreenPos().Y)
        {
            this.ToggleCollapsed();
        }

        if (this.collapsed)
        {
            return;
        }

        this.expandedSize = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;

        using var body = ImRaii.Child("##body", Vector2.Zero);
        if (!body)
        {
            return;
        }

        using var colors = Theme.ControlColors();
        using var style = Theme.ControlStyle();
        if (this.showSettings)
        {
            this.DrawSettings();
            ImGui.Spacing();
        }

        if (!this.config.DiscordNoticeDismissed)
        {
            DiscordNotice.Draw(
                this.config,
                "We now have a Discord!",
                "Help, ideas and release news for all of Vali's plugins.",
                "Join",
                ImGui.GetContentRegionAvail().X,
                markNew: false);
        }

        if (this.selectedPull > this.Log.Pulls.Count)
        {
            this.selectedPull = null;
        }

        if (this.SelectedPlayer != 0 && this.Log.Player(this.SelectedPlayer) == null)
        {
            this.SelectedPlayer = 0;
        }

        this.DrawToolbar();
        ImGui.Separator();

        ImGui.Columns(2);
        ImGui.SetColumnWidth(0, 160 * ImGuiHelpers.GlobalScale);
        this.DrawPullList();
        ImGui.NextColumn();
        this.table.Draw(new RecapTable.View(this.Log, this.SelectedPlayer, this.selectedPull));
        ImGui.Columns(1);
    }

    private static string DutyLabel(RecapLog l)
    {
        if (l.Started == default)
        {
            return "waiting for a duty";
        }

        return $"{l.Started:HH:mm}  {(l.DutyName.Length > 0 ? l.DutyName : "Duty")}{(l.Recording ? " (recording)" : "")}{(l.Imported ? " (imported)" : "")}";
    }

    private static void Notify(string text, NotificationType type) =>
        Services.Notifications.AddNotification(new Notification { Content = text, Type = type });

    private string PlayerLabel(uint id) =>
        this.Log.Player(id) is { } p ? (p.Job.Length > 0 ? $"{p.Name} ({p.Job})" : p.Name) : "?";

    private void DrawToolbar()
    {
        ImGui.AlignTextToFramePadding();
        ImGui.TextUnformatted("Player");
        ImGui.SameLine();
        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("##player", this.SelectedPlayer == 0 ? "Everyone" : this.PlayerLabel(this.SelectedPlayer)))
        {
            if (ImGui.Selectable("Everyone", this.SelectedPlayer == 0))
            {
                this.SelectedPlayer = 0;
            }

            foreach (var p in this.Log.Players)
            {
                if (p.JobId > 0)
                {
                    Ui.InlineIcon(RecapText.JobIcon(p.JobId));
                }

                ImGui.PushStyleColor(ImGuiCol.Text, Ui.RoleColor(p.Role));
                if (ImGui.Selectable($"{this.PlayerLabel(p.Id)}##{p.Id}", p.Id == this.SelectedPlayer))
                {
                    this.SelectedPlayer = p.Id;
                }

                ImGui.PopStyleColor();
            }

            ImGui.EndCombo();
        }

        ImGui.SameLine(0, 15);
        this.DrawClearButton();
        ImGui.SameLine(0, 15);
        this.DrawDutyPicker();
        ImGui.SameLine(0, 15);
        this.DrawCopyButton();
        ImGui.SameLine();
        this.DrawShareButtons();
    }

    private void DrawSettings()
    {
        var trace = this.config.DebugTrace;
        if (ImGui.Checkbox("Debug trace", ref trace))
        {
            this.config.DebugTrace = Diagnostics.Enabled = trace;
            this.config.Save();
            Diagnostics.Event("trace enabled");
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"Records what the plugin sees and decides, for troubleshooting.{Environment.NewLine}{Diagnostics.TracePath}");
        }

        var links = this.config.ShowHeaderLinks;
        if (ImGui.Checkbox("Show Support and Discord buttons", ref links))
        {
            this.config.ShowHeaderLinks = links;
            this.config.Save();
        }

        ImGui.Spacing();
        this.DrawHiddenActions();
        ImGui.Separator();
    }

    private void DrawClearButton()
    {
        if (ImGuiComponents.IconButton("clear", FontAwesomeIcon.Trash))
        {
            ImGui.OpenPopup("mitrecap_clear");
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Clear the log");
        }

        if (ImGui.BeginPopup("mitrecap_clear"))
        {
            ImGui.TextUnformatted("Are you sure?");
            if (ImGui.Button("Yes"))
            {
                var duty = this.Log.DutyName;
                this.Log.Clear();
                this.Log.DutyName = duty;
                ImGui.CloseCurrentPopup();
            }

            ImGui.SameLine();
            if (ImGui.Button("No"))
            {
                ImGui.CloseCurrentPopup();
            }

            ImGui.EndPopup();
        }
    }

    private void DrawDutyPicker()
    {
        ImGui.SetNextItemWidth(280 * ImGuiHelpers.GlobalScale);
        if (ImGui.BeginCombo("##duty", DutyLabel(this.Log)))
        {
            for (var i = this.history.Logs.Count - 1; i >= 0; i--)
            {
                var l = this.history.Logs[i];
                if (ImGui.Selectable($"{DutyLabel(l)}##{i}", l == this.Log))
                {
                    this.viewed = l == this.history.Current ? null : l;
                    this.selectedPull = null;
                }
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Duties since you started the game, newest first.\nThe list is emptied when the game closes.");
        }
    }

    private void DrawCopyButton()
    {
        if (ImGuiComponents.IconButton("copy", FontAwesomeIcon.Copy))
        {
            ImGui.SetClipboardText(RecapExport.Build(
                this.Log,
                typeof(RecapWindow).Assembly.GetName().Version?.ToString() ?? "",
                DateTime.Now - this.Log.Started,
                id => this.actions.Get(id).Name,
                p => CooldownTable.For(p, this.Log)));
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Copy the whole duty as readable text, for a bug report.\nPlayer names are replaced by P1, P2 and so on.");
        }
    }

    private void DrawShareButtons()
    {
        using (ImRaii.Disabled(this.linkTask != null))
        {
            if (ImGuiComponents.IconButton("share", FontAwesomeIcon.ShareAlt))
            {
                this.Share();
            }

            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            {
                ImGui.SetTooltip(
                    "Copy a short link to this duty, to open in a browser or import in Mit Recap.\n" +
                    "This uploads an encrypted copy that only people with the link can open. Links expire after 90 days.\n" +
                    "If the upload fails, the full share code is copied instead.");
            }

            ImGui.SameLine();
            if (ImGuiComponents.IconButton("import", FontAwesomeIcon.FileImport))
            {
                this.ImportClipboard();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip("Import a share link or code from your clipboard.");
        }

        ImGui.SameLine();
        if (ImGuiComponents.IconButton("browser", FontAwesomeIcon.ExternalLinkAlt))
        {
            this.OpenInBrowser();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip("Open this duty in your browser.");
        }
    }

    public void Share()
    {
        var code = this.ShareCode();
        this.StartLinkTask(() => ShareClient.Upload(code), link =>
        {
            ImGui.SetClipboardText(link ?? code);
            if (link != null)
            {
                Notify("Short link copied.", NotificationType.Success);
            }
            else
            {
                Notify("Could not make a short link, so the full share code was copied instead.", NotificationType.Warning);
            }
        });
    }

    public void ImportClipboard()
    {
        var text = ImGui.GetClipboardText() ?? "";
        if (ShareLink.KeyFrom(text) is not { } key)
        {
            this.Import(text);
            return;
        }

        this.StartLinkTask(() => ShareClient.Download(key), code =>
        {
            if (code != null)
            {
                this.Import(code);
            }
            else
            {
                Notify("This link could not be opened. It may have expired, so ask for a new one.", NotificationType.Error);
            }
        });
    }

    private void StartLinkTask(Func<Task<string?>> work, Action<string?> done)
    {
        this.linkTask = Task.Run(work);
        this.whenLinkDone = done;
    }

    private void FinishLinkTask()
    {
        if (this.linkTask is not { IsCompleted: true } task || this.whenLinkDone is not { } done)
        {
            return;
        }

        if (task.Exception is { } e)
        {
            Diagnostics.Event($"short link failed: {e.GetBaseException().Message}");
        }

        this.linkTask = null;
        this.whenLinkDone = null;
        done(task.IsCompletedSuccessfully ? task.Result : null);
    }

    private string ShareCode() => RecapShare.Encode(this.Log, ShareGame.Build(this.Log, this.actions));

    private void OpenInBrowser()
    {
        try
        {
            BrowserView.Open(this.ShareCode());
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Error(e, "open in browser");
            Notify("Could not open the browser. Use the share button and paste the code on the site.", NotificationType.Error);
        }
    }

    private void Import(string code)
    {
        if (RecapShare.Decode(code) is not { } log)
        {
            Diagnostics.Event($"import refused: {code.Length} chars on the clipboard");
            Notify("Your clipboard does not hold a share code this version of Mit Recap can read.", NotificationType.Error);
            return;
        }

        this.history.Import(log);
        Diagnostics.Event($"imported {log.DutyName}: {log.Events.Count} events, {log.Players.Count} players");
        this.viewed = log;
        this.selectedPull = null;
        this.SelectedPlayer = 0;
    }

    private void DrawHiddenActions()
    {
        ImGui.TextColored(Theme.Bright, "Hidden actions");
        ImGui.TextColored(Theme.Muted, "Right-click an ability in the table to hide it.");

        if (this.hiddenCount != this.config.HiddenActions.Count)
        {
            this.hiddenCount = this.config.HiddenActions.Count;
            this.hidden = HiddenAction.Group(this.config.HiddenActions, this.actions.Get);
        }

        HiddenAction? unhide = null;
        using (var list = ImRaii.Child("hiddenlist", ImGuiHelpers.ScaledVector2(320, 200)))
        {
            if (list)
            {
                foreach (var action in this.hidden)
                {
                    if (ImGui.SmallButton($"Unhide##{action.Name}"))
                    {
                        unhide = action;
                    }

                    ImGui.SameLine();
                    Ui.InlineIcon(action.Icon);
                    ImGui.TextUnformatted(action.Name);
                }
            }
        }

        if (unhide != null)
        {
            this.config.HiddenActions.ExceptWith(unhide.Ids);
            this.config.Save();
        }

        if (ImGui.Button("Restore defaults"))
        {
            this.config.HiddenActions = [.. Configuration.DefaultHidden];
            this.config.Save();
            this.hiddenCount = -1;
        }
    }

    private void DrawPullList()
    {
        ImGui.TextUnformatted("Pulls");
        ImGui.Spacing();
        if (ImGui.BeginChild("pulls"))
        {
            if (ImGui.Selectable("Whole duty", this.selectedPull == null))
            {
                this.selectedPull = null;
            }

            foreach (var pull in this.Log.Pulls)
            {
                if (ImGui.Selectable($"Pull {pull.Number}  ({RecapText.Clock(pull.Start)})", this.selectedPull == pull.Number))
                {
                    this.selectedPull = pull.Number;
                }
            }
        }

        ImGui.EndChild();
    }
}
