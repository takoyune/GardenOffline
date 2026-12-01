using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

public static class AuthAndBootEndpoints
{
    public static IEndpointRouteBuilder MapAuthAndBootEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/environment/envConfiguration", (HttpRequest req) =>
        {
            string baseUrl = req.Host.HasValue
                ? $"{req.Scheme}://{req.Host}"
                : "http://127.0.0.1:5055";

            var result = new
            {
                backendUrl = baseUrl,
                maintenanceUrl = "",
                assetsUrl = $"{baseUrl}/cdn/production-public/65-22606938-62d5-4798-96d5-d9bf2e1bdce7/BundleAssets/",
                isDebugMode = false,
                isAdult = true,
                staticContentUrl = $"{baseUrl}/cdn/production-public/f99e9fcd-ac02-4eb2-9faa-4a32ba544f67/DirectAssets/",
                masterDataUrl = $"{baseUrl}/cdn/production-private/",
                paymentHandlerUrl = "",
                isMaintenance = false,
                contactFormUrl = "",
                appId = "283",
                isSandbox = false,
                isSubscription = false,
            };

            return Results.Json(new { result });
        });

        app.MapPost("/api/Account/erolabs/auth", (SaveStore saveStore) =>
        {
            SaveProfile profile = saveStore.GetProfile();
            object?[] accountToken = { 1, "local-auth-token", false };
            object?[] erolabsAuthResult =
            {
                accountToken,
                false,                               // IsMaintenance
                true,                                // IsPrologueClear
                (int)profile.User.WorldMasterId,     // WorldId (2)
                profile.User.Code,                   // UserCode ("LOCALPRIV01")
                true,                                // IsSuccess
                profile.User.PlayerRank,             // PlayerRank (50)
                false,                               // DataLinkaged
                null,                                // GuestUpgradeToken
                null,                                // GameAccountId
            };

            return MsgPackOk(erolabsAuthResult);
        });

        app.MapGet("/api/worlds", (SaveStore saveStore) =>
        {
            SaveProfile profile = saveStore.GetProfile();
            object?[] ownUser =
            {
                profile.User.Name,
                profile.User.PlayerRank,
                13505L, // ThumbnailFrameMasterId
                profile.Characters.Count > 0 ? profile.Characters[0].CharacterMasterId : 100201L,
                null,   // MemoryMasterId
                10001L, // PlayerThumbnailMasterId
            };
            object?[] world2 =
            {
                1,          // Order
                0,          // ViewType
                2L,         // WorldMasterId
                "World 01-02",
                null,       // LogoAssetId
                ownUser,    // User (OwnUser)
            };
            object?[] worldGroup =
            {
                1,          // Order
                0,          // ViewType
                "World 01",
                null,       // LogoAssetId
                new object?[] { world2 },
            };
            object?[] worldResult =
            {
                new object?[] { worldGroup }, // WorldGroups
                1,                            // JoinedWorldCount
                null,                         // LastJoinedAt
            };

            return MsgPackOk(worldResult);
        });

        app.MapPost("/api/worlds/{worldId:long}/login", (long worldId) =>
        {
            object?[] accountToken = { 1, "local-session-token", false };
            return MsgPackOk(accountToken);
        });

        app.MapGet("/api/data/master", () =>
        {
            object?[] manifest = { "local/master_data.bin", "", "local_1", 1795616699L };
            return MsgPackOk(manifest);
        });

        app.MapGet("/api/data/user", (SaveStore saveStore) =>
        {
            List<object?[]> objects = saveStore.GetUserDataObjects();
            return MsgPackOk(objects);
        });

        app.MapPost("/api/account/birthday", () => MsgPackOk(new object[] { true }));
        app.MapPost("/api/account/ageSegment", () => MsgPackOk(new object[] { true }));
        app.MapPost("/api/inboxes/check", () => MsgPackOk(new object[] { false }));
        app.MapPost("/api/announcements/images", () => MsgPackOk(Array.Empty<object?>()));
        app.MapPost("/api/tutorial/progress", () => MsgPackOk(Array.Empty<object?>()));
        app.MapPost("/api/tracking/trackEvent", () => MsgPackOk(new object[] { true }));

        // Catch-all for unmapped /api/* endpoints so client doesn't NRE on 404
        app.Map("/api/{**rest}", (HttpRequest req, ILoggerFactory loggerFactory) =>
        {
            ILogger logger = loggerFactory.CreateLogger("PrivateServer.UnhandledApi");
            logger.LogWarning("[UnhandledApi] {Method} {Path}{QueryString}", req.Method, req.Path, req.QueryString);

            if (ShouldReturnBooleanFallback(req.Method, req.Path.Value))
            {
                return MsgPackOk(new object[] { true });
            }

            return MsgPackOk(Array.Empty<object?>());
        });

        return app;
    }

    private static bool ShouldReturnBooleanFallback(string method, string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return HttpMethods.IsPost(method);
        }

        string trimmed = path.TrimEnd('/');
        if (trimmed.EndsWith("/read", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/accept", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/view", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/viewed", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/openViewed", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/tutorialViewed", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/setFirstViewed", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!HttpMethods.IsPost(method))
        {
            return false;
        }

        bool looksLikeListRoute =
            trimmed.EndsWith("/list", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/images", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/recommendations", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/invitations", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/requests", StringComparison.OrdinalIgnoreCase) ||
            trimmed.EndsWith("/members", StringComparison.OrdinalIgnoreCase);

        return !looksLikeListRoute;
    }

    internal static IResult MsgPackOk<T>(T result) => MsgPackResults.Ok(result);
}
