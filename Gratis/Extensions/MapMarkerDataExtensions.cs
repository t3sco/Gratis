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
        var agent = AgentMap.Instance();
        if (agent != null && !Rendering.EventMarkerScope.Shows(marker.ObjectiveId, marker.MapId, agent->SelectedMapId))
            return;
        var questObjective = marker.ObjectiveId != 0 && Rendering.MarkerRelevance.IsActive(marker.ObjectiveId);
        var elevation = Rendering.ElevationDirection.Level;
        if (agent != null && marker.ObjectiveId != 0 && Rendering.MapDrawContext.Current.Config.IsGratis
            && Rendering.ElevationArrow.Applies(marker.ObjectiveId, agent->SelectedMapId, agent->CurrentMapId,
                agent->SelectedTerritoryId, agent->CurrentTerritoryId)
            && Service.ObjectTable.LocalPlayer is { } player)
            elevation = Rendering.ElevationArrow.Classify(marker.Position.Y, player.Position.Y);

        var position = DrawHelpers.MapToTexture(
            marker.Position.AsMapVector() * DrawHelpers.GetMapScaleFactor());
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
            Elevation = elevation,
            MarkerType = (MarkerType)marker.MarkerType,
            DataId = marker.DataId,
            IsRelevant = marker.ObjectiveId == 0 || marker.MarkerType != 0 || questObjective,
        });
    }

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