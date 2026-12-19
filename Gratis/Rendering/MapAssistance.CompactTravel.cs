using System;
using System.Collections.Generic;
using System.Numerics;
using Gratis.Controllers;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class MapAssistance {
    private readonly record struct CompactTravelText(string Title, string Note, string Hint, bool Identified, bool WideTitle);

    private PlaceEntry? titlePlace;
    private int? titleRevision;
    private string fullDestination = "";
    private readonly List<PlaceEntry> titlePeers = [];
    private readonly Dictionary<string, int> nameCounts = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> similarNames = [];
    private readonly Dictionary<(float Width, int Lines, nint Font), (string Title, bool Unique)> titleFits = [];

    private void PrepareTravelTitle(PlaceEntry place) {
        var revision = places.Revision;
        if (revision != null && revision == titleRevision && place == titlePlace)
            return;
        titlePlace = place;
        titleRevision = revision;
        titlePeers.Clear();
        nameCounts.Clear();
        nameCounts[place.Name] = 1;
        similarNames.Clear();
        titleFits.Clear();
        var split = place.Name.IndexOf(' ');
        var first = split > 0 ? place.Name[..split] : place.Name;
        foreach (var other in places.Entries) {
            if (other.Kind != PlaceKind.Aetheryte || other.Id == place.Id
                || !other.Name.StartsWith(first, StringComparison.OrdinalIgnoreCase))
                continue;
            titlePeers.Add(other);
            nameCounts[other.Name] = nameCounts.GetValueOrDefault(other.Name) + 1;
        }
        foreach (var peer in titlePeers)
            similarNames.Add(TravelName(peer, nameCounts[peer.Name] > 1));
        fullDestination = TravelName(place, nameCounts[place.Name] > 1);
    }

    private string TravelName(PlaceEntry entry, bool shared) {
        if (entry.Layer.Length == 0 && !shared)
            return entry.Name;
        var area = entry.Layer.Length > 0 ? entry.Layer : TravelMeta(entry.Subtitle, entry.Name).Area;
        if (area.Length == 0 || entry.Name.EndsWith(area, StringComparison.OrdinalIgnoreCase))
            return entry.Name;
        if (area.StartsWith(entry.Name + " ", StringComparison.OrdinalIgnoreCase))
            area = area[(entry.Name.Length + 1)..];
        return entry.Name + " (" + area + ")";
    }

    private (string Title, bool Unique) TravelTitle(float width, int lines) {
        var key = (width, lines, DrawBinding.FontId(ImGui.GetFont()));
        if (titleFits.TryGetValue(key, out var fit))
            return fit;
        if (titleFits.Count >= 32)
            titleFits.Clear();
        var height = TextDrawing.Measure("M").Y * lines;
        var name = fullDestination;
        if (TextDrawing.Measure(name, width).Y <= height)
            return titleFits[key] = (name, !similarNames.Exists(other =>
                other.Equals(name, StringComparison.OrdinalIgnoreCase)));
        var suffix = name.LastIndexOf(" (", StringComparison.Ordinal);
        if (suffix < 0) {
            suffix = name.LastIndexOf(' ');
            if (suffix > 0) {
                var previous = name.LastIndexOf(' ', suffix - 1);
                if (previous > 0) suffix = previous;
            }
        }
        if (suffix > 0) {
            var tail = name[suffix..];
            for (var stop = name.LastIndexOf(' ', suffix - 1); stop > 0; stop = name.LastIndexOf(' ', stop - 1)) {
                var prefix = name[..stop];
                var lead = prefix + " …";
                if (lines == 2 && TextDrawing.Measure(lead).X > width - GratisTheme.Grid * GratisTheme.ChromeScale)
                    continue;
                var separator = lines == 2 ? "\n" : " ";
                var preview = lead + separator + tail.TrimStart();
                if (TextDrawing.Measure(preview, width).Y > height)
                    continue;
                bool Similar(string other) => other.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
                if (!similarNames.Exists(other => Similar(other) && other.EndsWith(tail, StringComparison.OrdinalIgnoreCase)))
                    return titleFits[key] = (preview, true);
                var words = name[stop..suffix].Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var qualifier = tail.StartsWith(" (", StringComparison.Ordinal) && tail.EndsWith(')')
                    ? " · " + tail[2..^1] : "";
                for (var i = 0; i < words.Length; i++) {
                    var part = words[i];
                    if (similarNames.Exists(other => Similar(other)
                        && (qualifier.Length == 0 || other.EndsWith(tail, StringComparison.OrdinalIgnoreCase))
                        && other.Contains(part, StringComparison.OrdinalIgnoreCase)))
                        continue;
                    if (i + 1 < words.Length
                        && TextDrawing.Measure(lead + separator + part + " " + words[i + 1] + qualifier, width).Y <= height)
                        part += " " + words[i + 1];
                    var distinct = lead + separator + part + qualifier;
                    if (TextDrawing.Measure(distinct, width).Y <= height)
                        return titleFits[key] = (distinct, true);
                }
                return titleFits[key] = (preview, false);
            }
        }
        return titleFits[key] = (travelText.Fit(name, width), false);
    }

    private TravelPlacement CompactTravelBounds(TeleportCardModel card) {
        var (lo, hi) = ChromeLayout.CompactBounds();
        var s = GratisTheme.ChromeScale;
        var extent = MathF.Floor(MathF.Min(hi.X - lo.X, (MinimumCardWidth - 2) * s));
        var minimum = MathF.Ceiling((CompactAction + CompactFixedHeight) * s);
        if (extent < 76 * s - 1 || hi.Y - lo.Y < minimum - 1)
            return default;
        var context = MapDrawContext.Current;
        using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push();
        PrepareTravelTitle(card.Place);
        PrepareFare(card);
        var note = CardNote(card with { Result = default });
        var line = TextDrawing.Measure("M").Y;
        var circle = context.Config.MapCircle;
        var tall = MeasureDetails(fullDestination, note, extent - 2 * GratisTheme.Grid * s, s).Height > 2 * line;
        var fareWidth = tall ? MathF.Max(TextDrawing.Measure(compactConfirmLabel).X, TextDrawing.Measure(changedCostLabel).X) : 0;
        TravelPlacement Try(float width, int lines, bool bounded = false) {
            var inner = width - 2 * GratisTheme.Grid * s;
            var column = inner - CompactFooter * s;
            var header = MathF.Max(CompactAction * s, lines * line);
            var wideTitle = tall && column >= MathF.Max(48 * s, fareWidth + 2 * s)
                && (note.Length == 0 ? TextDrawing.Measure(fullDestination, column).Y > lines * line
                    : card.Hub.HasValue && MeasureDetails(fullDestination, note, inner, s).Height > header
                        && MeasureDetails(fullDestination, note, inner, s, true).Height <= header);
            var (title, unique) = TravelTitle(wideTitle ? inner : column, lines);
            var layout = MeasureDetails(title, note, inner, s, wideTitle);
            var size = new Vector2(width, MathF.Ceiling(layout.Height + CompactFixedHeight * s));
            var box = ChromeLayout.PlaceCompactTravel(size, bounded ? minimum : 0);
            if (box == default)
                return default;
            var hint = title == fullDestination && CompactStatus(card).Length == 0 ? "" : fullDestination;
            return new(box, new(title, note, hint, unique, wideTitle));
        }
        for (var lines = 3; lines >= 2; lines--) {
            if (circle && tall) {
                var height = MathF.Ceiling(CompactFixedHeight * s + MathF.Max(CompactAction * s, lines * line));
                var wide = MathF.Min(ChromeLayout.CompactTravelWidth(height), MathF.Floor(TeleportCardWidth * s));
                if (wide > extent && Try(wide, lines) is { Compact: not null } expanded)
                    return expanded;
            }
            var result = Try(extent, lines);
            if (result.Bounds != default)
                return result;
        }
        if (circle && extent > 80 * s && Try(MathF.Floor(80 * s), 3) is { Compact: not null } narrow)
            return narrow;
        return Try(extent, 2, true);
    }

    private static string CompactStatus(TeleportCardModel card) {
        if (card.Result.Outcome is TravelOutcome.None or TravelOutcome.Confirm or TravelOutcome.FareChanged
            || OfferReason(card.Offer).Length > 0)
            return "";
        return card.Result.Outcome switch {
            TravelOutcome.Requested => "Requested",
            TravelOutcome.Guiding => "Guiding",
            _ => "Try again",
        };
    }

    private bool DrawCompactTravelCard(TeleportCardModel card, CompactTravelText text, out bool close) {
        var s = GratisTheme.ChromeScale;
        using var body = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push();
        var start = ImGui.GetCursorScreenPos();
        var side = CompactAction * s;
        var width = ImGui.GetContentRegionAvail().X;
        var room = MathF.Max(1, ImGui.GetContentRegionAvail().Y - CompactFooter * s);
        var layout = MeasureDetails(text.Title, text.Note, width, s, text.WideTitle);
        var list = ImGui.GetWindowDrawList();
        var ink = ImGui.GetColorU32(GratisTheme.Primary);
        var bottom = start + new Vector2(width, room);
        var visible = layout.Height <= room + 1 && start.X >= list.GetClipRectMin().X - 1
            && start.Y >= list.GetClipRectMin().Y - 1 && bottom.X <= list.GetClipRectMax().X + 1;
        list.PushClipRect(start, bottom, true);
        TextDrawing.Draw(list, start, ink, text.Title, layout.Width);
        if (text.Note.Length > 0)
            TextDrawing.Draw(list, start + new Vector2(0, layout.NoteTop), ink, text.Note, layout.NoteWidth);
        list.PopClipRect();
        var over = ImGui.IsWindowHovered() && ImGui.IsMouseHoveringRect(start, start + new Vector2(layout.Width, room));
        var actionY = room + GratisTheme.Grid * s;
        ImGui.SetCursorScreenPos(start + new Vector2(width - side, text.WideTitle ? actionY : 0));
        close = ChromeControls.IconButton("##travel-close", GratisIcons.X, "Close", new Vector2(side));
        TravelCloseCenter = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        ImGui.SetCursorScreenPos(start + new Vector2(0, actionY));
        var readable = text.Identified && visible;
        var buttonWidth = text.WideTitle ? width - CompactFooter * s : width;
        var clicked = DrawTravelAction(card with { Enabled = card.Enabled && readable }, buttonWidth, true);
        if (!readable && OfferReason(card.Offer).Length == 0)
            UnavailableDrawing.Control("Enlarge the map to review the full destination.", s);
        if (text.Hint.Length > 0 && (over || ImGui.IsItemFocused() && ImGui.GetIO().NavVisible)) {
            var position = ImGui.GetWindowPos();
            var end = position + ImGui.GetWindowSize();
            ChromeControls.Tooltip(text.Hint, keyboardFocus: true, avoid: new(position.X, position.Y, end.X, end.Y),
                meta: CompactStatus(card).Length > 0 ? card.Note : null);
        }
        return clicked;
    }
}
