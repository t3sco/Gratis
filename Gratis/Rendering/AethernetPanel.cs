using System;
using System.Collections.Generic;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class AethernetPanel {
    public const string WindowTitle = "Aethernet";
    public const string EmptyText = "No aethernet destinations here.";
    public const string SentText = "Travelling...";
    public const string NextStopText = "Next stop";
    public const string StalledText = "The game did not respond. Choose again to retry.";
    public const float Width = 340, Height = 560, MinWidth = 280;
    public const string FilterHint = "Filter destinations...";
    public const uint FilterCapacity = 64;
    public const double HoverDwell = .12, MessageSeconds = 4, SendTimeout = 6;
    private const float Pad = 12, CloseSize = 30, RowHeight = 34, HeadingHeight = 28, CardHeight = 48, FieldHeight = 36;
    private const float TitleHeight = CloseSize + 8, CardGap = 8, FilterGap = 4, RowGap = 4;
    private const float StripHeight = 32, StripGap = 6, StripSpace = StripHeight + StripGap + 2;
    public const float MinHeight = 2 * Pad + TitleHeight + CardHeight + CardGap + FieldHeight + FilterGap
        + HeadingHeight + RowHeight + RowGap + StripSpace;
    public const ImGuiWindowFlags GratisFlags = ImGuiWindowFlags.NoTitleBar | ImGuiWindowFlags.NoCollapse
        | ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse | ImGuiWindowFlags.NoBackground;

    private readonly IAethernetSource source;
    private readonly IAethernetTravel travel;
    private readonly List<(AethernetRow Row, Vector4 Bounds)> rows = [];
    private AethernetView view = AethernetView.Empty;
    private long viewRevision = -1;
    private string viewQuery = "\0";
    private string query = "";
    private uint selectedId;
    private bool selectedByArrow;
    private bool hasSelection, scrollToSelected, swallowEscape, dismissed, filterActive, lit, visiting;
    private bool suppressChoice, submitSelection;
    private int visibleNumbers, numbersFrame = -1;
    private bool CanChoose => !suppressChoice && !Busy && !dismissed;
    private int opens, actedFrame = -1, selectionVisibleFrame = -1;
    private double sentAt = double.NaN, messageAt = double.NegativeInfinity, pendingSince;
    private uint litId;
    private AethernetEntry? pending;
    private const int GuideScrollFrames = 30;
    private uint guideScrolledFor;
    private int guideScrollTries;
    private AethernetRow? guideTipRow;
    private string guideTip = "";
    private string message = "";

    public AethernetPanel(IAethernetSource source, IAethernetTravel travel) {
        this.source = source;
        this.travel = travel;
    }

    public Action<AethernetEntry?>? Highlight { get; set; }
    public Action? Dismissed { get; set; }
    public Func<uint?>? GuideTarget { get; set; }
    public uint GuideId { get; private set; }
    public Vector4 GuideRowBounds { get; private set; }
    public Vector4 GuideChipBounds { get; private set; }

    public AethernetView View => view;
    public string Query => query;
    public string Message => message;
    public bool IsDismissed => dismissed;
    public bool Busy => !double.IsNaN(sentAt);
    public bool KeyboardCaptured => swallowEscape;
    public int Chosen { get; private set; }
    public Vector4 WindowBounds { get; private set; }
    public Vector4 CloseBounds { get; private set; }
    public Vector4 CardBounds { get; private set; }
    public Vector4 FilterBounds { get; private set; }
    public Vector4 ListBounds { get; private set; }
    public IReadOnlyList<(AethernetRow Row, Vector4 Bounds)> Rows => rows;
    public int HeadingsDrawn { get; private set; }
    public int SelectedIndex => hasSelection ? AethernetModel.Find(view, selectedId) : -1;
    public bool IsLit => lit;
    public uint LitId => litId;

    public static bool IsEligible(MapDrawingConfig config, bool isPvP, IAethernetSource source) =>
        config.UseAethernetWindow && config.IsGratis && !isPvP && source.Open && source.Snapshot is not null;

    public static void PushStyle() {
        var s = LayoutScale(ImGui.GetMainViewport().Size);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(Pad * s));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, GratisTheme.Radius.Popup * s);
    }

    public static void PopStyle() => ImGui.PopStyleVar(3);

    public static Vector2 Size(float scale) => new Vector2(Width, Height) * scale;

    private static float LayoutScale(Vector2 display) => MathF.Min(GratisTheme.ChromeScale,
        MathF.Min(MathF.Max(1, display.X) / MinWidth, MathF.Max(1, display.Y) / MinHeight));

    public static Vector2 MinimumSize(Vector2 display, bool gamepad = false) {
        var size = new Vector2(MinWidth, MinHeight + (gamepad ? FieldHeight : 0)) * LayoutScale(display);
        return Vector2.Min(new(MathF.Ceiling(size.X), MathF.Ceiling(size.Y)), display);
    }

    public static Vector2 DefaultPosition(Vector2 display, Vector2 mapPosition, Vector2 mapSize, float scale,
        bool withMap = false) {
        var size = Vector2.Min(withMap ? SizeWithMap(scale) : Size(scale), display);
        var gap = GratisTheme.Gap * scale * 2;
        var y = MathF.Max(0, MathF.Min(mapPosition.Y, display.Y - size.Y));
        var right = mapPosition.X + mapSize.X + gap;
        if (right >= 0 && right + size.X <= display.X)
            return new(MathF.Round(right), MathF.Round(y));
        var left = mapPosition.X - gap - size.X;
        if (left >= 0 && left + size.X <= display.X)
            return new(MathF.Round(left), MathF.Round(y));
        return new(MathF.Round((display.X - size.X) / 2), MathF.Round(MathF.Max(0, (display.Y - size.Y) / 2)));
    }

    public bool Update(MapDrawingConfig config, bool isPvP, double now) {
        swallowEscape &= ImGui.IsKeyDown(ImGuiKey.Escape);
        if (swallowEscape)
            ImGui.SetNextFrameWantCaptureKeyboard(true);
        if (!source.Open || source.Snapshot is null) {
            Reset();
            return false;
        }
        visiting = true;
        if (!config.UseAethernetWindow || !config.IsGratis || isPvP || dismissed) {
            LetGo();
            return false;
        }
        return true;
    }

    public void Release() => LetGo();

    internal void ResetOpening() => Reset();

    public void Dismiss() {
        if (dismissed)
            return;
        dismissed = true;
        LetGo();
        Dismissed?.Invoke();
    }

    private void Reset() {
        LetGo();
        if (!visiting)
            return;
        visiting = false;
        dismissed = false;
        query = "";
        viewQuery = "\0";
        viewRevision = -1;
        view = AethernetView.Empty;
        hasSelection = scrollToSelected = filterActive = selectedByArrow = false;
        selectionVisibleFrame = numbersFrame = mapMarkersFrame = -1;
        visibleNumbers = 0;
        sentAt = double.NaN;
        message = "";
        messageAt = double.NegativeInfinity;
        rows.Clear();
        ResetMap();
        housingPointerEngaged = false;
        GuideId = guideScrolledFor = 0;
        guideTipRow = null;
        guideScrollTries = 0;
        gamepadTab = GamepadTab.Destinations;
        controllerFocused = true;
        mapStickActive = drewFullMap = false;
        searchCharacter = 0;
        searchCharacterRevision = -1;
        searchCharacters = [];
        GuideRowBounds = GuideChipBounds = Vector4.Zero;
        WindowBounds = CloseBounds = CardBounds = FilterBounds = ListBounds = Vector4.Zero;
        opens++;
    }

    private void LetGo() {
        HideMap();
        litId = 0;
        pending = null;
        if (lit)
            Highlight?.Invoke(null);
        lit = false;
    }

    private void Say(string text, double now) {
        message = text;
        messageAt = now;
    }

    private void Choose(AethernetRow row, double now) {
        if (!CanChoose || !row.Enabled || actedFrame == ImGui.GetFrameCount())
            return;
        actedFrame = ImGui.GetFrameCount();
        Chosen++;
        if (GuideId != 0 && row.Entry.AetheryteId == GuideId) {
            guideScrolledFor = 0;
            guideScrollTries = 0;
        }
        var reason = travel.Choose(row.Entry);
        if (reason.Length == 0) {
            sentAt = now;
            message = "";
        }
        else
            Say(reason, now);
    }

    private void Refresh() {
        var snapshot = source.Snapshot;
        var revision = snapshot?.Revision ?? -1;
        if (revision == viewRevision && query == viewQuery)
            return;
        suppressChoice = true;
        rowPressedId = panePressedId = 0;
        var queryChanged = query != viewQuery;
        view = AethernetModel.Build(snapshot, query);
        viewRevision = revision;
        viewQuery = query;
        if (queryChanged) {
            selectedByArrow = false;
            var start = AethernetModel.Start(view);
            hasSelection = start >= 0;
            selectedId = hasSelection ? view.Choosable[start].Entry.DestinationId : 0;
            scrollToSelected = hasSelection;
        }
        else if (hasSelection && AethernetModel.Find(view, selectedId) < 0)
            hasSelection = false;
    }

    private static ImGuiKey Digit(int number, bool keypad) =>
#if GRATIS_PREVIEW
        keypad ? ImGuiKey.Keypad0 + number : ImGuiKey._0 + number;
#else
        keypad ? ImGuiKey.Keypad0 + number : ImGuiKey.Key0 + number;
#endif

    private char TypedChar() {
        for (var key = ImGuiKey.A; key <= ImGuiKey.Z; key++)
            if (ImGui.IsKeyPressed(key, false))
                return (char)('a' + (key - ImGuiKey.A));
        if (ImGui.IsKeyPressed(ImGuiKey.Apostrophe, false))
            return (char)39;
        if (ImGui.IsKeyPressed(ImGuiKey.Minus, false))
            return '-';
        return query.Length > 0 && query[^1] != (char)32 && ImGui.IsKeyPressed(ImGuiKey.Space, false) ? (char)32 : (char)0;
    }

    private void HandleFilterKeys() {
        var io = ImGui.GetIO();
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            return;
        ImGui.SetNextFrameWantCaptureKeyboard(true);
        if (ImGui.IsKeyPressed(ImGuiKey.Escape, false)) {
            swallowEscape = true;
            suppressChoice = true;
            if (query.Length > 0 && !filterActive)
                query = "";
            else if (query.Length == 0)
                Dismiss();
            return;
        }
        if (!filterActive && !io.KeyCtrl && !io.KeyAlt) {
            if (TypedChar() is var typed && typed != (char)0 && query.Length < FilterCapacity - 1)
                query += typed;
            else if (ImGui.IsKeyPressed(ImGuiKey.Backspace))
                DeleteFilterCharacter();
        }
    }

    private void HandleChoiceKeys() {
        submitSelection = false;
        var frame = ImGui.GetFrameCount();
        var previousNumbers = numbersFrame == frame - 1 ? visibleNumbers : 0;
        numbersFrame = frame;
        visibleNumbers = 0;
        if (!ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            return;
        var step = (ImGui.IsKeyPressed(ImGuiKey.DownArrow) ? 1 : 0) - (ImGui.IsKeyPressed(ImGuiKey.UpArrow) ? 1 : 0);
        if (step != 0 && view.Choosable.Count > 0) {
            MoveSelection(step);
            return;
        }
        if (!CanChoose)
            return;
        if ((ImGui.IsKeyPressed(ImGuiKey.Enter, false) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter, false))
            && SelectedIndex >= 0) {
            submitSelection = selectionVisibleFrame == ImGui.GetFrameCount() - 1;
            scrollToSelected = true;
            return;
        }
        var io = ImGui.GetIO();
        if (filterActive || io.KeyCtrl || io.KeyAlt)
            return;
        for (var number = 1; number <= AethernetModel.NumberKeys; number++)
            if ((ImGui.IsKeyPressed(Digit(number, false), false) || ImGui.IsKeyPressed(Digit(number, true), false))
                && AethernetModel.ForNumber(view, number) is { } row) {
                selectedId = row.Entry.DestinationId;
                hasSelection = selectedByArrow = scrollToSelected = true;
                submitSelection = (previousNumbers & (1 << number)) != 0;
                break;
            }
    }

    private void MoveSelection(int step, bool markersOnly = false, bool fromStart = false) {
        var previous = fromStart ? -1 : SelectedIndex;
        var next = AethernetModel.Move(view, previous, step);
        while (markersOnly && next >= 0 && next != previous && !HasMapMarker(view.Choosable[next])) {
            previous = next;
            next = AethernetModel.Move(view, previous, step);
        }
        if (next < 0 || markersOnly && !HasMapMarker(view.Choosable[next]))
            return;
        SelectByNavigation(next);
    }

    private void SelectByNavigation(int index) {
        hasSelection = selectedByArrow = scrollToSelected = true;
        selectedId = view.Choosable[index].Entry.DestinationId;
    }

    private void UpdateHighlight(AethernetEntry? candidate, double now) {
        if (candidate?.DestinationId != pending?.DestinationId) {
            pending = candidate;
            pendingSince = now;
            if (candidate is null && lit) {
                lit = false;
                litId = 0;
                Highlight?.Invoke(null);
            }
        }
        else if (candidate is not null && litId != candidate.DestinationId && now - pendingSince >= HoverDwell) {
            lit = true;
            litId = candidate.DestinationId;
            Highlight?.Invoke(candidate);
        }
    }

    private AethernetEntry? Target(AethernetEntry? hovered) =>
        hovered ?? (hasSelection && SelectedIndex is >= 0 and var i ? view.Choosable[i].Entry : null);

    public void Draw(MapDrawingConfig config, double now) {
        suppressChoice = Busy;
        Refresh();
        if (Busy && now - sentAt > SendTimeout) {
            sentAt = double.NaN;
            Say(StalledText, now);
        }
        var origin = ImGui.GetWindowPos();
        WindowBounds = new(origin.X, origin.Y, origin.X + ImGui.GetWindowWidth(), origin.Y + ImGui.GetWindowHeight());
        DrawGratis(now);
    }
}
