using System;
using System.Collections.Generic;
using System.Numerics;
using Gratis.Classes;
using Gratis.Controllers;

namespace Gratis.Rendering;

public sealed record ContextMenuItem(string Label, char Icon, Action? Invoke = null,
    IReadOnlyList<ContextMenuItem>? Children = null, bool KeepOpen = false, UnavailableAction Unavailable = UnavailableAction.None);

public interface IContextMenuActions {
    string MapName { get; }
    Vector2 Coordinates(Vector2 world);
    bool TrySetFlag(uint mapId, Vector2 world);
    bool TryInsertFlagLink();
    ArrivalFlag? CurrentFlag { get; }
    void RemoveFlag();
    string MapLink(Vector2 world);
    IReadOnlyList<ContextMenuItem> RecentFlags { get; }
    IReadOnlyList<ContextMenuItem> Layers { get; }
    void CaptureKeys();
}

public interface IContextMenuMeasure {
    void Begin(uint mapId, Vector2 world);
}

public sealed partial class ContextMenu {
    public IContextMenuActions? Actions { get; set; }
    public IContextMenuMeasure? Measure { get; set; }
    public string LastAction { get; private set; } = "none";
    public Vector2 World { get; private set; }
    public MarkerInfo? Marker { get; private set; }
    private readonly List<ContextMenuItem> items = [];
    private IReadOnlyList<ContextMenuItem> current = [];

    internal static bool VerifyFlag(ArrivalFlag expected, ArrivalFlag? actual, ArrivalFlag? previous, Action<ArrivalFlag> restore) {
        if (actual is { } placed && placed.Territory == expected.Territory && placed.Map == expected.Map
            && MathF.Abs(placed.World.X - expected.World.X) <= .01f && MathF.Abs(placed.World.Y - expected.World.Y) <= .01f)
            return true;
        if (previous is { } original)
            restore(original);
        return false;
    }

    internal void PlaceFlagInChat(uint mapId, Vector2 world) => PlaceFlag(mapId, world, () => {
        if (Actions?.TryInsertFlagLink() != true)
            Notify("Flag placed. Chat input unavailable.");
    });

    private void PlaceFlag(uint mapId, Vector2 world, Action? afterPlacement) {
        if (Actions?.TrySetFlag(mapId, world) != true)
            Notify("Flag not placed");
        else
            afterPlacement?.Invoke();
    }

    private void Build(IMapWindowHost host) {
        items.Clear();
        var actions = Actions;
        var flag = actions?.CurrentFlag;
        var matchesMarker = Marker is not { IsFlag: true } || flag is { } currentFlag && currentFlag.Map == map
            && Vector2.DistanceSquared(host.Renderer.WorldToScreen(currentFlag.World, Vector2.Zero),
                Marker.Position + Marker.Offset) <= .01f;
        void Add(string label, char icon, Action invoke) => items.Add(new(label, icon, invoke));
        bool FlagUnchanged() {
            if (actions?.CurrentFlag == flag && matchesMarker)
                return true;
            Notify("Flag changed. Try again.");
            return false;
        }
        void PlaceMenuFlag(Action? afterPlacement = null) {
            if (FlagUnchanged())
                PlaceFlag(map, World, afterPlacement);
        }
        void AddFlagPlacementActions() {
            if (actions == null) return;
            Add("Set flag here", GratisIcons.Flag, () => PlaceMenuFlag());
            Add("Flag here and insert link in chat", GratisIcons.MessageSquare, () => {
                if (FlagUnchanged())
                    PlaceFlagInChat(map, World);
            });
        }
        void UseFlag(bool share) {
            if (!FlagUnchanged() || actions == null || flag == null) return;
            if (share)
                CopyFlagLink();
            else
                actions.RemoveFlag();
        }
        void CopyCoordinates() =>
            Copy(CoordinateShare.Text(actions?.Coordinates(World) ?? World, ImGuiShift() ? actions?.MapName : null));
        void Spotlight() => host.Renderer.BeginSpotlight(new(World, host.Renderer.ViewedMapId, SpotlightSource.Search,
            IncludePlayer: true));
        if (Marker is { } marker) {
            Add("Spotlight", GratisIcons.Sparkles, Spotlight);
            if (host.Config.TravelActions && MapDrawContext.Current.Assistance is { } objectiveTravel
                && (marker.IsObjective || MarkerIcon.Family(marker) is MarkerIconFamily.Quest or MarkerIconFamily.Leve))
                Add("Show nearest aetheryte", GratisIcons.Compass,
                    () => objectiveTravel.OfferContextTarget(new(World, host.Renderer.ViewedMapId,
                        SpotlightSource.Quest, Icon: marker.IconId),
                        host.Now));
            if (actions != null && marker.IsFlag)
                Add("Remove flag", GratisIcons.Flag, () => UseFlag(false));
            else
                AddFlagPlacementActions();
            if (actions != null && marker.IsFlag)
                Add("Copy flag link", GratisIcons.MessageSquare, () => UseFlag(true));
            else {
                Add("Copy name", GratisIcons.Copy,
                    () => Copy(marker.PrimaryText?.Invoke() ?? FlatMarkerDrawing.Label(marker)));
                Add("Copy coordinates", GratisIcons.Copy, CopyCoordinates);
            }
            var group = MarkerVisibility.Group(marker);
            void Mute() => MapDrawContext.Current.Visibility.Toggle(group);
            if (!MarkerVisibility.IsPriority(marker))
                Add("Mute this marker group", GratisIcons.EyeOff, Mute);
            else {
                var index = items.Count;
                var name = group is MarkerGroup.Quests or MarkerGroup.SideQuests ? "quests" : group.ToString();
                items.Add(new("Mute this marker group", GratisIcons.EyeOff, () => {
                    items[index] = new("Confirm hide " + name, GratisIcons.EyeOff, Mute);
                }, KeepOpen: true));
            }
        }
        else {
            AddFlagPlacementActions();
            if (flag != null)
                Add("Remove flag", GratisIcons.Flag, () => UseFlag(false));
            if (host.Config.Pins && MapDrawContext.Current.Assistance?.PinLayer is { } pins)
                Add("Add pin here", GratisIcons.MapPin, () => pins.Edit(host.Renderer.ViewedMapId, World));
            Add("Copy coordinates", GratisIcons.Copy, CopyCoordinates);
            if (actions != null)
                Add("Flag here and copy link", GratisIcons.MessageSquare, () => PlaceMenuFlag(CopyFlagLink));
            if (host.Config.TravelActions && MapDrawContext.Current.Assistance is { } assistance) {
                Add("Show nearest aetheryte", GratisIcons.Compass, () => {
                    Spotlight();
                    assistance.OfferContextTarget(new(World, host.Renderer.ViewedMapId, SpotlightSource.Search),
                        host.Now);
                });
            }
            if (Measure != null)
                Add("Measure from here", GratisIcons.Crosshair, () => Measure.Begin(host.Renderer.ViewedMapId, World));
            if (actions?.RecentFlags is { Count: > 0 } flags) {
                var recent = new List<ContextMenuItem>(flags.Count);
                foreach (var item in flags)
                    recent.Add(item.Invoke is { } invoke ? item with { Invoke = () => {
                        if (FlagUnchanged()) invoke();
                    } } : item);
                items.Add(new("Recent flags", GratisIcons.Flag, Children: recent));
            }
            if (actions?.Layers is { Count: > 0 } layers)
                items.Add(new("Layers", GratisIcons.Layers, Children: layers));
        }
        if (Marker == null) {
            var presets = new List<ContextMenuItem>();
            foreach (var item in MapDrawContext.Current.WindowPresets.Menu(host.Config))
                presets.Add(item.Invoke == null && item.Children == null
                    ? item with { Unavailable = UnavailableAction.PresetsFull } : item);
            items.Add(new("Window presets", GratisIcons.LayoutGrid, Children: presets));
        }
        current = items;
    }
}
