namespace PrivateServer.Endpoints;

public static class CdnProxyEndpoints
{
    public static IEndpointRouteBuilder MapCdnProxyEndpoints(
        this IEndpointRouteBuilder app,
        string cacheRoot,
        string masterDataPath)
    {
        string fullCacheRoot = Path.GetFullPath(cacheRoot);
        string fullMasterDataPath = Path.GetFullPath(masterDataPath);

        app.MapGet("/cdn/production-private/local/master_data.bin", async (HttpResponse resp, CancellationToken ct) =>
        {
            if (!File.Exists(fullMasterDataPath))
            {
                return Results.NotFound();
            }

            byte[] bytes = await File.ReadAllBytesAsync(fullMasterDataPath, ct);
            return CdnBytesResult(resp, bytes, "master_data.bin");
        });

        app.MapGet("/cdn/production-private/local/scenes/{sceneId}.bin", async (string sceneId, CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(sceneId) ||
                sceneId.Contains("..", StringComparison.Ordinal) ||
                sceneId.IndexOfAny(new[] { '/', '\\' }) >= 0)
            {
                return Results.BadRequest("Invalid sceneId.");
            }

            string scenePath = Path.Combine(fullCacheRoot, "episode_scenes", $"{sceneId}.bin");
            if (!File.Exists(scenePath))
            {
                return Results.NotFound();
            }

            byte[] bytes = await File.ReadAllBytesAsync(scenePath, ct);
            return Results.Bytes(bytes, "application/octet-stream");
        });

        app.MapGet("/cdn/production-private/local/empty_scene/{sceneId:long}.bin", (long sceneId) =>
        {
            string configJson = System.Text.Json.JsonSerializer.Serialize(new
            {
                Phrase = new
                {
                    SpeakerName = "Private Server",
                    Text = $"Offline / uncached scene (ID {sceneId}). Connect online once or press Skip to continue.",
                },
            });
            var singleFrame = new object?[]
            {
                new object?[] { 1, sceneId, null, null, configJson },
            };
            byte[] payload = MessagePack.MessagePackSerializer.Serialize(
                singleFrame,
                MessagePack.MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance));
            return Results.Bytes(payload, "application/octet-stream");
        });

        app.MapGet("/cdn/{**path}", async (
            string path,
            HttpRequest req,
            HttpResponse resp,
            IHttpClientFactory httpClientFactory,
            CancellationToken ct) =>
        {
            if (!TryResolveCachePath(fullCacheRoot, path, out string localPath, out string normalizedUrlPath))
            {
                return Results.BadRequest("Invalid CDN path.");
            }

            if (File.Exists(localPath))
            {
                byte[] cachedBytes = await File.ReadAllBytesAsync(localPath, ct);
                if (IsValidBundleOrAsset(cachedBytes, normalizedUrlPath))
                {
                    return CdnBytesResult(resp, cachedBytes, normalizedUrlPath);
                }
            }

            string upstreamUrl = $"https://yeuv.rwmoju.com/{normalizedUrlPath}{req.QueryString}";
            HttpClient client = httpClientFactory.CreateClient("CdnUpstream");
            HttpResponseMessage upstreamResp;
            try
            {
                upstreamResp = await client.GetAsync(upstreamUrl, ct);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
            {
                return Results.StatusCode(StatusCodes.Status502BadGateway);
            }

            using (upstreamResp)
            {
                if (!upstreamResp.IsSuccessStatusCode)
                {
                    return Results.StatusCode((int)upstreamResp.StatusCode);
                }

                byte[] bytes = await upstreamResp.Content.ReadAsByteArrayAsync(ct);
                long? expectedLen = upstreamResp.Content.Headers.ContentLength;
                if ((expectedLen is long len && bytes.Length != len) || !IsValidBundleOrAsset(bytes, normalizedUrlPath))
                {
                    return Results.StatusCode(StatusCodes.Status502BadGateway);
                }

                string? dir = Path.GetDirectoryName(localPath);
                if (!string.IsNullOrEmpty(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string tempPath = localPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                await File.WriteAllBytesAsync(tempPath, bytes, ct);
                File.Move(tempPath, localPath, overwrite: true);

                return CdnBytesResult(resp, bytes, normalizedUrlPath);
            }
        });

        return app;
    }

    private static IResult CdnBytesResult(HttpResponse resp, byte[] bytes, string path)
    {
        if (bytes.Length >= 2 && bytes[0] == 0x1F && bytes[1] == 0x8B)
        {
            resp.Headers.ContentEncoding = "gzip";
        }

        string contentType = path.Contains(".json", StringComparison.OrdinalIgnoreCase)
            ? "application/json"
            : "application/octet-stream";
        return Results.Bytes(bytes, contentType);
    }

    private static bool IsValidBundleOrAsset(byte[] bytes, string path)
    {
        if (bytes.Length == 0)
        {
            return false;
        }

        if (!path.EndsWith(".bundle", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        // Verify UnityFS header declared size (big-endian uint64 after format + 2 null-terminated strings)
        if (bytes.Length >= 20 &&
            bytes[0] == (byte)'U' && bytes[1] == (byte)'n' && bytes[2] == (byte)'i' &&
            bytes[3] == (byte)'t' && bytes[4] == (byte)'y' && bytes[5] == (byte)'F' &&
            bytes[6] == (byte)'S' && bytes[7] == 0)
        {
            int idx = 12;
            while (idx < bytes.Length && bytes[idx] != 0) idx++;
            idx++;
            while (idx < bytes.Length && bytes[idx] != 0) idx++;
            idx++;
            if (idx + 8 > bytes.Length)
            {
                return false;
            }
            ulong declaredSize = System.Buffers.Binary.BinaryPrimitives.ReadUInt64BigEndian(bytes.AsSpan(idx, 8));
            return (ulong)bytes.Length == declaredSize;
        }

        return true;
    }

    private static bool TryResolveCachePath(
        string fullCacheRoot,
        string rawPath,
        out string localPath,
        out string normalizedUrlPath)
    {
        localPath = string.Empty;
        normalizedUrlPath = string.Empty;

        if (string.IsNullOrWhiteSpace(rawPath))
        {
            return false;
        }

        string[] segments = rawPath.Split(new[] { '/', '\\' }, StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
        {
            return false;
        }

        foreach (string seg in segments)
        {
            if (seg == "." || seg == ".." || seg.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            {
                return false;
            }
        }

        string combined = Path.GetFullPath(Path.Combine(new[] { fullCacheRoot }.Concat(segments).ToArray()));
        string rootWithSep = fullCacheRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            + Path.DirectorySeparatorChar;

        if (!combined.StartsWith(rootWithSep, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        localPath = combined;
        normalizedUrlPath = string.Join('/', segments);
        return true;
    }
}
