using System;
using System.Collections.Generic;
using System.Linq;
using Gratis.Rendering;

namespace Gratis.Windows;

public sealed partial class SettingsLayout {
    private static HashSet<string> AdvancedPaths() {
        string[] advanced = [
            "MapColour.HueShift", "MapColour.Tint", "MapColour.TintStrength", "MapColour.GradientEnabled",
            "MapColour.Shadow", "MapColour.Mid", "MapColour.Highlight", "FeatherWidth", "RingThickness",
            "RingColorA", "RingColorB", "RingAccentColor", "RingAngle", "RingSweepWidth", "RingIntensity",
            "RingRotate", "RingRotationSpeed", "MapBorder", "MapBorderColor", "MapBorderThickness", "MapGlow",
            "MapGlowColor", "MapGlowSize", "MapGlowPulse", "MapGlowSpeed", "MapVignette",
            "TravelConfirmGil", "RememberMapLens", "FollowReturnIdleSeconds", "FollowReturnEaseMs",
            "LockCenterOnMap", "ZoomLocked", "UseLinearZoom", "ZoomSpeed", "PaletteImagery",
            "PaletteMaxResults", "QuestLogWidth", "SwitchInDuties", "EdgePointerMax",
            "EdgePointerDistance", "ScaleTextWithZoom", "HideOverlappingLabels", "SpotlightDim", "SpotlightPulse",
            "SpotlightSeconds",
            "CustomLenses", "LensTintsMap", "LensCycleKey", "PeekKey",
            "PinMaxPerMap", "PoiMarkerColor", "TransportMarkerColor", "ObjectiveMarkerColor", "LinkMarkerColor",
            "ServiceMarkerColor", "PartyMarkerColor", "OtherPlayerMarkerColor", "UsePartyMemberMarkerColor",
            "PartyMemberMarkerColor", "EnemyEngagedMarkerColor",
            "EnemyIdleMarkerColor", "UseHuntRankMarkerColors", "HuntRankAMarkerColor", "HuntRankBMarkerColor",
            "HuntRankSMarkerColor", "HuntRankSSMarkerColor", "ScalePlayerCone", "PlayerInnerHighlight", "SoftConeLength",
            "SoftConeOpacity", "ConeSize", "PlayerConeColor", "PlayerConeOutlineColor", "ShowRadarInDuties",
            "RadarColor", "RadarOutlineColor", "AreaColor", "AreaOutlineColor", "QuestAreaColor", "QuestAreaOutlineColor",
            "ChromeTitleMinAlpha", "ChromeControlsMinAlpha", "ChromeIdleDelay", "ChromeFadeDurationMs",
            "GhostRestoreDelay", "ToolbarAnchor", "LocationAnchor", "CoordinateAnchor",
            "TravelCardAnchor", "SegmentedToolbar", "IconSize", "ToolbarFade", "TitleCorner", "TitleOffset",
            "TitleBelowToolbar", "TitleScale", "TitleSeparator", "TitleFont", "TitleBold", "TitleStacked",
            "TitleSecondaryAbove", "TitleSecondaryScale", "TitleLineSpacing", "TitleSecondaryColor", "TitleColor",
            "TitleOutline", "TitleOutlineColor", "TitleBackground", "TitleBackgroundColor", "TitlePadding",
            "TitleRounding", "TitleBorder", "TitleBorderColor", "ShowUpdateNotice", "ShowFeedbackButton",
            "ShowRegionLabel", "ShowMapLabel", "ShowAreaLabel", "ShowSubAreaLabel",
            "CoordinateTextColor", "CoordinateBarFade", "HoverCardStyle", "HoverCardSwatch", "FlagArrivalRadius",
            "Motion.Pings", "Motion.PingSeconds", "Motion.TrailSeconds", "Motion.TrailOpacity", "Motion.EaseFollow",
            "Motion.EaseZoom", "Motion.PanInertiaStrength", "Motion.SettleSeconds", "Motion.ZoneTransition",
            "Motion.ZoneSeconds", "Motion.ZoneSlidePixels",
            "ClassicMoveHandle", "HideWindowFrame", "HideWindowBackground", "BlurBackground", "BlurStrength", "DebugMode",
        ];
        return [.. advanced, .. Enum.GetValues<MarkerGroup>().Select(group => "Filters." + group)];
    }
}
