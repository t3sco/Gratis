using System;
using System.Numerics;
using Gratis.Classes;

namespace Gratis.Rendering;

public static class MarkerVisual {
    public static bool UseFlatIcons => MapDrawContext.Current.Config is { IsGratis: true, MarkerStyle: 1 } config
        && config.Markers.IconStyle != MarkerIconStyle.Game;

    public static bool UseFlatMarker(MarkerInfo marker) => !ZoneAreaStyle.IsZoneArea(marker)
        && (UseFlatIcons || MapDrawContext.Current.Config.IsGratis && PlayerDrawing.IsPlayerMarker(marker));

    internal static float FlatBaseSize(MapDrawingConfig config) =>
        config.FlatMarkerSize * (config.IconScale / MapDrawingConfig.DefaultIconScale);

    internal static (float Size, Vector2 Extent, Vector2 HitHalf) FlatGeometry(MarkerInfo marker) {
        var context = MapDrawContext.Current;
        var priority = MarkerVisibility.IsPriority(marker);
        var size = FlatBaseSize(context.Config)
            * context.GlobalScale * Scale(marker) * (priority ? 1.18f : 1);
        var extent = size * .6f + 3 * context.GlobalScale;
        return (size, new Vector2(extent), new Vector2(MathF.Max(extent, (priority ? 12 : 8) * context.GlobalScale)));
    }

    public static float Scale(MarkerInfo marker) {
        var context = MapDrawContext.Current;
        var config = context.Config;
        var settings = config.Markers;
        if (!config.IsGratis)
            return config.ScaleWithZoom ? marker.Scale : 1;
        var spotlight = context.Spotlight;
        var lensScale = context.Visibility.Visual(marker).Y;
        var zoomScale = settings.ScaleWithZoom
            ? Math.Clamp(marker.Scale, Math.Clamp(settings.MinimumScale, .1f, 3),
                Math.Clamp(settings.MaximumScale, Math.Clamp(settings.MinimumScale, .1f, 3), 3))
            : 1;
        return lensScale * ViewportMath.SymbolScale(zoomScale) * (spotlight?.MarkerBreath(marker) ?? 1);
    }

    public static float Opacity {
        get {
            var opacity = MapDrawContext.Current.Config.Markers.Opacity;
            return float.IsFinite(opacity) ? Math.Clamp(opacity, .2f, 1) : 1;
        }
    }

    public static float Alpha(MarkerInfo marker) {
        var context = MapDrawContext.Current;
        var config = context.Config;
        if (!config.IsGratis)
            return 1;
        return context.Visibility.Visual(marker).X
            * (config.Markers.DimIrrelevant && !marker.IsRelevant && !MarkerRelevance.IsProtected(marker)
                ? Math.Clamp(config.Markers.IrrelevantAlpha, .1f, 1) : 1);
    }

    public static Vector2 HalfSize(MarkerInfo marker) {
        if (UseFlatMarker(marker))
            return FlatGeometry(marker).HitHalf;
        var context = MapDrawContext.Current;
        var padding = new Vector2(2 * context.GlobalScale);
        if (ZoneAreaStyle.IsZoneArea(marker))
            return ZoneAreaStyle.Size(context, marker) / 2 + padding;
        var scale = Scale(marker);
        if (marker.IconId is 60401 or 60402)
            scale *= 2;
        return context.GetIcon(marker.IconId).Size * scale * context.Config.IconScale / 2 + padding;
    }
}
