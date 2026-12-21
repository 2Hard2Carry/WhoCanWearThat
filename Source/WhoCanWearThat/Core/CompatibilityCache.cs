using System;
using System.Collections.Generic;
using RimWorld;
using Verse;
using WhoCanWearThat.Compatibility;

namespace WhoCanWearThat.Core
{
    public sealed class ItemCompatibilityInfo
    {
        public ThingDef Item;
        public bool IsApparel;
        public bool IsWeapon;
        public List<ThingDef> CompatibleRaces;
        public List<ThingDef> IncompatibleRaces;
        public bool AllRacesCompatible;
        public bool NoRacesCompatible;
        public bool HumanCompatible;
        public DevelopmentalStage SupportedStages;
        public Gender RequiredGender;
        public bool IsCraftable;
    }

    public sealed class CatalogItemRecord
    {
        public ThingDef Def;
        public string Label;
        public string LabelLower;
        public string DefNameLower;
        public string ModName;
        public string ModNameLower;
        public ModContentPack ModPack;
        public bool IsApparel;
        public bool IsRaceRestricted;
        public bool IsSameMod;
        public bool IsCraftable;
        public DevelopmentalStage SupportedStages;
        public Gender RequiredGender;
        public float MarketValue;
        public TechLevel TechLevel;
        public bool IsRanged;
        public bool IsMelee;
        public bool IsUnique;
        public List<ApparelLayerDef> Layers;
        public string LayersSummary;
        public string BodyPartsSummary;
        public string SearchBlobLower;
    }

    public sealed class RaceCatalogEntry
    {
        public ThingDef Race;
        public List<CatalogItemRecord> Apparel;
        public List<CatalogItemRecord> Weapons;
        public int RaceRestrictedApparelCount;
        public int RaceRestrictedWeaponCount;
    }

    /// <summary>
    /// Lazy in-memory cache of humanoid races, tracked apparel/weapons, craftable items,
    /// per-item compatibility reports, and per-race catalogs.
    /// Nothing is populated until a UI element actually queries it.
    /// </summary>
    public static class CompatibilityCache
    {
        private static bool baseInitialized;
        private static List<ThingDef> humanlikeRaces;
        private static HashSet<ThingDef> humanlikeRaceSet;
        private static HashSet<string> duplicateRaceLabels;
        private static Dictionary<ThingDef, string> raceDisplayNames;
        private static Dictionary<ThingDef, string> raceDisplayNamesWithHar;
        private static HashSet<ThingDef> craftableDefs;
        private static HashSet<ThingDef> turretGunDefs;
        private static List<ThingDef> allApparel;
        private static List<ThingDef> allWeapons;
        private static bool hasAnyUniqueWeapons;
        private static HashSet<ThingDef> trackedGearSet;

        private static readonly Dictionary<ThingDef, ItemCompatibilityInfo> ItemCache =
            new Dictionary<ThingDef, ItemCompatibilityInfo>();

        private static readonly Dictionary<ThingDef, RaceCatalogEntry> RaceCatalogCache =
            new Dictionary<ThingDef, RaceCatalogEntry>();

        private static readonly List<ApparelLayerDef> EmptyLayers = new List<ApparelLayerDef>(0);

        public static IReadOnlyList<ThingDef> HumanlikeRaces
        {
            get
            {
                EnsureBaseInitialized();
                return humanlikeRaces;
            }
        }

        public static bool HasAnyUniqueWeapons
        {
            get
            {
                EnsureBaseInitialized();
                return hasAnyUniqueWeapons;
            }
        }

        public static bool IsValidHumanlikeRace(ThingDef def)
        {
            if (def == null)
                return false;

            EnsureBaseInitialized();
            return humanlikeRaceSet.Contains(def);
        }

        public static string GetDisplayName(ThingDef raceDef, bool includeHarTag = false)
        {
            if (raceDef == null)
                return string.Empty;

            EnsureBaseInitialized();

            Dictionary<ThingDef, string> cache = includeHarTag ? raceDisplayNamesWithHar : raceDisplayNames;
            if (cache.TryGetValue(raceDef, out string cached))
                return cached;

            string baseLabel = GetBaseRaceLabel(raceDef);
            bool isVanillaHuman = raceDef == ThingDefOf.Human;
            string displayName = !isVanillaHuman && duplicateRaceLabels.Contains(baseLabel) && !string.IsNullOrEmpty(raceDef.defName)
                ? baseLabel + " (" + raceDef.defName + ")"
                : baseLabel;

            if (includeHarTag && HarBridge.IsHarRace(raceDef))
                displayName += " [HAR]";

            cache[raceDef] = displayName;
            return displayName;
        }

        public static bool IsTrackedGear(ThingDef def)
        {
            if (def == null)
                return false;

            EnsureBaseInitialized();
            return trackedGearSet.Contains(def);
        }

        public static bool IsCraftable(ThingDef def)
        {
            if (def == null)
                return false;

            EnsureBaseInitialized();
            return craftableDefs.Contains(def);
        }

        /// <summary>
        /// Computes and caches compatibility across humanoid races for a single item on demand.
        /// </summary>
        public static ItemCompatibilityInfo GetItemCompatibility(ThingDef item)
        {
            if (item == null)
                return null;

            EnsureBaseInitialized();

            if (ItemCache.TryGetValue(item, out ItemCompatibilityInfo cached))
                return cached;

            List<ThingDef> compatible = new List<ThingDef>(humanlikeRaces.Count);
            List<ThingDef> incompatible = new List<ThingDef>();
            ThingDef human = ThingDefOf.Human;
            bool humanCompatible = false;

            for (int i = 0; i < humanlikeRaces.Count; i++)
            {
                ThingDef race = humanlikeRaces[i];
                bool canUse = GearEvaluator.CanRaceUse(item, race);
                if (canUse)
                {
                    compatible.Add(race);
                    if (race == human)
                        humanCompatible = true;
                }
                else
                {
                    incompatible.Add(race);
                }
            }

            ItemCompatibilityInfo info = new ItemCompatibilityInfo
            {
                Item = item,
                IsApparel = item.IsApparel,
                IsWeapon = item.IsWeapon,
                CompatibleRaces = compatible,
                IncompatibleRaces = incompatible,
                AllRacesCompatible = incompatible.Count == 0 && compatible.Count > 0,
                NoRacesCompatible = compatible.Count == 0,
                HumanCompatible = humanCompatible,
                SupportedStages = GearEvaluator.GetSupportedStages(item),
                RequiredGender = GearEvaluator.GetRequiredGender(item),
                IsCraftable = craftableDefs.Contains(item),
            };

            ItemCache[item] = info;
            return info;
        }

        /// <summary>
        /// Returns an already-cached race catalog without triggering computation.
        /// Used by InfoCard buttons so opening a pawn/race InfoCard stays instant.
        /// </summary>
        public static bool TryGetCachedRaceCatalog(ThingDef race, out RaceCatalogEntry entry)
        {
            if (race == null)
            {
                entry = null;
                return false;
            }

            return RaceCatalogCache.TryGetValue(race, out entry);
        }

        /// <summary>
        /// Builds and caches the full apparel + weapon catalog for the requested humanoid race.
        /// </summary>
        public static RaceCatalogEntry GetOrBuildRaceCatalog(ThingDef race)
        {
            if (race == null)
                return null;

            EnsureBaseInitialized();

            if (RaceCatalogCache.TryGetValue(race, out RaceCatalogEntry existing))
                return existing;

            ThingDef human = ThingDefOf.Human;
            bool isHuman = race == human;

            List<CatalogItemRecord> apparelRecords = new List<CatalogItemRecord>();
            int exclusiveApparel = 0;

            for (int i = 0; i < allApparel.Count; i++)
            {
                ThingDef item = allApparel[i];
                if (!GearEvaluator.CanRaceWear(item, race))
                    continue;

                bool isRestricted = isHuman
                    ? (humanlikeRaces.Count > 1 && IsExclusivelyHuman(item, human))
                    : (human != null && !GearEvaluator.CanRaceWear(item, human));

                if (isRestricted)
                    exclusiveApparel++;

                apparelRecords.Add(BuildRecord(item, race, true, isRestricted));
            }

            List<CatalogItemRecord> weaponRecords = new List<CatalogItemRecord>();
            int exclusiveWeapons = 0;

            for (int i = 0; i < allWeapons.Count; i++)
            {
                ThingDef item = allWeapons[i];
                if (!GearEvaluator.CanRaceEquip(item, race))
                    continue;

                bool isRestricted = isHuman
                    ? (humanlikeRaces.Count > 1 && IsExclusivelyHuman(item, human))
                    : (human != null && !GearEvaluator.CanRaceEquip(item, human));

                if (isRestricted)
                    exclusiveWeapons++;

                weaponRecords.Add(BuildRecord(item, race, false, isRestricted));
            }

            RaceCatalogEntry entry = new RaceCatalogEntry
            {
                Race = race,
                Apparel = apparelRecords,
                Weapons = weaponRecords,
                RaceRestrictedApparelCount = exclusiveApparel,
                RaceRestrictedWeaponCount = exclusiveWeapons,
            };

            RaceCatalogCache[race] = entry;
            return entry;
        }

        private static bool IsExclusivelyHuman(ThingDef item, ThingDef human)
        {
            for (int i = 0; i < humanlikeRaces.Count; i++)
            {
                ThingDef other = humanlikeRaces[i];
                if (other == human)
                    continue;

                if (GearEvaluator.CanRaceUse(item, other))
                    return false;
            }

            return true;
        }

        private static CatalogItemRecord BuildRecord(ThingDef item, ThingDef race, bool isApparel, bool isRaceRestricted)
        {
            string label = item.LabelCap.ToString();
            if (string.IsNullOrEmpty(label))
                label = item.defName ?? string.Empty;

            string labelLower = label.ToLowerInvariant();
            string defNameLower = (item.defName ?? string.Empty).ToLowerInvariant();

            ModContentPack modPack = item.modContentPack;
            string modName = modPack != null && !string.IsNullOrEmpty(modPack.Name)
                ? modPack.Name
                : "WCWT_UnknownMod".Translate().ToString();
            string modNameLower = modName.ToLowerInvariant();

            List<ApparelLayerDef> layers = EmptyLayers;
            string layersSummary = string.Empty;
            string bodyPartsSummary = string.Empty;

            if (isApparel && item.apparel != null)
            {
                if (item.apparel.layers != null && item.apparel.layers.Count > 0)
                {
                    layers = item.apparel.layers;
                    List<string> layerNames = new List<string>(layers.Count);
                    for (int i = 0; i < layers.Count; i++)
                    {
                        ApparelLayerDef layer = layers[i];
                        if (layer != null)
                            layerNames.Add(layer.LabelCap.ToString());
                    }
                    layersSummary = string.Join(", ", layerNames);
                }

                if (item.apparel.bodyPartGroups != null && item.apparel.bodyPartGroups.Count > 0)
                {
                    List<string> groupNames = new List<string>(item.apparel.bodyPartGroups.Count);
                    for (int i = 0; i < item.apparel.bodyPartGroups.Count; i++)
                    {
                        BodyPartGroupDef group = item.apparel.bodyPartGroups[i];
                        if (group != null)
                            groupNames.Add(group.LabelCap.ToString());
                    }
                    bodyPartsSummary = string.Join(", ", groupNames);
                }
            }

            bool isUnique = !isApparel && GearEvaluator.IsUniqueWeapon(item);
            string uniqueSearchToken = isUnique
                ? " unique " + "WCWT_Badge_Unique".Translate().ToString().ToLowerInvariant()
                : string.Empty;

            string searchBlob = string.Concat(
                labelLower, " ",
                defNameLower, " ",
                modNameLower, " ",
                layersSummary.ToLowerInvariant(), " ",
                bodyPartsSummary.ToLowerInvariant(),
                uniqueSearchToken);

            return new CatalogItemRecord
            {
                Def = item,
                Label = label,
                LabelLower = labelLower,
                DefNameLower = defNameLower,
                ModName = modName,
                ModNameLower = modNameLower,
                ModPack = modPack,
                IsApparel = isApparel,
                IsRaceRestricted = isRaceRestricted,
                IsSameMod = GearEvaluator.IsSameMod(item, race),
                IsCraftable = craftableDefs.Contains(item),
                SupportedStages = GearEvaluator.GetSupportedStages(item),
                RequiredGender = GearEvaluator.GetRequiredGender(item),
                MarketValue = item.BaseMarketValue,
                TechLevel = item.techLevel,
                IsRanged = !isApparel && item.IsRangedWeapon,
                IsMelee = !isApparel && item.IsMeleeWeapon,
                IsUnique = isUnique,
                Layers = layers,
                LayersSummary = layersSummary,
                BodyPartsSummary = bodyPartsSummary,
                SearchBlobLower = searchBlob,
            };
        }

        private static void EnsureBaseInitialized()
        {
            if (baseInitialized)
                return;

            List<ThingDef> allDefs = DefDatabase<ThingDef>.AllDefsListForReading;
            List<RecipeDef> allRecipes = DefDatabase<RecipeDef>.AllDefsListForReading;

            // 1. Index turret guns and craftable items first (needed for weapon filtering).
            turretGunDefs = new HashSet<ThingDef>();
            craftableDefs = new HashSet<ThingDef>();

            for (int i = 0; i < allDefs.Count; i++)
            {
                ThingDef def = allDefs[i];
                if (def == null)
                    continue;

                if (def.recipeMaker != null)
                    craftableDefs.Add(def);

                if (def.building != null && def.building.turretGunDef != null)
                    turretGunDefs.Add(def.building.turretGunDef);
            }

            for (int i = 0; i < allRecipes.Count; i++)
            {
                RecipeDef recipe = allRecipes[i];
                if (recipe == null || recipe.products == null)
                    continue;

                for (int p = 0; p < recipe.products.Count; p++)
                {
                    ThingDefCountClass product = recipe.products[p];
                    if (product != null && product.thingDef != null)
                        craftableDefs.Add(product.thingDef);
                }
            }

            // 2. Collect humanoid races, apparel, and equippable primary weapons.
            humanlikeRaces = new List<ThingDef>();
            allApparel = new List<ThingDef>();
            allWeapons = new List<ThingDef>();
            hasAnyUniqueWeapons = false;

            for (int i = 0; i < allDefs.Count; i++)
            {
                ThingDef def = allDefs[i];
                if (def == null)
                    continue;

                if (def.race != null && def.race.Humanlike && !def.IsCorpse)
                {
                    humanlikeRaces.Add(def);
                }

                if (GearEvaluator.IsTrackedApparel(def))
                {
                    allApparel.Add(def);
                }
                else if (GearEvaluator.IsTrackedWeapon(def, turretGunDefs, craftableDefs))
                {
                    allWeapons.Add(def);
                    if (!hasAnyUniqueWeapons && GearEvaluator.IsUniqueWeapon(def))
                        hasAnyUniqueWeapons = true;
                }
            }

            ThingDef human = ThingDefOf.Human;
            humanlikeRaces.Sort((a, b) =>
            {
                if (a == human && b != human)
                    return -1;
                if (b == human && a != human)
                    return 1;
                return CompareByLabel(a, b);
            });

            allApparel.Sort(CompareByLabel);
            allWeapons.Sort(CompareByLabel);

            humanlikeRaceSet = new HashSet<ThingDef>(humanlikeRaces);

            Dictionary<string, int> labelCounts = new Dictionary<string, int>(humanlikeRaces.Count, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < humanlikeRaces.Count; i++)
            {
                string label = GetBaseRaceLabel(humanlikeRaces[i]);
                labelCounts.TryGetValue(label, out int count);
                labelCounts[label] = count + 1;
            }

            duplicateRaceLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (KeyValuePair<string, int> kv in labelCounts)
            {
                if (kv.Value >= 2)
                    duplicateRaceLabels.Add(kv.Key);
            }

            raceDisplayNames = new Dictionary<ThingDef, string>(humanlikeRaces.Count);
            raceDisplayNamesWithHar = new Dictionary<ThingDef, string>(humanlikeRaces.Count);

            trackedGearSet = new HashSet<ThingDef>(allApparel.Count + allWeapons.Count);
            for (int i = 0; i < allApparel.Count; i++)
                trackedGearSet.Add(allApparel[i]);
            for (int i = 0; i < allWeapons.Count; i++)
                trackedGearSet.Add(allWeapons[i]);

            baseInitialized = true;
        }

        private static string GetBaseRaceLabel(ThingDef raceDef)
        {
            string label = raceDef.LabelCap.ToString();
            return !string.IsNullOrEmpty(label) ? label : (raceDef.defName ?? string.Empty);
        }

        private static int CompareByLabel(ThingDef a, ThingDef b)
        {
            string la = GetBaseRaceLabel(a);
            string lb = GetBaseRaceLabel(b);
            int cmp = StringComparer.OrdinalIgnoreCase.Compare(la, lb);
            if (cmp != 0)
                return cmp;

            string da = a.defName ?? string.Empty;
            string db = b.defName ?? string.Empty;
            cmp = StringComparer.OrdinalIgnoreCase.Compare(da, db);
            if (cmp != 0)
                return cmp;

            return StringComparer.Ordinal.Compare(da, db);
        }
    }
}
