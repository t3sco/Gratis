using System;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Utility;
using Gratis.Rendering;

namespace Gratis.MapRenderer;

public unsafe partial class MapRenderer {
    private readonly MapColourTextureCache mapColours = new();

    internal MapColourTextureCache MapColours => mapColours;

    public string MemoryDiagnostics() {
        var info = GC.GetGCMemoryInfo();
        using var process = global::System.Diagnostics.Process.GetCurrentProcess();
        return $"memory privateMB={process.PrivateMemorySize64 / 1048576} workingMB={process.WorkingSet64 / 1048576} "
            + $"managedMB={GC.GetTotalMemory(false) / 1048576} heapMB={info.HeapSizeBytes / 1048576} "
            + $"gcCommittedMB={info.TotalCommittedBytes / 1048576} gcFragmentedMB={info.FragmentedBytes / 1048576} "
            + $"gc0/1/2={GC.CollectionCount(0)}/{GC.CollectionCount(1)}/{GC.CollectionCount(2)} " + mapColours.Diagnostics();
    }

    private void DrawColouredMapImage(IDalamudTextureWrap original, string source, MapColourPaths load,
        MapLayerPixels? prepared = null) {
        var coloured = ColourFor(mapColours, source, original, load, out var pending, prepared);
        var tint = coloured is null ? default : new DrawTexture(coloured.Handle, coloured.Size);
        var image = MapTerrain.Display(new(original.Handle, original.Size), tint, pending, System.SystemConfig.IsGratis);
        terrainTrace.Display(original.Size, image, tint, pending);
        if (image.Handle != default)
            frame.DrawMapImage(image);
    }

    internal static IDalamudTextureWrap? ColourFor(MapColourTextureCache cache, string source, IDalamudTextureWrap original,
        MapColourPaths load, out bool pending, MapLayerPixels? prepared = null) {
        var settings = System.SystemConfig.MapColour ??= new MapColourSettings();
        return cache.Get(source, original.Handle, settings.Parameters, load, out pending, prepared);
    }

    internal static MapColourPixels LoadMapPixels(MapColourPaths paths, MapLayerPixels? prepared) {
        if (prepared is not null && paths.Background is { } background
            && Service.TextureSubstitutionProvider.GetSubstitutedPath(paths.Foreground) == paths.Foreground
            && Service.TextureSubstitutionProvider.GetSubstitutedPath(background) == background)
            return new(prepared.Width, prepared.Height, prepared.Rgba);
        return LoadMapPixels(paths.Foreground, paths.Background);
    }

    internal static MapColourPixels LoadMapPixels(string foregroundPath, string? backgroundPath = null) {
        var foreground = GetTexFile(foregroundPath)
            ?? throw new InvalidOperationException($"Cannot load map {foregroundPath}");
        var fg = foreground.GetRgbaImageData();
        if (backgroundPath is null)
            return new MapColourPixels(foreground.Header.Width, foreground.Header.Height, fg);
        var background = GetTexFile(backgroundPath)
            ?? throw new InvalidOperationException($"Cannot load map {backgroundPath}");
        var bg = background.GetRgbaImageData();
        if (background.Header.Width != foreground.Header.Width || background.Header.Height != foreground.Header.Height)
            throw new InvalidOperationException("Map layer dimensions differ.");
        MapLayerBlend.MultiplyRgb(bg, fg, 0, bg.Length);
        return new MapColourPixels(background.Header.Width, background.Header.Height, bg);
    }
}
