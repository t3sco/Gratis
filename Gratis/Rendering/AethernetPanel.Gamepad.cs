using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using System.Text;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

internal readonly record struct AethernetGamepadInput(bool Confirm, bool Cancel, int ViewStep, int Vertical,
    int Horizontal, bool Down, bool Left, int Zoom, Vector2 Pan, string ViewControls, string ZoomControls);

public sealed partial class AethernetPanel {
    private enum GamepadTab { Destinations, Map, Search }
    private AethernetGamepadInput? gamepadInput;
    private GamepadTab gamepadTab;
    private bool controllerFocused = true, mapStickActive;
    private uint? submitMapSelection;
    private int mapMarkersFrame = -1;
    private int searchCharacter;
    private long searchCharacterRevision = -1;
    private string[] searchCharacters = [];

    internal void DrawGamepad(MapDrawingConfig config, double now, AethernetGamepadInput input) {
        gamepadInput = input;
        try { Draw(config, now); }
        finally { gamepadInput = null; }
    }

    private void UpdateInputFocus(AethernetGamepadInput input) {
        var io = ImGui.GetIO();
        var mouse = ImGui.IsWindowHovered(ImGuiHoveredFlags.RootAndChildWindows)
            && (io.MouseDelta != Vector2.Zero || io.MouseWheel != 0 || ImGui.IsMouseClicked(ImGuiMouseButton.Left));
        var keyboard = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)
            && (io.InputQueueCharacters.Size != 0 || ImGui.IsKeyPressed(ImGuiKey.Escape, false)
                || ImGui.IsKeyPressed(ImGuiKey.Tab, false) || ImGui.IsKeyPressed(ImGuiKey.Backspace)
                || ImGui.IsKeyPressed(ImGuiKey.Enter, false) || ImGui.IsKeyPressed(ImGuiKey.KeypadEnter, false)
                || ImGui.IsKeyPressed(ImGuiKey.UpArrow) || ImGui.IsKeyPressed(ImGuiKey.DownArrow));
        var stick = input.Pan != Vector2.Zero;
        if (input.Confirm || input.Cancel || input.ViewStep != 0 || input.Vertical != 0 || input.Horizontal != 0
            || GamepadMap && input.Zoom != 0) {
            controllerFocused = true;
        }
        else if (mouse || keyboard) {
            controllerFocused = false;
            cropSelectionFor = 0;
        }
        else if (GamepadMap && stick && !mapStickActive) {
            controllerFocused = true;
        }
        mapStickActive = stick;
    }

    private bool HandleGamepad(AethernetGamepadInput input, bool hasMap) {
        if (!hasMap && gamepadTab == GamepadTab.Map)
            gamepadTab = GamepadTab.Destinations;
        if (input.Cancel) {
            Dismiss();
            return true;
        }
        var tabStep = input.ViewStep;
        if (tabStep != 0) {
            gamepadTab = (GamepadTab)(((int)gamepadTab + tabStep + 3) % 3);
            if (!hasMap && gamepadTab == GamepadTab.Map)
                gamepadTab = tabStep > 0 ? GamepadTab.Search : GamepadTab.Destinations;
            if (gamepadTab == GamepadTab.Search)
                HandleGamepadSearch(default);
            else if (gamepadTab == GamepadTab.Map && !SelectedMapMarker())
                MoveSelection(1, markersOnly: true, fromStart: true);
            return true;
        }
        if (gamepadTab == GamepadTab.Search)
            return HandleGamepadSearch(input);
        var map = gamepadTab == GamepadTab.Map;
        var needsSelection = map ? !SelectedMapMarker() : SelectedIndex < 0;
        if (needsSelection && !map && input.Vertical == 0 && !input.Confirm
            && view.Current is { HousingAethernetId: not 0, MapId: not 0 } current) {
            var local = AethernetModel.FirstOnMap(view, current.MapId);
            if (local >= 0)
                SelectByNavigation(local);
            return false;
        }
        if (input.Vertical != 0 || needsSelection) {
            MoveSelection(input.Vertical == 0 ? 1 : input.Vertical, markersOnly: map, fromStart: needsSelection);
            return input.Vertical != 0 || input.Confirm;
        }
        if (!input.Confirm)
            return false;
        if (CanChoose) {
            if (map) {
                if (mapMarkersFrame == ImGui.GetFrameCount() - 1
                    && drawnMarkers.Any(marker => marker.Row.Entry.DestinationId == selectedId))
                    submitMapSelection = selectedId;
            }
            else {
                submitSelection = selectionVisibleFrame == ImGui.GetFrameCount() - 1;
                scrollToSelected = true;
            }
        }
        return true;
    }

    private bool SelectedMapMarker() => SelectedIndex is >= 0 and var index && HasMapMarker(view.Choosable[index]);

    private bool HasMapMarker(AethernetRow row) => row.Entry is { MapId: not 0, World: { } world }
        && Map?.Info(row.Entry.MapId) is { } map && AethernetMapLayout.Uv(world, map) is not null;

    private bool HandleGamepadSearch(AethernetGamepadInput input) {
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
            return false;
        var step = input.Horizontal;
        if (step != 0)
            searchCharacter = (searchCharacter + step + searchCharacters.Length) % searchCharacters.Length;
        else if (input.Down)
            query = "";
        else if (input.Vertical < 0)
            DeleteFilterCharacter();
        else if (input.Confirm) {
            var character = searchCharacters[searchCharacter];
            if (Encoding.UTF8.GetByteCount(query) + Encoding.UTF8.GetByteCount(character) < FilterCapacity)
                query += character;
        }
        else
            return false;
        Refresh();
        return true;
    }

    private void DeleteFilterCharacter() {
        if (query.Length != 0)
            query = query[..StringInfo.ParseCombiningCharacters(query)[^1]];
    }

    private static void AddCharacters(SortedSet<string> characters, string text) {
        var elements = StringInfo.GetTextElementEnumerator(text);
        while (elements.MoveNext()) {
            var character = elements.GetTextElement();
            if (!string.IsNullOrWhiteSpace(character))
                characters.Add(character);
        }
    }

    private void DrawGamepadTitleHint(ImDrawListPtr list, AethernetGamepadInput input, Vector2 origin,
        float left, float right, float scale) {
        var width = right - left;
        if (width <= 0)
            return;
        using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * scale, ChromeFontRole.Body)?.Push();
        var label = $"{gamepadTab} · {input.ViewControls} Switch view";
        using var fallback = TextDrawing.PushFallback(label);
        if (TextDrawing.Measure(label).X > width)
            label = ChromeControls.FitLabel($"{input.ViewControls} · {gamepadTab}", width);
        var size = TextDrawing.Measure(label);
        var at = origin + new Vector2(right - size.X, (CloseSize * scale - size.Y) / 2);
        TextDrawing.Draw(list, at, ImGui.GetColorU32(GratisTheme.Secondary), label);
    }

    private void DrawGamepadSearchHint(float width, float scale) {
        var character = searchCharacters.Length == 0 ? "" : searchCharacters[searchCharacter];
        if (character == " ")
            character = "space";
        var at = ImGui.GetCursorScreenPos() + new Vector2(4 * scale);
        using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * scale, ChromeFontRole.Body)?.Push();
        var label = $"← {character} → · Confirm Add · ↑ Delete · ↓ Clear";
        using var fallback = TextDrawing.PushFallback(label);
        var hint = ChromeControls.FitLabel(label, width - 8 * scale);
        TextDrawing.Draw(ImGui.GetWindowDrawList(), at, ImGui.GetColorU32(GratisTheme.Secondary), hint);
        ImGui.Dummy(new(0, ImGui.GetTextLineHeight() + 4 * scale));
    }

    private void DrawGamepadMapHint(ImDrawListPtr list, Vector2 min, Vector2 max, Vector4 resetBounds, float scale) {
        if (!GamepadMap || !GamepadSelection || gamepadInput is not { } input)
            return;
        var right = max.X - 8 * scale;
        var left = min.X + 8 * scale;
        if (resetBounds.Z > resetBounds.X)
            left = MathF.Max(left, resetBounds.Z + 6 * scale);
        var face = PillFaces.PinLabel;
        using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.SmallTextSize * scale, ChromeFontRole.Body)?.Push();
        var label = $"{input.ZoomControls} Zoom · Stick Pan · ← Reset";
        using var fallback = TextDrawing.PushFallback(label);
        var hint = ChromeControls.FitLabel(label, right - left - face.Padding.X * scale);
        if (hint.Length == 0)
            return;
        var size = Pill.Measure(hint, face, scale);
        Pill.Draw(list, new(right - size.X, max.Y - size.Y - 8 * scale), hint, face, scale, GratisTheme.Secondary);
    }

    private bool GamepadMap => gamepadInput is not null && gamepadTab == GamepadTab.Map;
    private bool GamepadSelection => gamepadInput is not null && controllerFocused;

    private void PanGamepadMap(Vector2 size, Vector4 crop, float deltaTime) {
        if (gamepadInput is not { } input)
            return;
        if (input.Left) {
            mapView.Reset();
            return;
        }
        if (input.Pan != Vector2.Zero)
            mapView.Pan(input.Pan * (MathF.Min(deltaTime, .1f) * MathF.Min(size.X, size.Y)), size, crop);
        if (input.Zoom != 0)
            mapView.Zoom(input.Zoom, new Vector2(.5f), crop);
    }
}
