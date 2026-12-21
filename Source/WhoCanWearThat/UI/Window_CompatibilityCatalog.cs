using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using WhoCanWearThat.Compatibility;
using WhoCanWearThat.Core;

namespace WhoCanWearThat.UI
{
    public enum CatalogMode
    {
        Apparel = 0,
        Weapons = 1,
    }

    /// <summary>
    /// Searchable, filterable, virtualized gear catalog window showing all apparel or weapons
    /// compatible with a chosen humanoid race. All filtering runs only when filters change.
    /// </summary>
    public sealed class Window_CompatibilityCatalog : Window
    {
        private enum SortOption
        {
            Name = 0,
            MarketValue = 1,
            TechLevel = 2,
            Mod = 3,
            ExclusiveFirst = 4,
        }

        private enum GenderFilterOption
        {
            All = 0,
            MaleUsable = 1,
            FemaleUsable = 2,
            RestrictedOnly = 3,
        }

        private enum WeaponTypeFilterOption
        {
            All = 0,
            Ranged = 1,
            Melee = 2,
            Unique = 3,
        }

        private sealed class ModFacet
        {
            public ModContentPack ModPack;
            public string ModName;
            public int Count;
        }

        private const float RowHeight = 36f;
        private const float ScrollbarWidth = 18f;
        private const float HeaderHeight = 34f;
        private const float FilterRowHeight = 28f;
        private const float FilterGap = 6f;

        private static readonly Color ActiveToggleBg = new Color(0.24f, 0.44f, 0.30f, 0.92f);
        private static readonly Color ActiveToggleBorder = new Color(0.45f, 0.85f, 0.55f, 0.95f);
        private static readonly Color InactiveToggleBg = new Color(0.18f, 0.20f, 0.23f, 0.90f);
        private static readonly Color HeaderBarBg = new Color(0.12f, 0.14f, 0.17f, 0.88f);
        private static readonly Color HarActiveColor = new Color(0.45f, 0.88f, 0.55f);
        private static readonly Color HarInactiveColor = new Color(0.75f, 0.78f, 0.82f);
        private static readonly Color BadgeExclusiveColor = new Color(0.95f, 0.72f, 0.28f);
        private static readonly Color BadgeUniqueColor = new Color(0.86f, 0.64f, 1.00f);
        private static readonly Color BadgeSameModColor = new Color(0.45f, 0.82f, 1.00f);
        private static readonly Color BadgeCraftableColor = new Color(0.55f, 0.88f, 0.55f);
        private static readonly Color BadgeMetaColor = new Color(0.84f, 0.72f, 0.95f);
        private static readonly Color SubtleTextColor = new Color(0.74f, 0.77f, 0.81f);

        private ThingDef selectedRace;
        private RaceCatalogEntry catalogEntry;
        private CatalogMode mode;
        private readonly string sourcePawnLabel;

        private readonly QuickSearchWidget searchWidget = new QuickSearchWidget();
        private string lastSearchText = string.Empty;

        private bool filterRaceExclusive;
        private bool filterSameMod;
        private bool filterCraftable;
        private DevelopmentalStage stageFilter = DevelopmentalStage.None;
        private GenderFilterOption genderFilter = GenderFilterOption.All;
        private ApparelLayerDef layerFilter;
        private WeaponTypeFilterOption weaponTypeFilter = WeaponTypeFilterOption.All;
        private ModContentPack modFilter;
        private bool filterUnknownMod;
        private SortOption sortOption = SortOption.Name;

        private bool filtersDirty = true;
        private bool facetsDirty = true;
        private Vector2 scrollPosition;

        private readonly List<CatalogItemRecord> filteredItems = new List<CatalogItemRecord>();
        private readonly List<ApparelLayerDef> availableLayers = new List<ApparelLayerDef>();
        private readonly List<ModFacet> availableMods = new List<ModFacet>();

        public override Vector2 InitialSize => new Vector2(960f, 700f);

        public Window_CompatibilityCatalog(ThingDef initialRace, CatalogMode initialMode, Pawn sourcePawn = null)
        {
            selectedRace = initialRace ?? ThingDefOf.Human;
            mode = initialMode;
            sourcePawnLabel = sourcePawn != null ? sourcePawn.LabelShortCap.ToString() : null;

            if (sourcePawn != null)
            {
                if (ModsConfig.BiotechActive)
                {
                    DevelopmentalStage normalized = GearEvaluator.NormalizeStage(sourcePawn.DevelopmentalStage);
                    if (normalized != DevelopmentalStage.None)
                        stageFilter = normalized;
                }

                if (sourcePawn.gender == Gender.Male)
                    genderFilter = GenderFilterOption.MaleUsable;
                else if (sourcePawn.gender == Gender.Female)
                    genderFilter = GenderFilterOption.FemaleUsable;
            }

            doCloseX = true;
            resizeable = true;
            draggable = true;
            forcePause = false;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;

            EnsureCatalogLoaded();
        }

        public override void DoWindowContents(Rect inRect)
        {
            EnsureCatalogLoaded();

            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Color prevColor = GUI.color;

            try
            {
                float y = 0f;
                float w = inRect.width;

                DrawHeader(new Rect(0f, y, w - 30f, HeaderHeight));
                y += HeaderHeight + 8f;

                DrawModeAndStatusBar(new Rect(0f, y, w, FilterRowHeight));
                y += FilterRowHeight + 6f;

                DrawSearchAndSortRow(new Rect(0f, y, w, FilterRowHeight));
                y += FilterRowHeight + 6f;

                DrawFilterChipsRow(new Rect(0f, y, w, FilterRowHeight));
                y += FilterRowHeight + 8f;

                string currentSearch = searchWidget.filter != null ? (searchWidget.filter.Text ?? string.Empty) : string.Empty;
                if (!string.Equals(currentSearch, lastSearchText, StringComparison.Ordinal))
                {
                    lastSearchText = currentSearch;
                    filtersDirty = true;
                }

                if (facetsDirty)
                {
                    RebuildFacets();
                    facetsDirty = false;
                }

                if (filtersDirty)
                {
                    RebuildFilteredList();
                    filtersDirty = false;
                }

                Rect listRect = new Rect(0f, y, w, Mathf.Max(60f, inRect.height - y));
                DrawVirtualizedList(listRect);
            }
            finally
            {
                Text.Font = prevFont;
                Text.Anchor = prevAnchor;
                GUI.color = prevColor;
            }
        }

        private void EnsureCatalogLoaded()
        {
            if (!GearEvaluator.SupportsSameModFilter(selectedRace))
                filterSameMod = false;

            if (catalogEntry == null || catalogEntry.Race != selectedRace)
            {
                catalogEntry = CompatibilityCache.GetOrBuildRaceCatalog(selectedRace);
                facetsDirty = true;
                filtersDirty = true;
                scrollPosition = Vector2.zero;
            }
        }

        private void DrawHeader(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, HeaderBarBg);

            float x = rect.x + 8f;
            Rect iconRect = new Rect(x, rect.y + 4f, 26f, 26f);
            DrawThingIconSafe(iconRect, selectedRace);
            x += 34f;

            string raceDisplayName = CompatibilityCache.GetDisplayName(selectedRace, includeHarTag: true);
            string raceBtnLabel = raceDisplayName + " ▼";

            Text.Font = GameFont.Small;
            float maxRaceBtnWidth = Mathf.Min(380f, rect.width * 0.45f);
            float raceBtnWidth = Mathf.Clamp(Text.CalcSize(raceBtnLabel).x + 24f, 220f, Mathf.Max(220f, maxRaceBtnWidth));

            string title = "WCWT_Window_Title".Translate(CompatibilityCache.GetDisplayName(selectedRace, includeHarTag: false)).ToString();
            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = Color.white;

            float titleWidth = Mathf.Max(120f, rect.xMax - x - raceBtnWidth - 16f);
            Widgets.Label(new Rect(x, rect.y, titleWidth, rect.height), title);

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            Rect raceBtnRect = new Rect(rect.xMax - raceBtnWidth - 8f, rect.y + 4f, raceBtnWidth, rect.height - 8f);
            TooltipHandler.TipRegion(raceBtnRect, raceDisplayName);
            if (Widgets.ButtonText(raceBtnRect, raceBtnLabel))
            {
                OpenRaceSelectorMenu();
            }
        }

        private void DrawModeAndStatusBar(Rect rect)
        {
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;

            int apparelCount = catalogEntry != null ? catalogEntry.Apparel.Count : 0;
            int weaponCount = catalogEntry != null ? catalogEntry.Weapons.Count : 0;

            float tabWidth = 170f;
            Rect apparelTab = new Rect(rect.x, rect.y, tabWidth, rect.height);
            Rect weaponTab = new Rect(apparelTab.xMax + FilterGap, rect.y, tabWidth, rect.height);

            if (DrawToggleButton(apparelTab, "WCWT_Tab_Apparel".Translate(apparelCount).ToString(), mode == CatalogMode.Apparel))
            {
                if (mode != CatalogMode.Apparel)
                {
                    mode = CatalogMode.Apparel;
                    facetsDirty = true;
                    filtersDirty = true;
                    scrollPosition = Vector2.zero;
                }
            }

            if (DrawToggleButton(weaponTab, "WCWT_Tab_Weapons".Translate(weaponCount).ToString(), mode == CatalogMode.Weapons))
            {
                if (mode != CatalogMode.Weapons)
                {
                    mode = CatalogMode.Weapons;
                    facetsDirty = true;
                    filtersDirty = true;
                    scrollPosition = Vector2.zero;
                }
            }

            float rightX = rect.xMax;
            int totalInMode = mode == CatalogMode.Apparel ? apparelCount : weaponCount;
            string showingText = "WCWT_Status_Showing".Translate(filteredItems.Count, totalInMode).ToString();
            Vector2 showingSize = Text.CalcSize(showingText);
            float showingW = showingSize.x + 12f;
            Rect showingRect = new Rect(rightX - showingW, rect.y, showingW, rect.height);
            Text.Anchor = TextAnchor.MiddleRight;
            GUI.color = Color.white;
            Widgets.Label(showingRect, showingText);
            rightX = showingRect.x - 10f;

            bool harActive = HarBridge.IsHarActive;
            string harText = (harActive ? "WCWT_Status_HarOn" : "WCWT_Status_HarOff").Translate().ToString();
            Text.Font = GameFont.Tiny;
            Vector2 harSize = Text.CalcSize(harText);
            float harW = harSize.x + 16f;
            Rect harRect = new Rect(rightX - harW, rect.y + 4f, harW, rect.height - 8f);
            Widgets.DrawBoxSolid(harRect, new Color(0.14f, 0.16f, 0.19f, 0.92f));
            GUI.color = harActive ? HarActiveColor : HarInactiveColor;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.DrawBox(harRect, 1);
            Widgets.Label(harRect, harText);
            TooltipHandler.TipRegion(harRect, (harActive ? "WCWT_Report_HarActive" : "WCWT_Report_HarInactive").Translate().ToString());
            rightX = harRect.x - 8f;

            if (!string.IsNullOrEmpty(sourcePawnLabel))
            {
                string pawnText = "WCWT_Context_FromPawn".Translate(sourcePawnLabel).ToString();
                Vector2 pawnSize = Text.CalcSize(pawnText);
                float pawnW = Mathf.Min(180f, pawnSize.x + 12f);
                if (rightX - pawnW > weaponTab.xMax + 8f)
                {
                    Rect pawnRect = new Rect(rightX - pawnW, rect.y, pawnW, rect.height);
                    GUI.color = SubtleTextColor;
                    Text.Anchor = TextAnchor.MiddleRight;
                    Widgets.Label(pawnRect, pawnText);
                }
            }

            GUI.color = Color.white;
        }

        private void DrawSearchAndSortRow(Rect rect)
        {
            float resetWidth = 80f;
            float sortWidth = 200f;
            float searchWidth = Mathf.Max(140f, rect.width - sortWidth - resetWidth - FilterGap * 2f);

            Rect searchRect = new Rect(rect.x, rect.y + 2f, searchWidth, 24f);
            searchWidget.OnGUI(searchRect, MarkDirty, MarkDirty);

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;
            Rect sortRect = new Rect(searchRect.xMax + FilterGap, rect.y, sortWidth, rect.height);
            string sortLabel = "WCWT_Sort_Prefix".Translate(GetSortLabel(sortOption)).ToString();
            if (Widgets.ButtonText(sortRect, sortLabel))
            {
                OpenSortMenu();
            }

            Rect resetRect = new Rect(sortRect.xMax + FilterGap, rect.y, resetWidth, rect.height);
            if (Widgets.ButtonText(resetRect, "WCWT_Filter_Reset".Translate().ToString()))
            {
                ResetFilters();
            }
        }

        private void DrawFilterChipsRow(Rect rect)
        {
            Text.Font = GameFont.Tiny;
            float x = rect.x;
            float h = rect.height;

            // Toggles
            float exclusiveW = 112f;
            Rect exclusiveRect = new Rect(x, rect.y, exclusiveW, h);
            TooltipHandler.TipRegion(exclusiveRect, "WCWT_Filter_RaceExclusiveTip".Translate().ToString());
            if (DrawToggleButton(exclusiveRect, "WCWT_Filter_RaceExclusive".Translate().ToString(), filterRaceExclusive))
            {
                filterRaceExclusive = !filterRaceExclusive;
                MarkDirty();
            }
            x += exclusiveW + FilterGap;

            if (GearEvaluator.SupportsSameModFilter(selectedRace))
            {
                float sameModW = 86f;
                Rect sameModRect = new Rect(x, rect.y, sameModW, h);
                TooltipHandler.TipRegion(sameModRect, "WCWT_Filter_SameModTip".Translate().ToString());
                if (DrawToggleButton(sameModRect, "WCWT_Filter_SameMod".Translate().ToString(), filterSameMod))
                {
                    filterSameMod = !filterSameMod;
                    MarkDirty();
                }
                x += sameModW + FilterGap;
            }

            float craftableW = 84f;
            Rect craftableRect = new Rect(x, rect.y, craftableW, h);
            TooltipHandler.TipRegion(craftableRect, "WCWT_Filter_CraftableTip".Translate().ToString());
            if (DrawToggleButton(craftableRect, "WCWT_Filter_Craftable".Translate().ToString(), filterCraftable))
            {
                filterCraftable = !filterCraftable;
                MarkDirty();
            }
            x += craftableW + FilterGap;

            // Stage dropdown
            float stageW = 108f;
            Rect stageRect = new Rect(x, rect.y, stageW, h);
            string stageText = "WCWT_Filter_StagePrefix".Translate(GetStageFilterLabel(stageFilter)).ToString();
            if (Widgets.ButtonText(stageRect, stageText))
            {
                OpenStageMenu();
            }
            x += stageW + FilterGap;

            if (mode == CatalogMode.Apparel)
            {
                float layerW = 148f;
                Rect layerRect = new Rect(x, rect.y, layerW, h);
                string layerName = layerFilter != null
                    ? layerFilter.LabelCap.ToString()
                    : "WCWT_Filter_AllLayers".Translate().ToString();
                if (Widgets.ButtonText(layerRect, "WCWT_Filter_LayerPrefix".Translate(layerName).ToString()))
                {
                    OpenLayerMenu();
                }
                x += layerW + FilterGap;

                float genderW = 140f;
                Rect genderRect = new Rect(x, rect.y, genderW, h);
                if (Widgets.ButtonText(genderRect, "WCWT_Filter_GenderPrefix".Translate(GetGenderFilterLabel(genderFilter)).ToString()))
                {
                    OpenGenderMenu();
                }
                x += genderW + FilterGap;
            }
            else
            {
                float typeW = 132f;
                Rect typeRect = new Rect(x, rect.y, typeW, h);
                if (Widgets.ButtonText(typeRect, "WCWT_Filter_WeaponTypePrefix".Translate(GetWeaponTypeLabel(weaponTypeFilter)).ToString()))
                {
                    OpenWeaponTypeMenu();
                }
                x += typeW + FilterGap;
            }

            float modW = Mathf.Max(110f, rect.xMax - x);
            Rect modRect = new Rect(x, rect.y, modW, h);
            string selectedModName = GetSelectedModLabel();
            if (Widgets.ButtonText(modRect, "WCWT_Filter_ModPrefix".Translate(TruncateLabel(selectedModName, 22)).ToString()))
            {
                OpenModMenu();
            }
        }

        private void DrawVirtualizedList(Rect outRect)
        {
            Widgets.DrawBoxSolid(outRect, new Color(0.10f, 0.11f, 0.13f, 0.72f));
            GUI.color = new Color(1f, 1f, 1f, 0.12f);
            Widgets.DrawBox(outRect, 1);
            GUI.color = Color.white;

            if (filteredItems.Count == 0)
            {
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = SubtleTextColor;
                Widgets.Label(outRect, "WCWT_Empty_NoMatches".Translate().ToString());
                GUI.color = Color.white;
                return;
            }

            Rect innerRect = outRect.ContractedBy(2f);
            float totalHeight = filteredItems.Count * RowHeight;
            Rect viewRect = new Rect(0f, 0f, innerRect.width - ScrollbarWidth, Mathf.Max(innerRect.height, totalHeight));

            Widgets.BeginScrollView(innerRect, ref scrollPosition, viewRect);
            try
            {
                int firstIndex = Mathf.Max(0, Mathf.FloorToInt(scrollPosition.y / RowHeight));
                int lastIndex = Mathf.Min(
                    filteredItems.Count - 1,
                    Mathf.CeilToInt((scrollPosition.y + innerRect.height) / RowHeight));

                for (int i = firstIndex; i <= lastIndex; i++)
                {
                    Rect rowRect = new Rect(0f, i * RowHeight, viewRect.width, RowHeight);
                    DrawRow(rowRect, filteredItems[i], i);
                }
            }
            finally
            {
                Widgets.EndScrollView();
            }
        }

        private void DrawRow(Rect rowRect, CatalogItemRecord record, int index)
        {
            if (index % 2 == 1)
                Widgets.DrawAltRect(rowRect);

            if (Mouse.IsOver(rowRect))
                Widgets.DrawHighlightIfMouseover(rowRect);

            float right = rowRect.xMax - 6f;

            // InfoCard button first so clicking (i) doesn't also trigger the row click.
            Rect infoRect = new Rect(right - 24f, rowRect.y + (rowRect.height - 24f) * 0.5f, 24f, 24f);
            bool infoClicked = Widgets.InfoCardButton(infoRect, record.Def);
            right = infoRect.x - 6f;

            // Market value column
            float valueW = 72f;
            Rect valueRect = new Rect(right - valueW, rowRect.y, valueW, rowRect.height);
            right = valueRect.x - 8f;

            // Mod name column
            float modW = Mathf.Clamp(rowRect.width * 0.19f, 110f, 175f);
            Rect modRect = new Rect(right - modW, rowRect.y, modW, rowRect.height);
            right = modRect.x - 8f;

            // Detail column (layers or weapon type/tech)
            float detailW = Mathf.Clamp(rowRect.width * 0.21f, 120f, 210f);
            Rect detailRect = new Rect(right - detailW, rowRect.y, detailW, rowRect.height);
            right = detailRect.x - 8f;

            // Icon
            Rect iconRect = new Rect(rowRect.x + 6f, rowRect.y + 4f, 28f, 28f);
            DrawThingIconSafe(iconRect, record.Def);

            // Label + badges area
            float labelLeft = iconRect.xMax + 8f;
            float labelAvailW = Mathf.Max(80f, right - labelLeft);

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = Color.white;

            Vector2 labelSize = Text.CalcSize(record.Label);
            float drawnLabelW = Mathf.Min(labelSize.x + 4f, labelAvailW);
            Rect labelRect = new Rect(labelLeft, rowRect.y, drawnLabelW, rowRect.height);
            Widgets.Label(labelRect, record.Label);

            // Compact inline badges if horizontal space permits.
            float bx = labelRect.xMax + 6f;
            float badgeAreaMax = right;
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            bool hoveredBadge = false;

            if (record.IsRaceRestricted)
            {
                string exclusiveTip = (selectedRace == ThingDefOf.Human
                    ? "WCWT_Badge_ExclusiveHumanTip"
                    : "WCWT_Badge_ExclusiveTip").Translate().ToString();
                if (DrawBadge(ref bx, badgeAreaMax, rowRect.y, rowRect.height, "WCWT_Badge_Exclusive".Translate().ToString(), BadgeExclusiveColor, exclusiveTip))
                    hoveredBadge = true;
            }
            if (!record.IsApparel && record.IsUnique)
            {
                if (DrawBadge(ref bx, badgeAreaMax, rowRect.y, rowRect.height, "WCWT_Badge_Unique".Translate().ToString(), BadgeUniqueColor, "WCWT_Badge_UniqueTip".Translate().ToString()))
                    hoveredBadge = true;
            }
            if (record.IsSameMod && GearEvaluator.SupportsSameModFilter(selectedRace))
            {
                string sameModTip = "WCWT_Badge_SameModTip".Translate(CompatibilityCache.GetDisplayName(selectedRace, includeHarTag: false)).ToString();
                if (DrawBadge(ref bx, badgeAreaMax, rowRect.y, rowRect.height, "WCWT_Badge_SameMod".Translate().ToString(), BadgeSameModColor, sameModTip))
                    hoveredBadge = true;
            }
            if (record.IsCraftable)
            {
                if (DrawBadge(ref bx, badgeAreaMax, rowRect.y, rowRect.height, "WCWT_Badge_Craftable".Translate().ToString(), BadgeCraftableColor, "WCWT_Badge_CraftableTip".Translate().ToString()))
                    hoveredBadge = true;
            }
            if (record.IsApparel && record.RequiredGender != Gender.None)
            {
                bool isMale = record.RequiredGender == Gender.Male;
                string genderLabel = (isMale ? "WCWT_Badge_Male" : "WCWT_Badge_Female").Translate().ToString();
                string genderTip = (isMale ? "WCWT_Badge_MaleTip" : "WCWT_Badge_FemaleTip").Translate().ToString();
                if (DrawBadge(ref bx, badgeAreaMax, rowRect.y, rowRect.height, genderLabel, BadgeMetaColor, genderTip))
                    hoveredBadge = true;
            }

            // Detail text
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = SubtleTextColor;
            string detailText = record.IsApparel
                ? (string.IsNullOrEmpty(record.LayersSummary) ? record.BodyPartsSummary : record.LayersSummary)
                : ((record.IsRanged ? "WCWT_WeaponType_Ranged".Translate().ToString() : "WCWT_WeaponType_Melee".Translate().ToString())
                    + " · " + record.TechLevel.ToStringHuman().CapitalizeFirst());
            Widgets.Label(detailRect, TruncateLabel(detailText, 30));

            // Mod name
            Widgets.Label(modRect, TruncateLabel(record.ModName, 24));

            // Market value
            Text.Anchor = TextAnchor.MiddleRight;
            GUI.color = Color.white;
            Widgets.Label(valueRect, record.MarketValue.ToStringMoney());

            // Row tooltip
            if (!hoveredBadge && !Mouse.IsOver(infoRect) && Mouse.IsOver(rowRect))
            {
                TooltipHandler.TipRegion(rowRect, BuildRowTooltip(record));
            }

            if (!infoClicked && Widgets.ButtonInvisible(new Rect(rowRect.x, rowRect.y, infoRect.x - rowRect.x, rowRect.height)))
            {
                Find.WindowStack.Add(new Dialog_InfoCard(record.Def));
            }
        }

        private static bool DrawBadge(ref float x, float maxX, float rowY, float rowH, string text, Color color, string tooltip)
        {
            Vector2 sz = Text.CalcSize(text);
            float w = sz.x + 10f;
            if (x + w > maxX)
                return false;

            Rect r = new Rect(x, rowY + (rowH - 18f) * 0.5f, w, 18f);
            Color bg = new Color(color.r * 0.25f, color.g * 0.25f, color.b * 0.25f, 0.85f);
            Widgets.DrawBoxSolid(r, bg);
            GUI.color = new Color(color.r, color.g, color.b, 0.70f);
            Widgets.DrawBox(r, 1);
            GUI.color = color;
            Widgets.Label(r, text);
            GUI.color = Color.white;
            x += w + 4f;

            if (!string.IsNullOrEmpty(tooltip) && Mouse.IsOver(r))
            {
                TooltipHandler.TipRegion(r, tooltip);
                return true;
            }

            return false;
        }

        private string BuildRowTooltip(CatalogItemRecord record)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(record.Label);
            sb.AppendLine("WCWT_Row_DefName".Translate(record.Def.defName).ToString());
            sb.AppendLine("WCWT_Row_SourceMod".Translate(record.ModName).ToString());
            sb.AppendLine("WCWT_Row_MarketValue".Translate(record.MarketValue.ToStringMoney()).ToString());
            sb.AppendLine("WCWT_Row_TechLevel".Translate(record.TechLevel.ToStringHuman().CapitalizeFirst()).ToString());
            sb.AppendLine("WCWT_Report_LifeStages".Translate(GearEvaluator.FormatStagesLabel(record.SupportedStages)).ToString());

            if (record.IsApparel)
            {
                sb.AppendLine("WCWT_Report_Gender".Translate(GearEvaluator.FormatGenderLabel(record.RequiredGender)).ToString());
                if (!string.IsNullOrEmpty(record.LayersSummary))
                    sb.AppendLine("WCWT_Row_Layers".Translate(record.LayersSummary).ToString());
                if (!string.IsNullOrEmpty(record.BodyPartsSummary))
                    sb.AppendLine("WCWT_Row_BodyParts".Translate(record.BodyPartsSummary).ToString());
            }
            else if (record.IsUnique)
            {
                sb.AppendLine("WCWT_Badge_UniqueTip".Translate().ToString());
            }

            sb.AppendLine("WCWT_Report_Craftable".Translate((record.IsCraftable ? "WCWT_Yes" : "WCWT_No").Translate().ToString()).ToString());
            sb.AppendLine();
            sb.Append("WCWT_Row_ClickHint".Translate().ToString());
            return sb.ToString();
        }

        private void RebuildFacets()
        {
            availableLayers.Clear();
            availableMods.Clear();

            if (catalogEntry == null)
                return;

            List<CatalogItemRecord> source = mode == CatalogMode.Apparel ? catalogEntry.Apparel : catalogEntry.Weapons;

            Dictionary<ModContentPack, ModFacet> knownMods = new Dictionary<ModContentPack, ModFacet>();
            ModFacet unknownModFacet = null;
            HashSet<ApparelLayerDef> seenLayers = mode == CatalogMode.Apparel ? new HashSet<ApparelLayerDef>() : null;

            for (int i = 0; i < source.Count; i++)
            {
                CatalogItemRecord rec = source[i];
                if (rec.ModPack != null)
                {
                    if (!knownMods.TryGetValue(rec.ModPack, out ModFacet facet))
                    {
                        facet = new ModFacet { ModPack = rec.ModPack, ModName = rec.ModName, Count = 0 };
                        knownMods[rec.ModPack] = facet;
                    }
                    facet.Count++;
                }
                else
                {
                    if (unknownModFacet == null)
                        unknownModFacet = new ModFacet { ModPack = null, ModName = rec.ModName, Count = 0 };
                    unknownModFacet.Count++;
                }

                if (seenLayers != null && rec.Layers != null)
                {
                    for (int l = 0; l < rec.Layers.Count; l++)
                    {
                        ApparelLayerDef layer = rec.Layers[l];
                        if (layer != null && seenLayers.Add(layer))
                            availableLayers.Add(layer);
                    }
                }
            }

            if (seenLayers != null)
            {
                availableLayers.Sort((a, b) =>
                {
                    int cmp = a.drawOrder.CompareTo(b.drawOrder);
                    if (cmp != 0)
                        return cmp;
                    return StringComparer.OrdinalIgnoreCase.Compare(a.LabelCap.ToString(), b.LabelCap.ToString());
                });

                if (layerFilter != null && !seenLayers.Contains(layerFilter))
                    layerFilter = null;
            }

            availableMods.AddRange(knownMods.Values);
            if (unknownModFacet != null)
                availableMods.Add(unknownModFacet);

            availableMods.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.ModName, b.ModName));

            if (modFilter != null && !knownMods.ContainsKey(modFilter))
                modFilter = null;
            if (filterUnknownMod && unknownModFacet == null)
                filterUnknownMod = false;
        }

        private void RebuildFilteredList()
        {
            filteredItems.Clear();
            if (catalogEntry == null)
                return;

            List<CatalogItemRecord> source = mode == CatalogMode.Apparel ? catalogEntry.Apparel : catalogEntry.Weapons;
            string queryLower = string.IsNullOrEmpty(lastSearchText) ? null : lastSearchText.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(queryLower))
                queryLower = null;

            for (int i = 0; i < source.Count; i++)
            {
                CatalogItemRecord rec = source[i];

                if (filterRaceExclusive && !rec.IsRaceRestricted)
                    continue;
                if (filterSameMod && GearEvaluator.SupportsSameModFilter(selectedRace) && !rec.IsSameMod)
                    continue;
                if (filterCraftable && !rec.IsCraftable)
                    continue;

                if (stageFilter != DevelopmentalStage.None && (rec.SupportedStages & stageFilter) == DevelopmentalStage.None)
                    continue;

                if (mode == CatalogMode.Apparel)
                {
                    if (layerFilter != null && (rec.Layers == null || !rec.Layers.Contains(layerFilter)))
                        continue;

                    if (genderFilter == GenderFilterOption.MaleUsable && rec.RequiredGender == Gender.Female)
                        continue;
                    if (genderFilter == GenderFilterOption.FemaleUsable && rec.RequiredGender == Gender.Male)
                        continue;
                    if (genderFilter == GenderFilterOption.RestrictedOnly && rec.RequiredGender == Gender.None)
                        continue;
                }
                else
                {
                    if (weaponTypeFilter == WeaponTypeFilterOption.Ranged && !rec.IsRanged)
                        continue;
                    if (weaponTypeFilter == WeaponTypeFilterOption.Melee && !rec.IsMelee)
                        continue;
                    if (weaponTypeFilter == WeaponTypeFilterOption.Unique && !rec.IsUnique)
                        continue;
                }

                if (filterUnknownMod)
                {
                    if (rec.ModPack != null)
                        continue;
                }
                else if (modFilter != null && rec.ModPack != modFilter)
                {
                    continue;
                }

                if (queryLower != null && rec.SearchBlobLower.IndexOf(queryLower, StringComparison.Ordinal) < 0)
                    continue;

                filteredItems.Add(rec);
            }

            filteredItems.Sort(CompareRecords);
            searchWidget.noResultsMatched = filteredItems.Count == 0 && !string.IsNullOrEmpty(lastSearchText);
        }

        private int CompareRecords(CatalogItemRecord a, CatalogItemRecord b)
        {
            int cmp;
            switch (sortOption)
            {
                case SortOption.MarketValue:
                    cmp = b.MarketValue.CompareTo(a.MarketValue);
                    if (cmp != 0) return cmp;
                    break;
                case SortOption.TechLevel:
                    cmp = b.TechLevel.CompareTo(a.TechLevel);
                    if (cmp != 0) return cmp;
                    break;
                case SortOption.Mod:
                    cmp = StringComparer.OrdinalIgnoreCase.Compare(a.ModName, b.ModName);
                    if (cmp != 0) return cmp;
                    break;
                case SortOption.ExclusiveFirst:
                    cmp = b.IsRaceRestricted.CompareTo(a.IsRaceRestricted);
                    if (cmp != 0) return cmp;
                    cmp = b.IsSameMod.CompareTo(a.IsSameMod);
                    if (cmp != 0) return cmp;
                    break;
            }

            cmp = StringComparer.OrdinalIgnoreCase.Compare(a.Label, b.Label);
            if (cmp != 0) return cmp;
            return StringComparer.OrdinalIgnoreCase.Compare(a.DefNameLower, b.DefNameLower);
        }

        private void OpenRaceSelectorMenu()
        {
            IReadOnlyList<ThingDef> races = CompatibilityCache.HumanlikeRaces;
            List<FloatMenuOption> options = new List<FloatMenuOption>(races.Count);
            for (int i = 0; i < races.Count; i++)
            {
                ThingDef race = races[i];
                string label = CompatibilityCache.GetDisplayName(race, includeHarTag: true);

                options.Add(new FloatMenuOption(label, () =>
                {
                    if (selectedRace != race)
                    {
                        selectedRace = race;
                        if (!GearEvaluator.SupportsSameModFilter(race))
                            filterSameMod = false;
                        catalogEntry = null;
                        facetsDirty = true;
                        filtersDirty = true;
                        scrollPosition = Vector2.zero;
                    }
                }));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        private void OpenSortMenu()
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>
            {
                MakeSortOption(SortOption.Name),
                MakeSortOption(SortOption.MarketValue),
                MakeSortOption(SortOption.TechLevel),
                MakeSortOption(SortOption.Mod),
                MakeSortOption(SortOption.ExclusiveFirst),
            };
            Find.WindowStack.Add(new FloatMenu(options));
        }

        private FloatMenuOption MakeSortOption(SortOption option)
        {
            return new FloatMenuOption(GetSortLabel(option), () =>
            {
                if (sortOption != option)
                {
                    sortOption = option;
                    MarkDirty();
                }
            });
        }

        private void OpenStageMenu()
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>
            {
                new FloatMenuOption("WCWT_Filter_All".Translate().ToString(), () => { stageFilter = DevelopmentalStage.None; MarkDirty(); }),
                new FloatMenuOption("WCWT_Stage_Adult".Translate().ToString(), () => { stageFilter = DevelopmentalStage.Adult; MarkDirty(); }),
                new FloatMenuOption("WCWT_Stage_Child".Translate().ToString(), () => { stageFilter = DevelopmentalStage.Child; MarkDirty(); }),
                new FloatMenuOption("WCWT_Stage_Baby".Translate().ToString(), () => { stageFilter = DevelopmentalStage.Baby; MarkDirty(); }),
            };
            Find.WindowStack.Add(new FloatMenu(options));
        }

        private void OpenGenderMenu()
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>
            {
                new FloatMenuOption("WCWT_Filter_All".Translate().ToString(), () => { genderFilter = GenderFilterOption.All; MarkDirty(); }),
                new FloatMenuOption("WCWT_GenderFilter_MaleUsable".Translate().ToString(), () => { genderFilter = GenderFilterOption.MaleUsable; MarkDirty(); }),
                new FloatMenuOption("WCWT_GenderFilter_FemaleUsable".Translate().ToString(), () => { genderFilter = GenderFilterOption.FemaleUsable; MarkDirty(); }),
                new FloatMenuOption("WCWT_GenderFilter_RestrictedOnly".Translate().ToString(), () => { genderFilter = GenderFilterOption.RestrictedOnly; MarkDirty(); }),
            };
            Find.WindowStack.Add(new FloatMenu(options));
        }

        private void OpenWeaponTypeMenu()
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>
            {
                new FloatMenuOption("WCWT_Filter_All".Translate().ToString(), () => { weaponTypeFilter = WeaponTypeFilterOption.All; MarkDirty(); }),
                new FloatMenuOption("WCWT_WeaponType_Ranged".Translate().ToString(), () => { weaponTypeFilter = WeaponTypeFilterOption.Ranged; MarkDirty(); }),
                new FloatMenuOption("WCWT_WeaponType_Melee".Translate().ToString(), () => { weaponTypeFilter = WeaponTypeFilterOption.Melee; MarkDirty(); }),
            };

            if (CompatibilityCache.HasAnyUniqueWeapons)
            {
                options.Add(new FloatMenuOption("WCWT_WeaponType_Unique".Translate().ToString(), () => { weaponTypeFilter = WeaponTypeFilterOption.Unique; MarkDirty(); }));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        private void OpenLayerMenu()
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>(availableLayers.Count + 1)
            {
                new FloatMenuOption("WCWT_Filter_AllLayers".Translate().ToString(), () => { layerFilter = null; MarkDirty(); }),
            };

            for (int i = 0; i < availableLayers.Count; i++)
            {
                ApparelLayerDef layer = availableLayers[i];
                options.Add(new FloatMenuOption(layer.LabelCap.ToString(), () =>
                {
                    layerFilter = layer;
                    MarkDirty();
                }));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        private void OpenModMenu()
        {
            List<FloatMenuOption> options = new List<FloatMenuOption>(availableMods.Count + 1)
            {
                new FloatMenuOption("WCWT_Filter_AllMods".Translate().ToString(), () =>
                {
                    modFilter = null;
                    filterUnknownMod = false;
                    MarkDirty();
                }),
            };

            for (int i = 0; i < availableMods.Count; i++)
            {
                ModFacet facet = availableMods[i];
                string label = facet.ModName + " (" + facet.Count + ")";
                options.Add(new FloatMenuOption(label, () =>
                {
                    if (facet.ModPack == null)
                    {
                        modFilter = null;
                        filterUnknownMod = true;
                    }
                    else
                    {
                        modFilter = facet.ModPack;
                        filterUnknownMod = false;
                    }
                    MarkDirty();
                }));
            }

            Find.WindowStack.Add(new FloatMenu(options));
        }

        private void ResetFilters()
        {
            filterRaceExclusive = false;
            filterSameMod = false;
            filterCraftable = false;
            stageFilter = DevelopmentalStage.None;
            genderFilter = GenderFilterOption.All;
            layerFilter = null;
            weaponTypeFilter = WeaponTypeFilterOption.All;
            modFilter = null;
            filterUnknownMod = false;
            sortOption = SortOption.Name;
            searchWidget.Reset();
            lastSearchText = string.Empty;
            scrollPosition = Vector2.zero;
            MarkDirty();
        }

        private void MarkDirty()
        {
            filtersDirty = true;
            scrollPosition = Vector2.zero;
        }

        private string GetSelectedModLabel()
        {
            if (filterUnknownMod)
                return "WCWT_UnknownMod".Translate().ToString();
            if (modFilter != null && !string.IsNullOrEmpty(modFilter.Name))
                return modFilter.Name;
            return "WCWT_Filter_AllMods".Translate().ToString();
        }

        private static string GetSortLabel(SortOption option)
        {
            switch (option)
            {
                case SortOption.MarketValue: return "WCWT_Sort_MarketValue".Translate().ToString();
                case SortOption.TechLevel: return "WCWT_Sort_TechLevel".Translate().ToString();
                case SortOption.Mod: return "WCWT_Sort_Mod".Translate().ToString();
                case SortOption.ExclusiveFirst: return "WCWT_Sort_ExclusiveFirst".Translate().ToString();
                default: return "WCWT_Sort_Name".Translate().ToString();
            }
        }

        private static string GetStageFilterLabel(DevelopmentalStage stage)
        {
            switch (stage)
            {
                case DevelopmentalStage.Adult: return "WCWT_Stage_Adult".Translate().ToString();
                case DevelopmentalStage.Child: return "WCWT_Stage_Child".Translate().ToString();
                case DevelopmentalStage.Baby: return "WCWT_Stage_Baby".Translate().ToString();
                default: return "WCWT_Filter_All".Translate().ToString();
            }
        }

        private static string GetGenderFilterLabel(GenderFilterOption option)
        {
            switch (option)
            {
                case GenderFilterOption.MaleUsable: return "WCWT_GenderFilter_MaleUsable".Translate().ToString();
                case GenderFilterOption.FemaleUsable: return "WCWT_GenderFilter_FemaleUsable".Translate().ToString();
                case GenderFilterOption.RestrictedOnly: return "WCWT_GenderFilter_RestrictedOnly".Translate().ToString();
                default: return "WCWT_Filter_All".Translate().ToString();
            }
        }

        private static string GetWeaponTypeLabel(WeaponTypeFilterOption option)
        {
            switch (option)
            {
                case WeaponTypeFilterOption.Ranged: return "WCWT_WeaponType_Ranged".Translate().ToString();
                case WeaponTypeFilterOption.Melee: return "WCWT_WeaponType_Melee".Translate().ToString();
                case WeaponTypeFilterOption.Unique: return "WCWT_WeaponType_Unique".Translate().ToString();
                default: return "WCWT_Filter_All".Translate().ToString();
            }
        }

        private static bool DrawToggleButton(Rect rect, string label, bool active)
        {
            Color bg = active ? ActiveToggleBg : InactiveToggleBg;
            Widgets.DrawBoxSolid(rect, bg);
            if (Mouse.IsOver(rect))
                Widgets.DrawLightHighlight(rect);

            Color prevColor = GUI.color;
            GUI.color = active ? ActiveToggleBorder : new Color(1f, 1f, 1f, 0.22f);
            Widgets.DrawBox(rect, 1);

            GUI.color = Color.white;
            TextAnchor prevAnchor = Text.Anchor;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.Label(rect, label);
            Text.Anchor = prevAnchor;
            GUI.color = prevColor;

            return Widgets.ButtonInvisible(rect);
        }

        private static void DrawThingIconSafe(Rect rect, ThingDef def)
        {
            if (def == null)
                return;

            try
            {
                Widgets.ThingIcon(rect, def);
            }
            catch
            {
                // Some custom defs lack valid icon textures; keep list rendering smooth.
            }
        }

        private static string TruncateLabel(string text, int maxChars)
        {
            if (string.IsNullOrEmpty(text) || text.Length <= maxChars)
                return text ?? string.Empty;

            return text.Substring(0, maxChars - 1) + "…";
        }
    }
}
