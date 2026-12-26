using System.Collections.Generic;
using System.Numerics;

namespace Gratis.Rendering;


public readonly record struct AethernetMapInfo(Vector2 Offset, float SizeFactor);

public enum AethernetMapState { Loading, Ready, Unavailable }

public interface IAethernetMapSource {
    AethernetMapInfo? Info(uint mapId);

    AethernetMapState Texture(uint mapId, out DrawTexture texture);

    bool IsMainAetheryte(uint aetheryteId);

    void UsualMarkers(uint mapId, List<UsualMarker> into) { }

    string UsualName(uint mapId, UsualMarker marker) => "";
}

public enum UsualKind : byte { Place, Quest, Flag, Player }

public readonly record struct UsualMarker(Vector2 Uv, uint Icon, UsualKind Kind, MarkerIconFamily Family = MarkerIconFamily.Auto,
    int Key = 0, float Heading = 0, bool Objective = false, float Radius = 0, bool HasQuestObjective = false);
