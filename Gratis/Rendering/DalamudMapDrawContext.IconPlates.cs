using System;
using System.Collections.Concurrent;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Lumina.Data.Files;

namespace Gratis.Rendering;

internal sealed partial class DalamudMapDrawContext {
    // Icon id -> whether its art has a soft plate. Each icon is read once, off the draw thread, from the game files on
    // the CPU (no texture readback), so the first frames that show an icon may still draw its contour. Reads run one
    // at a time, so a first map open queues them instead of starting a burst of file reads, and unloading cancels the
    // rest. The result is kept for the session: an icon a mod swaps mid-session is checked again after a reload.
    private readonly ConcurrentDictionary<uint, bool> iconPlates = new();
    private readonly SemaphoreSlim iconPlateReads = new(1, 1);
    private readonly CancellationTokenSource iconPlateCancel = new();

    public override bool IconPlated(uint id) {
        if (iconPlates.TryGetValue(id, out var plated))
            return plated;
        if (iconPlates.TryAdd(id, false) && !iconPlateCancel.IsCancellationRequested)
            _ = ReadPlatedAsync(id, iconPlateCancel.Token);
        return false;
    }

    private async Task ReadPlatedAsync(uint id, CancellationToken cancel) {
        try {
            await iconPlateReads.WaitAsync(cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException) { return; }
        catch (ObjectDisposedException) { return; }
        try {
            if (!cancel.IsCancellationRequested)
                iconPlates[id] = ReadPlated(id, cancel);
        }
        finally {
            if (!cancel.IsCancellationRequested)
                iconPlateReads.Release();
        }
    }

    private static bool ReadPlated(uint id, CancellationToken cancel) {
        try {
            if (!Service.TextureProvider.TryGetIconPath(new GameIconLookup(id), out var raw))
                return false;
            var path = Service.TextureSubstitutionProvider.GetSubstitutedPath(raw);
            var file = Path.IsPathRooted(path)
                ? Service.DataManager.GameData.GetFileFromDisk<TexFile>(path)
                : Service.DataManager.GetFile<TexFile>(path);
            return file is not null && IconBackdrop.Plated(file.ImageData);
        }
        catch (Exception error) {
            if (!cancel.IsCancellationRequested)
                Service.Log.Debug(error, $"[Gratis] Could not read icon {id} to check for a plate");
            return false;
        }
    }

    // Called from Dispose: no new reads start, queued ones give up, and the one in flight stops logging.
    private void CancelIconPlateReads() => iconPlateCancel.Cancel();
}
