using System;
using System.Threading.Tasks;

namespace Gratis.Rendering;

internal sealed record MapLayerPixels(int Width, int Height, byte[] Rgba);

internal static class MapLayerBlend {
    private static bool Valid(MapLayerPixels layer) => layer.Width > 0 && layer.Height > 0
        && (long)layer.Width * layer.Height * 4 == layer.Rgba.LongLength;

    public static MapLayerPixels? BlendOrForeground(MapLayerPixels background, MapLayerPixels foreground) {
        if (!Valid(foreground))
            return null;
        if (!Valid(background) || background.Width != foreground.Width || background.Height != foreground.Height)
            return foreground;
        var pixels = (byte[])background.Rgba.Clone();
        const int rowsPerBatch = 4;
        var stride = background.Width * 4;
        var batches = (background.Height + rowsPerBatch - 1) / rowsPerBatch;
        Parallel.For(0, batches, batch => {
            var first = batch * rowsPerBatch;
            var end = Math.Min(first + rowsPerBatch, background.Height);
            MultiplyRgb(pixels, foreground.Rgba, first * stride, end * stride);
        });
        return new(background.Width, background.Height, pixels);
    }

    internal static void MultiplyRgb(byte[] bg, byte[] fg, int start, int end) {
        for (var i = start; i < end; i += 4) {
            bg[i] = (byte)(bg[i] * fg[i] / 255);
            bg[i + 1] = (byte)(bg[i + 1] * fg[i + 1] / 255);
            bg[i + 2] = (byte)(bg[i + 2] * fg[i + 2] / 255);
        }
    }
}
