using System;

namespace Gratis.Controllers;

public enum TravelOutcome { None, Notice, FareChanged, Confirm, Requested, Guiding }

public readonly record struct TravelResult(TravelOutcome Outcome, string Detail) {
    public bool Succeeded => Outcome is TravelOutcome.Requested or TravelOutcome.Guiding;
    public string Message => Outcome == TravelOutcome.Confirm ? $"Confirm {Detail}" : Detail ?? "";
}

internal sealed class TeleportFare {
    public static readonly TravelResult Changed = new(TravelOutcome.FareChanged, "Travel cost changed. Choose again.");
    private (string Id, uint Cost)? pending;

    public void Clear() => pending = null;

    public TravelResult? Check(PlaceEntry place, uint? offered, uint actual, int threshold, bool confirmed) {
        var accepted = confirmed && pending == (place.Id, actual);
        Clear();
        if (offered != actual)
            return Changed;
        if (actual == 0 || actual < Math.Max(0, threshold) || accepted)
            return null;
        pending = (place.Id, actual);
        return new(TravelOutcome.Confirm, $"{actual:N0} gil to {place.Name}");
    }
}
