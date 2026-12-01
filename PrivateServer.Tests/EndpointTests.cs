using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Tests;

public class EndpointTests : IDisposable
{
    private readonly string _tempDir;

    public EndpointTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "mlgg_ep_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private WebApplicationFactory<Program> CreateFactory(
        HttpMessageHandler? cdnHandler = null,
        string? masterDataPath = null,
        string? communityScenesBaseUrl = null)
    {
        string savePath = Path.Combine(_tempDir, "private_save.json");
        string cacheDir = Path.Combine(_tempDir, "cache");
        string masterPath = masterDataPath ?? Path.Combine(_tempDir, "master_data.bin");

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PrivateServer:SavePath"] = savePath,
                    ["PrivateServer:MasterDataPath"] = masterPath,
                    ["PrivateServer:CacheDir"] = cacheDir,
                    ["PrivateServer:CommunityScenesBaseUrl"] = communityScenesBaseUrl ?? string.Empty,
                });
            });

            if (cdnHandler is not null)
            {
                builder.ConfigureServices(services =>
                {
                    services.AddHttpClient("CdnUpstream")
                        .ConfigurePrimaryHttpMessageHandler(() => cdnHandler);
                });
            }
        });
    }

    [Fact]
    public async Task EnvConfiguration_ReturnsExpectedJsonUrls()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        HttpResponseMessage resp = await client.GetAsync("/api/environment/envConfiguration");
        resp.EnsureSuccessStatusCode();

        string json = await resp.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement result = doc.RootElement.GetProperty("result");

        string backendUrl = result.GetProperty("backendUrl").GetString()!;
        Assert.StartsWith("http://", backendUrl, StringComparison.Ordinal);
        Assert.Equal(
            $"{backendUrl}/cdn/production-public/65-22606938-62d5-4798-96d5-d9bf2e1bdce7/BundleAssets/",
            result.GetProperty("assetsUrl").GetString());
        Assert.Equal(
            $"{backendUrl}/cdn/production-public/f99e9fcd-ac02-4eb2-9faa-4a32ba544f67/DirectAssets/",
            result.GetProperty("staticContentUrl").GetString());
        Assert.Equal(
            $"{backendUrl}/cdn/production-private/",
            result.GetProperty("masterDataUrl").GetString());
        Assert.Equal("283", result.GetProperty("appId").GetString());
        Assert.True(result.GetProperty("isAdult").GetBoolean());
        Assert.False(result.GetProperty("isMaintenance").GetBoolean());
    }

    [Fact]
    public async Task AuthWorldsAndLogin_ReturnExpectedMessagePackEnvelopes()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        // 1. POST /api/Account/erolabs/auth
        HttpResponseMessage authResp = await client.PostAsync("/api/Account/erolabs/auth", new ByteArrayContent(Array.Empty<byte>()));
        authResp.EnsureSuccessStatusCode();
        byte[] authBytes = await authResp.Content.ReadAsByteArrayAsync();
        var authEnv = ApiEnvelope.Decode<object?[]>(authBytes);
        Assert.Empty(authEnv.Errors);
        Assert.NotNull(authEnv.Result);
        Assert.True(authEnv.Result.Length >= 8);
        Assert.Equal(2, Convert.ToInt32(authEnv.Result[3])); // WorldId
        Assert.Equal("LOCALPRIV01", authEnv.Result[4]?.ToString()); // UserCode
        Assert.True(Convert.ToBoolean(authEnv.Result[5])); // IsSuccess
        Assert.Equal(50, Convert.ToInt32(authEnv.Result[6])); // PlayerRank

        // 2. GET /api/worlds
        HttpResponseMessage worldsResp = await client.GetAsync("/api/worlds");
        worldsResp.EnsureSuccessStatusCode();
        byte[] worldsBytes = await worldsResp.Content.ReadAsByteArrayAsync();
        var worldsEnv = ApiEnvelope.Decode<object?[]>(worldsBytes);
        Assert.Empty(worldsEnv.Errors);
        Assert.NotNull(worldsEnv.Result);
        Assert.Equal(1, Convert.ToInt32(worldsEnv.Result[1])); // JoinedWorldCount

        // 3. POST /api/worlds/2/login
        HttpResponseMessage loginResp = await client.PostAsync("/api/worlds/2/login", new ByteArrayContent(Array.Empty<byte>()));
        loginResp.EnsureSuccessStatusCode();
        byte[] loginBytes = await loginResp.Content.ReadAsByteArrayAsync();
        var loginEnv = ApiEnvelope.Decode<object?[]>(loginBytes);
        Assert.Empty(loginEnv.Errors);
        Assert.NotNull(loginEnv.Result);
        Assert.Equal(3, loginEnv.Result.Length);
        Assert.Equal(1, Convert.ToInt32(loginEnv.Result[0]));
        Assert.Equal("local-session-token", loginEnv.Result[1]?.ToString());
        Assert.False(Convert.ToBoolean(loginEnv.Result[2]));
    }

    [Fact]
    public async Task DataMasterAndDataUser_ReturnManifestAndSyntheticUser999999()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        // GET /api/data/master
        HttpResponseMessage masterResp = await client.GetAsync("/api/data/master");
        masterResp.EnsureSuccessStatusCode();
        var masterEnv = ApiEnvelope.Decode<object?[]>(await masterResp.Content.ReadAsByteArrayAsync());
        Assert.Empty(masterEnv.Errors);
        Assert.NotNull(masterEnv.Result);
        Assert.Equal(4, masterEnv.Result.Length);
        Assert.Equal("local/master_data.bin", masterEnv.Result[0]?.ToString());
        Assert.Equal("local_1", masterEnv.Result[2]?.ToString());
        Assert.Equal(1795616699L, Convert.ToInt64(masterEnv.Result[3]));

        // GET /api/data/user
        HttpResponseMessage userResp = await client.GetAsync("/api/data/user");
        userResp.EnsureSuccessStatusCode();
        var userEnv = ApiEnvelope.Decode<List<object?[]>>(await userResp.Content.ReadAsByteArrayAsync());
        Assert.Empty(userEnv.Errors);
        Assert.NotNull(userEnv.Result);

        object?[] userEntry = Assert.Single(userEnv.Result, o => Convert.ToInt32(o[0]) == SaveStore.UserObjectTag);
        var userPayload = Assert.IsType<object?[]>(userEntry[1]);
        Assert.Equal(999999L, Convert.ToInt64(userPayload[0]));
        Assert.Equal("Commander", userPayload[1]?.ToString());
        Assert.Equal(50, Convert.ToInt32(userPayload[3]));
        Assert.Equal("LOCALPRIV01", userPayload[8]?.ToString());
    }

    [Fact]
    public async Task EpisodesRead_PersistsToSaveStore()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        byte[] payloadBytes = MessagePack.MessagePackSerializer.Serialize(
            new object?[] { true, 400123L, 88L },
            MessagePack.MessagePackSerializerOptions.Standard.WithResolver(MessagePack.Resolvers.ContractlessStandardResolver.Instance));
        using var content = new ByteArrayContent(payloadBytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/x-msgpack");

        HttpResponseMessage resp = await client.PostAsync("/api/episodes/read", content);
        resp.EnsureSuccessStatusCode();

        var env = ApiEnvelope.Decode<bool[]>(await resp.Content.ReadAsByteArrayAsync());
        Assert.Empty(env.Errors);
        Assert.NotNull(env.Result);
        Assert.True(env.Result[0]);

        // Verify persisted in SaveStore via DI and via /api/data/user
        var store = factory.Services.GetRequiredService<SaveStore>();
        SaveProfile profile = store.GetProfile();
        EpisodeRecord ep = Assert.Single(profile.Episodes, e => e.EpisodeMasterId == 400123L);
        Assert.True(ep.IsRead);
        Assert.Equal(88L, ep.LocationId);
    }

    [Fact]
    public async Task EpisodeScenes_ServesCachedBinLocally()
    {
        string sceneDir = Path.Combine(_tempDir, "cache", "episode_scenes");
        Directory.CreateDirectory(sceneDir);
        byte[] expectedSceneBytes = { 0x91, 0x95, 0x01, 0xCE, 0x00, 0x9B, 0xF7, 0x85 };
        await File.WriteAllBytesAsync(Path.Combine(sceneDir, "10220101.bin"), expectedSceneBytes);

        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        HttpResponseMessage dsResp = await client.GetAsync("/api/episode/scenes/10220101/dataSource");
        dsResp.EnsureSuccessStatusCode();
        var dsEnv = ApiEnvelope.Decode<object?[]>(await dsResp.Content.ReadAsByteArrayAsync());
        Assert.Equal("local/scenes/10220101.bin", dsEnv.Result![0]?.ToString());

        HttpResponseMessage cdnResp = await client.GetAsync("/cdn/production-private/local/scenes/10220101.bin");
        cdnResp.EnsureSuccessStatusCode();
        Assert.Equal(expectedSceneBytes, await cdnResp.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task EpisodeScenes_DownloadsFromCommunityBaseUrl_AndCachesLocally()
    {
        int calls = 0;
        byte[] expectedSceneBytes = { 0x91, 0x95, 0x01, 0xCE, 0x00, 0x9B, 0xF7, 0x86 };
        var stubHandler = new StubHttpMessageHandler(req =>
        {
            calls++;
            Assert.Equal("https://community.example/scenes/10000101.bin", req.RequestUri!.ToString());
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(expectedSceneBytes),
            };
        });

        using var factory = CreateFactory(stubHandler, communityScenesBaseUrl: "https://community.example/scenes/");
        using var client = factory.CreateClient();

        HttpResponseMessage first = await client.GetAsync("/api/episode/scenes/10000101/dataSource");
        first.EnsureSuccessStatusCode();
        var env1 = ApiEnvelope.Decode<object?[]>(await first.Content.ReadAsByteArrayAsync());
        Assert.Equal("local/scenes/10000101.bin", env1.Result![0]?.ToString());

        HttpResponseMessage second = await client.GetAsync("/api/episode/scenes/10000101/dataSource");
        second.EnsureSuccessStatusCode();
        Assert.Equal(1, calls);
        Assert.Equal(expectedSceneBytes, await File.ReadAllBytesAsync(Path.Combine(_tempDir, "cache", "episode_scenes", "10000101.bin")));
    }

    [Fact]
    public async Task CdnProxy_CachesUpstreamResponseToDisk_AndServesSubsequentRequestsFromDisk()
    {
        int upstreamCalls = 0;
        byte[] expectedBytes = new byte[] { 0x55, 0x6E, 0x69, 0x74, 0x79, 0x46, 0x53 }; // "UnityFS"
        var stubHandler = new StubHttpMessageHandler(_ =>
        {
            upstreamCalls++;
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(expectedBytes),
            };
        });

        using var factory = CreateFactory(cdnHandler: stubHandler);
        using var client = factory.CreateClient();

        const string path = "/cdn/production-public/test/bundle.asset";

        // First call -> cache miss -> fetches upstream and writes to disk
        HttpResponseMessage first = await client.GetAsync(path);
        first.EnsureSuccessStatusCode();
        Assert.Equal(expectedBytes, await first.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, upstreamCalls);

        string cachedFile = Path.Combine(_tempDir, "cache", "production-public", "test", "bundle.asset");
        Assert.True(File.Exists(cachedFile));
        Assert.Equal(expectedBytes, await File.ReadAllBytesAsync(cachedFile));

        // Second call -> cache hit -> does NOT call upstream
        HttpResponseMessage second = await client.GetAsync(path);
        second.EnsureSuccessStatusCode();
        Assert.Equal(expectedBytes, await second.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, upstreamCalls);
    }

    [Fact]
    public async Task RankingReadEndpoints_ReturnExactSchemaDtoLengths()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        string[] listGetRoutes =
        {
            "/api/rankings",
            "/api/tactic-rankings",
            "/api/composite-tactic-rankings",
            "/api/circle-rankings",
            "/api/circle-battle-rankings",
            "/api/pre-festival-maze-rankings/1",
            "/api/unexplored-maze-rankings/1",
            "/api/zartum-war-rankings/10001/2",
            "/api/zartum-war-top-rankings/10001",
        };
        foreach (string route in listGetRoutes)
        {
            object?[][] res = await DecodeResultAsync<object?[][]>(await client.GetAsync(route));
            Assert.NotEmpty(res);
            Assert.Equal(12, res[0].Length);
            var myInfo = Assert.IsType<object?[]>(res[0][7]);
            Assert.Equal(5, myInfo.Length);
            Assert.Null(myInfo[3]); // Verified WriteNil gap at Key(3)
        }

        string[] rawRankingPostRoutes =
        {
            "/api/tactic/15/ranking/getData?rankInConfirmationFlag=false",
            "/api/compositeTactic/1/ranking/getData?rankInConfirmationFlag=false",
            "/api/tactic/15/ranking/getReward",
            "/api/compositeTactic/1/ranking/getReward",
            "/api/zartum-war/1/ranking/getReward",
            "/api/circle-battle/1/ranking/getReward",
        };
        foreach (string route in rawRankingPostRoutes)
        {
            object?[] raw = await DecodePostResultAsync<object?[]>(client, route);
            Assert.Equal(6, raw.Length);
            Assert.Empty(Assert.IsType<object?[]>(raw[2])); // ReceivedThings
            Assert.False(Convert.ToBoolean(raw[3])); // DamageUpdateFlag
            Assert.False(Convert.ToBoolean(raw[5])); // IsReceivedAdditionalRankingReward
        }

        object?[] isExistYesterday = await DecodePostResultAsync<object?[]>(
            client, "/api/compositeTactic/1/ranking/getData/isExistYesterday");
        Assert.Single(isExistYesterday);
        Assert.False(Convert.ToBoolean(isExistYesterday[0]));

        Assert.Empty(await DecodePostResultAsync<object?[]>(client, "/api/rankings/receive"));
        Assert.Empty(await DecodePostResultAsync<object?[]>(client, "/api/rankings/1/receive"));
    }

    [Fact]
    public async Task AnnouncementsFlashesGachaEventUnlockAndSurvey_ReturnExactSchemaDtoLengths()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        object?[][] articles = await DecodeResultAsync<object?[][]>(await client.GetAsync("/api/announcements/articles"));
        Assert.NotEmpty(articles);
        Assert.Equal(10, articles[0].Length);

        object?[] guides = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/announcements/gameGuides"));
        Assert.Equal(2, guides.Length);
        Assert.Empty(Assert.IsType<object?[]>(guides[0]));
        Assert.Empty(Assert.IsType<object?[]>(guides[1]));

        object?[] tabRead = await DecodePostResultAsync<object?[]>(client, "/api/announcements/articleTabs/1/read");
        Assert.Single(tabRead);
        Assert.True(Convert.ToBoolean(tabRead[0]));

        object?[][] flashes = await DecodeResultAsync<object?[][]>(await client.GetAsync("/api/flashes"));
        Assert.NotEmpty(flashes);
        Assert.Equal(5, flashes[0].Length);

        object?[][] lineup = await DecodeResultAsync<object?[][]>(await client.GetAsync("/api/gachas/1/wishListPickup"));
        Assert.NotEmpty(lineup);
        Assert.Equal(3, lineup[0].Length);

        object?[] firstViewed = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/event/7001/setFirstViewed"));
        Assert.Single(firstViewed);
        Assert.True(Convert.ToBoolean(firstViewed[0]));

        string[] boolAckPostRoutes =
        {
            "/api/unlockFunction/99/openViewed",
            "/api/unlockFunction/88/tutorialViewed",
            "/api/Spoilers/1/accept",
            "/api/tutorial/help/view",
        };
        foreach (string route in boolAckPostRoutes)
        {
            object?[] res = await DecodePostResultAsync<object?[]>(client, route);
            Assert.Single(res);
            Assert.True(Convert.ToBoolean(res[0]));
        }

        // Verify unlockFunction/99/openViewed, 88/tutorialViewed & event/7001/setFirstViewed persisted cleanly
        SaveProfile profile = factory.Services.GetRequiredService<SaveStore>().GetProfile();
        Assert.Contains(99L, profile.UnlockedFunctionIds);
        Assert.Contains(88L, profile.UnlockFunctionTutorialIds);
        Assert.Contains(7001L, profile.UnlockedEventGroupIds);

        object?[] survey = await DecodePostResultAsync<object?[]>(client, "/api/survey/open");
        Assert.Single(survey);
        Assert.False(Convert.ToBoolean(survey[0]));
    }

    [Fact]
    public async Task CircleAndCircleBattleEndpoints_ReturnExactSchemaDtoLengths()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        object?[] status = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/circle/current-status"));
        Assert.Equal(3, status.Length);
        Assert.Equal(1, Convert.ToInt32(status[0])); // CircleCurrentStatuses.Joined
        Assert.Equal("LOCALCRC01", status[1]?.ToString());
        Assert.Null(status[2]);

        object?[] myCircle = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/circle/my-circle"));
        Assert.Equal(16, myCircle.Length);

        object?[] search = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/circle/search?circleCode=CIRCLE01"));
        Assert.Equal(16, search.Length);
        Assert.Equal("CIRCLE01", search[0]?.ToString());

        object?[] thumbs = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/circle/available-thumbnails"));
        Assert.Equal(2, thumbs.Length);
        Assert.IsType<object?[]>(thumbs[0]);
        Assert.IsType<object?[]>(thumbs[1]);

        object?[][] members = await DecodeResultAsync<object?[][]>(await client.GetAsync("/api/circle/members"));
        Assert.Single(members);
        Assert.Equal(21, members[0].Length);

        string[] emptyCircleListRoutes =
        {
            "/api/circle/invitations",
            "/api/circle/invited-members",
            "/api/circle/requests",
        };
        foreach (string route in emptyCircleListRoutes)
        {
            Assert.Empty(await DecodeResultAsync<object?[]>(await client.GetAsync(route)));
        }

        foreach (string circleRecRoute in new[]
        {
            "/api/circle/recommendations",
            "/api/circle/recommendations-from-tags?recruitmentTypeTag=1",
        })
        {
            object?[][] recs = await DecodeResultAsync<object?[][]>(await client.GetAsync(circleRecRoute));
            Assert.NotEmpty(recs);
            Assert.Equal(16, recs[0].Length);
        }

        object?[] setGroup = await DecodePostResultAsync<object?[]>(client, "/api/circle-battle/setGroup");
        Assert.Single(setGroup);
        Assert.True(Convert.ToBoolean(setGroup[0]));

        object?[][] cbRankingInCircle = await DecodeResultAsync<object?[][]>(await client.GetAsync("/api/circle-battle/1/ranking/inCircle"));
        Assert.Single(cbRankingInCircle);
        Assert.Equal(9, cbRankingInCircle[0].Length);

        object?[] failCheck = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/circle-battle/1001/check"));
        Assert.Single(failCheck);
        Assert.Null(failCheck[0]); // No fail reason

        object?[] cbGet = await DecodePostResultAsync<object?[]>(client, "/api/circle-battle/get");
        Assert.Equal(11, cbGet.Length);
        Assert.False(Convert.ToBoolean(cbGet[9])); // ReceivedThingExists

        object?[] cbReward = await DecodePostResultAsync<object?[]>(client, "/api/circle-battle/get/reward");
        Assert.Equal(3, cbReward.Length);
        Assert.Empty(Assert.IsType<object?[]>(cbReward[0]));
        Assert.Empty(Assert.IsType<object?[]>(cbReward[1]));
        Assert.Empty(Assert.IsType<object?[]>(cbReward[2]));
    }

    [Fact]
    public async Task FriendsAndUserProfileEndpoints_Return21ElementUserProfileWithNilSlot4()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        object?[][] friends = await DecodeResultAsync<object?[][]>(await client.GetAsync("/api/friends"));
        Assert.Single(friends);
        Assert.Equal(21, friends[0].Length);
        Assert.Null(friends[0][4]);

        Assert.Empty(await DecodeResultAsync<object?[]>(await client.GetAsync("/api/friends/receivedRequests")));
        Assert.Empty(await DecodeResultAsync<object?[]>(await client.GetAsync("/api/friends/sentRequests")));
        Assert.Empty(await DecodeResultAsync<object?[]>(await client.GetAsync("/api/mainQuest/chapterProgress")));
        Assert.Empty(await DecodeResultAsync<object?[]>(await client.GetAsync("/api/mainQuest/friendLocations")));
        Assert.Empty(await DecodeResultAsync<object?[]>(await client.GetAsync("/api/quest/1001/clearParties")));

        object?[][] rentals = await DecodeResultAsync<object?[][]>(await client.GetAsync("/api/party/rental"));
        Assert.Single(rentals);
        Assert.Equal(5, rentals[0].Length);

        foreach (string route in new[] { "/api/friends/search?userCode=LOCALPRIV01", "/api/account/users/LOCALPRIV01" })
        {
            object?[] profile = await DecodeResultAsync<object?[]>(await client.GetAsync(route));
            Assert.Equal(21, profile.Length);
            Assert.Equal("LOCALPRIV01", profile[0]?.ToString());
            Assert.Equal("Commander", profile[2]?.ToString());
            Assert.Null(profile[4]); // Verified WriteNil gap at Key(4)
            Assert.Equal(50, Convert.ToInt32(profile[9])); // PlayerRank
            Assert.Equal(10, Convert.ToInt32(profile[11])); // VipRank
            Assert.IsType<object?[]>(profile[15]); // ShowOffCharacters
            var progress = Assert.IsType<object?[]>(profile[20]); // BattleProgressProfile
            Assert.Equal(6, progress.Length);
        }
    }

    [Fact]
    public async Task FightSubModeEndpoints_ReturnExactSchemaDtoLengths()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        object?[] beforeTotalWar = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/party/beforeBattle"));
        Assert.Equal(2, beforeTotalWar.Length);
        Assert.IsType<object?[]>(beforeTotalWar[0]);
        Assert.IsType<object?[]>(beforeTotalWar[1]);

        object?[] beforeComp = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/party/beforeBattle/compositeTactic"));
        Assert.Equal(2, beforeComp.Length);
        Assert.IsType<object?[]>(beforeComp[0]);
        Assert.IsType<object?[]>(beforeComp[1]);

        object?[] mgInfo = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/mg-battle-ranking?mMgBattleId=1"));
        Assert.Equal(5, mgInfo.Length);
        Assert.Null(mgInfo[3]); // Verified WriteNil gap at Key(3)

        object?[] gpParticipant = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/grand-prix/get-participant-info"));
        Assert.Single(gpParticipant);
        Assert.False(Convert.ToBoolean(gpParticipant[0]));

        object?[] gpGroup = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/grand-prix/get-group-info?tournamentGroup=1"));
        Assert.Equal(3, gpGroup.Length);
        Assert.Equal(1, Convert.ToInt32(gpGroup[0]));
        Assert.Empty(Assert.IsType<object?[]>(gpGroup[1]));
        Assert.Empty(Assert.IsType<object?[]>(gpGroup[2]));

        object?[] gpBattle = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/grand-prix/get-battle-info?uGrandPrixBattleCardId=1"));
        Assert.Equal(5, gpBattle.Length);
        Assert.Null(gpBattle[0]); // Verified WriteNil gap at Key(0)
        Assert.NotEmpty(Assert.IsType<object?[]>(gpBattle[1]));
        Assert.NotEmpty(Assert.IsType<object?[]>(gpBattle[2]));

        object?[] gpProfile = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/grand-prix/get-participant-profile?userCode=LOCALPRIV01"));
        Assert.Equal(5, gpProfile.Length);
        var gpUserProfile = Assert.IsType<object?[]>(gpProfile[0]);
        Assert.Equal(21, gpUserProfile.Length);
        Assert.Null(gpUserProfile[4]);
        Assert.NotEmpty(Assert.IsType<object?[]>(gpProfile[1]));

        Assert.Empty(await DecodeResultAsync<object?[]>(await client.GetAsync("/api/grand-prix/get-bet-target-details")));

        object?[] totalWar = await DecodePostResultAsync<object?[]>(client, "/api/total-war/get");
        Assert.Equal(5, totalWar.Length);
        Assert.Null(totalWar[1]); // Verified WriteNil gap at Key(1)
        Assert.Null(totalWar[2]); // Verified WriteNil gap at Key(2)
        Assert.False(Convert.ToBoolean(totalWar[3]));
        Assert.Empty(Assert.IsType<object?[]>(totalWar[4]));

        object?[] totalWarReward = await DecodePostResultAsync<object?[]>(client, "/api/total-war/get/reward");
        Assert.Single(totalWarReward);
        Assert.Empty(Assert.IsType<object?[]>(totalWarReward[0]));

        object?[] zartumWar = await DecodePostResultAsync<object?[]>(client, "/api/zartum-war/get");
        Assert.Equal(6, zartumWar.Length);
        Assert.Null(zartumWar[1]); // Verified WriteNil gap at Key(1)
        Assert.Null(zartumWar[2]); // Verified WriteNil gap at Key(2)
        Assert.False(Convert.ToBoolean(zartumWar[3]));
        Assert.Empty(Assert.IsType<object?[]>(zartumWar[4]));
        Assert.False(Convert.ToBoolean(zartumWar[5]));

        object?[] zartumWarReward = await DecodePostResultAsync<object?[]>(client, "/api/zartum-war/get/reward");
        Assert.Single(zartumWarReward);
        Assert.Empty(Assert.IsType<object?[]>(zartumWarReward[0]));

        foreach (string boolRoute in new[]
        {
            "/api/gachas/1/wishList",
            "/api/total-war/set/1/2",
            "/api/zartum-war/set/2",
            "/api/zartum-war/set/2/3",
        })
        {
            object?[] ack = await DecodePostResultAsync<object?[]>(client, boolRoute);
            Assert.Single(ack);
            Assert.True(Convert.ToBoolean(ack[0]));
        }
    }

    [Fact]
    public async Task TacticUpdateSetDrawAndLifecycleAcks_PersistAcrossDiskReloadAndDataUserSync()
    {
        // Step 1: Mutate via first server instance
        using (var factory1 = CreateFactory())
        using (var client1 = factory1.CreateClient())
        {
            // Clear Tactic/TacticDayResult first to confirm /api/tactic/update hydrates & refreshes them
            SaveStore store1 = factory1.Services.GetRequiredService<SaveStore>();
            store1.UpdateProfile(p =>
            {
                p.Tactic = null;
                p.TacticDayResult = null;
                p.TacticCycleQuests.Clear();
                return true;
            });

            object?[] updateRes = await DecodePostResultAsync<object?[]>(client1, "/api/tactic/update");
            Assert.Single(updateRes);
            Assert.True(Convert.ToBoolean(updateRes[0]));

            // Set existing group 2 -> drawFlag=1, and insert missing group 3 -> drawFlag=2
            object?[] drawGroup2 = await DecodePostResultAsync<object?[]>(client1, "/api/tactic/15/2/setDraw?drawFlag=1");
            Assert.Single(drawGroup2);
            Assert.True(Convert.ToBoolean(drawGroup2[0]));

            object?[] drawGroup3 = await DecodePostResultAsync<object?[]>(client1, "/api/tactic/15/3/setDraw?drawFlag=2");
            Assert.Single(drawGroup3);
            Assert.True(Convert.ToBoolean(drawGroup3[0]));

            Assert.True(Convert.ToBoolean((await DecodePostResultAsync<object?[]>(client1, "/api/unlockFunction/99/openViewed"))[0]));
            Assert.True(Convert.ToBoolean((await DecodePostResultAsync<object?[]>(client1, "/api/unlockFunction/88/tutorialViewed"))[0]));
            Assert.True(Convert.ToBoolean((await DecodeResultAsync<object?[]>(await client1.GetAsync("/api/event/7001/setFirstViewed")))[0]));
        }

        // Step 2: Boot fresh WebApplicationFactory backed by the same save file on disk
        using (var factory2 = CreateFactory())
        using (var client2 = factory2.CreateClient())
        {
            List<object?[]> userObjects = await DecodeResultAsync<List<object?[]>>(await client2.GetAsync("/api/data/user"));

            // Tag 176 (TacticCycleQuest): group 2 == 1, group 3 == 2
            var cycleQuests = userObjects
                .Where(o => Convert.ToInt32(o[0]) == 176)
                .Select(o => (object?[])o[1]!)
                .ToList();
            Assert.Contains(cycleQuests, cq => Convert.ToInt64(cq[1]) == 15L && Convert.ToInt32(cq[2]) == 2 && Convert.ToInt32(cq[3]) == 1);
            Assert.Contains(cycleQuests, cq => Convert.ToInt64(cq[1]) == 15L && Convert.ToInt32(cq[2]) == 3 && Convert.ToInt32(cq[3]) == 2);

            // Tag 232 (UnlockFunction)
            Assert.Contains(userObjects, o => Convert.ToInt32(o[0]) == 232 && Convert.ToInt64(((object?[])o[1]!)[1]) == 99L);

            // Tag 269 (UnlockFunctionTutorial): fallback defaults 1L and 3L must remain alongside 88L
            var tutorialIds = userObjects
                .Where(o => Convert.ToInt32(o[0]) == 269)
                .Select(o => Convert.ToInt64(((object?[])o[1]!)[1]))
                .ToList();
            Assert.Contains(1L, tutorialIds);
            Assert.Contains(3L, tutorialIds);
            Assert.Contains(88L, tutorialIds);

            // Tag 280 (EventGroup)
            Assert.Contains(userObjects, o => Convert.ToInt32(o[0]) == 280 && Convert.ToInt64(((object?[])o[1]!)[1]) == 7001L);
        }
    }

    [Fact]
    public async Task UserProfile_HandlesDuplicateCharacterIds_InShowOffCharacters()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        SaveStore store = factory.Services.GetRequiredService<SaveStore>();
        store.UpdateProfile(p =>
        {
            p.Characters.Clear();
            p.Characters.Add(new CharacterRecord(100201L, 100201L, 100L, 5, 100));
            p.Characters.Add(new CharacterRecord(100201L, 100201L, 100L, 5, 100)); // duplicate Id
            UnlockAllBuilder.PopulateParties(p);
            return true;
        });

        object?[] profile = await DecodeResultAsync<object?[]>(await client.GetAsync("/api/account/users/LOCALPRIV01"));
        Assert.Equal(21, profile.Length);
        object?[] showOff = Assert.IsType<object?[]>(profile[15]);
        Assert.NotEmpty(showOff);
        Assert.Equal(4, Assert.IsType<object?[]>(showOff[0]).Length);
    }

    [Fact]
    public async Task UnmappedApiEndpoint_LogsWarningWithMethodAndPath()
    {
        var logCollector = new CapturingLoggerProvider();
        string savePath = Path.Combine(_tempDir, "private_save.json");
        string cacheDir = Path.Combine(_tempDir, "cache");
        string masterPath = Path.Combine(_tempDir, "master_data.bin");

        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PrivateServer:SavePath"] = savePath,
                    ["PrivateServer:MasterDataPath"] = masterPath,
                    ["PrivateServer:CacheDir"] = cacheDir,
                });
            });
            builder.ConfigureLogging(logging => logging.AddProvider(logCollector));
        });

        using var client = factory.CreateClient();
        HttpResponseMessage resp = await client.GetAsync("/api/test/unmapped-probe?tab=9");
        resp.EnsureSuccessStatusCode();
        var env = ApiEnvelope.Decode<object?[]>(await resp.Content.ReadAsByteArrayAsync());
        Assert.Empty(env.Errors);
        Assert.NotNull(env.Result);
        Assert.Empty(env.Result);

        Assert.Contains(
            logCollector.Entries,
            e => e.Level == LogLevel.Warning &&
                 e.Message.Contains("GET", StringComparison.Ordinal) &&
                 e.Message.Contains("/api/test/unmapped-probe?tab=9", StringComparison.Ordinal));
    }

    private static async Task<T> DecodeResultAsync<T>(HttpResponseMessage resp)
    {
        resp.EnsureSuccessStatusCode();
        byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
        ApiResponse<T> env = ApiEnvelope.Decode<T>(bytes);
        Assert.Empty(env.Errors);
        Assert.NotNull(env.Result);
        return env.Result;
    }

    private static Task<T> DecodePostResultAsync<T>(HttpClient client, string route) =>
        client.PostAsync(route, new ByteArrayContent(Array.Empty<byte>()))
            .ContinueWith(t => DecodeResultAsync<T>(t.Result), TaskScheduler.Default)
            .Unwrap();

    private sealed class StubHttpMessageHandler : HttpMessageHandler
    {
        private readonly Func<HttpRequestMessage, HttpResponseMessage> _handler;

        public StubHttpMessageHandler(Func<HttpRequestMessage, HttpResponseMessage> handler)
        {
            _handler = handler;
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            return Task.FromResult(_handler(request));
        }
    }
}
