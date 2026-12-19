using Gratis.Classes;
using Gratis.Controllers;

namespace Gratis.MapRenderer;

public partial class MapRenderer {
    private void DrawTripleTriadMarkers() {
        foreach (var point in TripleTriadGame.Visible()) {
            var marker = point.Marker;
            marker.Position = DrawHelpers.MapToTexture(
                point.Row.World * DrawHelpers.GetMapScaleFactor()) * Scale;
            marker.Offset = DrawPosition;
            marker.Scale = Scale;
            DrawHelpers.DrawMapMarker(marker);
        }
    }
}
