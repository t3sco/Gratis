using System.Collections.Generic;
using System.Text.Json;
using Gratis.Data;
using Gratis.Rendering;

namespace Gratis.Windows;

public static class ProfileManager {
    public static int Save(SystemConfig config, string? name) {
        var set = config.ProfileOptions;
        var slot = set.FreeSlot();
        return slot == 0 ? 0 : Store(set, slot, name, ProfileCodec.Capture(config));
    }

    public static int Import(SystemConfig config, ProfileData data, string? name = null) {
        var set = config.ProfileOptions;
        var slot = set.FreeSlot();
        return slot == 0 ? 0 : Store(set, slot, name ?? data.Name, data.Values);
    }

    private static int Store(SettingsProfileSet set, int slot, string? name,
        IReadOnlyDictionary<string, JsonElement> values) {
        var clean = SettingsProfileSet.CleanName(name, $"Profile {slot}");
        set.Profiles.Add(new() { Slot = slot, Name = clean, Data = ProfileCodec.Encode(clean, values) });
        set.Profiles.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        return slot;
    }

    public static int Apply(SystemConfig config, int slot) {
        var set = config.ProfileOptions;
        if (set.Find(slot) is not { } profile || !ProfileCodec.TryDecode(profile.Data, out var data, out _))
            return -1;
        var before = ProfileCodec.Encode("Before profile", ProfileCodec.Capture(config));
        var changed = ProfileCodec.Apply(config, data!);
        if (changed > 0)
            set.Undo = before;
        return changed;
    }

    public static bool Undo(SystemConfig config) {
        var set = config.ProfileOptions;
        if (set.Undo.Length == 0 || !ProfileCodec.TryDecode(set.Undo, out var data, out _))
            return false;
        ProfileCodec.Apply(config, data!);
        set.Undo = "";
        return true;
    }

    public static bool HasUnsavedChanges(SystemConfig config) {
        var current = ProfileCodec.Capture(config);
        if (current.Count == 0)
            return false;
        foreach (var profile in config.ProfileOptions.Profiles) {
            if (!ProfileCodec.TryDecode(profile.Data, out var data, out _) || data!.Values.Count != current.Count)
                continue;
            var same = true;
            foreach (var pair in current)
                if (!data.Values.TryGetValue(pair.Key, out var saved) || saved.GetRawText() != pair.Value.GetRawText()) {
                    same = false;
                    break;
                }
            if (same)
                return false;
        }
        return true;
    }

    public static int RevertToDefaults(SystemConfig config) {
        var before = ProfileCodec.Encode("Before revert", ProfileCodec.Capture(config));
        var changed = ProfileCodec.Apply(config, new ProfileData("Defaults", []));
        if (changed > 0)
            config.ProfileOptions.Undo = before;
        return changed;
    }

    public static bool Rename(SystemConfig config, int slot, string? name) {
        if (config.ProfileOptions.Find(slot) is not { } profile
            || !ProfileCodec.TryDecode(profile.Data, out var data, out _))
            return false;
        profile.Name = SettingsProfileSet.CleanName(name, $"Profile {slot}");
        profile.Data = ProfileCodec.Encode(profile.Name, data!.Values);
        return true;
    }

    public static string Export(SystemConfig config, int slot) => config.ProfileOptions.Find(slot)?.Data ?? "";

    public static bool Delete(SystemConfig config, int slot) => config.ProfileOptions.Delete(slot);
}
