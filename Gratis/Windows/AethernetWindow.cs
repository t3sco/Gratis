using System;
using System.Numerics;
using Dalamud.Bindings.ImGui;
using Dalamud.Game.ClientState.GamePad;
using Dalamud.Game.Config;
using Dalamud.Interface.Utility;
using Dalamud.IoC;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.System.Input;
using GameFramework = FFXIVClientStructs.FFXIV.Client.System.Framework.Framework;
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
    private readonly AethernetPadInputState padInput = new();
    private SettingsTheme? theme;
    private long opening = -1, gamepadDrawAt;
    private bool focusPending, gamepadStarted;
    private ImGuiContextPtr captureContext;
    private (nint Address, int Index, Guid Instance) capturedDevice;
    private GamepadButtons confirm, cancel, previousView, nextView, zoomOut, zoomIn;
    private string viewControls = "", zoomControls = "";
    [PluginService] private IGamepadState Gamepad { get; set; } = null!;
    [PluginService] private IGameConfig GameConfig { get; set; } = null!;
    private static readonly (SystemConfigOption Option, GamepadButtons Button)[] ConfigurableButtons = [
        (SystemConfigOption.PadButton_Cross, GamepadButtons.South),
        (SystemConfigOption.PadButton_Circle, GamepadButtons.East),
        (SystemConfigOption.PadButton_Square, GamepadButtons.West),
        (SystemConfigOption.PadButton_Triangle, GamepadButtons.North),
        (SystemConfigOption.PadButton_L1, GamepadButtons.L1),
        (SystemConfigOption.PadButton_R1, GamepadButtons.R1),
        (SystemConfigOption.PadButton_L2, GamepadButtons.L2),
        (SystemConfigOption.PadButton_R2, GamepadButtons.R2),
        (SystemConfigOption.PadButton_L3, GamepadButtons.L3),
        (SystemConfigOption.PadButton_R3, GamepadButtons.R3),
        (SystemConfigOption.PadButton_Select, GamepadButtons.Select),
        (SystemConfigOption.PadButton_Start, GamepadButtons.Start),
    ];
    private static readonly GamepadButtons[] Buttons = Enum.GetValues<GamepadButtons>();
    private const GamepadButtons Directions = GamepadButtons.DpadUp | GamepadButtons.DpadDown
        | GamepadButtons.DpadLeft | GamepadButtons.DpadRight;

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
        if (opening != game.Opening) {
            ReleaseGamepad();
            opening = game.Opening;
            focusPending = true;
            gamepadStarted = false;
            Panel.ResetOpening();
        }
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
            if (focusPending && Service.Framework.IsInFrameworkUpdateThread && CanUsePluginGamepad()
                && Device().Address != 0)
                ImGui.SetNextWindowFocus();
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
        focusPending = false;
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
        var focused = ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows);
        if (!Service.Framework.IsInFrameworkUpdateThread || !CanUsePluginGamepad()
            || !gamepadStarted && !focused
            || gamepadStarted && (GamepadStatus(opening) != AethernetGamepadStatus.Ready
                || !captureContext.Equals(ImGui.GetCurrentContext()))) {
            gamepadStarted = true;
            ReleaseGamepad();
            return;
        }
        if (!gamepadStarted) {
            gamepadStarted = true;
            var device = Device();
            if (device.Address == 0 || !TryReadBindings(out confirm, out cancel))
                return;
            var reserved = confirm | cancel;
            previousView = ReserveButton(GamepadButtons.L1, ref reserved);
            nextView = ReserveButton(GamepadButtons.R1, ref reserved);
            zoomOut = ReserveButton(GamepadButtons.L2, ref reserved);
            zoomIn = ReserveButton(GamepadButtons.R2, ref reserved);
            if (previousView == 0 || nextView == 0 || zoomOut == 0 || zoomIn == 0)
                return;
            viewControls = $"{ButtonLabel(previousView)}/{ButtonLabel(nextView)}";
            zoomControls = $"{ButtonLabel(zoomOut)}/{ButtonLabel(zoomIn)}";
            captureContext = ImGui.GetCurrentContext();
            capturedDevice = device;
            gamepadDrawAt = Environment.TickCount64;
            // Wait for the game to acknowledge the native input block before accepting any actions.
            return;
        }
        if (!TryReadBindings(out var currentConfirm, out var currentCancel)
            || currentConfirm != confirm || currentCancel != cancel) {
            ReleaseGamepad();
            return;
        }
        if (!game.GamepadInputSuspended)
            return;
        if (focused) {
            Panel.DrawGamepad(System.SystemConfig, now, ReadGamepad());
        }
        else {
            // Keep native handback tied to capture availability and re-arm pad edges after focus returns.
            padInput.Reset();
            Panel.Draw(System.SystemConfig, now);
        }
        if (Panel.IsDismissed || !game.Open || opening != game.Opening || Gamepad.EnableGamepadNav)
            ReleaseGamepad();
        else
            gamepadDrawAt = Environment.TickCount64;
    }

    private bool CanUsePluginGamepad() {
        var io = ImGui.GetIO();
        // Dalamud signals its plugin gamepad setting through HasGamepad. Device() checks device availability.
        return (io.BackendFlags & ImGuiBackendFlags.HasGamepad) != 0 && !Gamepad.EnableGamepadNav
            && (io.ConfigFlags & ImGuiConfigFlags.NavEnableGamepad) == 0;
    }

    private unsafe (nint Address, int Index, Guid Instance) Device() {
        var framework = GameFramework.Instance();
        if (framework == null || framework->WindowInactive || Service.GameGui.GameUiHidden)
            return default;
        var device = (PadDevice*)Gamepad.GamepadInputAddress;
        if (device == null || !device->Settings.PadAvailable)
            return default;
        var index = device->ActiveGamepadDeviceIndex;
        return index >= 0 && index < device->GamepadDevices.Count
            ? ((nint)device, index, device->Settings.ActiveInstanceGuid) : default;
    }

    private bool TryReadBindings(out GamepadButtons accept, out GamepadButtons back) {
        accept = back = GamepadButtons.None;
        foreach (var (option, button) in ConfigurableButtons) {
            if (!GameConfig.TryGet(option, out PadButtonValue value))
                continue;
            if (value == PadButtonValue.Accept)
                accept |= button;
            else if (value == PadButtonValue.Cancel)
                back |= button;
        }
        return accept != GamepadButtons.None && back != GamepadButtons.None;
    }

    private static GamepadButtons ReserveButton(GamepadButtons preferred, ref GamepadButtons reserved) {
        if ((reserved & preferred) != 0) {
            foreach (var (_, button) in ConfigurableButtons) {
                if ((reserved & button) != 0 || button is GamepadButtons.L1 or GamepadButtons.R1
                    or GamepadButtons.L2 or GamepadButtons.R2)
                    continue;
                preferred = button;
                break;
            }
        }
        if ((reserved & preferred) != 0)
            return GamepadButtons.None;
        reserved |= preferred;
        return preferred;
    }

    private static string ButtonLabel(GamepadButtons button) => button switch {
        GamepadButtons.South => "A/×",
        GamepadButtons.East => "B/○",
        GamepadButtons.West => "X/□",
        GamepadButtons.North => "Y/△",
        _ => button.ToString(),
    };

    private AethernetGamepadInput ReadGamepad() {
        var held = GamepadButtons.None;
        foreach (var button in Buttons)
            if (Gamepad.Raw(button) != 0)
                held |= button;
        // Dalamud samples raw input regardless of global ImGui navigation. Derive edges after handover.
        var (pressedBits, repeatedBits) = padInput.Read((ushort)held, (ushort)(Directions | zoomOut | zoomIn),
            Environment.TickCount64);
        var pressed = (GamepadButtons)pressedBits;
        var repeat = pressed | (GamepadButtons)repeatedBits;
        var stick = Gamepad.LeftStick / 100f;
        var magnitude = stick.Length();
        var pan = magnitude <= .2f ? Vector2.Zero : new Vector2(-stick.X, stick.Y) / magnitude
            * MathF.Min(1, (magnitude - .2f) / .8f);
        return new(Pressed(pressed, confirm), Pressed(pressed, cancel),
            Step(pressed, previousView, nextView), Step(repeat, GamepadButtons.DpadUp, GamepadButtons.DpadDown),
            Step(repeat, GamepadButtons.DpadLeft, GamepadButtons.DpadRight), Pressed(pressed, GamepadButtons.DpadDown),
            Pressed(pressed, GamepadButtons.DpadLeft), Step(repeat, zoomOut, zoomIn), pan, viewControls, zoomControls);
    }

    private static bool Pressed(GamepadButtons buttons, GamepadButtons button) => (buttons & button) != 0;

    private static int Step(GamepadButtons buttons, GamepadButtons negative, GamepadButtons positive) =>
        (Pressed(buttons, positive) ? 1 : 0) - (Pressed(buttons, negative) ? 1 : 0);

    internal AethernetGamepadStatus GamepadStatus(long opening) {
        if (this.opening != opening || !gamepadStarted)
            return AethernetGamepadStatus.Waiting;
        return gamepadDrawAt != 0 && Environment.TickCount64 - gamepadDrawAt < GamepadDrawTimeoutMs
            && !Gamepad.EnableGamepadNav && Device() == capturedDevice
            ? AethernetGamepadStatus.Ready : AethernetGamepadStatus.Unavailable;
    }

    internal void ReleaseGamepad() {
        gamepadDrawAt = 0;
        captureContext = default;
        padInput.Reset();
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
