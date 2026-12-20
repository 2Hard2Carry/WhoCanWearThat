using System.Collections.Generic;
using HarmonyLib;
using RimWorld;
using Verse;

namespace WhoCanWearThat.Patches
{
    /// <summary>
    /// Mirrors the "Wearable by" / "Equippable by" StatDrawEntry on RecipeDef InfoCards
    /// when the recipe produces tracked apparel or weapons.
    /// Zero workbench UI patches — strictly inside vanilla InfoCard display stats.
    /// </summary>
    [HarmonyPatch(typeof(RecipeDef), nameof(RecipeDef.SpecialDisplayStats))]
    public static class Patch_RecipeDef_DisplayStats
    {
        public static IEnumerable<StatDrawEntry> Postfix(IEnumerable<StatDrawEntry> values, RecipeDef __instance)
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

            ThingDef produced = __instance.ProducedThingDef;
            if (produced == null && __instance.products != null && __instance.products.Count == 1)
            {
                ThingDefCountClass product = __instance.products[0];
                if (product != null)
                    produced = product.thingDef;
            }

            if (produced == null)
                yield break;

            StatDrawEntry compatEntry = Patch_ThingDef_DisplayStats.TryBuildEntrySafe(produced);
            if (compatEntry != null)
                yield return compatEntry;
        }
    }
}
