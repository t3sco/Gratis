#if !GRATIS_PREVIEW
using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Gratis.Rendering;
using Lumina.Excel.Sheets;
using SheetMap = Lumina.Excel.Sheets.Map;
using Origin = Gratis.Controllers.CosmicAethernetValidation.Origin;
using Row = Gratis.Controllers.CosmicAethernetValidation.Row;
using Stop = Gratis.Controllers.CosmicAethernetValidation.Stop;

namespace Gratis.Controllers;

internal static unsafe class CosmicAethernetList {
    private const uint CosmicExplorationUse = 60;
    private const uint ShardInteraction = 721858;
    internal const string NativeControls = "Use the native Cosmic Aethernet controls";
    internal readonly record struct Probe(nint Addon, long Opening, uint TargetObject);

    internal static bool IsKnownTerritory(uint territory) => CosmicAethernetValidation.Group(territory) != 0;

    internal static string[] Diagnose(Func<Probe> readProbe) {
        var probe = readProbe();
        var live = (AddonTeleportTown*)probe.Addon;
        var agent = AgentTelepotTown.Instance();
        var ownerId = agent == null || !agent->IsAgentActive() ? 0 : agent->AddonId;
        var manager = RaptureAtkUnitManager.Instance();
        var owned = manager == null || ownerId is 0 or > ushort.MaxValue
            ? null : manager->GetAddonById((ushort)ownerId);
        var ownerName = owned == null ? "none" : owned->NameString;
        var territory = Service.ClientState.TerritoryType;
        var map = AgentMap.Instance();
        var activeMap = map == null ? 0 : map->CurrentMapId;
        var mapTerritory = map == null ? 0 : map->CurrentTerritoryId;
        var header = $"Cosmic territory={territory} map={activeMap}/{mapTerritory} TelepotTown owner={ownerId}/{ownerName} "
            + $"visible={owned != null && owned->IsVisible}";
        if (live == null || (nint)owned != (nint)live || agent == null || live->Id != ownerId
            || !live->IsReady || !live->IsVisible || live->RootNode == null || agent->Data == null)
            return [$"{header} · {NativeControls}"];

        var origin = ReadOrigin(live, agent, map, probe, territory);
        Span<Row> rows = stackalloc Row[CosmicAethernetValidation.MaximumStops];
        var data = agent->Data;
        var count = data->AetheryteCount;
        if (!CopyRows(data, count, rows)) return [$"{header} · unsupported row count {count}"];
        rows = rows[..count];
        header += $" rows={count} current={origin.Current} selected={origin.Selected}";

        var result = "unverified Cosmic shard sheets for the active map";
        if (TryReadMap(territory, activeMap, out var stops, out var sources)) {
            header += sources.ContainsKey(probe.TargetObject) ? $" shardTarget={probe.TargetObject}" : " shardTarget=unknown";
            if (CosmicAethernetValidation.TryRead(territory, activeMap, stops, sources, origin, rows, out _, out result))
                result = "shard rows match the active map and targeted shard";
        }

        Span<Row> fresh = stackalloc Row[count];
        var freshProbe = readProbe();
        if (freshProbe != probe || manager->GetAddonById((ushort)ownerId) != owned || !live->IsVisible
            || !live->IsReady || live->Id != ownerId || agent != AgentTelepotTown.Instance()
            || agent->AddonId != ownerId || agent->Data != data
            || !agent->IsAgentActive() || data->AetheryteCount != count || !CopyRows(data, count, fresh))
            return [$"{header} · Cosmic opening or target changed"];
        var freshOrigin = ReadOrigin(live, agent, AgentMap.Instance(), freshProbe, Service.ClientState.TerritoryType);
        if (!CosmicAethernetValidation.IsSameList(origin, rows, freshOrigin, fresh))
            return [$"{header} · Cosmic opening changed"];

        var evidence = new string[count];
        for (var index = 0; index < count; index++) {
            var row = rows[index];
            evidence[index] = $"{index}={row.Id}/{row.Place}/{row.MarkerPlace}/{row.Marker}/{row.Territory}/{row.Map}/{row.GroupIndex}/"
                + $"{(row.Locked ? "L" : "-")}{(row.Unusable ? "U" : "-")}{(row.IsAetheryte ? "A" : "-")}{(row.IsCurrent ? "C" : "-")}";
        }
        return [$"{header} · {result} · {NativeControls}",
            "Cosmic rows (id/place/marker place/marker index/territory/map/group/flags) " + string.Join(" ", evidence)];
    }

    private static Origin ReadOrigin(AddonTeleportTown* addon, AgentTelepotTown* agent, AgentMap* map, Probe probe,
        uint territory) => new(probe.Opening, probe.Addon, (nint)agent->Data, addon->Id, agent->AddonId,
            territory, map == null ? 0 : map->CurrentTerritoryId, map == null ? 0 : map->CurrentMapId,
            agent->Data->CurrentAetheryte, agent->Data->SelectedAetheryte, probe.TargetObject);

    private static bool CopyRows(AgentTelepotTownData* data, int count, Span<Row> rows) {
        if (count < 1 || count > rows.Length) return false;
        for (var index = 0; index < count; index++) {
            var item = data->Entries[index];
            rows[index] = new(item.AetheryteId, item.PlaceNameId, item.PlaceNameId2, item.TerritoryTypeId,
                item.MapId, item.MarkerIndex, item.IsLocked, item.IsUnusable, item.IsAetheryte, item.IsCurrent, item.GroupIndex);
        }
        return true;
    }

    private static bool TryReadMap(uint territoryId, uint mapId, out Stop[] stops, out Dictionary<uint, uint> sources) {
        stops = [];
        sources = [];
        var data = Service.DataManager;
        if (data.GetExcelSheet<TerritoryType>().GetRowOrDefault(territoryId) is not { } territory
            || territory.TerritoryIntendedUse.RowId != CosmicExplorationUse
            || data.GetExcelSheet<SheetMap>().GetRowOrDefault(mapId) is not { SizeFactor: > 0, MapMarkerRange: > 0 } map
            || map.TerritoryType.RowId != territoryId
            || data.GetSubrowExcelSheet<MapMarker>().GetRowOrDefault(map.MapMarkerRange) is not { } markers
            || data.GetSubrowExcelSheet<WKSAetheryteList>().GetRowOrDefault(CosmicAethernetValidation.Group(territoryId)) is not { } group
            || group.Count != CosmicAethernetValidation.MaximumStops) return false;

        var objectGroups = data.GetSubrowExcelSheet<WKSAetheryteObjectGroup>();
        var objects = data.GetExcelSheet<EObj>();
        var shards = new List<Stop>(group.Count);
        var places = new HashSet<uint>();
        foreach (var link in group) {
            if (link.Aetheryte.ValueNullable is not { } shard || shard.RowId == 0 || shard.Name.RowId == 0
                || !places.Add(shard.Name.RowId) || objectGroups.GetRowOrDefault(shard.ObjectGroup.RowId) is not { } objectGroup
                || objectGroup.Count == 0) return false;
            foreach (var obj in objectGroup) {
                if (obj.Unknown0 == 0 || objects.GetRowOrDefault(obj.Unknown0)?.Data.RowId != ShardInteraction
                    || !sources.TryAdd(obj.Unknown0, shard.RowId)) return false;
            }
            var matches = markers.Where(marker => marker.DataType == 4 && marker.DataKey.RowId == shard.Name.RowId).ToArray();
            if (matches.Length == 0) continue; // Map variants omit shards that do not exist on that map.
            var name = shard.Name.ValueNullable?.Name.ExtractText() ?? "";
            if (matches.Length != 1 || PlaceIndexBuilder.IsUnnamed(name)) return false;
            var marker = matches[0];
            var world = PlaceIndexBuilder.MarkerWorld(new Vector2(marker.X, marker.Y), map.SizeFactor / 100f,
                new Vector2(map.OffsetX, map.OffsetY));
            shards.Add(new(shard.RowId, shard.Name.RowId, marker.SubrowId, name, world));
        }
        stops = shards.ToArray();
        return stops.Length != 0;
    }
}
#endif
