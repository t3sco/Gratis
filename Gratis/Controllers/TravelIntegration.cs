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
    public int? Revision => Source.Revision;
    public PlaceSearchContext Context => Source.Context;
    public PlaceAccess Access(PlaceEntry place) => Source.Access(place);
    public void Refresh() => Source.Refresh();
    public TravelResult Teleport(PlaceEntry place, bool confirmed, bool requireQuote = false) =>
        teleportService.Request(place, confirmed, Source, requireQuote: requireQuote);
    public void Show(PlaceEntry place) => Source.Show(place);
}

internal sealed class TravelIntegration {
    private static TravelIntegration? current;
    public static MapAssistance Assistance => (current ??= new()).Ui;
    public MapAssistance Ui { get; }

    private TravelIntegration() {
        Ui = new MapAssistance(() => !Service.ClientState.IsPvP, new TravelPlacesAdapter(),
            GameTeleportService.CanTeleport, GameTeleportService.BlockedReason);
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
