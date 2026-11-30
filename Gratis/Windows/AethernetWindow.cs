using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using WindowSizeConstraints = Dalamud.Interface.Windowing.WindowSizeConstraints;
using Gratis.Compat.Window;
using Gratis.Controllers;
using Gratis.Rendering;

namespace Gratis.Windows;

/// <summary>
/// The Gratis aethernet window: a separate window that replaces the game's own aethernet list. It opens and closes by
/// itself, driven by <see cref="IAethernetSource.Open"/> (and the "Use Gratis aethernet window" setting, PvP and the
/// player's own close), and the game remembers where the player put it like any other Gratis window. It draws its own
/// glass surface. In the Classic look it never shows, so the game's own list stays, as with the Journal replacement.
/// </summary>
public sealed class AethernetWindow : Window {
    // The window grew a map pane. A new id gives it the new default size once; the game keeps the old id's saved size,
    // which is too narrow to show the pane, and the player's own resizing from here on is remembered as before.
    public const string WindowId = "###GratisAethernetWindow2";
    private readonly AethernetSpotlight spotlight = new();
    private readonly AethernetMapArt art = new();
    private SettingsTheme? theme;

    public AethernetWindow(IAethernetSource source, IAethernetTravel travel)
        : base(AethernetPanel.WindowTitle + WindowId,
            new Vector2(AethernetPanel.MinWidth, AethernetPanel.MinHeight)) {
        Panel = new AethernetPanel(source, travel) { Highlight = Highlight, Map = art, GuideTarget = GuidedStop };
        DisableWindowSounds = true;
        RespectCloseHotkey = false;
        SizeCondition = ImGuiCond.FirstUseEver;
        PositionCondition = ImGuiCond.FirstUseEver;
    }

    public AethernetPanel Panel { get; }

    /// <summary>True while the window is up, so the game's own list may be hidden. False the moment it is not.</summary>
    public bool Showing { get; private set; }

    public override void PreOpenCheck() {
        Showing = Panel.Update(System.SystemConfig, MapDrawContext.Current.IsPvP, ImGui.GetTime());
        IsOpen = Showing;
    }

    public override void PreDraw() {
        var config = System.SystemConfig;
        var scale = ImGuiHelpers.GlobalScale;
        var viewport = ImGuiHelpers.MainViewport;
        Flags = AethernetPanel.GratisFlags;
        SizeConstraints = new WindowSizeConstraints {
            MinimumSize = new Vector2(AethernetPanel.MinWidth, AethernetPanel.MinHeight) * scale,
            MaximumSize = new Vector2(float.PositiveInfinity),
        };
        Size = AethernetPanel.SizeWithMap(scale);
        Position = viewport.Pos + AethernetPanel.DefaultPosition(viewport.Size, config.WindowPosition - viewport.Pos,
            config.WindowSize, scale, withMap: true);
        theme = SettingsTheme.Push(config);
        AethernetPanel.PushStyle();
    }

    public override void PostDraw() {
        AethernetPanel.PopStyle();
        theme?.Pop();
        theme = null;
    }

    protected override void DrawContents() => Panel.Draw(System.SystemConfig, ImGui.GetTime());

    /// <summary>Lets go of the map highlight; call when the plugin unloads.</summary>
    public void Release() {
        Panel.Release();
        art.Dispose();
        if (System.MapRenderer is { } renderer)
            spotlight.Release(renderer.Frame, ImGui.GetTime());
    }

    // The destination a guided journey (the map's "Guide me" aethernet steps) wants chosen next. By aetheryte id, the id
    // the list's own entries carry. Read only; the window never acts on it.
    private static uint? GuidedStop() => TravelIntegration.Assistance.GuideTarget is { AetheryteId: not 0 } stop
        ? stop.AetheryteId : null;

    private void Highlight(AethernetEntry? entry) {
        if (System.MapRenderer is null)
            return;
        spotlight.Show(System.MapRenderer.Frame, entry, ImGui.GetTime());
    }
}
