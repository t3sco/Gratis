using System.Collections.Generic;
using System.Linq;
using Gratis.Data;
using Gratis.Rendering;
using Gratis.Compat.CommandManager;

namespace Gratis.Controllers;

internal sealed class TravelPlacesAdapter : ITravelPlaces {
    private readonly GameTeleportService teleportService = new();
    private PlaceIndexGame Source => System.MapWindow.PlacePalette;
    public IEnumerable<PlaceEntry> Entries => Source.Entries;
    public PlaceSearchContext Context => Source.Context;
    public PlaceAccess Access(PlaceEntry place) => Source.Access(place);
    public void Refresh() => Source.Refresh();
    public string Teleport(PlaceEntry place, bool confirmed) => teleportService.Request(place, confirmed);
    public void Show(PlaceEntry place) => Source.Show(place);
}

internal sealed class TravelIntegration {
    private static TravelIntegration? current;
    public static MapAssistance Assistance => (current ??= new()).Ui;
    public MapAssistance Ui { get; }

    private TravelIntegration() {
        MapAssistance? ui = null;
        var provider = new GuidedTravelProvider(() => !Service.ClientState.IsPvP, () => ui?.ClearGuide());
        Ui = ui = new MapAssistance(provider, new TravelPlacesAdapter(), GameTeleportService.CanTeleport, SystemConfig.Save,
            GameTeleportService.BlockedReason);
        Ui.PinLayer = new PinOverlay(new PinStore(() => System.SystemConfig, () => {
            SystemConfig.Save();
            System.MapWindow.PlacePalette.Invalidate();
        }, id => Service.DataManager.GetExcelSheet<Lumina.Excel.Sheets.Map>().GetRowOrDefault(id) != null),
            place => System.MapWindow.PlacePalette.Show(place));
        System.MapWindow.PlacePalette.Pins = () => Ui.PinLayer.Store.Entries;
        Ui.CapturePinKeys = () => {
            foreach (var key in Service.KeyState.GetValidVirtualKeys())
                Service.KeyState[key] = false;
        };
    }

}