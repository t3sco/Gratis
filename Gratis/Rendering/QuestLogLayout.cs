using System;
using System.Numerics;

namespace Gratis.Rendering;

public readonly record struct QuestLogLayout(Vector4 Toggle, Vector4 Panel, bool Compact) {
    private const float MinimumAdjacentPanelWidth = 220;

    public Vector4 Detail { get; init; }
    public bool DetailOverlay { get; init; }
    internal bool ReservePanel { get; init; }

    internal static QuestLogLayout ForHost(IMapWindowHost host, Vector2 position, Vector2 size, float width,
        out float minimumX, out float safeWidth) {
        var (min, max) = ChromeLayout.RawSafeBounds(position, size);
        var s = GratisTheme.ChromeScale;
        safeWidth = max.X - min.X;
        if (max.Y - min.Y < 114 * s || safeWidth < 96 * s) {
            var extra = MathF.Ceiling(GratisTheme.Inset * s) - MathF.Ceiling(GratisTheme.Grid * s);
            min -= new Vector2(extra);
            max += new Vector2(extra);
        }
        minimumX = min.X;
        var top = min.Y;
        if (host.Config.MoveHandle) {
            var (shapeMin, shapeMax) = Gratis.Classes.MapShape.Bounds(position, size);
            var handle = MoveHandleMath.Geometry(shapeMin, shapeMax, host.Config.MapCircle, MapDrawContext.Current.GlobalScale);
            top = MathF.Max(top, MathF.Ceiling(handle.HitMax.Y + GratisTheme.Gap * s));
        }
        var layout = Resolve(min, max, top, width, s);
        if (layout.Panel.W - layout.Panel.Y >= 244 * s)
            return layout;
        var bottom = max.Y;
        var toolbarStep = GratisTheme.ToolbarHeight + GratisTheme.Gap;
        if (host.Config.ToolbarAnchor >= ChromeAnchor.BottomLeft
            && safeWidth >= (MapToolbarDrawing.CollapsedWidth(2) + ChromeLayout.CornerButtons(MapDrawContext.Current, safeWidth) * toolbarStep) * s)
            bottom -= toolbarStep * s;
        bottom = MathF.Max(layout.Panel.W, MathF.Min(bottom, layout.Panel.Y + 200 * s));
        return layout with {
            ReservePanel = true, Panel = layout.Panel with { W = bottom }, Detail = layout.Detail with { W = bottom }
        };
    }

    internal Vector4 ToggleAt(int index) {
        var shift = index * (Panel.Y - Toggle.Y);
        return Toggle with { X = Toggle.X - shift, Z = Toggle.Z - shift };
    }

    internal Vector4 BesidePinnedQuestLog(MapDrawContext context, MapDrawingConfig config, float minimumX,
        out bool room) {
        room = true;
        if (!config.QuestLogPinned || context.QuestLogSource == null || context.IsPvP)
            return Panel;
        var scale = GratisTheme.ChromeScale;
        var gap = GratisTheme.Gap * scale;
        var right = Panel.Z;
        var quest = context.QuestLog.Bounds;
        if (quest.Z > quest.X)
            right = MathF.Min(right, quest.X - gap);
        var detail = context.QuestLog.DetailBounds;
        if (detail.Z > detail.X)
            right = MathF.Min(right, detail.X - gap);
        if (right >= Panel.Z)
            return Panel;
        var width = MathF.Min(Panel.Z - Panel.X, right - minimumX);
        room = width >= MinimumAdjacentPanelWidth * scale;
        return Panel with { X = right - MathF.Max(0, width), Z = right };
    }

    public static QuestLogLayout Resolve(Vector2 min, Vector2 max, float top, float width, float scale) {
        var tight = max.Y - top < 114 * scale || max.X - min.X < 96 * scale;
        var gap = (tight ? GratisTheme.Grid : GratisTheme.Gap) * scale;
        var button = (tight ? 24 : GratisTheme.ToolbarHeight) * scale;
        var toggle = new Vector4(MathF.Max(min.X, max.X - button), top, max.X, top + button);
        var available = MathF.Max(1, max.X - min.X);
        var compact = available < (width + 240) * scale;
        var actual = MathF.Min(available, (compact ? MathF.Min(width, 288) : width) * scale);
        var y = MathF.Min(max.Y, top + button + gap);
        var bottom = MathF.Max(y, max.Y - (BottomCardsDrawing.Height * scale + gap));
        var panel = new Vector4(max.X - actual, y, max.X, bottom);
        var detailWidth = MathF.Min(360 * scale, available);
        var overlay = available < actual + gap + detailWidth + 160 * scale;
        var detail = overlay ? panel : new Vector4(panel.X - gap - detailWidth, y, panel.X - gap, bottom);
        return new(toggle, panel, compact) {
            Detail = detail, DetailOverlay = overlay,
        };
    }

    public QuestLogLayout AvoidChrome(Vector4 toolbar, Vector4 title, Vector4 coordinates, float scale, bool withDetail = false) {
        var top = Panel.Y;
        var bottom = Panel.W;
        var left = withDetail ? MathF.Min(Panel.X, Detail.X) : Panel.X;
        var right = Panel.Z;
        var compact = ReservePanel;
        var middle = (top + bottom) / 2;
        void Reserve(Vector4 bounds) {
            var gap = (compact && bounds == toolbar && bounds.W - bounds.Y <= 24 * scale + .01f
                ? GratisTheme.Grid : GratisTheme.Gap) * scale;
            if (bounds.Z <= bounds.X || bounds.W <= bounds.Y
                || compact && (bounds.Z + gap <= left || bounds.X - gap >= right))
                return;
            if ((bounds.Y + bounds.W) / 2 < middle)
                top = MathF.Max(top, bounds.W + gap);
            else
                bottom = MathF.Min(bottom, bounds.Y - gap);
        }
        Reserve(toolbar);
        Reserve(title);
        Reserve(coordinates);
        bottom = MathF.Max(top, bottom);
        return this with { Panel = Panel with { Y = top, W = bottom }, Detail = Detail with { Y = top, W = bottom } };
    }
}
