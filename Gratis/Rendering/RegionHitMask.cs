using System;
using System.Collections;
using System.Numerics;

namespace Gratis.Rendering;

internal sealed class RegionHitMask(int width, int height, BitArray pixels) {
    private const int MinimumAlpha = 16;

    public static RegionHitMask? FromRgba(int width, int height, ReadOnlySpan<byte> rgba) {
        if (width <= 0 || height <= 0 || (long)width * height * 4 > rgba.Length)
            return null;
        var bits = new BitArray(width * height);
        for (var i = 0; i < bits.Length; i++)
            bits[i] = rgba[i * 4 + 3] >= MinimumAlpha;
        return new(width, height, bits);
    }

    public bool Contains(Vector2 uv) {
        if (!(uv.X >= 0 && uv.X < 1 && uv.Y >= 0 && uv.Y < 1))
            return false;
        return pixels[(int)(uv.Y * height) * width + (int)(uv.X * width)];
    }
}
