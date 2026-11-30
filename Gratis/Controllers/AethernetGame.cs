#if !GRATIS_PREVIEW
using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Game.Addon.Lifecycle;
using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
using Dalamud.Game.ClientState.Conditions;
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

// All sampling and callback execution happens synchronously on the framework thread. No native pointer escapes.
public sealed unsafe class AethernetGame : IAethernetSource, IAethernetTravel, IDisposable {
    public const string AddonName = "TelepotTown";
    private readonly Func<bool> enabled, canPresent;
    private readonly Func<IEnumerable<PlaceEntry>> places;
    private readonly AethernetMirrorState state = new();
    private readonly CommandHandler resetCommand;
    private nint liveAddon, shiftedAddon;
    private long opening;
    private bool disposed;
    private int misses;
    // Set when the player closes the Gratis window: the game's own window is asked to close and stays off-screen
    // meanwhile; if it is still open after CloseGraceMs it is put back on screen rather than left stranded.
    private long closeRequestedAt;
    private const long CloseGraceMs = 500;
    private readonly HashSet<string> traced = [];
    // Diagnostics: each distinct gate result is logged once per native opening (see /xllog, filter "Gratis aethernet").
    private void Trace(string message) {
        if (traced.Add(message)) Service.Log.Information($"[Gratis aethernet] opening {opening}: {message}");
    }
    public bool Open => state.Open;
    public AethernetSnapshot? Snapshot => state.Snapshot;
    public string Reason => state.Reason;
    // Changes with every native opening of the game's list, so callers can tell a new opening from the same one.
    public long Opening => opening;
    private static double Now => Environment.TickCount64 / 1000d;
    private static bool BetweenAreas => Service.Condition[ConditionFlag.BetweenAreas]
        || Service.Condition[ConditionFlag.BetweenAreas51];
    private static bool PadMode => UIModule.Instance() == null || UIModule.Instance()->IsPadModeEnabled();
    private bool Enabled => !disposed && enabled() && System.SystemConfig.IsGratis && Service.ClientState.IsLoggedIn;

    // Construct after CommandManager; canPresent must report whether the replacement UI can actually render.
    public AethernetGame(Func<bool> enabled, Func<bool> canPresent, Func<IEnumerable<PlaceEntry>> places) {
        this.enabled = enabled ?? throw new ArgumentNullException(nameof(enabled));
        this.canPresent = canPresent ?? throw new ArgumentNullException(nameof(canPresent));
        this.places = places ?? throw new ArgumentNullException(nameof(places));
        resetCommand = new CommandHandler {
            ActivationPath = "/aethernet/reset", Delegate = _ => Restore(),
        };
        System.CommandManager.RegisterCommand(resetCommand);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostSetup, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreShow, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreHide, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreDraw, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PostRefresh, AddonName, OnLifecycle);
        Service.AddonLifecycle.RegisterListener(AddonEvent.PreFinalize, AddonName, OnLifecycle);
        Service.Framework.Update += Update;
        // Deliberately do not attach to an already-open addon: wait for an observed PostSetup.
    }

    private static AddonTeleportTown* Native() => Service.GameGui.GetAddonByName<AddonTeleportTown>(AddonName);
    private AddonTeleportTown* Live() {
        if (liveAddon == 0) return null;
        var addon = Native();
        return (nint)addon == liveAddon ? addon : null;
    }

    private void OnLifecycle(AddonEvent type, AddonArgs args) {
        if (disposed) return;
        var addon = (AddonTeleportTown*)args.Addon.Address;
        try {
            if (type == AddonEvent.PostSetup) {
                if (addon == null || addon != Native()) {
                    Service.Log.Information($"[Gratis aethernet] PostSetup ignored: addon {(nint)addon:X} native {(nint)Native():X}");
                    return;
                }
                traced.Clear();
                RestorePosition(Live());
                state.FinalizeNative();
                liveAddon = (nint)addon;
                misses = 0;
                closeRequestedAt = 0;
                opening++;
                state.Show();
                Trace("PostSetup observed");
            }
            if (liveAddon == 0 || (nint)addon != liveAddon) return;
            if (type == AddonEvent.PreFinalize) {
                // Restore while the lifecycle guarantees the root is alive, then forget the address forever.
                Apply(state.FinalizeNative(), addon);
                liveAddon = shiftedAddon = 0;
                closeRequestedAt = 0;
                return;
            }
            if (type == AddonEvent.PreHide) { Apply(state.Hide(), addon); return; }
            if (type == AddonEvent.PreShow) {
                if (!state.NativeOpen) opening++;
                state.Show();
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
                state.FinalizeNative();
                liveAddon = shiftedAddon = 0;
                return;
            }
            if (closeRequestedAt != 0 && Environment.TickCount64 - closeRequestedAt >= CloseGraceMs) {
                closeRequestedAt = 0;
                if (addon->IsVisible) {
                    RestorePosition(addon);
                    Service.Log.Warning("[Gratis aethernet] The game did not close its aethernet window; restored it on screen");
                }
            }
            var action = state.Watch(Now, BetweenAreas);
            Apply(action, addon);
            if (action == AethernetMirrorAction.Restore) Service.Log.Warning(state.Reason);
            Refresh(addon, false);
        }
        catch (Exception error) { Fail(error); }
    }

    private void Refresh(AddonTeleportTown* addon, bool preDraw) {
        if (!state.NativeOpen) return;
        if (state.Released) {
            if (closeRequestedAt == 0) RestorePosition(addon);
            return;
        }
        var on = Enabled;
        var pvp = Service.ClientState.IsPvP;
        var pad = !pvp && on && PadMode;
        var present = on && !pvp && !pad && canPresent();
        AethernetEntry[] entries = [];
        var current = -1;
        var why = "";
        var eligible = !state.Released && present && addon != null && addon->IsReady && addon->RootNode != null
            && !BetweenAreas && TryRead(out entries, out current, out why);
        if (!eligible)
            Trace($"not eligible: enabled={on} isGratis={System.SystemConfig.IsGratis} pvp={pvp} pad={pad} present={present}"
                + $" released={state.Released} ready={addon != null && addon->IsReady} betweenAreas={BetweenAreas} read={why}");
        else Trace($"eligible, {entries.Length} entries, current {current}");
        var wasOpen = state.Open;
        var action = state.Draw(on, eligible, present, pad, pvp);
        if (state.Open) { misses = 0; state.Publish(entries, current); }
        // Keep the native window hidden through a brief gap (the game rewrites its data mid-transition) so it does
        // not flash on screen; anything lasting more than a few frames restores it.
        else if ((wasOpen || misses > 0) && !state.Released && on && !pvp && !pad && ++misses <= 5) return;
        // Only PreDraw moves a presenting addon; other paths may always restore it.
        if (preDraw || action == AethernetMirrorAction.Restore) Apply(action, addon);
    }

    // Only the ordinary city and open-world aethernet lists are replaced. The Gold Saucer, the Firmament, Occult Crescent
    // and housing districts have their own territory-use values and keep the game's own window (UNVERIFIED in game).
    private static bool StandardTerritory() {
        var id = Service.ClientState.TerritoryType;
        var use = Service.DataManager.GetExcelSheet<TerritoryType>().GetRowOrDefault(id)?.TerritoryIntendedUse.RowId;
        return use is (uint)FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse.Town
            or (uint)FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse.Overworld;
    }

    private readonly Dictionary<uint, Aetheryte?> hubs = [];
    // The network's own aetheryte (synchronous; the shared AetheryteAethernetCache loads on a background task and
    // returns nothing on first use, which would reject the list on the frame it opens).
    private Aetheryte? Hub(uint group) {
        if (group == 0) return null;
        if (!hubs.TryGetValue(group, out var hub))
            hubs[group] = hub = Service.DataManager.GetExcelSheet<Aetheryte>()
                .FirstOrNull(a => a.IsAetheryte && a.AethernetGroup == group);
        return hub;
    }

    private static bool IsOverworld(uint territory) => Service.DataManager.GetExcelSheet<TerritoryType>()
        .GetRowOrDefault(territory)?.TerritoryIntendedUse.RowId == (uint)FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse.Overworld;

    // "Ul'dah - Steps of Thal (Merchant Strip)": the map's place name, with its sub-area when it has one.
    private static string MapTitle(uint mapId) {
        if (mapId == 0 || Service.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().GetRowOrDefault(mapId) is not { } map) return "";
        var place = map.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
        var sub = map.PlaceNameSub.ValueNullable?.Name.ExtractText() ?? "";
        if (PlaceIndexBuilder.IsUnnamed(place)) return "";
        return PlaceIndexBuilder.IsUnnamed(sub) ? place : $"{place} ({sub})";
    }

    private bool TryRead(out AethernetEntry[] entries, out int current, out string why) {
        entries = [];
        current = -1;
        why = "";
        if (!Service.Framework.IsInFrameworkUpdateThread || !state.NativeOpen || liveAddon == 0) { why = "not ready"; return false; }
        if (!StandardTerritory()) { why = $"territory {Service.ClientState.TerritoryType} is not town/overworld"; return false; }
        var agent = AgentTelepotTown.Instance();
        if (agent == null || agent->Data == null) { why = "agent data missing"; return false; }
        if (agent->AddonId != ((AddonTeleportTown*)liveAddon)->Id) {
            why = $"agent addon id {agent->AddonId} != addon id {((AddonTeleportTown*)liveAddon)->Id}"; return false;
        }
        var data = agent->Data;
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
        var ids = new HashSet<uint>();
        for (var i = 0; i < count; i++) {
            var item = data->Entries[i];
            var at = $"entry {i} (aetheryte {item.AetheryteId}, place {item.PlaceNameId}, territory {item.TerritoryTypeId}, map {item.MapId}, isAetheryte {item.IsAetheryte})";
            // Positive identification excludes quasi-aethernet rows, housing and Occult destinations.
            // A row must belong to an actual Lumina hub network, with matching native name/territory/map.
            if (!ids.Add(item.AetheryteId)) { why = at + ": duplicate"; return false; }
            if (sheet.GetRowOrDefault(item.AetheryteId) is not { } row) { why = at + ": no sheet row"; return false; }
            var rowInfo = $" vs sheet group {row.AethernetGroup} isAetheryte {row.IsAetheryte} place {row.AethernetName.RowId} territory {row.Territory.RowId} map {row.Map.RowId}";
            if (row.AethernetGroup == 0 || row.IsAetheryte != item.IsAetheryte
                || row.AethernetName.RowId != item.PlaceNameId || item.PlaceNameId == 0
                || row.Territory.RowId == 0 || row.Territory.RowId != item.TerritoryTypeId
                || row.Map.RowId != 0 && row.Map.RowId != item.MapId) { why = at + ": sheet mismatch" + rowInfo; return false; }
            var hub = row.IsAetheryte ? row : Hub(row.AethernetGroup);
            if (hub is not { IsAetheryte: true } root || root.AethernetGroup != row.AethernetGroup) {
                why = at + $": hub {(hub is { } h ? $"{h.RowId} group {h.AethernetGroup} isAetheryte {h.IsAetheryte}" : "missing")}" + rowInfo; return false;
            }
            if (network != 0 && network != row.AethernetGroup) { why = at + $": network {row.AethernetGroup} != {network}"; return false; }
            network = row.AethernetGroup;
            if (i == current && item.TerritoryTypeId != Service.ClientState.TerritoryType) {
                why = at + $": current entry not in territory {Service.ClientState.TerritoryType}"; return false;
            }
            var name = row.AethernetName.ValueNullable?.Name.ExtractText() ?? "";
            // Group by the map the game reports for the row (sheet Map ids are often 0, and a 0 reference still
            // resolves to an empty row, so it cannot be used as a fallback). Open-world rows reached from a city
            // go to "Other" with their zone in brackets, as the game's own list does.
            var group = MapTitle(item.MapId);
            if (IsOverworld(item.TerritoryTypeId) && !IsOverworld(root.Territory.RowId)) {
                if (group.Length != 0) {
                    // The game's own name can already carry the zone; never say it twice.
                    var zone = Service.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().GetRowOrDefault(item.MapId)?.PlaceName.ValueNullable?.Name.ExtractText();
                    if (!string.IsNullOrEmpty(zone) && !name.EndsWith($"({zone})", StringComparison.Ordinal)) name += $" ({zone})";
                }
                group = "";
            }
            if (PlaceIndexBuilder.IsUnnamed(name)) { why = at + $": unnamed '{name}'"; return false; }
            var place = knownPlaces.FirstOrDefault(p => p.AetheryteId == item.AetheryteId
                && (p.MapId == item.MapId || item.MapId == 0));
            result[i] = new AethernetEntry(i, item.AetheryteId, name, group, place?.MapId ?? 0, place?.World,
                ui->IsAetheryteUnlocked(item.AetheryteId), i == current, item.IsUnusable);
            // Current comes only from the list's CurrentAetheryte: the per-row IsCurrent flag stayed set on the
            // previous location after a teleport, so two rows read as 'You are here'.
            // IsLocked is intentionally not interpreted as attunement: its meaning remains UNVERIFIED.
        }
        entries = result;
        return true;
    }

    public string Choose(AethernetEntry entry) {
        if (!Service.Framework.IsInFrameworkUpdateThread) return "Aethernet actions require the game thread";
        try {
            var addon = Live();
            if (addon != null) Refresh(addon, false); // Revalidate the entry against current game data.
            var context = new AethernetChooseContext(Enabled: Enabled, PvP: Service.ClientState.IsPvP,
                BetweenAreas: BetweenAreas, PadMode: PadMode, Eligible: state.Open,
                CanPresent: canPresent(), NativeOpen: addon != null && addon->IsVisible && state.NativeOpen);
            var reason = state.Choose(entry, context, Now, FireNativeClick);
            if (state.Released) {
                RestorePosition(Live());
                if (state.LastError is { } error) Service.Log.Error(error, "Aethernet callback failed; restored native controls");
            }
            return reason;
        }
        catch (Exception error) { Fail(error); return state.Reason; }
    }

    private void FireNativeClick(int index) {
        var address = liveAddon;
        var generation = opening;
        AethernetNativeClick.Send(index,
            () => address != 0 && liveAddon == address && opening == generation && state.NativeOpen && Live() != null,
            (eventId, callbackData) => {
                var addon = Live();
                if (addon == null) throw new InvalidOperationException("Aethernet closed before the request");
                var values = stackalloc AtkValue[2];
                values[0] = new AtkValue { Type = AtkValueType.Int, Int = eventId };
                values[1] = new AtkValue { Type = AtkValueType.UInt, UInt = callbackData };
                // close: false. Gratis never closes the aethernet window; the game does that itself when the hop starts.
                addon->FireCallback(2, values, false);
            });
    }

    private void Apply(AethernetMirrorAction action, AddonTeleportTown* addon) {
        if (action == AethernetMirrorAction.Restore) RestorePosition(addon);
        else if (action == AethernetMirrorAction.PushOffscreen && addon != null && addon->RootNode != null) {
            addon->RootNode->SetPositionFloat(-9001, -9001);
            shiftedAddon = (nint)addon;
        }
    }

    private void RestorePosition(AddonTeleportTown* addon, bool force = false) {
        if (addon != null && (force || shiftedAddon == (nint)addon) && addon->RootNode != null)
            addon->RootNode->SetPositionFloat(addon->X, addon->Y);
        shiftedAddon = 0;
    }

    // The player closed the Gratis window (X or Escape): close the game's window too, instead of revealing it.
    // One explicit player action, one close request; nothing is retried, and a failure restores the native window.
    public void CloseNative() {
        if (!Service.Framework.IsInFrameworkUpdateThread) {
            _ = Service.Framework.RunOnFrameworkThread(CloseNative);
            return;
        }
        var addon = Live();
        if (addon == null || !state.NativeOpen || state.Released || !addon->IsVisible) { Restore(); return; }
        try {
            state.Restore("Closed by the player");
            closeRequestedAt = Environment.TickCount64;
            addon->Close(true);
        }
        catch (Exception error) { closeRequestedAt = 0; Fail(error); }
    }

    // Escape hatch also repairs an addon shifted by a previous controller instance. Never closes the addon.
    public void Restore() {
        closeRequestedAt = 0;
        state.Restore();
        RestorePosition(Native(), true);
    }

    private void Fail(Exception error) {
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
        }
    }
}
#endif
