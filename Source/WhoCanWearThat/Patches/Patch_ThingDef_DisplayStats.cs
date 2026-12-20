using System;
using System.Collections.Generic;
using System.Text;
using HarmonyLib;
using RimWorld;
using Verse;
using WhoCanWearThat.Compatibility;
using WhoCanWearThat.Core;

namespace WhoCanWearThat.Patches
{
    /// <summary>
    /// Adds a "Wearable by" / "Equippable by" StatDrawEntry with clickable race hyperlinks
    /// to apparel and weapon InfoCards.
    /// </summary>
    [HarmonyPatch(typeof(ThingDef), nameof(ThingDef.SpecialDisplayStats))]
    public static class Patch_ThingDef_DisplayStats
    {
        private const int DisplayPriority = 4500;
        private const int MaxListedIncompatibleRaces = 25;

        public static IEnumerable<StatDrawEntry> Postfix(IEnumerable<StatDrawEntry> values, ThingDef __instance)
        {
            if (values != null)
            {
                foreach (StatDrawEntry entry in values)
                {
                    yield return entry;
                }
            }

            if (__instance == null)
                yield break;

            StatDrawEntry compatEntry = TryBuildEntrySafe(__instance);
            if (compatEntry != null)
                yield return compatEntry;
        }

        public static StatDrawEntry TryBuildEntrySafe(ThingDef item)
        {
            if (item == null || (!item.IsApparel && !item.IsWeapon))
                return null;

            try
            {
                if (!CompatibilityCache.IsTrackedGear(item))
                    return null;

                return BuildCompatibilityStatEntry(item);
            }
            catch (Exception ex)
            {
                WCWTMod.LogWarningOnce(
                    "stat_entry_" + (item.defName ?? "null"),
                    "Failed to build compatibility stat entry for '" + (item.defName ?? "null") + "': " + ex.Message);
                return null;
            }
        }

        public static StatDrawEntry BuildCompatibilityStatEntry(ThingDef item)
        {
            ItemCompatibilityInfo info = CompatibilityCache.GetItemCompatibility(item);
            if (info == null)
                return null;

            StatCategoryDef category = info.IsApparel ? StatCategoryDefOf.Apparel : StatCategoryDefOf.Weapon;
            string label = info.IsApparel
                ? "WCWT_Stat_WearableBy".Translate().ToString()
                : "WCWT_Stat_EquippableBy".Translate().ToString();

            string valueString = BuildValueString(info);
            string reportText = BuildReportText(info);
            IEnumerable<Dialog_InfoCard.Hyperlink> hyperlinks =
                info.CompatibleRaces.Count > 0
                    ? Dialog_InfoCard.DefsToHyperlinks(info.CompatibleRaces)
                    : null;

            return new StatDrawEntry(
                category,
                label,
                valueString,
                reportText,
                DisplayPriority,
                null,
                hyperlinks);
        }

        private static string BuildValueString(ItemCompatibilityInfo info)
        {
            string raceSummary;
            int totalRaces = CompatibilityCache.HumanlikeRaces.Count;
            int compatCount = info.CompatibleRaces.Count;

            if (info.NoRacesCompatible)
            {
                raceSummary = "WCWT_Val_None".Translate().ToString();
            }
            else if (totalRaces <= 1)
            {
                raceSummary = "WCWT_Val_AllHumanoids".Translate().ToString();
            }
            else if (info.AllRacesCompatible)
            {
                raceSummary = "WCWT_Val_AllRacesCount".Translate(compatCount).ToString();
            }
            else if (compatCount <= 2)
            {
                List<string> names = new List<string>(compatCount);
                for (int i = 0; i < compatCount; i++)
                    names.Add(info.CompatibleRaces[i].LabelCap.ToString());
                raceSummary = string.Join(", ", names);
            }
            else
            {
                raceSummary = "WCWT_Val_PartialRaces".Translate(compatCount, totalRaces).ToString();
            }

            List<string> suffixes = null;

            if (info.IsApparel && ModsConfig.BiotechActive)
            {
                DevelopmentalStage masked = info.SupportedStages & GearEvaluator.AllTrackedStages;
                if (masked != GearEvaluator.AllTrackedStages && masked != DevelopmentalStage.None)
                {
                    suffixes = new List<string>(2) { GearEvaluator.FormatStagesLabel(masked) };
                }
            }

            if (info.RequiredGender != Gender.None)
            {
                if (suffixes == null)
                    suffixes = new List<string>(1);
                suffixes.Add(GearEvaluator.FormatGenderLabel(info.RequiredGender));
            }

            if (suffixes != null && suffixes.Count > 0)
            {
                return raceSummary + " (" + string.Join(", ", suffixes) + ")";
            }

            return raceSummary;
        }

        private static string BuildReportText(ItemCompatibilityInfo info)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine((info.IsApparel ? "WCWT_Report_HeaderApparel" : "WCWT_Report_HeaderWeapon").Translate().ToString());
            sb.AppendLine();

            sb.AppendLine((HarBridge.IsHarActive ? "WCWT_Report_HarActive" : "WCWT_Report_HarInactive").Translate().ToString());
            sb.AppendLine("WCWT_Report_LifeStages".Translate(GearEvaluator.FormatStagesLabel(info.SupportedStages)).ToString());

            if (info.IsApparel)
            {
                sb.AppendLine("WCWT_Report_Gender".Translate(GearEvaluator.FormatGenderLabel(info.RequiredGender)).ToString());
            }

            string craftableVal = (info.IsCraftable ? "WCWT_Yes" : "WCWT_No").Translate().ToString();
            sb.AppendLine("WCWT_Report_Craftable".Translate(craftableVal).ToString());
            sb.AppendLine();

            sb.AppendLine("WCWT_Report_CompatibleRaces".Translate(info.CompatibleRaces.Count).ToString());
            if (info.CompatibleRaces.Count == 0)
            {
                sb.AppendLine("  - " + "WCWT_Val_None".Translate().ToString());
            }
            else
            {
                for (int i = 0; i < info.CompatibleRaces.Count; i++)
                {
                    sb.AppendLine("  - " + info.CompatibleRaces[i].LabelCap.ToString());
                }
            }

            if (info.IncompatibleRaces.Count > 0)
            {
                sb.AppendLine();
                sb.AppendLine("WCWT_Report_IncompatibleRaces".Translate(info.IncompatibleRaces.Count).ToString());
                int showCount = Math.Min(info.IncompatibleRaces.Count, MaxListedIncompatibleRaces);
                for (int i = 0; i < showCount; i++)
                {
                    sb.AppendLine("  - " + info.IncompatibleRaces[i].LabelCap.ToString());
                }

                int remaining = info.IncompatibleRaces.Count - showCount;
                if (remaining > 0)
                {
                    sb.AppendLine("  " + "WCWT_Report_AndMore".Translate(remaining).ToString());
                }
            }

            return sb.ToString().TrimEnd();
        }
    }
}
