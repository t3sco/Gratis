using System.Collections.Generic;
using Gratis.Controllers;

namespace Gratis.Rendering;

public interface ITravelPlaces {
    IEnumerable<PlaceEntry> Entries { get; }
    int? Revision => null;
    PlaceSearchContext Context { get; }
    void Refresh();
    PlaceAccess Access(PlaceEntry place);
    TravelResult Teleport(PlaceEntry place, bool confirmed, bool requireQuote = false);
    void Show(PlaceEntry place);
}
