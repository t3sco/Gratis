using System.Numerics;

namespace Gratis.Rendering;

public static class MarkerColors {
    public const string PriorityTip = "Party and alliance colours and special tints like quest, FATE and hunting-log gold "
        + "take priority. Engaged enemies also have an outer ring. In Gratis, player colours apply to dot markers.";

    public static bool IsCustomPath(string path) => path is
        "OtherPlayerMarkerColor" or "PartyMemberMarkerColor" or "EnemyEngagedMarkerColor" or "EnemyIdleMarkerColor";

    public static bool IsUnreadable(Vector4 color) => color.W <= .02f;

    public static Vector4 Enemy(MapDrawingConfig config, bool needed, bool engaged, HuntRank huntRank = HuntRank.None) {
        if (needed) return GratisTheme.WarmAccent;
        if (!config.IsGratis) return new(1, 1, 1, .4f);
        var normal = engaged ? config.EnemyEngagedMarkerColor : config.EnemyIdleMarkerColor;
        if (!config.UseHuntRankMarkerColors) return normal;
        return huntRank switch {
            HuntRank.A => new(config.HuntRankAMarkerColor, normal.W),
            HuntRank.B => new(config.HuntRankBMarkerColor, normal.W),
            HuntRank.S => new(config.HuntRankSMarkerColor, normal.W),
            HuntRank.SS => new(config.HuntRankSSMarkerColor, normal.W),
            _ => normal,
        };
    }

    public static Vector4 Player(MapDrawingConfig config, MarkerIconFamily family, Vector4 tint) {
        if (family == MarkerIconFamily.Party)
            return (config.IsGratis && config.UsePartyMemberMarkerColor
                ? config.PartyMemberMarkerColor : config.AccentColor) * tint;
        if (family == MarkerIconFamily.Alliance) return config.PartyMarkerColor * tint;
        if (!config.IsGratis || tint.X != 1 || tint.Y != 1 || tint.Z != 1) return tint;
        return config.OtherPlayerMarkerColor * tint;
    }
}
