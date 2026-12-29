#if !GRATIS_PREVIEW
using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.IoC;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Gratis.Compat.CommandManager;
using Gratis.Compat.Extensions;
using Gratis.Rendering;
using Lumina.Excel.Sheets;

namespace Gratis.Controllers;

internal enum AethernetGamepadStatus { Waiting, Ready, Unavailable }

public sealed unsafe class AethernetGame : IAethernetSource, IAethernetTravel, IDisposable {
    public const string AddonName = "TelepotTown";
    private readonly Func<bool> enabled, canPresent;
    private readonly Func<long, AethernetGamepadStatus> gamepadStatus;
    private readonly global::System.Action releaseGamepad;
    private readonly Func<IEnumerable<PlaceEntry>> places;
    private readonly AethernetMirrorState state = new();
    private readonly HousingAethernetList housing = new();
    private readonly CommandHandler resetCommand, diagnosticsCommand;
    [PluginService] private IChatGui ChatGui { get; set; } = null!;
    [PluginService] private ITargetManager TargetManager { get; set; } = null!;
    private nint liveAddon, shiftedAddon, blockedGamepadAddon;
    private long opening;
    private bool disposed, nativeWasVisible, padClosing;
    private int misses;
    private long flagsOpening = -1;
    private long closeRequestedAt;
    private const long CloseGraceMs = 500;
    private readonly HashSet<string> traced = [];
    private readonly Queue<string> lifecycleTrace = new(8);
    private HousingAethernetList.Origin housingOrigin;
    private HousingAethernetSelection? housingSelection;
    private AethernetEntry? housingScrolled;
    private void Trace(string message) {
        if (traced.Add(message)) Service.Log.Information($"[Gratis aethernet] opening {opening}: {message}");
    }
    public bool Open => state.Open;
    public AethernetSnapshot? Snapshot => state.Snapshot;
    public string Reason => state.Reason;
    public long Opening => opening;
    internal bool GamepadInputSuspended => IsNativeGamepadSuppressed(Live());
    private static double Now => Environment.TickCount64 / 1000d;
    private static bool BetweenAreas => Service.Condition[ConditionFlag.BetweenAreas]
        || Service.Condition[ConditionFlag.BetweenAreas51];
    internal static bool GamepadMode => UIModule.Instance() is var module && module != null && module->IsPadModeEnabled();
    private bool Enabled => !disposed && enabled() && System.SystemConfig.IsGratis && Service.ClientState.IsLoggedIn;
    private static bool CosmicTerritory => CosmicAethernetList.IsKnownTerritory(Service.ClientState.TerritoryType);

    internal AethernetGame(Func<bool> enabled, Func<bool> canPresent, Func<IEnumerable<PlaceEntry>> places,
        Func<long, AethernetGamepadStatus> gamepadStatus, global::System.Action releaseGamepad) {
        this.enabled = enabled ?? throw new ArgumentNullException(nameof(enabled));
        this.canPresent = canPresent ?? throw new ArgumentNullException(nameof(canPresent));
        this.places = places ?? throw new ArgumentNullException(nameof(places));
        this.gamepadStatus = gamepadStatus;
        this.releaseGamepad = releaseGamepad;
        Service.PluginInterface.Inject(this);
        resetCommand = new CommandHandler {
            ActivationPath = "/aethernet/reset", Delegate = _ => Restore(),
        };
        diagnosticsCommand = new CommandHandler {
            ActivationPath = "/aethernet", Hidden = true, Delegate = _ => PrintDiagnostics(),
        };
        System.CommandManager.RegisterCommand(resetCommand);
        System.CommandManager.RegisterCommand(diagnosticsCommand);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreSetup, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreShow, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreClose, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostClose, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreHide, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostHide, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostDraw, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, AddonName, OnLifecycle);
        Service.Framework.Update += Update;
    }

    private static AddonTeleportTown* Native() => Service.GameGui.GetAddonByName<AddonTeleportTown>(AddonName);
    private static uint NativeOwnerId() {
        var agent = AgentTelepotTown.Instance();
        return agent != null ? agent->AddonId : 0;
    }

    private static bool RootOffscreen(AddonTeleportTown* addon) => addon->RootNode != null
        && addon->RootNode->X < -9000 && addon->RootNode->Y < -9000;

    private void RecordLifecycle(string step, AddonTeleportTown* addon) {
        var item = step + " " + NativeEvidence(addon);
        if (lifecycleTrace.Count != 0 && lifecycleTrace.Last() == item) return;
        if (lifecycleTrace.Count == 8) lifecycleTrace.Dequeue();
        lifecycleTrace.Enqueue(item);
    }

    private static string NativeEvidence(AddonTeleportTown* addon) {
        if (addon == null) return $"none owner={NativeOwnerId()}";
        var position = addon->RootNode == null ? "missing" : RootOffscreen(addon) ? "off" : "on";
        var alpha = addon->RootNode == null ? 0 : addon->RootNode->Color.A;
        return $"{addon->Id}/{NativeOwnerId()} {(addon->IsVisible ? "shown" : "hidden")}/{alpha}/{position}";
    }

    private void PrintDiagnostics() {
        if (disposed) return;
        if (!Service.Framework.IsInFrameworkUpdateThread) {
            _ = Service.Framework.RunOnFrameworkThread(PrintDiagnostics);
            return;
        }
        var area = Service.GameGui.GetAddonByName<AtkUnitBase>("AreaMap");
        var select = Service.GameGui.GetAddonByName<AtkUnitBase>("SelectString");
        ChatGui.Print($"[Gratis] Aethernet trace 2 opening={opening} mirror={Open} closing={state.SuppressingClose} "
            + $"TelepotTown={NativeEvidence(Native())} AreaMap={area != null && area->IsVisible} "
            + $"SelectString={select != null && select->IsVisible}");
        if (lifecycleTrace.Count != 0) ChatGui.Print("[Gratis] " + string.Join(" | ", lifecycleTrace));
        if (!CosmicTerritory || !Service.ClientState.IsLoggedIn || BetweenAreas) return;
        try {
            foreach (var line in CosmicAethernetList.Diagnose(ReadCosmicProbe)) ChatGui.Print("[Gratis] " + line);
            var confirmation = Service.GameGui.GetAddonByName<AtkUnitBase>("SelectYesno");
            ChatGui.Print($"[Gratis] Cosmic SelectYesno={confirmation != null && confirmation->IsVisible}");
        }
        catch (Exception error) {
            Service.Log.Debug(error, "Cosmic Aethernet diagnostics unavailable");
            ChatGui.Print($"[Gratis] {CosmicAethernetList.NativeControls}");
        }
    }

    private CosmicAethernetList.Probe ReadCosmicProbe() {
        var target = TargetManager.Target;
        var source = target?.ObjectKind == ObjectKind.EventObj ? target.BaseId : 0;
        return new((nint)Live(), opening, source);
    }

    private AddonTeleportTown* Live() {
        if (liveAddon == 0) return null;
        var addon = Native();
        return (nint)addon == liveAddon ? addon : null;
    }

    private static AgentTelepotTownData* NativeData(AddonTeleportTown* addon) {
        var agent = AgentTelepotTown.Instance();
        return agent != null && agent->AddonId == addon->Id ? agent->Data : null;
    }

    private void BeginOpening(AddonTeleportTown* addon) {
        RestorePosition(Live());
        releaseGamepad();
        state.FinalizeNative();
        liveAddon = (nint)addon;
        housingOrigin = default;
        housingSelection = null;
        housingScrolled = null;
        nativeWasVisible = addon->IsVisible;
        padClosing = false;
        misses = 0;
        closeRequestedAt = 0;
        traced.Clear();
        opening++;
        state.Show();
    }

    private void FinishClosing(AddonTeleportTown* addon) {
        RestorePosition(addon);
        releaseGamepad();
        state.FinalizeNative();
        housingOrigin = default;
        housingSelection = null;
        housingScrolled = null;
        nativeWasVisible = padClosing = false;
        closeRequestedAt = 0;
        misses = 0;
    }

    private void OnLifecycle(AddonEvent type, AddonArgs args) {
        if (disposed) return;
        var addon = (AddonTeleportTown*)args.Addon.Address;
        try {
            if (type == AddonEvent.PreSetup) {
                if (addon != null && (nint)addon == liveAddon)
                    FinishClosing(addon);
                return;
            }
            if (type == AddonEvent.PostSetup) {
                if (addon == null || addon != Native()) {
                    Service.Log.Information($"[Gratis aethernet] PostSetup ignored: addon {(nint)addon:X} native {(nint)Native():X}");
                    return;
                }
                lifecycleTrace.Clear();
                BeginOpening(addon);
                Trace("PostSetup observed");
                RecordLifecycle("setup", addon);
            }
            if (liveAddon == 0 || (nint)addon != liveAddon) return;
            if (type == AddonEvent.PreFinalize) {
                RecordLifecycle("finalize", addon);
                FinishClosing(addon);
                liveAddon = 0;
                return;
            }
            if (type is AddonEvent.PreHide or AddonEvent.PreClose) {
                RecordLifecycle(type == AddonEvent.PreHide ? "hide" : "close", addon);
                if (!state.Released && (state.Open || shiftedAddon == (nint)addon)) {
                    closeRequestedAt = Environment.TickCount64;
                    Apply(state.Close("Aethernet window is closing", shiftedAddon == (nint)addon), addon);
                }
                releaseGamepad();
                return;
            }
            if (type is AddonEvent.PostHide or AddonEvent.PostClose) {
                RecordLifecycle(type == AddonEvent.PostHide ? "hidden" : "closed", addon);
                if (!addon->IsVisible)
                    FinishClosing(addon);
                else if (state.SuppressingClose)
                    Apply(AethernetMirrorAction.PushOffscreen, addon);
                return;
            }
            if (type == AddonEvent.PostDraw) {
                if (state.SuppressingClose && !padClosing && !RootOffscreen(addon)) RecordLifecycle("draw reset", addon);
                return;
            }
            if (type == AddonEvent.PreShow) {
                RecordLifecycle("show", addon);
                if (!state.NativeOpen || nativeWasVisible && !addon->IsVisible)
                    BeginOpening(addon);
            }
            Refresh(addon, type == AddonEvent.PreDraw);
        }
        catch (Exception error) { Fail(error); }
    }

    private void Update(IFramework framework) {
        if (disposed || liveAddon == 0) return;
        try {
            var addon = Live();
            if (addon == null) {
                FinishClosing(null);
                liveAddon = 0;
                return;
            }
            if (closeRequestedAt != 0 && Environment.TickCount64 - closeRequestedAt >= CloseGraceMs
                && !BetweenAreas) {
                closeRequestedAt = 0;
                if (state.NativeOpen && addon->IsVisible) {
                    RecordLifecycle("timeout restore", addon);
                    Apply(state.Restore(), addon);
                    Service.Log.Warning("[Gratis aethernet] The game did not close its aethernet window; restored it on screen");
                }
            }
            Refresh(addon, false);
        }
        catch (Exception error) { Fail(error); }
    }

    private void Refresh(AddonTeleportTown* addon, bool preDraw) {
        if (addon->IsVisible)
            nativeWasVisible = true;
        else if (nativeWasVisible) {
            FinishClosing(addon);
            return;
        }
        if (CosmicTerritory) {
            ReleaseCosmic(addon);
            return;
        }
        if (state.SuppressingClose) {
            if (Enabled && !Service.ClientState.IsPvP)
                Apply(state.DrawClosing(preDraw), addon);
            else {
                closeRequestedAt = 0;
                Apply(state.Restore(nativeHidden: !addon->IsVisible), addon);
            }
            return;
        }
        if (!state.NativeOpen) return;
        if (state.Released) {
            if (closeRequestedAt == 0) RestorePosition(addon);
            return;
        }
        var on = Enabled;
        var pvp = Service.ClientState.IsPvP;
        var pad = GamepadMode;
        var padStatus = pad ? gamepadStatus(opening) : AethernetGamepadStatus.Waiting;
        var present = on && !pvp && canPresent();
        var betweenAreas = BetweenAreas;
        var watch = present ? state.Watch(Now, betweenAreas) : AethernetMirrorAction.None;
        if (watch != AethernetMirrorAction.None) {
            releaseGamepad();
            if (state.SuppressingClose) closeRequestedAt = Environment.TickCount64;
            else Service.Log.Warning(state.Reason);
            Apply(watch, addon);
            return;
        }
        if (pad && (padStatus == AethernetGamepadStatus.Unavailable
            || blockedGamepadAddon != 0 && (!addon->IsVisible || !IsNativeGamepadSuppressed(addon)))) {
            releaseGamepad();
            Trace("gamepad navigation unavailable; restored native controls");
            Apply(state.Restore("Use the native aethernet controls"), addon);
            return;
        }
        AethernetEntry[] entries = [];
        var current = -1;
        var why = "";
        var eligible = present && addon->IsReady && addon->RootNode != null && !betweenAreas;
        if (preDraw) {
            // Native draw maintains capture and position. Update and addon changes own the display snapshot.
            eligible = eligible && state.Snapshot != null && NativeData(addon) != null;
        }
        else {
            eligible = eligible && TryRead(addon, out entries, out current, out why);
            if (eligible)
                Trace($"eligible, {entries.Length} entries, current {current}");
            else
                Trace($"not eligible: enabled={on} isGratis={System.SystemConfig.IsGratis} pvp={pvp} pad={pad} present={present}"
                    + $" ready={addon->IsReady} betweenAreas={betweenAreas} read={why}");
        }
        var wasOpen = state.Open;
        var action = state.Draw(on, eligible, present, pvp);
        if (state.Open) {
            misses = 0;
            if (eligible && !preDraw) state.Publish(entries, current);
        }
        else if (wasOpen && housingOrigin != default && !state.Released) {
            RestoreHousing(addon, why.Length != 0 ? why : "Use the native aethernet controls");
            return;
        }
        else if ((wasOpen || misses > 0) && !state.Released && on && !pvp && !pad) {
            // Count failed reads. A native draw can start the grace period if the addon lost readiness first.
            misses = preDraw ? Math.Max(1, misses) : misses + 1;
            if (misses <= 5) return;
        }
        if (!pad || !state.Open || betweenAreas) {
            if (blockedGamepadAddon != 0)
                RestorePosition(addon);
            releaseGamepad();
        }
        // Let the replacement draw and acquire gamepad input before moving the native list.
        if (pad && action == AethernetMirrorAction.PushOffscreen) {
            if (padStatus != AethernetGamepadStatus.Ready || !addon->IsVisible) {
                Apply(AethernetMirrorAction.Restore, addon);
                return;
            }
            if (preDraw && !TrySuspendNativeGamepad(addon)) {
                releaseGamepad();
                Apply(state.Restore("Use the native aethernet controls"), addon);
                return;
            }
        }
        if (preDraw || action == AethernetMirrorAction.Restore) Apply(action, addon);
    }

    private static bool StandardTerritory() {
        var id = Service.ClientState.TerritoryType;
        var use = Service.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(id)?.TerritoryIntendedUse.RowId;
        return use is (uint)FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse.Town
            or (uint)FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse.Overworld;
    }

    private readonly Dictionary<uint, Aetheryte?> hubs = [];
    private Aetheryte? Hub(uint group) {
        if (group == 0) return null;
        if (!hubs.TryGetValue(group, out var hub))
            hubs[group] = hub = Service.DataManager.GetExcelSheet<Aetheryte>()
                .FirstOrNull(a => a.IsAetheryte && a.AethernetGroup == group);
        return hub;
    }

    private static bool IsOverworld(uint territory) => Service.DataManager.GetExcelSheet<TerritoryType>()
        .GetRowOrDefault(territory)?.TerritoryIntendedUse.RowId == (uint)FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse.Overworld;

    private static string MapTitle(uint mapId) {
        if (mapId == 0 || Service.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().GetRowOrDefault(mapId) is not { } map) return "";
        var place = map.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
        var sub = map.PlaceNameSub.ValueNullable?.Name.ExtractText() ?? "";
        if (PlaceIndexBuilder.IsUnnamed(place)) return "";
        return PlaceIndexBuilder.IsUnnamed(sub) ? place : $"{place} ({sub})";
    }

    private static string DescribeEntry(int index, AgentTelepotTownData.AetheryteEntry item) =>
        $"entry {index} (aetheryte {item.AetheryteId}, place {item.PlaceNameId}, territory {item.TerritoryTypeId}, map {item.MapId}, isAetheryte {item.IsAetheryte})";

    private static string DescribeSheetRow(Aetheryte row) =>
        $" vs sheet group {row.AethernetGroup} isAetheryte {row.IsAetheryte} place {row.AethernetName.RowId} territory {row.Territory.RowId} map {row.Map.RowId}";

    private bool TryRead(AddonTeleportTown* addon, out AethernetEntry[] entries, out int current, out string why) {
        entries = [];
        current = -1;
        why = "";
        if (!Service.Framework.IsInFrameworkUpdateThread) { why = "not ready"; return false; }
        if (HousingAethernetList.IsKnownDistrict(Service.ClientState.TerritoryType)) {
            if (!housing.TryRead(addon, NativeData(addon), opening, out entries, out var origin, out why)) return false;
            if (housingOrigin != default && housingOrigin != origin) {
                why = "housing ward or destination list changed";
                return false;
            }
            housingOrigin = origin;
            current = origin.Current;
            return true;
        }
        if (housingOrigin != default) { why = "housing ward changed"; return false; }
        if (!StandardTerritory()) { why = $"territory {Service.ClientState.TerritoryType} is not town/overworld"; return false; }
        var data = NativeData(addon);
        if (data == null) { why = $"no agent data for addon {addon->Id} (owner {NativeOwnerId()})"; return false; }
        var count = AethernetMirrorState.ClampCount(data->AetheryteCount);
        current = AethernetMirrorState.ClampCurrent(data->CurrentAetheryte, count);
        var ui = UIState.Instance();
        if (count == 0 || current < 0 || ui == null) {
            why = $"count {data->AetheryteCount} current {data->CurrentAetheryte} ui {(ui == null ? "null" : "ok")}"; return false;
        }
        var sheet = Service.DataManager.GetExcelSheet<Aetheryte>();
        var knownPlaces = places().Where(p => p.Kind == PlaceKind.Aetheryte).ToArray();
        var result = new AethernetEntry[count];
        uint network = 0;
        var hasUsableStop = false;
        var hasUnusableAttunedStop = false;
        var ids = new HashSet<uint>();
        var flags = flagsOpening == opening ? null : new global::System.Text.StringBuilder();
        for (var i = 0; i < count; i++) {
            var item = data->Entries[i];
            if (!ids.Add(item.AetheryteId)) { why = DescribeEntry(i, item) + ": duplicate"; return false; }
            if (sheet.GetRowOrDefault(item.AetheryteId) is not { } row) { why = DescribeEntry(i, item) + ": no sheet row"; return false; }
            if (row.AethernetGroup == 0 || row.IsAetheryte != item.IsAetheryte
                || row.AethernetName.RowId != item.PlaceNameId || item.PlaceNameId == 0
                || row.Territory.RowId == 0 || row.Territory.RowId != item.TerritoryTypeId
                || row.Map.RowId != 0 && row.Map.RowId != item.MapId) {
                why = DescribeEntry(i, item) + ": sheet mismatch" + DescribeSheetRow(row);
                return false;
            }
            var hub = row.IsAetheryte ? row : Hub(row.AethernetGroup);
            if (hub is not { IsAetheryte: true } root || root.AethernetGroup != row.AethernetGroup) {
                var hubInfo = hub is { } h ? $"{h.RowId} group {h.AethernetGroup} isAetheryte {h.IsAetheryte}" : "missing";
                why = DescribeEntry(i, item) + $": hub {hubInfo}" + DescribeSheetRow(row);
                return false;
            }
            if (network != 0 && network != row.AethernetGroup) {
                why = DescribeEntry(i, item) + $": network {row.AethernetGroup} != {network}";
                return false;
            }
            network = row.AethernetGroup;
            if (i == current && item.TerritoryTypeId != Service.ClientState.TerritoryType) {
                why = DescribeEntry(i, item) + $": current entry not in territory {Service.ClientState.TerritoryType}";
                return false;
            }
            var name = row.AethernetName.ValueNullable?.Name.ExtractText() ?? "";
            var group = MapTitle(item.MapId);
            if (IsOverworld(item.TerritoryTypeId) && !IsOverworld(root.Territory.RowId)) {
                if (group.Length != 0) {
                    var zone = Service.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().GetRowOrDefault(item.MapId)?.PlaceName.ValueNullable?.Name.ExtractText();
                    if (!string.IsNullOrEmpty(zone) && !name.EndsWith($"({zone})", StringComparison.Ordinal)) name += $" ({zone})";
                }
                group = "";
            }
            if (PlaceIndexBuilder.IsUnnamed(name)) { why = DescribeEntry(i, item) + $": unnamed '{name}'"; return false; }
            var place = knownPlaces.FirstOrDefault(p => p.AetheryteId == item.AetheryteId
                && (p.MapId == item.MapId || item.MapId == 0));
            var attuned = ui->IsAetheryteUnlocked(item.AetheryteId);
            var unusable = item.IsUnusable;
            result[i] = new AethernetEntry(i, item.AetheryteId, name, group, place?.MapId ?? 0, place?.World,
                attuned, i == current, unusable);
            if (attuned && i != current) {
                hasUsableStop |= !unusable;
                hasUnusableAttunedStop |= unusable;
            }
            flags?.Append($" {i}:{(item.IsLocked ? "L" : "-")}{(unusable ? "U" : "-")}{(attuned ? "A" : "-")}");
        }
        if (flags != null) {
            Service.Log.Information($"[Gratis aethernet] opening {opening}: flags{flags}");
            flagsOpening = opening;
        }
        if (!hasUsableStop && hasUnusableAttunedStop) {
            why = "all attuned destinations are marked unavailable; using native controls";
            return false;
        }
        entries = result;
        return true;
    }

    public string Choose(AethernetEntry entry) {
        if (!Service.Framework.IsInFrameworkUpdateThread) return "Aethernet actions require the game thread";
        try {
            var addon = Live();
            if (CosmicTerritory) {
                ReleaseCosmic(addon);
                return CosmicAethernetList.NativeControls;
            }
            if (addon != null) Refresh(addon, false);
            var context = new AethernetChooseContext(Enabled: Enabled, PvP: Service.ClientState.IsPvP,
                BetweenAreas: BetweenAreas, GamepadReady: !GamepadMode || OwnsGamepadInput(addon),
                Eligible: state.Open,
                CanPresent: canPresent(), NativeOpen: addon != null && addon->IsVisible && state.NativeOpen);
            var reason = entry.HousingAethernetId != 0
                ? ChooseHousing(addon, entry, context)
                : state.Choose(entry, context, Now, FireNativeClick);
            if (state.Released && !state.SuppressingClose) {
                RestorePosition(Live());
                releaseGamepad();
                if (state.LastError is { } error) Service.Log.Error(error, "Aethernet callback failed; restored native controls");
            }
            return reason;
        }
        catch (Exception error) { Fail(error); return state.Reason; }
    }

    private string ChooseHousing(AddonTeleportTown* addon, AethernetEntry entry, AethernetChooseContext context) {
        var refusal = state.Refusal(entry, context);
        if (refusal.Length != 0) {
            housingSelection = null;
            housingScrolled = null;
            return refusal;
        }
        var snapshot = state.Snapshot!;
        var origin = housingOrigin;
        var generation = opening;
        var pad = GamepadMode;
        var now = Now;
        var confirmation = housingSelection is { } armed && armed.Matches(snapshot, entry, pad, now)
            ? armed : (HousingAethernetSelection?)null;
        housingSelection = null;
        var allowScroll = housingScrolled != entry;
        housingScrolled = null;
        if (!TryGetHousingChoice(addon, generation, pad, snapshot, entry, out var selected))
            return RestoreHousing(addon, "Housing Aethernet destinations changed");

        if (confirmation is { } intent && selected != intent.NativeSelected)
            return RestoreHousing(addon, "Housing Aethernet selection changed");

        // Only the observed Lavender Beds layout has verified selection before a travel confirmation.
        var canSelectBeforeConfirmation = origin.Territory == HousingAethernetList.LavenderBeds
            && origin.Layout is { DestinationCount: 16, MainStops: 8 }
            && snapshot.Entries[0].MapId == 82 && snapshot.Entries[origin.Layout.MainStops].MapId == 193;
        if (confirmation == null && !canSelectBeforeConfirmation)
            return ArmHousing(snapshot, entry, pad, selected);

        var readiness = HousingAethernetList.PrepareClick(addon, origin, entry.Index, allowScroll);
        if (opening != generation || addon != Live()) return "Housing Aethernet destinations changed";
        if (readiness == HousingAethernetList.ClickReadiness.Scrolled) {
            housingScrolled = entry;
            return confirmation == null ? $"Choose {entry.Name} again to select it"
                : ArmHousing(snapshot, entry, pad, selected);
        }
        if (readiness != HousingAethernetList.ClickReadiness.Ready)
            return RestoreHousing(addon, "Could not select the housing destination");

        if (confirmation != null && selected == entry.Index) {
            return state.Choose(entry, context, now, index => {
                if (!TryGetHousingChoice(addon, generation, pad, snapshot, entry, out var freshSelected)
                    || freshSelected != index
                    || HousingAethernetList.PrepareClick(addon, origin, index) != HousingAethernetList.ClickReadiness.Ready)
                    throw new InvalidOperationException("Could not confirm the selected housing destination");
                HousingAethernetList.DispatchClick(addon, origin, index);
            });
        }
        if (selected != entry.Index) {
            HousingAethernetList.DispatchClick(addon, origin, entry.Index);
            if (opening != generation || addon != Live() || !state.NativeOpen)
                return confirmation == null ? "Housing Aethernet destinations changed" : "";
            if (!addon->IsVisible || BetweenAreas) {
                var reason = RestoreHousing(addon, "Housing Aethernet list closed or travel started");
                return confirmation == null ? reason : "";
            }
            if (!TryGetHousingChoice(addon, generation, pad, snapshot, entry, out selected) || selected != entry.Index
                || confirmation != null
                    && HousingAethernetList.PrepareClick(addon, origin, entry.Index) != HousingAethernetList.ClickReadiness.Ready)
                return RestoreHousing(addon, "Could not verify the housing destination selection");
        }
        return ArmHousing(snapshot, entry, pad, selected, afterSelection: confirmation != null);
    }

    private string ArmHousing(AethernetSnapshot snapshot, AethernetEntry entry, bool pad, int selected,
        bool afterSelection = false) {
        housingSelection = new(snapshot, entry, pad, selected, Now + AethernetPanel.MessageSeconds);
        return afterSelection ? $"Confirm travel to {entry.Name}" : $"Choose {entry.Name} again to travel";
    }

    private bool TryGetHousingChoice(AddonTeleportTown* addon, long generation, bool pad, AethernetSnapshot snapshot,
        AethernetEntry entry, out int selected) {
        selected = -1;
        if (addon == null || addon != Live() || opening != generation || entry.HousingOpening != generation
            || !state.NativeOpen || !state.Open || state.Released || !ReferenceEquals(state.Snapshot, snapshot)
            || BetweenAreas || !Enabled || Service.ClientState.IsPvP || !canPresent() || !addon->IsVisible
            || !addon->IsReady || !RootOffscreen(addon) || GamepadMode != pad
            || (pad ? !OwnsGamepadInput(addon) : addon->ShouldIgnoreInputs())) return false;
        var dialog = Service.GameGui.GetAddonByName<AtkUnitBase>("SelectYesno");
        if (dialog != null && dialog->IsVisible) return false;
        var data = NativeData(addon);
        if (!housing.TryRead(addon, data, generation, out var rows, out var origin, out _)
            || origin != housingOrigin || origin.Current != snapshot.CurrentIndex || !rows.SequenceEqual(snapshot.Entries)
            || entry.Index < 0 || entry.Index >= rows.Length || rows[entry.Index] != entry
            || entry.IsCurrent || entry.IsUnusable || !entry.Attuned) return false;
        selected = data->SelectedAetheryte;
        return selected < rows.Length;
    }

    private string RestoreHousing(AddonTeleportTown* addon, string reason) {
        housingSelection = null;
        housingScrolled = null;
        releaseGamepad();
        Trace($"{reason}; using native controls");
        Apply(state.Restore($"{reason}. Use the native aethernet controls."), addon);
        return state.Reason;
    }

    private void FireNativeClick(int index) {
        var addon = Live();
        var generation = opening;
        var pad = GamepadMode;
        var snapshot = state.Snapshot!;
        var data = addon == null ? null : NativeData(addon);
        if (data == null || index < 0 || index >= AethernetMirrorState.ClampCount(data->AetheryteCount))
            throw new InvalidOperationException("Aethernet destinations changed before the request");
        var expected = data->Entries[index];
        // Keep TelepotTown's existing two-event path while the same request is still eligible.
        AethernetNativeClick.Send(index,
            () => CanDispatch(addon, generation, pad, snapshot, index, expected),
            (eventId, callbackData) => {
                var values = stackalloc AtkValue[2];
                values[0] = new AtkValue { Type = AtkValueType.Int, Int = eventId };
                values[1] = new AtkValue { Type = AtkValueType.UInt, UInt = callbackData };
                addon->FireCallback(2, values, false);
            });
    }

    private bool CanDispatch(AddonTeleportTown* addon, long generation, bool pad, AethernetSnapshot snapshot,
        int index, AgentTelepotTownData.AetheryteEntry expected) {
        if (opening != generation || addon == null || addon != Live() || !state.NativeOpen || !state.Open
            || !state.Pending || state.Released || CosmicTerritory || BetweenAreas || !Enabled || Service.ClientState.IsPvP
            || !canPresent() || !addon->IsVisible || !addon->IsReady || pad != GamepadMode
            || pad && !OwnsGamepadInput(addon))
            return false;
        var data = NativeData(addon);
        var ui = UIState.Instance();
        if (data == null || ui == null)
            return false;
        var count = AethernetMirrorState.ClampCount(data->AetheryteCount);
        var current = AethernetMirrorState.ClampCurrent(data->CurrentAetheryte, count);
        if (count != snapshot.Entries.Count || current < 0 || current != snapshot.CurrentIndex || current == index
            || data->Entries[current].AetheryteId != snapshot.Entries[current].AetheryteId
            || data->Entries[current].TerritoryTypeId != Service.ClientState.TerritoryType)
            return false;
        var destination = data->Entries[index];
        return destination.AetheryteId == snapshot.Entries[index].AetheryteId && !destination.IsUnusable
            && destination.PlaceNameId == expected.PlaceNameId && destination.TerritoryTypeId == expected.TerritoryTypeId
            && destination.MapId == expected.MapId && destination.IsAetheryte == expected.IsAetheryte
            && ui->IsAetheryteUnlocked(destination.AetheryteId);
    }

    private void Apply(AethernetMirrorAction action, AddonTeleportTown* addon) {
        if (action == AethernetMirrorAction.PushOffscreen && CosmicTerritory) {
            ReleaseCosmic(addon);
            return;
        }
        if (action == AethernetMirrorAction.PushOffscreen && state.SuppressingClose
            && (padClosing || blockedGamepadAddon != 0 || GamepadMode)) {
            // Closing or entering travel gives the native window back with both position and input restored.
            padClosing = true;
            RestorePosition(addon);
            return;
        }
        if (action == AethernetMirrorAction.Restore) RestorePosition(addon);
        else if (action == AethernetMirrorAction.PushOffscreen && addon != null && addon->RootNode != null) {
            addon->RootNode->SetPositionFloat(-9001, -9001);
            shiftedAddon = (nint)addon;
        }
    }

    private void ReleaseCosmic(AddonTeleportTown* addon) {
        if (state.Released && shiftedAddon == 0 && blockedGamepadAddon == 0 && !state.SuppressingClose) return;
        closeRequestedAt = 0;
        housingSelection = null;
        housingScrolled = null;
        state.Restore(CosmicAethernetList.NativeControls);
        RestorePosition(addon);
        releaseGamepad();
    }

    private bool TrySuspendNativeGamepad(AddonTeleportTown* addon) {
        if (blockedGamepadAddon != 0)
            return IsNativeGamepadSuppressed(addon);
        if (addon->NumBlockingAddons != 0 || addon->ShouldIgnoreInputs())
            return false;
        // Offscreen native addons can still receive pad input. Use the same input block as a modal addon.
        addon->NumBlockingAddons++;
        blockedGamepadAddon = (nint)addon;
        return IsNativeGamepadSuppressed(addon);
    }

    private bool IsNativeGamepadSuppressed(AddonTeleportTown* addon) => addon != null
        && (nint)addon == blockedGamepadAddon && addon->NumBlockingAddons == 1 && addon->ShouldIgnoreInputs();

    private bool OwnsGamepadInput(AddonTeleportTown* addon) => IsNativeGamepadSuppressed(addon)
        && RootOffscreen(addon) && gamepadStatus(opening) == AethernetGamepadStatus.Ready;

    private void RestorePosition(AddonTeleportTown* addon, bool force = false) {
        try {
            if (addon != null && (force || shiftedAddon == (nint)addon) && addon->RootNode != null) {
                RecordLifecycle("restore", addon);
                addon->RootNode->SetPositionFloat(addon->X, addon->Y);
            }
        }
        finally {
            shiftedAddon = 0;
            if (addon != null && (nint)addon == blockedGamepadAddon && addon->NumBlockingAddons > 0)
                addon->NumBlockingAddons--;
            blockedGamepadAddon = 0;
        }
    }

    public void CloseNative() {
        if (!Service.Framework.IsInFrameworkUpdateThread) {
            var generation = opening;
            _ = Service.Framework.RunOnFrameworkThread(() => {
                if (opening == generation) CloseNative();
            });
            return;
        }
        if (disposed || CosmicTerritory || state.Released || !state.NativeOpen) return;
        var addon = Live();
        if (addon == null || !state.Open && shiftedAddon != (nint)addon) return;
        try {
            if (!addon->IsVisible) {
                FinishClosing(addon);
                return;
            }
            Apply(state.Close("Closed by the player", shiftedAddon == (nint)addon), addon);
            closeRequestedAt = Environment.TickCount64;
            var generation = opening;
            var accepted = addon->Close(true);
            if (opening != generation)
                return;
            var remaining = Live();
            RecordLifecycle(accepted ? "request accepted" : "request declined", remaining);
            releaseGamepad();
            if (remaining == null || !remaining->IsVisible)
                FinishClosing(remaining);
            else if (!accepted) {
                closeRequestedAt = 0;
                Apply(state.Restore(), remaining);
            }
        }
        catch (Exception error) { closeRequestedAt = 0; Fail(error); }
    }

    public void Restore() {
        housingSelection = null;
        housingScrolled = null;
        releaseGamepad();
        closeRequestedAt = 0;
        var addon = Native();
        state.Restore(nativeHidden: state.SuppressingClose && (addon == null || !addon->IsVisible));
        RestorePosition(addon, true);
    }

    private void Fail(Exception error) {
        housingSelection = null;
        housingScrolled = null;
        releaseGamepad();
        state.Fault(error);
        RestorePosition(Live());
        Service.Log.Error(error, "Aethernet failed; restored native controls");
    }

    public void Dispose() {
        if (disposed) return;
        disposed = true;
        try { Apply(state.Dispose(), Live()); }
        finally {
            liveAddon = shiftedAddon = 0;
            Service.Framework.Update -= Update;
            Service.AddonLifecycle.UnregisterListener(OnLifecycle);
            System.CommandManager.RemoveCommand(resetCommand);
            System.CommandManager.RemoveCommand(diagnosticsCommand);
            releaseGamepad();
        }
    }
}
#endif
