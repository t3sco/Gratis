using System;
using System.Numerics;
using Gratis.Controllers;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class MapAssistance {
    public AetheryteChoice? Chip { get; private set; }
    public Vector2 ChipButtonCenter { get; private set; }
    private TravelResult chipResult;
    public string ChipMessage => chipResult.Message;
    public Vector2 ChipDismissButtonCenter { get; private set; }
    public Vector4 ChipBounds { get; private set; }
    private AetheryteChoice? retainedChoice;
    private TravelPlacement retainedChipLayout;
    private SpotlightRequest? dismissedTarget;
    private string? chipId;
    private bool chipRequiresTravelActions;
    private (PlaceEntry Target, TravelOffer Offer)? chipQuote;
    private SpotlightRequest? chipTarget;
    private double chipCreated, chipUntil, chipDrawn;
    public float ChipTimeRemaining { get; private set; }

    private void ResetChipQuote() {
        chipQuote = null;
        chipResult = default;
    }

    private void DrawAetheryteChip(IMapWindowHost host) {
        var previousBounds = ChipBounds;
        Chip = null;
        ChipBounds = Vector4.Zero;
        var request = ContextTarget(host) ?? StoryTarget(host)
            ?? (host.Renderer.Spotlight.Active ? host.Renderer.Spotlight.Request : null);
        if (request is null)
            dismissedTarget = chipTarget = null;
        if (!TravelReady || hovered != null || !host.Config.AetheryteChips || request is not { } target
            || target == dismissedTarget
            || !host.Config.TravelActions && (IsContextTarget(target) || target.Source == SpotlightSource.Quest)
            || (!AetheryteSelection.Useful(target.MapId, target.Target, places.Context.MapId, places.Context.Player)
                && !IsContextTarget(target))) {
            DrawChipExit();
            return;
        }
        if (chipTarget != target) {
            ResetChipQuote();
            chipTarget = target;
            chipCreated = host.Now;
            chipUntil = host.Now + 8;
            chipDrawn = host.Now;
        }
        var over = previousBounds != Vector4.Zero
            && ImGui.IsMouseHoveringRect(new(previousBounds.X, previousBounds.Y),
                new(previousBounds.Z, previousBounds.W), false);
        if (over || chipQuote != null) {
            chipUntil += Math.Max(0, host.Now - chipDrawn);
            if (IsContextTarget(target))
                contextTargetUntil = Math.Max(contextTargetUntil, chipUntil);
            if (storyTarget == target)
                storyUntil = Math.Max(storyUntil, chipUntil);
        }
        chipDrawn = host.Now;
        ChipTimeRemaining = (float)Math.Clamp(chipUntil - host.Now, 0, 8);
        if (ChipTimeRemaining <= 0) {
            dismissedTarget = target;
            DrawChipExit();
            return;
        }
        chipRequiresTravelActions = IsContextTarget(target) || target.Source == SpotlightSource.Quest;
        Chip = AetheryteSelection.Nearest(places.Entries, target.MapId, target.Target, places.Access,
            allowHops: guideAvailable && host.Config.TravelActions);
        if (Chip is not { } choice) {
            DrawChipExit();
            return;
        }
        if (chipId != choice.Destination.Id) {
            chipId = choice.Destination.Id;
            ResetChipQuote();
        }
        var offer = OfferFor(choice.Destination);
        if (chipQuote is { } quote && (quote.Target != choice.Destination || quote.Offer != offer)) {
            ResetChipQuote();
            chipResult = TeleportFare.Changed;
        }
        var chipConfirm = chipQuote != null;
        var card = TravelCard(choice.Destination, choice.Aethernet ? "Aethernet" : "Nearest aetheryte",
            chipResult, offer, choice.Aethernet, chipConfirm,
            host.Now > chipCreated);
        var anchor = host.Renderer.WorldToScreen(target.Target, ImGui.GetWindowPos());
        var layout = PlaceTravelCard("nearest-travel", card, anchor);
        ChipBounds = layout.Bounds;
        if (ChipBounds == Vector4.Zero) {
            DrawChipExit();
            return;
        }
        if (DismissPopover(ChipBounds, chipCreated)) {
            dismissedTarget = target;
            Chip = null;
            panelBounds.Clear();
            InputActive = false;
            ChipBounds = Vector4.Zero;
            DrawChipExit();
            return;
        }
        retainedChoice = choice;
        retainedChipLayout = layout;
        DrawPointer(ChipBounds, anchor);
        TravelPanel("##nearest-aetheryte", layout, () => {
            if (DrawTeleportCard(card, layout.Compact, out var close))
                RequestChip(choice, chipConfirm);
            ChipButtonCenter = TravelButtonCenter;
            ChipDismissButtonCenter = TravelCloseCenter;
            if (close) {
                ResetChipQuote();
                dismissedTarget = target;
                Chip = null;
                panelBounds.Clear();
                InputActive = false;
            }
        }, pivot: anchor);
    }

    private void DrawChipExit() {
        ResetChipQuote();
        var alpha = UiMotion.Visibility(ImGui.GetID("##nearest-aetheryte"), false);
        if (retainedChoice is not { } choice || alpha <= .001f || retainedChipLayout.Bounds == default)
            return;
        TravelPanel("##nearest-aetheryte", retainedChipLayout, () => {
            DrawTeleportCard(TravelCard(choice.Destination, choice.Aethernet ? "Aethernet" : "Nearest aetheryte",
                default, OfferFor(choice.Destination), choice.Aethernet, false, false), retainedChipLayout.Compact, out _);
        }, interactive: false);
    }

    public TravelResult RequestChip(AetheryteChoice choice, bool confirmed = false) {
        var quote = chipQuote;
        ResetChipQuote();
        if (confirmed && (quote is not { } active || active.Target != choice.Destination
            || choice.Aethernet && (pending != active.Target || pendingOffer != active.Offer)))
            return chipResult = TeleportFare.Changed;
        var offered = confirmed ? quote?.Offer : OfferFor(choice.Destination);
        if (!choice.Aethernet)
            places.Refresh();
        if (chipRequiresTravelActions && !MapDrawContext.Current.Config.TravelActions || !TravelReady
            || !places.Access(choice.Destination).Attuned)
            return chipResult = new(TravelOutcome.Notice, "Unable to teleport now.");
        if (offered != OfferFor(choice.Destination))
            return chipResult = TeleportFare.Changed;
        chipResult = choice.Aethernet ? Request(choice.Destination, confirmed)
            : places.Teleport(choice.Destination, confirmed);
        if (chipResult.Outcome == TravelOutcome.Confirm && offered is { } trip)
            chipQuote = (choice.Destination, trip);
        return chipResult;
    }
}
