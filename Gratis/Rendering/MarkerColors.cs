using System.Numerics;

namespace Gratis.Rendering;

public static class MarkerColors {
    public const string PriorityTip = "Quest, FATE and hunting-log gold, party accent, alliance colour and other special tints always win over these colours. Engaged enemies also have an outer ring. Applies in Gratis; player colours use dot markers.";

    public static bool IsCustomPath(string path) => path is
        "OtherPlayerMarkerColor" or "EnemyEngagedMarkerColor" or "EnemyIdleMarkerColor";

    // Only warn for near-invisible alpha, which is unreadable regardless of terrain hue.
    // Do not guess contrast from a swatch: actual terrain varies across each map.
    public static bool IsUnreadable(Vector4 color) => color.W <= .02f;

    // Priority: need gold > engaged/idle custom fallback. Player party/alliance colours
    // and explicit special tints win over other-player custom colour. Classic is unchanged.
    public static Vector4 Enemy(MapDrawingConfig config, bool needed, bool engaged) => needed
        ? GratisTheme.WarmAccent : !config.IsGratis ? new(1, 1, 1, .4f)
        : engaged ? config.EnemyEngagedMarkerColor : config.EnemyIdleMarkerColor;

    public static Vector4 Player(MapDrawingConfig config, MarkerIconFamily family, Vector4 tint) {
        if (family == MarkerIconFamily.Party) return config.AccentColor * tint;
        if (family == MarkerIconFamily.Alliance) return config.PartyMarkerColor * tint;
        if (!config.IsGratis || tint.X != 1 || tint.Y != 1 || tint.Z != 1) return tint;
        return config.OtherPlayerMarkerColor * tint;
    }
}
