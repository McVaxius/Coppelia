using AethertekUI;
using System.Diagnostics;
using System.Numerics;
using System.Reflection;
using Coppelia.Models;
using Coppelia.Services;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Interface.Windowing;

namespace Coppelia.Windows;

public sealed class MainWindow : Window, IDisposable
{
    private readonly AethertekUI.Dalamud.MaterialWindowMotion windowMotion = new();
    private readonly AethertekUI.Dalamud.MaterialWindowLock movementLock = new();
    private bool materialBackdropPending;
    private readonly Plugin plugin;
    private DateTimeOffset nextWindowPositionSaveUtc = DateTimeOffset.MinValue;
    private Vector2? pendingWindowPosition;
    private Vector2? lastSavedWindowPosition;
    private bool pendingSavedPositionApply;
    private PowerlevelSetupReadiness? powerlevelReadiness;
    private DateTimeOffset nextPowerlevelReadinessUtc = DateTimeOffset.MinValue;
    private JotSetupReadiness? jotReadiness;
    private DateTimeOffset nextJotReadinessUtc = DateTimeOffset.MinValue;

    public MainWindow(Plugin plugin)
        : base($"{PluginInfo.DisplayName}###CoppeliaMain")
    {
        this.plugin = plugin;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(650f, 560f),
            MaximumSize = new Vector2(1400f, 1100f),
        };
        Size = new Vector2(980f, 920f);
        SizeCondition = ImGuiCond.FirstUseEver;
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.Cog, Priority = 0, IconOffset = new(2, 1),
            Click = button => { if (button == ImGuiMouseButton.Left) plugin.ToggleConfigUi(); },
            ShowTooltip = () => MaterialText.SetTooltip(UiText.T("Settings")),
        });
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.WindowMinimize, Priority = -10, IconOffset = new(2, 1),
            Click = button => { if (button == ImGuiMouseButton.Left) plugin.ToggleMiniUi(); },
            ShowTooltip = () => MaterialText.SetTooltip(UiText.T("Mini")),
        });
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.PowerOff, Priority = -20, IconOffset = new(2, 1),
            Click = button => { if (button == ImGuiMouseButton.Left) plugin.SetOperatingRole(OperatingRole.Off, printStatus: true); },
            ShowTooltip = () => ShowRoleTitleTooltip(OperatingRole.Off),
        });
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.User, Priority = -30, IconOffset = new(2, 1),
            Click = button => { if (button == ImGuiMouseButton.Left) plugin.SetOperatingRole(OperatingRole.StandAlone, printStatus: true); },
            ShowTooltip = () => ShowRoleTitleTooltip(OperatingRole.StandAlone),
        });
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.HandsHelping, Priority = -40, IconOffset = new(2, 1),
            Click = button => { if (button == ImGuiMouseButton.Left) plugin.SetOperatingRole(OperatingRole.Helper, printStatus: true); },
            ShowTooltip = () => ShowRoleTitleTooltip(OperatingRole.Helper),
        });
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.UserPlus, Priority = -50, IconOffset = new(2, 1),
            Click = button => { if (button == ImGuiMouseButton.Left) plugin.SetOperatingRole(OperatingRole.Newb, printStatus: true); },
            ShowTooltip = () => ShowRoleTitleTooltip(OperatingRole.Newb),
        });
    }

    public void Dispose()
    {
    }

    public override void PreDraw()
    {
        if (pendingWindowPosition.HasValue)
        {
            Position = pendingWindowPosition.Value;
            PositionCondition = ImGuiCond.Always;
            pendingSavedPositionApply = true;
            pendingWindowPosition = null;
        }
        UiGui.ReserveTitleSpace(this, PluginInfo.DisplayName + " " + typeof(Plugin).Assembly.GetName().Version, 650);
        if (plugin.Configuration.UiStylingEnabled) windowMotion.Prepare(this, reducedMotion: false, roundedCorners: true);
        movementLock.Apply(this, plugin.Configuration.UiWindowsLocked);
        if (CoppeliaPresentation.IsMaterial || plugin.BackgroundRequested)
        {
            ImGui.PushStyleColor(ImGuiCol.WindowBg, Vector4.Zero);
            materialBackdropPending = true;
        }
    }

    public override void PostDraw()
    {
        movementLock.Restore(this);
        if (materialBackdropPending) { ImGui.PopStyleColor(); materialBackdropPending = false; }
        windowMotion.Restore(this);
        UiGui.PaintTitleWithImageAndStatus(this, PluginInfo.DisplayName + " " + typeof(Plugin).Assembly.GetName().Version, status: plugin.TitlebarStatus);
    }

    public override void Draw()
    {
        if (materialBackdropPending) { ImGui.PopStyleColor(); materialBackdropPending = false; }
        plugin.PrepareWindowBackground(WindowName);
        MaterialSkin.Backdrop();
        using var structure = MaterialSkin.StructuralBackgroundStyle();
        windowMotion.DrawChrome();
        using var typography = UiText.FontScale(1.25f);
        var root = ImGuiP.GetCurrentWindow().ID;
        DrawHeader();
        CoppeliaUi.ContentPanel("##HealBotDashboard", root, ImGui.GetContentRegionAvail().X, DrawStatus);
        CoppeliaUi.ContentPanel("##HealBotControls", root, ImGui.GetContentRegionAvail().X, DrawControlStrip);

        var scale = MaterialTheme.Metrics.Scale;
        var width = ImGui.GetContentRegionAvail().X;
        var gap = ImGui.GetStyle().ItemSpacing.X;
        var paired = width >= 650 * scale;
        var targetWidth = paired ? MathF.Floor((width - gap) * .51f) : width;
        ImGui.BeginGroup();
        CoppeliaUi.ContentPanel("##HealBotTargets", root, targetWidth, DrawWatchedTargetsPanel);
        ImGui.EndGroup();
        if (paired)
            ImGui.SameLine();
        CoppeliaUi.ContentPanel("##HealBotDependencies", root, paired ? width - targetWidth - gap : width, DrawDependencyPanel);
        TrackWindowPosition();
        if (pendingSavedPositionApply)
        {
            pendingSavedPositionApply = false;
            Position = null;
            PositionCondition = ImGuiCond.None;
        }
    }
    public void ApplySavedPosition()
    {
        if (plugin.TryGetSavedWindowPosition(false, out var saved))
        {
            pendingWindowPosition = saved.ToVector2();
            return;
        }

        pendingWindowPosition = new Vector2(1f, 1f);
    }

    public void QueueRandomVisibleJump()
    {
        var viewport = ImGui.GetMainViewport();
        var targetPosition = WindowPlacementHelper.BuildRandomVisiblePosition(
            Size ?? new Vector2(980f, 720f),
            viewport.WorkPos,
            viewport.WorkSize);

        pendingWindowPosition = targetPosition;
        plugin.SaveCurrentWindowPosition(settingsWindow: false, targetPosition);
    }

    private void ShowRoleTitleTooltip(OperatingRole role)
    {
        var selected = plugin.Configuration.OperatingRole == role;
        var tooltip = UiText.T(role.GetLabel());
        if (selected)
            tooltip += "\n" + UiText.T("Selected") + (string.IsNullOrWhiteSpace(plugin.LastAutomationBlocker) ? "" : "\n" + UiText.F(plugin.LastAutomationBlocker));
        MaterialText.SetTooltip(tooltip);
    }

    private void DrawHeader()
    {
        var scale = MaterialTheme.Metrics.Scale;
        using var headerSpacing = new MaterialStyleScope();
        headerSpacing.Style(ImGuiStyleVar.ItemSpacing, new Vector2(CoppeliaPresentation.Compact ? 6 : 5, ImGui.GetStyle().ItemSpacing.Y / scale) * scale);
        if (CoppeliaUi.PrimaryButton("Quick Setup##CoppeliaMain")) plugin.OpenQuickSetupUi();
        CoppeliaUi.Tooltip("Run guided Stand-alone, Helper, or Newb setup without changing anything until Finish.");
        CoppeliaUi.SameLineFor("Watch");
        if (UiGui.Button("Watch##CoppeliaMain")) plugin.ToggleWatchUi();
        CoppeliaUi.SameLineFor("Settings");
        if (UiGui.Button("Settings##CoppeliaMain")) plugin.ToggleConfigUi();
        CoppeliaUi.SameLineFor("Mini");
        if (UiGui.Button("Mini##CoppeliaMain")) plugin.ToggleMiniUi();
        CoppeliaUi.SameLineFor("Status to chat");
        if (UiGui.Button("Status to chat##CoppeliaMain")) plugin.PrintStatus(plugin.GetSelectedModeStatus());
        CoppeliaUi.SameLineFor("Ko-fi");
        if (UiGui.Button("Ko-fi##CoppeliaMain"))
            Process.Start(new ProcessStartInfo { FileName = PluginInfo.SupportUrl, UseShellExecute = true });
    }
    private float RoleHeight => CoppeliaPresentation.Compact ? 26 : 32;

    private void DrawControlStrip()
    {
        var configuration = plugin.Configuration;
        ImGui.BeginGroup();
        UiGui.TextUnformatted("Operating role");
        DrawRoleRadio("Off##MainRole", OperatingRole.Off);
        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("Stand-alone", RoleHeight));
        DrawRoleRadio("Stand-alone##MainRole", OperatingRole.StandAlone);
        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("Helper", RoleHeight));
        DrawRoleRadio("Helper##MainRole", OperatingRole.Helper);
        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("Newb", RoleHeight));
        DrawRoleRadio("Newb##MainRole", OperatingRole.Newb);
        ImGui.EndGroup();

        if (configuration.OperatingRole == OperatingRole.StandAlone)
        {
            var modesWidth = new[] { "HealBot", "JOAT", "PowerlevelBot" }.Sum(label => CoppeliaUi.RadioTileWidth(label, RoleHeight));
            CoppeliaUi.SameLineForWidth(modesWidth + 2 * ImGui.GetStyle().ItemSpacing.X);
            ImGui.BeginGroup();
            DrawModeControls(configuration);
            ImGui.EndGroup();
        }

        var style = ImGui.GetStyle();
        var checkChrome = ImGui.GetFrameHeight() + style.ItemInnerSpacing.X;
        var displayWidth = MaterialText.Measure(UiText.T("Krangle names")).X + MaterialText.Measure(UiText.T("DTR bar")).X
            + 2 * checkChrome + style.ItemSpacing.X;
        CoppeliaUi.SameLineForWidth(displayWidth);
        ImGui.BeginGroup();
        UiGui.TextUnformatted(UiText.Current.Culture.TwoLetterISOLanguageName == "en" ? "Display" : "Window appearance");
        var krangle = configuration.KrangleNames;
        if (UiGui.Checkbox("Krangle", ref krangle, "Krangle names"))
        {
            configuration.KrangleNames = krangle;
            configuration.Save();
            if (!krangle) KrangleService.ClearCache();
        }
        CoppeliaUi.SameLineForWidth(MaterialText.Measure(UiText.T("DTR bar")).X + checkChrome);
        var dtr = configuration.DtrBarEnabled;
        if (UiGui.Checkbox("DTR bar", ref dtr))
        {
            configuration.DtrBarEnabled = dtr;
            configuration.Save();
            plugin.UpdateDtrBar();
        }
        ImGui.EndGroup();
        if (MaterialTheme.Current.IsLcars)
            plugin.DrawLcarsQuickPreferences();
    }

    private void DrawStatus()
    {
        var configuration = plugin.Configuration;
        var status = plugin.GetOperationalStatus();
        var columns = ImGui.GetContentRegionAvail().X >= 560 * MaterialTheme.Metrics.Scale ? 3 : 1;
        if (ImGui.BeginTable("##HealBotStatusCards", columns, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.NoSavedSettings))
        {
            ImGui.TableNextColumn();
            DrawStatusValue("Primary state", () => CoppeliaUi.OperationalState(status.PrimaryState, configuration.OperatingRole, plugin.LastAutomationBlocker));
            ImGui.TableNextColumn();
            DrawStatusValue("Next action", () => UiGui.TextWrapped(status.NextAction));
            ImGui.TableNextColumn();
            DrawStatusValue("Active / paired identity", () =>
            {
                if (status.Identity == "None") UiGui.TextUnformatted("None");
                else MaterialText.TextWrapped(status.Identity);
            });
            ImGui.EndTable();
        }

        var powerlevel = configuration.BotMode == BotMode.PowerlevelBot;
        var lastAction = UiText.Action(powerlevel ? plugin.PowerlevelRuntimeService.LastIssuedAction : plugin.HealbotRuntimeService.LastIssuedAction);
        var lastRule = UiText.Status(powerlevel ? plugin.PowerlevelRuntimeService.LastMatchedRule : plugin.HealbotRuntimeService.LastMatchedRule);
        var recent = UiText.T("Last action") + " · " + lastAction + "    " + UiText.T("Last rule") + " · " + lastRule;
        MaterialText.TextWrapped(recent);
        CoppeliaUi.RightAlignForWidth(MaterialText.Measure(UiText.T("Details")).X + 2 * ImGui.GetFrameHeight());
        if (UiGui.TreeNode("Details##MainDiagnostics"))
        {
            ImGui.TreePop();
            DrawDiagnostics(configuration);
        }
    }

    private static void DrawStatusValue(string label, Action draw)
    {
        using (UiText.Font(UiFontRole.Caption))
            UiGui.TextWrapped(label);
        using (UiText.Font(UiFontRole.BodyStrong))
            draw();
    }

    private void DrawDiagnostics(Configuration configuration)
    {
        CoppeliaUi.WrappedHelp("Stand-alone runs HealBot, JOAT, or PowerlevelBot without networking. Helper listens for one authenticated Newb. Newb connects asynchronously and performs no local healing or attacking.");
        CoppeliaUi.WrappedHelp("Manage watched targets only in the Watch window. Ctrl-clearing there removes both active watched targets and saved targets.");
        if (configuration.OperatingRole is OperatingRole.Helper or OperatingRole.Newb)
        {
            var pairing = plugin.HealBotPairingService.Snapshot;
            UiGui.TextDisabled(UiText.F("Endpoint: {0}", pairing.Endpoint));
            UiGui.TextWrapped(UiText.F("Provider: {0}", UiText.T(pairing.ProviderState)));
            UiGui.TextWrapped(UiText.F("Remote healing: {0}", UiText.T(pairing.JoatState)));
            UiGui.TextWrapped(UiText.F("Remote chase: {0}", UiText.T(pairing.TravelState)));
        }
        else if (configuration.BotMode == BotMode.Jot)
        {
            UiGui.TextWrapped(UiText.F("Attacking: {0}", UiText.T(plugin.JotRuntimeService.StatusText)));
            UiGui.TextDisabled(UiText.F("Attack action: {0}", UiText.Action(plugin.JotRuntimeService.LastIssuedAction)));
            UiGui.TextDisabled(UiText.F("Attack target: {0}", UiText.Status(plugin.JotRuntimeService.LastMatchedRule)));
        }
    }
    private void DrawModeControls(Configuration configuration)
    {
        UiGui.TextUnformatted("Stand-alone behavior");

        var healSelected = configuration.BotMode == BotMode.HealBot;
        if (UiGui.RadioTile("HealBot##MainModeHeal", healSelected, height: RoleHeight))
        {
            plugin.SetStandaloneBehavior(BotMode.HealBot, printStatus: true);
            nextPowerlevelReadinessUtc = DateTimeOffset.MinValue;
        }
        if (ImGui.IsItemHovered())
            UiGui.SetTooltip("Casts configured healer actions on watched friendly targets.");

        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("JOAT", RoleHeight));
        var jotSelected = configuration.BotMode == BotMode.Jot;
        if (UiGui.RadioTile("Jacqueline of All Trades (JOAT)##MainModeJot", jotSelected, display: "JOAT", height: RoleHeight))
        {
            plugin.SetStandaloneBehavior(BotMode.Jot, printStatus: true);
            nextJotReadinessUtc = DateTimeOffset.MinValue;
        }
        if (ImGui.IsItemHovered())
            UiGui.SetTooltip("Full BMR uses native single-target damage, healing and raising while Watch is idle. DoTs only requires RSR.");

        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("PowerlevelBot", RoleHeight));
        var powerlevelSelected = configuration.BotMode == BotMode.PowerlevelBot;
        if (UiGui.RadioTile("PowerlevelBot##MainModePowerlevel", powerlevelSelected, height: RoleHeight))
        {
            plugin.SetStandaloneBehavior(BotMode.PowerlevelBot, printStatus: true);
            nextPowerlevelReadinessUtc = DateTimeOffset.MinValue;
        }
        if (ImGui.IsItemHovered())
            UiGui.SetTooltip("Uses BRD/MCH instant ranged single-target actions on enemies already fighting the Fren/local player.");

        if (configuration.BotMode == BotMode.PowerlevelBot)
        {
            var jobs = new[] { PowerlevelJob.None, PowerlevelJob.BRD, PowerlevelJob.MCH };
            var labels = jobs.Select(job => job.GetLabel()).ToArray();
            var selectedIndex = Math.Max(0, Array.IndexOf(jobs, configuration.PowerlevelJob));
            ImGui.SetNextItemWidth(190f * MaterialTheme.Metrics.Scale);
            if (UiGui.Combo("Powerlevel job##Main", ref selectedIndex, labels, labels.Length))
            {
                configuration.PowerlevelJob = jobs[selectedIndex];
                configuration.Save();
                nextPowerlevelReadinessUtc = DateTimeOffset.MinValue;
            }
            if (ImGui.IsItemHovered())
                UiGui.SetTooltip("PowerlevelBot never changes gearsets; your current job must match this selection.");
        }
    }

    private void DrawRoleRadio(string label, OperatingRole role)
    {
        if (UiGui.RadioTile(label, plugin.Configuration.OperatingRole == role, height: RoleHeight))
            plugin.SetOperatingRole(role, printStatus: true);
    }

    private void DrawDependencyPanel()
    {
        using (UiText.Font(UiFontRole.BodyStrong))
            UiGui.TextUnformatted("Dependency readiness");
        if (plugin.Configuration.OperatingRole is OperatingRole.Helper or OperatingRole.Newb)
        {
            var pairing = plugin.HealBotPairingService.Snapshot;
            UiGui.TextWrapped(UiText.F($"Provider: {pairing.ProviderState}"));
            UiGui.TextWrapped(UiText.F($"JOAT: {pairing.JoatState}"));
            UiGui.TextWrapped(UiText.F($"Travel: {pairing.TravelState}"));
            if (!string.IsNullOrWhiteSpace(pairing.Blocker))
                CoppeliaUi.StatusText(pairing.Blocker, ready: false);
            CoppeliaUi.WrappedHelp("Traffic is authenticated but not encrypted; names and coordinates remain visible on the network.");
            return;
        }

        if (plugin.Configuration.BotMode == BotMode.PowerlevelBot)
        {
            DrawPowerlevelReadiness();
            return;
        }

        var snapshot = plugin.DependencyService.Current;
        DrawDependencyLine("FrenRider", snapshot.FrenRiderLoaded);
        DrawDependencyLine("vnavmesh", snapshot.VNavmeshLoaded);
        DrawDependencyLine("BMR or VBM", snapshot.HasBossModProvider);
        DrawDependencyLine(plugin.HealbotRuntimeService.RotationProviderName,
            plugin.HealbotRuntimeService.IsRotationProviderLoaded, required: plugin.Configuration.BotMode == BotMode.Jot);

        var healerReady = plugin.HealbotRuntimeService.IsSupportedLocalJob(out var profile, out var reason);
        DrawReadiness(
            "Supported healer",
            healerReady,
            profile == null ? "Ready" : $"{profile.JobDisplayName} equipped",
            reason);

        if (!snapshot.IsHealbotReady)
            CoppeliaUi.StatusText(plugin.DependencyService.BuildMissingDependencyMessage(), ready: false);

        var details = UiText.Current.Culture.TwoLetterISOLanguageName == "en" ? "Rotation and restoration details" : "Details";
        if (UiGui.TreeNode(details + "###MainRotationReadiness"))
        {
            CoppeliaUi.WrappedHelp(plugin.Configuration.BotMode == BotMode.Jot
                ? "Full BMR uses native single-target damage, healing and raising while Watch is idle. DoTs only requires RSR."
                : "RSR isolation and exact session restoration are used when RSR is loaded; HealBot healing still executes directly.");
            ImGui.TreePop();
        }
        if (plugin.Configuration.BotMode == BotMode.Jot)
            DrawJotReadiness();
    }

    private void DrawWatchedTargetsPanel()
    {
        using (UiText.Font(UiFontRole.BodyStrong))
            UiGui.TextUnformatted("Watched targets");
        CoppeliaUi.RightAlignForWidth(MaterialText.Measure(UiText.T("Open watch window")).X + 2 * ImGui.GetStyle().FramePadding.X);
        if (UiGui.Button("Open watch window##CoppeliaMain"))
            plugin.OpenWatchUi();

        var activeTargets = plugin.WatchTargetService.ActiveTargets.ToArray();
        var retainedTargetCount = plugin.WatchTargetService.RetainedTargets.Count;
        var liveCandidateCount = plugin.WatchTargetService.RuntimeCandidates.Count;
        if (plugin.Configuration.OperatingRole == OperatingRole.Newb)
        {
            UiGui.TextDisabled("Newb performs no local healing or attacking and leaves the Stand-alone watch list unchanged.");
            return;
        }

        if (plugin.Configuration.OperatingRole == OperatingRole.StandAlone &&
            plugin.Configuration.BotMode == BotMode.PowerlevelBot)
        {
            UiGui.TextDisabled("PowerlevelBot ignores the HealBot watched-target list and uses FrenRider's configured Fren as the leader.");
            UiGui.TextDisabled(UiText.F($"Selected job: {plugin.Configuration.PowerlevelJob.GetLabel()}"));
            CoppeliaUi.WrappedHelp("Only damaged enemies already targeting the configured visible Fren or the local player are eligible.");
            return;
        }

        if (plugin.Configuration.BotMode == BotMode.Jot &&
            !plugin.WatchTargetService.HasEphemeralQstTarget)
            CoppeliaUi.WrappedHelp("JOAT does not auto-add FrenRider's Fren. Select that Fren explicitly in Watch when it is the low-level target that healing must protect.");

        if (plugin.WatchTargetService.HasEphemeralQstTarget)
        {
            var remoteState = plugin.WatchTargetService.IsEphemeralQstTargetVisible
                ? "Visible - native HealBot target"
                : "Selected - remote";
            UiGui.TextDisabled(UiText.F($"Active: 1/{WatchTargetService.MaxTrackedTargets} | Live: {(plugin.WatchTargetService.IsEphemeralQstTargetVisible ? 1 : 0)} | Saved: unchanged"));
            DrawLocalHealer();
            UiGui.BulletText(UiText.F($"{plugin.FormatDisplayName(plugin.WatchTargetService.EphemeralQstTargetName)} [{plugin.WatchTargetService.EphemeralAssignmentLabel}] - {remoteState}"));
            CoppeliaUi.WrappedHelp("The active QST or Newb session exclusively owns this in-memory target. Saved watched targets are unchanged and resume after release.");
            return;
        }

        var savedText = plugin.Configuration.SaveHealTargets
            ? plugin.WatchTargetService.SavedTargetCount.ToString(UiText.Current.Culture)
            : "Off";
        UiGui.TextDisabled(UiText.F($"Active: {activeTargets.Length}/{WatchTargetService.MaxTrackedTargets} | Live: {liveCandidateCount} | Saved: {savedText}"));
        DrawLocalHealer();

        if (activeTargets.Length == 0)
        {
            UiGui.TextDisabled("No watched targets selected yet.");
            return;
        }

        if (ImGui.BeginTable("##MainWatchedPreview", 3, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.RowBg | ImGuiTableFlags.NoSavedSettings))
        {
            ImGui.TableSetupColumn("Name", ImGuiTableColumnFlags.WidthStretch, 1.8f);
            ImGui.TableSetupColumn("Job", ImGuiTableColumnFlags.WidthStretch, .55f);
            ImGui.TableSetupColumn("HP", ImGuiTableColumnFlags.WidthStretch, 1);
            UiGui.TableHeadersRow();
            foreach (var target in activeTargets.Take(6))
            {
                ImGui.TableNextRow();
                ImGui.TableNextColumn();
                MaterialText.TextWrapped(plugin.FormatDisplayName(target.Name));
                ImGui.TableNextColumn();
                MaterialText.Text(target.JobLabel);
                ImGui.TableNextColumn();
                UiGui.TextWrapped(BuildStateLabel(target));
            }
            ImGui.EndTable();
        }

        if (activeTargets.Length > 6)
            UiGui.TextDisabled(UiText.F($"...and {activeTargets.Length - 6} more watched targets."));

        if (retainedTargetCount > 0)
            UiGui.TextColored(new Vector4(0.95f, 0.78f, 0.42f, 1.0f), UiText.F($"{retainedTargetCount} retained/saved target(s) are hidden or absent. Open the watch window to manage them."));
    }

    private void DrawLocalHealer()
    {
        if (!plugin.HealbotRuntimeService.IsSupportedLocalJob(out var profile, out var reason))
            UiGui.TextDisabled(reason);
        else
            UiGui.TextDisabled(UiText.F($"Local healer: {profile!.JobDisplayName} ({profile.JobAbbreviation})"));
    }

    private static string BuildStateLabel(ResolvedWatchTarget target)
    {
        if (target.IsMissingFromObjectTable)
            return "Retained - absent";

        if (target.IsHiddenByFilters)
            return "Hidden by filters";

        if (target.IsDead)
            return "Dead";

        return UiText.F("{0}%", target.HpPercent);
    }

    private void DrawDependencyLine(string label, bool available, bool required = true)
    {
        DrawReadiness(label, available, "Loaded", required ? "Missing" : "Missing (optional)", !required);
    }

    private static void DrawReadiness(string label, bool ready, string readyText, string blockedText, bool optional = false)
    {
        var state = UiText.T(ready ? readyText : blockedText);
        UiGui.TextWrapped(label);
        CoppeliaUi.RightAlignForWidth(MaterialText.Measure(state).X);
        UiGui.TextColored(ready ? CoppeliaUi.Ready : optional ? CoppeliaUi.Warning : CoppeliaUi.Blocked, state);
    }

    private void DrawPowerlevelReadiness()
    {
        if (DateTimeOffset.UtcNow >= nextPowerlevelReadinessUtc)
        {
            nextPowerlevelReadinessUtc = DateTimeOffset.UtcNow.AddSeconds(2);
            powerlevelReadiness = plugin.PowerlevelRuntimeService.GetSetupReadiness(plugin.Configuration.PowerlevelJob);
        }

        if (powerlevelReadiness == null)
        {
            UiGui.TextDisabled("Powerlevel readiness has not been checked yet.");
            return;
        }

        var readiness = powerlevelReadiness;
        CoppeliaUi.StatusLine("Selected job", readiness.SelectedJobSupported, readiness.SelectedJob.GetLabel(), "Select BRD or MCH");
        CoppeliaUi.StatusLine("Job unlocked", readiness.SelectedJobUnlocked, "Unlocked", "Not unlocked");
        CoppeliaUi.StatusLine("Job equipped", readiness.CurrentJobMatches, "Equipped", $"Current job ID {readiness.CurrentJobId} does not match");
        CoppeliaUi.StatusLine(
            "FrenRider IPC",
            readiness.FrenRiderIpcAvailable && readiness.FrenRiderCompatible,
            "Available and compatible",
            readiness.FrenRiderIpcAvailable ? "Incompatible" : "Unavailable");
        CoppeliaUi.StatusLine("FrenRider", readiness.FrenRiderEnabled, "Enabled", "Disabled");
        CoppeliaUi.StatusLine("Configured Fren", readiness.FrenConfigured, "Configured", "Not configured");
        CoppeliaUi.StatusLine("Fren visibility", readiness.FrenVisible, "Visible", "Not visible");
        CoppeliaUi.StatusLine("Companion chocobo", readiness.CompanionClear, "Dismissed", "Active - dismiss it");
        CoppeliaUi.StatusText(readiness.Reason, readiness.Ready);
    }

    private void DrawJotReadiness()
    {
        if (DateTimeOffset.UtcNow >= nextJotReadinessUtc)
        {
            nextJotReadinessUtc = DateTimeOffset.UtcNow.AddSeconds(2);
            jotReadiness = plugin.JotRuntimeService.GetSetupReadiness();
        }

        if (jotReadiness == null)
        {
            UiGui.TextDisabled("JOAT readiness has not been checked yet.");
            return;
        }

        var readiness = jotReadiness;
        CoppeliaUi.StatusLine("JOAT healer action matrix", readiness.HealerConfigurationEnabled, "Enabled", "Disabled");
        CoppeliaUi.StatusLine("JOAT watched targets", readiness.WatchedTargetsAvailable, "Selected", "None selected");
        CoppeliaUi.StatusLine("Healing configuration", readiness.HealingReady, "Ready", readiness.HealingReason);
        CoppeliaUi.StatusLine(plugin.HealbotRuntimeService.RotationProviderName, readiness.RotationProviderLoaded, "Loaded", "Missing");
        CoppeliaUi.StatusLine("Rotation control", readiness.RotationProviderControlReady, "Ready", "Not acquired");
        CoppeliaUi.StatusLine(
            "FrenRider attack IPC",
            readiness.FrenRiderIpcAvailable && readiness.FrenRiderCompatible,
            "Available and compatible",
            readiness.FrenRiderIpcAvailable ? "Incompatible" : "Unavailable");
        CoppeliaUi.StatusLine("FrenRider attack source", readiness.FrenRiderEnabled && readiness.FrenConfigured && readiness.FrenVisible, "Enabled, configured, and visible", readiness.AttackingReason);
        CoppeliaUi.StatusText(readiness.AttackingReason, readiness.AttackingReady);
    }

    private void TrackWindowPosition()
    {
        if (!IsOpen)
            return;

        var currentPosition = ImGui.GetWindowPos();
        if (DateTimeOffset.UtcNow < nextWindowPositionSaveUtc)
            return;

        if (lastSavedWindowPosition.HasValue &&
            Vector2.DistanceSquared(lastSavedWindowPosition.Value, currentPosition) < 0.25f)
        {
            return;
        }

        lastSavedWindowPosition = currentPosition;
        nextWindowPositionSaveUtc = DateTimeOffset.UtcNow.AddMilliseconds(500);
        plugin.SaveCurrentWindowPosition(settingsWindow: false, currentPosition);
    }
}
