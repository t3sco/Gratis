using System.Linq;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Dalamud.Utility;
using Gratis.Extensions;
using Lumina.Excel.Sheets;

namespace Gratis.MapRenderer;

public partial class MapRenderer {
    private unsafe void DrawStaticMapMarkers() {
        DrawTripleTriadMarkers();
        var agent = AgentMap.Instance();
        var regionLinks = Rendering.MapDrawContext.Current.Config.IsGratis
            && Service.DataManager.GetExcelSheet<Map>().GetRowOrDefault(agent->SelectedMapId)?.MapType.RowId == 3;
        var count = agent->MapMarkerCount;
        for (var index = 0; index < count; index++) {
            ref var marker = ref agent->MapMarkers[index];

            if (marker.MapMarker.IconId is 0)
                continue;

            marker.Draw(DrawPosition, Scale, regionLinks);
        }
    }

    private unsafe void DrawStaticTextMarkers() {
        var gratis = Rendering.MapDrawContext.Current.Config.IsGratis;
        var agent = AgentMap.Instance();
        var count = agent->MapMarkerCount;
        for (var pass = gratis ? 0 : 1; pass < 2; pass++) {
            for (var index = 0; index < count; index++) {
                ref var marker = ref agent->MapMarkers[index];

                if (marker.MapMarker.IconId is not 0)
                    continue;
                if (marker.MapMarker.Index is 0)
                    continue;
                if (marker.MapMarker.SubtextOrientation is 0)
                    continue;
                if (gratis && (marker.MapMarker.SubtextStyle is 1) != (pass == 0))
                    continue;

                marker.Draw(DrawPosition, Scale);
            }
        }
    }

    public unsafe string LinkDiagnostics() {
        var agent = AgentMap.Instance();
        var rows = new global::System.Collections.Generic.List<string>();
        for (var index = 0; index < agent->MapMarkerCount && rows.Count < 12; index++) {
            ref var marker = ref agent->MapMarkers[index];
            if (marker.MapMarker.IconId is 0 || marker.DataType is not (1 or 2))
                continue;
            rows.Add($"#{index} type={marker.DataType} key={marker.DataKey} icon={marker.MapMarker.IconId} "
                + $"\"{marker.MapMarker.Subtext.AsDalamudSeString().TextValue}\" at {marker.MapMarker.X / 16f:0},{marker.MapMarker.Y / 16f:0}");
        }
        return $"links map={agent->SelectedMapId} markers={agent->MapMarkerCount} " + string.Join(" | ", rows);
    }
}
