using System;
using System.Collections.Generic;
using System.Numerics;
using Gratis.Rendering;

namespace Gratis.Controllers;

internal static class CosmicAethernetValidation {
    internal const int MaximumStops = 5;
    internal const ushort MissingMarker = 100;

    internal readonly record struct Stop(uint Id, uint Place, ushort Marker, string Name, Vector2 World);
    internal readonly record struct Row(uint Id, uint Place, uint MarkerPlace, uint Territory, uint Map, ushort Marker,
        bool Locked, bool Unusable, bool IsAetheryte, bool IsCurrent, byte GroupIndex = 0);
    internal readonly record struct Origin(long Opening, nint Addon, nint Data, uint AddonId, uint OwnerId,
        uint Territory, uint MapTerritory, uint Map, int Current, int Selected, uint SourceObject);

    internal static uint Group(uint territory) => territory switch {
        1237 => 1,
        1291 => 2,
        1310 => 3,
        1319 => 4,
        _ => 0,
    };

    internal static bool TryRead(uint territory, uint map, ReadOnlySpan<Stop> stops,
        IReadOnlyDictionary<uint, uint> sources, Origin origin, ReadOnlySpan<Row> rows,
        out AethernetEntry[] entries, out string why) {
        entries = [];
        why = "unverified Cosmic addon owner or opening";
        if (origin.Opening <= 0 || origin.Addon == 0 || origin.Data == 0 || origin.AddonId == 0
            || origin.OwnerId != origin.AddonId) return false;

        why = "unverified Cosmic active territory or map";
        if (Group(territory) == 0 || origin.Territory != territory || origin.MapTerritory != territory
            || map == 0 || origin.Map != map) return false;

        why = "unverified Cosmic list count or indices";
        if (stops.Length is < 1 or > MaximumStops || rows.Length < 1 || rows.Length > stops.Length
            || (uint)origin.Current >= (uint)rows.Length
            || origin.Selected is not (-1 or byte.MaxValue) && (uint)origin.Selected >= (uint)rows.Length) return false;

        why = "unverified Cosmic shard markers";
        var stopIds = new HashSet<uint>();
        var places = new HashSet<uint>();
        var markers = new HashSet<ushort>();
        foreach (var stop in stops) {
            if (stop.Id == 0 || !stopIds.Add(stop.Id) || stop.Place == 0 || !places.Add(stop.Place)
                || stop.Marker == MissingMarker || !markers.Add(stop.Marker) || string.IsNullOrWhiteSpace(stop.Name)
                || !float.IsFinite(stop.World.X) || !float.IsFinite(stop.World.Y)) return false;
        }

        var candidate = new AethernetEntry[rows.Length];
        var seen = new HashSet<uint>();
        for (var index = 0; index < rows.Length; index++) {
            var row = rows[index];
            var current = index == origin.Current;
            why = $"unverified Cosmic row {index}";
            if (!seen.Add(row.Id) || row.Map != map || row.Territory != territory || row.IsAetheryte
                || row.IsCurrent != current || current && (row.Locked || row.Unusable)) return false;
            var match = default(Stop);
            foreach (var stop in stops) {
                if (stop.Id != row.Id) continue;
                match = stop;
                break;
            }
            if (match.Id == 0 || row.Place != match.Place || row.MarkerPlace != match.Place || row.Marker != match.Marker)
                return false;
            // This projection is diagnostic only. A Cosmic shard ID cannot be used as an ordinary Aetheryte ID.
            candidate[index] = new(index, 0, match.Name, "", map, match.World, !row.Locked, current, row.Unusable);
        }

        why = "unverified Cosmic source shard";
        if (origin.SourceObject == 0 || !sources.TryGetValue(origin.SourceObject, out var source)
            || source != rows[origin.Current].Id) return false;

        why = "";
        entries = candidate;
        return true;
    }

    internal static bool IsSameList(Origin expected, ReadOnlySpan<Row> expectedRows, Origin fresh,
        ReadOnlySpan<Row> freshRows) => expected == fresh
        && expectedRows.SequenceEqual(freshRows);
}
