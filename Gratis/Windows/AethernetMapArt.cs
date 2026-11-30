using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Gratis.Extensions;
using Gratis.Rendering;
using SheetAetheryte = Lumina.Excel.Sheets.Aetheryte;
using SheetMap = Lumina.Excel.Sheets.Map;

namespace Gratis.Windows;

/// <summary>
/// The game side of the aethernet window's map pane: the sheet row and the texture of a map by its id. Read on the draw
/// thread only. A map that cannot be found, or whose texture fails to load, is reported as unavailable and never retried
/// every frame.
/// The map is shown in the user's map colour style: the pixels go through the main map renderer's own recolour cache
/// (<c>MapColourTextureCache</c>, which also builds it off the draw thread and rebuilds on a settings change), with the
/// same source key and the current settings, so the pane and the main map never differ and share the work.
/// </summary>
/// <remarks>
/// Background layer. Some maps are drawn as a background layer multiplied by the foreground (the main map does this
/// with <c>AgentMap.SelectedMapBgPath</c>). Nothing in the Map sheet says whether an arbitrary map row has one, and the
/// layer's name is not derivable from the row, so it is only known for the map the game has open in its own map agent.
/// For that map the pane blends both layers with the main renderer's own routine, off the draw thread, and reports
/// Loading until the result is uploaded. For any other map the pane shows the foreground alone: a map that really has a
/// background layer will look flatter there than on the main map. That is a known limit, not a guess at a path.
/// </remarks>
public sealed unsafe class AethernetMapArt : IAethernetMapSource, IDisposable {
    private sealed class Blend {
        public Task<MapLayerPixels?>? Work;
        public IDalamudTextureWrap? Texture;
        public bool Failed;
    }

    private readonly Dictionary<uint, (AethernetMapInfo? Info, string Path)> maps = [];
    private readonly Dictionary<uint, bool> main = [];
    private readonly HashSet<uint> failed = [];
    // Blended maps by "background|foreground" so a result, or a failure, is made once.
    private readonly Dictionary<string, Blend> blends = [];

    public AethernetMapInfo? Info(uint mapId) => Row(mapId).Info;

    public AethernetMapState Texture(uint mapId, out DrawTexture texture) {
        texture = default;
        var path = Row(mapId).Path;
        if (path.Length == 0 || failed.Contains(mapId))
            return AethernetMapState.Unavailable;
        try {
            IDalamudTextureWrap? original;
            string source;
            Func<Gratis.MapRenderer.MapColourPixels> load;
            AethernetMapState state;
            if (OpenInAgent(mapId, ref path) is { Length: > 0 } background) {
                var foreground = path;
                state = Blended(background, foreground, out original);
                source = background + "|" + foreground;
                load = () => Gratis.MapRenderer.MapRenderer.LoadMapPixels(foreground, background);
            }
            else {
                var file = path;
                var shared = Service.TextureProvider.GetFromGame(file);
                original = null;
                state = AethernetMapState.Loading;
                if (shared.TryGetWrap(out var wrap, out var error)) {
                    original = wrap;
                    state = AethernetMapState.Ready;
                }
                else if (error is not null)
                    state = AethernetMapState.Unavailable;
                source = file;
                load = () => Gratis.MapRenderer.MapRenderer.LoadMapPixels(file);
            }
            if (state == AethernetMapState.Ready && (original is null || original.Handle == default || original.Width < 16
                || original.Height < 16))
                state = AethernetMapState.Unavailable;
            if (state != AethernetMapState.Ready) {
                if (state == AethernetMapState.Unavailable)
                    failed.Add(mapId);
                return state;
            }
            // The map wears the same colour style as the main map: the main renderer's own recolour cache, with the
            // current settings. It recolours off the draw thread; until then the map is loading (never the original
            // colours flashing up), and a settings change rebuilds it.
            var shown = original!;
            if (System.MapRenderer?.MapColours is { } colours) {
                var coloured = Gratis.MapRenderer.MapRenderer.ColourFor(colours, source, original!, load, out var pending);
                if (pending)
                    return AethernetMapState.Loading;
                shown = coloured ?? original!;
            }
            texture = new DrawTexture(shown.Handle, shown.Size);
            return AethernetMapState.Ready;
        }
        catch (Exception exception) {
            Service.Log.Warning(exception, "Aethernet map texture {Path} failed", path);
        }
        failed.Add(mapId);
        return AethernetMapState.Unavailable;
    }

    // The background layer's path when the game's own map agent has this map open with one (then <paramref name="path"/>
    // becomes the agent's foreground path, as the main renderer reads it); empty when this map is not known to have one.
    private static string OpenInAgent(uint mapId, ref string path) {
        var agent = AgentMap.Instance();
        if (agent == null || agent->SelectedMapId != mapId || agent->SelectedMapBgPath.Length == 0
            || agent->SelectedMapPath.Length == 0)
            return "";
        path = $"{agent->SelectedMapPath.ToString()}.tex";
        return $"{agent->SelectedMapBgPath.ToString()}.tex";
    }

    // The blended layers as an uploaded texture (the recolour's "original", as for the main map).
    private AethernetMapState Blended(string background, string foreground, out IDalamudTextureWrap? texture) {
        texture = null;
        var key = background + "|" + foreground;
        if (!blends.TryGetValue(key, out var blend)) {
            blends[key] = blend = new Blend();
            // Two textures are read and multiplied: tens of milliseconds, so not on the draw thread.
            blend.Work = Task.Run(() => Gratis.MapRenderer.MapRenderer.BlendPixels(background, foreground));
        }
        if (blend.Work is { IsCompleted: true } finished) {
            blend.Work = null;
            if (finished.IsCompletedSuccessfully && finished.Result is { } pixels) {
                try {
                    blend.Texture = Service.TextureProvider.CreateFromRaw(
                        RawImageSpecification.Rgba32(pixels.Width, pixels.Height), pixels.Rgba);
                }
                catch (Exception error) { Service.Log.Warning(error, "Failed to upload aethernet map texture"); }
            }
            blend.Failed = blend.Texture is null;
        }
        texture = blend.Texture;
        if (texture is not null)
            return AethernetMapState.Ready;
        return blend.Failed ? AethernetMapState.Unavailable : AethernetMapState.Loading;
    }

    // ---- usual markers ---------------------------------------------------------------------------------------------

    private sealed record PlaceSet(UsualMarker[] Markers, string[] Names);
    private readonly Dictionary<uint, PlaceSet> placeSets = [];

    /// <summary>
    /// The map's own markers (shops, guilds, services...) from the Map marker sheet, the rows the game builds its map
    /// list from, built once per map. The aethernet and aetheryte ones are left out: the pane draws those itself. For
    /// the player's own map the live ones are added: quest objectives, the flag and the player.
    /// </summary>
    public void UsualMarkers(uint mapId, List<UsualMarker> into) {
        if (Row(mapId).Info is not { } info)
            return;
        into.AddRange(Places(mapId).Markers);
        var agent = AgentMap.Instance();
        if (agent == null || agent->CurrentMapId != mapId)
            return;
        var events = agent->EventMarkers.AsSpan();
        for (var i = 0; i < events.Length; i++) {
            ref readonly var marker = ref events[i];
            if (marker.IconId is 0 or 60493 || (marker.Flags & 1) == 1
                || !EventMarkerScope.Shows(marker.ObjectiveId, marker.MapId, mapId))
                continue;
            if (AethernetMapLayout.Uv(marker.Position.AsMapVector(), info) is { } uv)
                into.Add(new(uv, marker.IconId, UsualKind.Quest, Key: i,
                    Objective: marker.ObjectiveId != 0 && MarkerRelevance.IsActive(marker.ObjectiveId)));
        }
        if (agent->FlagMarkerCount != 0 && agent->FlagMapMarkers[0].TerritoryId == agent->CurrentTerritoryId) {
            ref var flag = ref agent->FlagMapMarkers[0];
            if (AethernetMapLayout.Uv(new Vector2(flag.XFloat, flag.YFloat), info) is { } uv)
                into.Add(new(uv, flag.MapMarker.IconId, UsualKind.Flag));
        }
        if (Service.ObjectTable.LocalPlayer is { } player
            && AethernetMapLayout.Uv(new Vector2(player.Position.X, player.Position.Z), info) is { } at)
            into.Add(new(at, 0, UsualKind.Player, Heading: -player.Rotation + MathF.PI / 2));
    }

    public string UsualName(uint mapId, UsualMarker marker) {
        switch (marker.Kind) {
            case UsualKind.Place:
                var names = Places(mapId).Names;
                return marker.Key >= 0 && marker.Key < names.Length ? names[marker.Key] : "";
            case UsualKind.Quest:
                var agent = AgentMap.Instance();
                if (agent == null)
                    return "";
                var events = agent->EventMarkers.AsSpan();
                var text = marker.Key >= 0 && marker.Key < events.Length
                    ? MapMarkerDataExtensions.GetMarkerPrimaryText(events[marker.Key]) : "";
                return text.Length > 0 ? text : "Quest";
            case UsualKind.Flag:
                return "Flag";
            default:
                return "You";
        }
    }

    private PlaceSet Places(uint mapId) {
        if (placeSets.TryGetValue(mapId, out var known))
            return known;
        var markers = new List<UsualMarker>();
        var names = new List<string>();
        try {
            if (Service.DataManager.GetExcelSheet<SheetMap>().GetRowOrDefault(mapId) is { MapMarkerRange: not 0 } map
                && Service.DataManager.GetSubrowExcelSheet<Lumina.Excel.Sheets.MapMarker>()
                    .GetRowOrDefault(map.MapMarkerRange) is { } rows)
                foreach (var row in rows) {
                    // Rows are in texture pixels (2048 across); 3 and 4 are aetherytes and aethernet shards.
                    if (row.Icon == 0 || row.DataType is 3 or 4)
                        continue;
                    var family = row.DataType switch { 1 => MarkerIconFamily.Exit, 2 => MarkerIconFamily.Duty, _ => MarkerIconFamily.Auto };
                    var probe = new Gratis.Classes.MarkerInfo { Position = default, Offset = default, Scale = 1, IconId = row.Icon, IconFamily = family };
                    var kind = MarkerIcon.Family(probe);
                    if (kind is MarkerIconFamily.Aetheryte or MarkerIconFamily.Aethernet)
                        continue;
                    var name = row.PlaceNameSubtext.ValueNullable?.Name.ExtractText() ?? "";
                    if (name.Length == 0 && kind is not (MarkerIconFamily.Auto or MarkerIconFamily.Neutral))
                        name = MarkerIcon.Name(kind);
                    markers.Add(new(new Vector2(row.X, row.Y) / 2048f, row.Icon, UsualKind.Place, family, names.Count));
                    names.Add(name);
                }
        }
        catch (Exception exception) {
            Service.Log.Warning(exception, "Aethernet map markers for map {Map} failed", mapId);
        }
        return placeSets[mapId] = new PlaceSet(markers.ToArray(), names.ToArray());
    }

    public bool IsMainAetheryte(uint aetheryteId) {
        if (main.TryGetValue(aetheryteId, out var known))
            return known;
        var row = Service.DataManager.GetExcelSheet<SheetAetheryte>().GetRowOrDefault(aetheryteId);
        return main[aetheryteId] = row is { IsAetheryte: true };
    }

    // A map's art is ui/map/<id>/<id without the slash>_m.tex, for example s1t1/00 is ui/map/s1t1/00/s1t100_m.tex.
    private (AethernetMapInfo? Info, string Path) Row(uint mapId) {
        if (maps.TryGetValue(mapId, out var known))
            return known;
        var entry = (Info: (AethernetMapInfo?)null, Path: "");
        if (mapId != 0 && Service.DataManager.GetExcelSheet<SheetMap>().GetRowOrDefault(mapId) is { SizeFactor: > 0 } map) {
            var id = map.Id.ExtractText();
            if (id.Length > 0) {
                entry.Info = new AethernetMapInfo(new Vector2(map.OffsetX, map.OffsetY), map.SizeFactor / 100f);
                entry.Path = $"ui/map/{id}/{id.Replace("/", "")}_m.tex";
            }
        }
        return maps[mapId] = entry;
    }

    public void Dispose() {
        foreach (var blend in blends.Values)
            blend.Texture?.Dispose();
        blends.Clear();
    }
}
