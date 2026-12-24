using System;
using System.Collections.Generic;
using System.Numerics;
using System.Threading.Tasks;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public sealed partial class QuestLogPanel {
    private readonly List<Vector4> rewardBounds = [];
    private readonly ItemTooltipDrawing itemTooltip = new();
    public IReadOnlyList<Vector4> RewardBounds => rewardBounds;
    public Vector4 RewardMenuBounds => itemTooltip.MenuBounds;
    private const string AbandonLabel = "Abandon", ConfirmLabel = "Confirm abandon";
    private Task<bool>? journalOpen;
    private ulong journalOpenCharacter;

    private readonly record struct Footer(string MapLabel, bool ShowNote, float MapWidth, float AbandonWidth,
        bool Stacked, float Height);

    private Footer MeasureFooter(QuestLogQuest quest, float width, float s) {
        const string unavailable = "No map destination";
        var label = quest.Targets.Count > 0 ? "Show on map"
            : quest.DestinationNote.Length > 0 ? quest.DestinationNote : unavailable;
        var gap = 8 * s;
        var inset = 2 * gap;
        var showNote = quest.Targets.Count == 0 && quest.DestinationNote.Length > 0
            && (label.Contains('\n') || TextDrawing.Measure(label).X + inset > width);
        if (showNote) label = unavailable;
        var height = 56 * s;
        if (!quest.CanAbandon || source == null)
            return new(label, showNote, width, 0, false, height);

        var minimum = MathF.Max(TextDrawing.Measure(AbandonLabel).X, TextDrawing.Measure(ConfirmLabel).X) + inset;
        var maximum = width - gap - TextDrawing.Measure(label).X - inset;
        if (minimum > maximum)
            return new(label, showNote, width, width, true, height + GratisTheme.ControlHeight * s + gap);
        var abandon = Math.Clamp(MathF.Round(MathF.Min(width * .42f, 150 * s)), minimum, maximum);
        return new(label, showNote, width - gap - abandon, abandon, false, height);
    }

    private void DrawDetailContent(QuestLogQuest quest, uint viewedMapId, float s) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.QuestSummary);
        rewardBounds.Clear();
        if (DetailOpen) itemTooltip.Prepare(quest.RowId, quest.Rewards, source?.Items);
        var text = presentation.For(quest);
        var context = MapDrawContext.Current;
        var start = ImGui.GetCursorScreenPos();
        var area = ImGui.GetContentRegionAvail();
        var width = area.X;
        var footer = MeasureFooter(quest, width, s);
        var target = QuestTargetSelection.Choose(quest.Targets, viewedMapId);
        var titleWidth = MathF.Max(1, width - 36 * s);
        float titleHeight;
        using (context.GetChromeFont(24 * s, ChromeFontRole.Title)?.Push())
            titleHeight = ImGui.CalcTextSize(quest.Name, false, titleWidth).Y;
        var compact = area.Y < titleHeight + footer.Height + 152 * s;
        var tiny = area.Y < 96 * s;
        var close = (tiny ? 24 : 30) * s;
        var bar = (tiny ? 24 : GratisTheme.ControlHeight) * s;
        var gap = (tiny ? GratisTheme.Grid : GratisTheme.Gap) * s;
        ImGui.SetCursorScreenPos(start + new Vector2(MathF.Max(0, width - close), compact ? (bar - close) / 2 : 0));
        if (ChromeControls.IconButton("##quest-detail-close", GratisIcons.X,
            Layout.DetailOverlay ? "Back to Quest Log\nEsc" : "", new(close)))
            CloseDetail();
        DetailCloseBounds = ItemBounds();
        ImGui.SetCursorScreenPos(start);
        if (compact) {
            var mapWidth = MathF.Max(1, width - close - gap);
            var label = footer.MapLabel;
            if (TextDrawing.Measure(label).X + 8 * s > mapWidth)
                label = target == null ? "No map" : "Show map";
            DrawMapAction(quest, target, label, new(mapWidth, bar), s);
            ImGui.SetCursorScreenPos(start + new Vector2(0, bar + gap));
        }
        else {
            using (context.GetChromeFont(24 * s, ChromeFontRole.Title)?.Push()) {
                ImGui.PushTextWrapPos(ImGui.GetCursorPos().X + titleWidth);
                ImGui.TextWrapped(quest.Name);
                ImGui.PopTextWrapPos();
            }
            ImGui.Dummy(new(0, 4 * s));
            DetailChips(quest, s);
            DetailDivider(s);
        }
        var bodyTop = ImGui.GetCursorScreenPos().Y;
        var remaining = ImGui.GetContentRegionAvail();
        var footerHeight = compact ? 0 : footer.Height;
        var footerY = bodyTop + remaining.Y - footerHeight;
        var bodyHeight = MathF.Max(1, remaining.Y - footerHeight - (compact ? 0 : 8 * s));
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, Vector2.Zero);
        UiMotion.Child(text.ChildId, new(remaining.X, bodyHeight), ImGuiWindowFlags.NoBackground);
        try {
            using var motion = new UiMotion.VisualScope(ImGui.GetWindowDrawList(), ImGui.GetWindowPos(), detailOpacity,
                UiMotion.Full ? new Vector2((1 - detailOpacity) * 18 * s, 0) : Vector2.Zero);
            var scroll = UiMotion.ScrollList(resetDetailScroll);
            if (resetDetailScroll && ImGui.GetScrollY() > 0)
                ImGui.SetScrollY(0);
            resetDetailScroll = false;
            if (compact) {
                using (context.GetChromeFont(GratisTheme.TravelTitleSize * s, ChromeFontRole.Title)?.Push())
                    ImGui.TextWrapped(quest.Name);
                DetailChips(quest, s);
                DetailDivider(s);
            }
            if (Tab == QuestLogTab.Accepted && quest.CanOpenInJournal)
                DrawJournalAction(quest, s, bar);
            if (footer.ShowNote || compact && target == null && quest.DestinationNote.Length > 0)
                ImGui.TextWrapped(quest.DestinationNote);
            DrawAcceptedListActions(quest, s, bar);
            if (quest.StartNpc.Length > 0) {
                DetailHeading("WHERE", s);
                ImGui.TextWrapped(QuestLogTitleCase.Of(quest.StartNpc));
                if (quest.StartArea.Length > 0) {
                    ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.Secondary);
                    ImGui.TextWrapped(QuestLogTitleCase.Of(quest.StartArea));
                    ImGui.PopStyleColor();
                }
            }
            var accepted = Tab == QuestLogTab.Accepted && !quest.Completed;
            if (accepted)
                DrawObjectives(quest, context, s);
            else if (quest.Jobs.Length > 0 || quest.RequiredClass.Length > 0 || quest.Prerequisites.Length > 0) {
                DetailHeading("REQUIRES", s);
                if (quest.Jobs.Length > 0) DetailRow("Class", quest.Jobs, s);
                if (quest.RequiredClass.Length > 0) DetailRow("Job", quest.RequiredClass, s);
                if (quest.Prerequisites.Length > 0) ImGui.TextWrapped(quest.Prerequisites);
            }
            DrawRewards(quest.Rewards, text, s);
            if (DetailOpen) itemTooltip.Finish(source?.Items, s);
            if (quest.Description.Length > 0) {
                DetailHeading("DESCRIPTION", s);
                ImGui.TextWrapped(quest.Description);
            }
            if (!accepted)
                DrawObjectives(quest, context, s);
            if (compact && footer.AbandonWidth > 0) {
                DetailDivider(s);
                DrawAbandon(quest, text.Id, ImGui.GetContentRegionAvail().X, s, bar);
                var tail = Math.Clamp(bodyHeight - bar - 2, 0, GratisTheme.Grid * s);
                var bottom = ImGui.GetItemRectMax().Y + tail;
                if (ImGui.GetScrollY() > 0 && ImGui.GetScrollY() >= ImGui.GetScrollMaxY()
                    && ImGui.GetIO().MouseWheel <= 0 && bottom > ImGui.GetWindowDrawList().GetClipRectMax().Y + 1)
                    UiMotion.ScrollToItem(scroll, tail);
                ImGui.SetCursorScreenPos(new(ImGui.GetItemRectMin().X, bottom));
                ImGui.Dummy(Vector2.Zero);
            }
            else
                ImGui.Dummy(new(0, 8 * s));
        }
        finally { ImGui.EndChild(); ImGui.PopStyleVar(); }
        if (compact)
            return;
        ImGui.SetCursorScreenPos(new(start.X, footerY));
        DetailDivider(s);
        DrawMapAction(quest, target, footer.MapLabel, new(footer.MapWidth, bar), s);
        if (footer.AbandonWidth > 0) {
            if (footer.Stacked)
                ImGui.SetCursorScreenPos(new(start.X, DetailMapBounds.W + 8 * s));
            else ImGui.SameLine(0, 8 * s);
            DrawAbandon(quest, text.Id, footer.AbandonWidth, s, bar);
        }
    }

    private void DrawJournalAction(QuestLogQuest quest, float s, float height) {
        const string label = "Open in game Journal";
        var width = ImGui.GetContentRegionAvail().X;
        using var small = TextDrawing.Measure(label).X + 8 * s > width
            ? MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push() : null;
        if (!ActionButton.Draw("##quest-detail-game-journal", label,
            new(ActionFaces.QuestMap, Enabled: journalOpen == null, Size: new(width, height))) || !DetailOpen)
            return;
        abandonConfirm.Clear();
        journalOpenCharacter = snapshot.Character;
        journalOpen = source?.OpenInJournal(quest, journalOpenCharacter);
    }

    private void CheckJournalOpen() {
        if (journalOpen is not { IsCompleted: true } result) return;
        journalOpen = null;
        _ = result.Exception;
        if (snapshot.Character == journalOpenCharacter && (!result.IsCompletedSuccessfully || !result.Result))
            MapDrawContext.Current.ContextMenu.Notify("Could not open the game Journal for this quest.");
    }

    private void DrawMapAction(QuestLogQuest quest, Controllers.PlaceEntry? target, string label, Vector2 size, float s) {
        ImGui.PushID(target?.InteractionId ?? 0);
        var face = target == null
            ? ActionFaces.QuestMap with { Ink = Vector4.Lerp(GratisTheme.Secondary, GratisTheme.Primary, .32f),
                Fill = GratisTheme.Primary with { W = .04f } }
            : ActionFaces.QuestMap with { HoverInk = Vector4.Lerp(GratisTheme.WarmAccent, GratisTheme.Primary, .25f) };
        if (target == null) ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, 1);
        var clicked = ActionButton.Draw("##quest-detail-map", label,
            new(face, Enabled: target != null, Size: size));
        if (target == null) ImGui.PopStyleVar();
        if (target != null && (clicked || ImGui.IsItemClicked(ImGuiMouseButton.Right))) ShowOnMap(quest);
        DetailMapBounds = ItemBounds();
        ImGui.PopID();
        if (target == null)
            UnavailableDrawing.Control(quest.DestinationNote.Length > 0 ? quest.DestinationNote
                : UnavailableReason.Action(UnavailableAction.NoQuestDestination), s);
    }

    private static void DrawObjectives(QuestLogQuest quest, MapDrawContext context, float s) {
        if (quest.Objective.Length > 0) {
            DetailHeading("OBJECTIVES", s);
            using var objectiveFont = context.GetChromeFont(16 * s, ChromeFontRole.Chip)?.Push();
            ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.WarmAccent);
            ImGui.TextWrapped(quest.Objective);
            ImGui.PopStyleColor();
        }
        if (quest.Duty.Length > 0) {
            DetailHeading("DUTY", s);
            ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.Crystal);
            ImGui.TextWrapped(quest.Duty);
            ImGui.PopStyleColor();
        }
    }

    private readonly ArmedConfirm abandonConfirm = new();
    private int abandonFrame;
    public Vector4 DetailAbandonBounds { get; private set; }

    private void DrawAbandon(QuestLogQuest quest, string key, float width, float s, float height) {
        var list = ImGui.GetWindowDrawList();
        var start = ImGui.GetCursorScreenPos();
        var visible = start.Y >= list.GetClipRectMin().Y - 1 && start.Y + height <= list.GetClipRectMax().Y + 1
            && start.X >= list.GetClipRectMin().X - 1 && start.X + width <= list.GetClipRectMax().X + 1;
        var frame = ImGui.GetFrameCount();
        if (!visible || abandonFrame < frame - 1)
            abandonConfirm.Clear();
        abandonFrame = frame;
        using var small = TextDrawing.Measure(ConfirmLabel).X + 8 * s > width
            ? MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push() : null;
        var confirming = abandonConfirm.IsArmed(key);
        var clicked = ActionButton.Draw(confirming ? "##quest-detail-confirm" : "##quest-detail-abandon",
            confirming ? ConfirmLabel : AbandonLabel,
            new(confirming ? ActionFaces.QuestAbandonConfirm : ActionFaces.QuestAbandon,
                Enabled: visible, Size: new(width, height)));
        DetailAbandonBounds = visible ? ItemBounds() : default;
        if (!clicked || !DetailOpen || !visible)
            return;
        if (abandonConfirm.Click(key) && source?.Abandon(quest) == true)
            CloseDetail();
    }

    private static void DetailDivider(float s) {
        var p = ImGui.GetCursorScreenPos();
        ImGui.GetWindowDrawList().AddLine(p, p + new Vector2(ImGui.GetContentRegionAvail().X, 0),
            ImGui.GetColorU32(GratisTheme.Border), s);
        ImGui.Dummy(new(0, 2 * s));
    }

    private static void DetailRow(string label, string value, float s) {
        var start = ImGui.GetCursorScreenPos();
        var width = ImGui.GetContentRegionAvail().X;
        var list = ImGui.GetWindowDrawList();
        var valueSize = TextDrawing.Measure(value);
        bool stacked;
        using (MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
            var labelSize = TextDrawing.Measure(label);
            stacked = labelSize.X + valueSize.X + 12 * s > width;
            if (stacked) ImGui.TextColored(GratisTheme.Secondary, label);
            else TextDrawing.Draw(list, start + new Vector2(0, (valueSize.Y - labelSize.Y) / 2),
                ImGui.GetColorU32(GratisTheme.Secondary), label);
        }
        if (stacked) {
            ImGui.TextWrapped(value);
            return;
        }
        TextDrawing.Draw(list, start + new Vector2(width - valueSize.X, 0), ImGui.GetColorU32(GratisTheme.Primary), value);
        ImGui.Dummy(new(width, valueSize.Y));
    }

    private static void DetailHeading(string title, float s) =>
        SectionHeader.Draw(title, SectionFaces.Detail, s);

    private void DetailChips(QuestLogQuest quest, float s) {
        var x = ImGui.GetCursorScreenPos().X;
        var right = x + ImGui.GetContentRegionAvail().X;
        var first = true;
        void Chip(string label, Vector4 ink) {
            using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
            var width = TextDrawing.Measure(label).X + 12 * s;
            if (!first && ImGui.GetItemRectMax().X + 8 * s + width <= right) ImGui.SameLine(0, 8 * s);
            PaletteRowDrawing.Pill(ImGui.GetWindowDrawList(), ImGui.GetCursorScreenPos(), label, ink, s);
            ImGui.Dummy(new(width, 22 * s));
            first = false;
        }
        Chip(presentation.For(quest).Level, GratisTheme.WarmAccent);
        Chip(quest.Completed ? "Completed" : Tab == QuestLogTab.Unaccepted ? QuestLogText.Available : "Accepted",
            GratisTheme.Crystal);
        if (QuestLogFlags.ShowPriority(quest, Tab)) Chip(QuestLogFlags.PriorityLabel, GratisTheme.WarmAccent);
        if (QuestLogFlags.ShowHidden(quest, Tab)) Chip(QuestLogFlags.HiddenChip, GratisTheme.Secondary);
    }

    private void DrawRewards(QuestLogRewards? rewards, QuestLogPresentation.Text text, float s) {
        if (rewards == null || rewards.Gil == 0 && rewards.Exp is not > 0 && rewards.Items.Count == 0) return;
        DetailHeading("REWARDS", s);
        var metricRight = ImGui.GetCursorScreenPos().X + ImGui.GetContentRegionAvail().X;
        if (rewards.Gil > 0) RewardMetric(text.Gil, GratisTheme.WarmAccent, s);
        if (rewards.Exp is > 0) {
            if (rewards.Gil > 0) {
                var nextWidth = TextDrawing.Measure(text.Exp).X + 24 * s;
                if (ImGui.GetItemRectMax().X + nextWidth + 8 * s <= metricRight)
                    ImGui.SameLine(0, 8 * s);
            }
            RewardMetric(text.Exp, GratisTheme.Crystal, s);
        }
        DrawRewardGroup(rewards.Items, text.Counts, false, s);
        DrawRewardGroup(rewards.Items, text.Counts, true, s);
    }

    private static void RewardMetric(string text, Vector4 ink, float s) {
        var p = ImGui.GetCursorScreenPos();
        Pill.Draw(ImGui.GetWindowDrawList(), p, text, PillFaces.RewardMetric, s, ink);
    }

    private void DrawRewardGroup(IReadOnlyList<QuestLogRewardItem> items, string[] counts, bool optional, float s) {
        var count = 0;
        foreach (var item in items) if (item.Optional == optional) count++;
        if (count == 0) return;
        if (optional) {
            using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push();
            ImGui.TextColored(GratisTheme.Secondary, "Choose one");
        }
        var origin = ImGui.GetCursorScreenPos();
        var slot = 48 * s;
        var stride = slot + 8 * s;
        var columns = Math.Max(1, (int)((ImGui.GetContentRegionAvail().X + 8 * s) / stride));
        var index = 0;
        for (var i = 0; i < items.Count; i++) {
            var item = items[i];
            if (item.Optional != optional) continue;
            var p = origin + new Vector2(index % columns * stride, index / columns * stride);
            ImGui.SetCursorScreenPos(p);
            ImGui.PushID(i);
            ChromeControls.Button("##quest-reward", new(slot));
            rewardBounds.Add(ItemBounds());
            var list = ImGui.GetWindowDrawList();
            list.AddRectFilled(p, p + new Vector2(slot), ImGui.GetColorU32(GratisTheme.Crystal with { W = .06f }),
                GratisTheme.Radius.Control * s);
            list.AddRect(p, p + new Vector2(slot), ImGui.GetColorU32(GratisTheme.Border), GratisTheme.Radius.Control * s);
            var icon = MapDrawContext.Current.GetIcon(item.Icon);
            if (icon.Handle != default) list.AddImage(icon.Handle, p + new Vector2(4 * s), p + new Vector2(slot - 4 * s));
            using (MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * s, ChromeFontRole.Chip)?.Push()) {
                var label = counts[i];
                Pill.Draw(list, p + new Vector2(slot), label, PillFaces.RewardCount, s);
            }
            ChromeControls.Feedback(list, p, p + new Vector2(slot), fill: false);
            itemTooltip.Draw(item, source?.Items, s);
            ImGui.PopID();
            index++;
        }
        ImGui.SetCursorScreenPos(origin + new Vector2(0, (index + columns - 1) / columns * stride - 8 * s));
        ImGui.Dummy(Vector2.Zero);
    }
}
