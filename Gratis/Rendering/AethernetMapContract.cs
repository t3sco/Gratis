using System.Collections.Generic;
using System.Numerics;

namespace Gratis.Rendering;

// What the aethernet window's map pane needs from the game, kept out of Rendering so the pane stays preview-safe.
// The game side (Windows/AethernetMapArt) reads sheets and textures; tests and the preview supply fixtures.

/// <summary>How a map's world positions land on its texture: the sheet's offset and size factor (already divided by 100).</summary>
public readonly record struct AethernetMapInfo(Vector2 Offset, float SizeFactor);

public enum AethernetMapState { Loading, Ready, Unavailable }

public interface IAethernetMapSource {
    /// <summary>Sheet data for a map, or null when the map is unknown.</summary>
    AethernetMapInfo? Info(uint mapId);

    /// <summary>The map's texture. Loading while the game reads it, Unavailable when it cannot be shown; never throws.</summary>
    AethernetMapState Texture(uint mapId, out DrawTexture texture);

    /// <summary>True for a city's main aetheryte, false for an aethernet shard.</summary>
    bool IsMainAetheryte(uint aetheryteId);

    /// <summary>
    /// Appends the map's usual markers (what the main map shows for it: shops, guilds, services, and, for the player's own
    /// map only, quests, the flag and the player) to <paramref name="into"/>. Icons only, never text. Called every frame
    /// for the map shown, so it must not allocate once warm.
    /// </summary>
    void UsualMarkers(uint mapId, List<UsualMarker> into) { }

    /// <summary>The name a usual marker shows when it is pointed at (empty for none). Called on hover only.</summary>
    string UsualName(uint mapId, UsualMarker marker) => "";
}

public enum UsualKind : byte { Place, Quest, Flag, Player }

/// <summary>
/// One of the main map's markers placed on a map texture (uv 0 to 1). Family is the main map's own icon family when the game
/// states one (exits and duties), otherwise Auto; Key names it again for <see cref="IAethernetMapSource.UsualName"/>.
/// </summary>
public readonly record struct UsualMarker(Vector2 Uv, uint Icon, UsualKind Kind, MarkerIconFamily Family = MarkerIconFamily.Auto,
    int Key = 0, float Heading = 0, bool Objective = false);
