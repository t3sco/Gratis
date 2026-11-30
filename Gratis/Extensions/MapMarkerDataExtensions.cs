using System.Numerics;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Gratis.Classes;
using MarkerInfo = Gratis.Classes.MarkerInfo;

namespace Gratis.Extensions;

public static class MapMarkerDataExtensions {
    public static unsafe void Draw(this MapMarkerData marker, Vector2 offset, float scale) {
        if ((marker.Flags & 1) == 1)
            return;
        // The game's list covers the whole territory; a quest objective for another floor names another Map row.
        var agent = AgentMap.Instance();
        if (agent != null && !Rendering.EventMarkerScope.Shows(marker.ObjectiveId, marker.MapId, agent->SelectedMapId))
            return;
        var questObjective = marker.ObjectiveId != 0 && Rendering.MarkerRelevance.IsActive(marker.ObjectiveId);

        var position = marker.Position.AsMapVector() * DrawHelpers.GetMapScaleFactor()
            - DrawHelpers.GetMapOffsetVector() + DrawHelpers.GetMapCenterOffsetVector();
        DrawHelpers.DrawMapMarker(new MarkerInfo {
            Position = position * scale,
            Offset = offset,
            Source = Rendering.MapMarkerSource.NativeEvent,
            Scale = scale,
            IconId = marker.IconId,
            Radius = marker.Radius,
            RadiusColor = System.SystemConfig.AreaColor,
            RadiusOutlineColor = System.SystemConfig.AreaOutlineColor,
            PrimaryText = () => GetMarkerPrimaryText(marker),
            IsDynamicMarker = true,
            ObjectiveId = marker.ObjectiveId,
            IsObjective = questObjective,
            MarkerType = (MarkerType)marker.MarkerType,
            DataId = marker.DataId,
            IsRelevant = marker.ObjectiveId == 0 || marker.MarkerType != 0 || questObjective,
        });
    }

    // Internal so the aethernet map pane names a quest marker the way the main map does.
    internal static unsafe string GetMarkerPrimaryText(MapMarkerData marker) {
        if (marker.TooltipString is null)
            return string.Empty;
        if (marker.TooltipString->StringPtr.Value is null)
            return string.Empty;
        if (marker.TooltipString->StringPtr.ExtractText().IsNullOrEmpty())
            return string.Empty;

        var text = marker.TooltipString->StringPtr.ExtractText();
        return marker.RecommendedLevel is 0 ? text : $"Lv. {marker.RecommendedLevel} {text}";
    }
}