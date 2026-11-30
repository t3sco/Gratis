using System;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class AethernetPanel {
    private static readonly string[] Digits = ["", "1", "2", "3", "4", "5", "6", "7", "8", "9"];
    private string noMatchFor = "", noMatchText = "", countText = "";
    private int countFor = -1;

    private string CountText() {
        if (countFor != view.Total) {
            countFor = view.Total;
            countText = view.Total.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
        }
        return countText;
    }

    private void DrawGratis(double now) {
        var s = GratisTheme.ChromeScale;
        var list = ImGui.GetWindowDrawList();
        ImGui.PushID(opens);
        var fade = UiMotion.Visibility(ImGui.GetID("aethernet-window"), true);
        ImGui.PopID();
        using var alpha = FrameScopes.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * fade, true);
        var min = ImGui.GetWindowPos();
        var max = min + ImGui.GetWindowSize();
        WindowBounds = new(min.X, min.Y, max.X, max.Y);
        ImGui.PushClipRect(min - new Vector2(4 * s), max + new Vector2(4 * s), false);
        MapWindowDrawing.DrawSurface(list, min, max, GratisTheme.Radius.Popup * s);
        ImGui.PopClipRect();
        rows.Clear();
        HeadingsDrawn = 0;
        listPointed = null;
        GuideId = GuideTarget?.Invoke() ?? 0;
        GuideRowBounds = GuideChipBounds = Vector4.Zero;
        filterActive = ImGui.GetIO().WantTextInput;
        HandleKeys(now);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        try {
            DrawGratisContents(list, s, now);
        }
        finally { ImGui.PopStyleVar(); }
    }

    private void DrawGratisContents(ImDrawListPtr list, float s, double now) {
        var content = ImGui.GetContentRegionAvail().X;
        DrawTitle(list, content, s);
        // The pane takes whatever the list column leaves; a window too narrow for both shows the list alone.
        var paneWidth = Map is not null && view.Total > 0 ? AethernetMapLayout.PaneWidth(content, ColumnWidth(s), s) : 0;
        var width = paneWidth > 0 ? ColumnWidth(s) : content;
        var top = ImGui.GetCursorScreenPos();
        var height = ImGui.GetContentRegionAvail().Y;
        DrawCurrent(list, width, s);
        ImGui.Dummy(new(0, 8 * s));
        DrawFilter(width, s);
        ImGui.Dummy(new(0, 4 * s));
        var strip = StripText(now);
        var remaining = ImGui.GetContentRegionAvail();
        remaining.Y -= strip.Length > 0 ? 40 * s : 0;
        remaining.X = MathF.Max(1, remaining.X);
        AethernetEntry? hovered = null;
        if (remaining.Y > 8 * s)
            hovered = DrawList(new(width, remaining.Y), s, now);
        if (strip.Length > 0)
            DrawStrip(list, strip, width, s);
        if (paneWidth > 0 && Map is { } map)
            DrawMapPane(list, map, top + new Vector2(width + AethernetMapLayout.Gap * s, 0), new(paneWidth, height), s, now);
        else
            HideMap();
        UpdateHighlight(Target(hovered ?? paneChoosable), now);
    }

    private void DrawTitle(ImDrawListPtr list, float width, float s) {
        var context = MapDrawContext.Current;
        var origin = ImGui.GetCursorScreenPos();
        float titleWidth;
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
            titleWidth = TextDrawing.Measure(WindowTitle).X;
            TextDrawing.Draw(list, origin + new Vector2(2 * s, 7 * s), ImGui.GetColorU32(GratisTheme.Primary),
                WindowTitle);
        }
        if (view.Total > 0)
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push())
                PaletteRowDrawing.Pill(list, origin + new Vector2(titleWidth + 12 * s, 6 * s), CountText(),
                    GratisTheme.Secondary, s);
        ImGui.SetCursorScreenPos(new(origin.X + width - CloseSize * s, origin.Y));
        if (ChromeControls.IconButton("##aethernet-close", GratisIcons.X, "", new(CloseSize * s), s))
            Dismiss();
        CloseBounds = ItemBounds();
        ImGui.SetCursorScreenPos(origin + new Vector2(0, (CloseSize + 8) * s));
    }

    private void DrawCurrent(ImDrawListPtr list, float width, float s) {
        var context = MapDrawContext.Current;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, CardHeight * s);
        list.AddRectFilled(start, start + size, ImGui.GetColorU32(GratisTheme.WarmAccent with { W = .10f }),
            GratisTheme.Radius.Control * s);
        Star(list, start + new Vector2(20 * s, size.Y / 2), 7 * s, GratisTheme.WarmAccent);
        var textX = 40 * s;
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push())
            TextDrawing.Draw(list, start + new Vector2(textX, 7 * s), ImGui.GetColorU32(GratisTheme.Secondary),
                "Current location");
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
            var name = view.Current is { } here ? AethernetModel.DisplayName(here.Name) : "Unknown";
            TextDrawing.Draw(list, start + new Vector2(textX, 24 * s), ImGui.GetColorU32(GratisTheme.Primary),
                ChromeControls.FitLabel(name, MathF.Max(1, width - textX - 10 * s)));
        }
        ImGui.Dummy(size);
        CardBounds = ItemBounds();
    }

    // The filter box: the settings page's search look (a glyph inside), with the clear button beside it while there is
    // text. The button sits next to the box, not over it, so a click always reaches it.
    private void DrawFilter(float width, float s) {
        var start = ImGui.GetCursorScreenPos();
        var height = FieldHeight * s;
        var text = query;
        var filled = text.Length > 0;
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(32, 11) * s);
        ImGui.SetNextItemWidth(filled ? width - height - 4 * s : width);
#if GRATIS_PREVIEW
        ImGui.InputTextWithHint("##aethernet-filter", FilterHint, ref text, FilterCapacity);
#else
        ImGui.InputTextWithHint("##aethernet-filter", FilterHint, ref text, (int)FilterCapacity);
#endif
        ImGui.PopStyleVar();
        GratisIcons.Draw(ImGui.GetWindowDrawList(), start + new Vector2(16, 18) * s, GratisIcons.Search,
            GratisTheme.Secondary, 14 * s);
        FilterBounds = new(start.X, start.Y, start.X + width, start.Y + height);
        if (filled) {
            ImGui.SetCursorScreenPos(start + new Vector2(width - height, 0));
            if (ChromeControls.IconButton("##aethernet-clear", GratisIcons.X, "", new(height), s))
                text = "";
            ImGui.SetCursorScreenPos(start + new Vector2(0, height));
        }
        if (text != query) {
            query = text;
            Refresh();
        }
    }

    private AethernetEntry? DrawList(Vector2 size, float s, double now) {
        var context = MapDrawContext.Current;
        AethernetEntry? hovered = null;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 4 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, GratisTheme.Radius.Pill(new Vector2(4 * s)));
        using var dim = FrameScopes.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * .55f, Busy);
        // The child is as wide as the card plus the scrollbar, which sits in the window's padding, so a row is exactly
        // as wide as the card above it whether or not the list scrolls.
        UiMotion.Child("##aethernet-rows", new(size.X + 4 * s, size.Y),
            ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollWithMouse);
        try {
            var min = ImGui.GetWindowPos();
            ListBounds = new(min.X, min.Y, min.X + ImGui.GetWindowWidth(), min.Y + ImGui.GetWindowHeight());
            UiMotion.Scroll();
            if (view.Rows.Count == 0) {
                EmptyState.Draw(view.Total == 0 ? EmptyText : NoMatch(), EmptyFaces.Quest);
                return null;
            }
            var width = size.X;
            // Indexed loops: enumerating an interface list allocates every frame.
            for (var g = 0; g < view.Groups.Count; g++) {
                var group = view.Groups[g];
                DrawHeading(group.Title, width, s);
                for (var r = 0; r < group.Rows.Count; r++)
                    if (DrawRow(group.Rows[r], width, s, now) is { } entry)
                        hovered = entry;
            }
            return hovered;
        }
        finally {
            ImGui.EndChild();
            ImGui.PopStyleVar(4);
        }
    }

    private string NoMatch() {
        if (noMatchFor != query) {
            noMatchFor = query;
            noMatchText = $"Nothing matches \"{query}\".";
        }
        return noMatchText;
    }

    private void DrawHeading(string title, float width, float s) {
        var context = MapDrawContext.Current;
        var start = ImGui.GetCursorScreenPos();
        var height = HeadingHeight * s;
        ImGui.Dummy(new(width, height));
        HeadingsDrawn++;
        var list = ImGui.GetWindowDrawList();
        using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
        var size = TextDrawing.Measure(title);
        var at = start + new Vector2(4 * s, height - size.Y - 6 * s);
        TextDrawing.Draw(list, at, ImGui.GetColorU32(GratisTheme.Secondary), title);
        var line = at + new Vector2(size.X + 10 * s, size.Y / 2);
        if (line.X < start.X + width)
            list.AddLine(line, new(start.X + width, line.Y), ImGui.GetColorU32(GratisTheme.Border), s);
    }

    // Draws one row and returns its entry when the pointer is on a choosable one.
    private AethernetEntry? DrawRow(AethernetRow row, float width, float s, double now) {
        var context = MapDrawContext.Current;
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, RowHeight * s);
        // Keyed by the destination, not its slot in the game's list: when a refreshed list puts another entry in the
        // slot a press started on, that press does not carry over to it.
        var id = row.Entry.AetheryteId;
        ImGui.PushID((int)id);
        var clicked = ChromeControls.Button("##aethernet-row", size);
        if (ImGui.IsItemActivated())
            rowPressedId = id;
        var released = ImGui.IsItemDeactivated();
        var pointed = ImGui.IsItemHovered();
        if (pointed)
            listPointed = row.Entry;
        // A marker on the map pointed at counts as pointing at its row (as of the last frame: the map draws after the list).
        var hovered = pointed || row.Enabled && paneHoverId == row.Entry.AetheryteId;
        var pressed = ImGui.IsItemActive();
        var bounds = ItemBounds();
        bounds.W = MathF.Min(bounds.W, ImGui.GetWindowPos().Y + ImGui.GetWindowHeight());
        if (bounds.W > bounds.Y)
            rows.Add((row, bounds));
        var selected = row.Enabled && hasSelection && selectedId == row.Entry.AetheryteId;
        // A click is a press and a release on the same destination, and it must still be one that can be chosen.
        if (clicked && row.Enabled && rowPressedId == id)
            Choose(row, now);
        if (released && rowPressedId == id)
            rowPressedId = 0;
        if (selected && scrollToSelected) {
            UiMotion.ScrollToItem();
            scrollToSelected = false;
        }
        var guided = GuideId != 0 && id == GuideId;
        // The next stop of a guided journey scrolls into view once per visit; it is never selected for the player.
        if (guided && guideScrolledFor != id) {
            // A few frames at most: the list's own size is not known on the frame a window opens, so the first ask can
            // fall short. It ends as soon as the row is in view, and the player's own scrolling is never fought.
            var top = ImGui.GetWindowPos().Y;
            var itemTop = ImGui.GetItemRectMin().Y;
            var itemBottom = ImGui.GetItemRectMax().Y;
            // A window's first frame lays its items out empty; wait for a real row before judging.
            if (itemBottom - itemTop > 1) {
                if (itemTop >= top - 1 && itemBottom <= top + ImGui.GetWindowHeight() + 1 || ++guideScrollTries > GuideScrollFrames)
                    guideScrolledFor = id;
                else {
                    // The list's scroll state is keyed outside the row's id scope, so ask from outside it.
                    ImGui.PopID();
                    UiMotion.ScrollToItem();
                    ImGui.PushID((int)id);
                }
            }
        }
        if (ImGui.IsItemVisible()) {
            var list = ImGui.GetWindowDrawList();
            var live = row.Enabled && !Busy;
            PaletteRowDrawing.Background(list, start, size, context.Config.AccentColor, selected || pressed && live,
                hovered && live, s);
            if (selected)
                list.AddRect(start + new Vector2(2 * s), start + size - new Vector2(2 * s),
                    ImGui.GetColorU32(GratisTheme.Crystal), GratisTheme.Radius.Inner(GratisTheme.Radius.Control * s, 2 * s),
                    ImDrawFlags.None, s);
            if (guided)
                DrawGuideRow(list, start, size, s, now);
            DrawRowContents(list, row, start, size, s, live && (hovered || selected), guided);
            if (guided)
                GuideRowBounds = new(start.X, start.Y, start.X + size.X, start.Y + size.Y);
            // The "Next stop" chip explains itself; the rest of the row only explains a cut-off name.
            if (pointed && guided && guideChip.X < guideChip.Z && ImGui.IsMouseHoveringRect(new(guideChip.X, guideChip.Y),
                new(guideChip.Z, guideChip.W)))
                ChromeControls.Tooltip(GuideTip(row));
            else if (pointed && cutOff)
                ChromeControls.Tooltip(row.Shown);
        }
        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
        ImGui.Dummy(new(0, 4 * s));
        ImGui.PopID();
        return hovered && row.Enabled ? row.Entry : null;
    }

    private bool cutOff;

    // The journey's next stop, in the guide's own colour (the crystal accent it uses for its travel step on the map): a
    // soft fill and a breathing outline. Purely visual; what the row can do is still decided by its status.
    private static void DrawGuideRow(ImDrawListPtr list, Vector2 start, Vector2 size, float s, double now) {
        var pulse = .5f + .5f * MathF.Sin((float)now * 4);
        list.AddRectFilled(start, start + size, ImGui.GetColorU32(GratisTheme.Crystal with { W = .08f + .06f * pulse }),
            GratisTheme.Radius.Control * s);
        list.AddRect(start + new Vector2(s), start + size - new Vector2(s),
            ImGui.GetColorU32(GratisTheme.Crystal with { W = .55f + .4f * pulse }),
            GratisTheme.Radius.Inner(GratisTheme.Radius.Control * s, s), ImDrawFlags.None, 1.5f * s);
    }

    public string GuideTip(AethernetRow row) {
        if (guideTipFor != row.Entry.AetheryteId || guideTipStatus != row.Status) {
            guideTipFor = row.Entry.AetheryteId;
            guideTipStatus = row.Status;
            guideTip = row.Enabled ? $"Next step of your route to {row.Shown}. Click it to continue."
                : $"Next step of your route to {row.Shown}, but it can't be chosen now ({row.Reason}).";
        }
        return guideTip;
    }

    private void DrawRowContents(ImDrawListPtr list, AethernetRow row, Vector2 start, Vector2 size, float s,
        bool lifted, bool guided) {
        var context = MapDrawContext.Current;
        var muted = Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .22f);
        if (row.Number > 0) {
            var badge = new Vector2(18 * s);
            var min = start + new Vector2(10 * s, (size.Y - badge.Y) / 2);
            list.AddRectFilled(min, min + badge, ImGui.GetColorU32(lifted
                ? context.Config.AccentColor with { W = .28f } : new Vector4(1, 1, 1, .07f)),
                GratisTheme.Radius.Inner(GratisTheme.Radius.Control * s, 2 * s));
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
                var digit = Digits[row.Number];
                var measured = TextDrawing.Measure(digit);
                TextDrawing.Draw(list, min + (badge - measured) / 2,
                    ImGui.GetColorU32(lifted ? GratisTheme.Primary : GratisTheme.Secondary), digit);
            }
        }
        var centre = start + new Vector2(40 * s, size.Y / 2);
        switch (row.Status) {
            case AethernetStatus.Current:
                Star(list, centre, 6 * s, GratisTheme.WarmAccent with { W = .75f });
                break;
            case AethernetStatus.Available:
                Crystal(list, centre, 5 * s, GratisTheme.Crystal, true);
                break;
            default:
                Crystal(list, centre, 5 * s, GratisTheme.Secondary with { W = .7f }, false);
                break;
        }
        var chipWidth = 0f;
        if (row.Reason.Length > 0)
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
                var chip = Pill.Measure(row.Reason, PillFaces.PaletteRow, s);
                var ink = row.Status == AethernetStatus.Unattuned ? GratisTheme.WarmAccent : muted;
                PaletteRowDrawing.Pill(list, start + new Vector2(size.X - chip.X - 8 * s, (size.Y - chip.Y) / 2),
                    row.Reason, ink, s);
                chipWidth = chip.X + 8 * s;
            }
        if (guided)
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
                // Left of the reason chip when there is one, so a disabled next stop keeps saying why.
                var chip = Pill.Measure(NextStopText, PillFaces.PaletteRow, s);
                var right = chipWidth > 0 ? size.X - chipWidth - 4 * s : size.X - 8 * s;
                var at = start + new Vector2(right - chip.X, (size.Y - chip.Y) / 2);
                PaletteRowDrawing.Pill(list, at, NextStopText, GratisTheme.Crystal, s);
                guideChip = new(at.X, at.Y, at.X + chip.X, at.Y + chip.Y);
                GuideChipBounds = guideChip;
                chipWidth = size.X - (right - chip.X);
            }
        var textX = 58 * s;
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
            var name = ChromeControls.FitLabel(row.Shown, MathF.Max(1, size.X - textX - chipWidth - 10 * s));
            cutOff = name != row.Shown;
            TextDrawing.Draw(list, start + new Vector2(textX, (size.Y - ImGui.GetFontSize()) / 2),
                ImGui.GetColorU32(row.Enabled ? GratisTheme.Primary : GratisTheme.Secondary), name);
        }
    }

    private string StripText(double now) {
        if (Busy)
            return SentText;
        return message.Length > 0 && now - messageAt < MessageSeconds ? message : "";
    }

    // One line under the list: "Travelling..." once a request is sent, or the reason the last action did not go.
    private static void DrawStrip(ImDrawListPtr list, string text, float width, float s) {
        var context = MapDrawContext.Current;
        ImGui.Dummy(new(0, 6 * s));
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, 32 * s);
        var travelling = text == SentText;
        var tint = travelling ? GratisTheme.Crystal : GratisTheme.WarmAccent;
        list.AddRectFilled(start, start + size, ImGui.GetColorU32(tint with { W = .12f }),
            GratisTheme.Radius.Control * s);
        Crystal(list, start + new Vector2(16 * s, size.Y / 2), 4 * s, tint, true);
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push())
            TextDrawing.Draw(list, start + new Vector2(30 * s, (size.Y - ImGui.GetFontSize()) / 2),
                ImGui.GetColorU32(GratisTheme.Primary),
                ChromeControls.FitLabel(text, MathF.Max(1, width - 40 * s)));
        ImGui.Dummy(size);
    }

    // The game's crystal: a small cut diamond with a lighter upper facet.
    private static void Crystal(ImDrawListPtr list, Vector2 centre, float radius, Vector4 tint, bool filled) {
        var top = centre - new Vector2(0, radius * 1.3f);
        var right = centre + new Vector2(radius * .9f, 0);
        var bottom = centre + new Vector2(0, radius * 1.3f);
        var left = centre - new Vector2(radius * .9f, 0);
        if (!filled) {
            list.AddQuad(top, right, bottom, left, ImGui.GetColorU32(tint), 1.3f);
            return;
        }
        list.AddQuadFilled(top, right, bottom, left, ImGui.GetColorU32(tint));
        list.AddTriangleFilled(top, centre, left, ImGui.GetColorU32(new Vector4(1, 1, 1, .35f * tint.W)));
    }

    private static void Star(ImDrawListPtr list, Vector2 centre, float radius, Vector4 tint) {
        var colour = ImGui.GetColorU32(tint);
        Span<Vector2> points = stackalloc Vector2[10];
        for (var i = 0; i < 10; i++) {
            var angle = -MathF.PI / 2 + i * MathF.PI / 5;
            var r = i % 2 == 0 ? radius : radius * .45f;
            points[i] = centre + new Vector2(MathF.Cos(angle), MathF.Sin(angle)) * r;
        }
        for (var i = 0; i < 10; i++)
            list.AddTriangleFilled(centre, points[i], points[(i + 1) % 10], colour);
    }

    private static Vector4 ItemBounds() {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        return new(min.X, min.Y, max.X, max.Y);
    }
}
