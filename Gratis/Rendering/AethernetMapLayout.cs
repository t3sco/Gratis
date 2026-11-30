using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace Gratis.Rendering;

/// <summary>
/// Which map the aethernet window's map pane shows, where it is cropped, where each marker lands and which marker a
/// pointer is on. Pure: no drawing code, no game types, so the harness can test every decision.
/// All map positions here are "uv": 0 to 1 across the map texture, left to right and top to bottom.
/// </summary>
public static class AethernetMapLayout {
    /// <summary>Space between the list column and the pane, at scale 1.</summary>
    public const float Gap = 12;
    /// <summary>The pane's width in a new window, at scale 1.</summary>
    public const float PreferredWidth = 400;
    /// <summary>Below this the pane is hidden instead of squashing the list, at scale 1.</summary>
    public const float MinWidth = 180;
    /// <summary>Extra room around the markers, as a share of their spread.</summary>
    public const float Padding = .16f;
    /// <summary>The least room kept around the markers, in texture shares (so two close markers do not zoom in absurdly).</summary>
    public const float MinMargin = .035f;
    /// <summary>The smallest piece of the texture the pane shows, as a share of the texture's side.</summary>
    public const float MinSpan = .22f;
    public const float ShardSize = 22, MainSize = 28, HitSlack = 5;
    /// <summary>The wait before the pane changes map, so sweeping the pointer down the list does not make it flicker.</summary>
    public const double SwitchDwell = .12;

    /// <summary>
    /// The pane's width for a window whose content is <paramref name="content"/> wide with the list column fixed at
    /// <paramref name="column"/> (both in pixels at <paramref name="scale"/>); zero when the pane does not fit.
    /// </summary>
    public static float PaneWidth(float content, float column, float scale) {
        var room = content - column - Gap * scale;
        return room >= MinWidth * scale ? room : 0;
    }

    /// <summary>The map of the current location: the current entry's own map, else the map its neighbours share.</summary>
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

    /// <summary>
    /// The map the pane rests on when nothing is pointed at: the current location's, unless the guided journey's next stop
    /// is on another map and has a position (then that map, so the stop is in view).
    /// </summary>
    public static uint Resting(uint current, AethernetEntry? guideStop) =>
        guideStop is { MapId: not 0, World: not null } ? guideStop.MapId : current;

    /// <summary>The map the pane wants right now: the pointed-at row's map when it has one, otherwise the current map.</summary>
    public static uint Wanted(uint current, AethernetEntry? pointed) =>
        pointed is { MapId: not 0 } ? pointed.MapId : current;

    /// <summary>Texture position (0 to 1) of a world position. Reuses the shared world-to-map-coordinate conversion.</summary>
    public static Vector2? Uv(Vector2? world, AethernetMapInfo info) {
        if (world is not { } point || !float.IsFinite(point.X) || !float.IsFinite(point.Y)
            || !float.IsFinite(info.SizeFactor) || info.SizeFactor <= 0)
            return null;
        // A map coordinate runs 1 to 1 + 41 / factor across the texture.
        return (CoordinateShare.WorldToMap(point, info.Offset, info.SizeFactor) - Vector2.One) * info.SizeFactor / 41f;
    }

    /// <summary>
    /// The part of the texture to show, as (u0, v0, u1, v1) with the pane's aspect (width over height): the markers plus
    /// padding, never smaller than <see cref="MinSpan"/>, kept inside the texture. When the markers need more than the
    /// whole texture at this aspect the rectangle extends past it (the pane letterboxes) so no marker is cut off.
    /// </summary>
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

    // Start of a span of this length centred as near the centre as the texture allows; a span longer than the texture
    // is centred on it.
    private static float Place(float centre, float span) =>
        span >= 1 ? .5f - span / 2 : Math.Clamp(centre - span / 2, 0, 1 - span);

    /// <summary>Where a texture position lands on screen for a pane at <paramref name="min"/> with <paramref name="size"/>.</summary>
    public static Vector2 ToScreen(Vector2 uv, Vector4 crop, Vector2 min, Vector2 size) =>
        min + (uv - new Vector2(crop.X, crop.Y)) / new Vector2(crop.Z - crop.X, crop.W - crop.Y) * size;

    /// <summary>The visible part of the texture on screen: the crop clipped to the texture, with the matching uv.</summary>
    public static (Vector2 Min, Vector2 Max, Vector2 Uv0, Vector2 Uv1) Image(Vector4 crop, Vector2 min, Vector2 size) {
        var uv0 = Vector2.Max(new Vector2(crop.X, crop.Y), Vector2.Zero);
        var uv1 = Vector2.Min(new Vector2(crop.Z, crop.W), Vector2.One);
        return (ToScreen(uv0, crop, min, size), ToScreen(uv1, crop, min, size), uv0, uv1);
    }

    public static float MarkerSize(bool main) => main ? MainSize : ShardSize;

    /// <summary>The nearest marker whose icon (with a little slack) holds <paramref name="point"/>, or -1.</summary>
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

    /// <summary>
    /// The top left of a label for a marker: centred above it, below it when there is no room above, and kept inside
    /// the pane (<paramref name="bounds"/> as left, top, right, bottom).
    /// </summary>
    public static Vector2 LabelAt(Vector2 marker, float markerSize, Vector2 label, Vector4 bounds, float gap) {
        var x = Math.Clamp(marker.X - label.X / 2, bounds.X + gap, MathF.Max(bounds.X + gap, bounds.Z - gap - label.X));
        var above = marker.Y - markerSize / 2 - gap - label.Y;
        var y = above >= bounds.Y + gap ? above : marker.Y + markerSize / 2 + gap;
        return new(x, Math.Clamp(y, bounds.Y + gap, MathF.Max(bounds.Y + gap, bounds.W - gap - label.Y)));
    }
}

/// <summary>
/// Holds the map the pane shows. It follows the wanted map only after the wish has stood for
/// <see cref="AethernetMapLayout.SwitchDwell"/>, in both directions: pointing at another map's row switches to it, and
/// leaving the row comes back, but brushing past rows on the way does neither. Wanting no map at all (0) is held the
/// same way and then clears the pane, which shows its "no map" placeholder.
/// </summary>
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
