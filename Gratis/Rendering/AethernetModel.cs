using System;
using System.Collections.Generic;
using System.Linq;
using Gratis.Controllers;

namespace Gratis.Rendering;

public enum AethernetStatus { Available, Current, Unattuned, Unusable }

public sealed record AethernetRow(AethernetEntry Entry, AethernetStatus Status, string Reason, int Number, string Display = "") {
    public bool Enabled => Status == AethernetStatus.Available;
    public string Shown => Display.Length > 0 ? Display : Entry.Name;
}

public sealed record AethernetGroup(string Title, IReadOnlyList<AethernetRow> Rows);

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
    public IReadOnlyList<AethernetRow> Choosable { get; }
    public string Query { get; }
    public AethernetEntry? Current { get; }
    public int Total { get; }
    public bool Filtered => Query.Length > 0;
}

public static class AethernetModel {
    public const string OtherGroup = "Other";
    public const string CurrentReason = "You are here";
    public const string UnattunedReason = "Not attuned";
    public const string UnusableReason = "Unavailable";
    public const int NumberKeys = 9;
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
        var order = new List<string>();
        foreach (var item in scored)
            if (!order.Contains(item.Group))
                order.Add(item.Group);
        var buckets = order.Select(title => (Title: title,
            Items: scored.Where(i => i.Group == title).ToList())).ToList();
        if (tokens.Length > 0) {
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

    public static AethernetRow? ForNumber(AethernetView view, int number) =>
        number is >= 1 and <= NumberKeys ? view.Choosable.FirstOrDefault(r => r.Number == number) : null;

    public static int Move(AethernetView view, int selected, int delta) {
        var count = view.Choosable.Count;
        if (count == 0)
            return -1;
        if (selected < 0)
            return delta < 0 ? count - 1 : 0;
        return Math.Clamp(selected + delta, 0, count - 1);
    }

    public static int Start(AethernetView view) => view.Filtered && view.Choosable.Count > 0 ? 0 : -1;

    internal static int FirstOnMap(AethernetView view, uint mapId) {
        for (var i = 0; i < view.Choosable.Count; i++)
            if (view.Choosable[i].Entry.MapId == mapId)
                return i;
        return -1;
    }

    public static int Find(AethernetView view, uint destinationId) {
        for (var i = 0; i < view.Choosable.Count; i++)
            if (view.Choosable[i].Entry.DestinationId == destinationId)
                return i;
        return -1;
    }
}
