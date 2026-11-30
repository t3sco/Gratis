#if !GRATIS_PREVIEW
using System.Numerics;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using Lumina.Excel.Sheets;

namespace Gratis.Rendering;

internal static unsafe class PinFlagGame {
    public static IPinFlag Create() => new PinFlagService(
        () => Service.ClientState.IsLoggedIn,
        () => Service.ClientState.IsPvP,
        mapId => Service.DataManager.GetExcelSheet<Map>().GetRowOrDefault(mapId)?.TerritoryType.RowId ?? 0,
        () => AgentMap.Instance() != null,
        (territory, map, world) => {
            var agent = AgentMap.Instance();
            // Same call as the context menu's "Set flag here": clear the old flag, then place the new one.
            agent->FlagMarkerCount = 0;
            agent->SetFlagMapMarker(territory, map, world.X, world.Y);
        });
}
#endif
