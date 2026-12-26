using System;
using System.Collections.Generic;
using System.Numerics;
using Gratis.Classes;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class ContextMenu {
    private const string Popup = "##gratis-glass-context";
    private Vector2 anchor;
    private MarkerInfo? candidate;
    private int candidateFrame = -1, selected = -1;
    private uint map, territory;
    private bool swallowEscape, resetScroll;
    private ContextMenuItem? presented, pressed;
    private int presentedFrame, revealIndex = -1;
    private readonly List<MenuRowCache> rowCache = [];
    public bool IsOpen { get; private set; }
    public bool CapturesInput { get; private set; }
    internal bool FlagShortcutPressed { get; private set; }
    public Vector2 Min { get; private set; }
    public Vector2 Max { get; private set; }
    public Dictionary<string, Vector2> Rows { get; } = [];
    public int Selected => selected;
    public void Prepare(MapDrawingConfig config) {
        FlagShortcutPressed = config.IsGratis && ImGui.GetIO().KeyCtrl && ImGui.IsMouseClicked(ImGuiMouseButton.Right);
        swallowEscape &= ImGui.IsKeyDown(ImGuiKey.Escape);
        CapturesInput = (IsOpen || swallowEscape) && config.IsGratis && config.GratisContextMenu;
        if (CapturesInput)
            Capture();
        else if (!config.IsGratis || !config.GratisContextMenu)
            IsOpen = false;
    }

    public void Observe(MarkerInfo marker) {
        if (!FlagShortcutPressed && !IsOpen && ImGui.IsItemHovered() && ImGui.IsMouseClicked(ImGuiMouseButton.Right)) {
            candidate = marker;
            candidateFrame = ImGui.GetFrameCount();
        }
    }

    public void Open(IMapWindowHost host, Vector2 screen, Vector2 origin, MarkerInfo? marker = null) {
        anchor = screen;
        Marker = marker;
        map = host.Renderer.ViewedMapId;
        territory = host.Renderer.ViewedTerritoryId;
        World = host.Renderer.ScreenToWorld(marker == null ? screen
            : marker.Position + marker.Offset + ImGui.GetWindowPos(),
            origin);
        Build(host);
        ResetPage();
        IsOpen = CapturesInput = true;
        ImGui.OpenPopup(Popup);
        Capture();
    }

    private void Capture() {
        ImGui.SetNextFrameWantCaptureKeyboard(true);
        ImGui.SetNextFrameWantCaptureMouse(true);
        Actions?.CaptureKeys();
    }

    private static bool ImGuiShift() => ImGui.GetIO().KeyShift;
    internal Action<string> WriteClipboard { get; set; } = text => ImGui.SetClipboardText(text);
    public void Copy(string text) {
        text = text.Replace('\t', ' ');
        WriteClipboard(text);
        Notify("Copied " + text);
    }
    private void CopyFlagLink() {
        WriteClipboard("<flag>");
        Notify("Copied <flag>: paste in chat and press Enter");
    }
    private string toast = "";
    private double toastUntil;
    public string Toast => toast;
    public void Notify(string message) {
        toast = message;
        toastUntil = ImGui.GetTime() + 3;
    }

    public void Draw(IMapWindowHost host, Vector2 origin) {
        Rows.Clear();
        if (!host.Config.IsGratis)
            return;
        if (!FlagShortcutPressed && host.Config.GratisContextMenu && host.Renderer.ViewportReady && !IsOpen && !LensDrawing.InputActive
            && !(host.Config.QuickFilterBar && FilterBarDrawing.InputActive)
            && !MapDrawContext.Current.WindowMoveInputBlocked
            && ImGui.IsWindowHovered(ImGuiHoveredFlags.AllowWhenBlockedByActiveItem)
            && MapShape.Contains(ImGui.GetMousePos()) && ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            Open(host, ImGui.GetMousePos(), origin, candidateFrame == ImGui.GetFrameCount() ? candidate : null);
        if (IsOpen && (!host.Renderer.ViewportReady || map != host.Renderer.ViewedMapId || territory != host.Renderer.ViewedTerritoryId))
            IsOpen = false;
        if (current.Count > 0)
            DrawPopup(host);
        DrawToast();
    }

    private void DrawPopup(IMapWindowHost host) {
        var context = MapDrawContext.Current;
        var s = GratisTheme.ChromeScale;
        var (min, max) = ChromeLayout.SafeBounds();
        var compact = max.X - min.X < 150 * s;
        var padding = (compact ? GratisTheme.Grid : 6) * s;
        var rowHeight = GratisTheme.ControlHeight * s;
        var size = Vector2.Min(new Vector2(306 * s, current.Count * rowHeight + 2 * padding),
            Vector2.Max(new Vector2(1), max - min));
        Min = Vector2.Clamp(anchor, min, Vector2.Max(min, max - size));
        Max = Min + size;
        ImGui.SetNextWindowPos(Min);
        ImGui.SetNextWindowSize(size);
        using var font = context.GetChromeFont((compact ? GratisTheme.SmallTextSize : GratisTheme.TextSize) * s,
            ChromeFontRole.Body)?.Push();
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(padding));
        ImGui.PushStyleVar(ImGuiStyleVar.PopupBorderSize, 0);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, GratisTheme.Radius.Popup * s);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, GratisTheme.Radius.Pill(new(ImGui.GetStyle().ScrollbarSize)));
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, GratisTheme.Radius.Inner(GratisTheme.Radius.Control * s, 2 * s));
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, Vector2.Zero);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, Vector4.Zero);
        try {
            using var popup = UiMotion.Popup(Popup, IsOpen && !ImGui.IsKeyPressed(ImGuiKey.Escape, false), Min, size,
                ImGuiWindowFlags.NoMove | ImGuiWindowFlags.NoSavedSettings);
            if (!popup.Visible) {
                IsOpen = false;
                return;
            }
            IsOpen = CapturesInput = popup.Interactive;
            if (popup.Interactive)
                Capture();
            context.Chrome.Reveal(host.Now);
            if (current.Count == 0) {
                if (popup.Interactive)
                    Close();
                return;
            }
            if (popup.Interactive && ImGui.IsKeyPressed(ImGuiKey.DownArrow))
                selected = (selected + 1) % current.Count;
            if (popup.Interactive && ImGui.IsKeyPressed(ImGuiKey.UpArrow))
                selected = selected < 0 ? current.Count - 1 : (selected + current.Count - 1) % current.Count;
            var enter = popup.Interactive && ImGui.IsKeyPressed(ImGuiKey.Enter, false);
            var navigating = popup.Interactive
                && (ImGui.IsKeyPressed(ImGuiKey.UpArrow) || ImGui.IsKeyPressed(ImGuiKey.DownArrow));
            ContextMenuItem? activate = null;
            var height = MathF.Max(1, size.Y - 2 * padding);
            ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
            var child = UiMotion.Child("##context-actions", new Vector2(0, height),
                ImGuiWindowFlags.NoScrollWithMouse
                    | (popup.Interactive ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoInputs));
            try {
                if (child)
                    activate = DrawItems(s, compact, height, popup.Interactive, navigating, enter);
            }
            finally { ImGui.EndChild(); ImGui.PopStyleVar(); }
            if (activate != null)
                Activate(activate);
        }
        finally { ImGui.PopStyleColor(); ImGui.PopStyleVar(6); }
    }

    private ContextMenuItem? DrawItems(float s, bool compact, float height, bool interactive, bool navigating, bool enter) {
        var scroll = UiMotion.ScrollList(resetScroll, interrupt: navigating);
        if (resetScroll && ImGui.GetScrollY() > 0)
            ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ImGui.GetScrollY());
        resetScroll = false;
        using var motion = UiMotion.Surface("##context-rows-motion", Min, interactive);
        var profile = compact ? RowFaces.Context with {
            TextInset = GratisTheme.Grid, TrailingInset = GratisTheme.Grid, IconSize = 0,
            ChildReserve = 16, ChildInset = 8, Height = Math.Clamp(height / (2 * s), 24, GratisTheme.ControlHeight)
        } : RowFaces.Context;
        var width = MathF.Max(1, ImGui.GetContentRegionAvail().X);
        var list = ImGui.GetWindowDrawList();
        var clip = list.GetClipRectMin();
        var end = list.GetClipRectMax();
        var frame = ImGui.GetFrameCount();
        var previous = presentedFrame == frame - 1 ? presented : null;
        if (navigating)
            revealIndex = selected;
        else if (ImGui.GetIO().MouseWheel != 0 || ImGui.IsMouseDown(ImGuiMouseButton.Left))
            revealIndex = -1;
        presented = null;
        presentedFrame = frame;
        ContextMenuItem? activate = null;
        for (var i = 0; i < current.Count; i++) {
            var item = current[i];
            var enabled = item.Invoke != null || item.Children != null;
            var children = item.Children != null;
            var labelWidth = width - (profile.TextInset + (children ? profile.ChildReserve : profile.TrailingInset)) * s;
            var wrap = labelWidth > 0 && TextDrawing.Measure(item.Label).X > labelWidth
                ? TextDrawing.Measure(item.Label, labelWidth).Y : 0;
            if (wrap + GratisTheme.Gap * s > height)
                wrap = 0;
            var face = profile with { Height = MathF.Max(profile.Height, wrap / s + GratisTheme.Gap) };
            if (i == rowCache.Count) rowCache.Add(new("##context-row-" + i));
            var row = new MenuRow(rowCache[i], new(face, s, Width: width, Icon: item.Icon,
                Enabled: enabled, Children: children, WrappedHeight: wrap));
            var bottom = row.Min + row.Size;
            Rows[item.Label] = row.Min + row.Size / 2;
            var visible = interactive && motion.Alpha >= .05f && row.Min.X >= clip.X - 1 && row.Min.Y >= clip.Y - 1
                && bottom.X <= end.X + 1 && bottom.Y <= end.Y + 1;
            if (ImGui.IsItemActivated())
                pressed = visible ? item : null;
            if (!visible && ReferenceEquals(pressed, item))
                pressed = null;
            if (visible && row.Hovered && !navigating && ImGui.GetIO().MouseDelta != Vector2.Zero) {
                selected = i;
                revealIndex = -1;
            }
            if (i == selected) {
                if (visible)
                    revealIndex = -1;
                else if (enter || revealIndex == i) {
                    revealIndex = i;
                    UiMotion.ScrollToItem(scroll, 1);
                }
            }
            var highlighted = row.Draw(item.Label, i == selected);
            if (visible && highlighted)
                presented = item;
            if (!enabled) UnavailableDrawing.Control(UnavailableReason.Action(item.Unavailable), s);
            if (visible && enabled && (row.Clicked && ReferenceEquals(pressed, item)
                || enter && !navigating && highlighted && ReferenceEquals(previous, item)))
                activate = item;
        }
        if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
            pressed = null;
        return activate;
    }

    private void ResetPage() {
        selected = revealIndex = -1;
        pressed = presented = null;
        resetScroll = true;
    }

    private void Activate(ContextMenuItem item) {
        if (item.Children is { } children) {
            var sub = new List<ContextMenuItem> { new("Back", GratisIcons.ArrowLeft,
                () => { current = items; ResetPage(); }, KeepOpen: true) };
            sub.AddRange(children);
            current = sub;
            ResetPage();
            return;
        }
        if (item.Invoke == null)
            return;
        LastAction = item.Label;
        item.Invoke();
        if (!item.KeepOpen)
            Close();
    }

    private void Close() {
        swallowEscape = ImGui.IsKeyDown(ImGuiKey.Escape);
        IsOpen = false;
        ImGui.CloseCurrentPopup();
    }

    private void DrawToast() {
        var alpha = UiMotion.Visibility(ImGui.GetID("##toast-motion"),
            toast.Length > 0 && ImGui.GetTime() < toastUntil);
        if (alpha <= .001f || IsOpen)
            return;
        var context = MapDrawContext.Current;
        var s = GratisTheme.ChromeScale;
        var (min, max) = ChromeLayout.SafeBounds();
        var available = max - min;
        var compact = available.X < 210 * s;
        using var font = context.GetChromeFont((compact ? GratisTheme.SmallTextSize : GratisTheme.TextSize) * s,
            ChromeFontRole.Chip)?.Push();
        var padding = (compact ? new Vector2(GratisTheme.Grid) : new Vector2(12, 8)) * s;
        var inner = available - padding * 2;
        if (inner.X <= 0 || inner.Y <= 0)
            return;
        var text = toast;
        var measured = TextDrawing.Measure(text, inner.X);
        if (measured.Y > inner.Y) {
            var split = toast.LastIndexOf('(');
            text = split > 0 && toast.StartsWith("Copied ", StringComparison.Ordinal)
                ? "Copied " + toast[split..] : ChromeControls.FitLabel(toast, inner.X);
            measured = TextDrawing.Measure(text, inner.X);
        }
        var size = Vector2.Min(available, measured + 2 * padding);
        var pos = new Vector2((min.X + max.X - size.X) / 2, Math.Clamp(
            ImGui.GetWindowPos().Y + ImGui.GetWindowHeight() - 112 * s, min.Y, MathF.Max(min.Y, max.Y - size.Y)));
        var list = ImGui.GetWindowDrawList();
        using var motion = new UiMotion.VisualScope(list, pos, alpha,
            UiMotion.Full ? new Vector2(0, (1 - alpha) * 6 * s) : Vector2.Zero);
        MapWindowDrawing.DrawSurface(list, pos, pos + size, GratisTheme.Radius.Card * s, surfaceOpacity: 1);
        TextDrawing.Draw(list, pos + padding, ImGui.GetColorU32(GratisTheme.Primary), text, inner.X);
    }
}
