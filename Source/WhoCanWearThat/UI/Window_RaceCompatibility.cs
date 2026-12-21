using System;
using System.Collections.Generic;
using System.Text;
using RimWorld;
using UnityEngine;
using Verse;
using WhoCanWearThat.Compatibility;
using WhoCanWearThat.Core;
using WhoCanWearThat.Patches;

namespace WhoCanWearThat.UI
{
    public enum RaceCompatibilityFilter
    {
        Compatible = 0,
        Incompatible = 1,
        All = 2,
    }

    /// <summary>
    /// Searchable, filterable, virtualized modal listing humanlike races compatible or incompatible
    /// with an inspected apparel, weapon, or recipe product. Built purely on demand from CompatibilityCache.
    /// </summary>
    public sealed class Window_RaceCompatibility : Window
    {
        private sealed class RaceRowRecord
        {
            public ThingDef RaceDef;
            public string DisplayName;
            public string DefName;
            public string ModName;
            public bool IsHar;
            public bool IsCompatible;
            public bool IsInColony;
            public string SearchBlobLower;
        }

        private const float RowHeight = 36f;
        private const float ScrollbarWidth = 18f;
        private const float HeaderHeight = 48f;
        private const float FilterRowHeight = 28f;
        private const float FilterGap = 6f;

        private static readonly Color ActiveToggleBg = new Color(0.24f, 0.44f, 0.30f, 0.92f);
        private static readonly Color ActiveToggleBorder = new Color(0.45f, 0.85f, 0.55f, 0.95f);
        private static readonly Color InactiveToggleBg = new Color(0.18f, 0.20f, 0.23f, 0.90f);
        private static readonly Color HeaderBarBg = new Color(0.12f, 0.14f, 0.17f, 0.88f);
        private static readonly Color HarActiveColor = new Color(0.45f, 0.88f, 0.55f);
        private static readonly Color HarInactiveColor = new Color(0.75f, 0.78f, 0.82f);
        private static readonly Color BadgeHarColor = new Color(0.45f, 0.82f, 1.00f);
        private static readonly Color BadgeCompatibleColor = new Color(0.45f, 0.88f, 0.55f);
        private static readonly Color BadgeIncompatibleColor = new Color(0.88f, 0.48f, 0.48f);
        private static readonly Color SubtleTextColor = new Color(0.74f, 0.77f, 0.81f);

        private readonly ThingDef itemDef;
        private readonly ItemCompatibilityInfo itemInfo;
        private readonly string itemLabel;
        private readonly string itemSummary;
        private readonly CatalogMode initialCatalogMode;
        private readonly List<RaceRowRecord> allRaces = new List<RaceRowRecord>();
        private readonly List<RaceRowRecord> filteredRaces = new List<RaceRowRecord>();
        private readonly bool hasColonyColonists;

        private readonly QuickSearchWidget searchWidget = new QuickSearchWidget();
        private string lastSearchText = string.Empty;

        private RaceCompatibilityFilter activeFilter;
        private bool filterInColonyOnly;
        private bool filtersDirty = true;
        private Vector2 scrollPosition;

        private int scopedCompatibleCount;
        private int scopedIncompatibleCount;
        private int scopedTotalCount;

        public override Vector2 InitialSize => new Vector2(780f, 620f);

        public Window_RaceCompatibility(RecipeDef recipeDef, RaceCompatibilityFilter initialFilter = RaceCompatibilityFilter.Compatible)
            : this(Patch_RecipeDef_DisplayStats.ResolveProducedGear(recipeDef), initialFilter)
        {
        }

        public Window_RaceCompatibility(ThingDef itemDef, RaceCompatibilityFilter initialFilter = RaceCompatibilityFilter.Compatible)
        {
            this.itemDef = itemDef;
            activeFilter = initialFilter;

            if (itemDef != null)
            {
                itemInfo = CompatibilityCache.GetItemCompatibility(itemDef);
                itemLabel = !string.IsNullOrEmpty(itemDef.LabelCap.ToString())
                    ? itemDef.LabelCap.ToString()
                    : (itemDef.defName ?? string.Empty);

                if (itemInfo != null)
                {
                    initialCatalogMode = itemInfo.IsWeapon && !itemInfo.IsApparel
                        ? CatalogMode.Weapons
                        : CatalogMode.Apparel;

                    string stagesText = "WCWT_Report_LifeStages".Translate(
                        GearEvaluator.FormatStagesLabel(itemInfo.SupportedStages)).ToString();
                    if (itemInfo.RequiredGender != Gender.None)
                    {
                        string genderText = "WCWT_Report_Gender".Translate(
                            GearEvaluator.FormatGenderLabel(itemInfo.RequiredGender)).ToString();
                        itemSummary = stagesText + " · " + genderText;
                    }
                    else
                    {
                        itemSummary = stagesText;
                    }
                }
                else
                {
                    initialCatalogMode = CatalogMode.Apparel;
                    itemSummary = string.Empty;
                }
            }
            else
            {
                itemLabel = string.Empty;
                itemSummary = string.Empty;
                initialCatalogMode = CatalogMode.Apparel;
            }

            HashSet<ThingDef> colonyRaces = BuildColonyRaceSet();
            hasColonyColonists = colonyRaces.Count > 0;

            if (itemInfo != null)
            {
                HashSet<ThingDef> compatibleSet = new HashSet<ThingDef>(itemInfo.CompatibleRaces);
                IReadOnlyList<ThingDef> humanlikeRaces = CompatibilityCache.HumanlikeRaces;
                string unknownMod = "WCWT_UnknownMod".Translate().ToString();

                for (int i = 0; i < humanlikeRaces.Count; i++)
                {
                    ThingDef race = humanlikeRaces[i];
                    if (race == null)
                        continue;

                    string displayName = CompatibilityCache.GetDisplayName(race, includeHarTag: false);
                    string defName = race.defName ?? string.Empty;
                    string modName = race.modContentPack != null && !string.IsNullOrEmpty(race.modContentPack.Name)
                        ? race.modContentPack.Name
                        : unknownMod;

                    allRaces.Add(new RaceRowRecord
                    {
                        RaceDef = race,
                        DisplayName = displayName,
                        DefName = defName,
                        ModName = modName,
                        IsHar = HarBridge.IsHarRace(race),
                        IsCompatible = compatibleSet.Contains(race),
                        IsInColony = colonyRaces.Contains(race),
                        SearchBlobLower = string.Concat(
                            displayName.ToLowerInvariant(), " ",
                            defName.ToLowerInvariant(), " ",
                            modName.ToLowerInvariant()),
                    });
                }
            }

            doCloseX = true;
            resizeable = true;
            draggable = true;
            forcePause = false;
            absorbInputAroundWindow = false;
            closeOnClickedOutside = false;

            RecountAndRebuildList();
        }

        public override void DoWindowContents(Rect inRect)
        {
            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Color prevColor = GUI.color;

            try
            {
                float y = 0f;
                float w = inRect.width;

                DrawHeader(new Rect(0f, y, Mathf.Max(120f, w - 30f), HeaderHeight));
                y += HeaderHeight + 8f;

                DrawFilterTabBar(new Rect(0f, y, w, FilterRowHeight));
                y += FilterRowHeight + 6f;

                DrawSearchAndColonyRow(new Rect(0f, y, w, FilterRowHeight));
                y += FilterRowHeight + 8f;

                string currentSearch = searchWidget.filter != null ? (searchWidget.filter.Text ?? string.Empty) : string.Empty;
                if (!string.Equals(currentSearch, lastSearchText, StringComparison.Ordinal))
                {
                    lastSearchText = currentSearch;
                    filtersDirty = true;
                    scrollPosition = Vector2.zero;
                }

                if (filtersDirty)
                {
                    RecountAndRebuildList();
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

        private void DrawHeader(Rect rect)
        {
            Widgets.DrawBoxSolid(rect, HeaderBarBg);

            float x = rect.x + 8f;
            Rect iconRect = new Rect(x, rect.y + (rect.height - 32f) * 0.5f, 32f, 32f);
            DrawThingIconSafe(iconRect, itemDef);
            x += 40f;

            bool harActive = HarBridge.IsHarActive;
            string harText = (harActive ? "WCWT_Status_HarOn" : "WCWT_Status_HarOff").Translate().ToString();
            Text.Font = GameFont.Tiny;
            Vector2 harSize = Text.CalcSize(harText);
            float harW = harSize.x + 16f;
            Rect harRect = new Rect(rect.xMax - harW - 8f, rect.y + (rect.height - 20f) * 0.5f, harW, 20f);

            Widgets.DrawBoxSolid(harRect, new Color(0.14f, 0.16f, 0.19f, 0.92f));
            GUI.color = harActive ? HarActiveColor : HarInactiveColor;
            Text.Anchor = TextAnchor.MiddleCenter;
            Widgets.DrawBox(harRect, 1);
            Widgets.Label(harRect, harText);
            TooltipHandler.TipRegion(harRect, (harActive ? "WCWT_Report_HarActive" : "WCWT_Report_HarInactive").Translate().ToString());

            float textWidth = Mathf.Max(80f, harRect.x - x - 12f);

            Text.Font = GameFont.Medium;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = Color.white;
            Widgets.Label(new Rect(x, rect.y + 3f, textWidth, 24f), itemLabel);

            if (!string.IsNullOrEmpty(itemSummary))
            {
                Text.Font = GameFont.Tiny;
                GUI.color = SubtleTextColor;
                Widgets.Label(new Rect(x, rect.y + 26f, textWidth, 18f), itemSummary);
            }

            GUI.color = Color.white;
        }

        private void DrawFilterTabBar(Rect rect)
        {
            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleCenter;

            string compatLabel = "WCWT_RaceWindow_TabCompatible".Translate(scopedCompatibleCount).ToString();
            string incompatLabel = "WCWT_RaceWindow_TabIncompatible".Translate(scopedIncompatibleCount).ToString();
            string allLabel = "WCWT_RaceWindow_TabAll".Translate(scopedTotalCount).ToString();

            float compatW = Mathf.Max(128f, Text.CalcSize(compatLabel).x + 20f);
            float incompatW = Mathf.Max(136f, Text.CalcSize(incompatLabel).x + 20f);
            float allW = Mathf.Max(96f, Text.CalcSize(allLabel).x + 20f);

            float x = rect.x;
            Rect compatRect = new Rect(x, rect.y, compatW, rect.height);
            x += compatW + FilterGap;

            Rect incompatRect = new Rect(x, rect.y, incompatW, rect.height);
            x += incompatW + FilterGap;

            Rect allRect = new Rect(x, rect.y, allW, rect.height);

            if (DrawToggleButton(compatRect, compatLabel, activeFilter == RaceCompatibilityFilter.Compatible))
            {
                SetFilter(RaceCompatibilityFilter.Compatible);
            }

            if (DrawToggleButton(incompatRect, incompatLabel, activeFilter == RaceCompatibilityFilter.Incompatible))
            {
                SetFilter(RaceCompatibilityFilter.Incompatible);
            }

            if (DrawToggleButton(allRect, allLabel, activeFilter == RaceCompatibilityFilter.All))
            {
                SetFilter(RaceCompatibilityFilter.All);
            }

            int tabTotal = GetActiveTabTotal();
            string showingText = "WCWT_Status_Showing".Translate(filteredRaces.Count, tabTotal).ToString();
            float showingW = Text.CalcSize(showingText).x + 12f;
            if (rect.xMax - showingW > allRect.xMax + 8f)
            {
                Rect showingRect = new Rect(rect.xMax - showingW, rect.y, showingW, rect.height);
                Text.Anchor = TextAnchor.MiddleRight;
                GUI.color = Color.white;
                Widgets.Label(showingRect, showingText);
            }
        }

        private void DrawSearchAndColonyRow(Rect rect)
        {
            float checkboxW = 0f;
            string colonyLabel = null;
            if (hasColonyColonists)
            {
                Text.Font = GameFont.Small;
                colonyLabel = "WCWT_RaceWindow_InColonyOnly".Translate().ToString();
                checkboxW = Text.CalcSize(colonyLabel).x + 34f;
            }

            float searchWidth = hasColonyColonists
                ? Mathf.Max(140f, rect.width - checkboxW - 12f)
                : rect.width;

            Rect searchRect = new Rect(rect.x, rect.y + 2f, searchWidth, 24f);
            searchWidget.OnGUI(searchRect, MarkDirty, MarkDirty);

            if (hasColonyColonists)
            {
                Rect checkRect = new Rect(rect.xMax - checkboxW, rect.y, checkboxW, rect.height);
                bool prev = filterInColonyOnly;
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleLeft;
                GUI.color = Color.white;
                Widgets.CheckboxLabeled(checkRect, colonyLabel, ref filterInColonyOnly);
                TooltipHandler.TipRegion(checkRect, "WCWT_RaceWindow_InColonyOnlyTip".Translate().ToString());
                if (filterInColonyOnly != prev)
                {
                    MarkDirty();
                }
            }
        }

        private void DrawVirtualizedList(Rect outRect)
        {
            Widgets.DrawBoxSolid(outRect, new Color(0.10f, 0.11f, 0.13f, 0.72f));
            GUI.color = new Color(1f, 1f, 1f, 0.12f);
            Widgets.DrawBox(outRect, 1);
            GUI.color = Color.white;

            if (filteredRaces.Count == 0)
            {
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = SubtleTextColor;
                Widgets.Label(outRect, "WCWT_RaceWindow_Empty".Translate().ToString());
                GUI.color = Color.white;
                return;
            }

            Rect innerRect = outRect.ContractedBy(2f);
            float totalHeight = filteredRaces.Count * RowHeight;
            Rect viewRect = new Rect(0f, 0f, innerRect.width - ScrollbarWidth, Mathf.Max(innerRect.height, totalHeight));

            Widgets.BeginScrollView(innerRect, ref scrollPosition, viewRect);
            try
            {
                int firstIndex = Mathf.Max(0, Mathf.FloorToInt(scrollPosition.y / RowHeight));
                int lastIndex = Mathf.Min(
                    filteredRaces.Count - 1,
                    Mathf.CeilToInt((scrollPosition.y + innerRect.height) / RowHeight));

                for (int i = firstIndex; i <= lastIndex; i++)
                {
                    Rect rowRect = new Rect(0f, i * RowHeight, viewRect.width, RowHeight);
                    DrawRaceRow(rowRect, filteredRaces[i], i);
                }
            }
            finally
            {
                Widgets.EndScrollView();
            }
        }

        private void DrawRaceRow(Rect rowRect, RaceRowRecord record, int index)
        {
            if (index % 2 == 1)
                Widgets.DrawAltRect(rowRect);

            if (Mouse.IsOver(rowRect))
                Widgets.DrawHighlightIfMouseover(rowRect);

            float right = rowRect.xMax - 6f;

            // Right-side "Gear" button to jump straight to Window_CompatibilityCatalog for this race.
            string gearLabel = "WCWT_Btn_RaceGear".Translate().ToString();
            Text.Font = GameFont.Tiny;
            float gearW = Mathf.Max(56f, Text.CalcSize(gearLabel).x + 16f);
            Rect gearRect = new Rect(right - gearW, rowRect.y + (rowRect.height - 24f) * 0.5f, gearW, 24f);
            TooltipHandler.TipRegion(gearRect, "WCWT_Tip_RaceGear".Translate(record.DisplayName).ToString());
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = Color.white;
            bool gearClicked = Widgets.ButtonText(gearRect, gearLabel);
            if (gearClicked)
            {
                Find.WindowStack.Add(new Window_CompatibilityCatalog(record.RaceDef, initialCatalogMode));
            }
            right = gearRect.x - 8f;

            // Fixed-width aligned compatibility status badge.
            float statusW = 96f;
            Rect statusRect = new Rect(right - statusW, rowRect.y + (rowRect.height - 20f) * 0.5f, statusW, 20f);
            string statusText = (record.IsCompatible ? "WCWT_Badge_Compatible" : "WCWT_Badge_Incompatible").Translate().ToString();
            Color statusColor = record.IsCompatible ? BadgeCompatibleColor : BadgeIncompatibleColor;
            DrawFixedBadge(statusRect, statusText, statusColor);
            right = statusRect.x - 10f;

            // Source mod column.
            float modW = Mathf.Clamp(rowRect.width * 0.25f, 120f, 210f);
            Rect modRect = new Rect(right - modW, rowRect.y, modW, rowRect.height);
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = SubtleTextColor;
            Widgets.Label(modRect, TruncateLabel(record.ModName, 28));
            right = modRect.x - 8f;

            // Race icon.
            Rect iconRect = new Rect(rowRect.x + 6f, rowRect.y + 5f, 26f, 26f);
            DrawThingIconSafe(iconRect, record.RaceDef);

            // Race display name + optional [HAR] badge.
            float labelLeft = iconRect.xMax + 8f;
            float labelAvailW = Mathf.Max(60f, right - labelLeft);

            Text.Font = GameFont.Small;
            Text.Anchor = TextAnchor.MiddleLeft;
            GUI.color = Color.white;

            Vector2 labelSize = Text.CalcSize(record.DisplayName);
            float drawnLabelW = Mathf.Min(labelSize.x + 4f, labelAvailW);
            Rect labelRect = new Rect(labelLeft, rowRect.y, drawnLabelW, rowRect.height);
            Widgets.Label(labelRect, record.DisplayName);

            bool hoveredBadge = false;
            if (record.IsHar)
            {
                float bx = labelRect.xMax + 6f;
                Text.Font = GameFont.Tiny;
                Text.Anchor = TextAnchor.MiddleCenter;
                if (DrawInlineBadge(ref bx, right, rowRect.y, rowRect.height, "WCWT_Badge_Har".Translate().ToString(), BadgeHarColor, "WCWT_Badge_HarTip".Translate().ToString()))
                {
                    hoveredBadge = true;
                }
            }

            GUI.color = Color.white;

            if (!hoveredBadge && !Mouse.IsOver(gearRect) && Mouse.IsOver(rowRect))
            {
                TooltipHandler.TipRegion(rowRect, BuildRaceRowTooltip(record, statusText));
            }

            if (!gearClicked && Widgets.ButtonInvisible(new Rect(rowRect.x, rowRect.y, Mathf.Max(0f, gearRect.x - 4f - rowRect.x), rowRect.height)))
            {
                Find.WindowStack.Add(new Dialog_InfoCard(record.RaceDef));
            }
        }

        private string BuildRaceRowTooltip(RaceRowRecord record, string statusText)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine(record.DisplayName);
            sb.AppendLine("WCWT_Row_DefName".Translate(record.DefName).ToString());
            sb.AppendLine("WCWT_Row_SourceMod".Translate(record.ModName).ToString());
            sb.AppendLine("WCWT_RaceRow_Status".Translate(statusText).ToString());
            sb.AppendLine();
            sb.Append("WCWT_RaceRow_ClickHint".Translate().ToString());
            return sb.ToString();
        }

        private void SetFilter(RaceCompatibilityFilter filter)
        {
            if (activeFilter != filter)
            {
                activeFilter = filter;
                MarkDirty();
            }
        }

        private void MarkDirty()
        {
            filtersDirty = true;
            scrollPosition = Vector2.zero;
        }

        private int GetActiveTabTotal()
        {
            switch (activeFilter)
            {
                case RaceCompatibilityFilter.Compatible:
                    return scopedCompatibleCount;
                case RaceCompatibilityFilter.Incompatible:
                    return scopedIncompatibleCount;
                default:
                    return scopedTotalCount;
            }
        }

        private void RecountAndRebuildList()
        {
            filteredRaces.Clear();
            scopedCompatibleCount = 0;
            scopedIncompatibleCount = 0;
            scopedTotalCount = 0;

            string queryLower = string.IsNullOrEmpty(lastSearchText) ? null : lastSearchText.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(queryLower))
                queryLower = null;

            for (int i = 0; i < allRaces.Count; i++)
            {
                RaceRowRecord rec = allRaces[i];
                if (filterInColonyOnly && !rec.IsInColony)
                    continue;

                scopedTotalCount++;
                if (rec.IsCompatible)
                    scopedCompatibleCount++;
                else
                    scopedIncompatibleCount++;

                if (activeFilter == RaceCompatibilityFilter.Compatible && !rec.IsCompatible)
                    continue;
                if (activeFilter == RaceCompatibilityFilter.Incompatible && rec.IsCompatible)
                    continue;

                if (queryLower != null && rec.SearchBlobLower.IndexOf(queryLower, StringComparison.Ordinal) < 0)
                    continue;

                filteredRaces.Add(rec);
            }

            searchWidget.noResultsMatched = filteredRaces.Count == 0 && !string.IsNullOrEmpty(lastSearchText);
        }

        private static HashSet<ThingDef> BuildColonyRaceSet()
        {
            HashSet<ThingDef> result = new HashSet<ThingDef>();
            if (Current.ProgramState != ProgramState.Playing || Current.Game == null)
                return result;

            try
            {
                List<Map> maps = Find.Maps;
                if (maps != null)
                {
                    for (int m = 0; m < maps.Count; m++)
                    {
                        List<Pawn> mapPawns = maps[m]?.mapPawns?.AllPawns;
                        if (mapPawns == null)
                            continue;

                        for (int i = 0; i < mapPawns.Count; i++)
                        {
                            Pawn p = mapPawns[i];
                            if (p != null && !p.Dead && !p.Destroyed && p.IsColonist && p.def != null)
                                result.Add(p.def);
                        }
                    }
                }

                List<Pawn> worldPawns = Find.WorldPawns?.AllPawnsAlive;
                if (worldPawns != null)
                {
                    for (int i = 0; i < worldPawns.Count; i++)
                    {
                        Pawn p = worldPawns[i];
                        if (p != null && !p.Dead && !p.Destroyed && p.IsColonist && p.def != null)
                            result.Add(p.def);
                    }
                }
            }
            catch
            {
                // Safely ignore unexpected world/map pawn iteration errors.
            }

            return result;
        }

        private static void DrawFixedBadge(Rect r, string text, Color color)
        {
            Color bg = new Color(color.r * 0.25f, color.g * 0.25f, color.b * 0.25f, 0.85f);
            Widgets.DrawBoxSolid(r, bg);
            GUI.color = new Color(color.r, color.g, color.b, 0.70f);
            Widgets.DrawBox(r, 1);
            Text.Font = GameFont.Tiny;
            Text.Anchor = TextAnchor.MiddleCenter;
            GUI.color = color;
            Widgets.Label(r, text);
            GUI.color = Color.white;
        }

        private static bool DrawInlineBadge(ref float x, float maxX, float rowY, float rowH, string text, Color color, string tooltip)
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
