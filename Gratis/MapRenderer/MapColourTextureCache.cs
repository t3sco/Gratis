using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Plugin.Services;
using Gratis.Rendering;

namespace Gratis.MapRenderer;

internal sealed record MapColourPixels(int Width, int Height, byte[] Rgba);

internal readonly record struct MapColourPaths(string Foreground, string? Background = null);

internal sealed class MapColourTextureCache : IDisposable {
    private const int Capacity = 8;
    private const long ByteLimit = 256L * 1024 * 1024;
    private const int PreparedByteLimit = 64 * 1024 * 1024;
    private readonly object gate = new();
    private readonly record struct Key(string Source, ImTextureID TextureId, MapColourParameters Parameters);
    private readonly Dictionary<Key, Entry> entries = [];
    private readonly HashSet<Task<MapColourPixels>> retired = [];
    private (Entry? Entry, MapLayerPixels? Pixels) prepared;
    private MapColourParameters parameters = MapColourParameters.Identity;
    private long sequence;
    private bool disposed, failureLogged;
    private long entriesCreated, texturesBuilt;

    private sealed class Entry {
        public MapColourPaths? Load;
        public required MapColourParameters Parameters;
        public readonly CancellationTokenSource Cancellation = new();
        public Task<MapColourPixels>? Work;
        public IDalamudTextureWrap? Texture;
        public long Used, Bytes;
        public bool Failed;
    }

    public MapColourTextureCache() => Service.Framework.Update += Update;

    public IDalamudTextureWrap? Get(string source, ImTextureID textureId, MapColourParameters requested,
        MapColourPaths load, out bool pending, MapLayerPixels? pixels = null) {
        pending = false;
        lock (gate) {
            if (disposed)
                return null;
            if (parameters != requested) {
                Clear();
                parameters = requested;
            }
            if (requested.IsIdentity)
                return null;
            if (textureId == default)
                return Held(source, null);
            var key = new Key(source, textureId, requested);
            if (!entries.TryGetValue(key, out var entry)) {
                entry = new Entry { Load = load, Parameters = requested };
                entries.Add(key, entry);
                if (pixels is not null && pixels.Rgba.LongLength <= PreparedByteLimit)
                    prepared = (entry, pixels);
                entriesCreated++;
            }
            entry.Used = ++sequence;
            var texture = entry.Texture ?? Held(source, entry);
            pending = texture is null && !entry.Failed;
            return texture;
        }
    }

    private IDalamudTextureWrap? Held(string source, Entry? except) {
        Entry? best = null;
        foreach (var pair in entries)
            if (pair.Key.Source == source && pair.Value != except && pair.Value.Texture is not null
                && (best is null || pair.Value.Used > best.Used))
                best = pair.Value;
        if (best is null)
            return null;
        best.Used = Math.Max(best.Used, sequence);
        return best.Texture;
    }

    private void Update(IFramework framework) {
        lock (gate) {
            if (disposed)
                return;
            var snapshot = prepared;
            prepared = default;
            var active = entries.Count > Capacity;
            foreach (var entry in entries.Values)
                active |= entry.Work is not null || entry.Load is not null && !entry.Failed;
            if (!active && retired.Count == 0 && TextureBytes() <= ByteLimit)
                return;
            retired.RemoveWhere(static task => {
                if (!task.IsCompleted)
                    return false;
                _ = task.Exception;
                return true;
            });
            foreach (var entry in entries.Values) {
                if (entry.Work is not { IsCompleted: true } work)
                    continue;
                entry.Work = null;
                try {
                    var pixels = work.GetAwaiter().GetResult();
                    entry.Bytes = checked((long)pixels.Width * pixels.Height * 4);
                    if (entry.Bytes > ByteLimit)
                        throw new InvalidOperationException("Map exceeds the colour cache byte limit.");
                    var texture = Service.TextureProvider.CreateFromRaw(RawImageSpecification.Rgba32(pixels.Width,
                        pixels.Height),
                        pixels.Rgba);
                    entry.Texture?.Dispose();
                    entry.Texture = texture;
                    texturesBuilt++;
                }
                catch (OperationCanceledException) { entry.Failed = true; }
                catch (Exception exception) {
                    entry.Failed = true;
                    entry.Texture?.Dispose();
                    entry.Texture = null;
                    if (!failureLogged) {
                        Service.Log.Warning(exception, "[Map Colour] Recolour failed; using original artwork.");
                        failureLogged = true;
                    }
                }
            }
            while (entries.Count > Capacity || TextureBytes() > ByteLimit) {
                var oldest = default(Key);
                var used = long.MaxValue;
                var found = false;
                foreach (var pair in entries)
                    if (!found || pair.Value.Used < used) {
                        oldest = pair.Key;
                        used = pair.Value.Used;
                        found = true;
                    }
                Remove(oldest);
            }

            var available = 2 - retired.Count;
            if (available <= 0)
                return;
            Entry? first = null, second = null;
            foreach (var entry in entries.Values) {
                if (entry.Work is not null) {
                    if (--available == 0)
                        return;
                    continue;
                }
                if (entry.Load is null || entry.Failed)
                    continue;
                if (first is null || entry.Used > first.Used) {
                    second = first;
                    first = entry;
                }
                else if (second is null || entry.Used > second.Used)
                    second = entry;
            }
            if (first is not null)
                Start(first, snapshot.Entry == first ? snapshot.Pixels : null);
            if (available > 1 && second is not null)
                Start(second, snapshot.Entry == second ? snapshot.Pixels : null);
        }
    }

    private static void Start(Entry entry, MapLayerPixels? pixels) {
        var token = entry.Cancellation.Token;
        var paths = entry.Load!.Value;
        entry.Load = null;
        entry.Work = Task.Run(() => {
            token.ThrowIfCancellationRequested();
            var input = MapRenderer.LoadMapPixels(paths, pixels);
            token.ThrowIfCancellationRequested();
            return input with {
                Rgba = MapColour.Apply(input.Rgba, entry.Parameters, cancellationToken: token)
            };
        }, token);
    }

    public string Diagnostics() {
        lock (gate)
            return $"colourCache entries={entries.Count} texMB={TextureBytes() / 1048576} retired={retired.Count} "
                + $"created={entriesCreated} built={texturesBuilt}";
    }

    private long TextureBytes() {
        long bytes = 0;
        foreach (var entry in entries.Values)
            if (entry.Texture is not null) bytes += entry.Bytes;
        return bytes;
    }

    private void Remove(Key key) {
        var entry = entries[key];
        if (prepared.Entry == entry)
            prepared = default;
        entry.Cancellation.Cancel();
        entry.Cancellation.Dispose();
        if (entry.Work is { } work)
            retired.Add(work);
        entry.Texture?.Dispose();
        entries.Remove(key);
    }

    private void Clear() {
        foreach (var key in entries.Keys.ToArray())
            Remove(key);
    }

    public void Dispose() {
        Service.Framework.Update -= Update;
        lock (gate) {
            disposed = true;
            Clear();
            foreach (var work in retired)
                _ = work.ContinueWith(t => { _ = t.Exception; }, TaskScheduler.Default);
            retired.Clear();
        }
    }
}
