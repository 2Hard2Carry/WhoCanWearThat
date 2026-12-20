using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using Verse;

namespace WhoCanWearThat.Core
{
    /// <summary>
    /// Mod entry point for Who Can Wear That?.
    /// Strictly zero background overhead: no ticks, no GameComponents, no MapComponents,
    /// and no def scanning or HAR queries at startup.
    /// </summary>
    public sealed class WCWTMod : Mod
    {
        public const string PackageId = "2Hard2Carry.WhoCanWearThat";
        public const string HarmonyId = "2Hard2Carry.WhoCanWearThat";
        private const string LogPrefix = "[WhoCanWearThat] ";
        private const int MaxUniqueWarnings = 30;

        private static readonly object WarningLock = new object();
        private static readonly HashSet<string> LoggedWarningKeys = new HashSet<string>(StringComparer.Ordinal);
        private static bool warningCapLogged;

        public WCWTMod(ModContentPack content) : base(content)
        {
            try
            {
                Harmony harmony = new Harmony(HarmonyId);
                harmony.PatchAll(Assembly.GetExecutingAssembly());
            }
            catch (Exception ex)
            {
                LogError("Failed to initialize Harmony patches: " + ex);
            }
        }

        /// <summary>
        /// Logs a warning once per unique key, capped per session so faulty third-party mods
        /// can never spam the player's log.
        /// </summary>
        public static void LogWarningOnce(string key, string message)
        {
            string safeKey = string.IsNullOrEmpty(key) ? (message ?? "unknown") : key;
            bool shouldLog = false;
            bool shouldLogCap = false;

            lock (WarningLock)
            {
                if (LoggedWarningKeys.Contains(safeKey))
                    return;

                if (LoggedWarningKeys.Count >= MaxUniqueWarnings)
                {
                    if (!warningCapLogged)
                    {
                        warningCapLogged = true;
                        shouldLogCap = true;
                    }
                }
                else
                {
                    LoggedWarningKeys.Add(safeKey);
                    shouldLog = true;
                }
            }

            if (shouldLog)
            {
                Log.Warning(LogPrefix + message);
            }
            else if (shouldLogCap)
            {
                Log.Warning(LogPrefix + "Warning limit reached (" + MaxUniqueWarnings + "). Suppressing further unique warnings for this session.");
            }
        }

        public static void LogError(string message)
        {
            Log.Error(LogPrefix + message);
        }
    }
}
