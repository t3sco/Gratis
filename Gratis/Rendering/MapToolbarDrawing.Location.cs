using System;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public static partial class MapToolbarDrawing {
    private const float MinLocationText = 48;
    private const string Hyphen = " ";
    internal const float MaxLocationBandWidth = 760;
    private static int locationFrame = -1;
    private static MapDrawContext? locationContext;
    private static Vector4 locationBounds;
    private static string locationShown = "", locationFull = "";
    private static bool locationCut;
    private static readonly ActionLabelCache locationLabel = new();

    internal static string LocationTitle { get; set; } = "";

    public static bool LocationInToolbar(MapDrawingConfig config) => config.LocationPlacement == LocationPlacement.InToolbar
        && config.ShowTitleOnMap && !config.MapCircle && (config.IsGratis || config.HideWindowFrame);

    private static bool LocationCurrent => locationFrame == ImGui.GetFrameCount()
        && ReferenceEquals(locationContext, MapDrawContext.Current);

    public static Vector4 LocationBounds => LocationCurrent ? locationBounds : Vector4.Zero;

    public static string LocationShown => LocationCurrent ? locationShown : "";

    public static string LocationFull => LocationCurrent ? locationFull : "";

    public static bool LocationCut => LocationCurrent && locationCut;

    private static void BeginLocation() {
        locationFrame = -1;
        locationBounds = Vector4.Zero;
        locationShown = locationFull = "";
        locationCut = false;
    }

    private static void Located(Vector4 bounds, string shown, string full, bool cut) {
        locationFrame = ImGui.GetFrameCount();
        locationContext = MapDrawContext.Current;
        locationBounds = bounds;
        locationShown = shown;
        locationFull = full;
        locationCut = cut;
    }

    private static bool FitLocation(float lead, float separator, float place, float available, string primary,
        out bool showLead, out string fitted, float fitScale = 1) {
        showLead = false;
        fitted = primary;
        if (lead > 0 && lead + separator + place <= available + .5f) {
            showLead = true;
            return true;
        }
        if (place <= available + .5f)
            return true;
        fitted = locationLabel.Fit(primary, available * fitScale);
        return fitted.Length > 1;
    }

    private static void DrawGratisLocation(ImDrawListPtr list, MapDrawContext context, float scale, Vector2 origin,
        float left, float right) {
        var (region, secondary, primary) = BottomCardsDrawing.ToolbarLines(context.Config);
        if (primary.Length == 0)
            return;
        var pad = 8 * scale;
        var available = right - left - pad - MathF.Max(pad, LocationMenuDrawing.UpReserve(scale));
        if (available < MinLocationText * scale)
            return;
        var lead = region.Length > 0 ? secondary.Length > 0 ? region + " - " + secondary : region : secondary;
        var separator = 10 * scale;
        var top = origin.Y + 4 * scale;
        var height = GratisTheme.ControlHeight * scale;
        var centre = top + height / 2;
        var x = left + pad;
        bool showLead;
        string fitted;
        using (context.GetChromeFont(GratisTheme.TextSize * scale, ChromeFontRole.Body)?.Push()) {
            var y = MathF.Round(centre - ImGui.GetFontSize() / 2);
            float leadWidth;
            using (var leadText = new LocationText(lead))
                leadWidth = lead.Length > 0 ? leadText.Width : 0;
            using (var placeText = new LocationText(primary))
                if (!FitLocation(leadWidth, separator, placeText.Width, available, primary,
                        out showLead, out fitted, placeText.FitScale))
                    return;
            if (showLead) {
                using var leadText = new LocationText(lead);
                leadText.Draw(list, new(x, y), ImGui.GetColorU32(GratisTheme.Secondary), lead);
                x += leadWidth + separator;
            }
            using var fittedText = new LocationText(primary);
            fittedText.Draw(list, new(x, y), ImGui.GetColorU32(GratisTheme.Primary), fitted);
        }
        var cut = !showLead && lead.Length > 0 || fitted != primary;
        var full = lead.Length > 0 ? lead + Hyphen + primary : primary;
        var card = new Vector4(left, top, right, top + height);
        Located(card, showLead ? lead + Hyphen + fitted : fitted, full, cut);
        ImGui.SetCursorScreenPos(new(left, top));
        LocationMenuDrawing.Draw(card, primary, region, secondary, cut);
    }

    private static void DrawClassicLocation(MapDrawContext context, float scale, float top, float height, float left,
        float right) {
        var config = context.Config;
        var (secondary, primary) = MapWindowDrawing.TitleParts(LocationTitle, config);
        if (primary.Length == 0)
            return;
        var pad = 6 * scale;
        var available = right - left - pad * 2;
        if (available < MinLocationText * scale)
            return;
        var baseSize = ImGui.GetFontSize();
        var handle = context.GetTitleFont(config.TitleFont, baseSize);
        float leadWidth = 0, placeWidth, fontSize;
        float separator;
        bool showLead;
        string fitted;
        using (handle?.Push()) {
            separator = 10 * scale;
            if (secondary.Length > 0)
                leadWidth = ImGui.CalcTextSize(secondary).X;
            placeWidth = ImGui.CalcTextSize(primary).X;
            fontSize = ImGui.GetFontSize();
            if (!FitLocation(leadWidth, separator, placeWidth, available, primary, out showLead, out fitted))
                return;
        }
        var list = ImGui.GetWindowDrawList();
        var centre = top + height / 2;
        var x = left + pad;
        var bold = new Vector2(config.TitleBold, 0);
        void Text(string text, Vector4 colour) {
            var at = new Vector2(x, MathF.Round(centre - fontSize / 2));
            var ink = ImGui.ColorConvertFloat4ToU32(colour);
            list.AddText(at, ink, text);
            if (config.TitleBold > 0)
                list.AddText(at + bold, ink, text);
        }
        using (handle?.Push()) {
            if (showLead) {
                Text(secondary, config.TitleSecondaryColor);
                x += leadWidth + separator;
            }
            Text(fitted, config.TitleColor);
        }
        var cut = !showLead && secondary.Length > 0 || fitted != primary;
        var full = secondary.Length > 0 ? secondary + Hyphen + primary : primary;
        Located(new(left, top, right, top + height), showLead ? secondary + Hyphen + fitted : fitted, full, cut);
        var restore = ImGui.GetCursorScreenPos();
        ImGui.SetCursorScreenPos(new(left, top));
        ImGui.Dummy(new(right - left, height));
        if (cut && ImGui.IsItemHovered())
            ImGui.SetTooltip(full);
        ImGui.SetCursorScreenPos(restore);
    }
}
