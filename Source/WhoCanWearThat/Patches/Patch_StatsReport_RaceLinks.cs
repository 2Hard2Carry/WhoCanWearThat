using System;
using System.Collections.Generic;
using System.Reflection;
using System.Reflection.Emit;
using HarmonyLib;
using RimWorld;
using RimWorld.Planet;
using UnityEngine;
using Verse;
using WhoCanWearThat.Core;
using WhoCanWearThat.UI;

namespace WhoCanWearThat.Patches
{
    /// <summary>
    /// Renders action buttons inside the right-hand InfoCard report panel cleanly below summary text:
    /// - For Apparel / Weapons / Recipes when "Wearable by" or "Equippable by" is selected:
    ///   "Compatible Races (X)" and "Incompatible Races (Y)" buttons opening Window_RaceCompatibility.
    /// - For Pawns: "Compatible Apparel (N)" / "Compatible Weapons (N)" when the Race row is selected.
    /// - For humanlike Race ThingDefs: same buttons when the Description entry is displayed.
    /// Leaves the left-hand stat list 100% vanilla and unshifted.
    /// </summary>
    public static class Patch_StatsReport_RaceLinks
    {
        public struct InfoCardContext
        {
            public ThingDef RaceDef;
            public Pawn SourcePawn;
            public bool IsPawnCard;
            public ThingDef ItemDef;
        }

        private const float ButtonHeight = 30f;
        private const float ButtonGap = 8f;
        private const float VerticalButtonGap = 6f;
        private const float MinSideBySideWidth = 140f;
        private const float TopSeparatorMargin = 8f;
        private const float BottomSeparatorMargin = 10f;
        private const float BottomPadding = 8f;
        private static readonly Color SeparatorColor = new Color(1f, 1f, 1f, 0.16f);
        private static readonly Color DisabledButtonColor = new Color(0.60f, 0.60f, 0.60f, 0.78f);

        private static readonly FieldInfo SelectedEntryField;
        private static readonly FieldInfo MousedOverEntryField;
        private static readonly FieldInfo CachedDrawEntriesField;
        private static readonly FieldInfo RightPanelHeightField;

        private static InfoCardContext currentContext;

        static Patch_StatsReport_RaceLinks()
        {
            try
            {
                Type sru = typeof(StatsReportUtility);
                SelectedEntryField = AccessTools.Field(sru, "selectedEntry");
                MousedOverEntryField = AccessTools.Field(sru, "mousedOverEntry");
                CachedDrawEntriesField = AccessTools.Field(sru, "cachedDrawEntries");
                RightPanelHeightField = AccessTools.Field(sru, "rightPanelHeight");
            }
            catch (Exception ex)
            {
                WCWTMod.LogWarningOnce(
                    "sru_fields_init",
                    "Failed to bind StatsReportUtility fields: " + ex.Message);
            }
        }

        [HarmonyPatch(typeof(StatsReportUtility), nameof(StatsReportUtility.DrawStatsReport), new[] { typeof(Rect), typeof(Def), typeof(ThingDef) })]
        public static class Patch_DrawStatsReport_Def
        {
            public static void Prefix(Def def, out InfoCardContext __state)
            {
                __state = currentContext;
                ThingDef td = def as ThingDef;
                if (td != null && td.race != null && td.race.Humanlike && !td.IsCorpse)
                {
                    currentContext = new InfoCardContext
                    {
                        RaceDef = td,
                        SourcePawn = null,
                        IsPawnCard = false,
                        ItemDef = null,
                    };
                }
                else if (td != null && CompatibilityCache.IsTrackedGear(td))
                {
                    currentContext = new InfoCardContext
                    {
                        ItemDef = td,
                    };
                }
                else if (def is RecipeDef recipe)
                {
                    ThingDef produced = Patch_RecipeDef_DisplayStats.ResolveProducedGear(recipe);
                    currentContext = produced != null && CompatibilityCache.IsTrackedGear(produced)
                        ? new InfoCardContext { ItemDef = produced }
                        : default;
                }
                else
                {
                    currentContext = default;
                }
            }

            public static void Finalizer(InfoCardContext __state)
            {
                currentContext = __state;
            }
        }

        [HarmonyPatch(typeof(StatsReportUtility), nameof(StatsReportUtility.DrawStatsReport), new[] { typeof(Rect), typeof(Thing) })]
        public static class Patch_DrawStatsReport_Thing
        {
            public static void Prefix(Thing thing, out InfoCardContext __state)
            {
                __state = currentContext;
                Pawn pawn = thing as Pawn;
                if (pawn != null && pawn.def != null && pawn.def.race != null && pawn.def.race.Humanlike && !pawn.def.IsCorpse)
                {
                    currentContext = new InfoCardContext
                    {
                        RaceDef = pawn.def,
                        SourcePawn = pawn,
                        IsPawnCard = true,
                        ItemDef = null,
                    };
                }
                else if (thing != null && thing.def != null && CompatibilityCache.IsTrackedGear(thing.def))
                {
                    currentContext = new InfoCardContext
                    {
                        ItemDef = thing.def,
                    };
                }
                else
                {
                    currentContext = default;
                }
            }

            public static void Finalizer(InfoCardContext __state)
            {
                currentContext = __state;
            }
        }

        [HarmonyPatch(typeof(StatsReportUtility), "DrawStatsWorker", new[] { typeof(Rect), typeof(Thing), typeof(WorldObject) })]
        public static class Patch_DrawStatsWorker
        {
            public static IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions)
            {
                List<CodeInstruction> codes = new List<CodeInstruction>(instructions);
                if (RightPanelHeightField == null)
                {
                    WCWTMod.LogWarningOnce(
                        "drawstatsworker_transpiler",
                        "Could not resolve StatsReportUtility.rightPanelHeight; Race panel catalog buttons disabled.");
                    return codes;
                }

                MethodInfo appendMethod = AccessTools.Method(
                    typeof(Patch_StatsReport_RaceLinks),
                    nameof(AppendRaceCatalogButtons),
                    new[] { typeof(float), typeof(Rect), typeof(Thing) });

                if (appendMethod == null)
                {
                    WCWTMod.LogWarningOnce(
                        "drawstatsworker_transpiler",
                        "Could not resolve AppendRaceCatalogButtons; Race panel catalog buttons disabled.");
                    return codes;
                }

                int targetIndex = -1;
                for (int i = 0; i < codes.Count; i++)
                {
                    CodeInstruction ins = codes[i];
                    if (ins.opcode == OpCodes.Stsfld && Equals(ins.operand, RightPanelHeightField))
                    {
                        targetIndex = i;
                        break;
                    }
                }

                if (targetIndex < 0)
                {
                    WCWTMod.LogWarningOnce(
                        "drawstatsworker_transpiler",
                        "Could not locate stsfld rightPanelHeight in StatsReportUtility.DrawStatsWorker; Race panel catalog buttons disabled.");
                    return codes;
                }

                CodeInstruction ldarg0 = new CodeInstruction(OpCodes.Ldarg_0);
                if (codes[targetIndex].labels != null && codes[targetIndex].labels.Count > 0)
                {
                    ldarg0.labels.AddRange(codes[targetIndex].labels);
                    codes[targetIndex].labels.Clear();
                }

                codes.InsertRange(targetIndex, new[]
                {
                    ldarg0,
                    new CodeInstruction(OpCodes.Ldarg_1),
                    new CodeInstruction(OpCodes.Call, appendMethod),
                });

                return codes;
            }
        }

        private static float AppendRaceCatalogButtons(float curY, Rect totalRect, Thing optionalThing)
        {
            try
            {
                InfoCardContext ctx = currentContext;
                StatDrawEntry activeEntry = GetDisplayedEntry();

                if (!Patch_ThingDef_DisplayStats.TryGetItemForEntry(activeEntry, out ThingDef itemDef)
                    && IsCompatibilityEntry(activeEntry))
                {
                    if (ctx.ItemDef != null)
                        itemDef = ctx.ItemDef;
                    else if (optionalThing != null && optionalThing.def != null && CompatibilityCache.IsTrackedGear(optionalThing.def))
                        itemDef = optionalThing.def;
                }

                if (itemDef != null)
                {
                    return DrawItemCompatibilityButtons(curY, totalRect, itemDef);
                }

                if (ctx.RaceDef == null && optionalThing is Pawn fallbackPawn
                    && fallbackPawn.def != null
                    && fallbackPawn.def.race != null
                    && fallbackPawn.def.race.Humanlike
                    && !fallbackPawn.def.IsCorpse)
                {
                    ctx = new InfoCardContext
                    {
                        RaceDef = fallbackPawn.def,
                        SourcePawn = fallbackPawn,
                        IsPawnCard = true,
                    };
                }

                if (ctx.RaceDef == null || !CompatibilityCache.IsValidHumanlikeRace(ctx.RaceDef))
                    return curY;

                if (ctx.IsPawnCard)
                {
                    if (!IsRaceEntry(activeEntry))
                        return curY;
                }
                else
                {
                    if (!IsDescriptionEntry(activeEntry))
                        return curY;
                }

                float contentWidth = Mathf.Max(120f, totalRect.width * 0.5f - 40f);
                RaceCatalogEntry catalog = CompatibilityCache.GetOrBuildRaceCatalog(ctx.RaceDef);

                string apparelLabel = catalog != null
                    ? "WCWT_Btn_CompatibleApparelCount".Translate(catalog.Apparel.Count).ToString()
                    : "WCWT_Btn_CompatibleApparel".Translate().ToString();
                string weaponLabel = catalog != null
                    ? "WCWT_Btn_CompatibleWeaponsCount".Translate(catalog.Weapons.Count).ToString()
                    : "WCWT_Btn_CompatibleWeapons".Translate().ToString();

                string raceLabel = CompatibilityCache.GetDisplayName(ctx.RaceDef, includeHarTag: false);
                string pawnContext = ctx.SourcePawn != null
                    ? "\n" + "WCWT_Tip_PawnContext".Translate(ctx.SourcePawn.LabelShortCap).ToString()
                    : string.Empty;
                string apparelTip = "WCWT_Tip_CompatibleApparel".Translate(raceLabel).ToString() + pawnContext;
                string weaponTip = "WCWT_Tip_CompatibleWeapons".Translate(raceLabel).ToString() + pawnContext;

                GameFont prevFont = Text.Font;
                TextAnchor prevAnchor = Text.Anchor;
                Color prevColor = GUI.color;

                float y = curY;
                try
                {
                    if (y > 0f)
                        y += TopSeparatorMargin;

                    GUI.color = SeparatorColor;
                    Widgets.DrawLineHorizontal(0f, y, contentWidth);
                    y += BottomSeparatorMargin;

                    Text.Font = GameFont.Small;
                    Text.Anchor = TextAnchor.MiddleCenter;
                    GUI.color = Color.white;

                    float neededBtnW = Mathf.Max(Text.CalcSize(apparelLabel).x, Text.CalcSize(weaponLabel).x) + 20f;
                    float halfWidth = (contentWidth - ButtonGap) * 0.5f;

                    Rect apparelRect;
                    Rect weaponRect;
                    if (halfWidth >= neededBtnW && halfWidth >= MinSideBySideWidth)
                    {
                        apparelRect = new Rect(0f, y, halfWidth, ButtonHeight);
                        weaponRect = new Rect(halfWidth + ButtonGap, y, halfWidth, ButtonHeight);
                        y += ButtonHeight + BottomPadding;
                    }
                    else
                    {
                        apparelRect = new Rect(0f, y, contentWidth, ButtonHeight);
                        y += ButtonHeight + VerticalButtonGap;
                        weaponRect = new Rect(0f, y, contentWidth, ButtonHeight);
                        y += ButtonHeight + BottomPadding;
                    }

                    TooltipHandler.TipRegion(apparelRect, apparelTip);
                    TooltipHandler.TipRegion(weaponRect, weaponTip);

                    if (Widgets.ButtonText(apparelRect, apparelLabel))
                    {
                        Find.WindowStack.Add(new Window_CompatibilityCatalog(ctx.RaceDef, CatalogMode.Apparel, ctx.SourcePawn));
                    }

                    if (Widgets.ButtonText(weaponRect, weaponLabel))
                    {
                        Find.WindowStack.Add(new Window_CompatibilityCatalog(ctx.RaceDef, CatalogMode.Weapons, ctx.SourcePawn));
                    }

                    return y;
                }
                finally
                {
                    Text.Font = prevFont;
                    Text.Anchor = prevAnchor;
                    GUI.color = prevColor;
                }
            }
            catch (Exception ex)
            {
                WCWTMod.LogWarningOnce(
                    "infocard_panel_buttons",
                    "Error drawing Who Can Wear That buttons in InfoCard panel: " + ex.Message);
                return curY;
            }
        }

        private static float DrawItemCompatibilityButtons(float curY, Rect totalRect, ThingDef itemDef)
        {
            ItemCompatibilityInfo info = CompatibilityCache.GetItemCompatibility(itemDef);
            if (info == null)
                return curY;

            float contentWidth = Mathf.Max(120f, totalRect.width * 0.5f - 40f);
            int compatCount = info.CompatibleRaces.Count;
            int incompatCount = info.IncompatibleRaces.Count;

            string itemLabel = !string.IsNullOrEmpty(itemDef.LabelCap.ToString())
                ? itemDef.LabelCap.ToString()
                : (itemDef.defName ?? string.Empty);

            string compatLabel = "WCWT_Btn_CompatibleRacesCount".Translate(compatCount).ToString();
            string incompatLabel = "WCWT_Btn_IncompatibleRacesCount".Translate(incompatCount).ToString();

            string compatTip = compatCount > 0
                ? "WCWT_Tip_CompatibleRaces".Translate(itemLabel).ToString()
                : "WCWT_Tip_NoCompatibleRaces".Translate().ToString();
            string incompatTip = incompatCount > 0
                ? "WCWT_Tip_IncompatibleRaces".Translate(itemLabel).ToString()
                : "WCWT_Tip_AllRacesCompatible".Translate().ToString();

            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Color prevColor = GUI.color;

            float y = curY;
            try
            {
                if (y > 0f)
                    y += TopSeparatorMargin;

                GUI.color = SeparatorColor;
                Widgets.DrawLineHorizontal(0f, y, contentWidth);
                y += BottomSeparatorMargin;

                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = Color.white;

                float neededBtnW = Mathf.Max(Text.CalcSize(compatLabel).x, Text.CalcSize(incompatLabel).x) + 16f;
                float halfWidth = (contentWidth - ButtonGap) * 0.5f;

                Rect compatRect;
                Rect incompatRect;
                if (halfWidth >= neededBtnW && halfWidth >= MinSideBySideWidth)
                {
                    compatRect = new Rect(0f, y, halfWidth, ButtonHeight);
                    incompatRect = new Rect(halfWidth + ButtonGap, y, halfWidth, ButtonHeight);
                    y += ButtonHeight + BottomPadding;
                }
                else
                {
                    compatRect = new Rect(0f, y, contentWidth, ButtonHeight);
                    y += ButtonHeight + VerticalButtonGap;
                    incompatRect = new Rect(0f, y, contentWidth, ButtonHeight);
                    y += ButtonHeight + BottomPadding;
                }

                if (DrawActionButton(compatRect, compatLabel, compatTip, compatCount > 0))
                {
                    Find.WindowStack.Add(new Window_RaceCompatibility(itemDef, RaceCompatibilityFilter.Compatible));
                }

                if (DrawActionButton(incompatRect, incompatLabel, incompatTip, incompatCount > 0))
                {
                    Find.WindowStack.Add(new Window_RaceCompatibility(itemDef, RaceCompatibilityFilter.Incompatible));
                }

                return y;
            }
            finally
            {
                Text.Font = prevFont;
                Text.Anchor = prevAnchor;
                GUI.color = prevColor;
            }
        }

        private static bool DrawActionButton(Rect rect, string label, string tooltip, bool enabled)
        {
            TooltipHandler.TipRegion(rect, tooltip);
            if (enabled)
            {
                GUI.color = Color.white;
                return Widgets.ButtonText(rect, label);
            }

            GUI.color = DisabledButtonColor;
            Widgets.ButtonText(rect, label, true, false, false);
            GUI.color = Color.white;
            return false;
        }

        private static bool IsCompatibilityEntry(StatDrawEntry entry)
        {
            if (entry == null || entry.stat != null)
                return false;

            if (entry.category != StatCategoryDefOf.Apparel && entry.category != StatCategoryDefOf.Weapon)
                return false;

            string wearableLabel = "WCWT_Stat_WearableBy".Translate().ToString();
            string equippableLabel = "WCWT_Stat_EquippableBy".Translate().ToString();
            return string.Equals(entry.LabelCap, wearableLabel, StringComparison.OrdinalIgnoreCase)
                || string.Equals(entry.LabelCap, equippableLabel, StringComparison.OrdinalIgnoreCase);
        }

        private static StatDrawEntry GetDisplayedEntry()
        {
            StatDrawEntry selected = SelectedEntryField?.GetValue(null) as StatDrawEntry;
            if (selected != null)
                return selected;

            StatDrawEntry moused = MousedOverEntryField?.GetValue(null) as StatDrawEntry;
            if (moused != null)
                return moused;

            List<StatDrawEntry> entries = CachedDrawEntriesField?.GetValue(null) as List<StatDrawEntry>;
            if (entries != null && entries.Count > 0)
                return entries[0];

            return null;
        }

        private static bool IsRaceEntry(StatDrawEntry entry)
        {
            if (entry == null || entry.stat != null)
                return false;

            if (entry.category != StatCategoryDefOf.BasicsPawn && entry.category != StatCategoryDefOf.BasicsImportant)
                return false;

            string raceLabel = "Race".Translate().CapitalizeFirst().ToString();
            return string.Equals(entry.LabelCap, raceLabel, StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsDescriptionEntry(StatDrawEntry entry)
        {
            if (entry == null || entry.stat != null)
                return false;

            if (entry.category != StatCategoryDefOf.BasicsImportant)
                return false;

            string descLabel = "Description".Translate().CapitalizeFirst().ToString();
            return string.Equals(entry.LabelCap, descLabel, StringComparison.OrdinalIgnoreCase);
        }
    }
}
