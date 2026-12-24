using System.Collections.Generic;
using System.Numerics;

namespace Gratis.Rendering;


public sealed record AethernetEntry(int Index, uint AetheryteId, string Name, string Group, uint MapId,
    Vector2? World, bool Attuned, bool IsCurrent, bool IsUnusable) {
    internal uint HousingAethernetId { get; init; }
    internal long HousingOpening { get; init; }
    internal uint DestinationId => HousingAethernetId != 0 ? HousingAethernetId : AetheryteId;
}

public sealed record AethernetSnapshot(IReadOnlyList<AethernetEntry> Entries, int CurrentIndex, long Revision);

public interface IAethernetSource {
    bool Open { get; }

    AethernetSnapshot? Snapshot { get; }
}

public interface IAethernetTravel {
    string Choose(AethernetEntry entry);
}
