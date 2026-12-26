using System.Collections.Generic;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Gratis.Extensions;
using Gratis.Rendering;
using GameMap = FFXIVClientStructs.FFXIV.Client.Game.UI.Map;

namespace Gratis.Windows;

public sealed unsafe class AethernetQuestSource {
    private readonly List<QuestRecord> records = [];

    public void Current(AgentMap* agent, uint mapId, AethernetMapInfo info, List<UsualMarker> into) {
        records.Clear();
        var events = agent->EventMarkers.AsSpan();
        for (var i = 0; i < events.Length; i++) {
            ref readonly var marker = ref events[i];
            if ((marker.Flags & 1) == 1 || !EventMarkerScope.Shows(marker.ObjectiveId, marker.MapId, mapId))
                continue;
            var quest = marker.ObjectiveId != 0;
            records.Add(new(marker.DataId, marker.Position.AsMapVector(), marker.IconId, quest ? marker.Radius : 0,
                quest && MarkerRelevance.IsActive(marker.ObjectiveId), i, HasQuestObjective: quest));
        }
        AethernetQuestMarkers.Group(records);
        AethernetQuestMarkers.Append(records, info, into);
    }

    public void Other(uint mapId, AethernetMapInfo info, List<UsualMarker> into) {
        records.Clear();
        var game = GameMap.Instance();
        if (game == null)
            return;
        var ordinal = 0;
        foreach (var quest in game->QuestMarkers) {
            foreach (var marker in quest.MarkerData) {
                var objective = marker.ObjectiveId != 0 ? marker.ObjectiveId : quest.ObjectiveId;
                if (objective != 0 && marker.MapId == mapId && (marker.Flags & 1) == 0)
                    records.Add(new(marker.DataId, marker.Position.AsMapVector(), marker.IconId, marker.Radius,
                        MarkerRelevance.IsActive(objective), ordinal, HasQuestObjective: true));
                ordinal++;
            }
        }
        AethernetQuestMarkers.Group(records);
        AethernetQuestMarkers.Append(records, info, into);
    }

    public string OtherName(int key) {
        var game = GameMap.Instance();
        if (game == null)
            return "";
        var ordinal = 0;
        foreach (var quest in game->QuestMarkers)
            foreach (var marker in quest.MarkerData) {
                if (ordinal++ == key)
                    return quest.Label.ToString();
            }
        return "";
    }
}
