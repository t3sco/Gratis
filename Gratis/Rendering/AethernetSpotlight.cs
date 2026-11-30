using System.Numerics;

namespace Gratis.Rendering;

/// <summary>
/// Lights the destination the aethernet window is pointing at on the Gratis map. A pan only: it never zooms and never
/// includes the player. It lets go of the view the moment the pointer leaves the row, so hovering a list leaves no
/// trace on the map.
/// </summary>
public sealed class AethernetSpotlight {
    private static readonly SpotlightOptions Options = new(Dim: .22f, Pulse: true, Seconds: 60, DistanceChip: false,
        GuideLine: false, MaxZoomMultiplier: 1);
    private uint active;
    private Vector2 target;
    public bool IsLit => active != 0;

    public static SpotlightRequest? RequestFor(AethernetEntry entry) => entry.World is { } world
        && float.IsFinite(world.X) && float.IsFinite(world.Y)
        ? new SpotlightRequest(world, entry.MapId, SpotlightSource.Search, IncludePlayer: false, Options: Options) : null;

    public void Show(MapRendererFrame frame, AethernetEntry? entry, double now) {
        if (entry is null) {
            Release(frame, now);
            return;
        }
        if (active == entry.AetheryteId)
            return;
        if (RequestFor(entry) is { } request && frame.BeginSpotlight(request)) {
            active = entry.AetheryteId;
            target = request.Target;
            return;
        }
        // Another map, no position or the style cannot spotlight: let go of the previous one instead of leaving it lit.
        Release(frame, now);
    }

    public void Release(MapRendererFrame frame, double now) {
        if (active == 0)
            return;
        active = 0;
        // Only end a spotlight this window began; a quest or search spotlight started since stays alone.
        if (frame.Spotlight.Active && frame.Spotlight.Request is { Source: SpotlightSource.Search } request
            && request.Target == target)
            frame.Spotlight.End(now, "aethernet: pointer left the row");
    }
}
