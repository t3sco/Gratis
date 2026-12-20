using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

internal readonly record struct AethernetGamepadInput(bool Confirm, bool Cancel);

public sealed partial class AethernetPanel {
    private enum GamepadTab { Destinations, Map, Search }
    private AethernetGamepadInput? gamepadInput;
    private GamepadTab gamepadTab;
    private int searchCharacter;
    private long searchCharacterRevision = -1;
    private string[] searchCharacters = [];

    internal void DrawGamepad(MapDrawingConfig config, double now, AethernetGamepadInput input, bool firstFrame) {
        if (firstFrame) {
            gamepadTab = GamepadTab.Destinations;
            hasSelection = false;
            selectionVisibleFrame = -1;
        }
        gamepadInput = input;
        try { Draw(config, now); }
        finally { gamepadInput = null; }
    }

    private void HandleGamepad(AethernetGamepadInput input, bool hasMap) {
        submitSelection = false;
        visibleNumbers = 0;
        if (!hasMap && gamepadTab == GamepadTab.Map)
            gamepadTab = GamepadTab.Destinations;
        if (input.Cancel) {
            if (gamepadTab == GamepadTab.Destinations)
                Dismiss();
            else
                gamepadTab = GamepadTab.Destinations;
            return;
        }
        var tabStep = Step(ImGuiKey.GamepadL1, ImGuiKey.GamepadR1, repeat: false);
        if (tabStep != 0) {
            gamepadTab = (GamepadTab)(((int)gamepadTab + tabStep + 3) % 3);
            if (!hasMap && gamepadTab == GamepadTab.Map)
                gamepadTab = tabStep > 0 ? GamepadTab.Search : GamepadTab.Destinations;
            return;
        }
        if (gamepadTab == GamepadTab.Search) {
            HandleGamepadSearch(input.Confirm);
            return;
        }
        var step = Step(ImGuiKey.GamepadDpadUp, ImGuiKey.GamepadDpadDown);
        if (step != 0 || SelectedIndex < 0) {
            MoveSelection(step == 0 ? 1 : step);
            return;
        }
        if (input.Confirm && CanChoose && selectionVisibleFrame == ImGui.GetFrameCount() - 1) {
            submitSelection = gamepadTab != GamepadTab.Map
                || drawnMarkers.Any(marker => marker.Row.Entry.AetheryteId == selectedId);
            scrollToSelected = true;
        }
    }

    private static int Step(ImGuiKey negative, ImGuiKey positive, bool repeat = true)
        => (ImGui.IsKeyPressed(positive, repeat) ? 1 : 0) - (ImGui.IsKeyPressed(negative, repeat) ? 1 : 0);

    private void HandleGamepadSearch(bool confirm) {
        if (source.Snapshot is { } snapshot && searchCharacterRevision != snapshot.Revision) {
            var characters = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var entry in snapshot.Entries) {
                AddCharacters(characters, entry.Name);
                AddCharacters(characters, entry.Group);
            }
            searchCharacters = characters.Append(" ").ToArray();
            searchCharacterRevision = snapshot.Revision;
            searchCharacter = Math.Min(searchCharacter, searchCharacters.Length - 1);
        }
        if (searchCharacters.Length == 0)
            return;
        var step = Step(ImGuiKey.GamepadDpadLeft, ImGuiKey.GamepadDpadRight);
        if (step != 0)
            searchCharacter = (searchCharacter + step + searchCharacters.Length) % searchCharacters.Length;
        else if (ImGui.IsKeyPressed(ImGuiKey.GamepadDpadDown, false))
            query = "";
        else if (ImGui.IsKeyPressed(ImGuiKey.GamepadDpadUp) && query.Length != 0)
            query = query[..StringInfo.ParseCombiningCharacters(query)[^1]];
        else if (confirm && query.Length + searchCharacters[searchCharacter].Length < FilterCapacity)
            query += searchCharacters[searchCharacter];
        Refresh();
    }

    private static void AddCharacters(SortedSet<string> characters, string text) {
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext()) {
            var character = elements.GetTextElement();
            if (!string.IsNullOrWhiteSpace(character))
                characters.Add(character);
        }
    }

    private void DrawGamepadHint(float width, float scale) {
        var hint = gamepadTab switch {
            GamepadTab.Map => "↑↓ Stop · Stick Pan · Triggers Zoom · ← Reset",
            GamepadTab.Search => "←→ Letter · Confirm Add · ↑ Delete · ↓ Clear",
            _ => "↑↓ Stop · Confirm Travel · Cancel Close",
        };
        var list = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var ink = ImGui.GetColorU32(GratisTheme.Secondary);
        using (MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * scale, ChromeFontRole.Body)?.Push()) {
            var title = gamepadTab == GamepadTab.Destinations ? "Destinations" : gamepadTab.ToString();
            var first = $"Shoulders: switch view   ·   {title}";
            var line = ImGui.GetTextLineHeight();
            TextDrawing.Draw(list, at, ink, ChromeControls.FitLabel(first, width));
            TextDrawing.Draw(list, at + new Vector2(0, line), ink, ChromeControls.FitLabel(hint, width));
            ImGui.Dummy(new(0, 2 * line + 4 * scale));
        }
    }

    private void DrawGamepadSearch(float width, float scale) {
        var value = searchCharacters.Length == 0 ? "" : searchCharacters[searchCharacter];
        var character = value == " " ? "space" : value;
        var text = $"‹ {character} ›   {query}";
        var at = ImGui.GetCursorScreenPos();
        var size = new Vector2(width, FieldHeight * scale);
        var list = ImGui.GetWindowDrawList();
        list.AddRect(at, at + size, ImGui.GetColorU32(GratisTheme.Crystal), GratisTheme.Radius.Control * scale);
        using (MapDrawContext.Current.GetChromeFont(GratisTheme.TextSize * scale, ChromeFontRole.Body)?.Push())
            TextDrawing.Draw(list, at + new Vector2(8 * scale, (size.Y - ImGui.GetTextLineHeight()) / 2),
                ImGui.GetColorU32(GratisTheme.Primary), ChromeControls.FitLabel(text, width - 16 * scale));
        ImGui.Dummy(size);
        FilterBounds = ItemBounds();
    }

    private bool GamepadMap => gamepadInput is not null && gamepadTab == GamepadTab.Map;

    private void PanGamepadMap(Vector2 size, Vector4 crop, float deltaTime) {
        if (ImGui.IsKeyPressed(ImGuiKey.GamepadDpadLeft, false)) {
            mapView.Reset();
            return;
        }
        var pan = new Vector2(
            (ImGui.IsKeyDown(ImGuiKey.GamepadLStickLeft) ? 1 : 0) - (ImGui.IsKeyDown(ImGuiKey.GamepadLStickRight) ? 1 : 0),
            (ImGui.IsKeyDown(ImGuiKey.GamepadLStickUp) ? 1 : 0) - (ImGui.IsKeyDown(ImGuiKey.GamepadLStickDown) ? 1 : 0));
        if (pan != Vector2.Zero)
            mapView.Pan(Vector2.Normalize(pan) * (MathF.Min(deltaTime, .1f) * MathF.Min(size.X, size.Y)), size, crop);
        var zoom = Step(ImGuiKey.GamepadL2, ImGuiKey.GamepadR2);
        if (zoom != 0)
            mapView.Zoom(zoom, new Vector2(.5f), crop);
    }
}
