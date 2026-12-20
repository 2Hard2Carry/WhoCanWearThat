using System;
using System.Reflection;
using RimWorld;
using Verse;
using WhoCanWearThat.Core;

namespace WhoCanWearThat.Compatibility
{
    /// <summary>
    /// Soft runtime reflection bridge for Humanoid Alien Races (AlienRace).
    /// Zero compile-time dependency on AlienRace.dll; resolves lazily on first query.
    /// Calls HAR's own static methods so third-party Harmony patches on HAR remain effective.
    /// </summary>
    public static class HarBridge
    {
        private const string RestrictionSettingsTypeName = "AlienRace.RaceRestrictionSettings";
        private const string AlienRaceTypeName = "AlienRace.ThingDef_AlienRace";

        private static readonly object InitLock = new object();
        private static bool initialized;

        private static Type restrictionSettingsType;
        private static Type alienRaceType;

        private static Func<ThingDef, ThingDef, bool> canWearFast;
        private static MethodInfo canWearMethod;
        private static ParameterInfo[] canWearParams;

        private static Func<ThingDef, ThingDef, bool> canEquipFast;
        private static MethodInfo canEquipMethod;
        private static ParameterInfo[] canEquipParams;

        private static bool isHarActive;

        public static bool IsHarActive
        {
            get
            {
                EnsureInitialized();
                return isHarActive;
            }
        }

        public static bool IsHarRace(ThingDef raceDef)
        {
            if (raceDef == null || raceDef == ThingDefOf.Human || raceDef.modContentPack?.IsCoreMod == true)
                return false;

            EnsureInitialized();

            if (alienRaceType != null)
            {
                try
                {
                    if (alienRaceType.IsAssignableFrom(raceDef.GetType()))
                        return true;
                }
                catch
                {
                    // Fall through to full-name check.
                }
            }

            return string.Equals(raceDef.GetType().FullName, AlienRaceTypeName, StringComparison.Ordinal);
        }

        public static bool CanWear(ThingDef apparel, ThingDef race)
        {
            if (apparel == null || race == null)
                return false;

            EnsureInitialized();
            if (!isHarActive)
                return true;

            if (canWearFast != null)
            {
                try
                {
                    return canWearFast(apparel, race);
                }
                catch (Exception ex)
                {
                    LogHarFailure("CanWear", apparel, race, ex);
                    return true;
                }
            }

            if (canWearMethod != null)
            {
                try
                {
                    object result = canWearMethod.Invoke(null, BuildInvokeArgs(apparel, race, canWearParams));
                    return result is bool b ? b : true;
                }
                catch (Exception ex)
                {
                    LogHarFailure("CanWear", apparel, race, ex);
                    return true;
                }
            }

            return true;
        }

        public static bool CanEquip(ThingDef weapon, ThingDef race)
        {
            if (weapon == null || race == null)
                return false;

            EnsureInitialized();
            if (!isHarActive)
                return true;

            if (canEquipFast != null)
            {
                try
                {
                    return canEquipFast(weapon, race);
                }
                catch (Exception ex)
                {
                    LogHarFailure("CanEquip", weapon, race, ex);
                    return true;
                }
            }

            if (canEquipMethod != null)
            {
                try
                {
                    object result = canEquipMethod.Invoke(null, BuildInvokeArgs(weapon, race, canEquipParams));
                    return result is bool b ? b : true;
                }
                catch (Exception ex)
                {
                    LogHarFailure("CanEquip", weapon, race, ex);
                    return true;
                }
            }

            return true;
        }

        private static void EnsureInitialized()
        {
            if (initialized)
                return;

            lock (InitLock)
            {
                if (initialized)
                    return;

                try
                {
                    restrictionSettingsType = GenTypes.GetTypeInAnyAssembly(RestrictionSettingsTypeName);
                    alienRaceType = GenTypes.GetTypeInAnyAssembly(AlienRaceTypeName);

                    if (restrictionSettingsType != null)
                    {
                        ResolveMethod(restrictionSettingsType, "CanWear", out canWearFast, out canWearMethod, out canWearParams);
                        ResolveMethod(restrictionSettingsType, "CanEquip", out canEquipFast, out canEquipMethod, out canEquipParams);

                        if (canWearFast == null && canWearMethod == null)
                        {
                            WCWTMod.LogWarningOnce(
                                "har_missing_canwear",
                                "Detected AlienRace.RaceRestrictionSettings, but could not resolve a compatible CanWear method. Apparel checks will assume all humanoid races are compatible.");
                        }

                        if (canEquipFast == null && canEquipMethod == null)
                        {
                            WCWTMod.LogWarningOnce(
                                "har_missing_canequip",
                                "Detected AlienRace.RaceRestrictionSettings, but could not resolve a compatible CanEquip method. Weapon checks will assume all humanoid races are compatible.");
                        }
                    }

                    isHarActive = restrictionSettingsType != null
                        && (canWearFast != null || canWearMethod != null || canEquipFast != null || canEquipMethod != null);
                }
                catch (Exception ex)
                {
                    isHarActive = false;
                    WCWTMod.LogWarningOnce(
                        "har_init_failed",
                        "Failed while probing Humanoid Alien Races via reflection. Falling back to vanilla compatibility rules. Error: " + ex.Message);
                }
                finally
                {
                    initialized = true;
                }
            }
        }

        private static void ResolveMethod(
            Type targetType,
            string methodName,
            out Func<ThingDef, ThingDef, bool> fastDelegate,
            out MethodInfo fallbackMethod,
            out ParameterInfo[] fallbackParams)
        {
            fastDelegate = null;
            fallbackMethod = null;
            fallbackParams = null;

            const BindingFlags Flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static;

            // Primary fast path: exact static bool (ThingDef, ThingDef).
            MethodInfo exact = targetType.GetMethod(
                methodName,
                Flags,
                null,
                new[] { typeof(ThingDef), typeof(ThingDef) },
                null);

            if (exact != null && exact.ReturnType == typeof(bool))
            {
                try
                {
                    fastDelegate = (Func<ThingDef, ThingDef, bool>)Delegate.CreateDelegate(
                        typeof(Func<ThingDef, ThingDef, bool>),
                        exact);
                    return;
                }
                catch
                {
                    // Fall back to reflection invoke if delegate binding fails.
                    fallbackMethod = exact;
                    fallbackParams = exact.GetParameters();
                    return;
                }
            }

            // Fallback path: tolerate optional/extra trailing parameters in other HAR versions.
            MethodInfo[] methods = targetType.GetMethods(Flags);
            MethodInfo bestCandidate = null;
            ParameterInfo[] bestParams = null;

            for (int i = 0; i < methods.Length; i++)
            {
                MethodInfo m = methods[i];
                if (!string.Equals(m.Name, methodName, StringComparison.Ordinal))
                    continue;
                if (m.ReturnType != typeof(bool))
                    continue;

                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length < 2)
                    continue;
                if (!ps[0].ParameterType.IsAssignableFrom(typeof(ThingDef)))
                    continue;
                if (!ps[1].ParameterType.IsAssignableFrom(typeof(ThingDef)))
                    continue;

                bool extraParamsSupported = true;
                for (int p = 2; p < ps.Length; p++)
                {
                    ParameterInfo param = ps[p];
                    if (param.ParameterType.IsByRef)
                    {
                        extraParamsSupported = false;
                        break;
                    }

                    if (!param.HasDefaultValue && param.ParameterType.IsValueType)
                    {
                        // Value types can still take default(T), so keep checking.
                    }
                }

                if (!extraParamsSupported)
                    continue;

                if (bestCandidate == null || ps.Length < bestParams.Length)
                {
                    bestCandidate = m;
                    bestParams = ps;
                }
            }

            if (bestCandidate != null)
            {
                fallbackMethod = bestCandidate;
                fallbackParams = bestParams;
            }
        }

        private static object[] BuildInvokeArgs(ThingDef item, ThingDef race, ParameterInfo[] parameters)
        {
            object[] args = new object[parameters.Length];
            args[0] = item;
            args[1] = race;

            for (int i = 2; i < parameters.Length; i++)
            {
                ParameterInfo param = parameters[i];
                if (param.HasDefaultValue)
                {
                    args[i] = param.DefaultValue;
                }
                else if (param.ParameterType.IsValueType)
                {
                    args[i] = Activator.CreateInstance(param.ParameterType);
                }
                else
                {
                    args[i] = null;
                }
            }

            return args;
        }

        private static void LogHarFailure(string operation, ThingDef item, ThingDef race, Exception ex)
        {
            string raceKey = race != null ? race.defName : "null";
            string itemKey = item != null ? item.defName : "null";
            Exception inner = ex is TargetInvocationException tie && tie.InnerException != null ? tie.InnerException : ex;
            WCWTMod.LogWarningOnce(
                "har_err_" + operation + "_" + raceKey,
                "HAR " + operation + " threw an exception for item '" + itemKey + "' and race '" + raceKey
                + "'. Assuming compatible for this check. Error: " + inner.GetType().Name + ": " + inner.Message);
        }
    }
}
