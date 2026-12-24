using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Gratis.Controllers;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class QuestLogPanel {
    private readonly HashSet<QuestBucket> collapsed = [];
    private readonly List<(uint Id, Vector4 Bounds)> rows = [];
    private readonly Dictionary<QuestBucket, Vector4> sections = [];
    private IQuestLogSource? source;
    private QuestLogSnapshot snapshot = QuestLogSnapshot.Loading;
    private string query = "";
    private readonly QuestLogPresentation presentation = new();
    private bool focusSearch, keyboard, gesture, swallowEscape, suspended, initialized;
    private ulong character;
    private ulong acceptedListCharacter;
    private uint selected;
    private bool searchOpen, rowKeyboard;
    private bool shortcutFocus;
    private bool searchActive, submitSearch;
    private (int Frame, uint Row, string Query) searchChoice;
    private (QuestLogTab Tab, string Query) listFilter;
    private uint viewedMap;
    private (int Frame, uint Row, int? Target) rowTarget, detailTarget;
    private float searchReveal;
    public bool SearchOpen => searchOpen;
    public Vector4 SearchToggleBounds { get; private set; }
    public Vector4 PinToggleBounds { get; private set; }
    private int motionEpoch;
    private int escapeFrame = -1;
    private bool requestedOpen;
    public QuestLogTab Tab { get; private set; }
    public Vector4[] TabBounds { get; } = new Vector4[3];
    public Vector4 CloseBounds { get; private set; }
    public event Action? Closed;
    public bool KeepMapOnClose { get; private set; }
    public void OpenFromJournal() {
        requestedOpen = true;
        IsOpen = true;
    }
    public bool OpenQuest(uint rowId) {
        if (presentation.Find(rowId) is not { } quest || !MapDrawContext.Current.Config.IsGratis || suspended)
            return false;
        OpenFromJournal();
        HideSearch();
        Tab = snapshot.Quests.Any(q => q.RowId == rowId) ? QuestLogTab.Accepted
            : quest.Completed ? QuestLogTab.Completed : QuestLogTab.Unaccepted;
        selected = rowId;
        OpenDetail(quest);
        return true;
    }
    public void CloseFromJournal() {
        if (!MapDrawContext.Current.Config.QuestLogPinned) CloseLog(false);
    }
    private void CloseLog(bool notify = true) {
        var wasOpen = IsOpen;
        IsOpen = keyboard = rowKeyboard = focusSearch = false;
        requestedOpen = false;
        HideSearch();
        CloseDetail();
        if (wasOpen && notify) Closed?.Invoke();
    }
    public bool IsOpen { get; private set; }
    public bool PointerOver { get; private set; }
    public bool InputActive { get; private set; }
    public bool CapturesKeyboard => !suspended && MapDrawContext.Current.Config.IsGratis
        && !MapDrawContext.Current.IsPvP && (keyboard && (PointerOver || searchOpen) || swallowEscape);
    public QuestLogLayout Layout { get; private set; }
    public Vector4 Bounds => suspended ? Vector4.Zero : Layout.Panel;
    public bool ReservesSpace => !suspended && (IsOpen || Opacity > .001f);
    public Vector4 SearchBounds { get; private set; }
    public Vector4 ListBounds { get; private set; }
    public IReadOnlyList<(uint Id, Vector4 Bounds)> Rows => rows;
    public IReadOnlyDictionary<QuestBucket, Vector4> Sections => sections;
    public string Query => query;
    private string ActiveQuery => searchOpen ? query : "";
    public IReadOnlyList<QuestLogQuest> Results => presentation.Filtered;
    public float Opacity { get; private set; }
    public uint HoveredQuestId { get; private set; }
    public Vector4 ProgressBounds { get; private set; }
    public uint ScenarioRimQuestId { get; private set; }
    public float ScenarioRimOpacity { get; private set; }
    public uint CurrentScenarioQuestId => presentation.ScenarioId;

    public void OnOpen(MapDrawingConfig config) {
        initialized = true;
        IsOpen = config.IsGratis && (requestedOpen || config.QuestLogPinned || config.QuestLogOpenWithMap);
        requestedOpen = false;
        keyboard = gesture = swallowEscape = focusSearch = false;
        searchOpen = false;
        if (!config.QuestLogRememberSearch)
            query = "";
        CloseDetail();
    }

    public void OnClose() {
        var wasOpen = IsOpen;
        requestedOpen = false;
        if (IsOpen || Opacity > .001f)
            motionEpoch++;
        IsOpen = keyboard = rowKeyboard = gesture = swallowEscape = focusSearch = InputActive = PointerOver = false;
        Opacity = 0;
        detailOpacity = 0;
        detailQuest = null;
        CloseDetail();
        HideSearch();
        HoveredQuestId = 0;
        Layout = default;
        rows.Clear();
        sections.Clear();
        if (wasOpen) Closed?.Invoke();
    }

    public void Toggle() {
        if (MapDrawContext.Current.Config.QuestLogPinned)
            return;
        if (IsOpen) CloseLog();
        else IsOpen = true;
    }

    public void Prepare(IMapWindowHost host, Vector2 position, Vector2 size) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.QuestPrepare);
        var context = MapDrawContext.Current;
        if (!initialized)
            OnOpen(host.Config);
        if (!host.Config.IsGratis || context.IsPvP || context.QuestLogSource == null) {
            OnClose();
            return;
        }
        if (!ReferenceEquals(source, context.QuestLogSource)) {
            abandonConfirm.Clear();
            source = context.QuestLogSource;
        }
        snapshot = source.Snapshot;
        CheckJournalOpen();
        if (character != snapshot.Character) {
            ResetCharacter();
        }
        else if (acceptedListCharacter != snapshot.AcceptedListCharacter)
            ResetCharacter();
        presentation.Update(snapshot);
        if (host.Config.QuestLogPinned)
            IsOpen = true;
        if (detailQuest != null) {
            if (Tab == QuestLogTab.Unaccepted && !detailQuest.ClientKnown && !host.Config.QuestLogShowLocked) {
                detailQuest = null;
                detailOpacity = 0;
                CloseDetail();
            }
            else {
                detailQuest = presentation.Find(detailQuest.RowId);
                if (detailQuest == null) CloseDetail();
            }
        }
        suspended = host.Palette?.IsOpen == true || context.Assistance?.PinLayer?.CapturesInput == true;
        Layout = QuestLogLayout.ForHost(host, position, size, host.Config.EffectiveQuestLogWidth, out _, out _);
        swallowEscape &= ImGui.IsKeyDown(ImGuiKey.Escape);
        var popup = ImGui.IsPopupOpen("", ImGuiPopupFlags.AnyPopupId | ImGuiPopupFlags.AnyPopupLevel);
        shortcutFocus = !suspended && !popup && IsOpen && host.MapFocused && !ImGui.IsKeyDown(ImGuiKey.Escape);
        viewedMap = host.Renderer.ViewedMapId;
        if (!suspended && !popup && IsOpen && (host.MapFocused || keyboard || PointerOver)
            && escapeFrame != ImGui.GetFrameCount() && ImGui.IsKeyPressed(ImGuiKey.Escape, false)) {
            escapeFrame = ImGui.GetFrameCount();
            if (searchOpen && !(Layout.DetailOverlay && DetailOpen))
                HideSearch();
            else if (DetailOpen)
                CloseDetail();
            else if (!host.Config.QuestLogPinned)
                CloseLog();
            swallowEscape = true;
            keyboard = IsOpen;
        }
        if (!suspended && !popup && IsOpen && (host.MapFocused || keyboard) && ImGui.GetIO().KeyCtrl
            && ImGui.IsKeyPressed(ImGuiKey.F, false))
            ShowSearch();
        PointerOver = !suspended && !popup && (ChromeLayout.IsPointerOver(Layout.Toggle)
            || IsOpen && (ChromeLayout.IsPointerOver(Layout.Panel)
                || DetailOpen && ChromeLayout.IsPointerOver(Layout.Detail)));
        gesture = ImGui.IsAnyMouseDown() && (gesture || PointerOver);
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left)
            && (!PointerOver || !rows.Any(r => ChromeLayout.IsPointerOver(r.Bounds))))
            rowKeyboard = false;
        if (!host.MapFocused)
            rowKeyboard = false;
        if (ImGui.IsMouseClicked(ImGuiMouseButton.Left) && !PointerOver)
            keyboard = false;
        if (suspended || popup)
            keyboard = rowKeyboard = false;
        InputActive = PointerOver || gesture || CapturesKeyboard;
        HoveredQuestId = IsOpen && !suspended && !popup
            ? rows.FirstOrDefault(r => ChromeLayout.IsPointerOver(r.Bounds)).Id : 0;
        if (PointerOver || IsOpen && !suspended)
            context.Chrome.Reveal(host.Now);
        if (CapturesKeyboard)
            ImGui.SetNextFrameWantCaptureKeyboard(true);
    }

    public void Draw(IMapWindowHost host) {
        var context = MapDrawContext.Current;
        rows.Clear();
        sections.Clear();
        SearchBounds = ListBounds = ProgressBounds = PinToggleBounds = Vector4.Zero;
        ScenarioRimQuestId = 0;
        ScenarioRimOpacity = 0;
        if (!host.Config.IsGratis || context.IsPvP || source == null || suspended)
            return;
        var s = GratisTheme.ChromeScale;
        Layout = Layout.AvoidChrome(MapToolbarDrawing.LastBounds, MapWindowDrawing.TitleBounds,
            MapWindowDrawing.CoordinateBounds, s, withDetail: true);
        var toggle = Layout.Toggle;
        var parent = ImGui.GetWindowDrawList();
        var alpha = context.Chrome.ControlsAlpha(host.Config);
        if (alpha * ImGui.GetStyle().Alpha >= .05f) {
            using var fade = FrameScopes.PushStyle(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * alpha, true);
            var min = new Vector2(toggle.X, toggle.Y);
            var size = new Vector2(toggle.Z - toggle.X, toggle.W - toggle.Y);
            MapWindowDrawing.DrawSurface(parent, min, min + size, GratisTheme.Radius.Card * s);
            ImGui.SetCursorScreenPos(min);
            if (ChromeControls.Button("##quest-log-toggle", size))
                Toggle();
            ChromeControls.Feedback(parent, min, min + size, IsOpen, radius: GratisTheme.Radius.Card * s);
            GratisIcons.Draw(parent, min + size / 2, GratisIcons.BookOpen,
                IsOpen ? GratisTheme.WarmAccent : GratisTheme.Secondary, GratisTheme.IconSize * s);
            ChromeControls.Tooltip("Quest Log");
        }
        Opacity = UiMotion.Visibility(ImGui.GetID("##quest-log-visibility-" + motionEpoch), IsOpen);
        DrawDetail(host, s, parent);
        if (Layout.DetailOverlay && (DetailOpen || detailOpacity > .001f))
            return;
        var bounds = Layout.Panel;
        if (Opacity <= .001f || bounds.W - bounds.Y < 40 * s)
            return;
        var origin = new Vector2(bounds.X, bounds.Y);
        var extent = new Vector2(bounds.Z - bounds.X, bounds.W - bounds.Y);
        using var font = context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push();
        var slide = UiMotion.Full ? new Vector2((1 - Opacity) * 18 * s, 0) : Vector2.Zero;
        using (var surface = new UiMotion.VisualScope(parent, origin, Opacity, slide))
            MapWindowDrawing.DrawSurface(parent, origin, origin + extent, GratisTheme.Radius.Popup * s,
                surfaceOpacity: 1);
        ImGui.SetCursorScreenPos(origin);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        var inset = extent.X < 188 * s || extent.Y < 120 * s ? 4 : 12;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(inset) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(4, 6) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, GratisTheme.Radius.Control * s);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(10, 8) * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 4 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, GratisTheme.Radius.Pill(new Vector2(4 * s)));
        ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.Primary);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, GratisTheme.Secondary);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(1, 1, 1, .055f));
        var visible = BeginPanel(extent, ImGuiWindowFlags.NoBackground
            | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse
            | (!IsOpen ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None));
        try {
            if (!visible)
                return;
            using var motion = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), origin, Opacity, slide);
            ImGui.BeginDisabled(!IsOpen);
            try {
                DrawContent(s);
                keyboard = IsOpen && searchOpen && ImGui.IsWindowFocused(ImGuiFocusedFlags.ChildWindows);
                if (PointerOver) context.Chrome.Reveal(host.Now);
                if (keyboard) ImGui.SetNextFrameWantCaptureKeyboard(true);
            }
            finally { ImGui.EndDisabled(); }
        }
        finally { ImGui.EndChild(); ImGui.PopStyleVar(6); ImGui.PopStyleColor(4); }
    }

    private void DrawHeader(Vector2 start, float width, float s, bool inline) {
        var context = MapDrawContext.Current;
        var small = width < 204 * s || inline;
        var button = (small ? 24 : 30) * s;
        var step = button + GratisTheme.Grid * s;
        if (inline && searchOpen) {
            Array.Clear(TabBounds);
            CloseBounds = default;
            var field = FieldFaces.Quest with { Hint = "Search...", Padding = new(6, 0), CenterPadding = true };
            DrawSearch(new(field, new(MathF.Max(1, width - step), button), s));
            ImGui.SetCursorScreenPos(start + new Vector2(width - button, 0));
            if (ChromeControls.IconButton("##quest-hide-search", GratisIcons.X, "Hide search\nEsc", new(button)))
                HideSearch();
            SearchToggleBounds = ItemBounds();
            ImGui.SetCursorScreenPos(start + new Vector2(0, step));
            return;
        }
        var separateClose = width >= 3 * step + button;
        var end = separateClose ? width - step : width;
        if (small)
            DrawCompactTabs(start, end - 2 * step, button, s);
        else
            DrawTabs(s, width - 104 * s, start);
        ImGui.SetCursorScreenPos(start + new Vector2(MathF.Max(0, end - button - step), 0));
        var pinned = context.Config.QuestLogPinned;
        if (ChromeControls.IconButton("##quest-log-pin", GratisIcons.Pin, pinned ? "Unpin" : "Pin open", new(button),
            selected: pinned, iconColor: pinned ? GratisTheme.WarmAccent : GratisTheme.Secondary)) {
            context.Config.QuestLogPinned = !pinned;
            if (context.Config.QuestLogPinned)
                IsOpen = true;
        }
        PinToggleBounds = ItemBounds();
        ImGui.SetCursorScreenPos(start + new Vector2(MathF.Max(0, end - button), 0));
        if (ChromeControls.IconButton("##quest-log-search-toggle", GratisIcons.Search,
            searchOpen ? "Hide search\nEsc" : "Search quests\nCtrl+F", new(button), selected: searchOpen)) {
            if (searchOpen) HideSearch(); else ShowSearch();
        }
        SearchToggleBounds = ItemBounds();
        ImGui.SetCursorScreenPos(start + new Vector2(MathF.Max(0, width - button), 0));
        CloseBounds = Vector4.Zero;
        if (separateClose && !context.Config.QuestLogPinned) {
            var close = ChromeControls.IconButton("##quest-log-close", GratisIcons.X, "", new(button));
            CloseBounds = ItemBounds();
            if (close) {
                CloseLog();
                gesture = ImGui.IsAnyMouseDown();
            }
        }
        ImGui.SetCursorScreenPos(start + new Vector2(0, button + (small ? GratisTheme.Grid : GratisTheme.Gap) * s));
    }

    private void DrawSearch(FieldOptions options) {
        if (focusSearch && searchOpen) {
            ImGui.SetKeyboardFocusHere();
            focusSearch = false;
        }
        ImGui.BeginDisabled(!searchOpen);
        var fieldQuery = query;
        TextField.Draw("##quest-log-search", ref fieldQuery, options);
        var io = ImGui.GetIO();
        searchActive = searchOpen && ImGui.IsItemActive();
        submitSearch = searchOpen && shortcutFocus && (searchActive || ImGui.IsItemDeactivated())
            && !io.KeyShift && !io.KeyAlt && !io.KeyCtrl && !io.KeySuper && !ImGui.IsItemEdited() && fieldQuery == query
            && ImGui.IsKeyPressed(ImGuiKey.Enter, false);
        if (searchOpen)
            query = fieldQuery;
        ImGui.EndDisabled();
        SearchBounds = ItemBounds();
    }

    private void DrawContent(float s) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.QuestList);
        searchActive = submitSearch = false;
        var context = MapDrawContext.Current;
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var list = ImGui.GetWindowDrawList();
        var inline = ImGui.GetContentRegionAvail().Y < 108 * s;
        DrawHeader(start, width, s, inline);
        if (ImGui.GetContentRegionAvail().Y < 24 * s) {
            EmptyState.Draw("Enlarge the map to read quests.", EmptyFaces.QuestHelper);
            return;
        }
        var shortPanel = ImGui.GetContentRegionAvail().Y < 180 * s;
        if (!shortPanel && Tab == QuestLogTab.Accepted)
            DrawScenario(s, width);
        searchReveal = UiMotion.Visibility(ImGui.GetID("##quest-log-search-reveal"), searchOpen);
        if (!inline && (searchOpen || searchReveal > .001f)) {
            var searchStart = ImGui.GetCursorScreenPos();
            var searchHeight = ImGui.GetFrameHeight() + 6 * s;
            list.PushClipRect(searchStart, searchStart + new Vector2(width, searchHeight * searchReveal), true);
            using (var reveal = new UiMotion.VisualScope(list, searchStart, searchReveal, Vector2.Zero))
                DrawSearch(new(FieldFaces.Quest));
            list.PopClipRect();
            ImGui.SetCursorScreenPos(searchStart + new Vector2(0, searchHeight * searchReveal));
        }
        var preferences = Tab == QuestLogTab.Accepted
            ? context.Config.GetAcceptedListPreferences(CurrentAcceptedListCharacter) : null;
        presentation.Filter(ActiveQuery, Tab, context.Config.QuestLogShowLocked, preferences);
        var scrollNotices = ImGui.GetContentRegionAvail().Y < 160 * s;
        if (!scrollNotices)
            DrawNotices();
        var remaining = ImGui.GetContentRegionAvail();
        if (remaining.Y < 8 * s) {
            ImGui.Dummy(Vector2.Zero);
            return;
        }
        remaining.X = MathF.Max(1, remaining.X - 4 * s);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        UiMotion.Child("##quest-log-rows", remaining, ImGuiWindowFlags.NoBackground | ImGuiWindowFlags.NoScrollWithMouse
            | (!IsOpen ? ImGuiWindowFlags.NoInputs : ImGuiWindowFlags.None));
        try {
            using var motion = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), ImGui.GetWindowPos(), Opacity,
                UiMotion.Full ? new Vector2((1 - Opacity) * 18 * s, 0) : Vector2.Zero);
            var min = ImGui.GetWindowPos();
            var max = min + ImGui.GetWindowSize();
            ListBounds = new(min.X, min.Y, max.X, max.Y);
            var filter = (Tab, ActiveQuery);
            UiMotion.ScrollList(reset: listFilter != filter);
            listFilter = filter;
            if (snapshot.Status != QuestLogStatus.Ready) {
                EmptyState.Draw(snapshot.Status == QuestLogStatus.Loading ? "Loading accepted quests..."
                    : "Quest data is unavailable. Try again when the character has loaded.", EmptyFaces.Quest);
                return;
            }
            if (presentation.Filtered.Length == 0) {
                if (scrollNotices) DrawNotices();
                if (Tab != QuestLogTab.Completed || !snapshot.HistoryLoading)
                    EmptyState.Draw(ActiveQuery.Length > 0 ? "No quests match your search." : QuestLogText.EmptyTab(Tab), EmptyFaces.Quest);
                return;
            }
            var top = ImGui.GetCursorScreenPos().Y + ImGui.GetScrollY();
            var compactList = remaining.Y < 96 * s;
            var rowWidth = MathF.Max(1, ImGui.GetContentRegionAvail().X - (compactList ? 4 : 6) * s);
            // Keep a compact single search result visible so Enter can select it.
            var showListHeading = !compactList || presentation.Filtered.Length != 1 || ActiveQuery.Length == 0;
            DrawAcceptedListSection("Pinned in Gratis", presentation.Pinned, rowWidth, top, s, showListHeading);
            if (compactList) {
                var count = presentation.Pinned.Length;
                foreach (var group in presentation.Groups)
                    foreach (var quest in group.Quests)
                        DrawRow(quest, rowWidth, top, s, trailingGap: ++count < presentation.Filtered.Length);
            }
            else
                foreach (var group in presentation.Groups)
                    DrawSection(group.Bucket, group.Quests, top, s);
            DrawAcceptedListSection("Hidden in Gratis", presentation.Hidden, rowWidth, top, s, showListHeading, hidden: true);
            if (scrollNotices) DrawNotices();
        }
        finally { ImGui.EndChild(); ImGui.PopStyleVar(2); }
    }

    private void DrawNotices() {
        if (Tab == QuestLogTab.Completed && snapshot.HistoryLoading)
            EmptyState.Draw("Checking completion history...", EmptyFaces.QuestHelper);
        if (Tab == QuestLogTab.Completed && snapshot.HistoryCapped || Tab == QuestLogTab.Unaccepted && snapshot.UnacceptedCapped)
            EmptyState.Draw("Showing the first 500 quests by name.", EmptyFaces.QuestHelper);
    }

    private readonly string[] tabIds = ["##quest-tab-0", "##quest-tab-1", "##quest-tab-2"];

    private readonly float[] tabText = new float[3];

    private void DrawCompactTabs(Vector2 start, float available, float size, float s) {
        Array.Clear(TabBounds);
        var gap = GratisTheme.Grid * s;
        var cycle = available < 3 * size + 2 * gap;
        var current = (int)Tab;
        for (var i = 0; i < (cycle ? 1 : 3); i++) {
            var index = cycle ? current : i;
            var action = cycle ? (index + 1) % 3 : index;
            var label = QuestLogText.TabLabel((QuestLogTab)index);
            if (cycle) label += "\nShow " + QuestLogText.TabLabel((QuestLogTab)action);
            var icon = index switch { 0 => GratisIcons.BookOpen, 1 => GratisIcons.Check, _ => GratisIcons.Plus };
            ImGui.SetCursorScreenPos(start + new Vector2(i * (size + gap), 0));
            if (ChromeControls.IconButton(tabIds[index], icon, label, new(size), selected: current == index,
                    iconColor: current == index ? GratisTheme.WarmAccent : GratisTheme.Secondary)) {
                Tab = (QuestLogTab)action;
                selected = 0;
                CloseDetail();
            }
            TabBounds[index] = ItemBounds();
        }
    }

    private void DrawTabs(float s, float available, Vector2 start) {
        using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
        var gap = TabFaces.QuestLog.Gap * s;
        var minInset = 3 * s;
        var text = 0f;
        for (var i = 0; i < 3; i++)
            text += tabText[i] = TextDrawing.Measure(QuestLogText.TabLabel((QuestLogTab)i)).X;
        var room = MathF.Max(0, available - 2 * gap);
        if (room + .1f < text + 6 * minInset) {
            DrawCompactTabs(start, available, 30 * s, s);
            return;
        }
        var inset = Math.Clamp((room - text) / 6, minInset, 8 * s);
        var height = TabFaces.QuestLog.Height * s;
        ImGui.SetCursorScreenPos(start);
        for (var i = 0; i < 3; i++) {
            if (i > 0) ImGui.SameLine(0, gap);
            var width = tabText[i] + 2 * inset;
            var tab = new TabStrip(tabIds[i], TabFaces.QuestLog, new Vector2(width, height), s);
            if (tab.Clicked) {
                Tab = (QuestLogTab)i;
                selected = 0;
                CloseDetail();
            }
            TabBounds[i] = ItemBounds();
            var label = QuestLogText.TabLabel((QuestLogTab)i);
            tab.Draw(label, Tab == (QuestLogTab)i);
        }
    }

    private void DrawScenario(float s, float width) {
        if (snapshot.Progress is not { Total: > 0 } progress)
            return;
        var context = MapDrawContext.Current;
        var list = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var accent = PaletteOverlay.ExpansionAccent(progress.Expansion);
        var crest = context.GetExpansionCrest(progress.Icon);
        if (crest.Handle != default) {
            var size = crest.Size * (24 * s / MathF.Max(1, MathF.Max(crest.Size.X, crest.Size.Y)));
            var iconStart = start + new Vector2(12 * s) - size / 2;
            list.AddImage(crest.Handle, iconStart, iconStart + size);
        }
        else
            GratisIcons.Draw(list, start + new Vector2(12 * s), GratisIcons.BookOpen, accent, 18 * s);
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
            var percent = $"{progress.Percentage}%";
            var textWidth = TextDrawing.Measure(percent).X;
            TextDrawing.Draw(list, start + new Vector2(32 * s, 4 * s), ImGui.GetColorU32(accent),
                ChromeControls.FitLabel(progress.Name, width - textWidth - 40 * s));
            TextDrawing.Draw(list, start + new Vector2(width - textWidth, 4 * s),
                ImGui.GetColorU32(GratisTheme.Primary), percent);
        }
        var bar = start + new Vector2(0, 30 * s);
        var barSize = new Vector2(width, 4 * s);
        list.AddRectFilled(bar, bar + barSize, ImGui.GetColorU32(accent with { W = .12f }),
            GratisTheme.Radius.Pill(barSize));
        var fill = barSize with { X = width * Math.Clamp((float)progress.Completed / progress.Total, 0, 1) };
        list.AddRectFilled(bar, bar + fill, ImGui.GetColorU32(accent), GratisTheme.Radius.Pill(fill));
        ImGui.Dummy(new(width, 42 * s));
        ProgressBounds = ItemBounds();
        if (ImGui.IsItemHovered())
            UiMotion.TooltipText($"{progress.Completed}/{progress.Total}. Includes patches; alternate starts count separately.");
    }

    private readonly Dictionary<QuestBucket, SectionHeaderCache> sectionHeaders = [];

    private void DrawSection(QuestBucket bucket, QuestLogQuest[] quests, float top, float s) {
        var start = ImGui.GetCursorScreenPos();
        var width = MathF.Max(1, ImGui.GetContentRegionAvail().X - 6 * s);
        var headerHeight = 32 * s;
        var gap = GratisTheme.Gap * s;
        var expanded = ActiveQuery.Length > 0 || !collapsed.Contains(bucket);
        var height = headerHeight + gap + (expanded ? quests.Length * (RowHeight(s) + gap) : 0);
        var headerY = MathF.Max(start.Y, MathF.Min(top, start.Y + height - headerHeight - gap));
        var header = new Vector2(start.X, headerY);
        ImGui.PushID((int)bucket);
        if (!sectionHeaders.TryGetValue(bucket, out var headingCache))
            sectionHeaders.Add(bucket, headingCache = new());
        if (SectionHeader.Sticky("##section", QuestBuckets.Label(bucket), headingCache.Count(quests.Length),
            header, width, s, expanded) && ActiveQuery.Length == 0) {
            if (!collapsed.Add(bucket))
                collapsed.Remove(bucket);
        }
        var b = ItemBounds();
        if (b.W > top && b.Y < ImGui.GetWindowPos().Y + ImGui.GetWindowHeight())
            sections[bucket] = b;
        var list = ImGui.GetWindowDrawList();
        ImGui.SetCursorScreenPos(start + new Vector2(0, headerHeight));
        ImGui.Dummy(new(0, gap));
        if (expanded) {
            list.PushClipRect(new(start.X, MathF.Max(top, headerY + headerHeight + gap)),
                ImGui.GetWindowPos() + ImGui.GetWindowSize(), true);
            foreach (var quest in quests)
                DrawRow(quest, width, headerY + headerHeight + gap, s);
            list.PopClipRect();
        }
        ImGui.PopID();
    }

    public static float ScenarioRimAlpha(double time, bool fullMotion) => fullMotion
        ? .16f + .06f * MathF.Sin((float)(time % 5) * MathF.Tau / 5) : .12f;

    private static float RowHeight(float s) => 52 * s;

    private bool MapShortcut => shortcutFocus && !ImGui.GetIO().WantTextInput
        && (ImGui.IsKeyPressed(ImGuiKey.M, false) || ImGui.GetIO().KeyShift && ImGui.IsKeyPressed(ImGuiKey.Enter, false));

    private bool SameTarget(ref (int Frame, uint Row, int? Target) previous, QuestLogQuest quest) {
        var frame = ImGui.GetFrameCount();
        var target = QuestTargetSelection.Choose(quest.Targets, viewedMap)?.InteractionId;
        var matches = target != null && previous == (frame - 1, quest.RowId, target);
        previous = (frame, quest.RowId, target);
        return matches;
    }

    private void DrawRow(QuestLogQuest quest, float width, float clipTop, float s, bool trailingGap = true,
        bool hiddenInGratis = false) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.QuestRow);
        var start = ImGui.GetCursorScreenPos();
        var height = MathF.Min(RowHeight(s), ImGui.GetWindowHeight());
        var size = new Vector2(width, height);
        var clip = ImGui.GetWindowDrawList();
        var readable = start.Y >= clip.GetClipRectMin().Y - 1 && start.Y + MathF.Min(height, 24 * s) <= clip.GetClipRectMax().Y + 1
            && start.X >= clip.GetClipRectMin().X - 1 && start.X + width <= clip.GetClipRectMax().X + 1;
        var actionable = IsOpen && readable && !ImGui.IsKeyDown(ImGuiKey.Escape);
        ImGui.PushID(presentation.For(quest).Id);
        var clicked = ChromeControls.Button(actionable ? "##quest" : "##quest-inactive", size);
        var hovered = actionable && ImGui.IsItemHovered() && ImGui.GetMousePos().Y >= clipTop;
        var b = ItemBounds();
        b.Y = MathF.Max(b.Y, clipTop);
        b.W = MathF.Min(b.W, ImGui.GetWindowPos().Y + ImGui.GetWindowHeight());
        if (b.W > b.Y)
            rows.Add((quest.RowId, b));
        var focused = ImGui.IsItemFocused() || !ImGui.GetIO().NavVisible && rowKeyboard && selected == quest.RowId;
        var mapKey = focused && readable && !searchOpen && SameTarget(ref rowTarget, quest) && MapShortcut;
        var unique = shortcutFocus && readable && searchOpen && presentation.Filtered.Length == 1 && !string.IsNullOrWhiteSpace(query);
        var match = unique && searchActive;
        if (unique && submitSearch && searchChoice == (ImGui.GetFrameCount() - 1, quest.RowId, query)) {
            selected = quest.RowId;
            rowKeyboard = true;
            OpenDetail(quest);
        }
        else if (hovered && ImGui.IsMouseClicked(ImGuiMouseButton.Right) || mapKey) {
            rowKeyboard = true;
            selected = quest.RowId;
            ShowOnMap(quest);
        }
        else if (focused && readable && shortcutFocus && !searchOpen && !ImGui.GetIO().KeyShift && ImGui.IsKeyPressed(ImGuiKey.Enter, false)
            || actionable && clicked && (ImGui.GetIO().NavVisible || ImGui.GetMousePos().Y >= clipTop)) {
            rowKeyboard = true;
            selected = quest.RowId;
            if (DetailOpen && detailQuest?.RowId == quest.RowId)
                CloseDetail();
            else
                OpenDetail(quest);
        }
        if (ImGui.IsItemVisible()) {
            var context = MapDrawContext.Current;
            var list = ImGui.GetWindowDrawList();
            var rowAccent = hiddenInGratis ? GratisTheme.Secondary : context.Config.AccentColor;
            var primary = hiddenInGratis ? Vector4.Lerp(GratisTheme.Primary, GratisTheme.Secondary, .45f)
                : GratisTheme.Primary;
            if (match && Opacity >= .99f)
                searchChoice = (ImGui.GetFrameCount(), quest.RowId, query);
            PaletteRowDrawing.Background(list, start, size, rowAccent, selected == quest.RowId,
                hovered, s);
            ChromeControls.Feedback(list, start, start + size, selected == quest.RowId, fill: false);
            if (match)
                list.AddRect(start + new Vector2(s), start + size - new Vector2(s), ImGui.GetColorU32(GratisTheme.Crystal),
                    GratisTheme.Radius.Control * s, ImDrawFlags.None, s);
            if (quest.RowId == CurrentScenarioQuestId) {
                ScenarioRimQuestId = quest.RowId;
                ScenarioRimOpacity = ScenarioRimAlpha(ImGui.GetTime(), UiMotion.Full);
                var color = (hiddenInGratis ? GratisTheme.Secondary : GratisTheme.WarmAccent) with { W = ScenarioRimOpacity };
                var radius = GratisTheme.Radius.Control * s;
                MapWindowDrawing.DrawGradientRing(list, start, start + size, radius, 4 * s, color with { W = color.W / 2 }, 2);
                FrameMaterialDrawing.DrawStroke(list, start, start + size, radius, s, color);
            }

            var compact = width < 190 * s || height < 46 * s;
            var single = height < 44 * s;
            var icon = RowIcon(quest);
            if (!single && icon.Handle != default) {
                var iconSize = icon.Size * (24 * s / MathF.Max(1, MathF.Max(icon.Size.X, icon.Size.Y)));
                var iconMin = start + new Vector2(18, 25) * s - iconSize / 2;
                if (hiddenInGratis)
                    list.AddImage(icon.Handle, iconMin, iconMin + iconSize, Vector2.Zero, Vector2.One,
                        ImGui.GetColorU32(Vector4.One with { W = .45f }));
                else
                    list.AddImage(icon.Handle, iconMin, iconMin + iconSize);
            }
            var text = single ? start + new Vector2(6 * s, (height - ImGui.GetFontSize()) / 2)
                : start + new Vector2(38, 8) * s;
            var textWidth = MathF.Max(1, width - (single ? 12 : 46) * s);
            var muted = Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .32f);
            float levelWidth = 0, priorityWidth = 0;
            if (!compact) {
                using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
                var level = presentation.For(quest).Level;
                levelWidth = TextDrawing.Measure(level).X + 12 * s;
                PaletteRowDrawing.Pill(list, start + new Vector2(width - levelWidth - 8 * s, 8 * s),
                    level, muted, s);
                if (QuestLogFlags.ShowPriority(quest, Tab)) {
                    priorityWidth = TextDrawing.Measure(QuestLogFlags.PriorityLabel).X + 12 * s;
                    PaletteRowDrawing.Pill(list, start + new Vector2(width - levelWidth - priorityWidth - 14 * s, 8 * s),
                        QuestLogFlags.PriorityLabel, hiddenInGratis ? muted : GratisTheme.WarmAccent, s);
                    priorityWidth += 6 * s;
                }
            }
            var shownName = ChromeControls.FitLabel(quest.Name,
                MathF.Max(1, textWidth - levelWidth - priorityWidth - (compact ? 0 : 8 * s)));
            var rowCut = compact || shownName != quest.Name;
            TextDrawing.Draw(list, text, ImGui.GetColorU32(primary), shownName);
            var objective = Tab == QuestLogTab.Unaccepted ? QuestLogTitleCase.Of(quest.StartNpc)
                : Tab == QuestLogTab.Completed ? ""
                : quest.Objective.Length > 0 ? quest.Objective
                : QuestLogFlags.ObjectiveFallback(quest);
            if (!single) {
                using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push();
                var dutyWidth = !compact && quest.Duty.Length > 0 ? TextDrawing.Measure("Duty").X + 12 * s : 0;
                var progress = Tab == QuestLogTab.Unaccepted ? "" : quest.ObjectiveProgress;
                var progressWidth = progress.Length > 0 ? TextDrawing.Measure(progress).X : 0;
                if (progressWidth > textWidth - 30 * s) progressWidth = 0;
                var hiddenWidth = !compact && QuestLogFlags.ShowHidden(quest, Tab)
                    ? TextDrawing.Measure(QuestLogFlags.HiddenLabel).X + 12 * s : 0;
                var dutyInset = dutyWidth > 0 ? dutyWidth + 8 * s : 0;
                var pillInset = dutyInset + (hiddenWidth > 0 ? hiddenWidth + (dutyWidth > 0 ? 6 : 8) * s : 0);
                var shownObjective = ChromeControls.FitLabel(objective,
                    MathF.Max(1, textWidth - pillInset - (progressWidth > 0 ? progressWidth + 8 * s : 0)));
                rowCut |= shownObjective != objective;
                TextDrawing.Draw(list, text + new Vector2(0, 20 * s), ImGui.GetColorU32(muted), shownObjective);
                if (progressWidth > 0)
                    TextDrawing.Draw(list, text + new Vector2(textWidth - progressWidth - pillInset, 20 * s),
                        ImGui.GetColorU32(primary), progress);
                if (dutyWidth > 0)
                    PaletteRowDrawing.Pill(list, start + new Vector2(width - dutyWidth - 8 * s, 28 * s),
                        "Duty", hiddenInGratis ? muted : GratisTheme.Crystal, s);
                if (hiddenWidth > 0)
                    PaletteRowDrawing.Pill(list, start + new Vector2(width - dutyInset - (dutyWidth > 0 ? 6 : 8) * s
                        - hiddenWidth, 28 * s), QuestLogFlags.HiddenLabel, muted, s);
            }
            if (rowCut && (hovered || focused && ImGui.GetIO().NavVisible && b.W > b.Y))
                ChromeControls.Tooltip(quest.Name + (compact ? "\n" + presentation.For(quest).Level : "")
                    + (compact && QuestLogFlags.ShowPriority(quest, Tab) ? " · " + QuestLogFlags.PriorityLabel : "")
                    + (compact && QuestLogFlags.ShowHidden(quest, Tab) ? " · " + QuestLogFlags.HiddenChip : "")
                    + (objective.Length > 0 ? "\n" + objective : "")
                    + (quest.ObjectiveProgress.Length > 0 ? "\n" + quest.ObjectiveProgress : "")
                    + (quest.Duty.Length > 0 ? "\n" + quest.Duty : "")
                    + (quest.DestinationNote.Length > 0 ? "\n" + quest.DestinationNote
                        : quest.Targets.Count == 0 ? "\nNo map destination is currently available." : ""));
        }
        if (trailingGap) {
            ImGui.SetCursorScreenPos(start + new Vector2(0, height));
            ImGui.Dummy(new(0, GratisTheme.Gap * s));
        }
        ImGui.PopID();
    }

    private static Vector4 ItemBounds() {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        return new(min.X, min.Y, max.X, max.Y);
    }

    private static bool BeginPanel(Vector2 size, ImGuiWindowFlags flags) =>
#if GRATIS_PREVIEW
        ImGui.BeginChild("##quest-log", size, ImGuiChildFlags.AlwaysUseWindowPadding, flags);
#else
        ImGui.BeginChild("##quest-log", size, false, flags | ImGuiWindowFlags.AlwaysUseWindowPadding);
#endif

    public void DrawMarkerHover(Gratis.Classes.MarkerInfo marker) {
        if (!MapDrawContext.Current.Config.IsGratis || !IsOpen || HoveredQuestId == 0
            || marker.ObjectiveId is not { } id || (id < 65536 ? id + 65536 : id) != HoveredQuestId)
            return;
        var center = marker.Position + marker.Offset + ImGui.GetWindowPos();
        var radius = MarkerVisual.HalfSize(marker).Length() + 4 * GratisTheme.ChromeScale;
        if (!Gratis.Classes.MapShape.ContainsSymbol(center, new(radius)))
            return;
        var pulse = UiMotion.Full ? .65f + .2f * MathF.Sin((float)ImGui.GetTime() * 4) : .75f;
        ImGui.GetWindowDrawList().AddCircle(center, radius,
            ImGui.GetColorU32(GratisTheme.Crystal with { W = pulse }), 32, GratisTheme.ChromeScale);
    }
}
