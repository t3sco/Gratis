using System;

namespace Gratis.Rendering;

public interface ITravelProvider {
    bool Available { get; }
    bool IsBusy { get; }
    uint ActiveAetheryte { get; }
    void Abort();
}

public sealed class NullTravelProvider : ITravelProvider {
    public static readonly NullTravelProvider Instance = new();
    public bool Available => false;
    public bool IsBusy => false;
    public uint ActiveAetheryte => 0;
    public void Abort() {
    }
}

// Guidance only: the player does the walking and uses the game's own aethernet menu. Gratis never moves the
// character, interacts with a crystal or picks a menu entry.
public sealed class GuidedTravelProvider(Func<bool> allowed, Action cancel) : ITravelProvider {
    public bool Available => allowed();
    public bool IsBusy => false;
    public uint ActiveAetheryte => 0;
    public void Abort() => cancel();
}
