using System;
using System.Collections.Generic;
using System.IO;
using System.Numerics;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Data.Files;

namespace Gratis.Rendering;

internal sealed partial class DalamudMapDrawContext {
    private readonly Dictionary<string, Task<RegionHitMask?>> regionMasks = new(StringComparer.OrdinalIgnoreCase);
    private readonly SemaphoreSlim regionMaskReads = new(1);
    private CancellationTokenSource regionMaskCancel = new();
    private uint regionMaskMap;

    internal override RegionPixel GetRegionPixel(uint id, Vector2 uv) {
        if (RegionIconPath(id) is not { } raw)
            return RegionPixel.Unavailable;
        uint map;
        unsafe { map = AgentMap.Instance()->SelectedMapId; }
        if (map != regionMaskMap) {
            regionMaskCancel.Cancel();
            regionMaskCancel.Dispose();
            regionMaskCancel = new();
            regionMasks.Clear();
            regionMaskMap = map;
        }
        var path = Service.TextureSubstitutionProvider.GetSubstitutedPath(raw);
        if (!regionMasks.TryGetValue(path, out var read)) {
            var token = regionMaskCancel.Token;
            regionMasks[path] = read = Task.Run(async () => {
                await regionMaskReads.WaitAsync(token).ConfigureAwait(false);
                try { return ReadRegionMask(path, token); }
                finally { regionMaskReads.Release(); }
            }, token);
        }
        if (!read.IsCompleted)
            return RegionPixel.Loading;
        if (!read.IsCompletedSuccessfully || read.Result is not { } mask)
            return RegionPixel.Unavailable;
        return mask.Contains(uv) ? RegionPixel.Visible : RegionPixel.Transparent;
    }

    private static RegionHitMask? ReadRegionMask(string path, CancellationToken token) {
        try {
            if (token.IsCancellationRequested || !path.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
                return null;
            var file = Path.IsPathRooted(path)
                ? Service.DataManager.GameData.GetFileFromDisk<TexFile>(path)
                : Service.DataManager.GetFile<TexFile>(path);
            return file is not null && !token.IsCancellationRequested
                ? RegionHitMask.FromRgba(file.Header.Width, file.Header.Height, file.GetRgbaImageData()) : null;
        }
        catch (Exception error) {
            if (!token.IsCancellationRequested)
                Service.Log.Debug(error, $"[Gratis] Could not read region artwork {path}");
            return null;
        }
    }
}
