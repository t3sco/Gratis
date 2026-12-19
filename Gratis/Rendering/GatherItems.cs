using System.Collections.Generic;
using System.Text;

namespace Gratis.Rendering;

public static class GatherItems {
    public const int MaxListed = 6;

    public readonly record struct Slot(uint ItemId, bool Hidden);

    public static string[]? Resolve(IEnumerable<Slot> slots, global::System.Func<uint, string?> nameOf) {
        var names = new List<string>(8);
        var seen = new HashSet<uint>();
        foreach (var slot in slots) {
            if (slot.ItemId == 0 || slot.Hidden || !seen.Add(slot.ItemId))
                continue;
            if (nameOf(slot.ItemId) is not { Length: > 0 } name)
                return null;
            names.Add(name);
        }
        return names.Count == 0 ? null : names.ToArray();
    }

    public static string? Format(IReadOnlyList<string>? names, int cap = MaxListed) {
        if (names is not { Count: > 0 })
            return null;
        var shown = names.Count > cap && names.Count - cap == 1 ? names.Count : global::System.Math.Min(names.Count, cap);
        var text = new StringBuilder();
        for (var i = 0; i < shown; i++) {
            if (i > 0)
                text.Append('\n');
            text.Append(names[i]);
        }
        if (shown < names.Count)
            text.Append("\nand ").Append(names.Count - shown).Append(" more");
        return text.ToString();
    }
}
