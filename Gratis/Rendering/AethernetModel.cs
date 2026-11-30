using System;
using System.Collections.Generic;
using System.Linq;
using Gratis.Controllers;

namespace Gratis.Rendering;

public enum AethernetStatus { Available, Current, Unattuned, Unusable }

/// <summary>One visible row: the game's entry plus what the window may do with it. Number is the 1 to 9 key (0 for none).</summary>
public sealed record AethernetRow(AethernetEntry Entry, AethernetStatus Status, string Reason, int Number, string Display = "") {
    public bool Enabled => Status == AethernetStatus.Available;
    /// <summary>The name as shown: the entry's, with a zone the game's own name already carries not said twice.</summary>
    public string Shown => Display.Length > 0 ? Display : Entry.Name;
}

public sealed record AethernetGroup(string Title, IReadOnlyList<AethernetRow> Rows);

/// <summary>The list as the window shows it for one snapshot and one filter. Immutable and free of native types.</summary>
public sealed class AethernetView {
    public static readonly AethernetView Empty = new([], "", null, 0);

    public AethernetView(IReadOnlyList<AethernetGroup> groups, string query, AethernetEntry? current, int total) {
        Groups = groups;
        Query = query;
        Current = current;
        Total = total;
        Rows = groups.SelectMany(g => g.Rows).ToArray();
        Choosable = Rows.Where(r => r.Enabled).ToArray();
    }

    public IReadOnlyList<AethernetGroup> Groups { get; }
    public IReadOnlyList<AethernetRow> Rows { get; }
    // The rows a click, Enter or number key may act on, in the order they are drawn.
    public IReadOnlyList<AethernetRow> Choosable { get; }
    public string Query { get; }
    public AethernetEntry? Current { get; }
    // Entries in the game's list before the filter.
    public int Total { get; }
    public bool Filtered => Query.Length > 0;
}

/// <summary>Grouping, filtering and keyboard mapping for the aethernet window. Pure: no drawing code and no game types.</summary>
public static class AethernetModel {
    public const string OtherGroup = "Other";
    public const string CurrentReason = "You are here";
    public const string UnattunedReason = "Not attuned";
    public const string UnusableReason = "Unavailable";
    public const int NumberKeys = 9;
    // A match in the group heading ranks below the same match in the destination's own name.
    private const double GroupPenalty = 30;

    public static AethernetStatus StatusOf(AethernetEntry entry) =>
        entry.IsCurrent ? AethernetStatus.Current
        : entry.IsUnusable ? AethernetStatus.Unusable
        : !entry.Attuned ? AethernetStatus.Unattuned
        : AethernetStatus.Available;

    public static string ReasonOf(AethernetStatus status) => status switch {
        AethernetStatus.Current => CurrentReason,
        AethernetStatus.Unattuned => UnattunedReason,
        AethernetStatus.Unusable => UnusableReason,
        _ => "",
    };

    /// <summary>
    /// A name with a repeated trailing bracket collapsed: "Gate (Zone) (Zone)" reads "Gate (Zone)". The game names some
    /// open-world shards with their zone already, and the list adds the zone for those reached from a city.
    /// </summary>
    public static string DisplayName(string name) {
        var text = name.Trim();
        while (text.Length > 2 && text[^1] == ')') {
            var open = text.LastIndexOf('(', text.Length - 2);
            if (open <= 0)
                break;
            var group = text.AsSpan(open);
            var before = text.AsSpan(0, open).TrimEnd();
            if (before.Length < group.Length || !before.EndsWith(group, StringComparison.Ordinal))
                break;
            text = text[..before.Length];
        }
        return text;
    }

    public static string GroupTitle(AethernetEntry entry) =>
        string.IsNullOrWhiteSpace(entry.Group) ? OtherGroup : entry.Group.Trim();

    public static AethernetEntry? CurrentOf(AethernetSnapshot snapshot) =>
        snapshot.Entries.FirstOrDefault(e => e.Index == snapshot.CurrentIndex && e.IsCurrent)
        ?? snapshot.Entries.FirstOrDefault(e => e.IsCurrent)
        ?? snapshot.Entries.FirstOrDefault(e => e.Index == snapshot.CurrentIndex);

    public static AethernetView Build(AethernetSnapshot? snapshot, string query) {
        query = (query ?? "").Trim();
        if (snapshot is null || snapshot.Entries.Count == 0)
            return query.Length == 0 ? AethernetView.Empty : new([], query, null, 0);
        var tokens = PlaceSearch.Normalize(query).Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var scored = new List<(AethernetEntry Entry, double Score, string Group)>(snapshot.Entries.Count);
        foreach (var entry in snapshot.Entries) {
            var group = GroupTitle(entry);
            var score = Match(tokens, PlaceSearch.Normalize(entry.Name), PlaceSearch.Normalize(group));
            if (!double.IsNegativeInfinity(score))
                scored.Add((entry, score, group));
        }
        // Groups keep the order the game lists them in; without a filter the "Other" group closes the list.
        var order = new List<string>();
        foreach (var item in scored)
            if (!order.Contains(item.Group))
                order.Add(item.Group);
        var buckets = order.Select(title => (Title: title,
            Items: scored.Where(i => i.Group == title).ToList())).ToList();
        if (tokens.Length > 0) {
            // A filter ranks: best match first inside a group, and the group with the best match first.
            foreach (var bucket in buckets)
                bucket.Items.Sort((a, b) => b.Score != a.Score ? b.Score.CompareTo(a.Score)
                    : a.Entry.Index.CompareTo(b.Entry.Index));
            buckets = buckets.Select((b, i) => (Bucket: b, Position: i))
                .OrderByDescending(x => x.Bucket.Items.Max(i => i.Score)).ThenBy(x => x.Position)
                .Select(x => x.Bucket).ToList();
        }
        else {
            foreach (var bucket in buckets)
                bucket.Items.Sort((a, b) => a.Entry.Index.CompareTo(b.Entry.Index));
        }
        var other = tokens.Length > 0 ? -1
            : buckets.FindIndex(b => string.Equals(b.Title, OtherGroup, StringComparison.OrdinalIgnoreCase));
        if (other >= 0 && other < buckets.Count - 1) {
            var bucket = buckets[other];
            buckets.RemoveAt(other);
            buckets.Add(bucket);
        }
        var groups = new List<AethernetGroup>(buckets.Count);
        var number = 0;
        foreach (var bucket in buckets) {
            var rows = new List<AethernetRow>(bucket.Items.Count);
            foreach (var item in bucket.Items) {
                var status = StatusOf(item.Entry);
                rows.Add(new(item.Entry, status, ReasonOf(status),
                    status == AethernetStatus.Available && number < NumberKeys ? ++number : 0,
                    DisplayName(item.Entry.Name)));
            }
            groups.Add(new(bucket.Title, rows));
        }
        return new(groups, query, CurrentOf(snapshot), snapshot.Entries.Count);
    }

    private static double Match(string[] tokens, string name, string group) {
        double total = 0;
        foreach (var token in tokens) {
            var best = Math.Max(PlaceSearch.Score(token, name), PlaceSearch.Score(token, group) - GroupPenalty);
            if (double.IsNegativeInfinity(best))
                return best;
            total += best;
        }
        return total;
    }

    /// <summary>The row the number key chose (1 to 9), or null when no choosable row carries that number.</summary>
    public static AethernetRow? ForNumber(AethernetView view, int number) =>
        number is >= 1 and <= NumberKeys ? view.Choosable.FirstOrDefault(r => r.Number == number) : null;

    /// <summary>Moves the keyboard selection through the choosable rows. -1 means nothing is selected yet.</summary>
    public static int Move(AethernetView view, int selected, int delta) {
        var count = view.Choosable.Count;
        if (count == 0)
            return -1;
        if (selected < 0)
            return delta < 0 ? count - 1 : 0;
        return Math.Clamp(selected + delta, 0, count - 1);
    }

    /// <summary>Where the keyboard selection starts after the filter changes: the best match, or nothing for an empty filter.</summary>
    public static int Start(AethernetView view) => view.Filtered && view.Choosable.Count > 0 ? 0 : -1;

    /// <summary>The selected row's index in the choosable list, or -1 when the row is no longer there.</summary>
    public static int Find(AethernetView view, uint aetheryteId) {
        for (var i = 0; i < view.Choosable.Count; i++)
            if (view.Choosable[i].Entry.AetheryteId == aetheryteId)
                return i;
        return -1;
    }
}
