using System;

namespace Gratis.Rendering;

/// <summary>
/// Some game map icons carry a soft dark plate in their own art: the chocobo porter, the guild crests and several
/// service signs. The Gratis contour (four black copies of the icon, one pixel out) traces that plate and turns it
/// into a hard black box, so those icons are drawn without the contour. Plain icons have only antialiased edges
/// that are part transparent (about 1-15% of the pixels in the game's set); plated ones run 20-70%. Pure, so it is
/// tested offline.
/// </summary>
public static class IconBackdrop {
    /// <summary>The share of part-transparent pixels from which an icon counts as plated.</summary>
    public const float PlatedShare = .20f;

    /// <summary>Alpha values counted as part transparent: not empty, not solid.</summary>
    public const byte SoftMin = 21, SoftMax = 199;

    /// <summary>Whether a decoded icon (BGRA, 4 bytes a pixel) has a soft plate behind its symbol.</summary>
    public static bool Plated(ReadOnlySpan<byte> bgra) {
        var pixels = bgra.Length / 4;
        if (pixels == 0)
            return false;
        var soft = 0;
        for (var i = 3; i < pixels * 4; i += 4)
            if (bgra[i] is >= SoftMin and <= SoftMax)
                soft++;
        return soft >= pixels * PlatedShare;
    }
}
