using AethertekUI;
using System.Numerics;
using Coppelia.Models;
using Coppelia.Services;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Windowing;
using Lumina.Excel.Sheets;

namespace Coppelia.Windows;

public sealed class MiniWindow : Window, IDisposable
{
    private readonly AethertekUI.Dalamud.MaterialWindowMotion windowMotion = new();
    private readonly AethertekUI.Dalamud.MaterialWindowLock movementLock = new();
    private bool materialBackdropPending;
    private readonly Plugin plugin;
    private bool qstMiniOpen;

    internal bool IsCloseProtected => plugin.Configuration.OperatingRole != OperatingRole.Off && !qstMiniOpen;

    public MiniWindow(Plugin plugin)
        : base($"{PluginInfo.DisplayName} Mini###CoppeliaMini")
    {
        this.plugin = plugin;
        Size = new Vector2(510f, 650f);
        SizeCondition = ImGuiCond.FirstUseEver;
        SizeConstraints = new WindowSizeConstraints
        {
            MinimumSize = new Vector2(380f, 440f),
            MaximumSize = new Vector2(1000f, 1200f),
        };
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.WindowMaximize, Priority = 0, IconOffset = new(2, 1),
            Click = button => { if (button == ImGuiMouseButton.Left) plugin.OpenMainUi(); },
            ShowTooltip = () => MaterialText.SetTooltip(UiText.T("Main")),
        });
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.Cog, Priority = -10, IconOffset = new(2, 1),
            Click = button => { if (button == ImGuiMouseButton.Left) plugin.OpenConfigUi(); },
            ShowTooltip = () => MaterialText.SetTooltip(UiText.T("Settings")),
        });
        TitleBarButtons.Add(new()
        {
            Icon = FontAwesomeIcon.Eye, Priority = -20, IconOffset = new(2, 1),
            Click = button => { if (button == ImGuiMouseButton.Left) plugin.OpenWatchUi(); },
            ShowTooltip = () => MaterialText.SetTooltip(UiText.T("Watch")),
        });
    }

    public void Dispose()
    {
    }

    public void RefreshDrafts()
    {
    }

    public override void PreOpenCheck()
    {
        // Sample only while drawing; command callbacks must not access native ImGui windows.
        var qstMini = ImGuiP.FindWindowByName("QSTComp Mini###QSTCompMini");
        // The previous frame accounts for either plugin drawing first. Old closed windows do not count.
        qstMiniOpen = !qstMini.IsNull && (qstMini.Active || qstMini.WasActive);

        var protect = IsCloseProtected;
        ShowCloseButton = !protect;
        RespectCloseHotkey = !protect;
        if (protect)
            IsOpen = true;
    }

    public override void PreDraw()
    {
        UiGui.ReserveTitleSpace(this, UiText.F("{0} Mini", PluginInfo.DisplayName), 380);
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
        UiGui.PaintTitleWithImageAndStatus(this,UiText.F("{0} Mini",PluginInfo.DisplayName), status: plugin.TitlebarStatus);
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
        var width = ImGui.GetContentRegionAvail().X;
        CoppeliaUi.ContentPanel("##MiniStatusLayout", root, width, DrawOperationalStatus);
        CoppeliaUi.ContentPanel("##MiniHealingPanel", root, width, DrawHealingContext);
        CoppeliaUi.ContentPanel("##MiniControlsPanel", root, width, () =>
        {
            DrawRoles();
            if (plugin.Configuration.OperatingRole == OperatingRole.StandAlone)
                DrawStandaloneBehavior();
            if (ShouldDrawJoatAttackMode())
                DrawJoatAttackMode();
        });
        CoppeliaUi.ContentPanel("##MiniCompanionPanel", root, width, DrawCompanion);
    }

    private void DrawOperationalStatus()
    {
        using (UiText.Font(UiFontRole.BodyStrong))
            UiGui.TextUnformatted("Operational status");
        var status = plugin.GetOperationalStatus();
        CoppeliaUi.OperationalState(status.PrimaryState, plugin.Configuration.OperatingRole, plugin.LastAutomationBlocker);
        var nextAction = UiText.T("Next action") + " · " + UiText.T(status.NextAction);
        CoppeliaUi.SameLineForWidth(MaterialText.Measure(nextAction).X);
        MaterialText.TextWrapped(nextAction);

        if (plugin.CoppeliaTravelService.HealRiderActive)
            UiGui.TextWrapped(plugin.CoppeliaTravelService.State);
        if (plugin.Configuration.OperatingRole is OperatingRole.Helper or OperatingRole.Newb)
        {
            var pairing = plugin.HealBotPairingService.Snapshot;
            UiGui.TextDisabled(UiText.F("Endpoint: {0}", pairing.Endpoint));
            UiGui.TextWrapped(UiText.F("Provider: {0}", UiText.T(pairing.ProviderState)));
            if (plugin.Configuration.OperatingRole == OperatingRole.Newb && pairing.State is PairingState.Connected or PairingState.Paired)
            {
                UiGui.TextWrapped(UiText.F("Remote healing: {0}", UiText.T(pairing.JoatState)));
                UiGui.TextWrapped(UiText.F("Remote chase: {0}", UiText.T(pairing.TravelState)));
            }
        }
    }

    private void DrawKrangleToggle()
    {
        var configuration = plugin.Configuration;
        var label = configuration.KrangleNames ? "Krangle names: ON" : "Krangle names: OFF";
        if (!UiGui.Button($"{label}##MiniKrangle"))
            return;

        configuration.KrangleNames = !configuration.KrangleNames;
        configuration.Save();
        if (!configuration.KrangleNames)
            KrangleService.ClearCache();
    }

    private void DrawHealingContext()
    {
        CoppeliaUi.SectionHeader("Healing context");
        var assignment = plugin.CoppeliaQstIpcService.GetAssignmentSnapshot();
        var heading = "Watched target";
        var target = "No active helper/quester";
        var hp = "HP unavailable";
        var los = "Target not visible";
        var rescue = "Inactive";
        var rawIdentity = false;
        if (!string.IsNullOrWhiteSpace(assignment.Source))
        {
            heading = assignment.Source == "Newb" ? "Watched Newb" : "Watched Quester";
            target = FormatIdentity(assignment.Name, assignment.WorldId);
            rawIdentity = true;
            var snapshot = plugin.WatchTargetService.EphemeralQstTargetSnapshot;
            hp = snapshot == null ? "Target not visible" : FormatHp(snapshot.CurrentHp, snapshot.MaxHp);
            los = snapshot == null ? "Target not visible" : plugin.HealbotRuntimeService.CurrentTargetLineOfSightState;
            rescue = plugin.CoppeliaTravelService.LineOfSightRescueState;
        }
        else if (plugin.Configuration.OperatingRole == OperatingRole.Newb)
        {
            heading = "Paired Helper";
            var pairing = plugin.HealBotPairingService.Snapshot;
            if (pairing.Identity != "None") { target = FormatIdentity(pairing.Identity); rawIdentity = true; }
            var local = Plugin.ObjectTable.LocalPlayer as ICharacter;
            hp = local == null ? "HP unavailable" : FormatHp(local.CurrentHp, local.MaxHp);
        }
        else if (plugin.Configuration.OperatingRole == OperatingRole.StandAlone && plugin.Configuration.BotMode is BotMode.HealBot or BotMode.Jot)
        {
            var name = plugin.HealbotRuntimeService.CurrentWatchedTargetName;
            target = string.IsNullOrWhiteSpace(name) ? "No active watched target" : FormatIdentity(name);
            rawIdentity = !string.IsNullOrWhiteSpace(name);
            hp = plugin.HealbotRuntimeService.CurrentWatchedTargetHpText;
            los = plugin.HealbotRuntimeService.CurrentTargetLineOfSightState;
            rescue = plugin.CoppeliaTravelService.LineOfSightRescueState;
        }
        var headings = new[] { heading, "HP", "LOS", "Rescue" };
        var widths = new[] { 2f, 1f, 1f, 1f };
        var padding = ImGui.GetStyle().CellPadding.X * 2;
        var available = ImGui.GetContentRegionAvail().X;
        var content = Math.Max(0, available - padding * 4);
        var grow = false;
        for (var column = 0; column < widths.Length; column++)
        {
            widths[column] *= content / 5;
            var minimum = MaterialText.Measure(UiText.T(headings[column])).X + 2 * MaterialTheme.Metrics.Scale;
            grow |= minimum > widths[column];
            widths[column] = Math.Max(widths[column], minimum);
        }
        var tableWidth = grow ? widths.Sum() + padding * 4 + 4 * MaterialTheme.Metrics.Scale : 0;
        if (!ImGui.BeginTable("##MiniHealingContext", 4, ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.BordersInnerV, new Vector2(tableWidth, 0))) return;
        for (var column = 0; column < widths.Length; column++)
            ImGui.TableSetupColumn(headings[column], ImGuiTableColumnFlags.WidthStretch, widths[column]);
        UiGui.TableHeadersRow();
        ImGui.TableNextRow();
        ImGui.TableNextColumn();
        ImGui.PushTextWrapPos(0);
        if (rawIdentity) ImGui.TextUnformatted(target); else UiGui.TextUnformatted(target);
        ImGui.PopTextWrapPos();
        ImGui.TableNextColumn(); CoppeliaUi.StatusText(hp, !hp.Contains("unavailable") && !hp.Contains("not visible"));
        ImGui.TableNextColumn(); UiGui.TextWrapped(los);
        ImGui.TableNextColumn(); UiGui.TextWrapped(rescue);
        ImGui.EndTable();
    }
    private string FormatIdentity(string rawIdentity)
        => plugin.FormatDisplayName(rawIdentity);

    private string FormatIdentity(string name, ushort worldId)
    {
        var worldSheet = Plugin.DataManager.GetExcelSheet<World>();
        var world = worldSheet.TryGetRow(worldId, out var row) && !row.Name.IsEmpty
            ? row.Name.ExtractText()
            : worldId.ToString();
        return FormatIdentity($"{name}@{world}");
    }

    private static string FormatHp(uint currentHp, uint maxHp)
        => maxHp == 0
            ? "HP unavailable"
            : $"{Math.Clamp((int)MathF.Round(currentHp * 100f / maxHp), 0, 100)}%";

    private float RoleHeight => CoppeliaPresentation.Compact ? 26 : 30;

    private void DrawRoles()
    {
        using (UiText.Font(UiFontRole.BodyStrong))
            UiGui.TextUnformatted("Operating role");
        DrawRoleRadio("Off##MiniRole", OperatingRole.Off);
        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("Stand-alone", RoleHeight));
        DrawRoleRadio("Stand-alone##MiniRole", OperatingRole.StandAlone);
        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("Helper", RoleHeight));
        DrawRoleRadio("Helper##MiniRole", OperatingRole.Helper);
        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("Newb", RoleHeight));
        DrawRoleRadio("Newb##MiniRole", OperatingRole.Newb);

        var label = plugin.Configuration.KrangleNames ? "Krangle names: ON" : "Krangle names: OFF";
        CoppeliaUi.RightAlignForWidth(MaterialText.Measure(UiText.T(label)).X + 2 * ImGui.GetStyle().FramePadding.X);
        DrawKrangleToggle();
    }

    private void DrawRoleRadio(string label, OperatingRole role)
    {
        if (UiGui.RadioTile(label, plugin.Configuration.OperatingRole == role, height: RoleHeight))
            plugin.SetOperatingRole(role, printStatus: true);
    }

    private void DrawStandaloneBehavior()
    {
        ImGui.AlignTextToFramePadding();
        UiGui.TextUnformatted("Stand-alone behavior");
        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("HealBot", RoleHeight));
        DrawBehaviorRadio("HealBot##MiniBehavior", BotMode.HealBot);
        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("JOAT", RoleHeight));
        DrawBehaviorRadio("JOAT##MiniBehavior", BotMode.Jot);
        CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth("PowerlevelBot", RoleHeight));
        DrawBehaviorRadio("PowerlevelBot##MiniBehavior", BotMode.PowerlevelBot);
    }

    private void DrawBehaviorRadio(string label, BotMode mode)
    {
        if (UiGui.RadioTile(label, plugin.Configuration.BotMode == mode, height: RoleHeight))
            plugin.SetStandaloneBehavior(mode, printStatus: true);
    }

    private bool ShouldDrawJoatAttackMode()
        => plugin.Configuration.OperatingRole == OperatingRole.Helper ||
           (plugin.Configuration.OperatingRole == OperatingRole.StandAlone &&
            plugin.Configuration.BotMode == BotMode.Jot);

    private void DrawJoatAttackMode()
    {
        CoppeliaUi.SectionHeader("JOAT attack mode");
        var configuration = plugin.Configuration;
        var qstOwned = plugin.CoppeliaQstIpcService.IsJoatAttackModeQstOwned;
        var fullRsrRotation = qstOwned
            ? plugin.CoppeliaQstIpcService.EffectiveJoatFullRsrRotation
            : configuration.JoatFullRsrRotation;

        ImGui.BeginDisabled(qstOwned);
        if (UiGui.RadioButton("DoTs only##MiniJoatAttack", !fullRsrRotation) &&
            configuration.JoatFullRsrRotation)
        {
            configuration.JoatFullRsrRotation = false;
            configuration.Save();
        }
        CoppeliaUi.SameLineFor("Full rotation");
        if (UiGui.RadioButton("Full rotation##MiniJoatAttack", fullRsrRotation) &&
            !configuration.JoatFullRsrRotation)
        {
            configuration.JoatFullRsrRotation = true;
            configuration.Save();
        }
        ImGui.EndDisabled();

        if (qstOwned)
        {
            UiGui.TextDisabled(UiText.F("QST controls the active mode ({0}); the saved local choice resumes after release.", UiText.T(fullRsrRotation ? "Full rotation" : "DoTs only")));
        }

        UiGui.TextDisabled("Full BMR uses native single-target damage, healing and raising while Watch is idle. DoTs only requires RSR.");
    }

    private void DrawCompanion()
    {
        CoppeliaUi.SectionHeader("Companion");
        var configuration = plugin.Configuration;
        var greensCount = plugin.CoppeliaCompanionService.GetGysahlGreensCount();
        var companionLabel = greensCount.HasValue
            ? $"Summon companion chocobo (Gysahl Greens: {greensCount.Value})##MiniCompanionSummon"
            : "Summon companion chocobo (Gysahl Greens: unavailable)##MiniCompanionSummon";
        var summonCompanion = configuration.SummonCompanionChocobo;

        ImGui.BeginDisabled(plugin.CoppeliaCompanionService.IsQstOwned);
        if (UiGui.Checkbox(companionLabel, ref summonCompanion, "Summon companion chocobo"))
        {
            configuration.SummonCompanionChocobo = summonCompanion;
            configuration.Save();
        }
        ImGui.EndDisabled();

        var greens = greensCount.HasValue ? UiText.F("Gysahl Greens (NQ + HQ): {0}", greensCount.Value) : UiText.T("Gysahl Greens (NQ + HQ): unavailable");
        CoppeliaUi.RightAlignForWidth(MaterialText.Measure(greens).X);
        UiGui.TextDisabled(greens);

        if (plugin.CoppeliaCompanionService.IsQstOwned)
        {
            UiGui.TextDisabled(UiText.F("QST controls summoning ({0}); the saved local setting resumes after release.", UiText.T(plugin.CoppeliaCompanionService.QstSummoningEnabled ? "Enabled" : "Disabled")));
        }

        DrawCompanionStanceRadio("Free Stance##MiniCompanionStanceFree", CoppeliaCompanionPolicy.FreeStance, "Free", first: true);
        DrawCompanionStanceRadio("Defender Stance##MiniCompanionStanceDefender", CoppeliaCompanionPolicy.DefenderStance, "Defender");
        DrawCompanionStanceRadio("Attacker Stance##MiniCompanionStanceAttacker", CoppeliaCompanionPolicy.AttackerStance, "Attacker");
        DrawCompanionStanceRadio("Healer Stance##MiniCompanionStanceHealer", CoppeliaCompanionPolicy.HealerStance, "Healer");
        DrawCompanionStanceRadio("Follow##MiniCompanionStanceFollow", CoppeliaCompanionPolicy.FollowStance, "Follow");
    }

    private void DrawCompanionStanceRadio(string label, string stance, string shortCaption, bool first = false)
    {
        var configuration = plugin.Configuration;
        var selectedStance = CoppeliaCompanionPolicy.NormalizeStance(configuration.CompanionStance);
        var caption = UiText.Current.Culture.TwoLetterISOLanguageName == "en" ? shortCaption : label.Split("##", 2)[0];
        if (!first)
            CoppeliaUi.SameLineForWidth(CoppeliaUi.RadioTileWidth(caption, RoleHeight));
        if (!UiGui.RadioTile(label, string.Equals(selectedStance, stance, StringComparison.Ordinal), display: caption, height: RoleHeight))
            return;

        configuration.CompanionStance = stance;
        configuration.Save();
        plugin.CoppeliaCompanionService.ApplySelectedStanceImmediately();
    }
}
