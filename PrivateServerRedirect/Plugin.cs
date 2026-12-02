using System;
using System.Reflection;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;

namespace PrivateServerRedirect;

[BepInPlugin(PluginGuid, PluginName, PluginVersion)]
public sealed class Plugin : BasePlugin
{
    public const string PluginGuid = "local.mlgg.privateserver.redirect";
    public const string PluginName = "PrivateServerRedirect";
    public const string PluginVersion = "1.0.0";

    private const string PrivateServerFlag = "--private-server";
    private const string LocalApiOrigin = "http://127.0.0.1:5055";
    private const string LocalWsOrigin = "ws://127.0.0.1:5055";
    private const string LocalCdnOrigin = "http://127.0.0.1:5055/cdn";

    internal static ManualLogSource? PluginLog;

    public override void Load()
    {
        PluginLog = Log;

        string[] args = Environment.GetCommandLineArgs();
        bool enabled = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (string.Equals(args[i], PrivateServerFlag, StringComparison.OrdinalIgnoreCase))
            {
                enabled = true;
                break;
            }
        }

        if (!enabled)
        {
            Log.LogInfo($"{PluginName}: '{PrivateServerFlag}' flag not present; skipping all patches (live mode).");
            return;
        }

        Log.LogInfo($"{PluginName}: '{PrivateServerFlag}' detected; installing HTTP redirect patches -> {LocalApiOrigin}");

        SaveDeviceUniqueIdentifier();

        var harmony = new Harmony(PluginGuid);
        int patchedCount = 0;

        patchedCount += PatchApiClient(harmony);
        patchedCount += PatchBestHttpRequest(harmony);
        patchedCount += PatchUnityWebRequest(harmony);

        Log.LogInfo($"{PluginName}: Applied {patchedCount} Harmony patch(es).");
    }

    private void SaveDeviceUniqueIdentifier()
    {
        try
        {
            Type? sysInfoType = FindTypeDirect("UnityEngine.SystemInfo")
                ?? Type.GetType("UnityEngine.SystemInfo, UnityEngine.CoreModule");
            PropertyInfo? prop = sysInfoType?.GetProperty("deviceUniqueIdentifier", BindingFlags.Public | BindingFlags.Static);
            string? deviceId = prop?.GetValue(null) as string;
            if (string.IsNullOrWhiteSpace(deviceId))
            {
                return;
            }

            string cacheDir = System.IO.Path.Combine(BepInEx.Paths.GameRootPath, "cache");
            System.IO.Directory.CreateDirectory(cacheDir);
            string outPath = System.IO.Path.Combine(cacheDir, "device_id.txt");
            System.IO.File.WriteAllText(outPath, deviceId.Trim());
        }
        catch (Exception ex)
        {
            Log.LogWarning($"{PluginName}: Failed to cache deviceUniqueIdentifier: {ex.Message}");
        }
    }

    private static Type? FindTypeDirect(params string[] fullNames)
    {
        foreach (Assembly asm in AppDomain.CurrentDomain.GetAssemblies())
        {
            foreach (string fullName in fullNames)
            {
                Type? t = asm.GetType(fullName, throwOnError: false);
                if (t != null)
                {
                    return t;
                }
            }
        }
        return null;
    }

    private static int PatchApiClient(Harmony harmony)
    {
        Type? apiClientType = FindTypeDirect("Assets.Api.Client.ApiClient");
        if (apiClientType == null)
        {
            PluginLog?.LogWarning("Assets.Api.Client.ApiClient type not found.");
            return 0;
        }

        int count = 0;
        MethodInfo? strArgPrefix = AccessTools.Method(typeof(Plugin), nameof(FirstStringArgPrefix));
        foreach (MethodInfo m in apiClientType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
        {
            if (m.Name is "GetEnvironment" or "SetEnvironment")
            {
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length >= 1 && ps[0].ParameterType == typeof(string))
                {
                    try
                    {
                        harmony.Patch(m, prefix: new HarmonyMethod(strArgPrefix));
                        count++;
                        PluginLog?.LogInfo($"Patched ApiClient.{m.Name}(string)");
                    }
                    catch (Exception ex)
                    {
                        PluginLog?.LogWarning($"Failed to patch ApiClient.{m.Name}: {ex.Message}");
                    }
                }
            }
        }
        return count;
    }

    private static int PatchBestHttpRequest(Harmony harmony)
    {
        Type? httpRequestType = FindTypeDirect("Best.HTTP.HTTPRequest", "BestHTTP.HTTPRequest");
        if (httpRequestType == null)
        {
            PluginLog?.LogWarning("Best.HTTP.HTTPRequest type not found.");
            return 0;
        }

        int count = 0;
        MethodInfo? strArgPrefix = AccessTools.Method(typeof(Plugin), nameof(FirstStringArgPrefix));
        MethodInfo? uriArgPrefix = AccessTools.Method(typeof(Plugin), nameof(FirstUriArgPrefix));

        // Patch static CreateGet / CreatePost / CreatePut / CreateDelete / CreateHead / CreateRequest
        foreach (MethodInfo m in httpRequestType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (m.Name.StartsWith("Create", StringComparison.Ordinal) || m.Name == "set_Uri" || m.Name == "set_CurrentUri")
            {
                ParameterInfo[] ps = m.GetParameters();
                if (ps.Length >= 1 && ps[0].ParameterType == typeof(string))
                {
                    try
                    {
                        harmony.Patch(m, prefix: new HarmonyMethod(strArgPrefix));
                        count++;
                    }
                    catch (Exception ex)
                    {
                        PluginLog?.LogWarning($"Failed to patch HTTPRequest.{m.Name}(string): {ex.Message}");
                    }
                }
                else if (ps.Length >= 1 && ps[0].ParameterType.Name == "Uri")
                {
                    try
                    {
                        harmony.Patch(m, prefix: new HarmonyMethod(uriArgPrefix));
                        count++;
                    }
                    catch (Exception ex)
                    {
                        PluginLog?.LogWarning($"Failed to patch HTTPRequest.{m.Name}(Uri): {ex.Message}");
                    }
                }
            }
        }

        // Patch Send() (all overloads) as a catch-all
        MethodInfo? sendPrefix = AccessTools.Method(typeof(Plugin), nameof(BestHttpSendPrefix));
        foreach (MethodInfo m in httpRequestType.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
        {
            if (m.Name == "Send" && sendPrefix != null)
            {
                try
                {
                    harmony.Patch(m, prefix: new HarmonyMethod(sendPrefix));
                    count++;
                }
                catch (Exception ex)
                {
                    PluginLog?.LogWarning($"Failed to patch HTTPRequest.Send: {ex.Message}");
                }
            }
        }

        return count;
    }

    private static int PatchUnityWebRequest(Harmony harmony)
    {
        Type? uwrType = FindTypeDirect("UnityEngine.Networking.UnityWebRequest");
        if (uwrType == null)
        {
            return 0;
        }

        int count = 0;
        MethodInfo? strArgPrefix = AccessTools.Method(typeof(Plugin), nameof(FirstStringArgPrefix));
        foreach (string mName in new[] { "set_url", "Get", "Post", "Put" })
        {
            foreach (MethodInfo m in uwrType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly))
            {
                if (m.Name == mName)
                {
                    ParameterInfo[] ps = m.GetParameters();
                    if (ps.Length >= 1 && ps[0].ParameterType == typeof(string))
                    {
                        try
                        {
                            harmony.Patch(m, prefix: new HarmonyMethod(strArgPrefix));
                            count++;
                        }
                        catch { }
                    }
                }
            }
        }

        return count;
    }

    private static void FirstStringArgPrefix(ref string __0)
    {
        if (TryRewriteUrl(__0, out string rewritten))
        {
            PluginLog?.LogInfo($"[Redirect] {__0} -> {rewritten}");
            __0 = rewritten;
        }
    }

    private static void FirstUriArgPrefix(ref object __0)
    {
        if (__0 == null)
        {
            return;
        }

        string? currentUrl = __0.ToString();
        if (TryRewriteUrl(currentUrl, out string rewritten))
        {
            object? newUri = Activator.CreateInstance(__0.GetType(), rewritten);
            if (newUri != null)
            {
                PluginLog?.LogInfo($"[RedirectUri] {currentUrl} -> {rewritten}");
                __0 = newUri;
            }
        }
    }

    private static void BestHttpSendPrefix(object __instance)
    {
        if (__instance == null)
        {
            return;
        }

        try
        {
            Type t = __instance.GetType();
            foreach (string propName in new[] { "Uri", "CurrentUri" })
            {
                PropertyInfo? uriProp = t.GetProperty(propName, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
                object? uriObj = uriProp?.GetValue(__instance);
                if (uriObj == null)
                {
                    continue;
                }

                string? currentUrl = uriObj.ToString();
                if (TryRewriteUrl(currentUrl, out string rewritten))
                {
                    object? newUri = Activator.CreateInstance(uriObj.GetType(), rewritten);
                    if (newUri != null && uriProp!.CanWrite)
                    {
                        uriProp.SetValue(__instance, newUri);
                        PluginLog?.LogInfo($"[RedirectSend:{propName}] {currentUrl} -> {rewritten}");
                    }
                }
            }
        }
        catch (Exception ex)
        {
            PluginLog?.LogError($"BestHttpSendPrefix failed: {ex}");
        }
    }

    public static bool TryRewriteUrl(string? url, out string rewritten)
    {
        rewritten = string.Empty;
        if (string.IsNullOrEmpty(url))
        {
            return false;
        }

        if (TryReplaceHostPrefix(url, "https://www.liminalprotocol.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://www.liminalprotocol.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "https://liminalprotocol.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://liminalprotocol.com", LocalApiOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "wss://www.liminalprotocol.com", LocalWsOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "ws://www.liminalprotocol.com", LocalWsOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "wss://liminalprotocol.com", LocalWsOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "ws://liminalprotocol.com", LocalWsOrigin, out rewritten))
        {
            return true;
        }

        if (TryReplaceHostPrefix(url, "https://yeuv.rwmoju.com", LocalCdnOrigin, out rewritten) ||
            TryReplaceHostPrefix(url, "http://yeuv.rwmoju.com", LocalCdnOrigin, out rewritten))
        {
            return true;
        }

        return false;
    }

    private static bool TryReplaceHostPrefix(string url, string sourceOrigin, string targetOrigin, out string rewritten)
    {
        if (url.StartsWith(sourceOrigin, StringComparison.OrdinalIgnoreCase))
        {
            int nextIndex = sourceOrigin.Length;
            if (url.Length == nextIndex || url[nextIndex] is '/' or '?' or '#' or ':')
            {
                rewritten = targetOrigin + url[nextIndex..];
                return true;
            }
        }

        rewritten = string.Empty;
        return false;
    }
}
