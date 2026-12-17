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
    private const string NothingYet = "\nNothing is recorded yet.";
    private const uint Everyone = 0;
    private static readonly Vector2 DefaultSize = new(800, 350);
    private static readonly Vector2 MinimumSize = new(560, 240);
    private static readonly WindowSizeConstraints Resizable = new() { MinimumSize = MinimumSize, MaximumSize = new Vector2(float.MaxValue) };

    private readonly History history;
    private readonly Configuration config;
    private readonly SavedDuties saved;
    private readonly ActionCache actions;
    private readonly RecapTable table;

    private RecapLog? viewed;
    private int? selectedPull;
    private uint selectedPlayer;
    private bool showSettings;
    private bool collapsed;
    private bool restoreSize;
    private Vector2 expandedSize = DefaultSize;
    private Task? linkTask;
    private Action? whenLinkDone;
    private List<HiddenAction> hidden = [];
    private int hiddenCount = -1;

    public RecapWindow(History history, Configuration config, SavedDuties saved, ActionCache actions)
        : base("Mit Recap###MitRecap", Theme.CardFlags & ~ImGuiWindowFlags.AlwaysAutoResize)
    {
        this.history = history;
        this.config = config;
        this.saved = saved;
        this.actions = actions;
        this.table = new RecapTable(config, this.actions);
        this.Size = DefaultSize;
        this.SizeCondition = ImGuiCond.FirstUseEver;
        this.SizeConstraints = Resizable;
    }

    private RecapLog Log => this.viewed ?? this.history.Current;

    private bool Empty => this.Log.Events.Count == 0;

    public void ToggleSettings() => this.showSettings = !this.showSettings;

    public void ShowCurrent(uint playerId)
    {
        this.viewed = null;
        this.selectedPlayer = playerId;
        this.IsOpen = true;
    }

    public void ToggleCollapsed() => this.collapsed = !this.collapsed;

    // Runs while the window is hidden too, so a link finishing after the window was closed is still copied right away.
    public override void PreOpenCheck() => this.FinishLinkTask();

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

        if (ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left) && ImGui.IsWindowHovered() && !ImGui.IsAnyItemHovered()
            && ImGui.GetMousePos().Y < ImGui.GetCursorScreenPos().Y)
        {
            this.ToggleCollapsed();
        }

        if (this.collapsed)
        {
            return;
        }

        // On the frame the header is double-clicked open, the window is still one row tall.
        if (!this.restoreSize)
        {
            this.expandedSize = ImGui.GetWindowSize() / ImGuiHelpers.GlobalScale;
        }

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

        if (this.selectedPlayer != Everyone && this.Log.Player(this.selectedPlayer) == null)
        {
            this.selectedPlayer = Everyone;
        }

        this.DrawToolbar();
        ImGui.Separator();

        ImGui.Columns(2);
        ImGui.SetColumnWidth(0, 160 * ImGuiHelpers.GlobalScale);
        this.DrawPullList();
        ImGui.NextColumn();
        this.table.Draw(new RecapTable.View(this.Log, this.selectedPlayer, this.selectedPull));
        ImGui.Columns(1);
    }

    private static string DutyLabel(RecapLog l)
    {
        if (l.Started == default)
        {
            return "waiting for a duty";
        }

        var when = l.Started.Date == DateTime.Today ? $"{l.Started:HH:mm}" : $"{l.Started:MMM d  HH:mm}";
        return $"{when}  {(l.DutyName.Length > 0 ? l.DutyName : "Duty")}{(l.Recording ? " (recording)" : "")}{(l.Imported ? " (imported)" : "")}";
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
        if (ImGui.BeginCombo("##player", this.selectedPlayer == Everyone ? "Everyone" : this.PlayerLabel(this.selectedPlayer)))
        {
            if (ImGui.Selectable("Everyone", this.selectedPlayer == Everyone))
            {
                this.selectedPlayer = Everyone;
            }

            foreach (var p in this.Log.Players)
            {
                if (p.JobId > 0)
                {
                    Ui.InlineIcon(RecapText.JobIcon(p.JobId));
                }

                ImGui.PushStyleColor(ImGuiCol.Text, Ui.RoleColor(p.Role));
                if (ImGui.Selectable($"{this.PlayerLabel(p.Id)}##{p.Id}", p.Id == this.selectedPlayer))
                {
                    this.selectedPlayer = p.Id;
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

        this.DrawForgetButton();
        ImGui.Spacing();
        this.DrawHiddenActions();
        ImGui.Separator();
    }

    private void DrawForgetButton()
    {
        if (ImGui.Button("Forget saved duties"))
        {
            ImGui.OpenPopup("mitrecap_forget");
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip(
                $"Mit Recap keeps your last {DutyStore.MaxDuties} duties on this PC, character names included.{Environment.NewLine}" +
                "They only leave it when you share one or open it in a browser. This deletes them all.");
        }

        if (Confirmed("mitrecap_forget", "Delete every saved duty?"))
        {
            this.saved.ForgetAll();
            this.View(null);
        }
    }

    private void DrawClearButton()
    {
        using (ImRaii.Disabled(this.viewed == null && this.Empty))
        {
            if (ImGuiComponents.IconButton("clear", FontAwesomeIcon.Trash))
            {
                ImGui.OpenPopup("mitrecap_clear");
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(this.viewed != null ? "Delete this duty" : "Clear the log");
        }

        if (!Confirmed("mitrecap_clear", "Are you sure?"))
        {
            return;
        }

        if (this.viewed is { } old)
        {
            this.saved.Delete(old);
            this.View(null);
        }
        else
        {
            this.saved.Delete(this.Log);
            var duty = this.Log.DutyName;
            this.Log.Clear();
            this.Log.DutyName = duty;
        }
    }

    private static bool Confirmed(string popupId, string question)
    {
        using var popup = ImRaii.Popup(popupId);
        if (!popup)
        {
            return false;
        }

        ImGui.TextUnformatted(question);
        var yes = ImGui.Button("Yes");
        ImGui.SameLine();
        if (ImGui.Button("No") || yes)
        {
            ImGui.CloseCurrentPopup();
        }

        return yes;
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
                    this.View(l == this.history.Current ? null : l);
                }
            }

            ImGui.EndCombo();
        }

        if (ImGui.IsItemHovered())
        {
            ImGui.SetTooltip($"Your last {DutyStore.MaxDuties} duties, newest first. They are kept on this PC between game sessions.");
        }
    }

    private void DrawCopyButton()
    {
        using (ImRaii.Disabled(this.Empty))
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
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip("Copy the whole duty as readable text, for a bug report.\nPlayer names are replaced by P1, P2 and so on." + (this.Empty ? NothingYet : ""));
        }
    }

    private void DrawShareButtons()
    {
        var busy = this.linkTask != null;
        var empty = this.Empty;

        using (ImRaii.Disabled(busy || empty))
        {
            if (ImGuiComponents.IconButton("share", FontAwesomeIcon.ShareAlt))
            {
                this.Share();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip(
                "Copy a short link to this duty, to open in a browser or import in Mit Recap.\n" +
                "This uploads an encrypted copy that only people with the link can open. Links expire after 90 days.\n" +
                "If the upload fails, the full share code is copied instead." + (empty ? NothingYet : ""));
        }

        ImGui.SameLine();
        using (ImRaii.Disabled(busy))
        {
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
        using (ImRaii.Disabled(busy || empty))
        {
            if (ImGuiComponents.IconButton("browser", FontAwesomeIcon.ExternalLinkAlt))
            {
                this.OpenInBrowser();
            }
        }

        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
        {
            ImGui.SetTooltip("Open this duty in your browser, with a short link you can share from the address bar.\nThis uploads an encrypted copy, like Share." + (empty ? NothingYet : ""));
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
        var key = ShareLink.KeyFrom(text);

        this.StartLinkTask(
            async () => key == null ? RecapShare.Decode(text) : await ShareClient.Download(key) is { } code ? RecapShare.Decode(code) : null,
            log =>
            {
                if (log != null)
                {
                    this.ShowImported(log);
                    return;
                }

                Diagnostics.Event($"import refused: {text.Length} chars on the clipboard, link {key != null}");
                Notify(
                    key != null
                        ? "This link could not be opened. It may have expired, so ask for a new one."
                        : "Your clipboard does not hold a share code this version of Mit Recap can read.",
                    NotificationType.Error);
            });
    }

    private void StartLinkTask<T>(Func<Task<T?>> work, Action<T?> done)
        where T : class
    {
        var task = Task.Run(work);
        this.linkTask = task;
        this.whenLinkDone = () => done(task.IsCompletedSuccessfully ? task.Result : null);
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
        done();
    }

    private string ShareCode() => RecapShare.Encode(this.Log, ShareGame.Build(this.Log, this.actions));

    private void OpenInBrowser()
    {
        var code = this.ShareCode();
        this.StartLinkTask(() => ShareClient.Upload(code), link =>
        {
            if (link != null)
            {
                Dalamud.Utility.Util.OpenLink(link);
            }
            else
            {
                OpenFullCode(code);
            }
        });
    }

    private static void OpenFullCode(string code)
    {
        try
        {
            BrowserView.Open(code);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Diagnostics.Error(e, "open in browser");
            Notify("Could not open the browser. Use the share button and paste the code on the site.", NotificationType.Error);
        }
    }

    private void ShowImported(RecapLog log)
    {
        this.history.Import(log);
        Diagnostics.Event($"imported {log.DutyName}: {log.Events.Count} events, {log.Players.Count} players");
        this.View(log);
        this.selectedPlayer = Everyone;
    }

    private void View(RecapLog? log)
    {
        this.viewed = log;
        this.selectedPull = null;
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
        using var list = ImRaii.Child("pulls", Vector2.Zero);
        if (!list)
        {
            return;
        }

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
}
