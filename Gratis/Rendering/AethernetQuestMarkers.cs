using System;
using System.Collections.Generic;
using System.Numerics;

namespace Gratis.Rendering;

public readonly record struct QuestRecord(uint DataId, Vector2 World, uint Icon, float Radius, bool Objective, int Key,
    bool HasQuestObjective = false);

public static class AethernetQuestMarkers {
    public const uint AreaOnlyIcon = 60493;
    public const float MinRadius = 1;

    public static void Group(List<QuestRecord> records) {
        var kept = 0;
        for (var i = 0; i < records.Count; i++) {
            var record = records[i];
            var found = -1;
            for (var j = 0; j < kept; j++)
                if (records[j].DataId == record.DataId && records[j].World == record.World) {
                    found = j;
                    break;
                }
            if (found < 0) {
                records[kept++] = record;
                continue;
            }
            var group = records[found];
            records[found] = group with {
                Icon = HasIcon(group.Icon) || !HasIcon(record.Icon) ? group.Icon : record.Icon,
                Radius = MathF.Max(group.Radius, record.Radius),
                Objective = group.Objective || record.Objective,
                HasQuestObjective = group.HasQuestObjective || record.HasQuestObjective,
            };
        }
        records.RemoveRange(kept, records.Count - kept);
    }

    private static bool HasIcon(uint icon) => icon is not (0 or AreaOnlyIcon);

    public static void Append(List<QuestRecord> records, AethernetMapInfo info, List<UsualMarker> into) {
        for (var i = 0; i < records.Count; i++) {
            var record = records[i];
            var radius = record.Radius > MinRadius && float.IsFinite(record.Radius) ? RadiusShare(record.Radius, info) : 0;
            if (!HasIcon(record.Icon) && radius <= 0)
                continue;
            if (AethernetMapLayout.Uv(record.World, info) is not { } uv)
                continue;
            into.Add(new(uv, HasIcon(record.Icon) ? record.Icon : AreaOnlyIcon, UsualKind.Quest, Key: record.Key,
                Objective: record.Objective, Radius: radius, HasQuestObjective: record.HasQuestObjective));
        }
    }

    public static float RadiusShare(float world, AethernetMapInfo info) => world * info.SizeFactor / 2048f;
}
