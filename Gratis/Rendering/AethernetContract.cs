using System.Collections.Generic;
using System.Numerics;

namespace Gratis.Rendering;

// The boundary between the Gratis aethernet window (pure ImGui, Rendering) and the code that talks to the game
// (Controllers). Plain data only: native pointers never cross it. Both sides build against this file; change it
// only with the owner's agreement.

// One destination of the game's aethernet list. Index is the position in the game's list (the value the game's own
// click sends back). Name is the destination's place name, Group its sub-area heading (for example
// "Ul'dah - Steps of Nald"), taken from game data, not read from native memory.
public sealed record AethernetEntry(int Index, uint AetheryteId, string Name, string Group, uint MapId,
    Vector2? World, bool Attuned, bool IsCurrent, bool IsUnusable);

public sealed record AethernetSnapshot(IReadOnlyList<AethernetEntry> Entries, int CurrentIndex, long Revision);

public interface IAethernetSource {
    // True while the game's aethernet window is open and the player is eligible for the Gratis window (not PvP, not a
    // non-standard aethernet, not gamepad mode, setting on).
    bool Open { get; }

    // Latest immutable copy of the list; null while closed. Revision changes whenever the content does.
    AethernetSnapshot? Snapshot { get; }
}

public interface IAethernetTravel {
    // One call is one request, exactly what clicking that row in the game's list sends. Returns an empty string when
    // the request was sent, otherwise a short reason the player can read. Never retries, never queues.
    string Choose(AethernetEntry entry);
}
