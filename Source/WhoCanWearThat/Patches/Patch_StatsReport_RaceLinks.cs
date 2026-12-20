using System;
using HarmonyLib;
using RimWorld;
using UnityEngine;
using Verse;
using WhoCanWearThat.Core;
using WhoCanWearThat.UI;

namespace WhoCanWearThat.Patches
{
    /// <summary>
    /// Adds "Compatible Apparel" and "Compatible Weapons" action buttons at the top
    /// of Race and Pawn InfoCards via StatsReportUtility.DrawStatsReport.
    /// Does not trigger full gear cache scans until the player clicks a button.
    /// </summary>
    public static class Patch_StatsReport_RaceLinks
    {
        private const float ActionBarHeight = 32f;
        private const float ActionBarSpacing = 4f;
        private const float ButtonGap = 8f;

        [HarmonyPatch(typeof(StatsReportUtility), nameof(StatsReportUtility.DrawStatsReport), new[] { typeof(Rect), typeof(Def), typeof(ThingDef) })]
        public static class Patch_DrawStatsReport_Def
        {
            public static void Prefix(ref Rect rect, Def def)
            {
                try
                {
                    ThingDef raceDef = def as ThingDef;
                    if (raceDef == null || raceDef.race == null || !raceDef.race.Humanlike || raceDef.IsCorpse)
                        return;

                    if (!CompatibilityCache.IsValidHumanlikeRace(raceDef))
                        return;

                    DrawActionBar(ref rect, raceDef, null);
                }
                catch (Exception ex)
                {
                    WCWTMod.LogWarningOnce("infocard_def_bar", "Error drawing Who Can Wear That buttons on race InfoCard: " + ex.Message);
                }
            }
        }

        [HarmonyPatch(typeof(StatsReportUtility), nameof(StatsReportUtility.DrawStatsReport), new[] { typeof(Rect), typeof(Thing) })]
        public static class Patch_DrawStatsReport_Thing
        {
            public static void Prefix(ref Rect rect, Thing thing)
            {
                try
                {
                    Pawn pawn = thing as Pawn;
                    if (pawn == null || pawn.def == null || pawn.def.race == null || !pawn.def.race.Humanlike)
                        return;

                    if (!CompatibilityCache.IsValidHumanlikeRace(pawn.def))
                        return;

                    DrawActionBar(ref rect, pawn.def, pawn);
                }
                catch (Exception ex)
                {
                    WCWTMod.LogWarningOnce("infocard_pawn_bar", "Error drawing Who Can Wear That buttons on pawn InfoCard: " + ex.Message);
                }
            }
        }

        private static void DrawActionBar(ref Rect rect, ThingDef raceDef, Pawn sourcePawn)
        {
            Rect barRect = new Rect(rect.x, rect.y, rect.width, ActionBarHeight);
            rect.yMin += ActionBarHeight + ActionBarSpacing;

            GameFont prevFont = Text.Font;
            TextAnchor prevAnchor = Text.Anchor;
            Color prevColor = GUI.color;

            try
            {
                Text.Font = GameFont.Small;
                Text.Anchor = TextAnchor.MiddleCenter;
                GUI.color = Color.white;

                bool hasCache = CompatibilityCache.TryGetCachedRaceCatalog(raceDef, out RaceCatalogEntry cached);
                string raceLabel = raceDef.LabelCap.ToString();

                string apparelLabel = hasCache
                    ? "WCWT_Btn_CompatibleApparelCount".Translate(cached.Apparel.Count).ToString()
                    : "WCWT_Btn_CompatibleApparel".Translate().ToString();
                string weaponLabel = hasCache
                    ? "WCWT_Btn_CompatibleWeaponsCount".Translate(cached.Weapons.Count).ToString()
                    : "WCWT_Btn_CompatibleWeapons".Translate().ToString();

                float buttonWidth = Mathf.Min(230f, (barRect.width - ButtonGap) * 0.5f);
                Rect apparelRect = new Rect(barRect.x, barRect.y + 1f, buttonWidth, ActionBarHeight - 2f);
                Rect weaponRect = new Rect(apparelRect.xMax + ButtonGap, barRect.y + 1f, buttonWidth, ActionBarHeight - 2f);

                string pawnContext = sourcePawn != null
                    ? "\n" + "WCWT_Tip_PawnContext".Translate(sourcePawn.LabelShortCap).ToString()
                    : string.Empty;

                TooltipHandler.TipRegion(apparelRect, "WCWT_Tip_CompatibleApparel".Translate(raceLabel).ToString() + pawnContext);
                TooltipHandler.TipRegion(weaponRect, "WCWT_Tip_CompatibleWeapons".Translate(raceLabel).ToString() + pawnContext);

                if (Widgets.ButtonText(apparelRect, apparelLabel))
                {
                    Find.WindowStack.Add(new Window_CompatibilityCatalog(raceDef, CatalogMode.Apparel, sourcePawn));
                }

                if (Widgets.ButtonText(weaponRect, weaponLabel))
                {
                    Find.WindowStack.Add(new Window_CompatibilityCatalog(raceDef, CatalogMode.Weapons, sourcePawn));
                }
            }
            finally
            {
                Text.Font = prevFont;
                Text.Anchor = prevAnchor;
                GUI.color = prevColor;
            }
        }
    }
}
