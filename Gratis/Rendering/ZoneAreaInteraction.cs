using System.Numerics;
using Gratis.Classes;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

internal enum RegionPixel { Transparent, Visible, Loading, Unavailable }

internal sealed class ZoneAreaInteraction {
    private readonly record struct Target((ulong Key, long Session) View, uint Icon, uint Map);
    private readonly record struct Press(Target Target, Vector2 Position, int Frame);

    private MarkerInfo? hovered;
    private Press? press;
    public bool ForegroundHovered { get; set; }

    public void BeginFrame() {
        hovered = null;
        ForegroundHovered = false;
    }

    public void Observe(MarkerInfo marker, Vector2 origin, Vector2 size, ImDrawListPtr list) {
        var context = MapDrawContext.Current;
        if (context.ReportCapture)
            return;
        var mouse = ImGui.GetMousePos();
        // Start loading the mask as soon as the artwork is drawn, even before the pointer reaches it.
        var pixel = context.GetRegionPixel(marker.IconId, (mouse - origin) / size);
        if (context.WindowMoveInputBlocked || !ImGui.IsWindowHovered())
            return;
        var min = Vector2.Max(origin, list.GetClipRectMin());
        var max = Vector2.Min(origin + size, list.GetClipRectMax());
        if (mouse.X < min.X || mouse.Y < min.Y || mouse.X >= max.X || mouse.Y >= max.Y || !MapShape.Contains(mouse))
            return;
        // Regions are observed in drawing order. Transparent pixels leave the region underneath eligible.
        switch (pixel) {
            case RegionPixel.Visible: hovered = marker; break;
            case RegionPixel.Loading: hovered = null; break;
            case RegionPixel.Unavailable:
                var center = origin + size / 2;
                var half = ZoneAreaStyle.TargetHalf(context);
                // Preserve the old center target without assuming the rest of the texture is transparent.
                hovered = MapShape.Contains(center) && ImGui.IsMouseHoveringRect(center - half, center + half, false)
                    ? marker : null;
                break;
        }
    }

    public MarkerInfo? Update((ulong Key, long Session) view, bool blocked, out bool open) {
        open = false;
        // A press on blank map space gives ImGui's window its own active ID until release.
        if (blocked || ForegroundHovered || hovered is not { DataId: { } map } marker || !ImGui.IsWindowHovered()
            || ImGui.IsAnyItemHovered() || ImGui.IsMouseDragging(ImGuiMouseButton.Left)) {
            press = null;
            return null;
        }

        var target = new Target(view, marker.IconId, map);
        var frame = ImGui.GetFrameCount();
        var mouse = ImGui.GetMousePos();
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            press = new Press(target, mouse, frame);
        else if (press is { } previous) {
            var tolerance = 4 * MapDrawContext.Current.GlobalScale;
            var sameTarget = previous.Target == target && previous.Frame >= frame - 1
                && Vector2.DistanceSquared(mouse, previous.Position) <= tolerance * tolerance;
            open = sameTarget && ImGui.IsMouseReleased(ImGuiMouseButton.Left);
            press = sameTarget && ImGui.IsMouseDown(ImGuiMouseButton.Left) ? previous with { Frame = frame } : null;
        }
        return marker;
    }
}
