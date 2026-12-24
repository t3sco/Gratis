using System;
using System.Collections.Generic;
using System.Linq;
using Gratis.Rendering;

namespace Gratis.Controllers;

public enum AethernetMirrorAction { None, PushOffscreen, Restore }

public readonly record struct AethernetChooseContext(bool FrameworkThread = true, bool Enabled = true,
    bool PvP = false, bool BetweenAreas = false, bool GamepadReady = true, bool Eligible = true,
    bool CanPresent = true, bool NativeOpen = true);

internal readonly record struct HousingAethernetSelection(AethernetSnapshot Snapshot, AethernetEntry Entry,
    bool Gamepad, int NativeSelected, double ExpiresAt) {
    internal bool Matches(AethernetSnapshot snapshot, AethernetEntry entry, bool gamepad, double now) =>
        ReferenceEquals(Snapshot, snapshot) && Entry == entry && Gamepad == gamepad && now <= ExpiresAt;
}

public static class AethernetNativeClick {
    public static void Send(int index, Func<bool> sameOpening, Action<int, uint> fire) {
        if (index < 0 || index >= AethernetMirrorState.MaximumEntries)
            throw new ArgumentOutOfRangeException(nameof(index));
        if (!sameOpening()) throw new InvalidOperationException("Aethernet closed before the request");
        fire(11, (uint)index);
        if (sameOpening()) fire(11, (uint)index);
    }
}

public sealed class AethernetMirrorState {
    public const int MaximumEntries = 64;
    public const double TravelTimeoutSeconds = 5;
    public bool NativeOpen { get; private set; }
    public bool Open { get; private set; }
    public bool Released { get; private set; }
    public bool Pending { get; private set; }
    public bool SuppressingClose { get; private set; }
    public bool Disposed { get; private set; }
    public string Reason { get; private set; } = "";
    public Exception? LastError { get; private set; }
    public AethernetSnapshot? Snapshot { get; private set; }
    public long Revision { get; private set; }
    private double requestedAt;

    public static int ClampCount(int count) => Math.Clamp(count, 0, MaximumEntries);
    public static int ClampCurrent(int index, int count) => index >= 0 && index < ClampCount(count) ? index : -1;

    public bool Show(bool wasVisible = true) {
        if (Disposed || NativeOpen && (!SuppressingClose || wasVisible)) return false;
        NativeOpen = true;
        Released = Pending = SuppressingClose = false;
        Reason = "";
        LastError = null;
        return true;
    }

    public AethernetMirrorAction Draw(bool enabled, bool eligible, bool canPresent, bool pvp) {
        Open = !Disposed && NativeOpen && !Released && enabled && canPresent && !pvp
            && (eligible || Pending);
        if (!Open) {
            Clear();
            if (Pending) { Released = true; Reason = "Native aethernet controls restored"; }
            Pending = false;
        }
        return Open ? AethernetMirrorAction.PushOffscreen : AethernetMirrorAction.Restore;
    }

    public void Publish(IEnumerable<AethernetEntry> entries, int currentIndex) {
        if (!Open) return;
        var array = entries as AethernetEntry[];
        var candidate = array ?? entries.Take(MaximumEntries).ToArray();
        var count = ClampCount(candidate.Length);
        currentIndex = ClampCurrent(currentIndex, count);
        if (Snapshot is { } old && old.CurrentIndex == currentIndex && old.Entries.Count == count) {
            var i = 0;
            while (i < count && old.Entries[i] == candidate[i]) i++;
            if (i == count) return;
        }
        Snapshot = new AethernetSnapshot(Array.AsReadOnly(array == null ? candidate : candidate[..count]),
            currentIndex, ++Revision);
    }

    private void Clear() {
        if (Snapshot != null) Revision++;
        Snapshot = null;
    }

    public AethernetMirrorAction Restore(string reason = "Native aethernet controls restored", bool nativeHidden = false) {
        if (nativeHidden) NativeOpen = false;
        SuppressingClose = false;
        Release(reason);
        return AethernetMirrorAction.Restore;
    }

    private void Release(string reason) {
        Released = true;
        Open = Pending = false;
        Reason = reason;
        Clear();
    }

    public AethernetMirrorAction Close(string reason, bool wasShifted = false) {
        SuppressingClose |= Open || wasShifted;
        Release(reason);
        return SuppressingClose ? AethernetMirrorAction.PushOffscreen : AethernetMirrorAction.Restore;
    }

    public AethernetMirrorAction Hide(bool wasShifted = false) {
        NativeOpen = false;
        return Close("Aethernet window is closed", wasShifted);
    }

    public AethernetMirrorAction DrawClosing(bool drawing) => SuppressingClose && drawing
        ? AethernetMirrorAction.PushOffscreen : AethernetMirrorAction.None;

    public void FinalizeNative() => Restore(nativeHidden: true);

    public AethernetMirrorAction Fault(Exception error) {
        LastError = error;
        return Restore("Aethernet unavailable; native controls restored");
    }
    public AethernetMirrorAction Dispose() {
        Disposed = true;
        FinalizeNative();
        return AethernetMirrorAction.Restore;
    }

    public string Refusal(AethernetEntry entry, AethernetChooseContext context) {
        if (!context.FrameworkThread) return "Aethernet actions require the game thread";
        if (Disposed) return "Aethernet controller disposed";
        if (context.PvP) return "Aethernet unavailable in PvP";
        if (context.BetweenAreas) return "Changing areas";
        if (!context.Enabled) return "Gratis aethernet window is disabled";
        if (!context.GamepadReady) return "Use the native aethernet controls";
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

    public string Choose(AethernetEntry entry, AethernetChooseContext context, double now, Action<int> send) {
        var reason = Refusal(entry, context);
        if (reason.Length != 0) return reason;
        Pending = true;
        requestedAt = now;
        try { send(entry.Index); return ""; }
        catch (Exception error) { Fault(error); return Reason; }
    }

    public AethernetMirrorAction Watch(double now, bool betweenAreas) {
        if (!Pending) return AethernetMirrorAction.None;
        if (betweenAreas) return Close("Aethernet travel started");
        return now - requestedAt >= TravelTimeoutSeconds
            ? Restore($"Travel did not start within {TravelTimeoutSeconds:0} seconds; use the native aethernet window")
            : AethernetMirrorAction.None;
    }
}
