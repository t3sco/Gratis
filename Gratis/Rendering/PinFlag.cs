using System;
using System.Numerics;

namespace Gratis.Rendering;

public enum PinFlagBlock { None, NotLoggedIn, Pvp, NoMapData, MapNotReady }

// Sets the game's own map flag at a saved pin. It never touches chat: the player types <flag> themselves.
public interface IPinFlag {
    PinFlagBlock Check(UserPin pin);
    bool Place(UserPin pin);
}

public static class PinFlag {
    public const string Label = "Set flag here";
    public const string Done = "Flag set";

    // The game-side service is installed when the map window's context menu is created.
    public static IPinFlag Shared { get; set; } = new PinFlagService(() => false, () => false, _ => 0, () => false,
        (_, _, _) => { });

    public static string Reason(PinFlagBlock block) => block switch {
        PinFlagBlock.NotLoggedIn => "Log in to a character to set a flag.",
        PinFlagBlock.Pvp => "Flags can't be set during PvP.",
        PinFlagBlock.NoMapData => "The game has no map data for this pin's map.",
        PinFlagBlock.MapNotReady => "The map isn't ready yet.",
        _ => "",
    };
}

// The rules and the territory/map resolution, with the game calls injected so the harness exercises the real logic.
public sealed class PinFlagService(Func<bool> loggedIn, Func<bool> pvp, Func<uint, uint> territoryOf,
    Func<bool> mapReady, Action<uint, uint, Vector2> place) : IPinFlag {
    public PinFlagBlock Check(UserPin pin) {
        if (!loggedIn())
            return PinFlagBlock.NotLoggedIn;
        // PvP: the native flag is a retained marker in PvpMapPolicy, but placing one is not offered there,
        // matching the flag hook, which is also off in PvP.
        if (pvp())
            return PinFlagBlock.Pvp;
        if (territoryOf(pin.MapId) == 0)
            return PinFlagBlock.NoMapData;
        return mapReady() ? PinFlagBlock.None : PinFlagBlock.MapNotReady;
    }

    public bool Place(UserPin pin) {
        if (Check(pin) != PinFlagBlock.None)
            return false;
        // The pin's own map id is the floor; the territory comes from that map's row. The call replaces any flag.
        place(territoryOf(pin.MapId), pin.MapId, pin.World);
        return true;
    }
}
