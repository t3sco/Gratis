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
    private bool rowWasPointed, drewFullMap, housingPointerEngaged;

    private string CountText() {
        if (countFor != view.Total) {
            countFor = view.Total;
            countText = view.Total.ToString(global::System.Globalization.CultureInfo.InvariantCulture);
        }
        return countText;
    }

    private void DrawGratis(double now) {
        var s = LayoutScale(ImGui.GetMainViewport().Size);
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
        FilterBounds = ListBounds = Vector4.Zero;
        rowWasPointed = listPointed is not null;
        listPointed = null;
        GuideId = GuideTarget?.Invoke() ?? 0;
        GuideRowBounds = GuideChipBounds = Vector4.Zero;
        var io = ImGui.GetIO();
        filterActive = io.WantTextInput;
        if (!housingPointerEngaged && view.Current is { HousingAethernetId: not 0 }
            && ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows)
            && (io.MouseDelta != Vector2.Zero || io.MouseWheel != 0 || ImGui.IsMouseClicked(ImGuiMouseButton.Left)))
            housingPointerEngaged = true;
        if (gamepadInput is { } controller)
            UpdateInputFocus(controller);
        HandleFilterKeys();
        if (dismissed)
            return;
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        try {
            DrawGratisContents(list, s, now);
        }
        finally { ImGui.PopStyleVar(); }
    }

    private void DrawGratisContents(ImDrawListPtr list, float s, double now) {
        var content = ImGui.GetContentRegionAvail().X;
        DrawTitle(list, content, s);
        submitSelection = false;
        submitMapSelection = null;
        var hasMap = Map is not null && view.Total > 0;
        var paneWidth = hasMap ? AethernetMapLayout.PaneWidth(content, ColumnWidth(s), s) : 0;
        var width = paneWidth > 0 ? ColumnWidth(s) : content;
        var handled = false;
        if (gamepadInput is { } controller)
            handled = GamepadSelection && HandleGamepad(controller, hasMap);
        if (dismissed)
            return;
        var top = ImGui.GetCursorScreenPos();
        var height = ImGui.GetContentRegionAvail().Y;
        var fullMap = GamepadMap && GamepadSelection && paneWidth == 0 && hasMap;
        if (drewFullMap != fullMap) {
            drewFullMap = fullMap;
            // A press in the previous layout cannot activate a destination in the new one.
            rowPressedId = panePressedId = 0;
            EndDrag();
            suppressChoice = true;
        }
        if (fullMap && Map is { } mapOnly) {
            // Reserve the footer before handling map input so a message never moves a destination.
            var mapHeight = MathF.Max(1, height - StripSpace * s);
            DrawMapPane(list, mapOnly, top, new(content, mapHeight), s, now);
            var mapStrip = StripText(now);
            if (mapStrip.Length > 0) {
                ImGui.SetCursorScreenPos(top + new Vector2(0, mapHeight));
                DrawStrip(list, mapStrip, content, s);
            }
            UpdateHighlight(Target(null), now);
            return;
        }
        DrawCurrent(list, width, s);
        ImGui.Dummy(new(0, CardGap * s));
        DrawFilter(width, s);
        if (GamepadSelection && gamepadTab == GamepadTab.Search)
            DrawGamepadSearchHint(width, s);
        if (!handled)
            HandleChoiceKeys();
        else
            visibleNumbers = 0;
        ImGui.Dummy(new(0, FilterGap * s));
        var strip = StripText(now);
        var remaining = ImGui.GetContentRegionAvail();
        remaining.Y -= strip.Length > 0 ? StripSpace * s : 0;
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
        UpdateHighlight(Target(GamepadSelection ? null : hovered ?? paneChoosable), now);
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
        var titleEnd = titleWidth + 2 * s;
        if (view.Total > 0) {
            using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
            var count = CountText();
            var countX = titleWidth + 12 * s;
            PaletteRowDrawing.Pill(list, origin + new Vector2(countX, 6 * s), count, GratisTheme.Secondary, s);
            titleEnd = countX + Pill.Measure(count, PillFaces.PaletteRow, s).X;
        }
        if (GamepadSelection && gamepadInput is { } controller)
            DrawGamepadTitleHint(list, controller, origin, titleEnd + 10 * s, width - (CloseSize + 6) * s, s);
        ImGui.SetCursorScreenPos(new(origin.X + width - CloseSize * s, origin.Y));
        if (ChromeControls.IconButton("##aethernet-close", GratisIcons.X, "", new(CloseSize * s), s))
            Dismiss();
        CloseBounds = ItemBounds();
        ImGui.SetCursorScreenPos(origin + new Vector2(0, TitleHeight * s));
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

    private void DrawFilter(float width, float s) {
        var start = ImGui.GetCursorScreenPos();
        var height = FieldHeight * s;
        var text = query;
        var filled = text.Length > 0;
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(32 * s,
            MathF.Max(0, (height - ImGui.GetFontSize()) / 2)));
        ImGui.SetNextItemWidth(filled ? width - height - 4 * s : width);
#if GRATIS_PREVIEW
        ImGui.InputTextWithHint("##aethernet-filter", FilterHint, ref text, FilterCapacity);
#else
        ImGui.InputTextWithHint("##aethernet-filter", FilterHint, ref text, (int)FilterCapacity);
#endif
        filterActive |= ImGui.IsItemActive();
        ImGui.PopStyleVar();
        GratisIcons.Draw(ImGui.GetWindowDrawList(), start + new Vector2(16, 18) * s, GratisIcons.Search,
            GratisTheme.Secondary, 14 * s);
        FilterBounds = new(start.X, start.Y, start.X + width, start.Y + height);
        if (filled) {
            ImGui.SetCursorScreenPos(start + new Vector2(width - height, 0));
            if (ChromeControls.IconButton("##aethernet-clear", GratisIcons.X, "", new(height), s))
                text = "";
        }
        ImGui.SetCursorScreenPos(start + new Vector2(0, height));
        query = text;
        if (query != viewQuery)
            Refresh();
    }

    private AethernetEntry? DrawList(Vector2 size, float s, double now) {
        var context = MapDrawContext.Current;
        AethernetEntry? hovered = null;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 4 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, GratisTheme.Radius.Pill(new Vector2(4 * s)));
        using var dim = FrameScopes.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * .55f, Busy);
        var flags = ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollWithMouse;
        if (gamepadInput is not null)
            flags |= ImGuiWindowFlags.NoNavInputs;
        UiMotion.Child("##aethernet-rows", new(size.X + 4 * s, size.Y), flags);
        try {
            var min = ImGui.GetWindowPos();
            ListBounds = new(min.X, min.Y, min.X + ImGui.GetWindowWidth(), min.Y + ImGui.GetWindowHeight());
            var scrollId = UiMotion.ScrollList(interrupt: scrollToSelected);
            if (view.Rows.Count == 0) {
                EmptyState.Draw(view.Total == 0 ? EmptyText : NoMatch(), EmptyFaces.Quest);
                return null;
            }
            var width = size.X;
            for (var g = 0; g < view.Groups.Count; g++) {
                var group = view.Groups[g];
                DrawHeading(group.Title, width, s);
                for (var r = 0; r < group.Rows.Count; r++)
                    if (DrawRow(group.Rows[r], width, s, now, scrollId) is { } entry)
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

    private AethernetEntry? DrawRow(AethernetRow row, float width, float s, double now, uint scrollId) {
        var context = MapDrawContext.Current;
        var start = ImGui.GetCursorScreenPos();
        var id = row.Entry.DestinationId;
        var guided = GuideId != 0 && row.Entry.AetheryteId == GuideId;
        var size = new Vector2(width, (guided ? 52 : RowHeight) * s);
        ImGui.PushID((int)id);
        var clicked = ChromeControls.Button("##aethernet-row", size);
        var list = ImGui.GetWindowDrawList();
        var visible = ImGui.IsItemVisible()
            && start.X >= list.GetClipRectMin().X - 1 && start.Y >= list.GetClipRectMin().Y - 1
            && start.X + size.X <= list.GetClipRectMax().X + 1 && start.Y + size.Y <= list.GetClipRectMax().Y + 1;
        if (ImGui.IsItemActivated())
            rowPressedId = CanChoose && row.Enabled && visible ? id : 0;
        var released = ImGui.IsItemDeactivated();
        var pointed = ImGui.IsItemHovered() && (row.Entry.HousingAethernetId == 0 || housingPointerEngaged);
        if (pointed)
            listPointed = row.Entry;
        var hovered = pointed || row.Enabled && paneHoverId == id;
        var pressed = ImGui.IsItemActive();
        var bounds = ItemBounds();
        bounds.W = MathF.Min(bounds.W, ImGui.GetWindowPos().Y + ImGui.GetWindowHeight());
        if (bounds.W > bounds.Y)
            rows.Add((row, bounds));
        var selected = row.Enabled && hasSelection && selectedId == id;
        if (row.Enabled && visible && row.Number > 0)
            visibleNumbers |= 1 << row.Number;
        if (selected && scrollToSelected) {
            if (!visible)
                UiMotion.ScrollToItem(scrollId);
            scrollToSelected = false;
        }
        if (guided && guideScrolledFor != id && gamepadInput is null) {
            var top = ImGui.GetWindowPos().Y;
            var itemTop = ImGui.GetItemRectMin().Y;
            var itemBottom = ImGui.GetItemRectMax().Y;
            if (itemBottom - itemTop > 1) {
                if (itemTop >= top - 1 && itemBottom <= top + ImGui.GetWindowHeight() + 1 || ++guideScrollTries > GuideScrollFrames)
                    guideScrolledFor = id;
                else
                    UiMotion.ScrollToItem(scrollId);
            }
        }
        if (row.Enabled && visible && (clicked && rowPressedId == id || selected && submitSelection))
            Choose(row, now);
        if (released && rowPressedId == id)
            rowPressedId = 0;
        if (ImGui.IsItemVisible()) {
            if (selected && visible)
                selectionVisibleFrame = ImGui.GetFrameCount();
            var live = row.Enabled && !Busy;
            PaletteRowDrawing.Background(list, start, size, context.Config.AccentColor, selected || pressed && live,
                hovered && live, s);
            if (selected)
                list.AddRect(start + new Vector2(2 * s), start + size - new Vector2(2 * s),
                    ImGui.GetColorU32(GratisTheme.Crystal), GratisTheme.Radius.Inner(GratisTheme.Radius.Control * s, 2 * s),
                    ImDrawFlags.None, s);
            if (guided)
                DrawGuideRow(list, start, size, s, now);
            var cutOff = DrawRowContents(list, row, start, size, s, live && (hovered || selected), guided);
            if (guided)
                GuideRowBounds = new(start.X, start.Y, start.X + size.X, start.Y + size.Y);
            if (pointed && guided && ImGui.IsMouseHoveringRect(new(GuideChipBounds.X, GuideChipBounds.Y),
                new(GuideChipBounds.Z, GuideChipBounds.W)))
                ChromeControls.Tooltip(GuideTip(row), scale: s);
            else if (cutOff && (pointed || listPointed is null && !rowWasPointed)) {
                var keyboardFocus = selected && selectedByArrow && visible
                    && ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
                ChromeControls.Tooltip(row.Shown, scale: s, keyboardFocus: keyboardFocus);
            }
        }
        ImGui.SetCursorScreenPos(start + new Vector2(0, size.Y));
        ImGui.Dummy(new(0, RowGap * s));
        ImGui.PopID();
        return hovered && row.Enabled ? row.Entry : null;
    }

    private static float GuidePulse(double now) => UiMotion.Full ? .5f + .5f * MathF.Sin((float)now * 4) : .5f;

    private static void DrawGuideRow(ImDrawListPtr list, Vector2 start, Vector2 size, float s, double now) {
        var pulse = GuidePulse(now);
        list.AddRectFilled(start, start + size, ImGui.GetColorU32(GratisTheme.Crystal with { W = .08f + .06f * pulse }),
            GratisTheme.Radius.Control * s);
        list.AddRect(start + new Vector2(s), start + size - new Vector2(s),
            ImGui.GetColorU32(GratisTheme.Crystal with { W = .55f + .4f * pulse }),
            GratisTheme.Radius.Inner(GratisTheme.Radius.Control * s, s), ImDrawFlags.None, 1.5f * s);
    }

    public string GuideTip(AethernetRow row) {
        if (!ReferenceEquals(guideTipRow, row)) {
            guideTipRow = row;
            guideTip = row.Enabled ? $"Next step of your route to {row.Shown}. Click it to continue."
                : $"Next step of your route to {row.Shown}, but it can't be chosen now ({row.Reason}).";
        }
        return guideTip;
    }

    private bool DrawRowContents(ImDrawListPtr list, AethernetRow row, Vector2 start, Vector2 size, float s,
        bool lifted, bool guided) {
        var context = MapDrawContext.Current;
        var muted = Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .68f);
        var mid = guided ? size.Y - 15 * s : size.Y / 2;
        if (row.Number > 0) {
            var badge = new Vector2(18 * s);
            var min = start + new Vector2(10 * s, mid - badge.Y / 2);
            list.AddRectFilled(min, min + badge, ImGui.GetColorU32(lifted
                ? context.Config.AccentColor with { W = .28f } : new Vector4(1, 1, 1, .07f)),
                GratisTheme.Radius.Inner(GratisTheme.Radius.Control * s, 2 * s));
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
                var digit = Digits[row.Number];
                var measured = TextDrawing.Measure(digit);
                TextDrawing.Draw(list, min + (badge - measured) / 2,
                    ImGui.GetColorU32(lifted ? GratisTheme.Primary : muted), digit);
            }
        }
        var centre = start + new Vector2(40 * s, mid);
        switch (row.Status) {
            case AethernetStatus.Current:
                Star(list, centre, 6 * s, GratisTheme.WarmAccent with { W = .75f });
                break;
            case AethernetStatus.Available:
                Crystal(list, centre, 5 * s, GratisTheme.Crystal, true);
                break;
            default:
                Crystal(list, centre, 5 * s, muted, false);
                break;
        }
        var chipWidth = 0f;
        var textX = 58 * s;
        if (guided || row.Reason.Length > 0) {
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
                var reason = row.Reason.Length > 0 ? Pill.Measure(row.Reason, PillFaces.PaletteRow, s) : Vector2.Zero;
                var next = guided ? Pill.Measure(NextStopText, PillFaces.PaletteRow, s) : Vector2.Zero;
                var right = size.X - GratisTheme.Gap * s;
                if (guided) {
                    var gap = reason.X > 0 ? GratisTheme.Grid * s : 0;
                    var left = MathF.Min(textX, right - next.X - gap - reason.X);
                    var at = start + new Vector2(left, size.Y - next.Y - 7 * s);
                    PaletteRowDrawing.Pill(list, at, NextStopText, GratisTheme.Crystal, s);
                    GuideChipBounds = new(at.X, at.Y, at.X + next.X, at.Y + next.Y);
                    right = left + next.X + gap + reason.X;
                }
                if (reason.X > 0) {
                    var ink = row.Status == AethernetStatus.Unattuned
                        ? Vector4.Lerp(GratisTheme.WarmAccent, GratisTheme.Primary, .45f) : muted;
                    var y = guided ? size.Y - reason.Y - 7 * s : (size.Y - reason.Y) / 2;
                    PaletteRowDrawing.Pill(list, start + new Vector2(right - reason.X, y), row.Reason, ink, s);
                    if (!guided) chipWidth = reason.X + GratisTheme.Gap * s;
                }
            }
        }
        if (guided)
            textX = Pad * s;
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
            var name = ChromeControls.FitLabel(row.Shown, MathF.Max(1, size.X - textX - chipWidth - 10 * s));
            var y = guided ? 7 * s : (size.Y - ImGui.GetFontSize()) / 2;
            var ink = row.Enabled ? GratisTheme.Primary : guided ? muted
                : Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .32f);
            TextDrawing.Draw(list, start + new Vector2(textX, y),
                ImGui.GetColorU32(ink), name);
            return name != row.Shown;
        }
    }

    private string StripText(double now) {
        if (Busy)
            return SentText;
        return message.Length > 0 && now - messageAt < MessageSeconds ? message : "";
    }

    private static void DrawStrip(ImDrawListPtr list, string text, float width, float s) {
        var context = MapDrawContext.Current;
        ImGui.Dummy(new(0, StripGap * s));
        var start = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, StripHeight * s);
        var travelling = text == SentText;
        var tint = travelling ? GratisTheme.Crystal : GratisTheme.WarmAccent;
        list.AddRectFilled(start, start + size, ImGui.GetColorU32(tint with { W = .12f }),
            GratisTheme.Radius.Control * s);
        Crystal(list, start + new Vector2(16 * s, size.Y / 2), 4 * s, tint, true);
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push()) {
            var wrap = MathF.Max(1, width - 40 * s);
            var height = TextDrawing.Measure(text, wrap).Y;
            if (height > size.Y) {
                text = ChromeControls.FitLabel(text, wrap);
                height = ImGui.GetFontSize();
            }
            TextDrawing.Draw(list, start + new Vector2(30 * s, (size.Y - height) / 2),
                ImGui.GetColorU32(GratisTheme.Primary), text, wrap);
        }
        ImGui.Dummy(size);
    }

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
