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

public sealed partial class MapAssistance(Func<bool> canGuide, ITravelPlaces places, Func<bool> canTravel,
    Func<string>? blockedReason = null) {
    public ITravelPlaces Places => places;

    private bool inputActive;

    public bool InputActive {
        get => inputActive || LocationMenuDrawing.InputActive;
        private set => inputActive = value;
    }

    public bool OverlayOpen => hovered is not null || PinLayer?.CapturesInput == true || PinLayer?.CardVisible == true;
    internal bool BlocksMapInput(bool dragging) => dragging
        ? PinLayer?.CapturesInput == true || LocationMenuDrawing.CapturesKeyboard : InputActive;

    private TravelResult travelResult;
    public string Message => travelResult.Message;

    public string DestinationName { get; private set; } = "";

    private PlaceEntry? hovered, pending;

    private Vector2 anchor;

    private PlaceEntry? retainedTravel;

    private TravelPlacement retainedTravelLayout;

    private double cardCreated, cardUntil, cardDrawn;

    private bool playerMoving;
    private (ulong Key, long Session)? travelView;

    private Vector2? anchorWorld;

    private bool TravelReady => !MapDrawContext.Current.IsPvP && !playerMoving && canTravel();

    public string UnavailableReason {
        get {
            if (MapDrawContext.Current.IsPvP)
                return "Travel unavailable in PvP";
            if (playerMoving)
                return "Stop moving to teleport";
            if (!canTravel())
                return blockedReason?.Invoke() ?? "Teleport unavailable";
            return "";
        }
    }

    internal readonly record struct TravelOffer(PlaceEntry Destination, PlaceAccess Access);
    private TravelOffer pendingOffer;

    private static string OfferReason(TravelOffer? offer) => offer is { } trip
        ? global::Gratis.Rendering.UnavailableReason.Travel(trip.Access.Attuned, trip.Destination.IsShard, trip.Access.Cost)
        : "Teleport is unavailable for this destination.";

    internal string GuideReason(PlaceEntry shard, out TravelOffer? offer) {
        var canOffer = CanOffer(shard);
        offer = canOffer ? OfferFor(shard) : null;
        return canOffer ? OfferReason(offer) : "Guidance is unavailable now.";
    }

    private bool guideAvailable;

    private readonly List<(Vector2 Min, Vector2 Max)> panelBounds = [];

    public Vector2 CardMin { get; private set; }

    public Vector2 CardMax { get; private set; }

    public Vector2 TravelButtonCenter { get; private set; }

    public Vector2 CancelButtonCenter { get; private set; }

    private void ResetMapTravel() {
        if (hovered != null && pending == hovered)
            pending = null;
        pressedMarker = null;
        hovered = retainedTravel = null;
        retainedTravelLayout = retainedChipLayout = default;
        ChipBounds = default;
        CardMin = CardMax = TravelButtonCenter = CancelButtonCenter = default;
        Chip = retainedChoice = null;
        ChipButtonCenter = ChipDismissButtonCenter = default;
        chipTarget = null;
        paymentFrame = -1;
        ResetChipQuote();
        panelBounds.Clear();
    }

    public void Prepare(IMapWindowHost host) {
        var config = host.Config;
        var view = host.Renderer.ViewIdentity;
        if (travelView.HasValue && (travelView != view || !config.IsGratis || MapDrawContext.Current.IsPvP))
            ResetMapTravel();
        travelView = view;
        if (MapDrawContext.Current.IsPvP) {
            InputActive = guideAvailable = false;
            PinLayer?.SuspendInput();
            return;
        }
        LocationMenuDrawing.PrepareInput();
        playerMoving = host.PlayerMoving;
        InputActive = config.IsGratis && TravelReady
            && panelBounds.Exists(p => ImGui.IsMouseHoveringRect(p.Min, p.Max, false));
        panelBounds.Clear();
        if (!config.IsGratis) {
            PinLayer?.CancelEditor();
            return;
        }
        InputActive |= PinLayer?.CapturesInput == true;
        places.Refresh();
        guideAvailable = canGuide();
        TickGuide();
    }

    public bool CanOffer(PlaceEntry place) => TravelReady && MapDrawContext.Current.Config.TravelActions
        && place.Kind == PlaceKind.Aetheryte && places.Access(place).Attuned && (!place.IsShard || guideAvailable);

    private PlaceEntry? FindTransport(Classes.MarkerInfo marker, string title) =>
        AetheryteAttunement.Find(places.Entries, MarkerIcon.Family(marker), marker.DataId ?? 0, places.Context.MapId)
        ?? places.Entries.FirstOrDefault(p => p.Kind == PlaceKind.Aetheryte && p.MapId == places.Context.MapId
            && p.Name == title);

    private readonly PlaceTooltip transportTooltip = new();

    public bool HoverTransport(Classes.MarkerInfo marker, string title) {
        if (!MapDrawContext.Current.Config.TravelActions
            || MarkerIcon.Family(marker) is not (MarkerIconFamily.Aetheryte or MarkerIconFamily.Aethernet))
            return false;
        var match = FindTransport(marker, title);
        if (match == null)
            return false;
        if (hovered?.Id == match.Id && CanOffer(match))
            return true;
        var reason = UnavailableReason;
        if (reason.Length == 0)
            reason = global::Gratis.Rendering.UnavailableReason.Travel(places.Access(match).Attuned,
                match.IsShard, places.Access(match).Cost);
        transportTooltip.Show(match.Name, reason);
        return true;
    }

    public void HoverPlace(PlaceEntry place, Vector2 markerCenter) {
        if (!CanOffer(place))
            return;
        pending = null;
        travelResult = default;
        hovered = place;
        anchor = markerCenter;
        anchorWorld = null;
        cardCreated = cardDrawn = ImGui.GetTime();
        cardUntil = cardCreated + 8;
        contextTarget = null;
    }

    public TravelResult Request(PlaceEntry place, bool confirmed = false) {
        if (MapDrawContext.Current.IsPvP) {
            pending = null;
            return travelResult = new(TravelOutcome.Notice, "Travel unavailable in PvP");
        }
        if (confirmed && pending != place)
            return FareChanged();
        var offered = confirmed ? pendingOffer : OfferFor(place);
        places.Refresh();
        if (!CanOffer(place))
            return travelResult = new(TravelOutcome.Notice, "Travel is unavailable now.");
        var current = OfferFor(place);
        if (offered != current)
            return FareChanged();
        var unavailable = OfferReason(current);
        if (current is not { } offer || unavailable.Length > 0)
            return travelResult = new(TravelOutcome.Notice, unavailable);
        if (offer.Destination.IsShard) {
            pending = null;
            return StartGuide(place, false);
        }
        travelResult = places.Teleport(offer.Destination, confirmed, requireQuote: place.IsShard);
        pending = travelResult.Outcome == TravelOutcome.Confirm ? place : null;
        pendingOffer = offer;
        if (place.IsShard && travelResult.Outcome == TravelOutcome.Requested)
            return StartGuide(place, true);
        return travelResult;
    }

    private TravelResult FareChanged() {
        pending = null;
        return travelResult = TeleportFare.Changed;
    }

    public static string Route(PlaceEntry place) => place.Subtitle + " > " + place.Name;

    internal bool DrawCompactTravel(IMapWindowHost host) {
        if (!host.Config.IsGratis || MapDrawContext.Current.IsPvP || !host.Renderer.ViewportReady)
            return false;
        var (min, max) = ChromeLayout.SafeBounds();
        var s = GratisTheme.ChromeScale;
        var width = max.X - min.X;
        var stack = TravelStackHeight;
        if (width < TeleportCardWidth * s) {
            if (host.Config.ShowTitleOnMap)
                stack += BottomCardsDrawing.Height + GratisTheme.Gap;
            if (host.Config.ShowCoordinateBar)
                stack += BottomCardsDrawing.CoordinateHeight + GratisTheme.Gap;
        }
        if (!CompactTravel(width) && max.Y - min.Y >= stack * s)
            return false;
        OfferClickedObjective(host);
        DrawAetheryteChip(host);
        if (host.Config.TravelActions)
            DrawTravelCard(host);
        return true;
    }

    public void Draw(IMapWindowHost host, bool earlyTravel = false) {
        if (!host.Config.IsGratis || MapDrawContext.Current.IsPvP)
            return;
        var ready = host.Renderer.ViewportReady;
        if (ready && !earlyTravel) {
            OfferClickedObjective(host);
            DrawAetheryteChip(host);
        }
        else if (!ready)
            ResetMapTravel();
        if (host.Config.TravelActions) {
            if (ready)
                DrawGuide(host);
            DrawGuidePanel(host);
            if (ready && !earlyTravel)
                DrawTravelCard(host);
        }
        PinLayer?.Draw(host, this);
        InputActive = panelBounds.Exists(p => ImGui.IsMouseHoveringRect(p.Min, p.Max, false))
            || PinLayer?.InputActive == true || PinLayer?.CapturesInput == true;
        if (PinLayer?.CapturesInput == true)
            CapturePinKeys?.Invoke();
    }

}
