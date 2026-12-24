#if !GRATIS_PREVIEW
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Component.GUI;
using Gratis.Rendering;
using Lumina.Excel.Sheets;
using SheetMap = Lumina.Excel.Sheets.Map;
using TerritoryUse = FFXIVClientStructs.FFXIV.Client.Enums.TerritoryIntendedUse;

namespace Gratis.Controllers;

internal sealed unsafe class HousingAethernetList {
    internal const uint LavenderBeds = 340;
    private const int DisplayStart = 6, DisplayWidth = 4, CallbackSlot = 3;
    private District? district;

    internal enum ClickReadiness { Unavailable, Scrolled, Ready }
    // Each validated list has a section header before each division's destinations.
    internal readonly record struct Layout(int DestinationCount, int MainStops) {
        internal int DisplayCount => DestinationCount + 2;
        internal int SubdivisionHeader => MainStops + 1;
        internal int DisplayIndex(int destination) => destination + (destination < MainStops ? 1 : 2);
    }
    internal readonly record struct Origin(nint Addon, nint Data, nint List, uint Territory, int Ward, int Division,
        uint Map, int Current, Layout Layout);
    private sealed record District(uint Territory, uint MainMap, uint SubdivisionMap, Layout Layout, Stop[] Stops);
    private readonly record struct Stop(uint Id, uint Place, uint Map, ushort Marker, string Name, string Group, Vector2 World);

    internal static bool IsKnownDistrict(uint territory) => territory is 339 or LavenderBeds or 341 or 641 or 979;

    internal bool TryRead(AddonTeleportTown* addon, AgentTelepotTownData* data, long opening,
        out AethernetEntry[] entries, out Origin origin, out string why) {
        entries = [];
        origin = default;
        var territory = Service.ClientState.TerritoryType;
        if (addon == null || data == null || !IsKnownDistrict(territory)) {
            why = "unverified housing territory or agent data";
            return false;
        }
        if (district?.Territory != territory) district = ReadDistrict(territory);
        if (district is not { } profile) {
            why = "unverified housing destination sheets";
            return false;
        }
        var layout = profile.Layout;
        if (data->AetheryteCount != layout.DestinationCount || !TryGetOrigin(addon, data, profile, out origin)) {
            why = "unverified housing destination count or ward origin";
            return false;
        }
        var values = addon->AtkValues;
        var list = addon->List;
        if (values == null || addon->AtkValuesCount < DisplayStart + DisplayWidth * layout.DisplayCount
            || ReadUInt(values[2]) != layout.DisplayCount || list->ItemCount != layout.DisplayCount
            || list->Items.Count < layout.DisplayCount || !HasClickListener(list, addon)
            || !MatchesDisplay(values, list, 0, 4) || !MatchesDisplay(values, list, layout.SubdivisionHeader, 4)) {
            why = "unverified housing destination list layout";
            return false;
        }
        var candidate = new AethernetEntry[layout.DestinationCount];
        var hasDestination = false;
        for (var index = 0; index < candidate.Length; index++) {
            var row = data->Entries[index];
            var stop = profile.Stops[index];
            var group = index < layout.MainStops ? 0 : 1;
            var displayIndex = layout.DisplayIndex(index);
            if (row.AetheryteId != stop.Id || row.PlaceNameId != stop.Place || row.PlaceNameId2 != stop.Place
                || row.MapId != stop.Map || row.MarkerIndex != stop.Marker || row.TerritoryTypeId != territory
                || row.GroupIndex != group || row.IsAetheryte || !MatchesDisplay(values, list, displayIndex, 0, (uint)index)) {
                why = $"unverified housing destination at index {index}";
                return false;
            }
            var current = index == origin.Current;
            var unavailable = row.IsLocked || row.IsUnusable || !current && list->GetItemDisabledState(displayIndex);
            candidate[index] = new(index, 0, stop.Name, stop.Group, stop.Map, stop.World, !row.IsLocked, current, unavailable) {
                HousingAethernetId = stop.Id,
                HousingOpening = opening,
            };
            hasDestination |= !current && !unavailable;
        }
        if (!hasDestination) {
            why = "all housing destinations are unavailable";
            return false;
        }
        entries = candidate;
        why = "";
        return true;
    }

    internal static ClickReadiness PrepareClick(AddonTeleportTown* addon, Origin origin, int index, bool allowScroll = false) {
        if (addon == null || (nint)addon != origin.Addon || index < 0 || index >= origin.Layout.DestinationCount)
            return ClickReadiness.Unavailable;
        var list = addon->List;
        var displayIndex = origin.Layout.DisplayIndex(index);
        if (list == null || (nint)list != origin.List || list->ItemCount != origin.Layout.DisplayCount
            || list->Items.Count < origin.Layout.DisplayCount || !HasClickListener(list, addon)
            || list->GetItemDisabledState(displayIndex)) return ClickReadiness.Unavailable;
        var item = list->GetItem(displayIndex);
        if (item == null || item->IsHidden || item->UIntValues.Count <= CallbackSlot || item->UIntValues[0] != 0
            || item->UIntValues[CallbackSlot] != index) return ClickReadiness.Unavailable;
        var renderer = list->GetItemRenderer(displayIndex);
        if (renderer == null || item->Renderer != renderer || renderer->ListItemIndex != displayIndex) {
            if (!allowScroll) return ClickReadiness.Unavailable;
            list->CenterScrollOnItem((short)displayIndex);
            return ClickReadiness.Scrolled;
        }
        return renderer->IsEnabled ? ClickReadiness.Ready : ClickReadiness.Unavailable;
    }

    internal static void DispatchClick(AddonTeleportTown* addon, Origin origin, int index) =>
        addon->List->DispatchItemEvent(origin.Layout.DisplayIndex(index), AtkEventType.ListItemClick);

    private static bool TryGetOrigin(AddonTeleportTown* addon, AgentTelepotTownData* data, District profile, out Origin origin) {
        origin = default;
        var housing = HousingManager.Instance();
        var map = AgentMap.Instance();
        var current = data->CurrentAetheryte;
        if (housing == null || map == null || addon->List == null || current >= profile.Layout.DestinationCount) return false;
        var ward = housing->GetCurrentWard();
        var division = housing->GetCurrentDivision();
        var expectedMap = division switch { 1 => profile.MainMap, 2 => profile.SubdivisionMap, _ => 0u };
        if (ward < 0 || expectedMap == 0 || map->CurrentMapId != expectedMap || data->Entries[current].MapId != expectedMap)
            return false;
        origin = new((nint)addon, (nint)data, (nint)addon->List, profile.Territory, ward, division, expectedMap, current,
            profile.Layout);
        return true;
    }

    private static bool MatchesDisplay(AtkValue* values, AtkComponentTreeList* list, int displayIndex, uint type,
        uint? destination = null) {
        var slot = DisplayStart + DisplayWidth * displayIndex;
        if (ReadUInt(values[slot]) != type || destination != null && ReadUInt(values[slot + CallbackSlot]) != destination)
            return false;
        var item = list->GetItem(displayIndex);
        return item != null && item->UIntValues.Count > 0 && item->UIntValues[0] == type
            && (destination == null || item->UIntValues.Count > CallbackSlot && item->UIntValues[CallbackSlot] == destination);
    }

    private static uint? ReadUInt(AtkValue value) => value.Type == AtkValueType.UInt ? value.UInt : null;

    private static bool HasClickListener(AtkComponentTreeList* list, AddonTeleportTown* addon) {
        var owner = (AtkResNode*)list->OwnerNode;
        return HasClickListener(owner, addon) || HasClickListener(list->AtkResNode, addon)
            || HasClickListener((AtkResNode*)list->CollisionNode, addon);
    }

    private static bool HasClickListener(AtkResNode* node, AddonTeleportTown* addon) {
        if (node == null) return false;
        var item = node->AtkEventManager.Event;
        for (var i = 0; item != null && i < 32; i++, item = item->NextEvent)
            if (item->State.EventType == AtkEventType.ListItemClick && item->Param == 2
                && item->Listener == (AtkEventListener*)addon) return true;
        return false;
    }

    private static District? ReadDistrict(uint territoryId) {
        var data = Service.DataManager;
        if (data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territoryId) is not { } territory
            || territory.TerritoryIntendedUse.RowId != (uint)TerritoryUse.HousingOutdoor) return null;
        var nativeRows = data.GetExcelSheet<HousingAethernet>().Where(row => row.TerritoryType.RowId == territoryId)
            .OrderBy(row => row.Order).ToArray();
        var maps = data.GetExcelSheet<SheetMap>().Where(map => map.TerritoryType.RowId == territoryId)
            .OrderBy(map => map.MapIndex).ToArray();
        var markers = data.GetSubrowExcelSheet<MapMarker>();
        if (nativeRows.Length is < 2 or > AethernetMirrorState.MaximumEntries || maps.Length != 2
            || maps[0] is not { MapIndex: 1, SizeFactor: > 0, MapMarkerRange: > 0 } mainMap
            || maps[1] is not { MapIndex: 2, SizeFactor: > 0, MapMarkerRange: > 0 } subMap
            || mainMap.RowId != territory.Map.RowId || mainMap.MapMarkerRange == subMap.MapMarkerRange) return null;
        var mainMarkers = markers.GetRowOrDefault(mainMap.MapMarkerRange);
        var subMarkers = markers.GetRowOrDefault(subMap.MapMarkerRange);
        if (mainMarkers == null || subMarkers == null) return null;

        var result = new Stop[nativeRows.Length];
        var mainStops = 0;
        var ids = new HashSet<uint>();
        for (var index = 0; index < nativeRows.Length; index++) {
            var row = nativeRows[index];
            var place = row.PlaceName.RowId;
            var name = row.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            var inMain = mainMarkers.Value.Where(marker => marker.DataType == 4 && marker.DataKey.RowId == place).ToArray();
            var inSubdivision = subMarkers.Value.Where(marker => marker.DataType == 4 && marker.DataKey.RowId == place).ToArray();
            if (row.Order != index || row.RowId == 0 || !ids.Add(row.RowId) || place == 0
                || PlaceIndexBuilder.IsUnnamed(name) || inMain.Length + inSubdivision.Length != 1) return null;
            var main = inMain.Length == 1;
            // A new main destination following subdivision rows would require a different native layout.
            if (main && index != mainStops) return null;
            if (main) mainStops++;
            var map = main ? mainMap : subMap;
            var group = map.PlaceNameSub.ValueNullable?.Name.ExtractText() ?? "";
            if (PlaceIndexBuilder.IsUnnamed(group)) return null;
            var marker = main ? inMain[0] : inSubdivision[0];
            var world = PlaceIndexBuilder.MarkerWorld(new Vector2(marker.X, marker.Y), map.SizeFactor / 100f,
                new Vector2(map.OffsetX, map.OffsetY));
            result[index] = new(row.RowId, place, map.RowId, marker.SubrowId, name, group, world);
        }
        return mainStops > 0 && mainStops < result.Length
            ? new(territoryId, mainMap.RowId, subMap.RowId, new(result.Length, mainStops), result) : null;
    }
}
#endif
