using System.Numerics;

namespace Gratis.Rendering;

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
        if (active == entry.DestinationId)
            return;
        if (RequestFor(entry) is { } request && frame.BeginSpotlight(request)) {
            active = entry.DestinationId;
            target = request.Target;
            return;
        }
        Release(frame, now);
    }

    public void Release(MapRendererFrame frame, double now) {
        if (active == 0)
            return;
        active = 0;
        if (frame.Spotlight.Active && frame.Spotlight.Request is { Source: SpotlightSource.Search } request
            && request.Target == target)
            frame.Spotlight.End(now, "aethernet: pointer left the row");
    }
}
