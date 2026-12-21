using System;
using HarmonyLib;
using Verse;
using WhoCanWearThat.Core;

namespace WhoCanWearThat.Patches
{
    /// <summary>
    /// Disambiguates clickable "View: &lt;Race&gt;" hyperlinks in Dialog_InfoCard when
    /// multiple humanlike ThingDefs share the same LabelCap.
    /// </summary>
    [HarmonyPatch(typeof(Dialog_InfoCard.Hyperlink), nameof(Dialog_InfoCard.Hyperlink.Label), MethodType.Getter)]
    public static class Patch_Hyperlink_Label
    {
        public static void Postfix(ref Dialog_InfoCard.Hyperlink __instance, ref string __result)
        {
            try
            {
                if (__instance.def is ThingDef raceDef
                    && __instance.stuff == null
                    && raceDef.race != null
                    && raceDef.race.Humanlike
                    && !raceDef.IsCorpse
                    && !__instance.IsHidden
                    && CompatibilityCache.IsValidHumanlikeRace(raceDef))
                {
                    __result = CompatibilityCache.GetDisplayName(raceDef, includeHarTag: false);
                }
            }
            catch (Exception ex)
            {
                WCWTMod.LogWarningOnce("hyperlink_label", "Error formatting race hyperlink label: " + ex.Message);
            }
        }
    }
}
