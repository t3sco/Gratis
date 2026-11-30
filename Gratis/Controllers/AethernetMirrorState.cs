using System;
using System.Collections.Generic;
using System.Linq;
using Gratis.Rendering;

namespace Gratis.Controllers;

public enum AethernetMirrorAction { None, PushOffscreen, Restore }

public readonly record struct AethernetChooseContext(bool FrameworkThread = true, bool Enabled = true,
    bool PvP = false, bool BetweenAreas = false, bool PadMode = false, bool Eligible = true,
    bool CanPresent = true, bool NativeOpen = true);

public static class AethernetNativeClick {
    // One click, two synchronous callbacks; never send the second to a closed/replaced native opening.
    // The protocol itself remains UNVERIFIED in game.
    public static void Send(int index, Func<bool> sameOpening, Action<int, uint> fire) {
        if (index < 0 || index >= AethernetMirrorState.MaximumEntries)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (!sameOpening()) throw new InvalidOperationException("Aethernet closed before the request");
        fire(11, (uint)index);
        if (sameOpening()) fire(11, (uint)index);
    }
}

// No native addresses here. Restore is latched for the rest of this native opening, including after a timeout.
public sealed class AethernetMirrorState {
    public const int MaximumEntries = 64;
    public const double TravelTimeoutSeconds = 5;
    public bool NativeOpen { get; private set; }
    public bool Open { get; private set; }
    public bool Released { get; private set; }
    public bool Pending { get; private set; }
    public bool Disposed { get; private set; }
    public string Reason { get; private set; } = "";
    public Exception? LastError { get; private set; }
    public AethernetSnapshot? Snapshot { get; private set; }
    public long Revision { get; private set; }
    private double requestedAt;

    public static int ClampCount(int count) => Math.Clamp(count, 0, MaximumEntries);
    public static int ClampCurrent(int index, int count) => index >= 0 && index < ClampCount(count) ? index : -1;

    public void Show() {
        if (Disposed || NativeOpen) return;
        NativeOpen = true;
        Released = Pending = false;
        Reason = "";
        LastError = null;
    }

    public AethernetMirrorAction Draw(bool enabled, bool eligible, bool canPresent, bool padMode, bool pvp) {
        Open = !Disposed && NativeOpen && !Released && enabled && eligible && canPresent && !padMode && !pvp;
        if (!Open) {
            Clear();
            // A request already sent must not be silently forgotten by a one-frame gap: release for this opening,
            // so a second request cannot be sent while the first may still be travelling.
            if (Pending) { Released = true; Reason = "Native aethernet controls restored"; }
            Pending = false;
        }
        return Open ? AethernetMirrorAction.PushOffscreen : AethernetMirrorAction.Restore;
    }

    public void Publish(IEnumerable<AethernetEntry> entries, int currentIndex) {
        if (!Open) return;
        var copy = entries.Take(MaximumEntries).ToArray();
        currentIndex = ClampCurrent(currentIndex, copy.Length);
        if (Snapshot is { } old && old.CurrentIndex == currentIndex && old.Entries.SequenceEqual(copy)) return;
        Snapshot = new AethernetSnapshot(Array.AsReadOnly(copy), currentIndex, ++Revision);
    }

    private void Clear() {
        if (Snapshot != null) Revision++;
        Snapshot = null;
    }

    public AethernetMirrorAction Restore(string reason = "Native aethernet controls restored") {
        Released = true;
        Open = Pending = false;
        Reason = reason;
        Clear();
        return AethernetMirrorAction.Restore;
    }

    public AethernetMirrorAction Hide() {
        NativeOpen = false;
        return Restore();
    }

    public AethernetMirrorAction FinalizeNative() => Hide();
    public AethernetMirrorAction Fault(Exception error) {
        LastError = error;
        return Restore("Aethernet unavailable; native controls restored");
    }
    public AethernetMirrorAction Dispose() {
        Disposed = true;
        return Hide();
    }

    public string Refusal(AethernetEntry entry, AethernetChooseContext context) {
        if (!context.FrameworkThread) return "Aethernet actions require the game thread";
        if (Disposed) return "Aethernet controller disposed";
        if (context.PvP) return "Aethernet unavailable in PvP";
        if (context.BetweenAreas) return "Changing areas";
        if (!context.Enabled) return "Gratis aethernet window is disabled";
        if (context.PadMode) return "Use the native aethernet controls in gamepad mode";
        if (!context.NativeOpen || !NativeOpen) return "Aethernet window is closed";
        if (Released) return Reason;
        if (!context.Eligible) return "This aethernet list is not supported";
        if (!context.CanPresent) return "Gratis aethernet window cannot be shown";
        if (!Open || Snapshot == null) return "Aethernet destinations are unavailable";
        if (entry.Index < 0 || entry.Index >= Snapshot.Entries.Count) return "Destination index is out of range";
        if (Snapshot.Entries[entry.Index] != entry) return "Destinations changed; select the destination again";
        if (entry.IsUnusable) return "This destination is unavailable";
        if (entry.IsCurrent || entry.Index == Snapshot.CurrentIndex) return "Already at this destination";
        if (!entry.Attuned) return "Not attuned to this destination";
        if (Pending) return "An aethernet request is already pending";
        return "";
    }

    // send is ONE native-click sequence (both callbacks), invoked only by this explicit method.
    public string Choose(AethernetEntry entry, AethernetChooseContext context, double now, Action<int> send) {
        var reason = Refusal(entry, context);
        if (reason.Length != 0) return reason;
        Pending = true; // Set before invoking game code: re-entrant submissions cannot double-submit.
        requestedAt = now;
        try { send(entry.Index); return ""; }
        catch (Exception error) { Fault(error); return Reason; }
    }

    public AethernetMirrorAction Watch(double now, bool betweenAreas) {
        if (!Pending) return AethernetMirrorAction.None;
        if (betweenAreas) return Restore("Travel started; native controls restored");
        return now - requestedAt >= TravelTimeoutSeconds
            ? Restore($"Travel did not start within {TravelTimeoutSeconds:0} seconds; use the native aethernet window")
            : AethernetMirrorAction.None;
    }
}
