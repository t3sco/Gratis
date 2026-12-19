using System;
using System.Collections.Generic;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed class FatePanel {
    private const float PanelWidth = 300;
    private static readonly PillProfile BonusChip = new() {
        Padding = new(14, 4), Inset = new(7, 2), Fill = GratisTheme.WarmAccent with { W = .20f },
        Ink = GratisTheme.WarmAccent,
    };

    private readonly List<(uint Id, Vector4 Bounds)> rows = [];
    private IFateListSource? source;
    private FateListSnapshot displayedSnapshot = FateListSnapshot.Empty;
    private bool swallowEscape, gesture, suspended, requestedOpen, initialized, questWasOpen;
    private int motionEpoch, escapeFrame = -1;
    private QuestLogLayout corner;
    private bool cornerValid;
    private Vector4 toggle, panel;

    public bool IsOpen { get; private set; }
    public bool PointerOver { get; private set; }
    public bool InputActive { get; private set; }
    public float Opacity { get; private set; }
    public string Reason { get; private set; } = "";
    public Vector4 ToggleBounds => toggle;
    public Vector4 Bounds => suspended ? Vector4.Zero : panel;
    public Vector4 CloseBounds { get; private set; }
    public Vector4 ListBounds { get; private set; }
    public IReadOnlyList<(uint Id, Vector4 Bounds)> Rows => rows;
    public IReadOnlyList<FateListEntry> Results => displayedSnapshot.OrderedFates;
    public bool ReservesSpace => !suspended && (IsOpen || Opacity > .001f);
    internal bool ReservePanel => ReservesSpace && corner.ReservePanel;
    public bool CapturesKeyboard => MapDrawContext.Current.Config.IsGratis && swallowEscape;

    public bool RequestOpen() {
        if (!MapDrawContext.Current.Config.IsGratis || Reason.Length > 0 && initialized)
            return false;
        requestedOpen = true;
        Open();
        return true;
    }

    public void Toggle() {
        if (IsOpen)
            Close();
        else if (Reason.Length == 0)
            Open();
    }

    private void Open() {
        var quest = MapDrawContext.Current.QuestLog;
        if (quest.IsOpen && !MapDrawContext.Current.Config.QuestLogPinned)
            quest.Toggle();
        IsOpen = true;
        questWasOpen = quest.IsOpen;
    }

    public void Close() {
        IsOpen = requestedOpen = false;
    }

    public void OnOpen() {
        initialized = true;
        IsOpen = requestedOpen;
        requestedOpen = false;
        swallowEscape = gesture = false;
    }

    public void OnClose() {
        if (IsOpen || Opacity > .001f)
            motionEpoch++;
        IsOpen = requestedOpen = swallowEscape = gesture = InputActive = PointerOver = false;
        Opacity = 0;
        displayedSnapshot = FateListSnapshot.Empty;
        rows.Clear();
        cornerValid = false;
        toggle = panel = CloseBounds = ListBounds = Vector4.Zero;
    }

    public void Prepare(IMapWindowHost host, Vector2 position, Vector2 size) {
        var context = MapDrawContext.Current;
        if (!initialized)
            OnOpen();
        if (!host.Config.IsGratis || context.FateSource == null) {
            OnClose();
            Reason = "";
            source = null;
            return;
        }
        source = context.FateSource;
        var pvp = context.IsPvP;
        suspended = host.Palette?.IsOpen == true || context.Assistance?.PinLayer?.CapturesInput == true;
        corner = QuestLogLayout.ForHost(host, position, size, PanelWidth, out var minimumX, out _);
        cornerValid = true;
        toggle = corner.ToggleAt(ChromeLayout.QuestButtonsShown(context) ? 1 : 0);
        panel = corner.BesidePinnedQuestLog(context, host.Config, minimumX, out var room);
        Reason = FateList.Reason(pvp, source);
        if (Reason.Length == 0 && !room)
            Reason = FateList.NoRoomReason;
        if (Reason.Length > 0)
            Close();
        var questOpen = context.QuestLog.IsOpen;
        if (IsOpen && questOpen && !questWasOpen && !host.Config.QuestLogPinned)
            Close();
        questWasOpen = questOpen;
        swallowEscape &= ImGui.IsKeyDown(ImGuiKey.Escape);
        var popup = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        if (!suspended && !popup && IsOpen && (host.MapFocused || PointerOver) && escapeFrame != ImGui.GetFrameCount()
            && ImGui.IsKeyPressed(ImGuiKey.Escape, false)) {
            escapeFrame = ImGui.GetFrameCount();
            Close();
            swallowEscape = true;
        }
        PointerOver = !suspended && !popup
            && (ChromeLayout.IsPointerOver(toggle) || IsOpen && ChromeLayout.IsPointerOver(panel));
        gesture = ImGui.IsAnyMouseDown() && (gesture || PointerOver);
        InputActive = PointerOver || gesture;
        if (PointerOver || IsOpen && !suspended)
            context.Chrome.Reveal(host.Now);
        if (CapturesKeyboard)
            ImGui.SetNextFrameWantCaptureKeyboard(true);
    }

    public void Draw(IMapWindowHost host) {
        var context = MapDrawContext.Current;
        rows.Clear();
        ListBounds = CloseBounds = Vector4.Zero;
        if (!host.Config.IsGratis || source == null || !cornerValid || suspended)
            return;
        var s = GratisTheme.ChromeScale;
        var parent = ImGui.GetWindowDrawList();
        var alpha = context.Chrome.ControlsAlpha(host.Config);
        if (alpha * ImGui.GetStyle().Alpha >= .05f)
            DrawToggle(parent, host, alpha, s);
        Opacity = UiMotion.Visibility(ImGui.GetID("##fate-panel-visibility-" + motionEpoch), IsOpen);
        var avoided = (corner with { Panel = panel }).AvoidChrome(MapToolbarDrawing.LastBounds, MapWindowDrawing.TitleBounds,
            MapWindowDrawing.CoordinateBounds, s);
        panel = panel with { Y = avoided.Panel.Y, W = avoided.Panel.W };
        var bounds = panel;
        if (Opacity <= .001f || bounds.W - bounds.Y < 40 * s)
            return;
        var origin = new Vector2(bounds.X, bounds.Y);
        var extent = new Vector2(bounds.Z - bounds.X, bounds.W - bounds.Y);
        using var font = context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push();
        var slide = UiMotion.Full ? new Vector2((1 - Opacity) * 18 * s, 0) : Vector2.Zero;
        using (var surface = new UiMotion.VisualScope(parent, origin, Opacity, slide))
            MapWindowDrawing.DrawSurface(parent, origin, origin + extent, GratisTheme.Radius.Popup * s, surfaceOpacity: 1);
        ImGui.SetCursorScreenPos(origin);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        var inset = extent.X < 188 * s || extent.Y < 120 * s ? GratisTheme.Grid : 12;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(inset) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 6) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, GratisTheme.Radius.Control * s);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 8) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 4 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, GratisTheme.Radius.Pill(new Vector2(4 * s)));
        ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.Primary);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, GratisTheme.Secondary);
        var visible = BeginPanel(extent, ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollbar
            | ImGuiWindowFlags.NoScrollWithMouse | (!IsOpen ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None));
        try {
            if (!visible)
                return;
            using var motion = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), origin, Opacity, slide);
            ImGui.BeginDisabled(!IsOpen);
            try {
                DrawContent(host, s);
            }
            finally { ImGui.EndDisabled(); }
        }
        finally { ImGui.EndChild(); ImGui.PopStyleVar(6); ImGui.PopStyleColor(3); }
    }

    private void DrawToggle(ImDrawListPtr parent, IMapWindowHost host, float alpha, float s) {
        using var fade = FrameScopes.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * alpha, true);
        var min = new Vector2(toggle.X, toggle.Y);
        var size = new Vector2(toggle.Z - toggle.X, toggle.W - toggle.Y);
        var enabled = Reason.Length == 0;
        MapWindowDrawing.DrawSurface(parent, min, min + size, GratisTheme.Radius.Card * s);
        ImGui.SetCursorScreenPos(min);
        if (!enabled)
            ImGui.BeginDisabled(true);
        if (ChromeControls.Button("##fate-toggle", size))
            Toggle();
        ChromeControls.Feedback(parent, min, min + size, IsOpen, radius: GratisTheme.Radius.Card * s);
        GratisIcons.Draw(parent, min + size / 2, GratisIcons.Swords,
            IsOpen ? GratisTheme.WarmAccent : GratisTheme.Secondary, GratisTheme.IconSize * s);
        if (enabled)
            ChromeControls.Tooltip("FATEs");
        else
            UnavailableDrawing.Control(Reason, s);
        if (!enabled)
            ImGui.EndDisabled();
    }

    private void DrawContent(IMapWindowHost host, float s) {
        var context = MapDrawContext.Current;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var list = ImGui.GetWindowDrawList();
        var snapshot = source!.Snapshot;
        var territory = host.Renderer.ViewedTerritoryId;
        var stale = snapshot.TerritoryId != 0 && snapshot.TerritoryId != territory;
        displayedSnapshot = stale ? FateListSnapshot.Empty : snapshot;
        var results = Results;
        if (ImGui.GetContentRegionAvail().Y >= 96 * s && width >= 90 * s) {
            DrawHeader(list, start, width, s, results.Count);
            ImGui.SetCursorScreenPos(start + new Vector2(0, 38 * s));
        }
        if (ImGui.GetContentRegionAvail().Y < 40 * s) {
            EmptyState.Draw("Enlarge the map to read FATEs.", EmptyFaces.QuestHelper);
            return;
        }
        var remaining = ImGui.GetContentRegionAvail();
        remaining.X = MathF.Max(1, remaining.X - 4 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        UiMotion.Child("##fate-rows", remaining, ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollWithMouse
            | (!IsOpen ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None));
        try {
            using var motion = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), ImGui.GetWindowPos(), Opacity,
                UiMotion.Full ? new Vector2((1 - Opacity) * 18 * s, 0) : Vector2.Zero);
            var min = ImGui.GetWindowPos();
            var max = min + ImGui.GetWindowSize();
            ListBounds = new(min.X, min.Y, max.X, max.Y);
            UiMotion.Scroll();
            if (results.Count == 0) {
                EmptyState.Draw(stale ? FateList.OtherMapReason : FateList.EmptyText, EmptyFaces.Quest);
                return;
            }
            var size = new Vector2(MathF.Max(1, ImGui.GetContentRegionAvail().X - GratisTheme.Grid * s),
                MathF.Min(58 * s, ImGui.GetWindowHeight()));
            var now = context.UnixTimeSeconds;
            var placeFlag = host.Config.SetFlagOnFateClick;
            var action = HashCode.Combine(source, territory, host.Renderer.ViewedMapId, placeFlag,
                placeFlag ? context.ContextMenu.Actions?.CurrentFlag : null);
            for (var i = 0; i < results.Count; i++) {
                if (i > 0)
                    ImGui.Dummy(new(0, GratisTheme.Gap * s));
                DrawRow(results[i], size, now, s, action);
            }
        }
        finally { ImGui.EndChild(); ImGui.PopStyleVar(2); }
    }

    private void DrawHeader(ImDrawListPtr list, Vector2 start, float width, float s, int count) {
        var context = MapDrawContext.Current;
        var title = "FATEs";
        float titleWidth;
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
            titleWidth = TextDrawing.Measure(title).X;
            TextDrawing.Draw(list, start + new Vector2(2 * s, 7 * s), ImGui.GetColorU32(GratisTheme.Primary), title);
        }
        if (count > 0 && width >= titleWidth + 80 * s)
            using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push())
                PaletteRowDrawing.Pill(list, start + new Vector2(titleWidth + 12 * s, 6 * s),
                    count.ToString(global::System.Globalization.CultureInfo.InvariantCulture),
                    GratisTheme.Secondary, s);
        ImGui.SetCursorScreenPos(start + new Vector2(MathF.Max(0, width - 30 * s), 0));
        var close = ChromeControls.IconButton("##fate-close", GratisIcons.X, "", new(30 * s));
        CloseBounds = ItemBounds();
        if (close) {
            Close();
            gesture = ImGui.IsAnyMouseDown();
        }
    }

    private void DrawRow(FateListEntry fate, Vector2 size, long now, float s, int action) {
        var context = MapDrawContext.Current;
        var start = ImGui.GetCursorScreenPos();
        var list = ImGui.GetWindowDrawList();
        var min = list.GetClipRectMin();
        var max = list.GetClipRectMax();
        var visible = start.X >= min.X - 1 && start.X + size.X <= max.X + 1
            && start.Y >= min.Y - 1 && start.Y + 24 * s <= max.Y + 1;
        ImGui.PushID(HashCode.Combine(action, fate.Id, fate.World, fate.EndsAt, fate.State, visible));
        var clicked = ChromeControls.Button("##fate", size);
        var hovered = ImGui.IsItemHovered();
        var b = ItemBounds();
        b.W = MathF.Min(b.W, max.Y);
        if (visible)
            rows.Add((fate.Id, b));
        var focused = ImGui.IsItemFocused();
        if (visible && IsOpen && !ImGui.IsKeyDown(ImGuiKey.Escape)
            && (clicked || focused && ImGui.IsKeyPressed(ImGuiKey.Enter, false))) {
            if (source != null && FateList.TryLocate(source, fate, displayedSnapshot.TerritoryId, now))
                Close();
            else
                context.ContextMenu.Notify("That FATE could not be shown on this map.");
        }
        if (ImGui.IsItemVisible()) {
            PaletteRowDrawing.Background(list, start, size, context.Config.AccentColor, false, hovered, s);
            ChromeControls.Feedback(list, start, start + size, fill: false);
            if (ImGui.IsItemActive() && hovered && visible)
                list.AddRect(start + new Vector2(s), start + size - new Vector2(s), ImGui.GetColorU32(GratisTheme.WarmAccent),
                    GratisTheme.Radius.Control * s, ImDrawFlags.None, 2 * s);
            if (size.X < 224 * s || size.Y < 58 * s)
                DrawCompactText(list, fate, start, size, now, s);
            else {
                var icon = context.GetIcon(fate.IconId);
                if (icon.Handle != default) {
                    var iconSize = icon.Size * (24 * s / MathF.Max(1, MathF.Max(icon.Size.X, icon.Size.Y)));
                    var iconMin = start + new Vector2(18, 22) * s - iconSize / 2;
                    list.AddImage(icon.Handle, iconMin, iconMin + iconSize);
                }
                DrawText(list, fate, start, size.X, now, s);
            }
        }
        ImGui.PopID();
    }

    private static void DrawCompactText(ImDrawListPtr list, FateListEntry fate, Vector2 start, Vector2 size, long now, float s) {
        var pad = (size.X < 100 * s ? GratisTheme.Grid : GratisTheme.Gap) * s;
        var width = MathF.Max(1, size.X - 2 * pad);
        var name = ChromeControls.FitLabel(fate.Name, width);
        TextDrawing.Draw(list, start + new Vector2(pad, 4 * s), ImGui.GetColorU32(GratisTheme.Primary), name);
        var accent = Accent(fate);
        var state = FateList.StateText(fate);
        var trailing = FateList.Trailing(fate, now);
        var left = FateList.RemainingSeconds(fate, now);
        var timed = fate.State == FateListState.Running && left >= 0;
        using (MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push()) {
            var line = start + new Vector2(pad, 23 * s);
            var label = fate.Bonus ? "Bonus" : state;
            var gap = GratisTheme.Grid * s;
            var available = width - TextDrawing.Measure(label).X - gap;
            var right = trailing;
            if (TextDrawing.Measure(right).X > available)
                right = timed ? FateProgress.FormatTime(left) : "";
            var rightWidth = TextDrawing.Measure(right).X;
            if (rightWidth > 0 && rightWidth + gap < width) {
                TextDrawing.Draw(list, line + new Vector2(width - rightWidth, 0),
                    ImGui.GetColorU32(timed && left <= 60 ? GratisTheme.Objective : GratisTheme.Primary), right);
                width -= rightWidth + gap;
            }
            if (fate.Bonus && TextDrawing.Measure(label + " · " + state).X <= width)
                label += " · " + state;
            TextDrawing.Draw(list, line, ImGui.GetColorU32(accent), ChromeControls.FitLabel(label, width));
        }
        if (size.Y >= 47 * s)
            DrawProgress(list, fate, start + new Vector2(pad, size.Y - 9 * s), size.X - 2 * pad, accent, s);
        if (ImGui.IsItemHovered() || ImGui.IsItemFocused())
            ChromeControls.Tooltip(fate.Name, meta: $"Lv {fate.Level} · {(fate.Bonus ? "Bonus · " : "")}{state}  {trailing}");
    }

    private static Vector4 Accent(FateListEntry fate) => fate.Bonus ? GratisTheme.WarmAccent
        : fate.State == FateListState.Ending ? GratisTheme.Party : GratisTheme.Crystal;

    private static void DrawText(ImDrawListPtr list, FateListEntry fate, Vector2 start, float width, long now, float s) {
        var context = MapDrawContext.Current;
        var textX = 38 * s;
        var textWidth = MathF.Max(1, width - textX - 8 * s);
        var muted = Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .22f);
        var chips = 0f;
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
            var level = "Lv " + fate.Level;
            var levelWidth = TextDrawing.Measure(level).X + 12 * s;
            chips = levelWidth + 8 * s;
            PaletteRowDrawing.Pill(list, start + new Vector2(width - levelWidth - 8 * s, 8 * s), level, muted, s);
            if (fate.Bonus) {
                var bonusWidth = Pill.Measure("Bonus", BonusChip, s).X;
                Pill.Draw(list, start + new Vector2(width - chips - bonusWidth - 4 * s, 8 * s), "Bonus", BonusChip, s);
                chips += bonusWidth + 4 * s;
            }
        }
        var name = ChromeControls.FitLabel(fate.Name, MathF.Max(1, textWidth - chips - 6 * s));
        TextDrawing.Draw(list, start + new Vector2(textX, 8 * s), ImGui.GetColorU32(GratisTheme.Primary), name);
        var accent = Accent(fate);
        var fullState = FateList.StateText(fate);
        string state;
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push()) {
            var trailing = FateList.Trailing(fate, now);
            var trailingWidth = trailing.Length > 0 ? TextDrawing.Measure(trailing).X : 0;
            var remaining = FateList.RemainingSeconds(fate, now);
            var urgent = fate.State == FateListState.Running && remaining is >= 0 and <= 60;
            state = ChromeControls.FitLabel(fullState,
                MathF.Max(1, textWidth - (trailingWidth > 0 ? trailingWidth + 10 * s : 0)));
            TextDrawing.Draw(list, start + new Vector2(textX, 28 * s), ImGui.GetColorU32(
                fate.State == FateListState.Running ? accent : muted), state);
            if (trailingWidth > 0)
                TextDrawing.Draw(list, start + new Vector2(width - 8 * s - trailingWidth, 28 * s),
                    ImGui.GetColorU32(urgent ? GratisTheme.Objective : muted), trailing);
        }
        var nameCut = name != fate.Name;
        var stateCut = state != fullState;
        if (nameCut || stateCut)
            ChromeControls.Tooltip(nameCut ? fate.Name : fullState, meta: nameCut && stateCut ? fullState : null);
        DrawProgress(list, fate, start + new Vector2(textX, 47 * s), textWidth, accent, s);
    }

    private static void DrawProgress(ImDrawListPtr list, FateListEntry fate, Vector2 bar, float width, Vector4 accent, float s) {
        if (fate.State == FateListState.Preparing || width <= 0)
            return;
        var barSize = new Vector2(width, 4 * s);
        list.AddRectFilled(bar, bar + barSize, ImGui.GetColorU32(accent with { W = .14f }),
            GratisTheme.Radius.Pill(barSize));
        var fill = barSize with { X = barSize.X * FateList.Fraction(fate) };
        if (fill.X > 0)
            list.AddRectFilled(bar, bar + fill, ImGui.GetColorU32(accent with { W = fate.State == FateListState.Ending ? .5f : 1 }),
                GratisTheme.Radius.Pill(fill));
    }

    private static Vector4 ItemBounds() {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        return new(min.X, min.Y, max.X, max.Y);
    }

    private static bool BeginPanel(Vector2 size, ImGuiWindowFlags flags) =>
#if GRATIS_PREVIEW
        ImGui.BeginChild("##fate-panel", size, ImGuiChildFlags.AlwaysUseWindowPadding, flags);
#else
        ImGui.BeginChild("##fate-panel", size, false, flags | ImGuiWindowFlags.AlwaysUseWindowPadding);
#endif
}
