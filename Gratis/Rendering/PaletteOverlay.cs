using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using Gratis.Controllers;
#if GRATIS_PREVIEW
using ImGuiNET;
#else
using Dalamud.Bindings.ImGui;
#endif

namespace Gratis.Rendering;

public interface IPaletteSource {
    IEnumerable<PlaceEntry> Entries { get; }
    int Revision { get; }
    int SearchRevision => Revision;
    bool Building { get; }
    PlaceSearchContext Context { get; }
    PlaceAccess Access(PlaceEntry place);
    void Opening() => Refresh();
    void Refresh();
    void Show(PlaceEntry place);
    void ShowMainStory();
    TravelResult Teleport(PlaceEntry place, bool confirmed);
    void Used();
    PaletteImage Image(PlaceEntry place) => default;
    PaletteImage Crest(PlaceEntry place) => default;
}

public sealed partial class PaletteOverlay(IPaletteSource source) {
    private static readonly PlaceKind[] scopes = [PlaceKind.All,
        PlaceKind.Aetheryte,
        PlaceKind.Zone,
        PlaceKind.Quest,
        PlaceKind.Marker];
    private static readonly string[] labels = ["All", "Aetherytes", "Zones", "Quests", "Markers"];
    private static readonly string[] cycleHints = labels.Select(label => label + " · Click or Tab to change category").ToArray();
    private static readonly string[] scopeIds = ["##scope-0", "##scope-1", "##scope-2", "##scope-3", "##scope-4"];
    private static readonly QuestBucket?[] questFilters = [null, QuestBucket.Scenario, QuestBucket.SideQuests,
        QuestBucket.JobClass, QuestBucket.Chronicles, QuestBucket.AlliedSocieties, QuestBucket.Other];
    private static readonly string[] questLabels = questFilters.Select(b => b is { } bucket
        ? QuestBuckets.Label(bucket) : "All").ToArray();
    private static readonly string[] questChipIds = ["##quest-bucket-0", "##quest-bucket-1", "##quest-bucket-2",
        "##quest-bucket-3", "##quest-bucket-4", "##quest-bucket-5", "##quest-bucket-6"];
    private readonly ChipLabelCache[] questChipLabels = questFilters.Select(_ => new ChipLabelCache()).ToArray();
    private int questFilter, searchedQuestFilter = -1;
    private readonly int[] questCounts = new int[questFilters.Length];
    private readonly Vector4[] questChipBounds = new Vector4[questFilters.Length];
    public QuestBucket? SelectedQuestBucket => questFilters[questFilter];
    public IReadOnlyList<int> QuestCounts => questCounts;
    public IReadOnlyList<Vector4> QuestChipBounds => questChipBounds;
    private readonly Dictionary<string, long> recent = new();
    private string query = "", searched = "", message = "";
    private string queryInputId = "##place-query";
    private int openSerial;
    private int scope, searchedScope = -1, revision = -1, selected;
    private bool focusSearch, scrollSelection;
    private bool swallowEscape;
    private long sequence;
    private PlaceSearchContext context;
    private bool showUnattuned, nearest;
    private sealed record TravelQuote(PlaceResult Selection, PlaceEntry Destination, PlaceAccess Access,
        uint MapId, uint TerritoryId, string Detail, double ReadyAt) {
        public PlaceEntry Target => Selection.Place;
    }
    private TravelQuote? confirming;
    private bool resetQuoteScroll, submitResult;
    private int? pressedResult;
    private (PlaceEntry? Place, PlaceAccess Access, MapAssistance.TravelOffer? Guide, bool OfferVisible, int Frame) visibleChoice;
    public bool IsOpen { get; private set; }
    public bool CapturesInput { get; private set; }
    public IReadOnlyList<PlaceResult> Results => results;
    public int Selected => selected;
    public string Query => query;
    public Vector2 PanelMin { get; private set; }
    public Vector2 PanelMax { get; private set; }
    public Vector4 FieldBounds { get; private set; }
    public Vector4 ClearBounds { get; private set; }
    private float inlineWidth;
    internal bool PanelSearch { get; private set; }

    internal void SetPanelSearch(bool panel) {
        if (PanelSearch == panel)
            return;
        PanelSearch = panel;
        FieldBounds = ClearBounds = Vector4.Zero;
        if (IsOpen)
            focusSearch = true;
    }

    public float InlineWidth(float scale) {
        inlineWidth = UiMotion.Value(ImGui.GetID("##inline-search-width"), 12, IsOpen ? 240 : 0,
            InterfaceMotionTokens.Standard, InterfaceCurve.Spring, initial: 0);
        if (IsOpen)
            inlineWidth = MathF.Max(96, inlineWidth);
        else if (inlineWidth < 1)
            inlineWidth = 0;
        return inlineWidth * scale;
    }

    public void DrawInline(Vector2 position, Vector2 size) {
        var s = GratisTheme.ChromeScale;
        FieldBounds = new(position.X, position.Y, position.X + size.X, position.Y + size.Y);
        ClearBounds = Vector4.Zero;
        ImGui.BeginDisabled(!IsOpen);
        using var fieldMotion = UiMotion.Surface("##inline-field-enter", position, IsOpen);
        using var font = MapDrawContext.Current.GetChromeFont(GratisTheme.TextSize * s, ChromeFontRole.Body)?.Push();
        ImGui.SetCursorScreenPos(position);
        if (focusSearch) {
            ImGui.SetKeyboardFocusHere();
            focusSearch = false;
        }
        queryEmptyBeforeInput = query.Length == 0;
        var face = PanelSearch && size.X < 72 * s
            ? FieldFaces.Palette with { Hint = "Search", Padding = new(GratisTheme.Grid, 0), ClearWidthDivisor = 2 }
            : FieldFaces.Palette;
        var field = TextField.Draw(queryInputId, ref query, new(face, size, s));
        ClearBounds = field.ClearBounds;
        if (field.Cleared)
            SetQuery("");
        Search(MapDrawContext.Current.Config);
        ImGui.EndDisabled();
    }
    private PlaceResult[] results = [];
    private readonly PaletteRowNames rowNames = new();
    private PlaceResult[] previousResults = [];
    private PaletteExpansion[] previousExpansions = [];
    private PaletteZone[] previousBrowserZones = [];
    private uint? previousExpansion;
    private bool previousHome;
    private int previousScope;
    private int viewRevision;
    private void RememberView() {
        previousResults = results;
        previousExpansions = expansions;
        previousBrowserZones = browserZones;
        previousExpansion = expansion;
        previousHome = string.IsNullOrWhiteSpace(searched);
        previousScope = Math.Max(0, searchedScope);
        viewRevision++;
    }
    private int windowPresetRevision = -1;
    private WindowPresetSettings? windowPresetSettings;
    private readonly List<string> recentQueries = [];
    private PaletteExpansion[] expansions = [];
    private PaletteZone[] browserZones = [];
    private uint? expansion;
    private int browserSelection;
    private PlaceResult?[] nearby = new PlaceResult?[NearbyCards.Length];
    private string?[] nearbyTitles = new string?[NearbyCards.Length];
    public uint? BrowsedExpansion => expansion;
    public int BrowserSelection => browserSelection;
    public IReadOnlyList<PaletteExpansion> Expansions => expansions;
    public Vector2 FirstResultCenter { get; private set; }
    public Vector2 ConfirmationCenter { get; private set; }
    private bool queryEmptyBeforeInput = true;
    private bool Home => string.IsNullOrWhiteSpace(query);
    public void BrowseExpansion(uint? id) {
        RememberView();
        confirming = null;
        message = "";
        expansion = id;
        browserSelection = 0;
        ResetZones();
        resetBrowserScroll = true;
        revision = -1;
        scrollSelection = false;
        focusSearch = true;
    }

    public void Open(string text = "") {
        if (MapDrawContext.Current.IsPvP) {
            Close(false);
            return;
        }
        IsOpen = CapturesInput = true;
        visibleChoice = default;
        pressedResult = null;
        focusSearch = true;
        query = text;
        scope = 0;
        questFilter = 0;
        selected = 0;
        queryInputId = $"##place-query-{++openSerial}";
        revision = -1;
        searchedScope = -1;
        confirming = null;
        message = "";
        expansion = null;
        browserSelection = 0;
        ResetZones();
        resetBrowserScroll = true;
        using (BenchmarkProbe.Measure(BenchmarkSection.PaletteOpen))
            source.Opening();
        source.Used();
    }

    public void Close(bool restoreFocus = true) {
        IsOpen = false;
        confirming = null;
        if (restoreFocus)
            ImGui.SetWindowFocus();
    }

    public void Prepare(MapDrawingConfig config, bool focused) {
        if (MapDrawContext.Current.IsPvP) {
            Close(false);
            CapturesInput = false;
            return;
        }
        CapturesInput = IsOpen;
        if (!config.IsGratis || !config.Palette) {
            IsOpen = false;
            CapturesInput = false;
            return;
        }
        if (swallowEscape) {
            swallowEscape = ImGui.IsKeyDown(ImGuiKey.Escape);
            if (swallowEscape) {
                CapturesInput = true;
                ImGui.SetNextFrameWantCaptureKeyboard(true);
            }
        }
        if (IsOpen && !focused) {
            Close(false);
            CapturesInput = false;
            return;
        }
        if (!IsOpen)
            return;
        if ((ImGui.IsMouseClicked(ImGuiMouseButton.Left) || ImGui.IsMouseClicked(ImGuiMouseButton.Right))
            && !Contains(FieldBounds, ImGui.GetMousePos())
            && !Contains(new(PanelMin.X, PanelMin.Y, PanelMax.X, PanelMax.Y), ImGui.GetMousePos())
            && !ToolbarPress(ImGui.GetMousePos())) {
            Close();
            CapturesInput = false;
            ImGui.SetNextFrameWantCaptureKeyboard(false);
            ImGui.SetNextFrameWantCaptureMouse(false);
            return;
        }
        CapturesInput = true;
        ImGui.SetNextFrameWantCaptureKeyboard(true);
        ImGui.SetNextFrameWantCaptureMouse(true);
        if (ImGui.IsKeyPressed(ImGuiKey.Escape, false)) {
            swallowEscape = true;
            if (Home && expansion != null)
                BrowseExpansion(null);
            else
                Close();
            return;
        }
        source.Refresh();
    }

    private static bool ToolbarPress(Vector2 pointer) {
        var buttons = MapToolbarDrawing.ButtonBounds;
        if (!ImGui.IsMouseClicked(ImGuiMouseButton.Left))
            return Contains(buttons[0], pointer);
        foreach (var button in buttons)
            if (Contains(button, pointer))
                return true;
        return false;
    }

    private static bool Contains(Vector4 rect, Vector2 p) => rect.Z > rect.X && rect.W > rect.Y && p.X >= rect.X
        && p.X <= rect.Z && p.Y >= rect.Y && p.Y <= rect.W;

    private void Search(MapDrawingConfig config) {
        using var benchmark = BenchmarkProbe.Measure(BenchmarkSection.Search);
        var windows = MapDrawContext.Current.WindowPresets;
        if (windowPresetRevision != windows.Revision || windowPresetSettings != config.WindowPresetOptions) {
            windowPresetRevision = windows.Revision;
            windowPresetSettings = config.WindowPresetOptions;
            revision = -1;
        }
        var changed = searched != query || searchedScope != scope || searchedQuestFilter != questFilter;
        if (changed)
            nearest = NearestPlaces.Parse(query, out _);
        var currentRevision = Home || nearest ? source.Revision : source.SearchRevision;
        if (!changed && revision == currentRevision && context == source.Context
            && showUnattuned == config.PaletteShowUnattuned)
            return;
        if (changed)
            RememberView();
        if (changed)
            browserSelection = 0;
        if (searchedScope != scope) {
            expansion = null;
            ResetZones();
            resetBrowserScroll = true;
        }
        if (changed) {
            selected = 0;
            scrollSelection = true;
            if (Home)
                resetBrowserScroll = true;
            confirming = null;
            message = "";
        }
        searched = query;
        searchedScope = scope;
        searchedQuestFilter = questFilter;
        revision = currentRevision;
        context = source.Context;
        showUnattuned = config.PaletteShowUnattuned;
        var entries = Home ? source.Entries : nearest
            ? source.Entries.Concat(MapDrawContext.Current.MarkerTargets.Entries)
            : source.Entries.Append(MainStoryObjective.Action with { QuestBucket = QuestBucket.Scenario });
        if (!Home && !nearest && config is Gratis.Data.SystemConfig systemConfig)
            entries = entries.Concat(windows.Commands(systemConfig));
        if (Home || nearest || confirming?.Target.IsShard == true)
            entries = entries.ToArray();
        var searchable = Home && scope == 0
            ? entries.Where(p => p.Kind is PlaceKind.Zone or PlaceKind.Aetheryte) : entries;
        if (PlaceSearch.Parse(query, scopes[scope]).Scope == PlaceKind.Quest)
            searchable = searchable.Where(p => p.Kind == PlaceKind.Quest);
        using (BenchmarkProbe.Measure(BenchmarkSection.PaletteFind))
            results = PaletteBrowser.Distinct(PlaceSearch.Find(searchable, query, scopes[scope], context, recent,
                source.Access, showUnattuned, currentMapMarkersOnly: !Home));
        Array.Clear(questCounts);
        if (PlaceSearch.Parse(query, scopes[scope]).Scope == PlaceKind.Quest) {
            foreach (var result in results) {
                questCounts[0]++;
                var index = Array.IndexOf(questFilters, (QuestBucket?)result.Place.QuestBucket);
                questCounts[index < 0 ? questFilters.Length - 1 : index]++;
            }
            if (questFilters[questFilter] is { } bucket)
                results = results.Where(r => r.Place.QuestBucket == bucket).ToArray();
        }
        using (BenchmarkProbe.Measure(BenchmarkSection.PaletteBrowse)) {
            expansions = Home ? PaletteBrowser.Expansions(entries, results.Select(r => r.Place)) : [];
            if (Home && expansion is { } ex)
                results = results.Where(r => r.Place.Expansion == ex).ToArray();
            RefreshZones(Home && expansion != null ? PaletteBrowser.Zones(results, entries) : []);
        }
        if (Home && expansion == null && scope == 0)
            using (BenchmarkProbe.Measure(BenchmarkSection.PaletteNearby))
                nearby = FindNearby();
        if (confirming is { } quote && (!results.Any(row => row.Place == quote.Target && row.Access.Attuned)
            || quote.Target.IsShard && !entries.Contains(quote.Destination)))
            ExpireQuote();
        if (nearest && context.Player == null) {
            confirming = null;
            message = "Player position is unavailable on the selected map.";
        }
        selected = Math.Clamp(selected, 0, Math.Max(0, results.Length - 1));
    }

    private void ChangeScope(int next) {
        scope = next;
        questFilter = 0;
        query = PlaceSearch.Parse(query, PlaceKind.All).Query;
        queryInputId = $"##place-query-{++openSerial}";
        focusSearch = true;
    }

    private static bool BeginChild(string id, Vector2 size, ImGuiWindowFlags flags) {
        var bar = UiMotion.ScrollbarBegin(id, flags);
#if GRATIS_PREVIEW
        var visible = ImGui.BeginChild(id, size, ImGuiChildFlags.AlwaysUseWindowPadding, flags);
#else
        var visible = ImGui.BeginChild(id, size, false, flags | ImGuiWindowFlags.AlwaysUseWindowPadding);
#endif
        UiMotion.ScrollbarEnd(bar, visible);
        return visible;
    }

    private void Activate(PlaceEntry place) {
        if (MapDrawContext.Current.Config is Gratis.Data.SystemConfig config
            && MapDrawContext.Current.WindowPresets.Activate(place.Id, config)) {
            Close();
            return;
        }
        if (place.Id == MainStoryObjective.Action.Id) {
            source.ShowMainStory();
            Close();
            return;
        }
        if (!string.IsNullOrWhiteSpace(query)) {
            recentQueries.Remove(query);
            recentQueries.Insert(0, query);
            if (recentQueries.Count > 6)
                recentQueries.RemoveAt(recentQueries.Count - 1);
        }
        recent[place.Id] = ++sequence;
        if (recent.Count > 128) {
            string? oldest = null;
            long rank = long.MaxValue;
            foreach (var item in recent)
                if (item.Value < rank) {
                    rank = item.Value;
                    oldest = item.Key;
                }
            if (oldest != null)
                recent.Remove(oldest);
        }
        source.Show(place);
        Close();
    }

    private bool UseSelectedResult(PlaceResult result, MapDrawingConfig config, bool offerVisible,
        MapAssistance.TravelOffer? guide) {
        var previous = ImGui.GetFrameCount() - 1;
        if (visibleChoice.Frame != previous || visibleChoice.Place != result.Place) {
            scrollSelection = true;
            return false;
        }
        if (!ImGui.GetIO().KeyAlt || !config.PaletteTeleportButton) {
            Activate(result.Place);
            return true;
        }
        if (!offerVisible || !visibleChoice.OfferVisible || visibleChoice.Access != result.Access || visibleChoice.Guide != guide) {
            scrollSelection = true;
            return false;
        }
        Teleport(result, false, fromButton: false);
        return true;
    }

    private const string ChangedDetails = "Travel details changed. Choose a destination again.";
    private void ExpireQuote() {
        confirming = null;
        revision = -1;
        visibleChoice = default;
        message = ChangedDetails;
    }

    private bool QuoteCurrent(TravelQuote quote) => quote.MapId == context.MapId && quote.TerritoryId == context.TerritoryId
        && source.Access(quote.Target) == quote.Selection.Access && source.Access(quote.Destination) == quote.Access;

    private static string TravelReason(PlaceEntry place, PlaceAccess access, out MapAssistance.TravelOffer? guide) {
        guide = null;
        if (place.Kind != PlaceKind.Aetheryte)
            return "This place is display-only.";
        var assistance = MapDrawContext.Current.Assistance;
        var reason = assistance?.UnavailableReason ?? "";
        if (reason.Length > 0) return reason;
        if (place.IsShard && assistance != null)
            return assistance.GuideReason(place, out guide);
        return UnavailableReason.Travel(access.Attuned, place.IsShard, access.Cost);
    }

    private void Teleport(PlaceResult result, bool confirmed, bool fromButton = true) {
        if (!IsOpen || !MapDrawContext.Current.Config.PaletteTeleportButton)
            return;
        var place = result.Place;
        var access = source.Access(place);
        if (access != result.Access) {
            ExpireQuote();
            return;
        }
        confirming = null;
        message = TravelReason(place, access, out _);
        if (message.Length > 0)
            return;
        var travel = MapDrawContext.Current.Assistance?.CanOffer(place) == true
            ? MapDrawContext.Current.Assistance.Request(place, confirmed) : source.Teleport(place, confirmed);
        if (travel.Outcome == TravelOutcome.Confirm) {
            var destination = place.IsShard ? source.Entries.FirstOrDefault(p => p.Kind == PlaceKind.Aetheryte
                && !p.IsShard && p.AetheryteId == place.HubId) : place;
            if (destination == null) {
                ExpireQuote();
                return;
            }
            confirming = new(result, destination, source.Access(destination), context.MapId, context.TerritoryId,
                travel.Detail, fromButton ? ImGui.GetTime() + MapAssistance.ConfirmDelay : 0);
            resetQuoteScroll = true;
            return;
        }
        message = travel.Message;
        if (travel.Succeeded || MapDrawContext.Current.Assistance?.GuideTarget?.Id == place.Id)
            Close();
    }
}
