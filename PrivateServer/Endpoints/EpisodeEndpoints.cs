using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

public static class EpisodeEndpoints
{
    public static IEndpointRouteBuilder MapEpisodeEndpoints(
        this IEndpointRouteBuilder app,
        string cacheRoot)
    {
        string scenesCacheDir = Path.Combine(Path.GetFullPath(cacheRoot), "episode_scenes");

        app.MapPost("/api/episodes/read", async (HttpRequest req, SaveStore saveStore, CancellationToken ct) =>
        {
            using var ms = new MemoryStream();
            await req.Body.CopyToAsync(ms, ct);
            byte[] body = ms.ToArray();

            if (body.Length == 0)
            {
                return Results.BadRequest("Empty episode read payload.");
            }

            object?[] payload = MessagePack.MessagePackSerializer.Deserialize<object?[]>(
                body,
                MessagePack.MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance));
            if (payload is null || payload.Length < 2 || payload[1] is null)
            {
                return Results.BadRequest("Expected [isSequenceUpdate, episodeId, locationId].");
            }

            long episodeId = Convert.ToInt64(payload[1]);
            long? locationId = payload.Length > 2 && payload[2] is not null
                ? Convert.ToInt64(payload[2])
                : null;

            saveStore.MarkEpisodeRead(episodeId, locationId);
            return MsgPackResults.Ok(new object[] { true });
        });

        app.MapPost("/api/episodes/{episodeId:long}/read", (long episodeId, SaveStore saveStore) =>
        {
            saveStore.MarkEpisodeRead(episodeId);
            return MsgPackResults.Ok(new object[] { true });
        });

        app.MapGet("/api/episode/scenes/{sceneId}/dataSource", async (
            string sceneId,
            IConfiguration config,
            IHttpClientFactory httpClientFactory,
            CancellationToken ct) =>
        {
            if (string.IsNullOrWhiteSpace(sceneId) ||
                sceneId.Contains("..", StringComparison.Ordinal) ||
                sceneId.IndexOfAny(new[] { '/', '\\' }) >= 0)
            {
                return Results.BadRequest("Invalid sceneId.");
            }

            string cachedBinPath = Path.Combine(scenesCacheDir, $"{sceneId}.bin");
            if (File.Exists(cachedBinPath))
            {
                return MsgPackResults.Ok(new object[] { $"local/scenes/{sceneId}.bin" });
            }

            string cachedPath = Path.Combine(scenesCacheDir, $"{sceneId}.json");
            if (File.Exists(cachedPath))
            {
                string cachedJson = await File.ReadAllTextAsync(cachedPath, ct);
                return MsgPackResults.Ok(new object[] { cachedJson });
            }

            string? communityBaseUrl = config["PrivateServer:CommunityScenesBaseUrl"];
            if (!string.IsNullOrWhiteSpace(communityBaseUrl))
            {
                string communityUrl = communityBaseUrl.TrimEnd('/') + "/" + Uri.EscapeDataString(sceneId) + ".bin";
                try
                {
                    HttpClient cdnClient = httpClientFactory.CreateClient("CdnUpstream");
                    using HttpResponseMessage communityResp = await cdnClient.GetAsync(communityUrl, ct);
                    if (communityResp.IsSuccessStatusCode)
                    {
                        byte[] sceneBytes = await communityResp.Content.ReadAsByteArrayAsync(ct);
                        if (sceneBytes.Length > 0)
                        {
                            Directory.CreateDirectory(scenesCacheDir);
                            string tmpPath = cachedBinPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                            await File.WriteAllBytesAsync(tmpPath, sceneBytes, ct);
                            File.Move(tmpPath, cachedBinPath, overwrite: true);
                            return MsgPackResults.Ok(new object[] { $"local/scenes/{sceneId}.bin" });
                        }
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
                {
                }
            }

            HttpClient client = httpClientFactory.CreateClient("ApiUpstream");
            HttpResponseMessage upstreamResp;
            try
            {
                upstreamResp = await client.GetAsync(
                    $"https://www.liminalprotocol.com/api/episode/scenes/{Uri.EscapeDataString(sceneId)}/dataSource",
                    ct);
            }
            catch (Exception ex) when (ex is HttpRequestException || ex is TaskCanceledException)
            {
                return MsgPackResults.Ok(new object[] { $"local/empty_scene/{sceneId}.bin" });
            }

            using (upstreamResp)
            {
                if (!upstreamResp.IsSuccessStatusCode)
                {
                    // Offline / unauthenticated fallback: return a relative CDN path to a 1-frame MessagePack SceneFrameMaster[].
                    return MsgPackResults.Ok(new object[] { $"local/empty_scene/{sceneId}.bin" });
                }

                byte[] bytes = await upstreamResp.Content.ReadAsByteArrayAsync(ct);
                string? mediaType = upstreamResp.Content.Headers.ContentType?.MediaType;
                if (mediaType != null && mediaType.Contains("msgpack", StringComparison.OrdinalIgnoreCase))
                {
                    return Results.Bytes(bytes, "application/vnd.msgpack");
                }

                string text = System.Text.Encoding.UTF8.GetString(bytes);
                Directory.CreateDirectory(scenesCacheDir);
                string tempPath = cachedPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
                await File.WriteAllTextAsync(tempPath, text, ct);
                File.Move(tempPath, cachedPath, overwrite: true);

                return MsgPackResults.Ok(new object[] { text });
            }
        });

        app.MapPost("/api/episode/scenes/{sceneId}/branchSelection/{selId}", (string sceneId, string selId) =>
        {
            return MsgPackResults.Ok(new object[] { true });
        });

        return app;
    }
}
