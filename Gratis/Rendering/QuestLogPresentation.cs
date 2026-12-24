using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Gratis.Controllers;

namespace Gratis.Rendering;

internal sealed class QuestLogPresentation {
    internal sealed class Text(QuestLogQuest quest) {
        public readonly string Id = quest.RowId.ToString();
        public readonly string Level = $"Lv. {quest.Level}";
        public readonly string LevelNumber = quest.Level.ToString();
        public readonly string ChildId = "##quest-detail-body-" + quest.RowId;
        public readonly string Gil = $"{quest.Rewards?.Gil:N0} gil";
        public readonly string Exp = $"{quest.Rewards?.Exp:N0} EXP";
        public readonly string[] Counts = quest.Rewards?.Items.Select(i => i.Count.ToString()).ToArray() ?? [];
    }

    private QuestLogSnapshot? snapshot;
    private CultureInfo? culture;
    private readonly Dictionary<uint, QuestLogQuest> quests = [];
    private readonly Dictionary<QuestLogQuest, Text> texts = new(ReferenceEqualityComparer.Instance);
    private bool indexed;
    private string? query;
    private QuestLogTab tab;
    private bool showLocked;
    private IReadOnlyDictionary<uint, QuestLogListPreference>? preferences;
    public uint ScenarioId => snapshot?.CurrentScenarioQuestId ?? 0;
    public QuestLogQuest[] Filtered { get; private set; } = [];
    public (QuestBucket Bucket, QuestLogQuest[] Quests)[] Groups { get; private set; } = [];
    public QuestLogQuest[] Pinned { get; private set; } = [];
    public QuestLogQuest[] Hidden { get; private set; } = [];

    public void Update(QuestLogSnapshot next) {
        var currentCulture = CultureInfo.CurrentCulture;
        if (ReferenceEquals(snapshot, next) && ReferenceEquals(culture, currentCulture)
            && currentCulture.IsReadOnly && currentCulture.NumberFormat.IsReadOnly)
            return;
        snapshot = next;
        culture = currentCulture;
        query = null;
        quests.Clear();
        texts.Clear();
        indexed = false;
    }

    private void Add(IReadOnlyList<QuestLogQuest> entries) {
        foreach (var quest in entries)
            quests.TryAdd(quest.RowId, quest);
    }

    public QuestLogQuest? Find(uint id) {
        if (!indexed) {
            Add(snapshot!.Quests);
            Add(snapshot.Completed);
            Add(snapshot.Unaccepted);
            indexed = true;
        }
        return quests.GetValueOrDefault(id);
    }

    public Text For(QuestLogQuest quest) {
        if (!texts.TryGetValue(quest, out var text))
            texts.Add(quest, text = new(quest));
        return text;
    }

    public void InvalidateFilter() => query = null;

    public void Filter(string search, QuestLogTab currentTab, bool locked,
        IReadOnlyDictionary<uint, QuestLogListPreference>? acceptedPreferences = null) {
        if (currentTab != QuestLogTab.Accepted)
            acceptedPreferences = null;
        if (query == search && tab == currentTab && showLocked == locked
            && ReferenceEquals(preferences, acceptedPreferences))
            return;
        query = search;
        tab = currentTab;
        showLocked = locked;
        preferences = acceptedPreferences;
        Filtered = QuestLogModel.Filter(snapshot!, search, tab, locked);
        var ordinary = Filtered.AsEnumerable();
        Pinned = Hidden = [];
        if (preferences is { Count: > 0 }) {
            var sections = Filtered.ToLookup(q => SectionFor(preferences.GetValueOrDefault(q.RowId)));
            ordinary = sections[QuestLogListPreference.None];
            Pinned = QuestLogFlags.Order(sections[QuestLogListPreference.Pinned], ScenarioId);
            Hidden = QuestLogFlags.Order(sections[QuestLogListPreference.Hidden], ScenarioId);
        }
        Groups = QuestBuckets.Order.Select(bucket => {
            var rows = QuestLogFlags.Order(ordinary.Where(q => q.Bucket == bucket),
                bucket == QuestBucket.Scenario ? ScenarioId : 0);
            return (bucket, rows);
        }).Where(group => group.rows.Length > 0).ToArray();
    }

    private static QuestLogListPreference SectionFor(QuestLogListPreference preference) =>
        (preference & QuestLogListPreference.Hidden) != 0 ? QuestLogListPreference.Hidden
        : preference & QuestLogListPreference.Pinned;
}
