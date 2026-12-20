using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.GamePad;
using Dalamud.Game.Config;
using Dalamud.Interface.Utility;
using Dalamud.IoC;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using WindowSizeConstraints = Dalamud.Interface.Windowing.WindowSizeConstraints;
using Gratis.Compat.Window;
using Gratis.Controllers;
using Gratis.Rendering;

namespace Gratis.Windows;

public sealed class AethernetWindow : Window {
    public const string WindowId = "###GratisAethernetWindow2";
    private const long GamepadDrawTimeoutMs = 500;
    private readonly AethernetGame game;
    private readonly AethernetSpotlight spotlight = new();
    private readonly AethernetMapArt art = new();
    private SettingsTheme? theme;
    private long gamepadOpening = -1, gamepadDrawAt;
    private bool gamepadStarted, ownsGamepadNav, gamepadArmed;
    private (GamepadButtons Button, ImGuiKey Key) gamepadConfirm, gamepadCancel;
    [PluginService] private IGamepadState Gamepad { get; set; } = null!;
    [PluginService] private IGameConfig GameConfig { get; set; } = null!;
    private static readonly (SystemConfigOption Option, GamepadButtons Button, ImGuiKey Key)[] FaceButtons = [
        (SystemConfigOption.PadButton_Cross, GamepadButtons.South, ImGuiKey.GamepadFaceDown),
        (SystemConfigOption.PadButton_Circle, GamepadButtons.East, ImGuiKey.GamepadFaceRight),
        (SystemConfigOption.PadButton_Square, GamepadButtons.West, ImGuiKey.GamepadFaceLeft),
        (SystemConfigOption.PadButton_Triangle, GamepadButtons.North, ImGuiKey.GamepadFaceUp),
    ];

    public AethernetWindow(AethernetGame game)
        : base(AethernetPanel.WindowTitle + WindowId,
            new Vector2(AethernetPanel.MinWidth, AethernetPanel.MinHeight)) {
        this.game = game;
        Panel = new AethernetPanel(game, game) { Highlight = Highlight, Map = art, GuideTarget = GuidedStop };
        DisableWindowSounds = true;
        RespectCloseHotkey = false;
        SizeCondition = ImGuiCond.FirstUseEver;
        PositionCondition = ImGuiCond.FirstUseEver;
    }

    public AethernetPanel Panel { get; }

    public bool Showing { get; private set; }

    public override void Load() => PluginInterface.UiBuilder.HideUi += ReleaseGamepad;

    public override void PreOpenCheck() {
        Showing = Panel.Update(System.SystemConfig, MapDrawContext.Current.IsPvP, ImGui.GetTime());
        IsOpen = Showing;
        if (!Showing || !AethernetGame.GamepadMode)
            ReleaseGamepad();
    }

    public override void PreDraw() {
        var config = System.SystemConfig;
        var scale = ImGuiHelpers.GlobalScale;
        var viewport = ImGuiHelpers.MainViewport;
        Flags = AethernetPanel.GratisFlags;
        var gamepadMode = AethernetGame.GamepadMode;
        if (gamepadMode) {
            // The panel consumes gamepad presses itself, including Confirm on a destination.
            Flags |= ImGuiWindowFlags.NoNavInputs;
            if (gamepadOpening != game.Opening) {
                ReleaseGamepad();
                gamepadOpening = game.Opening;
                gamepadStarted = false;
                if (GamepadAvailable())
                    ImGui.SetNextWindowFocus();
            }
        }
        SizeConstraints = new WindowSizeConstraints {
            MinimumSize = AethernetPanel.MinimumSize(viewport.Size, gamepadMode),
            MaximumSize = new Vector2(float.PositiveInfinity),
        };
        Size = Vector2.Min(AethernetPanel.SizeWithMap(scale), viewport.Size);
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

    protected override void DrawContents() {
        var now = ImGui.GetTime();
        if (!AethernetGame.GamepadMode) {
            Panel.Draw(System.SystemConfig, now);
            return;
        }
        if (!GamepadAvailable() || !ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows)
            || gamepadStarted && GamepadStatus(game.Opening) != AethernetGamepadStatus.Ready) {
            gamepadStarted = true;
            ReleaseGamepad();
            return;
        }
        var firstFrame = !gamepadStarted;
        if (firstFrame) {
            gamepadStarted = true;
            gamepadConfirm = FaceButton(PadButtonValue.Accept, FaceButtons[0]);
            gamepadCancel = FaceButton(PadButtonValue.Cancel, FaceButtons[1]);
            if (!Gamepad.EnableGamepadNav) {
                Gamepad.EnableGamepadNav = true;
                ownsGamepadNav = Gamepad.EnableGamepadNav;
            }
        }
        if (!Gamepad.EnableGamepadNav) {
            ReleaseGamepad();
            return;
        }
        var input = new AethernetGamepadInput(gamepadArmed && ImGui.IsKeyPressed(gamepadConfirm.Key, false),
            gamepadArmed && ImGui.IsKeyPressed(gamepadCancel.Key, false));
        // A held Confirm from opening the game menu must be released before the first trip.
        gamepadArmed |= Gamepad.Raw(gamepadConfirm.Button) == 0 && Gamepad.Raw(gamepadCancel.Button) == 0
            && !ImGui.IsKeyDown(gamepadConfirm.Key) && !ImGui.IsKeyDown(gamepadCancel.Key);
        Panel.DrawGamepad(System.SystemConfig, now, input, firstFrame);
        if (Panel.IsDismissed || !game.Open || gamepadOpening != game.Opening || !Gamepad.EnableGamepadNav)
            ReleaseGamepad();
        else
            gamepadDrawAt = Environment.TickCount64;
    }

    private unsafe bool GamepadAvailable() {
        var device = (PadDevice*)Gamepad.GamepadInputAddress;
        return (ImGui.GetIO().BackendFlags & ImGuiBackendFlags.HasGamepad) != 0
            && device != null && device->ActiveGamepadDeviceIndex >= 0
            && device->ActiveGamepadDeviceIndex < device->GamepadDevices.Count;
    }

    private (GamepadButtons Button, ImGuiKey Key) FaceButton(
        PadButtonValue action, (SystemConfigOption Option, GamepadButtons Button, ImGuiKey Key) fallback) {
        foreach (var button in FaceButtons)
            if (GameConfig.TryGet(button.Option, out PadButtonValue value) && value == action)
                return (button.Button, button.Key);
        return (fallback.Button, fallback.Key);
    }

    internal AethernetGamepadStatus GamepadStatus(long opening) {
        if (gamepadOpening != opening || !gamepadStarted)
            return AethernetGamepadStatus.Waiting;
        return gamepadDrawAt != 0 && Environment.TickCount64 - gamepadDrawAt < GamepadDrawTimeoutMs
            && Gamepad.EnableGamepadNav ? AethernetGamepadStatus.Ready : AethernetGamepadStatus.Unavailable;
    }

    internal void ReleaseGamepad() {
        if (ownsGamepadNav)
            Gamepad.EnableGamepadNav = false;
        ownsGamepadNav = gamepadArmed = false;
        gamepadDrawAt = 0;
    }

    public override void OnClose() => ReleaseGamepad();

    public void Release() {
        PluginInterface.UiBuilder.HideUi -= ReleaseGamepad;
        ReleaseGamepad();
        Panel.Release();
        art.Dispose();
        if (System.MapRenderer is { } renderer)
            spotlight.Release(renderer.Frame, ImGui.GetTime());
    }

    private static uint? GuidedStop() => TravelIntegration.Assistance.GuideTarget is { AetheryteId: not 0 } stop
        ? stop.AetheryteId : null;

    private void Highlight(AethernetEntry? entry) {
        if (System.MapRenderer is null)
            return;
        spotlight.Show(System.MapRenderer.Frame, entry, ImGui.GetTime());
    }
}
