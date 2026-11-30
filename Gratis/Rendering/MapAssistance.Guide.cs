using System;
using System.Linq;
using System.Numerics;
using Gratis.Controllers;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

// Guided aethernet. The game lets you pick any aethernet destination from the menu of any aetheryte or shard in the
// same network, so the guide never sends you to the destination: it takes you to the nearest aetheryte of that
// network (teleporting to the main one first when you are in another zone) and tells you what to pick there.
// Gratis never moves the character, interacts with a crystal or chooses a menu entry.
public sealed partial class MapAssistance {
    private enum GuideStage { Teleporting, Walk, Use }

    private const float GuideUseDistance = 8, GuideArriveDistance = 6;
    private const double GuideLifetime = 600, GuideTeleportWait = 25;
    private PlaceEntry? guide;
    private PlaceEntry[] guideNetwork = [];
    private string guideHubName = "";
    private double guideStarted;
    private bool awaitingTeleport;
    private GuideStage guideStage;
    private (GuideStage Stage, int Bucket) guideLineKey = (GuideStage.Use, -1);

    public PlaceEntry? GuideTarget => guide;

    // The aetheryte or shard of the destination's network the player should go to, when the player is on that map.
    public PlaceEntry? GuideCrystal { get; private set; }

    public string GuideLine { get; private set; } = "";

    private bool PlayerOnMap => places.Context.Player != null;

    // True when the player is on a map holding the destination or any crystal of its network.
    private bool OnGuideNetwork(PlaceEntry shard) => places.Context.Player != null
        && (places.Context.MapId == shard.MapId || guideNetwork.Any(p => p.MapId == places.Context.MapId));

    private string RequestGuide(PlaceEntry shard, bool confirmed) {
        if (PlayerOnMap && places.Context.MapId == shard.MapId) {
            pending = null;
            return StartGuide(shard, "Use the nearest aetheryte and choose this destination.", false);
        }
        // Another zone: teleport to the main aetheryte with the game's own teleport, then guide from there.
        var hub = places.Entries.FirstOrDefault(p => p.Kind == PlaceKind.Aetheryte && !p.IsShard
            && p.AetheryteId == shard.HubId);
        if (hub == null)
            return Message = "Teleport is unavailable for this destination.";
        var result = places.Teleport(hub, confirmed && pending?.Id == shard.Id);
        if (result.StartsWith("Confirm ", StringComparison.Ordinal)) {
            pending = shard;
            pendingCost = places.Access(hub).Cost ?? 0;
            return Message = result;
        }
        pending = null;
        return result.StartsWith("Teleport requested", StringComparison.Ordinal)
            ? StartGuide(shard, "Teleporting. Then use the aetheryte and choose this destination.", true)
            : Message = result;
    }

    private string StartGuide(PlaceEntry shard, string message, bool teleporting) {
        guide = shard;
        guideStarted = Environment.TickCount64 / 1000.0;
        awaitingTeleport = teleporting;
        // The whole network, on every map: a city's network can include shards on a neighbouring zone's map (Gate of
        // the Sultana is an Ul'dah stop on the Western Thanalan map), and the player uses whichever crystal is nearby.
        guideNetwork = places.Entries.Where(p => p.Kind == PlaceKind.Aetheryte && p.Id != shard.Id && p.World != null
            && (p.AetheryteId == shard.HubId || p.HubId == shard.HubId)).ToArray();
        guideHubName = places.Entries.FirstOrDefault(p => p.Kind == PlaceKind.Aetheryte && !p.IsShard
            && p.AetheryteId == shard.HubId)?.Name ?? "the main aetheryte";
        guideStage = teleporting ? GuideStage.Teleporting : GuideStage.Use;
        guideLineKey = (guideStage, -1);
        GuideCrystal = null;
        GuideLine = "";
        DestinationName = shard.Name;
        RefreshGuideLine(0);
        return Message = message;
    }

    public void ClearGuide() => guide = null;

    private void RefreshGuideLine(float distance) {
        var bucket = guideStage == GuideStage.Walk ? (int)MathF.Ceiling(distance / 5) * 5 : 0;
        if (guideLineKey == (guideStage, bucket) && GuideLine.Length > 0)
            return;
        guideLineKey = (guideStage, bucket);
        GuideLine = guideStage switch {
            GuideStage.Teleporting => $"Teleporting to {guideHubName}...",
            GuideStage.Walk => $"Walk to the nearest aetheryte, about {bucket} yalms away.",
            _ => "Use the aetheryte and choose this destination.",
        };
    }

    private void TickGuide() {
        if (guide is not { } shard)
            return;
        var now = Environment.TickCount64 / 1000.0;
        if (now - guideStarted > GuideLifetime) {
            guide = null;
            return;
        }
        var onMap = OnGuideNetwork(shard);
        if (onMap || now - guideStarted > GuideTeleportWait)
            awaitingTeleport = false;
        if (!onMap) {
            GuideCrystal = null;
            guideStage = awaitingTeleport ? GuideStage.Teleporting : GuideStage.Use;
            RefreshGuideLine(0);
            return;
        }
        var player = places.Context.Player!.Value;
        if (places.Context.MapId == shard.MapId && shard.World is { } world
            && Vector2.Distance(player, world) <= GuideArriveDistance) {
            guide = null;
            Message = "You have arrived.";
            return;
        }
        PlaceEntry? best = null;
        var bestDistance = float.MaxValue;
        foreach (var crystal in guideNetwork) {
            if (crystal.MapId != places.Context.MapId)
                continue;
            var distance = Vector2.Distance(player, crystal.World!.Value);
            if (distance < bestDistance) {
                best = crystal;
                bestDistance = distance;
            }
        }
        GuideCrystal = best;
        guideStage = best == null || bestDistance <= GuideUseDistance ? GuideStage.Use : GuideStage.Walk;
        RefreshGuideLine(bestDistance);
    }

    private void DrawGuide(IMapWindowHost host) {
        if (guide is not { } shard || !OnGuideNetwork(shard))
            return;
        var s = GratisTheme.ChromeScale;
        var list = ImGui.GetWindowDrawList();
        var origin = ImGui.GetWindowPos();
        var color = ImGui.GetColorU32(GratisTheme.Crystal with { W = .95f });
        // The destination is only marked quietly: it is picked from the menu, not walked to.
        if (places.Context.MapId == shard.MapId && shard.World is { } destination)
            list.AddCircle(host.Renderer.WorldToScreen(destination, origin), 13 * s,
                ImGui.GetColorU32(GratisTheme.Crystal with { W = .55f }), 0, 1.5f * s);
        if (GuideCrystal?.World is not { } crystal)
            return;
        var target = host.Renderer.WorldToScreen(crystal, origin);
        if (guideStage == GuideStage.Walk && places.Context.Player is { } player) {
            var from = host.Renderer.WorldToScreen(player, origin);
            var along = target - from;
            var length = along.Length();
            if (length > 1) {
                var direction = along / length;
                float dash = 9 * s, gap = 6 * s;
                // The dashes drift toward the aetheryte so the line reads as a direction, not just a link.
                var drift = (float)(host.Now * 14 * s) % (dash + gap);
                for (var at = -drift; at < length; at += dash + gap) {
                    var a = MathF.Max(at, 0);
                    var b = MathF.Min(at + dash, length);
                    if (b > a)
                        list.AddLine(from + direction * a, from + direction * b, color, 2.5f * s);
                }
            }
        }
        var pulse = .5f + .5f * MathF.Sin((float)host.Now * 4);
        list.AddCircle(target, (12 + 5 * pulse) * s, color, 0, 2.5f * s);
    }

    private Vector2 GuidePanelSize(float maxWidth) {
        var s = GratisTheme.ChromeScale;
        var width = MathF.Min(TeleportCardWidth * s, maxWidth);
        var context = MapDrawContext.Current;
        float title, note;
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push())
            title = ImGui.CalcTextSize(DestinationName, false, TitleWrap(width, s)).Y;
        using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push())
            note = ImGui.CalcTextSize(GuideLine, false, width - 24 * s).Y;
        return new(width, MathF.Ceiling(24 * s + MathF.Max(title, CloseSize * s) + 4 * s + note));
    }

    // Same card language as the teleport card: crystal, destination name, one instruction line and a close button.
    private void DrawGuidePanel(IMapWindowHost host) {
        var open = guide != null;
        var alpha = UiMotion.Visibility(ImGui.GetID("##travel-progress"), open);
        if (!open && alpha <= .001f)
            return;
        var s = GratisTheme.ChromeScale;
        var (min, max) = ChromeLayout.SafeBounds();
        var size = GuidePanelSize(max.X - min.X);
        var bounds = ChromeLayout.Place("travel-progress", size, host.Config.TravelCardAnchor);
        if (bounds == Vector4.Zero)
            return;
        Panel("##travel-progress", ChromeLayout.Position(bounds), size, () => {
            var context = MapDrawContext.Current;
            var list = ImGui.GetWindowDrawList();
            var start = ImGui.GetCursorScreenPos();
            var width = ImGui.GetContentRegionAvail().X;
            using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
                var crystal = start + new Vector2(5, ImGui.GetTextLineHeight() / 2) * s;
                list.AddQuad(crystal - new Vector2(0, 6) * s, crystal + new Vector2(4, 0) * s,
                    crystal + new Vector2(0, 6) * s, crystal - new Vector2(4, 0) * s,
                    ImGui.GetColorU32(GratisTheme.Crystal), s);
                ImGui.SetCursorScreenPos(start + new Vector2(18 * s, 0));
                ImGui.PushTextWrapPos(ImGui.GetCursorPos().X + TitleWrap(width + 24 * s, s));
                ImGui.TextColored(GratisTheme.Primary, DestinationName);
                ImGui.PopTextWrapPos();
            }
            var titleBottom = ImGui.GetCursorScreenPos().Y;
            ImGui.SetCursorScreenPos(start + new Vector2(width - CloseSize * s, 0));
            if (ChromeControls.IconButton("##guide-cancel", GratisIcons.X, "Cancel", new Vector2(CloseSize * s))) {
                provider.Abort();
                ClearGuide();
                Message = "Guide cancelled.";
            }
            CancelButtonCenter = (ImGui.GetItemRectMin() + ImGui.GetItemRectMax()) / 2;
            ImGui.SetCursorScreenPos(new(start.X, MathF.Max(titleBottom, start.Y + CloseSize * s) + 4 * s));
            using (context.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push()) {
                ImGui.PushTextWrapPos(ImGui.GetCursorPos().X + width);
                ImGui.TextColored(GratisTheme.Primary, GuideLine);
                ImGui.PopTextWrapPos();
            }
        }, interactive: open);
    }
}
