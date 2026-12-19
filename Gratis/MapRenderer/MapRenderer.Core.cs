using System;
using System.IO;
using System.Numerics;
using System.Threading.Tasks;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Interface.Textures;
using Dalamud.Interface.Textures.TextureWraps;
using Dalamud.Utility;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Data.Files;
using Gratis.Classes;

namespace Gratis.MapRenderer;

public unsafe partial class MapRenderer : Rendering.IMapRendererHost, IDisposable {
    public static float Scale {
        get => System.SystemConfig.MapScale;
        set => WriteScale(value, new global::System.Diagnostics.StackFrame(1).GetMethod()?.Name ?? "external");
    }

    private readonly Rendering.MapRendererFrame frame;
    public Rendering.MapRendererFrame Frame => frame;
    public Vector2 DrawOffset {
        get => frame.DrawOffset; set => frame.CenterOnOffset(value, false);
    }

    private static void WriteScale(float value,
        [global::System.Runtime.CompilerServices.CallerMemberName] string writer = "") {
        if (System.MapRenderer is { } renderer) {
            renderer.frame.SetViewportScale(value, false);
            renderer.frame.viewportMotion.Written("scale", writer);
        }
        else
            System.SystemConfig.MapScale = value;
    }

    public Vector2 DrawPosition => frame.DrawPosition;

    private IDalamudTextureWrap? blendedTexture;
    private string blendedPath = string.Empty;
    private Task<(Rendering.MapLayerPixels? Pixels, bool Reusable)>? blendedWork;
    private readonly MapContentCache mapContents = new(path => LoadMapPixels(path));
    private readonly Rendering.MapTerrain terrain = new(ReadTerrain);
    private readonly Rendering.TerrainTrace terrainTrace = new();
    private static Rendering.TerrainSheet ReadTerrain(uint mapId) =>
        Service.DataManager.GetExcelSheet<global::Lumina.Excel.Sheets.Map>().GetRowOrDefault(mapId) is { } row
            ? new(row.Id.ExtractText(), new(row.OffsetX, row.OffsetY), row.SizeFactor / 100f, row.TerritoryType.RowId)
            : default;
    private Rendering.MapContentBounds? contentBounds;
    private bool nativeTextureReady;
    private long viewSession = global::System.Diagnostics.Stopwatch.GetTimestamp();
    private void OnViewTerritoryChanged(uint territory) =>
        global::System.Threading.Interlocked.Increment(ref viewSession);

    public MapRenderer() {
        cameraHeading = new CameraHeadingReader();
        frame = new Rendering.MapRendererFrame(this);
        Service.ClientState.TerritoryChanged += OnViewTerritoryChanged;
    }

    public void Dispose() {
        Service.ClientState.TerritoryChanged -= OnViewTerritoryChanged;
        cameraHeading.Dispose();
        mapColours.Dispose();
        mapContents.Dispose();
        blendedTexture?.Dispose();
    }

    public void CenterOnGameObject(IGameObject obj) =>
        frame.CenterOnCoordinate(new Vector2(obj.Position.X, obj.Position.Z), false);

    public void CenterOnCoordinate(Vector2 coord) => frame.CenterOnCoordinate(coord);

    private static Vector2 CoordinateOffset(Vector2 coord) => -coord * DrawHelpers.GetMapScaleFactor()
        + DrawHelpers.GetMapOffsetVector();

    public void DrawBaseTexture() => frame.DrawBaseTexture();
    public void DrawDynamicElements() => frame.DrawDynamicElements();

    Data.SystemConfig Rendering.IMapRendererHost.Config => System.SystemConfig;
    double Rendering.IMapRendererHost.Now => ImGui.GetTime();
    int Rendering.IMapRendererHost.FrameId => ImGui.GetFrameCount();
    uint Rendering.IMapRendererHost.MapId => AgentMap.Instance()->SelectedMapId;
    uint Rendering.IMapRendererHost.MapTerritoryId => terrain.ForMap(AgentMap.Instance()->SelectedMapId).Territory;
    ulong Rendering.IMapRendererHost.MapKey => ((ulong)AgentMap.Instance()->SelectedTerritoryId << 32)
        | AgentMap.Instance()->SelectedMapId;
    Rendering.MapContentBounds? Rendering.IMapRendererHost.ContentBounds => contentBounds;
    bool Rendering.IMapRendererHost.SmallMapHint => DrawHelpers.GetMapScaleFactor() >= 2;
    bool Rendering.IMapRendererHost.TextureReady => nativeTextureReady;
    bool Rendering.IMapRendererHost.InstanceMap =>
        Service.Condition[global::Dalamud.Game.ClientState.Conditions.ConditionFlag.BoundByDuty];
    long Rendering.IMapRendererHost.ViewSession => viewSession;
    Vector2 Rendering.IMapRendererHost.CoordinateOffset(Vector2 position) => CoordinateOffset(position);
    void Rendering.IMapRendererHost.DrawBackgroundTexture() {
        using var image = Rendering.BenchmarkProbe.Measure(Rendering.BenchmarkSection.MapImage);
        DrawBackgroundTexture();
    }
    void Rendering.IMapRendererHost.DrawFlag() => DrawFlag();
    void Rendering.IMapRendererHost.DrawPlayer() {
        using var arrow = Rendering.BenchmarkProbe.Measure(Rendering.BenchmarkSection.PlayerArrow);
        DrawPlayer();
    }
    void Rendering.IMapRendererHost.DrawTextMarkers() => DrawStaticTextMarkers();
    void Rendering.IMapRendererHost.CollectMarkers() {
        Rendering.MapDrawContext.Current.SynchronizePvp();
        using (Rendering.BenchmarkProbe.Measure(Rendering.BenchmarkSection.Enemies)) DrawEnemies();
        using (Rendering.BenchmarkProbe.Measure(Rendering.BenchmarkSection.StaticMarkers)) DrawStaticMapMarkers();
        using (Rendering.BenchmarkProbe.Measure(Rendering.BenchmarkSection.DynamicMarkers)) DrawDynamicMarkers();
        using (Rendering.BenchmarkProbe.Measure(Rendering.BenchmarkSection.GameObjects)) DrawGameObjects();
        using (Rendering.BenchmarkProbe.Measure(Rendering.BenchmarkSection.GroupMembers)) DrawGroupMembers();
        using (Rendering.BenchmarkProbe.Measure(Rendering.BenchmarkSection.OtherMarkers)) {
            DrawTemporaryMarkers();
            if (!Service.ClientState.IsPvP)
                DrawGatheringMarkers();
            DrawFieldMarkers();
            DrawAetherCurrentMarkers();
        }
        DrawEnemyTooltip();
    }

    private void DrawBackgroundTexture() {
        nativeTextureReady = false;
        var agent = AgentMap.Instance();
        var changing = !Service.ClientState.IsLoggedIn || Service.ObjectTable.LocalPlayer == null
            || Service.Condition[global::Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas]
            || Service.Condition[global::Dalamud.Game.ClientState.Conditions.ConditionFlag.BetweenAreas51];
        var selected = agent->SelectedMapId;
        var hasMap = selected != 0;
        var origin = new Vector2(-agent->SelectedOffsetX, -agent->SelectedOffsetY);
        var factor = agent->SelectedMapSizeFactorFloat;
        var paths = terrain.Resolve(selected,
            agent->SelectedMapPath.Length > 0 ? $"{agent->SelectedMapPath.ToString()}.tex" : "",
            agent->SelectedMapBgPath.Length > 0 ? $"{agent->SelectedMapBgPath.ToString()}.tex" : "",
            System.SystemConfig.IsGratis, origin, factor);
        terrainTrace.Begin(selected, agent->SelectedTerritoryId, agent->CurrentMapId, agent->CurrentTerritoryId,
            origin, factor, System.SystemConfig.IsGratis ? terrain.ForMap(selected) : default,
            agent->SelectedMapPath.Length > 0, paths);
        var hasPath = paths.Foreground.Length > 0;
        if (!hasMap || !hasPath) {
            var territory = Service.DataManager.GetExcelSheet<global::Lumina.Excel.Sheets.TerritoryType>()
                .GetRowOrDefault(agent->SelectedTerritoryId);
            var map = Service.DataManager.GetExcelSheet<global::Lumina.Excel.Sheets.Map>()
                .GetRowOrDefault(selected);
            changing |= agent->SelectedTerritoryId == 0 || (!hasMap
                ? territory == null || territory.Value.Map.RowId != 0
                : map is { } row && row.Id.ToString().Length > 0);
            contentBounds = null;
            var unavailable = Rendering.UnavailableReason.MapState(false, changing, hasMap, hasPath, false);
            terrainTrace.End(unavailable);
            Rendering.UnavailableDrawing.Map(unavailable);
            return;
        }
        var failed = false;
        var foregroundPath = paths.Foreground;
        var layered = paths.Background.Length > 0;
        contentBounds = System.SystemConfig.IsGratis && System.SystemConfig.FitSmallRoomsToContent
            ? mapContents.Get(selected, foregroundPath)
            : null;
        if (layered) {
            var backgroundPath = paths.Background;
            var source = paths.LayerSource(blendedPath);
            Rendering.MapLayerPixels? prepared = null;
            if (blendedPath != source) {
                blendedTexture?.Dispose();
                blendedTexture = null;
                blendedPath = source;
                var background = backgroundPath;
                var foreground = foregroundPath;
                blendedWork = Task.Run(() => LoadLayerComposite(background, foreground));
            }

            if (blendedWork is { IsCompleted: true } finished) {
                blendedWork = null;
                if (finished.IsCompletedSuccessfully && finished.Result is ({ } pixels, var reusable)) {
                    try {
                        blendedTexture = Service.TextureProvider.CreateFromRaw(
                            RawImageSpecification.Rgba32(pixels.Width, pixels.Height), pixels.Rgba);
                        if (reusable)
                            prepared = pixels;
                    }
                    catch (Exception error) { Service.Log.Warning(error, "Failed to upload map texture"); }
                }
            }

            failed = blendedWork == null && blendedTexture == null;
            if (blendedTexture is not null) {
                nativeTextureReady = Rendering.MapTerrain.Ready(new(blendedTexture.Handle, blendedTexture.Size));
                if (nativeTextureReady)
                    DrawColouredMapImage(blendedTexture, source, new(foregroundPath, backgroundPath), prepared);
                else
                    failed = true;
            }
        }
        var useForeground = Rendering.MapTerrain.UseForeground(layered, nativeTextureReady, System.SystemConfig.IsGratis);
        if (useForeground) {
            var shared = Service.TextureProvider.GetFromGame(foregroundPath);
            if (shared.TryGetWrap(out var texture, out var error)) {
                var original = new Rendering.DrawTexture(texture.Handle, texture.Size);
                nativeTextureReady = Rendering.MapTerrain.Ready(original);
                if (nativeTextureReady) {
                    if (layered && blendedWork != null) {
                        terrainTrace.Display(original.Size, original);
                        frame.DrawMapImage(original);
                    } else
                        DrawColouredMapImage(texture, foregroundPath, new(foregroundPath));
                }
            }
            failed = (!layered || blendedWork == null) && (error != null || texture != null && !nativeTextureReady);
        }
        var availability = Rendering.UnavailableReason.MapState(nativeTextureReady, changing, hasMap, hasPath, failed);
        terrainTrace.End(availability, layered, useForeground, blendedWork != null, frame.ViewportReady);
        Rendering.UnavailableDrawing.Map(availability);
    }

    internal static Rendering.MapLayerPixels? BlendPixels(string vanillaBgPath, string vanillaFgPath) =>
        LoadLayerComposite(vanillaBgPath, vanillaFgPath).Pixels;

    private static (Rendering.MapLayerPixels? Pixels, bool Reusable) LoadLayerComposite(string vanillaBgPath,
        string vanillaFgPath) {
        try {
            var bgFile = GetTexFile(vanillaBgPath, out var originalBackground);
            var fgFile = GetTexFile(vanillaFgPath, out var originalForeground);

            if (bgFile is null || fgFile is null) {
                Service.Log.Warning("Failed to load map textures");
                return default;
            }

            var background = new Rendering.MapLayerPixels(bgFile.Header.Width, bgFile.Header.Height, bgFile.GetRgbaImageData());
            var foreground = new Rendering.MapLayerPixels(fgFile.Header.Width, fgFile.Header.Height, fgFile.GetRgbaImageData());
            var pixels = Rendering.MapLayerBlend.BlendOrForeground(background, foreground);
            return (pixels, originalBackground && originalForeground && pixels != null && !ReferenceEquals(pixels, foreground));
        }
        catch (Exception error) {
            Service.Log.Warning(error, "Failed to blend map textures");
            return default;
        }
    }

    private static TexFile? GetTexFile(string rawPath) => GetTexFile(rawPath, out _);

    private static TexFile? GetTexFile(string rawPath, out bool original) {
        var path = Service.TextureSubstitutionProvider.GetSubstitutedPath(rawPath);
        if (Path.IsPathRooted(path)) {
            original = false;
            return Service.DataManager.GameData.GetFileFromDisk<TexFile>(path);
        }

        original = path == rawPath;
        return Service.DataManager.GetFile<TexFile>(path);
    }

}
