using System;
using System.Globalization;
using System.Numerics;
using System.Text.RegularExpressions;
using Gratis.Data;
using Gratis.Rendering;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Windows;

public sealed class SettingsTheme {
    private readonly bool active;
    private readonly UiMotion.PolicyScope motionPolicy;
    private readonly IDisposable? font;
    private SettingsTheme(SystemConfig config) {
        motionPolicy = UiMotion.Policy(config);
        active = config.IsGratis;
        if (!active)
            return;
        font = Font(14);
        var scale = Scale;
        ImGui.PushStyleVar(ImGuiStyleVar.WindowPadding, new Vector2(12) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ItemSpacing, new Vector2(8) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FramePadding, new Vector2(8, 6) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.CellPadding, new Vector2(12, 4) * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowRounding, GratisTheme.Radius.Card * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ChildRounding, GratisTheme.Radius.Card * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameRounding, GratisTheme.Radius.Control * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.PopupRounding, GratisTheme.Radius.Popup * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.WindowBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 1);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarSize, 10 * scale);
        ImGui.PushStyleVar(ImGuiStyleVar.ScrollbarRounding, GratisTheme.Radius.Pill(new Vector2(10 * scale)));
        ImGui.PushStyleVar(ImGuiStyleVar.GrabRounding, GratisTheme.Radius.Inner(GratisTheme.Radius.Control * scale, 2 * scale));
        ImGui.PushStyleVar(ImGuiStyleVar.DisabledAlpha, .7f);
        var surface = GratisTheme.Surface with { W = 1 };
        var hover = new Vector4(1, 1, 1, .06f);
        ImGui.PushStyleColor(ImGuiCol.WindowBg, surface);
        ImGui.PushStyleColor(ImGuiCol.ChildBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.PopupBg, surface);
        ImGui.PushStyleColor(ImGuiCol.Border, GratisTheme.Border);
        ImGui.PushStyleColor(ImGuiCol.BorderShadow, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.Primary);
        ImGui.PushStyleColor(ImGuiCol.TextDisabled, GratisTheme.Secondary);
        ImGui.PushStyleColor(ImGuiCol.TitleBg, surface);
        ImGui.PushStyleColor(ImGuiCol.TitleBgActive, surface);
        ImGui.PushStyleColor(ImGuiCol.TitleBgCollapsed, surface);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(1, 1, 1, .025f));
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, hover);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(1, 1, 1, .08f));
        ImGui.PushStyleColor(ImGuiCol.Button, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ButtonHovered, hover);
        ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(1, 1, 1, .10f));
        ImGui.PushStyleColor(ImGuiCol.Header, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.HeaderHovered, hover);
        ImGui.PushStyleColor(ImGuiCol.HeaderActive, hover);
        ImGui.PushStyleColor(ImGuiCol.Separator, GratisTheme.Border);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrab, new Vector4(1, 1, 1, .18f));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabHovered, new Vector4(1, 1, 1, .3f));
        ImGui.PushStyleColor(ImGuiCol.ScrollbarGrabActive, new Vector4(1, 1, 1, .4f));
        ImGui.PushStyleColor(ImGuiCol.CheckMark, config.AccentColor);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, config.AccentColor);
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, config.AccentColor);
        ImGui.PushStyleColor(ImGuiCol.ResizeGrip, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.ResizeGripHovered, hover);
        ImGui.PushStyleColor(ImGuiCol.ResizeGripActive, config.AccentColor);
    }

    public static SettingsTheme Push(SystemConfig config) => new(config);
    public void Pop() {
        motionPolicy.Dispose();
        if (!active)
            return;
        ImGui.PopStyleColor(30);
        ImGui.PopStyleVar(14);
        font?.Dispose();
    }

    public static float Scale => MapDrawContext.Current.GlobalScale;
    public static IDisposable
        ? Font(float size, ChromeFontRole role = ChromeFontRole.Body) =>
            MapDrawContext.Current.GetChromeFont(size * Scale, role)?.Push();

    public static void Helper(string text) {
        EmptyState.Draw(text, EmptyFaces.SettingsHelper, Scale);
    }

    public static bool Toggle(string id, ref bool value, string? label = null) {
        var scale = Scale;
        var start = ImGui.GetCursorScreenPos();
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0);
        var width = 36 * scale + (label is null ? 0 : 8 * scale + ImGui.CalcTextSize(label).X);
        var height = GratisTheme.ControlHeight * scale;
        var changed = ImGui.Button(id, new Vector2(width, height));
        ImGui.PopStyleVar();
        if (changed)
            value = !value;
        if (!ImGui.IsItemVisible())
            return changed;
        UiMotion.ItemId(id);
        var selected = UiMotion.Value(UiMotion.Item, 10, value ? 1 : 0, InterfaceMotionTokens.Standard,
            InterfaceCurve.Spring);
        var list = ImGui.GetWindowDrawList();
        using var motion = UiMotion.Control(list, start, start + new Vector2(width, height));
        ChromeControls.Feedback(list, start, start + new Vector2(width, height), fill: false, scale: scale,
            radius: GratisTheme.Radius.Control * scale);
        var track = start + new Vector2(0, (height - 20 * scale) / 2);
        var end = track + new Vector2(36, 20) * scale;
        list.AddRectFilled(track, end, ImGui.GetColorU32(Vector4.Lerp(new Vector4(1, 1, 1, .12f), GratisTheme.WarmAccent, selected)),
            GratisTheme.Radius.Pill(end - track));
        list.AddRect(track, end, ImGui.GetColorU32(GratisTheme.Border), GratisTheme.Radius.Pill(end - track));
        list.AddCircleFilled(track + new Vector2(10 + 16 * selected, 10) * scale, 6 * scale,
            ImGui.GetColorU32(GratisTheme.Primary));
        if (label is not null)
            list.AddText(start + new Vector2(44 * scale, (height - ImGui.GetFontSize()) / 2),
                ImGui.GetColorU32(GratisTheme.Primary), label);
        return changed;
    }

    public static bool Slider(string id, ref float value, float min, float max, string format, Vector4 accent,
        bool integer = false) {
        ImGui.BeginGroup();
        using var font = Font(12, ChromeFontRole.Coordinates);
        var scale = Scale;
        var width = MathF.Max(60 * scale, ImGui.CalcItemWidth());
        var readout = MathF.Min(width * .45f,
            MathF.Max(72 * scale, ImGui.CalcTextSize(Format(max, format)).X + 8 * scale));
        var trackWidth = width - readout - 8 * scale;
        var start = ImGui.GetCursorScreenPos();
        ImGui.SetNextItemWidth(trackWidth);
        ImGui.PushStyleColor(ImGuiCol.FrameBg, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.FrameBgActive, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.SliderGrab, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.SliderGrabActive, Vector4.Zero);
        ImGui.PushStyleColor(ImGuiCol.Text, GratisTheme.Primary);
        ImGui.PushStyleVar(ImGuiStyleVar.FrameBorderSize, 0);
        bool changed;
        if (integer) {
            var number = (int)value;
            changed = ImGui.SliderInt(id, ref number, (int)min, (int)max, format);
            value = number;
        }
        else
            changed = ImGui.SliderFloat(id, ref value, min, max, format);
        ImGui.PopStyleVar();
        ImGui.PopStyleColor(6);
        UiMotion.ItemId(id);
        var height = ImGui.GetItemRectSize().Y;
        var list = ImGui.GetWindowDrawList();
        ChromeControls.Feedback(list, start, start + new Vector2(trackWidth, height), fill: false, scale: scale,
            radius: GratisTheme.Radius.Control * scale);
        if (!ImGui.IsItemActive() || !ImGui.GetIO().WantTextInput) {
            list.AddRectFilled(start + new Vector2(2 * scale),
                start + new Vector2(trackWidth - 2 * scale, height - 2 * scale),
                ImGui.ColorConvertFloat4ToU32(GratisTheme.Surface with { W = 1 }),
                GratisTheme.Radius.Inner(GratisTheme.Radius.Control * scale, 2 * scale));
            var left = start + new Vector2(6 * scale, height / 2);
            var right = start + new Vector2(trackWidth - 6 * scale, height / 2);
            var fraction = Math.Clamp((value - min) / (max - min), 0, 1);
            var eased = UiMotion.Value(UiMotion.Item, 11, fraction, InterfaceMotionTokens.Micro, InterfaceCurve.Spring);
            var knob = Vector2.Lerp(left, right, ImGui.IsItemActive() ? fraction : eased);
            list.AddLine(left, right, ImGui.GetColorU32(new Vector4(1, 1, 1, .14f)), 2 * scale);
            list.AddLine(left, knob, ImGui.GetColorU32(accent), 2 * scale);
            list.AddCircleFilled(knob, 4 * scale, ImGui.GetColorU32(accent));
        }
        ImGui.SameLine(0, 8 * scale);
        var text = Format(value, format);
        ImGui.Dummy(new Vector2(readout, height));
        list.AddText(start + new Vector2(trackWidth + 8 * scale, (height - ImGui.GetFontSize()) / 2),
            ImGui.GetColorU32(GratisTheme.Primary), text);
        ImGui.EndGroup();
        return changed;
    }

    private static string Format(float value, string format) {
        if (format.LastIndexOf('%') != 0)
            return FormatCustom(value, format);
        var culture = CultureInfo.InvariantCulture;
        return format switch {
            ['%', 'd', ..] => string.Create(culture, $"{value:0}{format.AsSpan(2)}"),
            ['%', '.', '0', 'f', ..] => string.Create(culture, $"{value:F0}{format.AsSpan(4)}"),
            ['%', '.', '1', 'f', ..] => string.Create(culture, $"{value:F1}{format.AsSpan(4)}"),
            ['%', '.', '2', 'f', ..] => string.Create(culture, $"{value:F2}{format.AsSpan(4)}"),
            ['%', '.', '3', 'f', ..] => string.Create(culture, $"{value:F3}{format.AsSpan(4)}"),
            _ => FormatCustom(value, format),
        };
    }

    private static string FormatCustom(float value, string format) =>
        Regex.Replace(format, @"%(?:\.(\d+))?([fd])",
            match => value.ToString(match.Groups[2].Value == "d" ? "0"
                : "F" + (match.Groups[1].Success ? match.Groups[1].Value : "2"),
                CultureInfo.InvariantCulture));
}
