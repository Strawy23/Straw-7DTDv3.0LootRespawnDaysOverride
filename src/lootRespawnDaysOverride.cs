using System;
using System.Reflection;
using System.IO;
using HarmonyLib;

public class LootRespawnDaysOverrideApi : IModApi
{
    public void InitMod(Mod mod)
    {
        try
        {
            LootRespawnLog.Out("Init: XML-config LootRespawnDays override mode with GameStats runtime hook.");

            int overrideDays = LootRespawnDaysOverride.ReadConfigOverrideDays();
            if (overrideDays >= 1 && overrideDays <= 99)
            {
                LootRespawnDaysOverride.ConfigureOverride(overrideDays);
                LootRespawnDaysOverride.PatchRuntimeGameStatsWriters();
                LootRespawnDaysOverride.ApplyExplicitLootRespawnDays(overrideDays, "config override at mod init");
                LootRespawnDaysOverride.RegisterGameStartDoneHook();
            }
            else
            {
                LootRespawnLog.Out("LootRespawnDaysOverride is 0 or invalid. Mod is inactive; vanilla value is used.");
            }
        }
        catch (Exception ex)
        {
            LootRespawnLog.Error("Init failed: " + ex.ToString());
        }
    }
}

public static class LootRespawnDaysOverride
{
    private static int configuredOverrideDays;
    private static bool gameStartDoneHookRegistered;
    private static bool gameStartDoneApplied;
    private static bool harmonyPatchAttempted;
    private static bool runtimeCorrectionLogWritten;
    private static bool applyingOverride;
    private static Harmony harmonyInstance;

    public static void ConfigureOverride(int days)
    {
        if (IsValidOverrideDays(days))
            configuredOverrideDays = days;
    }

    private static bool IsValidOverrideDays(int days)
    {
        return days >= 1 && days <= 99;
    }

    public static int ReadConfigOverrideDays()
    {
        try
        {
            string path = FindConfigFile();
            if (string.IsNullOrEmpty(path) || !File.Exists(path))
            {
                LootRespawnLog.Warning("No config file found. Expected Config/LootRespawnDaysOverride.xml in the mod folder. Mod inactive.");
                return 0;
            }

            string text = File.ReadAllText(path);
            int value = ReadNamedSettingInt(text, "LootRespawnDaysOverride", 0);
            if (value == 0)
            {
                LootRespawnLog.Out("Config loaded from " + path + ": LootRespawnDaysOverride=0. Mod inactive; vanilla value is used.");
                return 0;
            }
            if (value >= 1 && value <= 99)
            {
                LootRespawnLog.Out("Config loaded from " + path + ": LootRespawnDaysOverride=" + value);
                return value;
            }

            LootRespawnLog.Warning("Invalid LootRespawnDaysOverride=" + value + "; expected 0 or a value from 1 to 99. Mod inactive.");
            return 0;
        }
        catch (Exception ex)
        {
            LootRespawnLog.Warning("ReadConfigOverrideDays failed: " + ex.Message + "; mod inactive.");
            return 0;
        }
    }

    public static void PatchRuntimeGameStatsWriters()
    {
        if (harmonyPatchAttempted)
            return;

        harmonyPatchAttempted = true;

        try
        {
            Type enumStatsType = FindType("EnumGameStats");
            Type gameStatsType = FindType("GameStats");
            Type bridgeType = FindType("GameStatsBridge");
            if (enumStatsType == null || gameStatsType == null)
            {
                LootRespawnLog.Warning("Could not find GameStats/EnumGameStats. Runtime writer hook not installed; GameStartDone verification remains active.");
                return;
            }

            harmonyInstance = new Harmony("com.straw.lootrespawndaysoverride");
            int patchedCount = 0;

            MethodInfo setInt = FindStaticMethod(gameStatsType, "Set", new Type[] { enumStatsType, typeof(int) });
            MethodInfo setPostfix = typeof(LootRespawnDaysOverride).GetMethod("GameStatsSetIntPostfix", BindingFlags.Static | BindingFlags.NonPublic);
            if (setInt != null && setPostfix != null)
            {
                harmonyInstance.Patch(setInt, null, new HarmonyMethod(setPostfix), null);
                patchedCount++;
                LootRespawnLog.Out("Patched GameStats.Set(EnumGameStats, int) postfix for immediate LootRespawnDays correction.");
            }
            else
            {
                LootRespawnLog.Warning("Could not find GameStats.Set(EnumGameStats, int); that runtime hook was not installed.");
            }

            if (bridgeType != null)
            {
                MethodInfo updateStaticFields = FindStaticMethod(bridgeType, "UpdateStaticFields", new Type[] { enumStatsType, typeof(object) });
                MethodInfo bridgePostfix = typeof(LootRespawnDaysOverride).GetMethod("GameStatsBridgeUpdatePostfix", BindingFlags.Static | BindingFlags.NonPublic);
                if (updateStaticFields != null && bridgePostfix != null)
                {
                    harmonyInstance.Patch(updateStaticFields, null, new HarmonyMethod(bridgePostfix), null);
                    patchedCount++;
                    LootRespawnLog.Out("Patched GameStatsBridge.UpdateStaticFields postfix as secondary runtime correction point.");
                }
                else
                {
                    LootRespawnLog.Warning("Could not find GameStatsBridge.UpdateStaticFields(EnumGameStats, object); secondary runtime hook was not installed.");
                }
            }
            else
            {
                LootRespawnLog.Warning("Could not find GameStatsBridge; secondary runtime hook was not installed.");
            }

            if (patchedCount == 0)
                LootRespawnLog.Warning("No runtime writer hooks were installed; GameStartDone verification remains active.");
        }
        catch (Exception ex)
        {
            LootRespawnLog.Warning("Runtime writer hook setup failed: " + ex.Message + "; GameStartDone verification remains active.");
        }
    }

    private static void GameStatsSetIntPostfix(object[] __args)
    {
        if (applyingOverride)
            return;
        if (__args == null || __args.Length < 2)
            return;
        if (!IsEnumValueNamed(__args[0], "LootRespawnDays"))
            return;

        int days = configuredOverrideDays;
        if (!IsValidOverrideDays(days))
            return;

        int current = GetGameStatInt("LootRespawnDays", -9999);
        if (current != days)
            ApplyExplicitLootRespawnDays(days, "GameStats.Set runtime hook");
    }

    private static void GameStatsBridgeUpdatePostfix(object[] __args)
    {
        if (applyingOverride)
            return;
        if (__args == null || __args.Length < 1)
            return;
        if (!IsEnumValueNamed(__args[0], "LootRespawnDays"))
            return;

        int days = configuredOverrideDays;
        if (!IsValidOverrideDays(days))
            return;

        int current = GetGameStatInt("LootRespawnDays", -9999);
        if (current != days)
            ApplyExplicitLootRespawnDays(days, "GameStatsBridge.UpdateStaticFields runtime hook");
    }

    public static void ApplyExplicitLootRespawnDays(int days, string reason)
    {
        if (!IsValidOverrideDays(days))
        {
            LootRespawnLog.Warning("ApplyExplicitLootRespawnDays ignored invalid value: " + days + "; expected 1 to 99.");
            return;
        }

        bool oldApplying = applyingOverride;
        applyingOverride = true;
        bool prefOk = false;
        bool statOk = false;
        try
        {
            prefOk = SetGamePrefInt("LootRespawnDays", days);
            statOk = SetGameStatInt("LootRespawnDays", days);
        }
        finally
        {
            applyingOverride = oldApplying;
        }

        LogApplyResult(reason, days, prefOk, statOk);
    }

    private static void LogApplyResult(string reason, int days, bool prefOk, bool statOk)
    {
        bool runtime = !string.IsNullOrEmpty(reason) && reason.IndexOf("runtime hook", StringComparison.OrdinalIgnoreCase) >= 0;
        string message = "Applied LootRespawnDays override from " + reason + ": " + days +
                         " day(s) (GamePref set=" + prefOk + "; GameStat set=" + statOk + ").";

        if (runtime)
        {
            if (runtimeCorrectionLogWritten)
                return;
            runtimeCorrectionLogWritten = true;
            LootRespawnLog.Out(message);
            return;
        }

        LootRespawnLog.Out(message);
    }

    public static void RegisterGameStartDoneHook()
    {
        if (gameStartDoneHookRegistered)
            return;

        gameStartDoneHookRegistered = true;

        try
        {
            ModEvents.GameStartDone.RegisterHandler(OnGameStartDone);
            LootRespawnLog.Out("Registered GameStartDone final verification hook.");
        }
        catch (Exception ex)
        {
            LootRespawnLog.Warning("Could not register GameStartDone final verification hook: " + ex.Message);
        }
    }

    private static void OnGameStartDone(ref ModEvents.SGameStartDoneData data)
    {
        if (gameStartDoneApplied)
            return;

        gameStartDoneApplied = true;

        int days = configuredOverrideDays;
        if (!IsValidOverrideDays(days))
            return;

        int prefValue = GetGamePrefInt("LootRespawnDays", -9999);
        int statValue = GetGameStatInt("LootRespawnDays", -9999);
        if (prefValue == days && statValue == days)
        {
            LootRespawnLog.Out("GameStartDone final verification: LootRespawnDays already correct at " + days + " day(s).");
            return;
        }

        ApplyExplicitLootRespawnDays(days, "GameStartDone final verification hook");
    }

    private static string FindConfigFile()
    {
        string fileName = "LootRespawnDaysOverride.xml";
        string dllPath = null;
        try { dllPath = Assembly.GetExecutingAssembly().Location; } catch { }

        string dllDir = null;
        if (!string.IsNullOrEmpty(dllPath))
            dllDir = Path.GetDirectoryName(dllPath);

        string[] candidates = new string[64];
        int count = 0;

        if (!string.IsNullOrEmpty(dllDir))
        {
            count = AddConfigCandidate(candidates, count, Path.Combine(dllDir, "Config", fileName));
            count = AddConfigCandidate(candidates, count, Path.Combine(dllDir, fileName));

            DirectoryInfo parentInfo = null;
            try { parentInfo = Directory.GetParent(dllDir); } catch { }
            string parent = parentInfo != null ? parentInfo.FullName : null;
            if (!string.IsNullOrEmpty(parent))
            {
                count = AddConfigCandidate(candidates, count, Path.Combine(parent, "Config", fileName));
                count = AddConfigCandidate(candidates, count, Path.Combine(parent, fileName));
            }
        }

        string baseDir = null;
        try { baseDir = AppDomain.CurrentDomain.BaseDirectory; } catch { }
        if (!string.IsNullOrEmpty(baseDir))
        {
            string modsDir = Path.Combine(baseDir, "Mods");
            if (Directory.Exists(modsDir))
            {
            candidates[count++] = Path.Combine(modsDir, "Straw-LootRespawnDaysOverride", "Config", fileName);
            candidates[count++] = Path.Combine(modsDir, "Straw-LootRespawnDaysOverride1.1", "Config", fileName);
            candidates[count++] = Path.Combine(modsDir, "Straw-LootRespawnDaysOverride1.0", "Config", fileName);
            candidates[count++] = Path.Combine(modsDir, "Straw-LootRespawnDaysOverride1.0-GitHubReady-Clean", "Config", fileName);
                try
                {
                    string[] matchingDirs = Directory.GetDirectories(modsDir, "*LootRespawnDaysOverride*", SearchOption.TopDirectoryOnly);
                    for (int i = 0; i < matchingDirs.Length; i++)
                        count = AddConfigCandidate(candidates, count, Path.Combine(matchingDirs[i], "Config", fileName));
                }
                catch { }
            }
        }

        for (int i = 0; i < count; i++)
        {
            if (!string.IsNullOrEmpty(candidates[i]) && File.Exists(candidates[i]))
                return candidates[i];
        }

        return null;
    }

    private static int AddConfigCandidate(string[] candidates, int count, string path)
    {
        if (string.IsNullOrEmpty(path) || candidates == null || count >= candidates.Length)
            return count;

        for (int i = 0; i < count; i++)
        {
            if (string.Equals(candidates[i], path, StringComparison.OrdinalIgnoreCase))
                return count;
        }

        candidates[count] = path;
        return count + 1;
    }

    private static int ReadNamedSettingInt(string text, string settingName, int defaultValue)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(settingName))
            return defaultValue;

        int nameIx = text.IndexOf("name=\"" + settingName + "\"", StringComparison.OrdinalIgnoreCase);
        if (nameIx < 0)
            nameIx = text.IndexOf("name='" + settingName + "'", StringComparison.OrdinalIgnoreCase);
        if (nameIx < 0)
            return defaultValue;

        int endIx = text.IndexOf('>', nameIx);
        if (endIx < 0)
            endIx = Math.Min(text.Length, nameIx + 300);

        string segment = text.Substring(nameIx, endIx - nameIx);
        string valueText = ReadAttribute(segment, "value");
        int parsed;
        if (int.TryParse(valueText, out parsed))
            return parsed;
        return defaultValue;
    }

    private static string ReadAttribute(string text, string attrName)
    {
        if (string.IsNullOrEmpty(text) || string.IsNullOrEmpty(attrName))
            return null;

        string marker = attrName + "=\"";
        int ix = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        char quote = '"';
        if (ix < 0)
        {
            marker = attrName + "='";
            ix = text.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            quote = '\'';
        }
        if (ix < 0)
            return null;

        int start = ix + marker.Length;
        int end = text.IndexOf(quote, start);
        if (end < 0)
            return null;
        return text.Substring(start, end - start).Trim();
    }

    private static bool IsEnumValueNamed(object value, string expectedName)
    {
        if (value == null || string.IsNullOrEmpty(expectedName))
            return false;
        try
        {
            return string.Equals(value.ToString(), expectedName, StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    private static MethodInfo FindStaticMethod(Type type, string methodName, Type[] parameterTypes)
    {
        if (type == null || string.IsNullOrEmpty(methodName))
            return null;

        MethodInfo[] methods = type.GetMethods(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
        for (int i = 0; i < methods.Length; i++)
        {
            MethodInfo method = methods[i];
            if (!string.Equals(method.Name, methodName, StringComparison.Ordinal))
                continue;

            ParameterInfo[] parameters = method.GetParameters();
            if (parameters.Length != parameterTypes.Length)
                continue;

            bool matches = true;
            for (int p = 0; p < parameters.Length; p++)
            {
                if (parameters[p].ParameterType != parameterTypes[p])
                {
                    matches = false;
                    break;
                }
            }

            if (matches)
                return method;
        }

        return null;
    }

    private static int GetGamePrefInt(string prefName, int defaultValue)
    {
        try
        {
            Type prefsType = FindType("GamePrefs");
            Type enumType = FindType("EnumGamePrefs");
            if (prefsType == null || enumType == null)
                return defaultValue;
            object key = Enum.Parse(enumType, prefName);
            MethodInfo getInt = prefsType.GetMethod("GetInt", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[] { enumType }, null);
            if (getInt == null)
                return defaultValue;
            object value = getInt.Invoke(null, new object[] { key });
            return value is int ? (int)value : defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }

    private static int GetGameStatInt(string statName, int defaultValue)
    {
        try
        {
            Type statsType = FindType("GameStats");
            Type enumType = FindType("EnumGameStats");
            if (statsType == null || enumType == null)
                return defaultValue;
            object key = Enum.Parse(enumType, statName);
            MethodInfo getInt = statsType.GetMethod("GetInt", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[] { enumType }, null);
            if (getInt == null)
                return defaultValue;
            object value = getInt.Invoke(null, new object[] { key });
            return value is int ? (int)value : defaultValue;
        }
        catch
        {
            return defaultValue;
        }
    }

    private static bool SetGamePrefInt(string prefName, int value)
    {
        try
        {
            Type prefsType = FindType("GamePrefs");
            Type enumType = FindType("EnumGamePrefs");
            if (prefsType == null || enumType == null)
                return false;
            object key = Enum.Parse(enumType, prefName);
            MethodInfo set = prefsType.GetMethod("Set", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[] { enumType, typeof(int) }, null);
            if (set == null)
                return false;
            set.Invoke(null, new object[] { key, value });
            return true;
        }
        catch (Exception ex)
        {
            LootRespawnLog.Warning("SetGamePrefInt(" + prefName + ") failed: " + ex.Message);
            return false;
        }
    }

    private static bool SetGameStatInt(string statName, int value)
    {
        try
        {
            Type statsType = FindType("GameStats");
            Type enumType = FindType("EnumGameStats");
            if (statsType == null || enumType == null)
                return false;
            object key = Enum.Parse(enumType, statName);
            MethodInfo set = statsType.GetMethod("Set", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[] { enumType, typeof(int) }, null);
            if (set == null)
                return false;
            set.Invoke(null, new object[] { key, value });
            return true;
        }
        catch (Exception ex)
        {
            LootRespawnLog.Warning("SetGameStatInt(" + statName + ") failed: " + ex.Message);
            return false;
        }
    }

    internal static Type FindType(string fullName)
    {
        Assembly[] assemblies = AppDomain.CurrentDomain.GetAssemblies();
        for (int i = 0; i < assemblies.Length; i++)
        {
            Type type = assemblies[i].GetType(fullName, false);
            if (type != null)
                return type;
        }
        return Type.GetType(fullName, false);
    }
}

internal static class LootRespawnLog
{
    private const string Prefix = "[LootRespawnDaysOverride] ";

    public static void Out(string message)
    {
        Write("Out", Prefix + message);
    }

    public static void Warning(string message)
    {
        Write("Warning", Prefix + message);
    }

    public static void Error(string message)
    {
        Write("Error", Prefix + message);
    }

    private static void Write(string logMethod, string message)
    {
        try
        {
            Type logType = LootRespawnDaysOverride.FindType("Log");
            if (logType != null)
            {
                MethodInfo method = logType.GetMethod(logMethod, BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic, null, new Type[] { typeof(string) }, null);
                if (method != null)
                {
                    method.Invoke(null, new object[] { message });
                    return;
                }
            }
        }
        catch { }

        try { Console.WriteLine(message); } catch { }
    }
}
