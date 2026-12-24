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
    public const string MapLoadingText = "Loading map...";
    public const string MapUnavailableText = "Map unavailable.";
    public const string MapNoneText = "No map for this location.";
    public const string ResetViewText = "Reset view";
    public const uint AetheryteIcon = 60453, ShardIcon = 60430;
    public const float MapGap = AethernetMapLayout.Gap, MapWidth = AethernetMapLayout.PreferredWidth;
    private const float DestinationPlateRadius = .62f, DestinationOutlineRadius = .7f;

    public readonly record struct PaneMarker(AethernetRow Row, Vector2 Uv, bool Main);
    public readonly record struct MapMarkerBounds(AethernetRow Row, Vector2 Centre, float Size);

    private readonly record struct DestinationSymbol(DrawTexture Texture, Vector2 Size, float Footprint,
        MarkerInfo? FlatMarker) {
        internal float HitDiameter => FlatMarker is null ? 2 * DestinationPlateRadius * Footprint : Footprint;
    }

    private static readonly MarkerInfo mainDestinationMarker = new() {
        IconId = AetheryteIcon, Position = default, Offset = default, Scale = 1,
    };
    private static readonly MarkerInfo shardDestinationMarker = new() {
        IconId = ShardIcon, Position = default, Offset = default, Scale = 1,
    };

    private readonly AethernetMapFocus mapFocus = new();
    private readonly List<Vector2> mapPoints = [];
    private readonly List<PaneMarker> mapMarkers = [];
    private readonly List<Vector2> markerCentres = [];
    private readonly List<float> markerHitDiameters = [];
    private readonly List<MapMarkerBounds> drawnMarkers = [];
    private AethernetEntry? listPointed, paneChoosable;
    private uint paneHoverId, panePressedId, rowPressedId, currentMap;
    private long currentMapFor = -1;
    private readonly LabelCache litLabel = new(), guideLabel = new();
    private sealed class LabelCache {
        public AethernetRow? Row;
        public bool Guided;
        public string Text = "";
        public string Drawn = "";
        public Vector4 Bounds;
    }
    private string fitSource = "", fitResult = "";
    private float fitRoom;
    private readonly AethernetMapView mapView = new();
    private uint viewFor, cropSelectionFor;
    private bool dragCandidate, dragging, dragged, resetPressed;
    private Vector2 pressAt, dragLast;

    public IAethernetMapSource? Map { get; set; }
    public bool MapVisible { get; private set; }
    public Vector4 MapBounds { get; private set; }
    public uint MapShown { get; private set; }
    public AethernetMapState MapState { get; private set; }
    public Vector4 MapCrop { get; private set; }
    public uint MapHoverId => paneHoverId;
    public string GuideLabelText => guideLabel.Bounds.Z > guideLabel.Bounds.X ? guideLabel.Drawn : "";
    public Vector4 GuideLabelBounds => guideLabel.Bounds;
    public string LitLabelText => litLabel.Bounds.Z > litLabel.Bounds.X ? litLabel.Drawn : "";
    public Vector4 LitLabelBounds => litLabel.Bounds;
    public DrawTexture MapTexture { get; private set; }
    public uint MapGuideDrawn { get; private set; }
    public uint MapLitId { get; private set; }
    public IReadOnlyList<MapMarkerBounds> MapMarkers => drawnMarkers;
    public Vector4 MapDefaultCrop { get; private set; }
    public bool MapViewMoved => mapView.Active;
    public bool MapDragging => dragging;
    public Vector4 MapResetBounds { get; private set; }

    public static float ColumnWidth(float scale) => (Width - 2 * Pad) * scale;

    public static Vector2 SizeWithMap(float scale) => new Vector2(Width + MapGap + MapWidth, Height) * scale;

    private void ResetMap() {
        mapFocus.Reset();
        mapView.Reset();
        viewFor = cropSelectionFor = 0;
        HideMap();
        mapMarkers.Clear();
        listPointed = null;
        rowPressedId = currentMap = 0;
        litLabel.Text = guideLabel.Text = "";
        litLabel.Row = guideLabel.Row = null;
        currentMapFor = -1;
    }

    private void EndDrag() => dragCandidate = dragging = dragged = resetPressed = false;

    private void HideMap() {
        EndDrag();
        MapResetBounds = Vector4.Zero;
        MapVisible = false;
        MapBounds = Vector4.Zero;
        MapShown = 0;
        MapState = AethernetMapState.Unavailable;
        MapTexture = default;
        MapCrop = MapDefaultCrop = Vector4.Zero;
        litLabel.Bounds = guideLabel.Bounds = Vector4.Zero;
        paneHoverId = 0;
        panePressedId = 0;
        paneChoosable = null;
        MapLitId = 0;
        MapGuideDrawn = 0;
        ClearUsual();
        drawnMarkers.Clear();
    }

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
        var activated = ImGui.IsItemActivated();
        var released = ImGui.IsItemDeactivated();
        var held = ImGui.IsItemActive();
        if (activated) {
            panePressedId = 0;
            dragged = dragging = false;
        }
        var io = ImGui.GetIO();
        var pointer = io.MousePos;
        var target = GamepadSelection ? Target(null) : listPointed;
        var wanted = !GamepadSelection && pointerOver && mapFocus.Shown != 0
            ? mapFocus.Shown : AethernetMapLayout.Wanted(RestingMap(), target);
        if (mapFocus.Shown == 0 && view.Current is { HousingAethernetId: not 0 } current)
            wanted = current.MapId;
        var shown = mapFocus.Update(wanted, now);
        MapShown = shown;
        if (shown != viewFor) {
            viewFor = shown;
            cropSelectionFor = 0;
            mapView.Reset();
            EndDrag();
        }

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
        markerHitDiameters.Clear();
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
        var aspect = size.X / MathF.Max(1, size.Y);
        var defaultCrop = AethernetMapLayout.Crop(CollectionsMarshal.AsSpan(mapPoints), aspect);
        MapDefaultCrop = defaultCrop;
        var crop = mapView.Crop(defaultCrop, aspect);
        MapCrop = crop;

        if (state != AethernetMapState.Ready) {
            EndDrag();
            MapResetBounds = Vector4.Zero;
            paneHoverId = 0;
            paneChoosable = null;
            MapLitId = 0;
            ClearUsual();
            panePressedId = 0;
            MapCrop = defaultCrop;
            DrawMapPlaceholder(list, context, min, size, s, shown == 0 ? MapNoneText
                : state == AethernetMapState.Loading ? MapLoadingText : MapUnavailableText);
            list.AddRect(min, max, ImGui.GetColorU32(GratisTheme.Border), rounding, ImDrawFlags.None, s);
            return;
        }

        var resetBounds = ResetBounds(context, min, max, s);
        MapResetBounds = resetBounds;
        var overReset = pointerOver && !dragging && pointer.X >= resetBounds.X && pointer.X <= resetBounds.Z
            && pointer.Y >= resetBounds.Y && pointer.Y <= resetBounds.W && resetBounds.Z > resetBounds.X;
        if (clicked && overReset && !dragged && resetPressed) {
            mapView.Reset();
            resetPressed = false;
            crop = mapView.Crop(defaultCrop, aspect);
        }
        else if (pointerOver && !overReset && paneHoverId == 0 && UsualHover is null
            && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left)) {
            mapView.Reset();
            EndDrag();
            dragged = true;
            panePressedId = 0;
            crop = mapView.Crop(defaultCrop, aspect);
        }
        if (activated) {
            pressAt = pointer;
            dragCandidate = !overReset;
            resetPressed = overReset;
        }
        if (dragCandidate && held && !dragging
            && Vector2.Distance(pointer, pressAt) > AethernetMapView.DragThreshold * s) {
            dragging = dragged = true;
            dragLast = pressAt;
            panePressedId = 0;
        }
        if (released && dragCandidate && !dragged
            && Vector2.Distance(pointer, pressAt) > AethernetMapView.DragThreshold * s)
            dragged = true;
        if (dragging && held) {
            mapView.Pan(pointer - dragLast, size, crop);
            dragLast = pointer;
            ImGui.SetMouseCursor(ImGuiMouseCursor.ResizeAll);
        }
        if (pointerOver && !dragging && io.MouseWheel != 0)
            mapView.Zoom(io.MouseWheel, (pointer - min) / size, crop);
        if (GamepadMap && GamepadSelection)
            PanGamepadMap(size, crop, io.DeltaTime);
        mapView.Step(io.DeltaTime, UiMotion.Full);
        crop = mapView.Crop(defaultCrop, aspect);
        if (GamepadMap && GamepadSelection && target is { } markerTarget && markerTarget.MapId == shown
            && markerTarget.DestinationId != cropSelectionFor && info is { } selectedMap
            && AethernetMapLayout.Uv(markerTarget.World, selectedMap) is { } selectedUv) {
            cropSelectionFor = markerTarget.DestinationId;
            if (selectedUv.X < crop.X || selectedUv.X > crop.Z || selectedUv.Y < crop.Y || selectedUv.Y > crop.W) {
                mapView.Reset();
                crop = defaultCrop;
                MapResetBounds = resetBounds = Vector4.Zero;
            }
        }
        MapCrop = crop;

        var (imageMin, imageMax, uv0, uv1) = AethernetMapLayout.Image(crop, min, size);
        var white = ImGui.GetColorU32(Vector4.One);
        list.PushClipRect(min, max, true);
        var whole = imageMin.X <= min.X + .5f && imageMin.Y <= min.Y + .5f && imageMax.X >= max.X - .5f
            && imageMax.Y >= max.Y - .5f;
        var feather = MapShape.FeatherWidth;
        if (whole && feather > 0 && !context.Config.MapCircle) {
            var origin = AethernetMapLayout.ToScreen(Vector2.Zero, crop, min, size);
            FeatheredMapDrawing.Draw(list, texture, origin, AethernetMapLayout.ToScreen(Vector2.One, crop, min, size) - origin,
                min, max, rounding, MathF.Max(.5f, feather));
        }
        else if (whole)
            list.AddImageRounded(texture.Handle, imageMin, imageMax, uv0, uv1, white, rounding);
        else
            list.AddImage(texture.Handle, imageMin, imageMax, uv0, uv1, white);
        if (context.Config is { IsGratis: true, LensTintsMap: true }
            && Lenses.Find(context.Config, context.Visibility.EffectiveLens).MapTint is { W: > 0 } tint)
            list.AddRectFilled(min, max, ImGui.GetColorU32(tint), rounding);

        var scales = AethernetMapLayout.ScaleMarkers(context.Config, size, s);
        var flatDestinations = MarkerVisual.UseFlatIcons;
        var destinationZoom = AethernetMapLayout.DestinationZoom(context.Config.Markers,
            defaultCrop.Z - defaultCrop.X, crop.Z - crop.X);
        DestinationSymbol? mainSymbol = null, shardSymbol = null;
        DestinationSymbol Symbol(bool main) => main
            ? mainSymbol ??= DestinationIcon(context, size, s, destinationZoom, flatDestinations, true)
            : shardSymbol ??= DestinationIcon(context, size, s, destinationZoom, flatDestinations, false);
        var kept = 0;
        for (var i = 0; i < mapMarkers.Count; i++) {
            var marker = mapMarkers[i];
            var centre = AethernetMapLayout.ToScreen(marker.Uv, crop, min, size);
            var symbol = Symbol(marker.Main);
            var half = symbol.HitDiameter / 2;
            if (half <= 0 || centre.X + half < min.X || centre.X - half > max.X
                || centre.Y + half < min.Y || centre.Y - half > max.Y)
                continue;
            mapMarkers[kept++] = marker;
            markerCentres.Add(centre);
            markerHitDiameters.Add(symbol.HitDiameter);
            drawnMarkers.Add(new(marker.Row, centre, symbol.Footprint));
        }
        mapMarkers.RemoveRange(kept, mapMarkers.Count - kept);
        mapMarkersFrame = ImGui.GetFrameCount();
        var hit = pointerOver && !dragging && !overReset ? AethernetMapLayout.HitTest(CollectionsMarshal.AsSpan(markerCentres),
            CollectionsMarshal.AsSpan(markerHitDiameters), pointer, s) : -1;
        var hitRow = hit >= 0 ? mapMarkers[hit].Row : null;
        paneHoverId = hitRow?.Entry.DestinationId ?? 0;
        paneChoosable = hitRow is { Enabled: true } ? hitRow.Entry : null;
        if (activated && CanChoose && hitRow is { Enabled: true })
            panePressedId = hitRow.Entry.DestinationId;
        if (clicked && !dragged && hitRow is { Enabled: true } && panePressedId == hitRow.Entry.DestinationId)
            Choose(hitRow, now);
        if (released) {
            panePressedId = 0;
            dragCandidate = dragging = resetPressed = false;
        }
        if ((hitRow is { Enabled: true } && !Busy) || overReset)
            ImGui.SetMouseCursor(ImGuiMouseCursor.Hand);
        DrawUsual(list, context, map, shown, crop, min, size, s, scales, pointerOver && !dragging && !overReset, pointer,
            hit >= 0);

        var lit = (!GamepadSelection ? hitRow?.Entry.DestinationId ?? listPointed?.DestinationId : null)
            ?? (hasSelection && SelectedIndex is >= 0 and var selected ? view.Choosable[selected].Entry.DestinationId : 0);
        MapLitId = lit;
        var litIndex = -1;
        var guideIndex = -1;
        for (var i = 0; i < mapMarkers.Count; i++) {
            var guided = GuideId != 0 && mapMarkers[i].Row.Entry.AetheryteId == GuideId;
            if (guided)
                guideIndex = i;
            if (mapMarkers[i].Row.Entry.DestinationId == lit && lit != 0) {
                litIndex = i;
                continue;
            }
            DrawMarker(list, mapMarkers[i], markerCentres[i], Symbol(mapMarkers[i].Main), false, guided, s, now);
        }
        if (litIndex >= 0)
            DrawMarker(list, mapMarkers[litIndex], markerCentres[litIndex], Symbol(mapMarkers[litIndex].Main), true,
                litIndex == guideIndex, s, now);
        if (guideIndex >= 0) {
            MapGuideDrawn = GuideId;
            DrawMarkerLabel(list, context, guideLabel, mapMarkers[guideIndex].Row, markerCentres[guideIndex],
                Symbol(mapMarkers[guideIndex].Main).Footprint, MapBounds, true, s);
        }
        if (litIndex >= 0)
            DrawMarkerLabel(list, context, litLabel, mapMarkers[litIndex].Row, markerCentres[litIndex],
                Symbol(mapMarkers[litIndex].Main).Footprint, MapBounds, litIndex == guideIndex, s);
        if (litIndex >= 0 && submitMapSelection == lit && mapMarkers[litIndex].Row is { Enabled: true } selection)
            Choose(selection, now);
        DrawUsualLabel(list, context, MapBounds, s);
        if (resetBounds.Z > resetBounds.X)
            DrawResetButton(list, context, resetBounds, overReset, overReset && resetPressed && held, s);
        DrawGamepadMapHint(list, min, max, resetBounds, s);
        list.PopClipRect();
        list.AddRect(min, max, ImGui.GetColorU32(GamepadMap ? GratisTheme.Crystal : GratisTheme.Border),
            rounding, ImDrawFlags.None, s);
    }

    private Vector4 ResetBounds(MapDrawContext context, Vector2 min, Vector2 max, float s) {
        if (!mapView.Active)
            return Vector4.Zero;
        using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push();
        var text = TextDrawing.Measure(ResetViewText);
        var inset = 8 * s;
        var width = text.X + 20 * s;
        var height = text.Y + 12 * s;
        return new(min.X + inset, max.Y - inset - height, min.X + inset + width, max.Y - inset);
    }

    private static void DrawResetButton(ImDrawListPtr list, MapDrawContext context, Vector4 bounds, bool hovered,
        bool pressed, float s) {
        var min = new Vector2(bounds.X, bounds.Y);
        var max = new Vector2(bounds.Z, bounds.W);
        var rounding = GratisTheme.Radius.Control * s;
        list.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(0, 0, 0, .55f)), rounding);
        list.AddRectFilled(min, max, ImGui.GetColorU32(new Vector4(1, 1, 1, pressed ? .24f : hovered ? .14f : .06f)), rounding);
        list.AddRect(min, max, ImGui.GetColorU32(hovered || pressed ? GratisTheme.Crystal with { W = .8f } : GratisTheme.Border),
            rounding, ImDrawFlags.None, s);
        using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push();
        var text = TextDrawing.Measure(ResetViewText);
        TextDrawing.Draw(list, min + (max - min - text) / 2,
            ImGui.GetColorU32(hovered || pressed ? GratisTheme.Primary : GratisTheme.Secondary), ResetViewText);
    }

    private void DrawMapPlaceholder(ImDrawListPtr list, MapDrawContext context, Vector2 min, Vector2 size, float s,
        string text) {
        using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push();
        var wrap = MathF.Max(1, size.X - 32 * s);
        var measured = TextDrawing.Measure(text, wrap);
        TextDrawing.Draw(list, min + (size - measured) / 2, ImGui.GetColorU32(GratisTheme.Secondary), text, wrap);
    }

    private static DestinationSymbol DestinationIcon(MapDrawContext context, Vector2 paneSize, float s, float zoom,
        bool flat, bool main) {
        var marker = main ? mainDestinationMarker : shardDestinationMarker;
        if (!flat) {
            var texture = context.GetIcon(marker.IconId);
            // Dalamud returns a transparent 4×4 texture while the shared icon loads.
            if (texture.Handle != default && texture.Size.X > 1 && texture.Size.Y > 1 && texture.Size != new Vector2(4)) {
                var size = AethernetMapLayout.LimitDestinationSize(texture.Size * (context.Config.IconScale * zoom), paneSize, s);
                return new(texture, size, MathF.Max(size.X, size.Y), null);
            }
        }
        var diameter = MarkerVisual.FlatSymbolSize(context.Config, context.GlobalScale, zoom, priority: true);
        // The contextual hub's outer ring extends beyond the nominal flat symbol diameter.
        var footprintRatio = main && context.Config.Markers.IconStyle != MarkerIconStyle.Shapes ? 1.56f : 1;
        var flatSize = AethernetMapLayout.LimitDestinationSize(new(diameter), paneSize, s, footprintRatio);
        return new(default, flatSize, flatSize.X * footprintRatio, marker);
    }

    private void DrawMarker(ImDrawListPtr list, PaneMarker marker, Vector2 centre, DestinationSymbol symbol,
        bool lit, bool guided, float s, double now) {
        var status = marker.Row.Status;
        var alpha = status is AethernetStatus.Available or AethernetStatus.Current ? 1f : .45f;
        if (Busy)
            alpha *= .55f;
        var size = symbol.Footprint;
        if (symbol.FlatMarker is { } flat)
            FlatMarkerDrawing.Symbol(list, centre, symbol.Size.X / 2, flat, alpha);
        else {
            list.AddCircleFilled(centre, symbol.HitDiameter / 2, ImGui.GetColorU32(new Vector4(0, 0, 0, .5f * alpha)));
            var half = symbol.Size / 2;
            list.AddImage(symbol.Texture.Handle, centre - half, centre + half, Vector2.Zero, Vector2.One,
                ImGui.GetColorU32(Vector4.One with { W = alpha }));
        }
        if (guided) {
            var pulse = GuidePulse(now);
            list.AddCircle(centre, size * DestinationPlateRadius + 5 * pulse * s,
                ImGui.GetColorU32(GratisTheme.Crystal with { W = .95f }), 0,
                2.5f * s);
        }
        if (status == AethernetStatus.Current) {
            list.AddCircle(centre, size * .66f, ImGui.GetColorU32(GratisTheme.WarmAccent), 0, 2 * s);
            Star(list, centre + new Vector2(size * .46f, -size * .46f), 6 * s, GratisTheme.WarmAccent);
        }
        if (lit)
            list.AddCircle(centre, size * DestinationOutlineRadius, ImGui.GetColorU32(GratisTheme.Crystal), 0, 2 * s);
    }

    private void DrawMarkerLabel(ImDrawListPtr list, MapDrawContext context, LabelCache cache, AethernetRow row,
        Vector2 centre, float size, Vector4 bounds, bool guided, float s) {
        if (!ReferenceEquals(cache.Row, row) || cache.Guided != guided) {
            cache.Row = row;
            cache.Guided = guided;
            cache.Text = Label(row, guided);
        }
        var clearance = size * DestinationOutlineRadius + s;
        if (guided)
            clearance = MathF.Max(clearance, size * DestinationPlateRadius + 6.25f * s);
        if (row.Status == AethernetStatus.Current)
            clearance = MathF.Max(clearance, size * .46f + 6 * s);
        cache.Bounds = DrawLabelPill(list, context, cache.Text, centre, 2 * clearance, bounds, s, out var drawn);
        cache.Drawn = drawn;
    }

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

    private static string Label(AethernetRow row, bool guided) {
        var name = row.Enabled || row.Reason.Length == 0 ? row.Shown : row.Shown + " (" + row.Reason + ")";
        return guided ? NextStopText + ": " + name : name;
    }
}
