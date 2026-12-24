using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class QuestLogPanel {
    private ulong CurrentAcceptedListCharacter => snapshot.Status == QuestLogStatus.Ready
        && source?.AcceptedListCharacter == snapshot.AcceptedListCharacter ? snapshot.AcceptedListCharacter : 0;

    private void ResetCharacter() {
        if (character != 0)
            OnClose();
        character = snapshot.Character;
        acceptedListCharacter = snapshot.AcceptedListCharacter;
        query = "";
        collapsed.Clear();
        selected = 0;
    }

    private void DrawAcceptedListSection(string label, QuestLogQuest[] quests, float width, float top, float s,
        bool showHeading, bool hidden = false) {
        if (quests.Length == 0)
            return;
        if (showHeading) {
            SectionHeader.Draw(label, SectionFaces.Detail, s);
            ImGui.Dummy(new(0, GratisTheme.Gap * s));
        }
        foreach (var quest in quests)
            DrawRow(quest, width, top, s, hiddenInGratis: hidden);
    }

    private void DrawAcceptedListActions(QuestLogQuest quest, float s, float height) {
        if (Tab != QuestLogTab.Accepted)
            return;
        var owner = CurrentAcceptedListCharacter;
        if (owner == 0 || !snapshot.Quests.Any(q => q.RowId == quest.RowId))
            return;
        var context = MapDrawContext.Current;
        var preference = context.Config.GetAcceptedListPreferences(owner)?.GetValueOrDefault(quest.RowId)
            ?? QuestLogListPreference.None;
        var hidden = (preference & QuestLogListPreference.Hidden) != 0;
        var pinned = (preference & QuestLogListPreference.Pinned) != 0;
        var pinLabel = pinned ? "Unpin in Gratis" : "Pin in Gratis";
        var hideLabel = hidden ? "Unhide in Gratis" : "Hide in Gratis";
        var width = ImGui.GetContentRegionAvail().X;
        var gap = GratisTheme.Gap * s;
        using var font = context.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
        var halfWidth = (width - gap) / 2;
        var paired = !hidden && halfWidth >= MathF.Max(TextDrawing.Measure(pinLabel).X,
            TextDrawing.Measure(hideLabel).X) + 8 * s;
        var buttonSize = new Vector2(MathF.Max(1, paired ? halfWidth : width), height);
        var togglePin = !hidden && DrawAcceptedListAction("##quest-list-pin", pinLabel, buttonSize, s);
        if (paired)
            ImGui.SameLine(0, gap);
        var toggleHide = DrawAcceptedListAction("##quest-list-hide", hideLabel, buttonSize, s);
        if ((togglePin || toggleHide) && DetailOpen && CurrentAcceptedListCharacter == owner
            && context.Config.ToggleAcceptedListPreference(owner, quest.RowId,
                toggleHide ? QuestLogListPreference.Hidden : QuestLogListPreference.Pinned)) {
            presentation.InvalidateFilter();
            context.SaveConfig();
        }
    }

    private static bool DrawAcceptedListAction(string id, string label, Vector2 size, float s) {
        var shown = ChromeControls.FitLabel(label, size.X - 8 * s);
        var clicked = ActionButton.Draw(id, shown, new(ActionFaces.QuestMap, Size: size));
        if (shown != label)
            ChromeControls.Tooltip(label);
        return clicked;
    }
}
