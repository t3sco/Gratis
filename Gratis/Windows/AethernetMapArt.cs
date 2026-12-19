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

public sealed unsafe class AethernetMapArt : IAethernetMapSource, IDisposable {
    private sealed class Blend {
        public Task<MapLayerPixels?>? Work;
        public IDalamudTextureWrap? Texture;
        public bool Failed;
    }

    private readonly Dictionary<uint, (AethernetMapInfo? Info, string Path)> maps = [];
    private readonly Dictionary<uint, bool> main = [];
    private readonly HashSet<uint> failed = [];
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
            Gratis.MapRenderer.MapColourPaths load;
            AethernetMapState state;
            if (OpenInAgent(mapId, ref path) is { Length: > 0 } background) {
                source = background + "|" + path;
                state = Blended(source, background, path, out original);
                load = new(path, background);
            }
            else {
                var shared = Service.TextureProvider.GetFromGame(path);
                original = null;
                state = AethernetMapState.Loading;
                if (shared.TryGetWrap(out var wrap, out var error)) {
                    original = wrap;
                    state = AethernetMapState.Ready;
                }
                else if (error is not null)
                    state = AethernetMapState.Unavailable;
                source = path;
                load = new(path);
            }
            if (state == AethernetMapState.Ready && (original is null || original.Handle == default || original.Width < 16
                || original.Height < 16))
                state = AethernetMapState.Unavailable;
            if (state != AethernetMapState.Ready) {
                if (state == AethernetMapState.Unavailable)
                    failed.Add(mapId);
                return state;
            }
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

    private static string OpenInAgent(uint mapId, ref string path) {
        var agent = AgentMap.Instance();
        if (agent == null || agent->SelectedMapId != mapId || agent->SelectedMapBgPath.Length == 0
            || agent->SelectedMapPath.Length == 0)
            return "";
        path = $"{agent->SelectedMapPath.ToString()}.tex";
        return $"{agent->SelectedMapBgPath.ToString()}.tex";
    }

    private AethernetMapState Blended(string key, string background, string foreground, out IDalamudTextureWrap? texture) {
        texture = null;
        if (!blends.TryGetValue(key, out var blend)) {
            blends[key] = blend = new Blend();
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


    private readonly AethernetQuestSource quests = new();
    private sealed record PlaceSet(UsualMarker[] Markers, string[] Names);
    private readonly Dictionary<uint, PlaceSet> placeSets = [];

    public void UsualMarkers(uint mapId, List<UsualMarker> into) {
        if (Row(mapId).Info is not { } info)
            return;
        into.AddRange(Places(mapId).Markers);
        var agent = AgentMap.Instance();
        if (agent == null)
            return;
        if (agent->CurrentMapId != mapId || agent->SelectedMapId != mapId) {
            quests.Other(mapId, info, into);
            if (agent->CurrentMapId != mapId)
                return;
        }
        else
            quests.Current(agent, mapId, info, into);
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
                if (agent->CurrentMapId != mapId || agent->SelectedMapId != mapId) {
                    var quest = quests.OtherName(marker.Key);
                    return quest.Length > 0 ? quest : "Quest";
                }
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
