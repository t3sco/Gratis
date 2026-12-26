#if !GRATIS_PREVIEW
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Dalamud.IoC;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Gratis.Compat.CommandManager;
using Gratis.Controllers;
using Lumina.Excel.Sheets;

namespace Gratis.Rendering;

internal sealed unsafe class GameContextMenuActions : IContextMenuActions {
    [PluginService] private IChatGui Chat { get; set; } = null!;
    public GameContextMenuActions() {
        Service.PluginInterface.Inject(this);
        Controllers.CoordinateShareGame.Register();
        PinFlag.Shared = PinFlagGame.Create(this);
        System.CommandManager.RegisterCommand(new CommandHandler {
            ActivationPath = "/context", Delegate = _ => {
                var ui = MapDrawContext.Current.ContextMenu;
                Chat.Print($"[Gratis] context enabled={System.SystemConfig.GratisContextMenu} "
                    + $"open={ui.IsOpen} capture={ui.CapturesInput} world={ui.World} "
                    + $"marker={ui.Marker?.IconId} last={ui.LastAction}");
            }
        });
    }

    private static AgentMap* Agent => AgentMap.Instance();
    public string MapName =>
        Service.DataManager.GetExcelSheet<Map>().GetRowOrDefault(
            Agent->SelectedMapId)?.PlaceName.ValueNullable?.Name.ExtractText()
        ?? "Map";
    public Vector2 Coordinates(Vector2 world) =>
        CoordinateShare.WorldToMap(world, new Vector2(-Agent->SelectedOffsetX, -Agent->SelectedOffsetY),
            Agent->SelectedMapSizeFactorFloat);
    public string MapLink(Vector2 world) => CoordinateShare.Text(Coordinates(world), MapName);
    public bool TrySetFlag(uint mapId, Vector2 world) {
        var agent = Agent;
        if (agent == null || mapId == 0 || agent->SelectedMapId != mapId || agent->SelectedTerritoryId == 0
            || !float.IsFinite(world.X) || !float.IsFinite(world.Y))
            return false;
        if (!TryPlace(new(agent->SelectedTerritoryId, mapId, world)))
            return false;
        var texture = (System.MapRenderer.Frame.WorldToScreen(world, Vector2.Zero) - System.MapRenderer.DrawPosition)
            / MapRenderer.MapRenderer.Scale;
        System.MapRenderer.PingTexturePosition(texture);
        return true;
    }

    public bool TryInsertFlagLink() {
        var chat = AgentChatLog.Instance();
        if (chat == null)
            return false;
        chat->InsertTextCommandParam(1048, false); // <flag>
        return true;
    }

    internal bool TryPlace(ArrivalFlag expected, uint? icon = null) {
        var agent = Agent;
        if (agent == null || !Service.ClientState.IsLoggedIn || Service.ObjectTable.LocalPlayer == null)
            return false;
        var previous = CurrentFlag;
        var previousCount = agent->FlagMarkerCount;
        if (previousCount != 0 && previous == null)
            return false;
        var previousMarker = agent->FlagMapMarkers[0];
        agent->FlagMarkerCount = 0;
        if (icon is { } id)
            agent->SetFlagMapMarker(expected.Territory, expected.Map, expected.World.X, expected.World.Y, id);
        else
            agent->SetFlagMapMarker(expected.Territory, expected.Map, expected.World.X, expected.World.Y);
        var placed = ContextMenu.VerifyFlag(expected, CurrentFlag, previous, original => {
            agent->FlagMarkerCount = 0;
            var previousIcon = previousMarker.MapMarker.IconId;
            System.FlagController.RestoreFlag(agent, original, previousIcon);
            if (agent->FlagMarkerCount != previousCount || CurrentFlag != original
                || agent->FlagMapMarkers[0].MapMarker.IconId != previousIcon) {
                // The native setter can reject restoration as well as placement.
                agent->FlagMapMarkers[0] = previousMarker;
                agent->FlagMarkerCount = previousCount;
            }
        });
        if (!placed && previous == null)
            agent->FlagMarkerCount = 0;
        return placed;
    }

    public ArrivalFlag? CurrentFlag => Agent == null || Agent->FlagMarkerCount == 0
        ? null : MapDrawContext.Current.FlagArrival.Source?.Read().Flag;
    public void RemoveFlag() => Agent->FlagMarkerCount = 0;

    public IReadOnlyList<ContextMenuItem> RecentFlags => System.FlagConfig.FlagHistory.Take(5).Select(flag => {
        var name = flag.GetMap().PlaceName.ValueNullable?.Name.ExtractText();
        var coordinates = CoordinateShare.WorldToMap(flag.GetCoordinate(),
            new Vector2(flag.GetMap().OffsetX, flag.GetMap().OffsetY), flag.GetMap().SizeFactor / 100f);
        return new ContextMenuItem(name + " · " + CoordinateShare.Text(coordinates), GratisIcons.Flag, () => {
            if (!TryPlace(new(flag.Territory, flag.Map, flag.GetCoordinate()), flag.IconId))
                MapDrawContext.Current.ContextMenu.Notify("Flag not placed");
            else if (System.SystemConfig.CenterOnFlag)
                flag.Focus();
        });
    }).ToArray();
    public IReadOnlyList<ContextMenuItem> Layers {
        get {
            var current = Service.DataManager.GetExcelSheet<Map>().GetRowOrDefault(Agent->SelectedMapId);
            if (current == null)
                return [];
            var layers = Service.DataManager.GetExcelSheet<Map>().Where(m =>
                m.PlaceName.RowId == current.Value.PlaceName.RowId
                && m.MapIndex != 0).OrderBy(m => m.MapIndex).ToArray();
            if (layers.Length < 2)
                return [];
            return layers.Select(m =>
                new ContextMenuItem(m.PlaceNameSub.ValueNullable?.Name.ExtractText() ?? $"Layer {m.MapIndex}",
                    GratisIcons.Layers, () => {
                        System.IntegrationsController.OpenMap(m.RowId);
                        System.SystemConfig.FollowPlayer = false;
                        System.MapRenderer.DrawOffset = Vector2.Zero;
                    })).ToArray();
        }
    }

    public void CaptureKeys() {
        foreach (var key in Service.KeyState.GetValidVirtualKeys())
            Service.KeyState[key] = false;
    }
}
#endif
