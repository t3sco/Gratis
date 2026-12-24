using System;
using System.Collections.Generic;

namespace Gratis.Rendering;

public partial class MapDrawingConfig {
    public bool QuestLogOpenWithMap = false;
    public bool QuestLogPinned = false;
    public bool QuestLogKeepOpenOnShow = false;
    public bool QuestLogRememberSearch = false;
    public float QuestLogWidth = 320;
    public bool QuestLogReplaceJournal = false;
    public bool QuestLogShowLocked = false;
    public Dictionary<ulong, Dictionary<uint, QuestLogListPreference>> QuestLogAcceptedListPreferences = [];

    internal IReadOnlyDictionary<uint, QuestLogListPreference>? GetAcceptedListPreferences(ulong character) =>
        character == 0 ? null : QuestLogAcceptedListPreferences?.GetValueOrDefault(character);

    internal bool ToggleAcceptedListPreference(ulong character, uint questId, QuestLogListPreference flag) {
        if (character == 0)
            return false;
        QuestLogAcceptedListPreferences ??= [];
        if (QuestLogAcceptedListPreferences.GetValueOrDefault(character) is not { } quests)
            QuestLogAcceptedListPreferences[character] = quests = [];
        var preference = quests.GetValueOrDefault(questId) ^ flag;
        if (preference == QuestLogListPreference.None) {
            quests.Remove(questId);
            if (quests.Count == 0)
                QuestLogAcceptedListPreferences.Remove(character);
        }
        else
            quests[questId] = preference;
        return true;
    }

    public float EffectiveQuestLogWidth => Math.Clamp(float.IsFinite(QuestLogWidth) ? QuestLogWidth : 320, 240, 440);
    public void ResetQuestLog() {
        QuestLogOpenWithMap = false;
        QuestLogPinned = false;
        QuestLogKeepOpenOnShow = false;
        QuestLogRememberSearch = false;
        QuestLogWidth = 320;
        QuestLogReplaceJournal = false;
        QuestLogShowLocked = false;
    }
}
