using System;
using System.Collections.Generic;
using System.Numerics;

namespace Gratis.Rendering;

internal readonly record struct TerrainSheet(string Id, Vector2 Offset, float Factor, uint Territory = 0) {
    internal string Path => string.IsNullOrEmpty(Id) ? "" : $"ui/map/{Id}/{Id.Replace("/", "")}_m.tex";
    internal bool Matches(Vector2 offset, float factor) => Factor > 0 && float.IsFinite(factor)
        && MathF.Abs(factor - Factor) <= .0001f && offset == Offset;
}

internal readonly record struct TerrainPaths(string Foreground, string Background, bool Recovered = false) {
    internal string LayerSource(string previous) =>
        previous.Length == Background.Length + 1 + Foreground.Length && previous[Background.Length] == '|'
            && previous.StartsWith(Background, StringComparison.Ordinal) && previous.EndsWith(Foreground, StringComparison.Ordinal)
            ? previous : Background + "|" + Foreground;
}

internal sealed class MapTerrain(Func<uint, TerrainSheet> lookup) {
    private uint mapId;
    private TerrainSheet sheet, priorSheet;
    private string expected = "", previous = "", confirmed = "";
    private (uint Map, string Path, TerrainSheet Transform) lastDirect;
    private readonly Dictionary<uint, (string Path, TerrainSheet Transform)> variants = [];

    internal TerrainSheet ForMap(uint map) {
        if (map == 0)
            return default;
        if (mapId != map) {
            previous = expected;
            priorSheet = sheet;
            mapId = map;
            sheet = lookup(map);
            expected = sheet.Path;
        }
        return sheet;
    }

    internal TerrainPaths Resolve(uint map, string foreground, string background, bool gratis,
        Vector2 offset, float factor) {
        if (!gratis)
            return new(foreground, background);
        if (map == 0)
            return new("", "");
        ForMap(map);
        var canonical = expected.Length > 0 && foreground.Equals(expected, StringComparison.OrdinalIgnoreCase);
        if (sheet.Factor > 0 && !sheet.Matches(offset, factor)) {
            var sameTransform = lastDirect.Transform.Matches(offset, factor);
            var samePath = foreground.Equals(lastDirect.Path, StringComparison.OrdinalIgnoreCase);
            var returning = variants.TryGetValue(map, out var variant)
                && foreground.Equals(variant.Path, StringComparison.OrdinalIgnoreCase);
            if ((canonical || samePath || returning) && (priorSheet.Matches(offset, factor) || sameTransform)
                && !(returning && variant.Transform.Matches(offset, factor))
                && !(samePath && sameTransform && lastDirect.Map == map))
                return new("", "");
        }
        if (canonical) {
            confirmed = expected;
        } else if (foreground.Length == 0 || expected.Length > 0
            && (foreground.Equals(previous, StringComparison.OrdinalIgnoreCase)
                || foreground.Equals(confirmed, StringComparison.OrdinalIgnoreCase))) {
            if (expected.Length == 0 || !sheet.Matches(offset, factor))
                return new("", "");
            return new(expected, "", true);
        }
        lastDirect = (map, foreground, new("", offset, factor));
        if (!canonical && sheet.Factor > 0)
            variants[map] = (foreground, lastDirect.Transform);
        return new(foreground, background);
    }

    public static bool UseForeground(bool layered, bool blendReady, bool gratis) => !layered || gratis && !blendReady;

    public static bool Ready(DrawTexture image) => image.Handle != default
        && float.IsFinite(image.Size.X) && float.IsFinite(image.Size.Y) && image.Size.X >= 16 && image.Size.Y >= 16;

    public static DrawTexture Display(DrawTexture original, DrawTexture colour, bool pending, bool gratis) {
        if (!gratis)
            return pending ? default : colour.Handle != default ? colour : original;
        if (!Ready(original))
            return default;
        return Ready(colour) ? colour with { Size = original.Size } : original;
    }
}
