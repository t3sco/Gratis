using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;

namespace Gratis.Rendering;

public enum FateListState { Preparing, Running, Ending }

public sealed record FateListEntry(uint Id, string Name, int Level, FateListState State, int Progress, bool Bonus,
    long EndsAt, Vector2 World, float Distance, uint IconId);

public sealed class FateListSnapshot(IReadOnlyList<FateListEntry> fates, uint territoryId = 0) {
    public static readonly FateListSnapshot Empty = new([]);

    private IReadOnlyList<FateListEntry>? orderedFates;

    public IReadOnlyList<FateListEntry> Fates { get; } = fates;
    public uint TerritoryId { get; } = territoryId;
    public IReadOnlyList<FateListEntry> OrderedFates => orderedFates ??= FateList.Sort(Fates);
}

public interface IFateListSource {
    FateListSnapshot Snapshot { get; }
    FateListSnapshot Refresh() => Snapshot;

    string Unavailable { get; }

    bool Locate(FateListEntry fate);
}

public static class FateList {
    public const string PvpReason = "FATEs are not available in PvP.";
    public const string OtherMapReason = "FATEs are listed only for the map you are standing in.";
    public const string NoRoomReason = "No room beside the pinned quest log. Unpin it or enlarge the map.";
    public const string EmptyText = "No active FATEs in this zone.";

    private const float DistanceBand = 10;

    internal static bool TryLocate(IFateListSource source, FateListEntry selected, uint territoryId, long now) {
        var current = source.Refresh();
        if (current.TerritoryId != territoryId)
            return false;
        foreach (var fate in current.Fates)
            if (fate.Id == selected.Id && fate.World == selected.World && fate.EndsAt == selected.EndsAt
                && fate.State == selected.State && (fate.State != FateListState.Running || RemainingSeconds(fate, now) != 0))
                return source.Locate(fate);
        return false;
    }

    public static FateListEntry[] Sort(IEnumerable<FateListEntry> fates) => fates
        .OrderBy(f => f.State == FateListState.Ending ? 1 : 0)
        .ThenBy(f => f.Bonus ? 0 : 1)
        .ThenBy(f => f.State == FateListState.Running ? 0 : 1)
        .ThenBy(f => float.IsFinite(f.Distance) ? MathF.Floor(f.Distance / DistanceBand) : float.MaxValue)
        .ThenBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
        .ThenBy(f => f.Id)
        .ToArray();

    public static long RemainingSeconds(FateListEntry fate, long now) => fate.EndsAt <= 0 ? -1 : Math.Max(0, fate.EndsAt - now);

    public static string StateLabel(FateListEntry fate) => fate.State switch {
        FateListState.Preparing => "Preparing",
        FateListState.Ending => "Ending",
        _ => "Running",
    };

    public static string StateText(FateListEntry fate) => fate.State == FateListState.Running
        ? "Running " + Math.Clamp(fate.Progress, 0, 100).ToString(CultureInfo.InvariantCulture) + "%"
        : StateLabel(fate);

    public static string Distance(float yalms) => float.IsFinite(yalms) && yalms >= 0
        ? MathF.Round(yalms, MidpointRounding.AwayFromZero).ToString("0", CultureInfo.InvariantCulture) + " yalms"
        : "";

    public static string Trailing(FateListEntry fate, long now) {
        var time = fate.State == FateListState.Running && RemainingSeconds(fate, now) is >= 0 and var left
            ? FateProgress.FormatTime(left) : "";
        var distance = Distance(fate.Distance);
        return time.Length > 0 && distance.Length > 0 ? time + "  ·  " + distance : time + distance;
    }

    public static float Fraction(FateListEntry fate) => fate.State switch {
        FateListState.Running => Math.Clamp(fate.Progress, 0, 100) / 100f,
        FateListState.Ending => 1,
        _ => 0,
    };

    public static string Reason(bool pvp, IFateListSource? source) => pvp ? PvpReason : source?.Unavailable ?? "";
}
