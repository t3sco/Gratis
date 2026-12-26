using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Gratis.Rendering;

public static class AethernetMapLayout {
    public const float Gap = 12;
    public const float PreferredWidth = 400;
    public const float MinWidth = 180;
    public const float Padding = .16f;
    public const float MinMargin = .035f;
    public const float MinSpan = .22f;
    public const float HitSlack = 5;
    private const float MarkerCapBase = 28;
    public const double SwitchDwell = .12;

    public static float PaneWidth(float content, float column, float scale) {
        var room = content - column - Gap * scale;
        return room >= MinWidth * scale ? room : 0;
    }

    public static uint CurrentMap(IReadOnlyList<AethernetEntry> entries, AethernetEntry? current) {
        if (current is null)
            return 0;
        if (current.MapId != 0)
            return current.MapId;
        var group = AethernetModel.GroupTitle(current);
        var shared = entries.Where(e => e.MapId != 0 && AethernetModel.GroupTitle(e) == group).GroupBy(e => e.MapId)
            .OrderByDescending(g => g.Count()).FirstOrDefault();
        return shared?.Key ?? 0;
    }

    public static uint Resting(uint current, AethernetEntry? guideStop) =>
        guideStop is { MapId: not 0, World: not null } ? guideStop.MapId : current;

    public static uint Wanted(uint current, AethernetEntry? pointed) =>
        pointed is { MapId: not 0 } ? pointed.MapId : current;

    public static Vector2? Uv(Vector2? world, AethernetMapInfo info) {
        if (world is not { } point || !float.IsFinite(point.X) || !float.IsFinite(point.Y)
            || !float.IsFinite(info.SizeFactor) || info.SizeFactor <= 0)
            return null;
        return (CoordinateShare.WorldToMap(point, info.Offset, info.SizeFactor) - Vector2.One) * info.SizeFactor / 41f;
    }

    public static Vector4 Crop(ReadOnlySpan<Vector2> points, float aspect) {
        aspect = float.IsFinite(aspect) && aspect > .05f ? aspect : 1;
        var centre = new Vector2(.5f);
        var width = 1f;
        var height = 1f;
        if (points.Length > 0) {
            var min = new Vector2(float.MaxValue);
            var max = new Vector2(float.MinValue);
            foreach (var p in points) {
                var q = Vector2.Clamp(p, Vector2.Zero, Vector2.One);
                min = Vector2.Min(min, q);
                max = Vector2.Max(max, q);
            }
            var spread = max - min;
            width = spread.X + 2 * MathF.Max(spread.X * Padding, MinMargin);
            height = spread.Y + 2 * MathF.Max(spread.Y * Padding, MinMargin);
            width = MathF.Max(width, MinSpan);
            height = MathF.Max(height, MinSpan);
            centre = (min + max) / 2;
        }
        if (width / height < aspect)
            width = height * aspect;
        else
            height = width / aspect;
        var u0 = Place(centre.X, width);
        var v0 = Place(centre.Y, height);
        return new(u0, v0, u0 + width, v0 + height);
    }

    private static float Place(float centre, float span) =>
        span >= 1 ? .5f - span / 2 : Math.Clamp(centre - span / 2, 0, 1 - span);

    public static Vector2 ToScreen(Vector2 uv, Vector4 crop, Vector2 min, Vector2 size) =>
        min + (uv - new Vector2(crop.X, crop.Y)) / new Vector2(crop.Z - crop.X, crop.W - crop.Y) * size;

    public static (Vector2 Min, Vector2 Max, Vector2 Uv0, Vector2 Uv1) Image(Vector4 crop, Vector2 min, Vector2 size) {
        var uv0 = Vector2.Max(new Vector2(crop.X, crop.Y), Vector2.Zero);
        var uv1 = Vector2.Min(new Vector2(crop.Z, crop.W), Vector2.One);
        return (ToScreen(uv0, crop, min, size), ToScreen(uv1, crop, min, size), uv0, uv1);
    }

    internal readonly record struct MarkerScales(float Game, float Flat, float Player) {
        public float ForStyle(bool flat) => flat ? Flat : Game;
    }

    internal static MarkerScales ScaleMarkers(MapDrawingConfig config, Vector2 paneSize, float uiScale) {
        var max = MaximumMarkerScale(paneSize, uiScale);
        var min = MathF.Min(.6f, max);
        float PixelsPerUnit(float ratio) => Math.Clamp(float.IsNaN(ratio) ? 1 : ratio, min, max) * uiScale;

        return new(PixelsPerUnit(config.IconScale / MapDrawingConfig.DefaultIconScale),
            PixelsPerUnit(MarkerVisual.FlatBaseSize(config) / MapDrawingConfig.DefaultFlatMarkerSize),
            PixelsPerUnit(config.PlayerIconScale / MapDrawingConfig.DefaultPlayerIconScale));
    }

    internal static float MarkerZoom(MarkerSettings settings, float defaultSpan, float span) {
        if (!settings.ScaleWithZoom)
            return 1;
        var ratio = defaultSpan / span;
        // The pane uses relative zoom. Allow it to scale by default and honor explicit profile bounds.
        return settings.MinimumScale == 1 && settings.MaximumScale == 1
            ? ViewportMath.SymbolScale(ratio) : MarkerVisual.ZoomScale(settings, ratio);
    }

    internal static Vector2 LimitMarkerSize(Vector2 size, Vector2 paneSize, float uiScale, float footprintRatio = 1,
        float outline = 0) {
        var footprint = MathF.Max(size.X, size.Y) * footprintRatio;
        if (!float.IsFinite(footprint) || footprint <= 0)
            return Vector2.Zero;
        var max = MaximumMarkerScale(paneSize, uiScale) * MarkerCapBase * uiScale;
        return size * Math.Clamp((max - outline) / footprint, 0, 1);
    }

    // Keep the largest crystal within a quarter of the short side without changing the pin size ratios.
    private static float MaximumMarkerScale(Vector2 paneSize, float uiScale) =>
        Math.Clamp(MathF.Min(paneSize.X, paneSize.Y) / (4 * MarkerCapBase * uiScale), 0, 2.5f);

    public static int HitTest(ReadOnlySpan<Vector2> centres, ReadOnlySpan<float> sizes, Vector2 point, float scale) {
        var best = -1;
        var bestDistance = float.MaxValue;
        for (var i = 0; i < centres.Length && i < sizes.Length; i++) {
            var distance = Vector2.Distance(centres[i], point);
            if (distance <= sizes[i] / 2 + HitSlack * scale && distance < bestDistance) {
                best = i;
                bestDistance = distance;
            }
        }
        return best;
    }

    public static Vector2 LabelAt(Vector2 marker, float markerSize, Vector2 label, Vector4 bounds, float gap) {
        var x = Math.Clamp(marker.X - label.X / 2, bounds.X + gap, MathF.Max(bounds.X + gap, bounds.Z - gap - label.X));
        var above = marker.Y - markerSize / 2 - gap - label.Y;
        var y = above >= bounds.Y + gap ? above : marker.Y + markerSize / 2 + gap;
        return new(x, Math.Clamp(y, bounds.Y + gap, MathF.Max(bounds.Y + gap, bounds.W - gap - label.Y)));
    }
}

public sealed class AethernetMapFocus {
    private uint shown, pending;
    private double since;

    public uint Shown => shown;

    public uint Update(uint wanted, double now) {
        if (shown == 0) {
            if (wanted != 0)
                shown = pending = wanted;
            return shown;
        }
        if (wanted != pending) {
            pending = wanted;
            since = now;
        }
        if (wanted != shown && now - since >= AethernetMapLayout.SwitchDwell)
            shown = wanted;
        return shown;
    }

    public void Reset() => shown = pending = 0;
}
