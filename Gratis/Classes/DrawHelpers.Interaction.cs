using System;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif
using Gratis.Rendering;

namespace Gratis.Classes;

public static partial class DrawHelpers {
    private static (uint Icon, uint Data) zonePress;
    private static Vector2 zonePressAt;
    private static int zonePressFrame;

    private static void ProcessZoneClick(MarkerInfo marker, global::System.Action open) {
        var key = (marker.IconId, marker.DataId ?? 0);
        var frame = ImGui.GetFrameCount();
        if (ImGui.IsItemClicked(ImGuiMouseButton.Left)) {
            zonePress = key;
            zonePressAt = ImGui.GetMousePos();
            zonePressFrame = frame;
            return;
        }

        if (zonePress != key || zonePressFrame < frame - 1)
            return;
        var tolerance = 4 * MapDrawContext.Current.GlobalScale;
        if (ImGui.IsMouseDragging(ImGuiMouseButton.Left)
            || Vector2.DistanceSquared(ImGui.GetMousePos(), zonePressAt) > tolerance * tolerance) {
            zonePress = default;
            return;
        }
        if (ImGui.IsMouseReleased(ImGuiMouseButton.Left)) {
            zonePress = default;
            if (ImGui.IsItemHovered())
                open();
        }
        else if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            zonePressFrame = frame;
        else
            zonePress = default;
    }

    private static void ProcessInteractions(MarkerInfo marker, bool clickOnRelease = false) {
        var context = MapDrawContext.Current;
        if (context.Config is { IsGratis: true, GratisContextMenu: true }) {
            context.ContextMenu.Observe(marker);
            if (ImGui.IsItemClicked(ImGuiMouseButton.Right))
                return;
        }
        if (!context.ContextMenu.FlagShortcutPressed && marker is { OnRightClicked: { } rightClickAction }
            && ImGui.IsItemClicked(ImGuiMouseButton.Right)) {
            rightClickAction.Invoke();
        }

        if (marker is { OnLeftClicked: { } leftClickAction }) {
            if (clickOnRelease)
                ProcessZoneClick(marker, leftClickAction);
            else if (ImGui.IsItemClicked(ImGuiMouseButton.Left))
                leftClickAction.Invoke();
        }
    }

    private readonly record struct HoverTextKey(uint Scope, uint Icon, MarkerType Type, uint? ObjectiveId,
        uint? DataId, int X, int Y);
    private static HoverTextKey? hoverTextKey;
    private static string hoverTextTitle = "", hoverTextBody = "";
    private static double hoverTextAt;

    internal static void ProcessZoneAreaInteraction((ulong Key, long Session) view, bool blocked) {
        var context = MapDrawContext.Current;
        if (context.ZoneAreas.Update(view, blocked, out var open) is not { } marker)
            return;
        marker.IsHovered = true;
        DrawTooltip(marker, regionHovered: true);
        if (open)
            marker.OnLeftClicked?.Invoke();
    }

    private static unsafe void DrawTooltip(MarkerInfo marker, bool regionHovered = false) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.MarkerTooltip);
        if (MapDrawContext.Current.ReportCapture)
            return;
        var isActivatedViaRadius = false;

        if (!regionHovered && marker is { Radius: { } sameRadius and > 1.0f }) {
            var center = marker.Position + marker.Offset + ImGui.GetWindowPos();
            var radius = sameRadius * marker.Scale * MapDrawContext.Current.MapSizeFactor;

            if (MapDrawContext.Current.IsRadiusHovered(center, radius)
                && (MapShape.FeatherWidth <= 0
                    || MapShape.ContainsSymbol(center, new Vector2(radius + MapDrawContext.Current.GlobalScale))
                        && MapShape.Contains(ImGui.GetMousePos()))) {
                isActivatedViaRadius = true;
            }
        }

        if (regionHovered || isActivatedViaRadius || ImGui.IsItemHovered()) {
            if (!regionHovered && !ZoneAreaStyle.IsZoneArea(marker))
                MapDrawContext.Current.ZoneAreas.ForegroundHovered = true;
            using var textFont = MapDrawContext.Current.Config.IsGratis
                ? MapDrawContext.Current.GetChromeFont(14 * MapDrawContext.Current.GlobalScale, ChromeFontRole.Body)?.Push()
                : null;
            if (MapDrawContext.Current.Config.IsGratis && MapDrawContext.Current.Config.HoverCardStyle == 0) {
                string title, body;
                using (BenchmarkProbe.Measure(BenchmarkSection.HoverText)) {
                    if (PlayerDrawing.IsPlayerMarker(marker)) {
                        title = marker.PrimaryText?.Invoke() ?? "";
                        body = marker.FateProgress?.Text ?? marker.SecondaryText?.Invoke() ?? "";
                    }
                    else {
                        var cacheKey = new HoverTextKey(ImGui.GetID("flat-marker"), marker.IconId, marker.MarkerType,
                            marker.ObjectiveId, marker.DataId, (int)global::System.MathF.Round(marker.Position.X),
                            (int)global::System.MathF.Round(marker.Position.Y));
                        var now = ImGui.GetTime();
                        if (marker.Source != Rendering.MapMarkerSource.ObjectTable && cacheKey == hoverTextKey
                            && now - hoverTextAt < .25) {
                            title = hoverTextTitle;
                            body = hoverTextBody;
                        }
                        else {
                            title = marker.PrimaryText?.Invoke() ?? "";
                            var label = FlatMarkerDrawing.Label(marker);
                            var secondary = marker.FateProgress?.Text ?? marker.SecondaryText?.Invoke();
                            body = string.IsNullOrWhiteSpace(secondary) ? label
                                : NamesCategory(secondary, label) ? secondary : $"{label}\n{secondary}";
                            hoverTextKey = cacheKey;
                            hoverTextAt = now;
                            hoverTextTitle = title;
                            hoverTextBody = body;
                        }
                    }
                }
                if (title.Length > 0)
                    using (BenchmarkProbe.Measure(BenchmarkSection.HoverQueue))
                        HoverCardDrawing.Draw(null, title, body, FlatMarkerDrawing.Category(marker), marker);
                return;
            }
            if (marker.PrimaryText?.Invoke() is { Length: > 0 } primaryText) {
                using var popupStyle = MapDrawContext.Current.Config.IsGratis ? PopupSurface.Push(PopupFaces.Chrome) : (PopupSurface.Scope?)null;
                ImGui.SetNextWindowViewport(ImGui.GetWindowViewport().ID);
                ImGui.BeginTooltip();
                if (MapDrawContext.Current.Config.IsGratis) {
                    UiMotion.DrawPopupEdge(GratisTheme.ChromeScale);
                    PopupDiagnostics.Capture("marker-tooltip", GratisTheme.Radius.Popup * GratisTheme.ChromeScale);
                }

                ImGui.Image(MapDrawContext.Current.GetIcon(marker.IconId).Handle,
                    new Vector2(32.0f) * MapDrawContext.Current.GlobalScale);

                ImGui.SameLine();
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + 7.5f * MapDrawContext.Current.GlobalScale);
                var cursorPosition = ImGui.GetCursorPos();
                ImGui.Text(primaryText);

                if ((MapDrawContext.Current.Config.IsGratis ? marker.FateProgress?.Text ?? marker.SecondaryText?.Invoke()
                    : marker.SecondaryText?.Invoke()) is { Length: > 0 } secondaryText) {
                    ImGui.SameLine();
                    ImGui.SetCursorPos(cursorPosition);
                    ImGui.PushStyleColor(ImGuiCol.Text, new Vector4(128 / 255.0f, 128 / 255.0f, 128 / 255.0f, 1));
                    ImGui.TextUnformatted($"\n{secondaryText}");
                    ImGui.PopStyleColor();
                }
                ImGui.EndTooltip();
            }
        }
    }

    private static bool NamesCategory(string secondary, string label) {
        var text = secondary.AsSpan();
        var category = label.AsSpan();
        foreach (var part in category.Split(" / "))
            if (text.Contains(category[part], StringComparison.OrdinalIgnoreCase))
                return true;
        return false;
    }
}
