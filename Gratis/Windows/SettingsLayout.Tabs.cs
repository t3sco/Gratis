using System;
using System.Collections.Generic;
using Gratis.Data;
using Gratis.Rendering;
#if GRATIS_PREVIEW
using System.Numerics;
#endif

namespace Gratis.Windows;

public sealed partial class SettingsLayout {
    public const int EssentialsTab = 0, AppearanceTab = 1, MapTab = 2, ControlsTab = 3, TweaksTab = 4,
        AdvancedTab = 5, ChangelogTab = 6;
    public static readonly string[] Tabs = ["Essentials", "Appearance", "Map", "Controls", "Tweaks", "Advanced",
        "Changelog"];
    public static readonly string[][] SubTabs = [
        [],
        ["Look", "Frame & glass", "Map colour", "Classic"],
        ["View", "Places", "Markers", "Filters", "Quest log & tools"],
        ["Layout & visibility", "Cards & motion", "Window"],
        [], [], []];
    internal const int MaxSubTabs = 5;

    internal static class Sub {
        public const int Look = 0, FrameGlass = 1, MapColour = 2, Classic = 3;
        public const int View = 0, Places = 1, Markers = 2, Filters = 3, QuestTools = 4;
        public const int Visibility = 0, Layout = 0, Cards = 1, Motion = 1, Window = 2;
    }

    internal static readonly string[][] TabSections = [
        [],
        ["Appearance"],
        ["Map", "Markers", "Filters", "Modules / tools"],
        ["Chrome & motion", "Map", "Advanced"],
        [],
        ["Advanced", "Chrome & motion"],
        []];

    private static readonly char[] TabIcons = [GratisIcons.House, GratisIcons.Eye, GratisIcons.Compass,
        GratisIcons.Layers, GratisIcons.Wrench, GratisIcons.Settings, GratisIcons.Sparkles];
    internal static readonly string[] NavigationIds = [
        "##tab-essentials", "##tab-appearance", "##tab-map", "##tab-controls", "##tab-tweaks", "##tab-advanced",
        "##tab-changelog"];
    private static readonly string[] SubTabIds = ["##subtab-0", "##subtab-1", "##subtab-2", "##subtab-3", "##subtab-4"];

    private static class GroupPlacements {
        public static readonly Dictionary<string, (int Tab, int Sub, int Rank)> ByKey = Create();

        private static Dictionary<string, (int Tab, int Sub, int Rank)> Create() {
            var groups = new Dictionary<string, (int, int, int)>(StringComparer.Ordinal);
            void AddRanked(string key, int tab, int sub) => groups.Add(key, (tab, sub, groups.Count));

            AddRanked("Appearance/Profiles", AppearanceTab, Sub.Look);
            AddRanked("Appearance/Quick setup", AppearanceTab, Sub.Look);
            AddRanked("Appearance/Style", AppearanceTab, Sub.Look);
            AddRanked("Appearance/Gratis style", AppearanceTab, Sub.Look);
            AddRanked("Appearance/Classic frame", AppearanceTab, Sub.Classic);
            AddRanked("Appearance/Map recolour", AppearanceTab, Sub.MapColour);
            AddRanked("Appearance/Frame effects", AppearanceTab, Sub.FrameGlass);
            AddRanked("Appearance/Glass surfaces", AppearanceTab, Sub.FrameGlass);
            AddRanked("Appearance/Edge feather", AppearanceTab, Sub.FrameGlass);
            AddRanked("Appearance/Conic ring", AppearanceTab, Sub.FrameGlass);

            AddRanked("Map/Viewport", MapTab, Sub.View);
            AddRanked("Map/Zoom", MapTab, Sub.View);
            AddRanked("Map/Map labels", MapTab, Sub.View);
            AddRanked("Map/Zone changes", MapTab, Sub.View);
            AddRanked("Map/On open", MapTab, Sub.View);
            AddRanked("Map/Place search", MapTab, Sub.Places);
            AddRanked("Map/Travel", MapTab, Sub.Places);
            AddRanked("Map/Map links", MapTab, Sub.View);
            AddRanked("Map/Window", ControlsTab, Sub.Window);
            AddRanked("Map/Spotlight", MapTab, Sub.Places);
            AddRanked("Map/Edge pointers", MapTab, Sub.Places);
            AddRanked("Map/Measure", MapTab, Sub.Places);

            AddRanked("Markers/Visibility and interaction", MapTab, Sub.Markers);
            AddRanked("Markers/Game icon scale", MapTab, Sub.Markers);
            AddRanked("Markers/Marker colours and size", MapTab, Sub.Markers);
            AddRanked("Markers/Legacy zoom scale", MapTab, Sub.Markers);
            AddRanked("Markers/Player", MapTab, Sub.Markers);
            AddRanked("Markers/Gratis player", MapTab, Sub.Markers);
            AddRanked("Markers/Pins and notes", MapTab, Sub.Markers);

            AddRanked("Chrome & motion/Map opacity", ControlsTab, Sub.Visibility);
            AddRanked("Chrome & motion/Chrome visibility", ControlsTab, Sub.Visibility);
            AddRanked("Chrome & motion/Toolbar visibility", ControlsTab, Sub.Visibility);
            AddRanked("Chrome & motion/Gratis toolbar", ControlsTab, Sub.Layout);
            AddRanked("Chrome & motion/Classic toolbar", ControlsTab, Sub.Layout);
            AddRanked("Chrome & motion/Title", ControlsTab, Sub.Cards);
            AddRanked("Chrome & motion/Gratis title", ControlsTab, Sub.Cards);
            AddRanked("Chrome & motion/Classic title", ControlsTab, Sub.Cards);
            AddRanked("Chrome & motion/Coordinates", ControlsTab, Sub.Cards);
            AddRanked("Chrome & motion/Gratis coordinates", ControlsTab, Sub.Cards);
            AddRanked("Chrome & motion/Classic coordinates", ControlsTab, Sub.Cards);
            AddRanked("Chrome & motion/Chrome layout", ControlsTab, Sub.Layout);
            AddRanked("Chrome & motion/Hover cards", ControlsTab, Sub.Layout);
            AddRanked("Chrome & motion/Motion", ControlsTab, Sub.Motion);
            AddRanked("Chrome & motion/Arrival notices", ControlsTab, Sub.Motion);
            AddRanked("Chrome & motion/Extras", AdvancedTab, 0);

            AddRanked("Filters/Categories in the list", MapTab, Sub.Filters);
            AddRanked("Filters/Lenses", MapTab, Sub.Filters);

            AddRanked("Advanced/Window behaviour", ControlsTab, Sub.Window);
            AddRanked("Advanced/Native window", AdvancedTab, 0);
            AddRanked("Advanced/Map backdrop", AdvancedTab, 0);
            AddRanked("Advanced/Diagnostics", AdvancedTab, 0);

            groups.Add("Map/Quest Log", (MapTab, Sub.QuestTools, int.MaxValue));
            groups.Add("Map/Journal replacement", (MapTab, Sub.QuestTools, int.MaxValue));
            groups.Add("Map/Aethernet", (MapTab, Sub.Places, int.MaxValue));
            groups.Add("Markers/Classic cone", (MapTab, Sub.Markers, int.MaxValue));
            groups.Add("Markers/Radar and areas", (MapTab, Sub.Markers, int.MaxValue));
            return groups;
        }
    }

    internal static (int Tab, int Sub) SectionHome(string section) => section switch {
        "Appearance" => (AppearanceTab, Sub.Look),
        "Map" => (MapTab, Sub.View),
        "Markers" => (MapTab, Sub.Markers),
        "Filters" => (MapTab, Sub.Filters),
        "Modules / tools" => (MapTab, Sub.QuestTools),
        "Chrome & motion" => (ControlsTab, Sub.Visibility),
        "Tweaks" => (TweaksTab, 0),
        "Changelog" => (ChangelogTab, 0),
        _ => (AdvancedTab, 0),
    };

    private static (int Tab, int Sub, int Rank) GroupPlacement(string section, string group) {
        if (GroupPlacements.ByKey.TryGetValue(section + "/" + group, out var placement))
            return placement;
        var home = SectionHome(section);
        return (home.Tab, home.Sub, int.MaxValue);
    }

    internal static (int Tab, int Sub) Home(string section, string group) {
        var placement = GroupPlacement(section, group);
        return (placement.Tab, placement.Sub);
    }

    internal static bool HasHome(string section, string group) => GroupPlacements.ByKey.ContainsKey(section + "/" + group);
    internal static IReadOnlyCollection<string> HomeKeys => GroupPlacements.ByKey.Keys;

    public int SelectedTab;
    private readonly int[] chosenSubTab = new int[Tabs.Length];
    private readonly int[] shownSubTabs = new int[MaxSubTabs];
    private int shownSubTabCount;
    private readonly ChipLabelCache[] subTabLabels = CreateLabelCaches();
    private readonly Dictionary<string, ActionLabelCache> helperLabels = [];

    private static ChipLabelCache[] CreateLabelCaches() {
        var caches = new ChipLabelCache[MaxSubTabs];
        for (var i = 0; i < caches.Length; i++)
            caches[i] = new();
        return caches;
    }

    public int SelectedSubTab {
        get => chosenSubTab[SelectedTab];
        set => chosenSubTab[SelectedTab] = value;
    }

    public int SubTabOf(int tab) => chosenSubTab[tab];

    public void SelectTab(int tab, int sub = -1) {
        SelectedTab = Math.Clamp(tab, 0, Tabs.Length - 1);
        if (sub >= 0)
            chosenSubTab[SelectedTab] = Math.Min(sub, Math.Max(0, SubTabs[SelectedTab].Length - 1));
    }

    public bool OpenSection(string section, string? group = null) {
        var index = Array.IndexOf(Sections, section);
        var tab = Array.IndexOf(Tabs, section);
        if (index < 0 && tab < 0)
            return false;
        if (index >= 0) {
            SelectedSection = index;
            var home = group is null ? SectionHome(section) : Home(section, group);
            SelectTab(home.Tab, home.Sub);
        }
        else
            SelectTab(tab);
        Search = "";
        return true;
    }

    private int EffectiveSubTab(int tab) {
        var chosen = chosenSubTab[tab];
        for (var i = 0; i < shownSubTabCount; i++)
            if (shownSubTabs[i] == chosen)
                return chosen;
        return shownSubTabCount > 0 ? shownSubTabs[0] : 0;
    }

    private void PrepareTab(SystemConfig config, int tab) {
        Span<bool> shown = stackalloc bool[MaxSubTabs];
        foreach (var section in TabSections[tab])
            foreach (var group in VisibleCatalogue(config, section).Visible) {
                if (group.Tab != tab)
                    continue;
                group.PrepareRows(config, false);
                if (group.Rows.Count > 0 || group.VisiblePresets.Count > 0 || group.VisibleMultis.Count > 0)
                    shown[group.Sub] = true;
            }
        if (tab == MapTab) {
            shown[Sub.Markers] |= ExtensionMatches(config, "Markers", "");
            shown[Sub.QuestTools] |= ExtensionMatches(config, "Modules / tools", "");
        }
        shownSubTabCount = 0;
        for (var i = 0; i < MaxSubTabs; i++)
            if (shown[i])
                shownSubTabs[shownSubTabCount++] = i;
    }

    public static void ResetPage(SystemConfig config, int tab, int sub, Action<string>? resetExtension = null) {
        _ = config.FilterOptions;
        var defaults = new SystemConfig();
        foreach (var entry in Entries) {
            if (!entry.Visible(config) && entry.Path is not ("CenterOnFlag" or "CenterOnGathering" or "CenterOnQuest"))
                continue;
            if (entry.Path is "WindowPresets" or "CustomLenses")
                continue;
            var home = Home(entry.Section, entry.Group);
            if (home.Tab == tab && (sub < 0 || home.Sub == sub))
                entry.Reset(config, defaults);
        }
        if (tab == MapTab && (sub < 0 || sub == Sub.View))
            config.PvpMapOnly = defaults.PvpMapOnly;
        if (tab != MapTab || !config.IsGratis)
            return;
        if (sub == Sub.Filters) {
            config.ResetFilterBar();
            MapDrawContext.Current?.Visibility.ResetFilters();
        }
        if (sub == Sub.Markers) {
            config.ResetMarkers();
            config.MarkerStyle = 1;
            config.IconScale = defaults.IconScale;
            resetExtension?.Invoke("Markers");
        }
        if (sub == Sub.QuestTools)
            resetExtension?.Invoke("Modules / tools");
    }

#if GRATIS_PREVIEW
    public readonly Vector4[] TestTabs = new Vector4[Tabs.Length];
    public readonly List<(int Sub, Vector4 Bounds)> TestSubTabs = [];
    public readonly List<string> TestGroups = [];
    public int TestShownTab = -1, TestShownSubTab = -1;
    public bool TestSearchResults;
#endif
}
