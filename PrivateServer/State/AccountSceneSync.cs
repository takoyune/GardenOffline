using System.Collections;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using MessagePack;
using MessagePack.Resolvers;
using Microsoft.Win32;
using PrivateServer.Codec;

namespace PrivateServer.State;

/// <summary>
/// Opt-in account scene downloader: with explicit user permission, reads the local
/// Windows Registry session token, fetches any episode `.bin` files owned by the
/// user's own account that are not yet cached, and copies any scenes missing from
/// GardenSandbox-Scenes into `scenes_to_upload/` for easy community PRs.
/// </summary>
public static class AccountSceneSync
{
    public const string RegistrySubKey = @"Software\KMS\マブラヴ・ガールズガーデン";
    public const string RegistryTokenValue = "PREF_USER_TOKEN_ACCESS_h780288693";
    public const string DefaultBackendUrl = "https://www.liminalprotocol.com";
    public const string DefaultPrivateCdnUrl = "https://yeuv.rwmoju.com/production-private/";
    public const string DefaultCommunityScenesUrl = "https://raw.githubusercontent.com/takoyune/GardenSandbox-Scenes/main/scenes/";
    public const string DefaultClientVersion = "1.0.76";
    public const string DefaultClientKey = "8IfMKXWYcL2fzZrDAZRy/A==";

    private static readonly MessagePackSerializerOptions MsgPackOpts =
        MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance);

    public sealed record SyncReport(
        bool Consented,
        int TotalScenes,
        int AlreadyCached,
        int Downloaded,
        int Unavailable,
        int ExportedForUpload);

    public static bool PromptForConsent(TextReader input, TextWriter output)
    {
        output.WriteLine("=== GardenSandbox Account Scene Downloader ===");
        output.WriteLine("This tool can read your local game session token from the Windows Registry");
        output.WriteLine(@"  (HKCU\Software\KMS\マブラヴ・ガールズガーデン)");
        output.WriteLine("and use it ONLY on this PC to download episode .bin files that YOUR account");
        output.WriteLine("has already unlocked from liminalprotocol.com into cache\\episode_scenes\\.");
        output.WriteLine("Your token is NEVER saved to files, logged, or uploaded anywhere.");
        output.Write("Do you give permission to read your local game session token? [y/N]: ");
        string? answer = input.ReadLine()?.Trim();
        return string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) ||
               string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase);
    }

    [SupportedOSPlatform("windows")]
    public static string? ReadErolabsAccessTokenFromRegistry()
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using RegistryKey? key = Registry.CurrentUser.OpenSubKey(RegistrySubKey);
        object? raw = key?.GetValue(RegistryTokenValue);
        return DecodeRegistryString(raw);
    }

    public static string? DecodeRegistryString(object? raw)
    {
        string? text = raw switch
        {
            byte[] bytes => Encoding.UTF8.GetString(bytes).TrimEnd('\0'),
            string s => s.TrimEnd('\0'),
            _ => null,
        };
        text = text?.Trim();
        return string.IsNullOrEmpty(text) ? null : text;
    }

    public static List<long> ExtractSceneMasterIds(IReadOnlyList<object?> masterObjects)
    {
        var ids = new HashSet<long>();
        foreach (object? entry in masterObjects)
        {
            if (entry is not IList pair || pair.Count < 2)
            {
                continue;
            }

            if (Convert.ToInt32(pair[0]) != 13)
            {
                continue;
            }

            if (pair[1] is IList row && row.Count > 0 && row[0] is not null)
            {
                long sid = Convert.ToInt64(row[0]);
                if (sid > 0)
                {
                    ids.Add(sid);
                }
            }
        }

        return ids.OrderBy(x => x).ToList();
    }

    public static async Task<SyncReport> RunAsync(
        string masterDataPath,
        string scenesCacheDir,
        string scenesToUploadDir,
        Func<string?> tokenProvider,
        HttpMessageHandler? handler = null,
        bool autoConsent = false,
        TextReader? input = null,
        TextWriter? output = null,
        string backendUrl = DefaultBackendUrl,
        string privateCdnUrl = DefaultPrivateCdnUrl,
        string? communityScenesUrl = DefaultCommunityScenesUrl,
        CancellationToken ct = default)
    {
        input ??= Console.In;
        output ??= Console.Out;

        if (!autoConsent && !PromptForConsent(input, output))
        {
            output.WriteLine("Cancelled. Local game token was not read.");
            return new SyncReport(false, 0, 0, 0, 0, 0);
        }

        if (!File.Exists(masterDataPath))
        {
            output.WriteLine($"[ERROR] master_data.bin not found at: {masterDataPath}");
            output.WriteLine("Run Play_GardenSandbox.bat or launch the official game once first.");
            return new SyncReport(true, 0, 0, 0, 0, 0);
        }

        string? accessToken = tokenProvider();
        if (string.IsNullOrWhiteSpace(accessToken))
        {
            output.WriteLine("[ERROR] Could not find an active EROLABS session token in Windows Registry.");
            output.WriteLine("Please log into the official game client once, then try again.");
            return new SyncReport(true, 0, 0, 0, 0, 0);
        }

        MasterDataPackage masterPkg = ApiEnvelope.DecodeMasterDataFile(masterDataPath);
        List<long> allSceneIds = ExtractSceneMasterIds(masterPkg.Objects);
        Directory.CreateDirectory(scenesCacheDir);

        List<long> missingLocally = allSceneIds
            .Where(id => !File.Exists(Path.Combine(scenesCacheDir, $"{id}.bin")))
            .ToList();
        int alreadyCached = allSceneIds.Count - missingLocally.Count;

        output.WriteLine($"SceneMaster total: {allSceneIds.Count}, already cached: {alreadyCached}, to check: {missingLocally.Count}");
        if (missingLocally.Count == 0)
        {
            return new SyncReport(true, allSceneIds.Count, alreadyCached, 0, 0, 0);
        }

        using var http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        http.Timeout = TimeSpan.FromSeconds(20);

        string authBearer;
        long defaultWorldId;
        try
        {
            string deviceId = ResolveDeviceId(scenesCacheDir);
            (authBearer, defaultWorldId) = await AuthenticateAccountAsync(http, backendUrl.TrimEnd('/'), accessToken, deviceId, ct);
        }
        catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException || ex is InvalidOperationException)
        {
            output.WriteLine($"[ERROR] Could not connect/authenticate with {backendUrl}: {ex.Message}");
            return new SyncReport(true, allSceneIds.Count, alreadyCached, 0, 0, 0);
        }

        List<(long WorldId, string WorldName)> worlds = await GetAccountWorldsAsync(http, backendUrl.TrimEnd('/'), authBearer, defaultWorldId, ct);
        output.WriteLine($"Authenticated! Found {worlds.Count} world(s) on this account: {string.Join(", ", worlds.Select(w => w.WorldName))}");

        int downloaded = 0;
        int exported = 0;
        var remainingScenes = new List<long>(missingLocally);

        foreach ((long worldId, string worldName) in worlds)
        {
            if (remainingScenes.Count == 0)
            {
                break;
            }

            string? bearerToken = await TryLoginWorldAsync(http, backendUrl.TrimEnd('/'), authBearer, worldId, ct);
            if (string.IsNullOrWhiteSpace(bearerToken))
            {
                continue;
            }

            output.WriteLine($"Checking {worldName} (id={worldId}) for {remainingScenes.Count} missing scene(s)...");
            var stillMissing = new List<long>(remainingScenes.Count);
            int worldDownloaded = 0;
            int worldUnavailable = 0;

            for (int i = 0; i < remainingScenes.Count; i++)
            {
                long sceneId = remainingScenes[i];
                bool gotScene = false;
                string? relPath = await TryGetSceneDataSourceAsync(http, backendUrl.TrimEnd('/'), bearerToken, sceneId, ct);
                if (!string.IsNullOrWhiteSpace(relPath))
                {
                    string cdnUrl = relPath.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                        ? relPath
                        : privateCdnUrl.TrimEnd('/') + "/" + relPath.TrimStart('/');

                    using HttpResponseMessage binResp = await http.GetAsync(cdnUrl, ct);
                    if (binResp.IsSuccessStatusCode)
                    {
                        byte[] bytes = await binResp.Content.ReadAsByteArrayAsync(ct);
                        if (bytes.Length > 0)
                        {
                            string destPath = Path.Combine(scenesCacheDir, $"{sceneId}.bin");
                            string tmpPath = destPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                            await File.WriteAllBytesAsync(tmpPath, bytes, ct);
                            File.Move(tmpPath, destPath, overwrite: true);
                            downloaded++;
                            worldDownloaded++;
                            gotScene = true;

                            bool exportedNew = false;
                            if (!string.IsNullOrWhiteSpace(communityScenesUrl))
                            {
                                string checkUrl = communityScenesUrl.TrimEnd('/') + "/" + sceneId + ".bin";
                                try
                                {
                                    using var headReq = new HttpRequestMessage(HttpMethod.Head, checkUrl);
                                    using HttpResponseMessage headResp = await http.SendAsync(headReq, ct);
                                    if (headResp.StatusCode == HttpStatusCode.NotFound)
                                    {
                                        Directory.CreateDirectory(scenesToUploadDir);
                                        await File.WriteAllBytesAsync(Path.Combine(scenesToUploadDir, $"{sceneId}.bin"), bytes, ct);
                                        exported++;
                                        exportedNew = true;
                                    }
                                }
                                catch
                                {
                                    // Non-fatal if offline/rate-limited while checking community repo
                                }
                            }

                            string uploadTag = exportedNew ? " [NEW for GardenSandbox-Scenes]" : "";
                            output.WriteLine($"  [+] [{i + 1}/{remainingScenes.Count}] Downloaded {sceneId}.bin ({Math.Max(1, bytes.Length / 1024)} KB){uploadTag}");
                        }
                    }
                }

                if (!gotScene)
                {
                    worldUnavailable++;
                    stillMissing.Add(sceneId);
                }

                if (i == 0 || (i + 1) % 25 == 0 || i + 1 == remainingScenes.Count)
                {
                    output.WriteLine($"  [...] {worldName}: checked {i + 1}/{remainingScenes.Count} | downloaded={worldDownloaded}, unavailable={worldUnavailable}");
                }
            }

            remainingScenes = stillMissing;
        }

        int unavailable = remainingScenes.Count;
        output.WriteLine($"Done! Downloaded {downloaded} new scene(s) into {scenesCacheDir} (unavailable across checked worlds: {unavailable}).");
        if (exported > 0)
        {
            output.WriteLine($"Copied {exported} scene(s) missing from GardenSandbox-Scenes into: {scenesToUploadDir}");
            output.WriteLine("You can upload those .bin files via a Pull Request to https://github.com/takoyune/GardenSandbox-Scenes !");
        }

        return new SyncReport(true, allSceneIds.Count, alreadyCached, downloaded, unavailable, exported);
    }

    private static async Task<(string AuthBearer, long DefaultWorldId)> AuthenticateAccountAsync(
        HttpClient http,
        string backendUrl,
        string accessToken,
        string deviceId,
        CancellationToken ct)
    {
        byte[] authBody = MessagePackSerializer.Serialize(new object?[] { accessToken, deviceId }, MsgPackOpts);
        using var authReq = BuildApiRequest(HttpMethod.Post, $"{backendUrl}/api/Account/erolabs/auth", authBody, bearer: null);
        using HttpResponseMessage authResp = await http.SendAsync(authReq, ct);
        byte[] authRespBytes = await authResp.Content.ReadAsByteArrayAsync(ct);
        if (!authResp.IsSuccessStatusCode)
        {
            string errDetail = TryFormatEnvelopeError(authRespBytes) ?? $"HTTP {(int)authResp.StatusCode}";
            string hint = authResp.StatusCode == HttpStatusCode.BadRequest
                ? " If cache\\device_id.txt does not exist yet, launch Play_GardenSandbox.bat once first (so GardenSandbox records your Unity device ID) and try again."
                : string.Empty;
            throw new InvalidOperationException($"EROLABS auth failed ({(int)authResp.StatusCode}): {errDetail}.{hint}");
        }

        ApiResponse<object?[]> authEnv = ApiEnvelope.Decode<object?[]>(authRespBytes);
        object?[] authResult = authEnv.Result ?? throw new InvalidOperationException("Empty EROLABS auth result.");
        object?[] accountToken = authResult[0] as object?[] ?? throw new InvalidOperationException("Missing accountToken.");
        string authBearer = accountToken[1]?.ToString() ?? throw new InvalidOperationException("Missing auth bearer token.");
        long worldId = authResult.Length > 3 && authResult[3] is not null ? Convert.ToInt64(authResult[3]) : 2L;
        return (authBearer, worldId);
    }

    private static async Task<List<(long WorldId, string WorldName)>> GetAccountWorldsAsync(
        HttpClient http,
        string backendUrl,
        string authBearer,
        long defaultWorldId,
        CancellationToken ct)
    {
        var worlds = new List<(long WorldId, string WorldName)>();
        var seen = new HashSet<long>();
        try
        {
            using var req = BuildApiRequest(HttpMethod.Get, $"{backendUrl}/api/worlds", body: null, bearer: authBearer);
            using HttpResponseMessage resp = await http.SendAsync(req, ct);
            if (resp.IsSuccessStatusCode)
            {
                ApiResponse<object?[]> env = ApiEnvelope.Decode<object?[]>(await resp.Content.ReadAsByteArrayAsync(ct));
                if (env.Result is { Length: > 0 } && env.Result[0] is object?[] groups)
                {
                    foreach (object? rawGroup in groups)
                    {
                        if (rawGroup is not object?[] grp || grp.Length < 5 || grp[4] is not object?[] entries)
                        {
                            continue;
                        }
                        bool isMyWorlds = grp[0] is not null && Convert.ToInt64(grp[0]) == 0;
                        if (!isMyWorlds)
                        {
                            continue;
                        }
                        foreach (object? rawEntry in entries)
                        {
                            if (rawEntry is object?[] entry && entry.Length >= 4 && entry[2] is not null)
                            {
                                long wid = Convert.ToInt64(entry[2]);
                                string wname = entry[3]?.ToString() ?? $"World {wid}";
                                if (seen.Add(wid))
                                {
                                    worlds.Add((wid, wname));
                                }
                            }
                        }
                    }
                }
            }
        }
        catch
        {
        }

        if (worlds.Count == 0)
        {
            worlds.Add((defaultWorldId, $"World {defaultWorldId}"));
        }
        return worlds;
    }

    private static async Task<string?> TryLoginWorldAsync(
        HttpClient http,
        string backendUrl,
        string authBearer,
        long worldId,
        CancellationToken ct)
    {
        try
        {
            using var loginReq = BuildApiRequest(HttpMethod.Post, $"{backendUrl}/api/worlds/{worldId}/login", Array.Empty<byte>(), authBearer);
            using HttpResponseMessage loginResp = await http.SendAsync(loginReq, ct);
            if (!loginResp.IsSuccessStatusCode)
            {
                return null;
            }

            ApiResponse<object?[]> loginEnv = ApiEnvelope.Decode<object?[]>(await loginResp.Content.ReadAsByteArrayAsync(ct));
            object?[]? sessionToken = loginEnv.Result;
            return sessionToken is { Length: > 1 } ? sessionToken[1]?.ToString() : null;
        }
        catch
        {
            return null;
        }
    }

    private static async Task<string?> TryGetSceneDataSourceAsync(
        HttpClient http,
        string backendUrl,
        string bearerToken,
        long sceneId,
        CancellationToken ct)
    {
        using var req = BuildApiRequest(
            HttpMethod.Get,
            $"{backendUrl}/api/episode/scenes/{sceneId}/dataSource",
            body: null,
            bearer: bearerToken);
        using HttpResponseMessage resp = await http.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
        {
            return null;
        }

        ApiResponse<object?[]> env = ApiEnvelope.Decode<object?[]>(await resp.Content.ReadAsByteArrayAsync(ct));
        return env.Result is { Length: > 0 } ? env.Result[0]?.ToString() : null;
    }

    public static string ResolveDeviceId(string scenesCacheDir)
    {
        string? envVar = Environment.GetEnvironmentVariable("MLGG_DEVICE_ID")?.Trim();
        if (!string.IsNullOrEmpty(envVar))
        {
            return envVar;
        }

        string? cacheDir = Path.GetDirectoryName(Path.GetFullPath(scenesCacheDir));
        if (!string.IsNullOrEmpty(cacheDir))
        {
            string cachedDeviceFile = Path.Combine(cacheDir, "device_id.txt");
            if (File.Exists(cachedDeviceFile))
            {
                string fileVal = File.ReadAllText(cachedDeviceFile).Trim();
                if (!string.IsNullOrEmpty(fileVal))
                {
                    return fileVal;
                }
            }
        }

        DirectoryInfo? dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        for (int i = 0; i < 4 && dir is not null; i++, dir = dir.Parent)
        {
            string dotEnv = Path.Combine(dir.FullName, ".env");
            if (!File.Exists(dotEnv))
            {
                continue;
            }

            foreach (string line in File.ReadLines(dotEnv))
            {
                if (line.StartsWith("MLGG_DEVICE_ID=", StringComparison.Ordinal))
                {
                    string val = line["MLGG_DEVICE_ID=".Length..].Trim();
                    if (!string.IsNullOrEmpty(val))
                    {
                        return val;
                    }
                }
            }
        }

        return Convert.ToHexString(
            SHA1.HashData(Encoding.UTF8.GetBytes(Environment.MachineName)))
            .ToLowerInvariant();
    }

    private static HttpRequestMessage BuildApiRequest(HttpMethod method, string url, byte[]? body, string? bearer)
    {
        var req = new HttpRequestMessage(method, url);
        req.Headers.TryAddWithoutValidation("Accept", "application/vnd.msgpack");
        req.Headers.TryAddWithoutValidation("X-Request-Id", Guid.NewGuid().ToString());
        req.Headers.TryAddWithoutValidation("X-Platform", "erolabs");
        req.Headers.TryAddWithoutValidation("X-Device", "client");
        req.Headers.TryAddWithoutValidation("X-Rating", "adult");
        req.Headers.TryAddWithoutValidation("x-client-version", DefaultClientVersion);
        req.Headers.TryAddWithoutValidation("X-Client-Key", DefaultClientKey);
        req.Headers.TryAddWithoutValidation("X-Language", "en");
        if (!string.IsNullOrWhiteSpace(bearer))
        {
            req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        }

        if (body is not null)
        {
            req.Content = new ByteArrayContent(body);
            req.Content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.msgpack");
        }

        return req;
    }

    private static string? TryFormatEnvelopeError(byte[] bytes)
    {
        if (bytes.Length == 0)
        {
            return null;
        }

        try
        {
            ApiResponse<object?> env = ApiEnvelope.Decode<object?>(bytes);
            if (env.Errors is { Length: > 0 })
            {
                return string.Join("; ", env.Errors.Select(e =>
                    e is object?[] arr ? string.Join(": ", arr.Select(x => x?.ToString())) : e?.ToString()));
            }
        }
        catch
        {
        }

        return Encoding.UTF8.GetString(bytes);
    }
}
