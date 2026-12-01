using System.Collections;
using System.IO.Compression;
using MessagePack;
using MessagePack.Resolvers;

namespace PrivateServer.State;

/// <summary>
/// Scans the official client's BestHTTP LocalCache/Content folder on startup and
/// imports cached episode `.bin` scripts (and `master_data.bin` if missing).
/// </summary>
public static class BestHttpCacheSync
{
    private static readonly MessagePackSerializerOptions MsgPackOptions =
        MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance);

    public sealed record SyncSummary(int ScenesImported, int ScenesSkipped, bool MasterDataImported);

    public static string? GetDefaultBestHttpContentDir()
    {
        string localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            return null;
        }

        DirectoryInfo? parent = Directory.GetParent(localAppData);
        if (parent is null)
        {
            return null;
        }

        return Path.Combine(
            parent.FullName,
            "LocalLow",
            "KMS",
            "マブラヴ・ガールズガーデン",
            "com.Tivadar.Best.HTTP.v3",
            "LocalCache",
            "Content");
    }

    public static SyncSummary Sync(
        string? bestHttpContentDir,
        string episodeScenesDir,
        string? masterDataDestPath,
        ILogger? logger = null)
    {
        if (string.IsNullOrWhiteSpace(bestHttpContentDir) || !Directory.Exists(bestHttpContentDir))
        {
            return new SyncSummary(0, 0, false);
        }

        int imported = 0;
        int skipped = 0;
        bool needsMaster = !string.IsNullOrWhiteSpace(masterDataDestPath) && !File.Exists(masterDataDestPath);
        string? newestMasterCandidate = null;
        DateTime newestMasterTime = DateTime.MinValue;

        foreach (string cacheFile in Directory.EnumerateFiles(bestHttpContentDir, "content.cache", SearchOption.AllDirectories))
        {
            byte[] raw;
            try
            {
                raw = File.ReadAllBytes(cacheFile);
            }
            catch (IOException)
            {
                continue;
            }

            long? sceneId = TryExtractSceneId(raw);
            if (sceneId.HasValue)
            {
                Directory.CreateDirectory(episodeScenesDir);
                string dest = Path.Combine(episodeScenesDir, $"{sceneId.Value}.bin");
                if (File.Exists(dest))
                {
                    skipped++;
                    continue;
                }

                WriteAtomic(dest, raw);
                imported++;
                continue;
            }

            if (needsMaster && IsGzippedMasterData(raw))
            {
                DateTime mtime = File.GetLastWriteTimeUtc(cacheFile);
                if (mtime >= newestMasterTime)
                {
                    newestMasterTime = mtime;
                    newestMasterCandidate = cacheFile;
                }
            }
        }

        bool masterImported = false;
        if (needsMaster && newestMasterCandidate is not null && masterDataDestPath is not null)
        {
            string? masterDir = Path.GetDirectoryName(masterDataDestPath);
            if (!string.IsNullOrEmpty(masterDir))
            {
                Directory.CreateDirectory(masterDir);
            }

            WriteAtomic(masterDataDestPath, File.ReadAllBytes(newestMasterCandidate));
            masterImported = true;
        }

        if (imported > 0 || masterImported)
        {
            logger?.LogInformation(
                "[BestHttpCacheSync] Imported {ScenesImported} episode scene(s) (skipped {ScenesSkipped} existing), master_data.bin imported={MasterImported}",
                imported,
                skipped,
                masterImported);
        }

        return new SyncSummary(imported, skipped, masterImported);
    }

    public static long? TryExtractSceneId(byte[] raw)
    {
        if (raw.Length == 0)
        {
            return null;
        }

        object? decoded;
        try
        {
            decoded = MessagePackSerializer.Deserialize<object?>(raw, MsgPackOptions);
        }
        catch
        {
            return null;
        }

        if (decoded is not IList outer || outer.Count == 0 || outer.Count == 2)
        {
            return null;
        }

        if (outer[0] is not IList first || first.Count < 5)
        {
            return null;
        }

        if (!TryAsInt64(first[0], out long frameNo) || frameNo < 1)
        {
            return null;
        }

        if (!TryAsInt64(first[1], out long sceneId) || sceneId < 10_000_000)
        {
            return null;
        }

        if (first[4] is not string cfg || !cfg.AsSpan().TrimStart().StartsWith("{"))
        {
            return null;
        }

        return sceneId;
    }

    public static bool IsGzippedMasterData(byte[] raw)
    {
        if (raw.Length < 1_000 || raw[0] != 0x1F || raw[1] != 0x8B)
        {
            return false;
        }

        try
        {
            using var input = new MemoryStream(raw);
            using var gz = new GZipStream(input, CompressionMode.Decompress);
            using var output = new MemoryStream();
            gz.CopyTo(output);
            byte[] decompressed = output.ToArray();
            if (decompressed.Length < 500_000)
            {
                return false;
            }

            object? decoded = MessagePackSerializer.Deserialize<object?>(
                decompressed,
                MsgPackOptions);
            return decoded is IList outer && outer.Count >= 2;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryAsInt64(object? value, out long result)
    {
        switch (value)
        {
            case sbyte v:
                result = v;
                return true;
            case byte v:
                result = v;
                return true;
            case short v:
                result = v;
                return true;
            case ushort v:
                result = v;
                return true;
            case int v:
                result = v;
                return true;
            case uint v:
                result = v;
                return true;
            case long v:
                result = v;
                return true;
            default:
                result = 0;
                return false;
        }
    }

    private static void WriteAtomic(string destPath, byte[] bytes)
    {
        string tmpPath = destPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        File.WriteAllBytes(tmpPath, bytes);
        File.Move(tmpPath, destPath, overwrite: false);
    }
}
