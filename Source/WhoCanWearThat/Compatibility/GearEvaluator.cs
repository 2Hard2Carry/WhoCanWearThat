using System;
using System.Collections.Generic;
using RimWorld;
using Verse;

namespace WhoCanWearThat.Compatibility
{
    /// <summary>
    /// Unified compatibility checks across Vanilla, Biotech developmental stages, gender rules, and HAR.
    /// </summary>
    public static class GearEvaluator
    {
        public const DevelopmentalStage WeaponAllowedStages = DevelopmentalStage.Child | DevelopmentalStage.Adult;
        public const DevelopmentalStage AllTrackedStages = DevelopmentalStage.Baby | DevelopmentalStage.Child | DevelopmentalStage.Adult;

        public static bool IsTrackedApparel(ThingDef def)
        {
            return def != null && def.IsApparel && def.apparel != null;
        }

        public static bool IsUniqueWeapon(ThingDef def)
        {
            if (def == null || !def.IsWeapon)
                return false;

            if (def.comps != null)
            {
                for (int i = 0; i < def.comps.Count; i++)
                {
                    CompProperties cp = def.comps[i];
                    if (cp == null)
                        continue;

                    if (cp.compClass != null && IsUniqueWeaponCompType(cp.compClass))
                        return true;

                    if (string.Equals(cp.GetType().Name, "CompProperties_UniqueWeapon", StringComparison.Ordinal))
                        return true;
                }
            }

            if (def.thingCategories != null)
            {
                for (int i = 0; i < def.thingCategories.Count; i++)
                {
                    ThingCategoryDef cat = def.thingCategories[i];
                    if (cat != null && string.Equals(cat.defName, "WeaponsUnique", StringComparison.Ordinal))
                        return true;
                }
            }

            return false;
        }

        private static bool IsUniqueWeaponCompType(Type compType)
        {
            for (Type t = compType; t != null && t != typeof(ThingComp) && t != typeof(object); t = t.BaseType)
            {
                if (string.Equals(t.Name, "CompUniqueWeapon", StringComparison.Ordinal))
                    return true;
            }

            return false;
        }

        public static bool IsTrackedWeapon(ThingDef def, HashSet<ThingDef> turretGunDefs, HashSet<ThingDef> craftableDefs)
        {
            if (def == null || !def.IsWeapon)
                return false;

            if (def.equipmentType != EquipmentType.Primary)
                return false;

            if (def.comps == null || !def.HasComp<CompEquippable>())
                return false;

            bool isUnique = IsUniqueWeapon(def);
            bool isCraftable = craftableDefs != null && craftableDefs.Contains(def);

            // Exclude non-obtainable destroyOnDrop weapons (mech/drone/turret-only) unless craftable or unique.
            if (def.destroyOnDrop && !isCraftable && !isUnique)
                return false;

            // Exclude non-equippable building/turret guns unless explicitly craftable or unique.
            if (turretGunDefs != null && turretGunDefs.Contains(def) && !isCraftable && !isUnique)
                return false;

            return true;
        }

        public static bool CanRaceWear(ThingDef apparel, ThingDef race)
        {
            if (apparel == null || race == null)
                return false;

            if (!IsTrackedApparel(apparel))
                return false;

            return HarBridge.CanWear(apparel, race);
        }

        public static bool CanRaceEquip(ThingDef weapon, ThingDef race)
        {
            if (weapon == null || race == null)
                return false;

            return HarBridge.CanEquip(weapon, race);
        }

        public static bool CanRaceUse(ThingDef item, ThingDef race)
        {
            if (item == null || race == null)
                return false;

            if (item.IsApparel)
                return CanRaceWear(item, race);

            if (item.IsWeapon)
                return CanRaceEquip(item, race);

            return false;
        }

        public static DevelopmentalStage GetSupportedStages(ThingDef item)
        {
            if (item == null)
                return DevelopmentalStage.None;

            if (item.IsApparel && item.apparel != null)
            {
                DevelopmentalStage raw = item.apparel.developmentalStageFilter;
                // Fold Newborn into Baby for concise UI filtering.
                if ((raw & DevelopmentalStage.Newborn) != DevelopmentalStage.None)
                    raw |= DevelopmentalStage.Baby;
                return raw & AllTrackedStages;
            }

            // In Vanilla/Biotech, children (age 3+) and adults can equip weapons; babies cannot.
            return WeaponAllowedStages;
        }

        public static DevelopmentalStage NormalizeStage(DevelopmentalStage stage)
        {
            if (stage == DevelopmentalStage.Newborn)
                return DevelopmentalStage.Baby;

            if ((stage & DevelopmentalStage.Baby) != DevelopmentalStage.None)
                return DevelopmentalStage.Baby;

            if ((stage & DevelopmentalStage.Child) != DevelopmentalStage.None)
                return DevelopmentalStage.Child;

            if ((stage & DevelopmentalStage.Adult) != DevelopmentalStage.None)
                return DevelopmentalStage.Adult;

            return DevelopmentalStage.None;
        }

        public static bool MatchesStage(ThingDef item, DevelopmentalStage filterStage)
        {
            if (filterStage == DevelopmentalStage.None)
                return true;

            DevelopmentalStage normalized = NormalizeStage(filterStage);
            if (normalized == DevelopmentalStage.None)
                return true;

            return (GetSupportedStages(item) & normalized) != DevelopmentalStage.None;
        }

        public static Gender GetRequiredGender(ThingDef item)
        {
            if (item != null && item.IsApparel && item.apparel != null)
                return item.apparel.gender;

            return Gender.None;
        }

        public static bool SupportsSameModFilter(ThingDef race)
        {
            return race != null
                && race != ThingDefOf.Human
                && race.modContentPack != null
                && !race.modContentPack.IsCoreMod;
        }

        public static bool IsSameMod(ThingDef item, ThingDef race)
        {
            if (item == null || !SupportsSameModFilter(race))
                return false;

            return item.modContentPack != null
                && item.modContentPack == race.modContentPack;
        }

        public static string FormatStagesLabel(DevelopmentalStage stages)
        {
            DevelopmentalStage masked = stages & AllTrackedStages;
            if (masked == AllTrackedStages)
                return "WCWT_Stage_All".Translate();

            if (masked == DevelopmentalStage.None)
                return "WCWT_Val_None".Translate();

            List<string> parts = new List<string>(3);
            if ((masked & DevelopmentalStage.Baby) != DevelopmentalStage.None)
                parts.Add("WCWT_Stage_Baby".Translate());
            if ((masked & DevelopmentalStage.Child) != DevelopmentalStage.None)
                parts.Add("WCWT_Stage_Child".Translate());
            if ((masked & DevelopmentalStage.Adult) != DevelopmentalStage.None)
                parts.Add("WCWT_Stage_Adult".Translate());

            return string.Join(", ", parts);
        }

        public static string FormatGenderLabel(Gender gender)
        {
            switch (gender)
            {
                case Gender.Male:
                    return "WCWT_Gender_Male".Translate();
                case Gender.Female:
                    return "WCWT_Gender_Female".Translate();
                default:
                    return "WCWT_Gender_Any".Translate();
            }
        }
    }
}
