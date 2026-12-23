using System.Collections.Generic;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif
using Math = global::System.Math;
using MathF = global::System.MathF;

namespace Gratis.Rendering;

public static class HoverCardDrawing {
    private const int MaxRows = 4;
    private const uint MotionId = 0xfac31102;
    private readonly record struct Entry(string? Key, string Title, string? Secondary, MarkerCategory? Category,
        Classes.MarkerInfo? Marker);

    private sealed class Columns {
        public string? Source;
        public bool Active;
        public string[] Left = [], Right = [];
    }

    private static readonly List<Entry> queued = [], shown = [];
    private static readonly Columns[] columns = [new(), new(), new(), new()];
    private readonly record struct Row(Entry Entry, float Swatch, Vector2 Primary, Vector2 Secondary) {
        public float Height(float scale) => Primary.Y + (Secondary.Y > 0 ? 4 * scale + Secondary.Y : 0);
    }
    private static readonly Row[] layout = new Row[MaxRows];
    private static MapDrawContext? owner;
    private static int queuedFrame = -1;
    private static Vector2 mouse;
    public static int Rows { get; private set; }

    private static int Rank(MarkerCategory? category) => category switch {
        MarkerCategory.Objective => 0,
        MarkerCategory.Transport => 1,
        MarkerCategory.Link => 2,
        MarkerCategory.Service => 3,
        MarkerCategory.Poi or MarkerCategory.Auto or null => 4,
        _ => 5,
    };

    public static void Draw(string? key, string title, string? secondary = null, MarkerCategory? category = null,
        Classes.MarkerInfo? marker = null) {
        var context = MapDrawContext.Current;
        context.HoverCardFrame = ImGui.GetFrameCount();
        var attuned = AetheryteAttunement.Status(context.Config, marker);
        if (attuned.HasValue)
            secondary = (attuned.Value ? "Attuned" : "Not yet attuned")
                + (string.IsNullOrWhiteSpace(secondary) ? "" : "\n" + secondary);
        if (marker != null && context.Assistance?.HoverTransport(marker, title) == true)
            return;
        if (queuedFrame != ImGui.GetFrameCount() || !ReferenceEquals(owner, context)) {
            queued.Clear();
            queuedFrame = ImGui.GetFrameCount();
            owner = context;
        }
        foreach (var other in queued)
            if (marker != null ? ReferenceEquals(other.Marker, marker) : other.Marker == null && other.Key == key)
                return;
        queued.Add(new(key, title, secondary, category, marker));
    }

    public static void DrawTail() {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.HoverCard);
        if (!ReferenceEquals(owner, MapDrawContext.Current))
            return;
        if (queuedFrame == ImGui.GetFrameCount() && queued.Count > 0) {
            shown.Clear();
            shown.AddRange(queued);
            shown.Sort((a, b) => Rank(a.Category).CompareTo(Rank(b.Category)));
            mouse = ImGui.GetMousePos();
            Render(false);
            return;
        }
        if (shown.Count == 0)
            return;
        if (UiMotion.Visibility(MotionId, false) <= .001f) {
            shown.Clear();
            return;
        }
        Render(true);
    }

    private static void Render(bool tail) {
        var context = MapDrawContext.Current;
        context.Chrome.Reveal(ImGui.GetTime());
        var scale = GratisTheme.ChromeScale;
        var fade = UiMotion.Visibility(MotionId, !tail);
        var viewport = ImGui.GetWindowViewport();
        var margin = new Vector2(GratisTheme.Inset * scale);
        var available = Vector2.Max(new Vector2(1), viewport.Size - margin * 2);
        var padding = new Vector2(12 * scale);
        var titleSize = 14 * scale;
        var secondarySize = 12 * scale;
        var rowGap = 10 * scale;
        var position = mouse + new Vector2(24, 24 + (UiMotion.Full ? 4 * (1 - fade) : 0)) * scale;
        var above = mouse.Y - 24 * scale - viewport.Pos.Y - margin.Y;
        var below = viewport.Pos.Y + viewport.Size.Y - margin.Y - position.Y;
        var minimum = titleSize + rowGap + secondarySize;
        padding.Y = Math.Clamp((available.Y - minimum) / 2, 0, padding.Y);
        var budget = Math.Min(available.Y - padding.Y * 2,
            Math.Max(minimum, Math.Max(above, below) - padding.Y * 2));
        var rows = 0;
        Rows = shown.Count;
        var height = 0f;
        for (var i = 0; i < Math.Min(shown.Count, MaxRows); i++) {
            var entry = shown[i];
            var swatch = context.Config.HoverCardSwatch && entry.Category.HasValue ? 24 * scale : 0;
            var wrap = Math.Max(1, Math.Min(300 * scale, available.X - padding.X * 2 - swatch));
            Vector2 primary, secondary;
            using (context.GetChromeFont(titleSize, ChromeFontRole.Title)?.Push())
                primary = MeasureText(titleSize, entry.Title, wrap);
            var split = Split(i, entry.Secondary);
            using (context.GetChromeFont(secondarySize, ChromeFontRole.Body)?.Push())
                secondary = string.IsNullOrEmpty(entry.Secondary) ? Vector2.Zero
                    : split ? MeasureColumns(i, secondarySize, wrap, scale)
                    : MeasureText(secondarySize, entry.Secondary, wrap);
            layout[i] = new(entry, swatch, primary, secondary);
            height += layout[i].Height(scale) + (i > 0 ? rowGap : 0);
            rows++;
            if (height > budget) break;
        }
        var more = "";
        var width = 0f;
        var trimmed = false;
        if (rows < shown.Count || height > budget) {
            var bodyBudget = budget - rowGap - secondarySize;
            while (rows > 1 && height > bodyBudget)
                height -= rowGap + layout[--rows].Height(scale);
            if (height > bodyBudget) {
                trimmed = true;
                layout[0] = TrimFirst(layout[0], bodyBudget, titleSize, secondarySize, scale);
                height = layout[0].Height(scale);
            }
            var hidden = shown.Count - rows;
            more = hidden == 0 ? "…" : trimmed ? $"…  +{hidden} more here" : $"+{hidden} more here";
            using (context.GetChromeFont(secondarySize, ChromeFontRole.Body)?.Push()) {
                var moreSize = MeasureText(secondarySize, more);
                width = moreSize.X;
                height += rowGap + moreSize.Y;
            }
        }
        for (var i = 0; i < rows; i++)
            width = Math.Max(width, Math.Max(layout[i].Primary.X, layout[i].Secondary.X) + layout[i].Swatch);
        var size = Vector2.Min(new Vector2(width, height) + padding * 2, available);
        if (position.Y + size.Y > viewport.Pos.Y + viewport.Size.Y - margin.Y)
            position.Y = mouse.Y - size.Y - 24 * scale;
        position = Vector2.Clamp(position, viewport.Pos + margin, viewport.Pos + viewport.Size - margin - size);
        var list = ImGui.GetForegroundDrawList();
        using var titleFont = context.GetChromeFont(titleSize, ChromeFontRole.Title)?.Push();
        DrawBinding.PushFontTexture(list);
        MapWindowDrawing.DrawSurface(list, position, position + size, GratisTheme.Radius.Card * scale, fade,
            surfaceOpacity: 1);
        list.PushClipRect(position, position + size, true);
        var y = position.Y + padding.Y;
        for (var i = 0; i < rows; i++) {
            var (entry, swatch, primary, secondary) = layout[i];
            if (i > 0) {
                var line = y - rowGap / 2;
                list.AddLine(new(position.X + padding.X, line), new(position.X + size.X - padding.X, line),
                    ImGui.GetColorU32(GratisTheme.Secondary with { W = .18f * fade }), scale);
            }
            if (trimmed)
                list.PushClipRect(position, new(position.X + size.X, y + layout[i].Height(scale)), true);
            DrawRow(list, entry, new(position.X + padding.X, y), swatch, primary.Y, secondary.Y, fade, scale,
                titleSize, secondarySize, Math.Max(1, Math.Min(300 * scale, available.X - padding.X * 2 - swatch)), i,
                size.X - padding.X * 2 - swatch);
            if (trimmed) list.PopClipRect();
            y += layout[i].Height(scale) + rowGap;
        }
        if (more.Length > 0)
            using (context.GetChromeFont(secondarySize, ChromeFontRole.Body)?.Push())
                DrawText(list, secondarySize, new(position.X + padding.X, y),
                    ImGui.GetColorU32(GratisTheme.Secondary with { W = fade }), more);
        list.PopClipRect();
        DrawBinding.PopTexture(list);
    }

    private static Row TrimFirst(Row row, float budget, float titleSize, float secondarySize, float scale) {
        var title = Math.Min(row.Primary.Y, Math.Max(1, MathF.Floor(budget / titleSize)) * titleSize);
        var remaining = Math.Max(0, budget - title - 4 * scale);
        var secondary = columns[0].Active ? remaining
            : Math.Min(row.Secondary.Y, MathF.Floor(remaining / secondarySize) * secondarySize);
        return row with {
            Primary = new(row.Primary.X, title),
            Secondary = secondary > 0 ? new(row.Secondary.X, secondary) : Vector2.Zero,
        };
    }

    private static void DrawRow(ImDrawListPtr list, Entry entry, Vector2 origin, float swatch, float titleHeight,
        float secondaryHeight, float fade, float scale, float titleSize, float secondarySize, float wrap, int row,
        float columnWidth) {
        var context = MapDrawContext.Current;
        var marker = entry.Marker;
        var text = origin + new Vector2(swatch, 0);
        if (context.Config.HoverCardSwatch && swatch > 0 && entry.Category is { } shape) {
            var center = origin + new Vector2(7, 7) * scale;
            if (marker != null && MarkerVisual.UseFlatMarker(marker))
                FlatMarkerDrawing.Symbol(list, center, 7 * scale, marker, fade);
            else if (marker != null) {
                var icon = context.GetIcon(marker.IconId);
                list.AddImage(icon.Handle, center - new Vector2(8 * scale), center + new Vector2(8 * scale),
                    Vector2.Zero, Vector2.One,
                    ImGui.GetColorU32(Vector4.One with { W = fade }));
            }
            else
                FlatMarkerDrawing.Shape(list, center, 6 * scale, shape, FlatMarkerDrawing.Color(shape), fade);
        }
        DrawText(list, titleSize, text, ImGui.GetColorU32(GratisTheme.Primary with { W = fade }),
            entry.Title, wrap);
        if (secondaryHeight <= 0 || string.IsNullOrEmpty(entry.Secondary))
            return;
        using var secondaryFont = context.GetChromeFont(secondarySize, ChromeFontRole.Body)?.Push();
        var at = text + new Vector2(0, titleHeight + 4 * scale);
        if (columns[row].Active) {
            DrawColumns(list, row, at, columnWidth, secondaryHeight, secondarySize, wrap, scale, fade);
            return;
        }
        DrawText(list, secondarySize, at, ImGui.GetColorU32(GratisTheme.Secondary with { W = fade }),
            entry.Secondary, wrap);
    }

    private static bool Split(int row, string? text) {
        var cache = columns[row];
        cache.Active = text != null && text.Contains('	');
        if (!cache.Active || cache.Source == text)
            return cache.Active;
        cache.Source = text;
        var lines = text!.Split('\n');
        cache.Left = new string[lines.Length];
        cache.Right = new string[lines.Length];
        for (var i = 0; i < lines.Length; i++) {
            var tab = lines[i].IndexOf('	');
            cache.Left[i] = tab < 0 ? lines[i] : lines[i][..tab];
            cache.Right[i] = tab < 0 ? "" : lines[i][(tab + 1)..];
        }
        return true;
    }

    private static float ColumnTop(Columns cache, int line, float scale) => line == 0 ? 0
        : (cache.Right[line].Length > 0 && cache.Right[line - 1].Length == 0 ? 6 : 2) * scale;

    private static Vector2 MeasureColumns(int row, float size, float wrap, float scale) {
        var cache = columns[row];
        var total = Vector2.Zero;
        for (var i = 0; i < cache.Left.Length; i++) {
            var left = cache.Left[i].Length > 0 ? MeasureText(size, cache.Left[i], wrap) : Vector2.Zero;
            var pill = cache.Right[i].Length > 0 ? Pill.Measure(cache.Right[i], PillFaces.Tag, scale) : Vector2.Zero;
            total.X = Math.Max(total.X, left.X + (pill.X > 0 ? 18 * scale + pill.X : 0));
            total.Y += ColumnTop(cache, i, scale) + Math.Max(left.Y, pill.Y);
        }
        return total;
    }

    private static void DrawColumns(ImDrawListPtr list, int row, Vector2 origin, float width, float availableHeight,
        float size, float wrap, float scale, float fade) {
        var cache = columns[row];
        var colour = ImGui.GetColorU32(GratisTheme.Secondary with { W = fade });
        var y = origin.Y;
        for (var i = 0; i < cache.Left.Length; i++) {
            y += ColumnTop(cache, i, scale);
            var left = cache.Left[i].Length > 0 ? MeasureText(size, cache.Left[i], wrap) : Vector2.Zero;
            var pill = cache.Right[i].Length > 0 ? Pill.Measure(cache.Right[i], PillFaces.Tag, scale) : Vector2.Zero;
            var height = Math.Max(left.Y, pill.Y);
            if (y + height > origin.Y + availableHeight + .01f) break;
            if (left.X > 0)
                DrawText(list, size, new(origin.X, y + (height - left.Y) / 2), colour, cache.Left[i], wrap);
            if (pill.X > 0)
                Pill.Draw(list, new(origin.X + width - pill.X, y + (height - pill.Y) / 2), cache.Right[i],
                    PillFaces.Tag, scale, alpha: fade);
            y += height;
        }
    }

    private static Vector2 MeasureText(float size, string text, float wrap = 0) {
        using var fallback = TextDrawing.PushFallback(text);
        return DrawBinding.MeasureText(size, text, wrap);
    }

    private static void DrawText(ImDrawListPtr list, float size, Vector2 position, uint colour, string text,
        float wrap = 0) {
        using var fallback = TextDrawing.PushFallback(text);
        DrawBinding.PushFontTexture(list);
        try {
            list.AddText(ImGui.GetFont(), size, position, colour, text, wrap);
        }
        finally {
            DrawBinding.PopTexture(list);
        }
    }
}
