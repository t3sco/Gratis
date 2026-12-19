using System.Linq;
using Dalamud.Game.ClientState.Conditions;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;

namespace Gratis.Controllers;

internal sealed class GameTeleportService {
    private readonly TeleportFare fare = new();
    public void ClearConfirmation() => fare.Clear();
    public static bool CanTeleport() => BlockedReason().Length == 0;
    public static unsafe string BlockedReason() {
        if (Service.ClientState.IsPvP)
            return "Teleport unavailable in PvP";
        if (!Service.ClientState.IsLoggedIn || Service.ObjectTable.LocalPlayer == null)
            return "Teleport unavailable";
        if (Service.Condition[ConditionFlag.BetweenAreas] || Service.Condition[ConditionFlag.BetweenAreas51])
            return "Changing areas";
        if (AgentMap.Instance()->IsPlayerMoving)
            return "Stop moving to teleport";
        if (Service.Condition[ConditionFlag.InCombat])
            return "In combat";
        if (Service.ObjectTable.LocalPlayer.IsCasting)
            return "Finish casting to teleport";
        if (Service.ClientState.IsPvP || ActionManager.Instance()->GetActionStatus(ActionType.Action, 5) != 0)
            return "Teleport unavailable here";
        return "";
    }

    public unsafe TravelResult Request(PlaceEntry place, bool confirmed, PlaceIndexGame index, bool enabled = true,
        bool requireQuote = false) {
        if (Service.ClientState.IsPvP) {
            ClearConfirmation();
            return new(TravelOutcome.Notice, "Teleport unavailable in PvP");
        }
        if (!System.SystemConfig.IsGratis || !enabled || place.IsShard || place.Kind != PlaceKind.Aetheryte
            || place.AetheryteId == 0)
            return new(TravelOutcome.Notice, "This place is display-only.");
        if (!Service.ClientState.IsLoggedIn || !UIState.Instance()->IsAetheryteUnlocked(place.AetheryteId))
            return new(TravelOutcome.Notice, "Not attuned — show this place on the map.");
        var offered = index.Access(place).Cost;
        Telepo.Instance()->UpdateAetheryteList();
        var destination = Service.AetheryteList.FirstOrDefault(a => a.AetheryteId == place.AetheryteId
            && a.SubIndex == 0);
        if (destination == null) {
            ClearConfirmation();
            index.Invalidate();
            return new(TravelOutcome.Notice, "Teleport is unavailable for this destination.");
        }
        if (!CanTeleport())
            return new(TravelOutcome.Notice, "Unable to teleport now. Leave combat or finish your current action.");
        var threshold = requireQuote ? 0 : System.SystemConfig.TravelConfirmGil;
        if (fare.Check(place, offered, destination.GilCost, threshold, confirmed) is { } result) {
            if (result.Outcome == TravelOutcome.FareChanged)
                index.Invalidate();
            return result;
        }
        return Telepo.Instance()->Teleport(place.AetheryteId, 0) ? new(TravelOutcome.Requested, "Teleport requested.")
            : new(TravelOutcome.Notice, "The game refused the teleport.");
    }
}
