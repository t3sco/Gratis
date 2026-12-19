using System;
using System.Globalization;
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
    private const float TeleportCardWidth = 280, MinimumCardWidth = 132, CloseSize = 28;
    internal const float ConfirmDelay = .4f;
    private const float TravelMetaGap = 4, TravelActionGap = 12;
    private const float TravelStackHeight = GratisTheme.ToolbarHeight + GratisTheme.Gap + 2 * PanelPadding
        + CloseSize + TravelMetaGap + GratisTheme.SmallTextSize + GratisTheme.Gap + GratisTheme.ControlHeight;

    public Vector2 TravelCloseCenter { get; private set; }

    private readonly record struct HubLabel(string Name, bool Ambiguous);
    private readonly record struct TeleportCardModel(PlaceEntry Place, TravelMetadata Meta, TravelResult Result, TravelOffer? Offer,
        bool Guide, bool Armed, bool Enabled, HubLabel? Hub) {
        public uint? Cost => Offer?.Access.Cost;
        public string Note => Result.Outcome == TravelOutcome.Confirm ? "" : Result.Message;
    }

    private PlaceEntry? labeledHub;
    private int? labelRevision;
    private HubLabel hubLabel;

    private HubLabel GuideHubLabel(PlaceEntry hub) {
        var revision = places.Revision;
        if (revision.HasValue && revision == labelRevision && hub == labeledHub)
            return hubLabel;
        labeledHub = hub;
        labelRevision = revision;
        var name = TravelName(hub, false);
        foreach (var other in places.Entries) {
            if (other.Kind != PlaceKind.Aetheryte || other.IsShard || other.Id == hub.Id
                || !other.Name.Equals(hub.Name, StringComparison.OrdinalIgnoreCase))
                continue;
            name = TravelName(hub, true);
            if (name == hub.Name || TravelName(other, true).Equals(name, StringComparison.OrdinalIgnoreCase))
                return hubLabel = new(name, true);
        }
        return hubLabel = new(name, false);
    }

    private TeleportCardModel TravelCard(PlaceEntry place, string kind, TravelResult result, TravelOffer? offer,
        bool guide, bool armed, bool enabled) =>
        new(place, TravelMeta(place.Subtitle, place.Name, kind), result, offer, guide, armed, enabled,
            guide && offer is { Destination.IsShard: false } trip ? GuideHubLabel(trip.Destination) : null);

    internal readonly record struct TravelMetadata(string Area, string Kind);
    private readonly PaletteRowNames travelText = new();
    private readonly Dictionary<(string, string, string), TravelMetadata> travelMetadata = [];

    internal TravelMetadata TravelMeta(string subtitle, string name, string prefix = "") {
        var key = (subtitle, name, prefix);
        if (travelMetadata.TryGetValue(key, out var cached)) return cached;
        var parts = subtitle.Split('>', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var end = parts.Length > 0 && parts[^1] == name ? parts.Length - 1 : parts.Length;
        var metadata = new TravelMetadata(end > 0 ? parts[end - 1] : "", prefix);
        travelMetadata.Add(key, metadata);
        return metadata;
    }

    private static float TitleWrap(float width, float s) => width - (2 * PanelPadding + 18 + CloseSize + 8) * s;
    private static float ActionGap(float width, float s) => width < 230 * s ? GratisTheme.Gap : TravelActionGap;
    private static bool CompactTravel(float width) => width < MinimumCardWidth * GratisTheme.ChromeScale - 1;

    private readonly record struct TravelPlacement(Vector4 Bounds, CompactTravelText? Compact = null);

    private void TravelPanel(string id, TravelPlacement placement, Action content,
        bool interactive = true, Vector2? pivot = null) {
        var bounds = placement.Bounds;
        var position = ChromeLayout.Position(bounds);
        var size = new Vector2(bounds.Z, bounds.W) - position;
        Panel(id, position, size, content, interactive: interactive, pivot: pivot,
            padding: placement.Compact != null ? GratisTheme.Grid : PanelPadding,
            flattenNavigation: placement.Compact is { Hint.Length: > 0 });
    }

    private static Vector2 TeleportCardSize(string name, string note, float maxWidth) {
        var s = GratisTheme.ChromeScale;
        var width = MathF.Min(TeleportCardWidth * s, maxWidth);
        var context = MapDrawContext.Current;
        float title, meta;
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push())
            title = ImGui.CalcTextSize(name, false, TitleWrap(width, s)).Y;
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push())
            meta = note.Length == 0 ? ImGui.GetTextLineHeight() : TextDrawing.Measure(note, width - 2 * PanelPadding * s).Y;
        var height = (2 * PanelPadding + TravelMetaGap + ActionGap(width, s) + GratisTheme.ControlHeight) * s
            + MathF.Max(title, CloseSize * s) + meta;
        return new(width, MathF.Ceiling(height));
    }

    private const float CompactAction = 24;
    private const float CompactFooter = CompactAction + GratisTheme.Grid;
    private const float CompactFixedHeight = CompactFooter + 2 * GratisTheme.Grid;

    private readonly record struct CompactDetails(float Width, float Height, float NoteTop, float NoteWidth);

    private static CompactDetails MeasureDetails(string name, string note, float width, float s, bool wideTitle = false) {
        var column = wideTitle ? width : MathF.Max(1, width - CompactFooter * s);
        var title = TextDrawing.Measure(name, column).Y;
        var header = MathF.Max(title, CompactAction * s);
        if (note.Length == 0)
            return new(column, header, 0, 0);
        var alongside = MathF.Max(CompactAction * s, title + TextDrawing.Measure(note, column).Y);
        var below = header + GratisTheme.Grid * s;
        var stacked = below + TextDrawing.Measure(note, width).Y;
        return alongside < stacked ? new(column, alongside, title, column) : new(column, stacked, below, width);
    }

    private TravelPlacement PlaceTravelCard(string id, TeleportCardModel card, Vector2 anchor, bool allowOverlap = false) {
        var (min, max) = ChromeLayout.SafeBounds();
        var minimum = MinimumCardWidth * GratisTheme.ChromeScale;
        var width = max.X - min.X;
        if (CompactTravel(width))
            return CompactTravelBounds(card);
        var note = CardNote(card);
        var size = TeleportCardSize(card.Place.Name, note, width);
        var bounds = ChromeLayout.PlacePopover(id, size, anchor);
        if (bounds == default && size.X > minimum)
            bounds = ChromeLayout.PlacePopover(id, TeleportCardSize(card.Place.Name, note, minimum), anchor);
        if (bounds != default)
            return new(bounds);
        var compact = CompactTravelBounds(card);
        return compact.Bounds == default && allowOverlap
            ? new(ChromeLayout.PlacePopover(id, size, anchor, true)) : compact;
    }

    private static string CostLabel(TeleportCardModel card) => card.Cost is { } gil ? $"{gil:N0} gil" : "";

    private string viaHub = "", viaStatus = "", viaLabel = "";
    private string CardNote(TeleportCardModel card) {
        if (card.Offer is not { } offer) return "Hub unavailable";
        if (!offer.Access.Attuned) return "Not attuned";
        if (!offer.Destination.IsShard && card.Cost == null) return "Fare unavailable";
        if (card.Hub is not { } hub) return card.Note;
        if (viaHub != hub.Name || viaStatus != card.Note) {
            viaHub = hub.Name;
            viaStatus = card.Note;
            viaLabel = viaStatus.Length == 0 ? "Via " + viaHub : "Via " + viaHub + "\n" + viaStatus;
        }
        return viaLabel;
    }

    private bool DrawTeleportCard(TeleportCardModel card, CompactTravelText? compact, out bool close) {
        var context = MapDrawContext.Current;
        var s = GratisTheme.ChromeScale;
        var list = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        if (compact is { } text)
            return DrawCompactTravelCard(card, text, out close);
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
            var crystal = start + new Vector2(5 * s, ImGui.GetTextLineHeight() / 2);
            list.AddQuad(crystal - new Vector2(0, 6) * s, crystal + new Vector2(4, 0) * s,
                crystal + new Vector2(0, 6) * s, crystal - new Vector2(4, 0) * s,
                ImGui.GetColorU32(GratisTheme.Crystal), s);
            ImGui.SetCursorScreenPos(start + new Vector2(18 * s, 0));
            ImGui.PushTextWrapPos(ImGui.GetCursorPos().X + TitleWrap(width + 2 * PanelPadding * s, s));
            ImGui.TextColored(GratisTheme.Primary, card.Place.Name);
            ImGui.PopTextWrapPos();
        }
        var titleBottom = ImGui.GetItemRectMax().Y;
        ImGui.SetCursorScreenPos(start + new Vector2(width - CloseSize * s, 0));
        close = ChromeControls.IconButton("##travel-close", GratisIcons.X, "Close", new Vector2(CloseSize * s));
        TravelCloseCenter = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        var rowBottom = MathF.Max(titleBottom, start.Y + CloseSize * s);
        ImGui.SetCursorScreenPos(new(start.X, rowBottom + TravelMetaGap * s));
        using (context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Body)?.Push()) {
            var note = CardNote(card);
            var detailInk = Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .5f);
            if (note.Length > 0)
                DrawTravelNote(list, width, note, detailInk);
            else {
                PaletteRowDrawing.TextPair(list, ImGui.GetCursorScreenPos(), width, card.Meta.Area, card.Meta.Kind,
                    s, travelText, secondary: true, secondaryInk: detailInk);
                ImGui.Dummy(new(width, ImGui.GetTextLineHeight()));
            }
            ImGui.SetCursorScreenPos(new(start.X, ImGui.GetItemRectMax().Y + ActionGap(width + 2 * PanelPadding * s, s) * s));
        }
        return DrawTravelAction(card, width, false);
    }

    private static void DrawTravelNote(ImDrawListPtr list, float width, string note, Vector4 ink) {
        TextDrawing.Draw(list, ImGui.GetCursorScreenPos(), ImGui.GetColorU32(ink), note, width);
        ImGui.Dummy(new(width, TextDrawing.Measure(note, width).Y));
    }

    private bool DrawTravelAction(TeleportCardModel card, float width, bool compact) {
        ImGui.PushID(HashCode.Combine(card.Place.InteractionId, card.Place.Name, card.Place.Subtitle,
            card.Hub, card.Offer?.Destination.Name));
        ImGui.PushID(unchecked((int)(card.Offer?.Destination.AetheryteId ?? 0)));
        ImGui.PushID(unchecked((int)(card.Cost ?? uint.MaxValue)));
        ImGui.PushID((card.Armed ? 1 : 0) + (compact ? 2 : 0));
        var pressed = TeleportAction(card, width, compact);
        ImGui.PopID();
        ImGui.PopID();
        ImGui.PopID();
        ImGui.PopID();
        TravelButtonCenter = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
        return pressed && card.Enabled;
    }

    private readonly ActionLabelCache travelLabel = new();
    private static readonly ActionProfile ReadyTravel = ActionFaces.ConfirmTravel with {
        Fill = ActionFaces.PrimaryTravel.Fill, HoverFill = ActionFaces.PrimaryTravel.HoverFill,
        Ink = ActionFaces.PrimaryTravel.Ink,
    };
    private static readonly ActionProfile BlockedTravel = ActionFaces.GuardedConfirmTravel with {
        Ink = GratisTheme.Primary with { W = .75f }, TrailingInk = GratisTheme.Secondary,
    };
    private uint? travelCost;
    private CultureInfo? travelCulture;
    private string travelCostLabel = "", travelConfirmLabel = "", compactConfirmLabel = "", changedCostLabel = "";
    private uint paymentId;
    private int paymentFrame = -1;
    private double paymentSince;

    private bool PaymentReady() {
        var frame = ImGui.GetFrameCount();
        var id = ImGui.GetID("##travel-action");
        if (paymentId != id || paymentFrame < frame - 1)
            paymentSince = ImGui.GetTime();
        paymentId = id;
        paymentFrame = frame;
        return ImGui.GetTime() - paymentSince >= ConfirmDelay;
    }

    private void PrepareFare(TeleportCardModel card) {
        var culture = CultureInfo.CurrentCulture;
        if (travelCost != card.Cost || !ReferenceEquals(travelCulture, culture)
            || !culture.IsReadOnly || !culture.NumberFormat.IsReadOnly) {
            travelCost = card.Cost;
            travelCulture = culture;
            travelCostLabel = CostLabel(card);
            travelConfirmLabel = $"Pay {card.Cost ?? 0:N0} gil and teleport";
            compactConfirmLabel = "Pay " + travelCostLabel;
            changedCostLabel = "Now " + travelCostLabel;
        }
    }

    private bool TeleportAction(TeleportCardModel card, float width, bool compact) {
        PrepareFare(card);
        var reason = OfferReason(card.Offer);
        var s = GratisTheme.ChromeScale;
        var size = new Vector2(width, (compact ? CompactAction : GratisTheme.ControlHeight) * s);
        var origin = ImGui.GetCursorScreenPos();
        var list = ImGui.GetWindowDrawList();
        var clipMin = list.GetClipRectMin();
        var clipMax = list.GetClipRectMax();
        var status = compact ? CompactStatus(card) : "";
        if (reason.Length == 0 && card.Hub is { Ambiguous: true })
            reason = "Multiple aetherytes match this route.";
        var enabled = card.Enabled && reason.Length == 0 && UiMotion.BackdropAlpha >= .9f
            && (!compact || !card.Result.Succeeded)
            && (!compact || card.Cost == null || TextDrawing.Measure(compactConfirmLabel).X <= width - 2 * s)
            && origin.X >= clipMin.X - 1 && origin.Y >= clipMin.Y - 1
            && origin.X + size.X <= clipMax.X + 1 && origin.Y + size.Y <= clipMax.Y + 1
            && (!card.Armed || PaymentReady());
        var face = card.Armed ? ReadyTravel : ActionFaces.Travel;
        if (card.Armed && !enabled) face = ActionFaces.GuardedConfirmTravel;
        if (reason.Length > 0 || compact && !card.Armed && !enabled) face = BlockedTravel;
        if (width < 180 * s) {
            var inset = width < 120 * s ? GratisTheme.Grid : GratisTheme.Gap;
            face = face with { TextInset = inset, TrailingInset = inset, TrailingGap = GratisTheme.Grid };
        }
        var label = card.Guide ? "Guide me" : "Teleport";
        if (card.Guide && width < 120 * s && card.Cost > 0) label = "Guide";
        if (status.Length > 0) label = status;
        if (card.Armed)
            label = ImGui.CalcTextSize(travelConfirmLabel).X + 2 * face.TextInset * s <= width
                ? travelConfirmLabel : compactConfirmLabel;
        var trailing = reason.Length > 0 || card.Armed || card.Guide && card.Cost is not > 0 ? "" : travelCostLabel;
        if (compact && !card.Armed && reason.Length == 0 && card.Result.Outcome == TravelOutcome.FareChanged && card.Cost.HasValue)
            trailing = changedCostLabel;
        var stacked = compact && trailing.Length > 0;
        if (compact)
            face = face with { Label = ActionLabel.Center };
        var clicked = global::Gratis.Rendering.ActionButton.Draw("##travel-action", stacked ? "" : label,
            new(face, TrailingText: stacked ? "" : trailing, Enabled: enabled, Size: size, LabelCache: travelLabel));
        if (stacked) {
            var first = TextDrawing.Measure(label);
            var second = TextDrawing.Measure(trailing);
            var top = origin.Y + (size.Y - first.Y - second.Y) / 2;
            TextDrawing.Draw(list, new(origin.X + (width - first.X) / 2, top), ImGui.GetColorU32(face.Ink), label);
            TextDrawing.Draw(list, new(origin.X + (width - second.X) / 2, top + first.Y),
                ImGui.GetColorU32(face.TrailingInk), trailing);
        }
        if (reason.Length > 0) UnavailableDrawing.Control(reason);
        return clicked && enabled;
    }
}
