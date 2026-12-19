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

public readonly record struct LocationMenuParent(string Name, Action Open);

public interface ILocationMenuSource {
    IPaletteSource Places { get; }
    IReadOnlyList<LocationMenuParent> Parents { get; }
    string WeatherHint => "";
    string AetherHint => "";
}

public static class LocationMenuDrawing {
    private const string Popup = "Gratis_Location_Menu";
    private const float UpSize = 28, UpInset = GratisTheme.Gap;
    private static string upName = "", upTooltip = "";
    private static Vector4 upBounds;
    private static readonly Dictionary<string, long> Recent = new();
    private static MapDrawContext? context;
    private static int frame = -2, serial, revision = -1;
    private static uint map, territory;
    private static int selected, presentedFrame;
    private static int? presented;
    private static bool resetResults, resetHierarchy, reveal;
    private static bool open, focus, swallowEscape, closing, cardPressed;
    private static string query = "", searched = "", region = "";
    private static string queryInputId = "##location-query-0";
    private static PlaceEntry[] zones = [], siblings = [];
    private static string[] siblingLabels = [], resultLabels = [];
    private static PlaceResult[] results = [];
    private static IReadOnlyList<LocationMenuParent> parents = [];
    private static readonly List<string> parentIds = [];
    private static readonly Dictionary<string, MenuRowCache> rowCache = [];
    private static readonly List<(string Id, Vector4 Bounds)> rows = [];
    public static IReadOnlyList<(string Id, Vector4 Bounds)> Rows => rows;
    public static IReadOnlyList<PlaceResult> Results => results;
    public static string Query => query;
    public static Vector4 CardBounds { get; private set; }
    public static Vector4 UpBounds => Current ? upBounds : Vector4.Zero;
    public static Vector4 PopoverBounds { get; private set; }
    public static Vector4 SearchBounds { get; private set; }
    private static bool Current => ReferenceEquals(context, MapDrawContext.Current)
        && MapDrawContext.Current.Config.IsGratis && !MapDrawContext.Current.IsPvP
        && frame >= ImGui.GetFrameCount() - 1;
    public static bool IsOpen => Current && open;
    public static bool CapturesKeyboard => Current && (open || closing || swallowEscape && ImGui.IsKeyDown(ImGuiKey.Escape));
    public static bool InputActive => CapturesKeyboard || Current && MapDrawContext.Current.LocationMenu != null
        && (cardPressed || !ImGui.IsMouseDown(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Left))
        && ImGui.IsMouseHoveringRect(new(CardBounds.X, CardBounds.Y), new(CardBounds.Z, CardBounds.W), false);

    public static void PrepareInput() {
        if (!Current)
            return;
        if (open)
            MapDrawContext.Current.Chrome.Reveal(ImGui.GetTime());
        if (CapturesKeyboard)
            ImGui.SetNextFrameWantCaptureKeyboard(true);
    }

    internal static void FinishLayout() {
        if (frame == ImGui.GetFrameCount() && ReferenceEquals(context, MapDrawContext.Current))
            return;
        frame = -2;
        CardBounds = PopoverBounds = SearchBounds = upBounds = default;
        rows.Clear();
        open = focus = closing = cardPressed = false;
    }

    public static void Draw(Vector4 card, string fullText, string overline = "", string detail = "",
        bool textCut = true, bool compact = false) {
        var current = MapDrawContext.Current;
        if (!ReferenceEquals(context, current)) {
            context = current;
            open = focus = closing = swallowEscape = false;
            revision = -1;
            rowCache.Clear();
        }
        frame = ImGui.GetFrameCount();
        closing = cardPressed = false;
        swallowEscape &= ImGui.IsKeyDown(ImGuiKey.Escape);
        CardBounds = card;
        PopoverBounds = SearchBounds = upBounds = Vector4.Zero;
        rows.Clear();
        if (!current.Config.IsGratis || current.IsPvP || current.LocationMenu is not { } source) {
            open = false;
            ImGui.Dummy(new(card.Z - card.X, card.W - card.Y));
            if (textCut && ImGui.IsItemHovered())
                UiMotion.TooltipText(fullText);
            return;
        }
        var clickedUp = false;
        if (TryGetUp(out var up)) {
            var s = GratisTheme.ChromeScale;
            var size = new Vector2((compact ? 24 : UpSize) * s);
            var inset = (compact ? GratisTheme.Grid : UpInset) * s;
            var origin = ImGui.GetCursorScreenPos();
            var at = origin + new Vector2(card.Z - card.X - inset - size.X, (card.W - card.Y - size.Y) / 2);
            var reveal = UiMotion.Visibility(ImGui.GetID("##location-up-reveal"),
                open || ImGui.IsMouseHoveringRect(new(card.X, card.Y), new(card.Z, card.W), false));
            if (reveal > .01f) {
                ImGui.SetCursorScreenPos(at);
                ImGui.PushStyleVar(ImGuiStyleVar.Alpha, ImGui.GetStyle().Alpha * reveal);
                var location = source.Places.Context;
                ImGui.PushID(HashCode.Combine(location.MapId, location.TerritoryId, up.Name));
                clickedUp = ChromeControls.IconButton("##location-up", GratisIcons.ArrowUp, UpTooltip(up.Name), size, s);
                cardPressed = ImGui.IsItemActive();
                ImGui.PopID();
                ImGui.PopStyleVar();
                upBounds = new(at.X, at.Y, at.X + size.X, at.Y + size.Y);
                ImGui.SetCursorScreenPos(origin);
            }
        }
        var clicked = ChromeControls.Button("##location-card", new(card.Z - card.X, card.W - card.Y));
        cardPressed |= ImGui.IsItemActive();
        ChromeControls.Feedback(ImGui.GetWindowDrawList(), new(card.X, card.Y), new(card.Z, card.W), IsOpen,
            radius: GratisTheme.Radius.Card * GratisTheme.ChromeScale);
        var aether = AetherProgress.Hint(source);
        if (!open && ChromeControls.TooltipRequested()) {
            var weather = current.Config.ShowWeather ? source.WeatherHint : "";
            if (textCut || weather.Length > 0 || aether.Length > 0)
                ChromeControls.Tooltip(fullText, meta: string.Join("\n",
                    new[] { textCut ? overline : "", textCut ? detail : "", weather, aether }.Where(line => line.Length > 0)));
        }
        if (clicked && !open) {
            query = searched = "";
            revision = -1;
            serial++;
            queryInputId = "##location-query-" + serial;
            focus = open = true;
            source.Places.Refresh();
            var location = source.Places.Context;
            map = location.MapId;
            territory = location.TerritoryId;
            presented = null;
            selected = 0;
            resetHierarchy = true;
            results = [];
            parents = source.Parents;
            parentIds.Clear();
            ImGui.OpenPopup(Popup);
        }
        if (clickedUp && !ImGui.IsKeyPressed(ImGuiKey.Escape, false))
            up.Open();
        DrawPopover(source, clicked && !focus || clickedUp);
        PrepareInput();
    }

    public static float UpReserve(float scale, bool compact = false) => TryGetUp(out _)
        ? (compact ? 24 + 2 * GratisTheme.Grid : UpInset + UpSize + 4) * scale : 0;

    private static bool TryGetUp(out LocationMenuParent up) {
        var current = MapDrawContext.Current;
        if (current.Config.IsGratis && !current.IsPvP && current.LocationMenu is { } source
            && source.Parents is { Count: > 0 } list) {
            up = list[0];
            return true;
        }
        up = default;
        return false;
    }

    internal static string UpTooltip(string name) {
        if (!string.Equals(name, upName, StringComparison.Ordinal)) {
            upName = name;
            upTooltip = "Up to " + name;
        }
        return upTooltip;
    }

    private static void Search(IPaletteSource source) {
        var edited = searched != query;
        if (revision != source.Revision) {
            revision = source.Revision;
            zones = source.Entries.Where(p => p.Kind == PlaceKind.Zone).GroupBy(p => p.MapId)
                .Select(g => g.First()).ToArray();
            var current = zones.FirstOrDefault(p => p.MapId == map);
            region = current == null ? "" : Region(current);
            siblings = current == null || region.Length == 0 ? [] : zones.Where(p => p.MapId != map
                && p.Expansion == current.Expansion && Region(p) == region
                && (p.Name != current.Name || p.Layer != current.Layer))
                .OrderBy(p => p.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(p => p.MapId)
                .DistinctBy(p => (p.Name, p.Layer)).ToArray();
            siblingLabels = Labels(siblings);
        }
        else if (!edited)
            return;
        var keep = !edited && selected < results.Length ? results[selected].Place : null;
        searched = query;
        resetHierarchy |= edited && string.IsNullOrWhiteSpace(query);
        rowCache.Clear();
        results = string.IsNullOrWhiteSpace(query) ? []
            : PlaceSearch.Find(zones, query, PlaceKind.Zone, source.Context, Recent, source.Access)
                .DistinctBy(r => (r.Place.Name, r.Place.Layer)).Take(6).ToArray();
        resultLabels = Labels(results.Select(r => r.Place).ToArray());
        var previous = keep == null ? -1 : Array.FindIndex(results, r => r.Place.InteractionId == keep.InteractionId);
        resetResults = previous < 0;
        if (resetResults)
            presented = null;
        reveal = resetResults || selected != previous;
        selected = Math.Max(0, previous);
    }

    private static string[] Labels(PlaceEntry[] places) => places.Select(p => p.Layer.Length > 0
        && places.Count(o => o.Name == p.Name) > 1 ? p.Layer + " · " + p.Name : p.Name).ToArray();

    private static string Region(PlaceEntry place) {
        var parts = place.Subtitle.Split('>', StringSplitOptions.TrimEntries);
        var index = parts.Length > 1 && parts[0] == place.ExpansionName ? 1 : 0;
        return parts.Length > index + 1 ? parts[index] : "";
    }

    private static void DrawPopover(ILocationMenuSource source, bool close) {
        var current = MapDrawContext.Current;
        var s = GratisTheme.ChromeScale;
        using var style = PopupSurface.Push(PopupFaces.Chrome);
        using var font = current.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push();
        if (open) {
            source.Places.Refresh();
            var location = source.Places.Context;
            close |= location.MapId != map || location.TerritoryId != territory;
            if (!close)
                Search(source.Places);
        }
        var spacing = ImGui.GetStyle().ItemSpacing.Y;
        var stride = GratisTheme.ControlHeight * s + spacing;
        var padding = ImGui.GetStyle().WindowPadding.Y;
        var header = ImGui.GetTextLineHeight() + spacing;
        var filtering = !string.IsNullOrWhiteSpace(query);
        var searchHeight = filtering ? Math.Max(1, results.Length) * stride : 0;
        var parentHeight = filtering || parents.Count == 0 ? 0 : header + parents.Count * stride;
        var regionHeight = filtering || siblings.Length == 0 ? 0 : header + Math.Min(8, siblings.Length) * stride - spacing;
        var height = 2 * padding + ImGui.GetFrameHeight() + searchHeight
            + (parentHeight > 0 ? spacing + parentHeight : 0) + (regionHeight > 0 ? spacing + regionHeight : 0);
        var (min, max) = ChromeLayout.PopoverBounds();
        min.X = MathF.Min(min.X, CardBounds.X);
        var side = MathF.Max(CardBounds.Y - min.Y, max.Y - CardBounds.W);
        var minimum = padding * 2 + ImGui.GetFrameHeight() + spacing + 24 * s;
        var gap = side >= minimum + GratisTheme.Gap * s ? GratisTheme.Gap : GratisTheme.Grid;
        var bounds = ChromePopoverMath.Place(CardBounds, new(288 * s, MathF.Ceiling(height)), min, max,
            gap * s, false);
        var size = new Vector2(bounds.Z - bounds.X, bounds.W - bounds.Y);
        var escape = open && ImGui.IsKeyPressed(ImGuiKey.Escape, false);
        using var popup = UiMotion.Popup(Popup, !close && !escape, new(bounds.X, bounds.Y), size,
            ImGuiWindowFlags.NoScrollbar | ImGuiWindowFlags.NoScrollWithMouse);
        open = popup.Interactive;
        if (escape) {
            swallowEscape = closing = true;
            ImGui.SetNextFrameWantCaptureKeyboard(true);
        }
        if (!popup.Visible)
            return;
        PopoverBounds = bounds;
        if (popup.Interactive) {
            current.Chrome.Reveal(ImGui.GetTime());
            ImGui.SetNextFrameWantCaptureKeyboard(true);
        }
        if (focus && popup.Interactive) {
            ImGui.SetKeyboardFocusHere();
            focus = false;
        }
        var enter = TextField.Draw(queryInputId, ref query, new(FieldFaces.Location)).Changed;
        SearchBounds = Bounds();
        if (popup.Interactive)
            Search(source.Places);
        var remaining = ImGui.GetContentRegionAvail().Y;
        focus = enter && popup.Interactive;
        if (remaining <= 0)
            return;
        if (!string.IsNullOrWhiteSpace(query)) {
            if (results.Length == 0)
                EmptyState.Draw("No zones found", EmptyFaces.Location);
            else if (DrawResults(s, remaining, popup.Interactive, enter) is { } place) {
                source.Places.Show(place);
                Close();
            }
            return;
        }
        var constrained = size.Y + .5f < height;
        var compact = remaining < header + stride;
        var rowHeight = Math.Clamp(MathF.Floor(remaining) / s, 24, GratisTheme.ControlHeight);
        if (constrained) {
            UiMotion.Child("##location-lists", new(0, remaining), ImGuiWindowFlags.None);
            if (resetHierarchy)
                ImGui.SetScrollY(0);
        }
        try {
            if (parents.Count > 0) {
                if (!compact)
                    ImGui.TextDisabled("Up a level");
                for (var i = 0; i < parents.Count; i++) {
                    if (i == parentIds.Count) parentIds.Add("parent:" + i);
                    var name = compact ? UpTooltip(parents[i].Name) : parents[i].Name;
                    if (Row(name, parentIds[i], i, popup.Interactive, height: rowHeight)) {
                        parents[i].Open();
                        Close();
                    }
                }
            }
            if (siblings.Length > 0) {
                ImGui.TextDisabled(ChromeControls.FitLabel("In " + region, ImGui.GetContentRegionAvail().X));
                if (!constrained) {
                    UiMotion.Child("##location-region", new(0, ImGui.GetContentRegionAvail().Y), ImGuiWindowFlags.None);
                    if (resetHierarchy)
                        ImGui.SetScrollY(0);
                }
                try {
                    for (var i = 0; i < siblings.Length; i++)
                        if (Row(siblingLabels[i], siblings[i].Id, siblings[i].InteractionId, popup.Interactive, height: rowHeight)) {
                            source.Places.Show(siblings[i]);
                            Close();
                        }
                }
                finally {
                    if (!constrained)
                        ImGui.EndChild();
                }
            }
        }
        finally {
            resetHierarchy = false;
            if (constrained)
                ImGui.EndChild();
        }
    }

    private static PlaceEntry? DrawResults(float s, float height, bool interactive, bool enter) {
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        var child = UiMotion.Child("##location-results", new(0, height), ImGuiWindowFlags.NoScrollWithMouse
            | (interactive ? ImGuiWindowFlags.None : ImGuiWindowFlags.NoInputs));
        try {
            if (!child)
                return null;
            var step = interactive ? (ImGui.IsKeyPressed(ImGuiKey.DownArrow) ? 1 : 0)
                - (ImGui.IsKeyPressed(ImGuiKey.UpArrow) ? 1 : 0) : 0;
            if (step != 0) {
                selected = (selected + step + results.Length) % results.Length;
                reveal = true;
            }
            else if (ImGui.GetIO().MouseWheel != 0 || ImGui.IsMouseDown(ImGuiMouseButton.Left))
                reveal = false;
            var rowHeight = Math.Clamp(ImGui.GetWindowHeight() / s, 24, GratisTheme.ControlHeight);
            var stride = MathF.Floor(rowHeight * s + ImGui.GetStyle().ItemSpacing.Y);
            var scroll = UiMotion.ScrollList(resetResults, interrupt: step != 0,
                wheelStep: ImGui.GetWindowHeight() < 2 * stride ? stride : 0);
            if (resetResults && ImGui.GetScrollY() > 0)
                ImGui.SetCursorPosY(ImGui.GetCursorPosY() + ImGui.GetScrollY());
            resetResults = false;
            var frame = ImGui.GetFrameCount();
            var previous = presentedFrame == frame - 1 ? presented : null;
            presentedFrame = frame;
            presented = null;
            PlaceEntry? activate = null;
            for (var i = 0; i < results.Length; i++) {
                var place = results[i].Place;
                if (Row(resultLabels[i], place.Id, place.InteractionId, interactive, i, rowHeight))
                    activate = place;
                if (i != selected)
                    continue;
                if (presented != null) {
                    reveal = false;
                    if (enter && step == 0 && previous == presented)
                        activate = place;
                }
                else if (interactive && (reveal || enter)) {
                    reveal = true;
                    UiMotion.ScrollToItem(scroll, 1);
                }
            }
            return activate;
        }
        finally { ImGui.EndChild(); ImGui.PopStyleVar(); }
    }

    private static Vector4 Bounds() {
        var min = ImGui.GetItemRectMin();
        var max = ImGui.GetItemRectMax();
        return new(min.X, min.Y, max.X, max.Y);
    }

    private static bool Row(string label, string id, int identity, bool interactive, int resultIndex = -1,
        float height = GratisTheme.ControlHeight) {
        if (!rowCache.TryGetValue(id, out var cached)) {
            cached = new("##location-" + id);
            rowCache.Add(id, cached);
        }
        var s = GratisTheme.ChromeScale;
        var list = ImGui.GetWindowDrawList();
        var min = ImGui.GetCursorScreenPos();
        var max = min + new Vector2(ImGui.GetContentRegionAvail().X, height * s);
        var clip = list.GetClipRectMin();
        var end = list.GetClipRectMax();
        var visible = interactive && min.X >= clip.X - 1 && min.Y >= clip.Y - 1
            && max.X <= end.X + 1 && max.Y <= end.Y + 1;
        ImGui.PushID(HashCode.Combine(identity, visible));
        var face = RowFaces.Location with { Height = height };
        var row = new MenuRow(cached, new(face, s));
        ImGui.PopID();
        if (ImGui.IsItemVisible())
            rows.Add((id, Bounds()));
        var chosen = resultIndex == selected;
        row.Draw(label, chosen && visible, PopoverBounds);
        if (chosen && visible)
            presented = identity;
        if (interactive && row.Clicked && !visible) {
            if (resultIndex < 0)
                ImGui.SetScrollHereY();
            else {
                selected = resultIndex;
                presented = null;
                reveal = focus = true;
            }
        }
        return visible && row.Clicked;
    }

    private static void Close() {
        open = false;
        closing = true;
        ImGui.CloseCurrentPopup();
    }
}
