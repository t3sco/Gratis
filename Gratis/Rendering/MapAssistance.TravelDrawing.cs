using System;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class MapAssistance {
    private void DismissTravel() {
        hovered = pending = null;
        panelBounds.Clear();
        InputActive = PinLayer?.CapturesInput == true;
    }

    private void DrawTravelCard(IMapWindowHost host) {
        CardMin = CardMax = Vector2.Zero;
        var open = hovered != null && CanOffer(hovered);
        if (open && (host.Now > cardUntil
            || retainedTravelLayout.Bounds != default && DismissPopover(retainedTravelLayout.Bounds, cardCreated))) {
            DismissTravel();
            open = false;
        }
        var place = open ? hovered : retainedTravel;
        if (place == null)
            return;
        var offer = OfferFor(place);
        if (open && pending == place && pendingOffer != offer)
            FareChanged();
        var armed = open && pending == place;
        var card = TravelCard(place, place.IsShard ? "Aethernet" : "", travelResult,
            offer, place.IsShard, armed, open && host.Now > cardCreated);
        var layout = retainedTravelLayout;
        if (open) {
            if (anchorWorld is { } world)
                anchor = host.Renderer.WorldToScreen(world, ImGui.GetWindowPos());
            layout = PlaceTravelCard("hover-travel", card, anchor, allowOverlap: true);
            var bounds = layout.Bounds;
            if (bounds == Vector4.Zero)
                return;
            retainedTravel = place;
            retainedTravelLayout = layout;
            var over = ImGui.IsMouseHoveringRect(new(bounds.X, bounds.Y), new(bounds.Z, bounds.W), false);
            if (over || pending != null)
                cardUntil += Math.Max(0, host.Now - cardDrawn);
            cardDrawn = host.Now;
            CardMin = new(bounds.X, bounds.Y);
            CardMax = new(bounds.Z, bounds.W);
        }
        var alpha = UiMotion.Visibility(ImGui.GetID("##travel-card"), open);
        if (!open && alpha <= .001f) {
            retainedTravel = null;
            return;
        }
        using (var pointer = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), anchor, alpha, Vector2.Zero))
            DrawPointer(layout.Bounds, anchor);
        TravelPanel("##travel-card", layout, () => {
            if (DrawTeleportCard(card, layout.Compact, out var close) && open)
                Request(place, armed);
            if (close)
                DismissTravel();
        }, interactive: open, pivot: anchor);
    }

    private static bool DismissPopover(Vector4 bounds, double created) => ImGui.IsKeyPressed(ImGuiKey.Escape)
        || ImGui.GetTime() > created
            && (ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            && !ImGui.IsMouseHoveringRect(new(bounds.X, bounds.Y), new(bounds.Z, bounds.W), false);

    private static void DrawPointer(Vector4 bounds, Vector2 target) {
        var s = GratisTheme.ChromeScale;
        var min = new Vector2(bounds.X, bounds.Y);
        var max = new Vector2(bounds.Z, bounds.W);
        var edge = Vector2.Clamp(target, min + new Vector2(12 * s), max - new Vector2(12 * s));
        Vector2 along;
        if (target.X < min.X || target.X > max.X) {
            edge.X = target.X < min.X ? min.X : max.X;
            along = new(0, 5 * s);
        }
        else {
            edge.Y = target.Y < min.Y ? min.Y : max.Y;
            along = new(5 * s, 0);
        }
        var direction = target - edge;
        if (direction.LengthSquared() < 1)
            return;
        var tip = edge + Vector2.Normalize(direction) * MathF.Min(9 * s, direction.Length());
        ImGui.GetWindowDrawList().AddTriangleFilled(edge - along, tip, edge + along,
            ImGui.GetColorU32(GratisTheme.Surface with { W = .98f }));
    }
}
