using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using Gratis.Classes;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

/// <summary>
/// The usual markers on the map pane: the shops, guilds and services (and, on the player's own map, quests, the flag and
/// the player) the main map shows, so the aethernet closest to where the player is going can be picked. Informational
/// only: icons, no text, smaller and dimmer than the aethernet markers and drawn beneath them, never clickable. Which ones
/// show, how loud, and the priority rules are the main map's own (its marker filters and lens), asked of the same
/// <see cref="MarkerVisibility"/> with the same marker facts.
/// </summary>
public sealed partial class AethernetPanel {
    /// <summary>An icon's size at scale 1: well under a shard's.</summary>
    public const float UsualSize = 14;
    /// <summary>How much dimmer than the main map a usual marker is drawn, so aethernets stay the first thing seen.</summary>
    public const float UsualAlpha = .8f;

    public readonly record struct UsualDrawn(UsualMarker Marker, Vector2 Centre, float Size);

    private readonly List<UsualMarker> usual = [];
    private readonly List<UsualDrawn> usualDrawn = [];
    private readonly List<Vector2> usualCentres = [];
    private readonly List<float> usualSizes = [];
    private MarkerInfo? placeProbe, questProbe, flagProbe;
    private int usualHoverKey = -1;
    private string usualHoverText = "";

    /// <summary>The usual markers drawn this frame (inside the crop, shown by the main map's filters).</summary>
    public IReadOnlyList<UsualDrawn> UsualMarkersDrawn => usualDrawn;
    /// <summary>The usual marker under the pointer (never while an aethernet marker is), or null.</summary>
    public UsualMarker? UsualHover { get; private set; }
    /// <summary>The label shown for it, empty when none.</summary>
    public string UsualLabel { get; private set; } = "";
    public Vector4 UsualLabelBounds { get; private set; }

    private void ClearUsual() {
        usualDrawn.Clear();
        UsualHover = null;
        UsualLabel = "";
        UsualLabelBounds = Vector4.Zero;
    }

    private static MarkerInfo NewProbe(MapMarkerSource source, bool objective = false, bool flag = false) => flag
        ? new MarkerInfo { Position = default, Offset = default, Scale = 1, Source = source, IsFlag = true }
        : new MarkerInfo {
            Position = default, Offset = default, Scale = 1, Source = source, IsDynamicMarker = objective,
            ObjectiveId = objective ? 1u : null,
        };

    // The facts the main map would hand the marker pipeline for this marker, on a reused object.
    private MarkerInfo Probe(in UsualMarker marker) {
        MarkerInfo probe;
        switch (marker.Kind) {
            case UsualKind.Quest:
                probe = questProbe ??= NewProbe(MapMarkerSource.NativeEvent, objective: true);
                probe.IsObjective = marker.Objective;
                break;
            case UsualKind.Flag:
                probe = flagProbe ??= NewProbe(MapMarkerSource.NativeFlag, flag: true);
                probe.Category = MarkerCategory.Objective;
                break;
            default:
                probe = placeProbe ??= NewProbe(MapMarkerSource.NativeStatic);
                probe.Category = marker.Family is MarkerIconFamily.Exit or MarkerIconFamily.Duty ? MarkerCategory.Link
                    : MarkerCategory.Auto;
                break;
        }
        probe.IconFamily = marker.Family;
        probe.IconId = marker.Icon;
        probe.IconId = DrawHelpers.RemapIcon(probe);
        return probe;
    }

    private void DrawUsual(ImDrawListPtr list, MapDrawContext context, IAethernetMapSource map, uint shown, Vector4 crop,
        Vector2 min, Vector2 size, float s, bool pointerOver, Vector2 pointer, bool aethernetHit) {
        ClearUsual();
        usualCentres.Clear();
        usualSizes.Clear();
        usual.Clear();
        map.UsualMarkers(shown, usual);
        var max = min + size;
        var pixels = UsualSize * s;
        var opacity = context.Config.IsGratis ? MarkerVisual.Opacity : 1;
        for (var i = 0; i < usual.Count; i++) {
            var marker = usual[i];
            var centre = AethernetMapLayout.ToScreen(marker.Uv, crop, min, size);
            // Only what is inside the cropped area.
            if (centre.X < min.X || centre.X > max.X || centre.Y < min.Y || centre.Y > max.Y)
                continue;
            if (marker.Kind == UsualKind.Player) {
                if (!context.Config.ShowPlayerIcon)
                    continue;
                DrawPlayerArrow(list, context, centre, marker.Heading, pixels, UsualAlpha * opacity);
            }
            else {
                var probe = Probe(marker);
                var alpha = MarkerVisual.Alpha(probe) * opacity * UsualAlpha;
                if (alpha <= .01f)
                    continue;
                if (MarkerVisual.UseFlatMarker(probe))
                    FlatMarkerDrawing.Symbol(list, centre, pixels / 2, probe, alpha);
                else {
                    var icon = context.GetIcon(probe.IconId);
                    if (icon.Handle == default)
                        continue;
                    list.AddImage(icon.Handle, centre - new Vector2(pixels / 2), centre + new Vector2(pixels / 2),
                        Vector2.Zero, Vector2.One, ImGui.GetColorU32(Vector4.One with { W = alpha }));
                }
            }
            usualDrawn.Add(new(marker, centre, pixels));
            usualCentres.Add(centre);
            usualSizes.Add(pixels);
        }
        if (pointerOver && !aethernetHit) {
            var hit = AethernetMapLayout.HitTest(CollectionsMarshal.AsSpan(usualCentres),
                CollectionsMarshal.AsSpan(usualSizes), pointer, s);
            if (hit >= 0) {
                var drawn = usualDrawn[hit];
                UsualHover = drawn.Marker;
                var key = (int)drawn.Marker.Kind << 24 ^ drawn.Marker.Key;
                if (key != usualHoverKey) {
                    usualHoverKey = key;
                    usualHoverText = map.UsualName(shown, drawn.Marker);
                }
                UsualLabel = usualHoverText;
                list.AddCircle(drawn.Centre, drawn.Size * .7f, ImGui.GetColorU32(new Vector4(1, 1, 1, .85f)), 0, 1.5f * s);
                return;
            }
        }
        usualHoverKey = -1;
    }

    // Drawn last, over everything, only while one is pointed at.
    private void DrawUsualLabel(ImDrawListPtr list, MapDrawContext context, Vector4 bounds, float s) {
        if (UsualHover is null || UsualLabel.Length == 0)
            return;
        var hovered = UsualHover.Value;
        for (var i = 0; i < usualDrawn.Count; i++)
            if (usualDrawn[i].Marker == hovered) {
                UsualLabelBounds = DrawLabelPill(list, context, UsualLabel, usualDrawn[i].Centre, usualDrawn[i].Size, bounds, s,
                    out _);
                return;
            }
    }

    // The player's arrow in the flat style the main map uses, small.
    private static void DrawPlayerArrow(ImDrawListPtr list, MapDrawContext context, Vector2 centre, float angle,
        float pixels, float alpha) {
        var unit = pixels / 24;
        var forward = new Vector2(MathF.Cos(angle), MathF.Sin(angle));
        var side = new Vector2(-forward.Y, forward.X);
        var tip = centre + forward * 11 * unit;
        var left = centre - forward * 7 * unit - side * 7 * unit;
        var right = centre - forward * 7 * unit + side * 7 * unit;
        var notch = centre - forward * 2 * unit;
        var colour = ImGui.GetColorU32(context.Config.AccentColor with { W = alpha });
        list.AddTriangleFilled(tip, left, notch, colour);
        list.AddTriangleFilled(tip, notch, right, colour);
        var outline = ImGui.GetColorU32(Vector4.One with { W = alpha });
        list.AddLine(tip, left, outline, 1.2f);
        list.AddLine(tip, right, outline, 1.2f);
        list.AddLine(left, notch, outline, 1.2f);
        list.AddLine(right, notch, outline, 1.2f);
    }
}
