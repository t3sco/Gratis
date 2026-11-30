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
/// The map pane: the city map beside the list, cropped to the destinations, with a marker for each. It shows the map of
/// the current location and switches to the map of a pointed-at row for as long as the pointer stays on it. A click on a
/// marker is exactly a click on its row. Nothing here is a second way to travel: it ends in <see cref="Choose"/>.
/// </summary>
public sealed partial class AethernetPanel {
    public const string MapLoadingText = "Loading map...";
    public const string MapUnavailableText = "Map unavailable.";
    public const string MapNoneText = "No map for this location.";
    public const uint AetheryteIcon = 60453, ShardIcon = 60430;
    public const float MapGap = AethernetMapLayout.Gap, MapWidth = AethernetMapLayout.PreferredWidth;

    /// <summary>One marker as the pane drew it: its row, the centre on screen and its size in pixels.</summary>
    public readonly record struct PaneMarker(AethernetRow Row, Vector2 Uv, bool Main);
    public readonly record struct MapMarkerBounds(AethernetRow Row, Vector2 Centre, float Size);

    private readonly AethernetMapFocus mapFocus = new();
    private readonly List<Vector2> mapPoints = [];
    private readonly List<PaneMarker> mapMarkers = [];
    private readonly List<Vector2> markerCentres = [];
    private readonly List<float> markerSizes = [];
    private readonly List<MapMarkerBounds> drawnMarkers = [];
    private AethernetEntry? listPointed, paneChoosable;
    private uint paneHoverId, panePressedId, rowPressedId, currentMap;
    private long currentMapFor = -1;
    private readonly LabelCache litLabel = new(), guideLabel = new();
    private sealed class LabelCache {
        public uint Id;
        public AethernetStatus Status;
        public bool Guided;
        public string Text = "";
        // What was actually drawn (the text fitted to the pane) and where, for the harness.
        public string Drawn = "";
        public Vector4 Bounds;
    }
    private string fitSource = "", fitResult = "";
    private float fitRoom;

    /// <summary>Where the map pane gets its textures. Without it the window is just the list.</summary>
    public IAethernetMapSource? Map { get; set; }
    /// <summary>True while the pane is drawn (the window is wide enough and there is something to show).</summary>
    public bool MapVisible { get; private set; }
    public Vector4 MapBounds { get; private set; }
    /// <summary>The map the pane shows now (0 when none).</summary>
    public uint MapShown { get; private set; }
    public AethernetMapState MapState { get; private set; }
    public Vector4 MapCrop { get; private set; }
    public uint MapHoverId => paneHoverId;
    /// <summary>The guided stop's label as drawn, and its bounds on screen (zero when not drawn this frame).</summary>
    public string GuideLabelText => guideLabel.Bounds.Z > guideLabel.Bounds.X ? guideLabel.Drawn : "";
    public Vector4 GuideLabelBounds => guideLabel.Bounds;
    /// <summary>The lit (pointed or selected) marker's label as drawn, and its bounds.</summary>
    public string LitLabelText => litLabel.Bounds.Z > litLabel.Bounds.X ? litLabel.Drawn : "";
    public Vector4 LitLabelBounds => litLabel.Bounds;
    /// <summary>The texture the pane drew from (after the host's colour style), for the harness.</summary>
    public DrawTexture MapTexture { get; private set; }
    /// <summary>The guided next stop whose marker was drawn highlighted this frame (0 for none).</summary>
    public uint MapGuideDrawn { get; private set; }
    /// <summary>The destination whose marker is lit (pointed at on the map or in the list, or selected by key); 0 for none.</summary>
    public uint MapLitId { get; private set; }
    public IReadOnlyList<MapMarkerBounds> MapMarkers => drawnMarkers;

    /// <summary>The list column's width in pixels once the pane sits beside it.</summary>
    public static float ColumnWidth(float scale) => (Width - 2 * Pad) * scale;

    /// <summary>The window's default size with the map pane: the list as it was, a gap, and a roughly square pane.</summary>
    public static Vector2 SizeWithMap(float scale) => new Vector2(Width + MapGap + MapWidth, Height) * scale;

    private void ResetMap() {
        mapFocus.Reset();
        ClearUsual();
        mapMarkers.Clear();
        drawnMarkers.Clear();
        listPointed = paneChoosable = null;
        paneHoverId = panePressedId = rowPressedId = currentMap = 0;
        MapGuideDrawn = 0;
        litLabel.Text = guideLabel.Text = "";
        currentMapFor = -1;
        MapVisible = false;
        MapBounds = Vector4.Zero;
        MapShown = 0;
        MapLitId = 0;
    }

    private void HideMap() {
        MapVisible = false;
        MapBounds = Vector4.Zero;
        paneHoverId = 0;
        panePressedId = 0;
        paneChoosable = null;
        MapLitId = 0;
        MapGuideDrawn = 0;
        ClearUsual();
        drawnMarkers.Clear();
    }

    // The map the pane rests on: the current location's, or the guided next stop's when it is on another map.
    private uint RestingMap() {
        var entries = source.Snapshot?.Entries ?? Array.Empty<AethernetEntry>();
        if (GuideId != 0)
            for (var i = 0; i < entries.Count; i++)
                if (entries[i].AetheryteId == GuideId)
                    return AethernetMapLayout.Resting(CurrentMap(), entries[i]);
        return CurrentMap();
    }

    private uint CurrentMap() {
        if (currentMapFor != viewRevision) {
            currentMapFor = viewRevision;
            currentMap = AethernetMapLayout.CurrentMap(source.Snapshot?.Entries ?? Array.Empty<AethernetEntry>(),
                view.Current);
        }
        return currentMap;
    }

    private void DrawMapPane(ImDrawListPtr list, IAethernetMapSource map, Vector2 min, Vector2 size, float s, double now) {
        var context = MapDrawContext.Current;
        var max = min + size;
        MapVisible = true;
        MapBounds = new(min.X, min.Y, max.X, max.Y);
        var rounding = GratisTheme.Radius.Control * s;
        list.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(1, 1, 1, .05f)), rounding);
        ImGui.SetCursorScreenPos(min);
        var clicked = ImGui.InvisibleButton("##aethernet-map", size);
        var pointerOver = ImGui.IsItemHovered();
        // Every press starts clean and every release ends the gesture, whatever it was over: a press that was cancelled
        // (released outside the pane) or made on the placeholder can never be completed by a later release.
        var activated = ImGui.IsItemActivated();
        var released = ImGui.IsItemDeactivated();
        if (activated)
            panePressedId = 0;
        var pointer = ImGui.GetIO().MousePos;
        // Moving from a row to the pane keeps the row's map (so its markers can be reached); the map returns once the
        // pointer is on neither.
        var wanted = pointerOver && mapFocus.Shown != 0 ? mapFocus.Shown : AethernetMapLayout.Wanted(RestingMap(), listPointed);
        var shown = mapFocus.Update(wanted, now);
        MapShown = shown;

        var info = shown != 0 ? map.Info(shown) : null;
        var texture = default(DrawTexture);
        var state = info is null ? AethernetMapState.Unavailable : map.Texture(shown, out texture);
        if (state == AethernetMapState.Ready && texture.Handle == default)
            state = AethernetMapState.Unavailable;
        MapState = state;
        MapTexture = texture;
        MapGuideDrawn = 0;
        guideLabel.Bounds = litLabel.Bounds = Vector4.Zero;

        mapMarkers.Clear();
        mapPoints.Clear();
        drawnMarkers.Clear();
        markerCentres.Clear();
        markerSizes.Clear();
        if (info is { } sheet && shown != 0) {
            var entries = source.Snapshot?.Entries ?? Array.Empty<AethernetEntry>();
            for (var i = 0; i < entries.Count; i++)
                if (entries[i].MapId == shown && AethernetMapLayout.Uv(entries[i].World, sheet) is { } point)
                    mapPoints.Add(point);
            for (var i = 0; i < view.Rows.Count; i++) {
                var row = view.Rows[i];
                if (row.Entry.MapId == shown && AethernetMapLayout.Uv(row.Entry.World, sheet) is { } uv)
                    mapMarkers.Add(new(row, uv, map.IsMainAetheryte(row.Entry.AetheryteId)));
            }
        }
        var crop = AethernetMapLayout.Crop(CollectionsMarshal.AsSpan(mapPoints), size.X / MathF.Max(1, size.Y));
        MapCrop = crop;

        if (state != AethernetMapState.Ready) {
            paneHoverId = 0;
            paneChoosable = null;
            MapLitId = 0;
            ClearUsual();
            if (released)
                panePressedId = 0;
            DrawMapPlaceholder(list, context, min, size, s, shown == 0 ? MapNoneText
                : state == AethernetMapState.Loading ? MapLoadingText : MapUnavailableText);
            list.AddRect(min, max, ImGui.GetColorU32(GratisTheme.Border), rounding, ImDrawFlags.None, s);
            return;
        }

        var (imageMin, imageMax, uv0, uv1) = AethernetMapLayout.Image(crop, min, size);
        var white = ImGui.GetColorU32(Vector4.One);
        list.PushClipRect(min, max, true);
        var whole = imageMin.X <= min.X + .5f && imageMin.Y <= min.Y + .5f && imageMax.X >= max.X - .5f
            && imageMax.Y >= max.Y - .5f;
        var feather = MapShape.FeatherWidth;
        if (whole && feather > 0 && !context.Config.MapCircle) {
            // The main map's feathered edge, inside the card: the map fades into the glass at its border.
            var origin = AethernetMapLayout.ToScreen(Vector2.Zero, crop, min, size);
            FeatheredMapDrawing.Draw(list, texture, origin, AethernetMapLayout.ToScreen(Vector2.One, crop, min, size) - origin,
                min, max, rounding, MathF.Max(.5f, feather));
        }
        else if (whole)
            list.AddImageRounded(texture.Handle, imageMin, imageMax, uv0, uv1, white, rounding);
        else
            list.AddImage(texture.Handle, imageMin, imageMax, uv0, uv1, white);
        // The main map's lens hint: a faint tint over the map in the active lens's colour.
        if (context.Config is { IsGratis: true, LensTintsMap: true }
            && Lenses.Find(context.Config, context.Visibility.EffectiveLens).MapTint is { W: > 0 } tint)
            list.AddRectFilled(min, max, ImGui.GetColorU32(tint), rounding);

        for (var i = 0; i < mapMarkers.Count; i++) {
            var marker = mapMarkers[i];
            var centre = AethernetMapLayout.ToScreen(marker.Uv, crop, min, size);
            var pixels = AethernetMapLayout.MarkerSize(marker.Main) * s;
            markerCentres.Add(centre);
            markerSizes.Add(pixels);
            drawnMarkers.Add(new(marker.Row, centre, pixels));
        }
        var hit = pointerOver ? AethernetMapLayout.HitTest(CollectionsMarshal.AsSpan(markerCentres),
            CollectionsMarshal.AsSpan(markerSizes), pointer, s) : -1;
        var hitRow = hit >= 0 ? mapMarkers[hit].Row : null;
        paneHoverId = hitRow?.Entry.AetheryteId ?? 0;
        paneChoosable = hitRow is { Enabled: true } ? hitRow.Entry : null;
        // Armed only by a press on an enabled marker of a map that is showing.
        if (activated && hitRow is { Enabled: true })
            panePressedId = hitRow.Entry.AetheryteId;
        // A click is on a marker when it was pressed and released on the same one: it is that row's click.
        if (clicked && hitRow is { Enabled: true } && panePressedId == hitRow.Entry.AetheryteId)
            Choose(hitRow, now);
        if (released)
            panePressedId = 0;
        if (hitRow is { Enabled: true } && !Busy)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        // The main map's usual markers go down first, so everything of the aethernets is drawn over them and wins the pointer.
        DrawUsual(list, context, map, shown, crop, min, size, s, pointerOver, pointer, hit >= 0);

        // The marker lit by the pointer (on the map or on a row) or by the keyboard; the one lit is drawn last.
        var lit = hitRow?.Entry.AetheryteId ?? listPointed?.AetheryteId
            ?? (hasSelection && SelectedIndex is >= 0 and var selected ? view.Choosable[selected].Entry.AetheryteId : 0);
        MapLitId = lit;
        var litIndex = -1;
        var guideIndex = -1;
        for (var i = 0; i < mapMarkers.Count; i++) {
            var guided = GuideId != 0 && mapMarkers[i].Row.Entry.AetheryteId == GuideId;
            if (guided)
                guideIndex = i;
            if (mapMarkers[i].Row.Entry.AetheryteId == lit && lit != 0) {
                litIndex = i;
                continue;
            }
            DrawMarker(list, context, mapMarkers[i], markerCentres[i], markerSizes[i], false, guided, s, now);
        }
        if (litIndex >= 0)
            DrawMarker(list, context, mapMarkers[litIndex], markerCentres[litIndex], markerSizes[litIndex], true,
                litIndex == guideIndex, s, now);
        if (guideIndex >= 0) {
            MapGuideDrawn = GuideId;
            DrawMarkerLabel(list, context, guideLabel, mapMarkers[guideIndex].Row, markerCentres[guideIndex],
                markerSizes[guideIndex], MapBounds, true, s);
        }
        if (litIndex >= 0)
            DrawMarkerLabel(list, context, litLabel, mapMarkers[litIndex].Row, markerCentres[litIndex],
                markerSizes[litIndex], MapBounds, litIndex == guideIndex, s);
        DrawUsualLabel(list, context, MapBounds, s);
        list.PopClipRect();
        list.AddRect(min, max, ImGui.GetColorU32(GratisTheme.Border), rounding, ImDrawFlags.None, s);
    }

    private void DrawMapPlaceholder(ImDrawListPtr list, MapDrawContext context, Vector2 min, Vector2 size, float s,
        string text) {
        using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push();
        var wrap = MathF.Max(1, size.X - 32 * s);
        var measured = TextDrawing.Measure(text, wrap);
        TextDrawing.Draw(list, min + (size - measured) / 2, ImGui.GetColorU32(GratisTheme.Secondary), text, wrap);
    }

    private void DrawMarker(ImDrawListPtr list, MapDrawContext context, PaneMarker marker, Vector2 centre, float size,
        bool lit, bool guided, float s, double now) {
        var status = marker.Row.Status;
        var alpha = status is AethernetStatus.Available or AethernetStatus.Current ? 1f : .45f;
        if (Busy)
            alpha *= .55f;
        if (lit)
            size *= 1.2f;
        list.AddCircleFilled(centre, size * .62f, ImGui.GetColorU32(new Vector4(0, 0, 0, .5f * alpha)));
        var icon = context.GetIcon(marker.Main ? AetheryteIcon : ShardIcon);
        var half = new Vector2(size / 2);
        if (icon.Handle != default)
            list.AddImage(icon.Handle, centre - half, centre + half, Vector2.Zero, Vector2.One,
                ImGui.GetColorU32(Vector4.One with { W = alpha }));
        else
            Crystal(list, centre, size * .28f, GratisTheme.Crystal with { W = alpha }, status != AethernetStatus.Unattuned);
        if (guided) {
            // The guide's own travel-step ring: crystal accent, pulsing, as it draws on the main map.
            var pulse = .5f + .5f * MathF.Sin((float)now * 4);
            list.AddCircle(centre, size * .62f + 5 * pulse * s, ImGui.GetColorU32(GratisTheme.Crystal with { W = .95f }), 0,
                2.5f * s);
        }
        if (status == AethernetStatus.Current) {
            list.AddCircle(centre, size * .66f, ImGui.GetColorU32(GratisTheme.WarmAccent), 0, 2 * s);
            Star(list, centre + new Vector2(size * .46f, -size * .46f), 6 * s, GratisTheme.WarmAccent);
        }
        if (lit)
            list.AddCircle(centre, size * .7f, ImGui.GetColorU32(GratisTheme.Crystal), 0, 2 * s);
    }

    private void DrawMarkerLabel(ImDrawListPtr list, MapDrawContext context, LabelCache cache, AethernetRow row,
        Vector2 centre, float size, Vector4 bounds, bool guided, float s) {
        if (cache.Id != row.Entry.AetheryteId || cache.Status != row.Status || cache.Guided != guided
            || cache.Text.Length == 0) {
            cache.Id = row.Entry.AetheryteId;
            cache.Status = row.Status;
            cache.Guided = guided;
            cache.Text = Label(row, guided);
        }
        cache.Bounds = DrawLabelPill(list, context, cache.Text, centre, size, bounds, s, out var drawn);
        cache.Drawn = drawn;
    }

    // A label never leaves the pane: placed above the marker (below it near the top, nudged in at the sides) and cut short
    // with an ellipsis when it is wider than the pane.
    private Vector4 DrawLabelPill(ImDrawListPtr list, MapDrawContext context, string text, Vector2 centre, float size,
        Vector4 bounds, float s, out string drawn) {
        using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
        var gap = 6 * s;
        var room = bounds.Z - bounds.X - 2 * gap;
        var label = Pill.Measure(text, PillFaces.PinLabel, s);
        if (label.X > room) {
            var width = MathF.Max(1, room - PillFaces.PinLabel.Padding.X * s);
            if (fitSource != text || fitRoom != width) {
                fitSource = text;
                fitRoom = width;
                fitResult = ChromeControls.FitLabel(text, width);
                // The pill is measured with the text face, the fit with the font in hand: tighten until it truly fits.
                for (var tries = 0; tries < 12 && fitResult.Length > 1 && Pill.Measure(fitResult, PillFaces.PinLabel, s).X > room;
                    tries++)
                    fitResult = ChromeControls.FitLabel(fitResult[..^1], width - 4 * s * (tries + 1));
            }
            text = fitResult;
            label = Pill.Measure(text, PillFaces.PinLabel, s);
        }
        var at = AethernetMapLayout.LabelAt(centre, size, label, bounds, gap);
        Pill.Draw(list, at, text, PillFaces.PinLabel, s);
        drawn = text;
        return new(at.X, at.Y, at.X + label.X, at.Y + label.Y);
    }

    // The destination's name, why it cannot be chosen when it cannot, and that it is the journey's next stop when it is.
    private static string Label(AethernetRow row, bool guided) {
        var name = row.Enabled || row.Reason.Length == 0 ? row.Shown : row.Shown + " (" + row.Reason + ")";
        return guided ? NextStopText + ": " + name : name;
    }
}
