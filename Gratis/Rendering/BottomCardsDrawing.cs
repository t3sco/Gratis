using System;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public readonly record struct MapLocation(string Region, string Zone, string Area) {
    public static MapLocation FromTitle(string title, SubZoneLocation? sub = null) {
        title = title.Split("###")[0];
        var parts = title.Split(" - ", StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length > 1 && parts[0] == "Eorzea")
            parts = parts[1..];
        var region = parts.Length > 1 ? parts[0] : "";
        var zone = sub?.MapName ?? (parts.Length > 1 ? parts[1] : parts.Length == 1 ? parts[0] : "");
        var area = sub is not null ? string.IsNullOrWhiteSpace(sub.SubAreaName) ? sub.AreaName : sub.SubAreaName
            : parts.Length > 2 ? parts[^1] : "";
        return new(region, zone, area);
    }

    public (string Secondary, string Primary) Lines(LocationCardContent mode) {
        var primary = string.IsNullOrWhiteSpace(Area) ? Zone : Area;
        return mode switch {
            LocationCardContent.AreaOnly => ("", primary),
            LocationCardContent.Zone => ("", Zone),
            LocationCardContent.RegionZoneArea => (primary == Zone ? Region : Zone, primary),
            _ => (primary == Zone ? Region : Zone, primary),
        };
    }

    public string Overline(LocationCardContent mode) => mode == LocationCardContent.RegionZoneArea
        && Area.Length > 0 && Area != Zone && Region != Zone && Region != Area ? Region : "";
}

public static class BottomCardsDrawing {
    public const float Height = 56;
    public const float CoordinateHeight = 36;
    private static readonly string[] Digits = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9"];
    private static readonly string[] CoordinateGlyphs = ["0", "1", "2", "3", "4", "5", "6", "7", "8", "9", "-", ".", "/"];
    private static readonly CoordinateTextCache PlayerText = new(), CursorText = new();
    private static MapDrawContext? context;
    private static MapLocation location;
    private static Vector4 locationBounds, coordinatesBounds;
    private static int frame = -1;
    private static float coordinateWidth;
    private static readonly float[] glyphWidths = new float[CoordinateGlyphs.Length];
    private static nint widthsFont;
    private static float widthsSize = -1;
    private static readonly PlaceTooltip locationTooltip = new();
    private static readonly ActionLabelCache primaryLabel = new(), secondaryLabel = new(), regionLabel = new();
    public static string LocationRegion { get; private set; } = "";
    public static string LocationPrimary { get; private set; } = "";
    public static string LocationSecondary { get; private set; } = "";
    public static bool LocationTruncated { get; private set; }
    public static float DigitAdvance { get; private set; }
    public static void Prepare(string title, SubZoneLocation? sub = null, MapLocation? place = null) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.LocationPrepare);
        if (!ReferenceEquals(context, MapDrawContext.Current)) {
            context = MapDrawContext.Current;
            frame = -1;
        }
        var next = place ?? MapLocation.FromTitle(title, sub);
        if (next != location)
            frame = -1;
        location = next;
    }

    internal static (string Region, string Secondary, string Primary) ToolbarLines(MapDrawingConfig config) {
        if (!ReferenceEquals(context, MapDrawContext.Current))
            return ("", "", "");
        var safe = new MapLocation(location.Region ?? "", location.Zone ?? "", location.Area ?? "");
        var (secondary, primary) = safe.Lines(config.LocationCardShows);
        return (safe.Overline(config.LocationCardShows), secondary, primary);
    }

    private static void Layout(float requestedCoordinates) {
        var current = MapDrawContext.Current;
        var c = current.Config;
        var s = GratisTheme.ChromeScale;
        if (!ReferenceEquals(context, current)) {
            context = current;
            location = default;
            frame = -1;
        }
        if (frame == ImGui.GetFrameCount() && MathF.Abs(coordinateWidth - requestedCoordinates) < .1f)
            return;
        frame = ImGui.GetFrameCount();
        coordinateWidth = requestedCoordinates;
        var (min, max) = ChromeLayout.SafeBounds();
        var available = max.X - min.X;
        locationBounds = coordinatesBounds = Vector4.Zero;
        ChromeLayout.Release("bottom-cards");
        ChromeLayout.Release("coordinates");
        ChromeLayout.Release("location");
        ChromeLayout.Release("compact-location");
        var safeLocation = new MapLocation(location.Region ?? "", location.Zone ?? "", location.Area ?? "");
        (LocationSecondary, LocationPrimary) = safeLocation.Lines(c.LocationCardShows);
        LocationRegion = safeLocation.Overline(c.LocationCardShows);
        var showLocation = c.ShowTitleOnMap && (c.IsGratis || c.CompactTitle) && LocationPrimary.Length > 0
            && !MapToolbarDrawing.LocationInToolbar(c);
        if (showLocation && c.IsGratis && available < 96 * s && max.Y - min.Y < 120 * s) {
            var (lo, hi) = ChromeLayout.CompactBounds();
            var width = hi.X - lo.X;
            var textWidth = CompactTextWidth(width, s);
            if (textWidth <= 0)
                return;
            float height;
            using (current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push())
                height = TextDrawing.Measure(LocationPrimary, textWidth).Y + 2 * GratisTheme.Grid * s;
            var size = new Vector2(width, MathF.Min(MathF.Max(height, GratisTheme.ControlHeight * s),
                MathF.Min(GratisTheme.ToolbarHeight * s, (hi.Y - lo.Y) / 2 - 2 * s)));
            if (size.Y < 24 * s)
                return;
            var anchor = c.LocationAnchor;
            locationBounds = ChromeLayout.Place("compact-location", size, anchor);
            if (locationBounds != default && anchor <= ChromeAnchor.TopRight && locationBounds.Y > lo.Y + 1) {
                var opposite = (ChromeAnchor)((int)anchor + 3);
                locationBounds = ChromeLayout.Place("compact-location", size, opposite);
                if (locationBounds == default)
                    locationBounds = ChromeLayout.Place("compact-location", size, anchor);
            }
            return;
        }
        float titleWidth;
        using (current.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push())
        using (var primary = new LocationText(LocationPrimary, c.IsGratis))
            titleWidth = primary.Width;
        using (current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push()) {
            using (var secondary = new LocationText(LocationSecondary, c.IsGratis))
                titleWidth = MathF.Max(titleWidth, secondary.Width);
            using var region = new LocationText(LocationRegion, c.IsGratis);
            titleWidth = MathF.Max(titleWidth, region.Width);
        }
        var upReserve = LocationMenuDrawing.UpReserve(s);
        titleWidth = Math.Clamp(MathF.Ceiling(titleWidth) + 26 * s + (upReserve > 0 ? upReserve - 12 * s : 0), 96 * s, 360 * s);
        var coordWidth = requestedCoordinates;
        if (showLocation && requestedCoordinates > 0 && c.LocationAnchor == c.CoordinateAnchor) {
            var pairedTitleWidth = MathF.Min(titleWidth, available - coordWidth - GratisTheme.Gap * s);
            if (pairedTitleWidth >= 64 * s) {
                var pair = ChromeLayout.Place("bottom-cards",
                    new(pairedTitleWidth + coordWidth + GratisTheme.Gap * s, Height * s), c.LocationAnchor);
                if (pair != Vector4.Zero) {
                    locationBounds = new(pair.X, pair.Y, pair.X + pairedTitleWidth, pair.W);
                    var y = pair.Y + (Height - CoordinateHeight) * s / 2;
                    coordinatesBounds = new(locationBounds.Z + GratisTheme.Gap * s, y, pair.Z, y + CoordinateHeight * s);
                    return;
                }
            }
        }
        if (requestedCoordinates > 0)
            coordinatesBounds = ChromeLayout.Place("coordinates", new(coordWidth, CoordinateHeight * s), c.CoordinateAnchor);
        if (showLocation)
            locationBounds = ChromeLayout.Place("location", new(MathF.Min(titleWidth, available), Height * s),
                c.LocationAnchor);
    }

    public static void DrawLocation(string title) {
        if (!ReferenceEquals(context, MapDrawContext.Current) || location.Zone is null)
            Prepare(title);
        Layout(MapDrawContext.Current.Config.ShowCoordinateBar ? coordinateWidth : 0);
        if (locationBounds == Vector4.Zero)
            return;
        var c = MapDrawContext.Current;
        var s = GratisTheme.ChromeScale;
        var pos = ChromeLayout.Position(locationBounds);
        var size = new Vector2(locationBounds.Z - pos.X, locationBounds.W - pos.Y);
        MapWindowDrawing.RecordBounds(pos, pos + size, true);
        var list = ImGui.GetWindowDrawList();
        MapWindowDrawing.DrawSurface(list, pos, pos + size, GratisTheme.Radius.Card * s, surface: GlassSurface.Title);
        if (c.Config.IsGratis && size.Y < Height * s - 1) {
            DrawCompactLocation(c, list, pos, size, s);
            return;
        }
        var threeLines = LocationRegion.Length > 0;
        var otherLineCut = false;
        var textWidth = size.X - 12 * s - MathF.Max(12 * s, LocationMenuDrawing.UpReserve(s));
        var detail = ImGui.GetColorU32(c.Config.IsGratis
            ? Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .75f) : GratisTheme.Secondary);
        using (c.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push()) {
            if (threeLines) {
                using var region = new LocationText(LocationRegion, c.Config.IsGratis);
                var shownRegion = region.Fit(regionLabel, textWidth);
                otherLineCut = shownRegion != LocationRegion;
                region.Draw(list, pos + new Vector2(12, 5) * s, detail, shownRegion);
            }
            using var secondary = new LocationText(LocationSecondary, c.Config.IsGratis);
            var shownSecondary = secondary.Fit(secondaryLabel, textWidth);
            otherLineCut |= shownSecondary != LocationSecondary;
            secondary.Draw(list, pos + new Vector2(12, threeLines ? 20 : 8) * s, detail, shownSecondary);
        }
        using (c.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
            var loneLineOffset = (size.Y - ImGui.GetFontSize()) / 2;
            using var primary = new LocationText(LocationPrimary, c.Config.IsGratis);
            var fitted = primary.Fit(primaryLabel, textWidth);
            LocationTruncated = fitted != LocationPrimary;
            primary.Draw(list, pos + new Vector2(12 * s,
                threeLines ? 35 * s : LocationSecondary.Length > 0 ? 30 * s : loneLineOffset),
                ImGui.GetColorU32(GratisTheme.Primary), fitted);
        }
        ImGui.SetCursorScreenPos(pos);
        if (c.Config.IsGratis)
            LocationMenuDrawing.Draw(locationBounds, LocationPrimary, LocationRegion, LocationSecondary,
                LocationTruncated || otherLineCut);
        else
            ImGui.Dummy(size);
        if (!c.Config.IsGratis && ImGui.IsItemHovered())
            locationTooltip.Show(LocationPrimary, LocationSecondary, LocationRegion);
    }

    private static float CompactTextWidth(float width, float s) =>
        width - GratisTheme.Grid * s - MathF.Max(GratisTheme.Grid * s, LocationMenuDrawing.UpReserve(s, compact: true));

    private static void DrawCompactLocation(MapDrawContext context, ImDrawListPtr list, Vector2 pos, Vector2 size, float s) {
        var pad = GratisTheme.Grid * s;
        var width = CompactTextWidth(size.X, s);
        if (width <= 0)
            return;
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push()) {
            var text = LocationPrimary;
            using var fallback = TextDrawing.PushFallback(text);
            var wrap = width;
            var height = TextDrawing.Measure(text, wrap).Y;
            if (height > size.Y - pad) {
                text = primaryLabel.Fit(text, width * ImGui.GetFontSize() / TextDrawing.NativeSize);
                height = TextDrawing.Measure(text).Y;
                wrap = 0;
            }
            LocationTruncated = text != LocationPrimary;
            TextDrawing.Draw(list, pos + new Vector2(pad, (size.Y - height) / 2),
                ImGui.GetColorU32(GratisTheme.Primary), text, wrap);
        }
        ImGui.SetCursorScreenPos(pos);
        LocationMenuDrawing.Draw(locationBounds, LocationPrimary, LocationRegion, LocationSecondary,
            LocationTruncated || LocationRegion.Length > 0 || LocationSecondary.Length > 0, compact: true);
    }

    public static void DrawCoordinates(Vector2? player, Vector2? cursor) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.Coordinates);
        var c = MapDrawContext.Current;
        var s = GratisTheme.ChromeScale;
        using var alpha = new ChromeVisibility.AlphaScope(true, c.Chrome.ControlsAlpha(c.Config));
        if (!alpha.Visible)
            return;
        using var font = c.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push();
        DigitAdvance = 0;
        for (var index = 0; index < CoordinateGlyphs.Length; index++) {
            var measured = ImGui.CalcTextSize(CoordinateGlyphs[index]).X;
            glyphWidths[index] = measured;
            DigitAdvance = MathF.Max(DigitAdvance, measured);
        }
        DigitAdvance = MathF.Ceiling(DigitAdvance);
        widthsFont = DrawBinding.FontId(ImGui.GetFont());
        widthsSize = ImGui.GetFontSize();
        var mode = Enum.IsDefined(c.Config.CoordinatesShow) ? c.Config.CoordinatesShow : CoordinateContent.Both;
        var both = mode == CoordinateContent.Both;
        var valueWidth = 11 * DigitAdvance;
        var cardWidth = valueWidth + 46 * s;
        var gap = GratisTheme.Gap * s;
        var width = both ? cardWidth * 2 + gap : cardWidth;
        var (safeMin, safeMax) = ChromeLayout.SafeBounds();
        var time = c.Config.ShowEorzeaTime ? EorzeaTime.Format(c.UnixTimeSeconds) : "";
        var timeWidth = time.Length > 0 ? ImGui.CalcTextSize(time).X + 16 * s : 0;
        if (width + timeWidth + 104 * s < safeMax.X - safeMin.X)
            width += timeWidth;
        else {
            time = "";
            timeWidth = 0;
        }
        CoordinateCopy.RecordRows(Vector4.Zero, Vector4.Zero);
        Layout(width);
        var compact = coordinatesBounds == Vector4.Zero || coordinatesBounds.Z - coordinatesBounds.X < width - .1f;
        if (compact) {
            using var small = c.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push();
            var available = safeMax.X - safeMin.X;
            var minimum = TextDrawing.Measure("X 88.8\nY 88.8");
            cardWidth = MathF.Min(88 * s, both ? (available - gap) / 2 : available);
            if (cardWidth < minimum.X + 36 * s || minimum.Y > CoordinateHeight * s)
                return;
            var compactWidth = both ? cardWidth * 2 + gap : cardWidth;
            coordinatesBounds = ChromeLayout.Place("coordinates", new(compactWidth, CoordinateHeight * s),
                c.Config.CoordinateAnchor);
            if (coordinatesBounds == Vector4.Zero)
                return;
            time = "";
            timeWidth = 0;
        }
        var pos = ChromeLayout.Position(coordinatesBounds);
        var size = new Vector2(coordinatesBounds.Z - pos.X, CoordinateHeight * s);
        MapWindowDrawing.RecordBounds(pos, pos + size, false);
        var list = ImGui.GetWindowDrawList();
        Vector4 playerBounds = Vector4.Zero, cursorBounds = Vector4.Zero;
        void Card(Vector2? value, bool isPlayer, float x, bool trailing) {
            var cardPos = new Vector2(x, pos.Y);
            var cardSize = new Vector2(cardWidth + (trailing ? timeWidth : 0), size.Y);
            if (!isPlayer && !value.HasValue && c.Config.IsGratis) {
                cursorBounds = new(cardPos.X, cardPos.Y, cardPos.X + cardWidth, cardPos.Y + cardSize.Y);
                return;
            }
            MapWindowDrawing.DrawSurface(list, cardPos, cardPos + cardSize, GratisTheme.Radius.Card * s,
                surface: GlassSurface.Coordinates, chromeId: isPlayer ? "Coordinates.Player" : "Coordinates.Cursor");
            var start = cardPos + new Vector2((compact ? GratisTheme.Gap : 12) * s, (size.Y - ImGui.GetFontSize()) / 2);
            var ink = value.HasValue ? GratisTheme.Primary : GratisTheme.Secondary with { W = .45f };
            var icon = start + new Vector2(7 * s, ImGui.GetFontSize() / 2);
            if (isPlayer) {
                list.AddCircle(icon - new Vector2(0, 3 * s), 3 * s, ImGui.GetColorU32(ink), 16, s);
                list.AddLine(icon + new Vector2(-5, 6) * s, icon + new Vector2(-5, 3) * s, ImGui.GetColorU32(ink), s);
                list.AddLine(icon + new Vector2(5, 6) * s, icon + new Vector2(5, 3) * s, ImGui.GetColorU32(ink), s);
                list.AddLine(icon + new Vector2(-5, 3) * s, icon + new Vector2(5, 3) * s, ImGui.GetColorU32(ink), s);
            }
            else
                GratisIcons.Draw(list, icon, GratisIcons.Crosshair, ink, GratisTheme.IconSize * s);
            var textPos = start + new Vector2((compact ? 20 : 22) * s, 0);
            var cache = isPlayer ? PlayerText : CursorText;
            var text = cache.Format(value);
            if (!compact && text.Length <= 11)
                DrawFixed(list, textPos, text, ImGui.GetColorU32(ink));
            else {
                using var small = c.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push();
                var measured = TextDrawing.Measure(cache.Stacked);
                if (measured.X > cardPos.X + cardWidth - textPos.X - GratisTheme.Grid * s || measured.Y > size.Y) {
                    TextDrawing.Draw(list, new(textPos.X, cardPos.Y + (size.Y - ImGui.GetFontSize()) / 2),
                        ImGui.GetColorU32(ink), "--");
                    return;
                }
                TextDrawing.Draw(list, new(textPos.X, cardPos.Y + (size.Y - measured.Y) / 2),
                    ImGui.GetColorU32(ink), cache.Stacked);
            }
            var bounds = new Vector4(cardPos.X, cardPos.Y, cardPos.X + cardWidth, cardPos.Y + cardSize.Y);
            if (isPlayer)
                playerBounds = bounds;
            else
                cursorBounds = bounds;
        }
        if (mode != CoordinateContent.Cursor)
            Card(player, true, pos.X, !both);
        if (mode != CoordinateContent.Player)
            Card(cursor, false, both ? pos.X + cardWidth + gap : pos.X, true);
        if (alpha.Interactive)
            CoordinateCopy.RecordRows(playerBounds, cursorBounds);
        if (time.Length > 0) {
            var clock = pos + new Vector2(size.X - timeWidth, 0);
            if (mode != CoordinateContent.Player && cursor == null)
                MapWindowDrawing.DrawSurface(list, clock, pos + size, GratisTheme.Radius.Card * s,
                    surface: GlassSurface.Coordinates, chromeId: "Coordinates.Time");
            TextDrawing.Draw(list, clock + new Vector2(8 * s, (size.Y - ImGui.GetFontSize()) / 2),
                ImGui.GetColorU32(Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .5f)), time);
        }
        ImGui.SetCursorScreenPos(pos);
        ImGui.Dummy(size);
    }

    public static void DrawFixed(ImDrawListPtr list, Vector2 pos, string text, uint ink) {
#if GRATIS_PREVIEW
        var first = list.VtxBuffer.Size;
#endif
        var measuredFont = widthsFont == DrawBinding.FontId(ImGui.GetFont()) && widthsSize == ImGui.GetFontSize();
        foreach (var ch in text) {
            var glyph = ch is >= '0' and <= '9' ? Digits[ch - '0'] : ch switch {
                '-' => "-",
                '.' => ".",
                '/' => "/",
                _ => " "
            };
            var cached = ch is >= '0' and <= '9' ? ch - '0' : ch switch { '-' => 10, '.' => 11, '/' => 12, _ => -1 };
            var width = measuredFont && cached >= 0 ? glyphWidths[cached] : ImGui.CalcTextSize(glyph).X;
            if (ch != ' ')
                list.AddText(new(MathF.Round(pos.X + (DigitAdvance - width) / 2), MathF.Round(pos.Y)), ink, glyph);
            pos.X += DigitAdvance;
        }
#if GRATIS_PREVIEW
        TextDrawing.PreviewAfterDraw?.Invoke(list, text, first);
#endif
    }
}
