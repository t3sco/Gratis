#if !GRATIS_PREVIEW
using System;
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
    private const uint MainMap = 82, SubdivisionMap = 193;
    private const int StopsPerMap = 8, DestinationCount = 2 * StopsPerMap, DisplayCount = DestinationCount + 2;
    private const int DisplayStart = 6, DisplayWidth = 4, CallbackSlot = 3;
    private Stop[]? stops;

    internal enum ClickReadiness { Unavailable, Scrolled, Ready }
    internal readonly record struct Origin(nint Addon, nint Data, nint List, int Ward, int Division, uint Map, int Current);
    private readonly record struct Stop(uint Id, uint Place, uint Map, ushort Marker, string Name, string Group, Vector2 World);

    private static int DisplayIndex(int destination) => destination + destination / StopsPerMap + 1;

    internal bool TryRead(AddonTeleportTown* addon, AgentTelepotTownData* data, long opening,
        out AethernetEntry[] entries, out Origin origin, out string why) {
        entries = [];
        origin = default;
        if (Service.ClientState.TerritoryType != LavenderBeds || data == null || data->AetheryteCount != DestinationCount
            || !TryGetOrigin(addon, data, out origin)) {
            why = "unverified Lavender Beds list or origin";
            return false;
        }
        var values = addon->AtkValues;
        var list = addon->List;
        if (values == null || addon->AtkValuesCount < DisplayStart + DisplayWidth * DisplayCount
            || ReadUInt(values[2]) != DisplayCount || list->ItemCount != DisplayCount || !HasClickListener(list, addon)
            || !MatchesDisplay(values, list, 0, 4) || !MatchesDisplay(values, list, StopsPerMap + 1, 4)) {
            why = "unverified Lavender Beds destination list layout";
            return false;
        }
        stops ??= ReadStops();
        if (stops == null) {
            why = "unverified Lavender Beds destination sheets";
            return false;
        }
        var candidate = new AethernetEntry[DestinationCount];
        var hasDestination = false;
        for (var index = 0; index < DestinationCount; index++) {
            var row = data->Entries[index];
            var stop = stops[index];
            var group = index / StopsPerMap;
            var displayIndex = DisplayIndex(index);
            if (row.AetheryteId != stop.Id || row.PlaceNameId != stop.Place || row.PlaceNameId2 != stop.Place
                || row.MapId != stop.Map || row.MarkerIndex != stop.Marker || row.TerritoryTypeId != LavenderBeds
                || row.GroupIndex != group || row.IsAetheryte || !MatchesDisplay(values, list, displayIndex, 0, (uint)index)) {
                why = $"unverified Lavender Beds destination at index {index}";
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
            why = "all Lavender Beds destinations are unavailable";
            return false;
        }
        entries = candidate;
        why = "";
        return true;
    }

    internal static ClickReadiness PrepareClick(AddonTeleportTown* addon, int index, bool allowScroll = false) {
        var list = addon->List;
        var displayIndex = DisplayIndex(index);
        if (index < 0 || index >= DestinationCount || list == null || list->ItemCount != DisplayCount
            || !HasClickListener(list, addon) || list->GetItemDisabledState(displayIndex)) return ClickReadiness.Unavailable;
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

    internal static void DispatchClick(AddonTeleportTown* addon, int index) =>
        addon->List->DispatchItemEvent(DisplayIndex(index), AtkEventType.ListItemClick);

    private static bool TryGetOrigin(AddonTeleportTown* addon, AgentTelepotTownData* data, out Origin origin) {
        origin = default;
        var housing = HousingManager.Instance();
        var map = AgentMap.Instance();
        var current = data->CurrentAetheryte;
        if (housing == null || map == null || addon->List == null || current >= DestinationCount) return false;
        var ward = housing->GetCurrentWard();
        var division = housing->GetCurrentDivision();
        var expectedMap = division switch { 1 => MainMap, 2 => SubdivisionMap, _ => 0u };
        if (ward < 0 || expectedMap == 0 || map->CurrentMapId != expectedMap || data->Entries[current].MapId != expectedMap)
            return false;
        origin = new((nint)addon, (nint)data, (nint)addon->List, ward, division, expectedMap, current);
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

    private static Stop[]? ReadStops() {
        var data = Service.DataManager;
        var territory = data.GetExcelSheet<TerritoryType>().GetRowOrDefault(LavenderBeds);
        if (territory?.TerritoryIntendedUse.RowId != (uint)TerritoryUse.HousingOutdoor) return null;
        var nativeRows = data.GetExcelSheet<HousingAethernet>().Where(row => row.TerritoryType.RowId == LavenderBeds)
            .OrderBy(row => row.Order).ToArray();
        var maps = data.GetExcelSheet<SheetMap>();
        var markers = data.GetSubrowExcelSheet<MapMarker>();
        var main = maps.GetRowOrDefault(MainMap);
        var subdivision = maps.GetRowOrDefault(SubdivisionMap);
        if (nativeRows.Length != DestinationCount || main is not { SizeFactor: > 0, MapMarkerRange: > 0 } mainMap
            || subdivision is not { SizeFactor: > 0, MapMarkerRange: > 0 } subMap
            || mainMap.TerritoryType.RowId != LavenderBeds || subMap.TerritoryType.RowId != LavenderBeds) return null;
        var mainMarkers = markers.GetRowOrDefault(mainMap.MapMarkerRange);
        var subMarkers = markers.GetRowOrDefault(subMap.MapMarkerRange);
        if (mainMarkers == null || subMarkers == null) return null;

        var result = new Stop[DestinationCount];
        for (var index = 0; index < nativeRows.Length; index++) {
            var row = nativeRows[index];
            var place = row.PlaceName.RowId;
            var name = row.PlaceName.ValueNullable?.Name.ExtractText() ?? "";
            var mainDivision = index < StopsPerMap;
            var map = mainDivision ? mainMap : subMap;
            var group = map.PlaceNameSub.ValueNullable?.Name.ExtractText() ?? "";
            var inMap = (mainDivision ? mainMarkers.Value : subMarkers.Value)
                .Where(marker => marker.DataType == 4 && marker.DataKey.RowId == place).ToArray();
            var inOtherMap = (mainDivision ? subMarkers.Value : mainMarkers.Value)
                .Any(marker => marker.DataType == 4 && marker.DataKey.RowId == place);
            if (row.Order != index || PlaceIndexBuilder.IsUnnamed(name) || PlaceIndexBuilder.IsUnnamed(group)
                || inMap.Length != 1 || inOtherMap) return null;
            var marker = inMap[0];
            var world = PlaceIndexBuilder.MarkerWorld(new Vector2(marker.X, marker.Y), map.SizeFactor / 100f,
                new Vector2(map.OffsetX, map.OffsetY));
            result[index] = new(row.RowId, place, map.RowId, marker.SubrowId, name, group, world);
        }
        return result;
    }
}
#endif
