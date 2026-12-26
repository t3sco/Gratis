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

public sealed partial class AethernetPanel {
    public const float UsualSize = 14;
    public const float UsualAlpha = .8f;

    public readonly record struct UsualDrawn(UsualMarker Marker, Vector2 Centre, float Size);

    private readonly List<UsualMarker> usual = [];
    private readonly List<UsualDrawn> usualDrawn = [];
    private readonly List<Vector2> usualCentres = [];
    private readonly List<float> usualSizes = [];
    private MarkerInfo? placeProbe, questProbe, flagProbe;
    private int usualHoverKey = -1;
    private string usualHoverText = "";

    public IReadOnlyList<UsualDrawn> UsualMarkersDrawn => usualDrawn;
    public UsualMarker? UsualHover { get; private set; }
    public string UsualLabel { get; private set; } = "";
    public Vector4 UsualLabelBounds { get; private set; }
    public int QuestAreasDrawn { get; private set; }

    private void ClearUsual() {
        QuestAreasDrawn = 0;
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
        return probe;
    }

    private void DrawUsual(ImDrawListPtr list, MapDrawContext context, IAethernetMapSource map, uint shown, Vector4 crop,
        Vector2 min, Vector2 size, float s, AethernetMapLayout.MarkerScales scales, float markerZoom, bool pointerOver,
        Vector2 pointer, bool aethernetHit) {
        ClearUsual();
        usualCentres.Clear();
        usualSizes.Clear();
        usual.Clear();
        map.UsualMarkers(shown, usual);
        var max = min + size;
        var opacity = context.Config.IsGratis ? MarkerVisual.Opacity : 1;
        var areaScale = size.X / MathF.Max(1e-4f, crop.Z - crop.X);
        for (var i = 0; i < usual.Count; i++)
            if (usual[i] is { Kind: UsualKind.Quest, Radius: > 0 } quest)
                DrawArea(list, context, quest, AethernetMapLayout.ToScreen(quest.Uv, crop, min, size), quest.Radius * areaScale,
                    min, max, s);
        for (var i = 0; i < usual.Count; i++) {
            var marker = usual[i];
            var centre = AethernetMapLayout.ToScreen(marker.Uv, crop, min, size);
            if (centre.X < min.X || centre.X > max.X || centre.Y < min.Y || centre.Y > max.Y)
                continue;
            if (marker.Kind == UsualKind.Quest && marker.Icon == AethernetQuestMarkers.AreaOnlyIcon)
                continue;
            float pixels, footprint;
            if (marker.Kind == UsualKind.Player) {
                if (!context.Config.ShowPlayerIcon)
                    continue;
                pixels = UsualSize * scales.Player;
                DrawPlayerArrow(list, context, centre, marker.Heading, pixels, UsualAlpha * opacity);
                footprint = pixels;
            }
            else {
                var probe = Probe(marker);
                var zoomQuest = marker.Kind == UsualKind.Quest
                    && (marker.HasQuestObjective || MarkerIcon.Family(probe) == MarkerIconFamily.Quest);
                probe.IconId = DrawHelpers.RemapIcon(probe);
                var alpha = MarkerVisual.Alpha(probe) * opacity * UsualAlpha;
                if (alpha <= .01f)
                    continue;
                var flat = MarkerVisual.UseFlatMarker(probe);
                pixels = UsualSize * scales.ForStyle(flat);
                footprint = pixels;
                if (zoomQuest) {
                    var (ratio, outline) = flat ? FlatQuestFootprint(context, probe) : (1f, 0f);
                    pixels = AethernetMapLayout.LimitMarkerSize(new(pixels * markerZoom), size, s, ratio, outline).X;
                    if (pixels <= 0)
                        continue;
                    footprint = pixels * ratio + outline;
                }
                if (flat)
                    FlatMarkerDrawing.Symbol(list, centre, pixels / 2, probe, alpha);
                else {
                    var icon = context.GetIcon(probe.IconId);
                    if (icon.Handle == default)
                        continue;
                    list.AddImage(icon.Handle, centre - new Vector2(pixels / 2), centre + new Vector2(pixels / 2),
                        Vector2.Zero, Vector2.One, ImGui.GetColorU32(Vector4.One with { W = alpha }));
                }
            }
            usualDrawn.Add(new(marker, centre, footprint));
            usualCentres.Add(centre);
            usualSizes.Add(footprint);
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

    private static (float Ratio, float Outline) FlatQuestFootprint(MapDrawContext context, MarkerInfo probe) {
        var family = MarkerIcon.Family(probe);
        if (family is MarkerIconFamily.Neutral or MarkerIconFamily.Hunt)
            return (.42f, 4 * context.GlobalScale);
        var outline = 6 * context.GlobalScale;
        if (context.Config.Markers.IconStyle == MarkerIconStyle.Shapes || family != MarkerIconFamily.Quest)
            return (1, outline);
        // The contextual pin and its quest accents extend beyond the nominal radius.
        MarkerIcon.TryQuest(probe.IconId, out var quest);
        return (quest.MainScenario ? 1.37f : quest.Feature ? 1.12f : 1.05f, outline);
    }

    private void DrawArea(ImDrawListPtr list, MapDrawContext context, in UsualMarker marker, Vector2 centre, float radius,
        Vector2 min, Vector2 max, float s) {
        if (!float.IsFinite(radius) || radius < 1 || centre.X + radius < min.X || centre.X - radius > max.X
            || centre.Y + radius < min.Y || centre.Y - radius > max.Y)
            return;
        var probe = Probe(marker);
        probe.IconId = DrawHelpers.RemapIcon(probe);
        if (MarkerVisual.Alpha(probe) <= .01f)
            return;
        var (fill, outline) = AreaCircleColours.Flat(probe, context.Config);
        QuestAreasDrawn++;
        list.AddCircleFilled(centre, radius, ImGui.GetColorU32(fill));
        list.AddCircle(centre, radius, ImGui.GetColorU32(AreaCircleColours.Halo(outline)), 0,
            (AreaCircleColours.QuestOutlineWidth + 2 * AreaCircleColours.HaloExtra) * s);
        list.AddCircle(centre, radius, ImGui.GetColorU32(outline), 0, AreaCircleColours.QuestOutlineWidth * s);
    }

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
