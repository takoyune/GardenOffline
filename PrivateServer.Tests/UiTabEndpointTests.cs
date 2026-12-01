using System.Net;
using MessagePack;
using MessagePack.Resolvers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Tests;

public class UiTabEndpointTests : IDisposable
{
    private readonly string _tempDir;

    public UiTabEndpointTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "mlgg_uitab_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private WebApplicationFactory<Program> CreateFactory(string? masterDataPath = null, CapturingLoggerProvider? loggerProvider = null)
    {
        string savePath = Path.Combine(_tempDir, "private_save.json");
        string cacheDir = Path.Combine(_tempDir, "cache");
        string masterPath = masterDataPath ?? Path.Combine(_tempDir, "missing_master_data.bin");

        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment("Testing");
            if (loggerProvider is not null)
            {
                builder.ConfigureLogging(logging => logging.AddProvider(loggerProvider));
            }
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["PrivateServer:SavePath"] = savePath,
                    ["PrivateServer:MasterDataPath"] = masterPath,
                    ["PrivateServer:CacheDir"] = cacheDir,
                });
            });
        });
    }

    private static async Task<ApiResponse<T>> GetDecodedAsync<T>(HttpClient client, string url)
    {
        HttpResponseMessage resp = await client.GetAsync(url);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
        ApiResponse<T> env = ApiEnvelope.Decode<T>(bytes);
        Assert.Empty(env.Errors);
        return env;
    }

    private static async Task<ApiResponse<T>> PostDecodedAsync<T>(HttpClient client, string url, object? body = null)
    {
        byte[] payload = MessagePackSerializer.Serialize(
            body ?? Array.Empty<object?>(),
            MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance));
        using var content = new ByteArrayContent(payload);
        HttpResponseMessage resp = await client.PostAsync(url, content);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        byte[] bytes = await resp.Content.ReadAsByteArrayAsync();
        ApiResponse<T> env = ApiEnvelope.Decode<T>(bytes);
        Assert.Empty(env.Errors);
        return env;
    }

    [Fact]
    public async Task RankingsAndTacticCompositeEndpoints_ReturnExactDtoLengths()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var rankings = await GetDecodedAsync<object?[][]>(client, "/api/rankings");
        Assert.NotNull(rankings.Result);
        Assert.Equal(14, rankings.Result.Length);
        int[] categories = rankings.Result.Select(r => Convert.ToInt32(r[0])).Distinct().OrderBy(x => x).ToArray();
        Assert.Equal(new[] { 1, 2, 3, 4, 5 }, categories);
        object?[] firstRanking = rankings.Result[0];
        Assert.Equal(12, firstRanking.Length);
        var myInfo = Assert.IsType<object?[]>(firstRanking[7]);
        Assert.Equal(5, myInfo.Length);
        Assert.Null(myInfo[3]); // WriteNil slot 3

        var recvAll = await PostDecodedAsync<object?[][]>(client, "/api/rankings/receive");
        Assert.NotNull(recvAll.Result);

        var recvOne = await PostDecodedAsync<object?[][]>(client, "/api/rankings/1/receive");
        Assert.NotNull(recvOne.Result);

        foreach (string url in new[]
        {
            "/api/tactic/15/ranking/getData",
            "/api/tactic/15/ranking/getReward",
            "/api/compositeTactic/1/ranking/getData",
            "/api/compositeTactic/1/ranking/getReward",
        })
        {
            var raw = await PostDecodedAsync<object?[]>(client, url);
            Assert.NotNull(raw.Result);
            Assert.Equal(6, raw.Result.Length);
        }
    }

    [Fact]
    public async Task AnnouncementsFlashesAndGachaWishListPickup_ReturnExactDtoShapesAndHydrateCharacters()
    {
        string masterPath = TestHelpers.WriteDefaultGachaMasterData(Path.Combine(_tempDir, "master_gacha.bin"));
        using var factory = CreateFactory(masterPath);
        using var client = factory.CreateClient();

        var articles = await GetDecodedAsync<object?[][]>(client, "/api/announcements/articles");
        Assert.NotNull(articles.Result);
        Assert.NotEmpty(articles.Result);
        Assert.Equal(10, articles.Result[0].Length);

        var guides = await GetDecodedAsync<object?[]>(client, "/api/announcements/gameGuides");
        Assert.NotNull(guides.Result);
        Assert.Equal(2, guides.Result.Length);

        var flashes = await GetDecodedAsync<object?[][]>(client, "/api/flashes");
        Assert.NotNull(flashes.Result);
        Assert.NotEmpty(flashes.Result);
        Assert.Equal(5, flashes.Result[0].Length);

        var lineupEnv = await GetDecodedAsync<object?[][]>(client, "/api/gachas/1/wishListPickup");
        Assert.NotNull(lineupEnv.Result);
        Assert.NotEmpty(lineupEnv.Result);
        object?[] lineup = lineupEnv.Result[0];
        Assert.Equal(3, lineup.Length);
        Assert.Equal(15L, Convert.ToInt64(lineup[1])); // GachaDetailMasterId hydrated from GachaMaster/GachaDetailMaster

        var boxes = Assert.IsType<object?[]>(lineup[2]);
        Assert.NotEmpty(boxes);
        var box = Assert.IsType<object?[]>(boxes[0]);
        Assert.Equal(5, box.Length);
        var things = Assert.IsType<object?[]>(box[3]);
        Assert.True(things.Length >= 2);
        var charIds = things.Select(t => Convert.ToInt64(((object?[])t!)[1])).ToList();
        Assert.Contains(100301L, charIds);
        Assert.Contains(101301L, charIds);
        Assert.DoesNotContain(125101L, charIds); // Rarity 1 excluded when selectable SSRs exist
        Assert.All(things, t =>
        {
            var arr = Assert.IsType<object?[]>(t);
            Assert.Equal(5, arr.Length);
            Assert.True(Convert.ToBoolean(arr[4])); // CanSelectWish
        });
    }

    [Fact]
    public async Task CircleAndCircleBattleEndpoints_ReturnExactDtoLengths()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var status = await GetDecodedAsync<object?[]>(client, "/api/circle/current-status");
        Assert.NotNull(status.Result);
        Assert.Equal(3, status.Result.Length);

        var myCircle = await GetDecodedAsync<object?[]>(client, "/api/circle/my-circle");
        Assert.NotNull(myCircle.Result);
        Assert.Equal(16, myCircle.Result.Length);

        var search = await GetDecodedAsync<object?[]>(client, "/api/circle/search?circleCode=LOCALCRC01");
        Assert.NotNull(search.Result);
        Assert.Equal(16, search.Result.Length);

        var thumbs = await GetDecodedAsync<object?[]>(client, "/api/circle/available-thumbnails");
        Assert.NotNull(thumbs.Result);
        Assert.Equal(2, thumbs.Result.Length);

        var check = await GetDecodedAsync<object?[]>(client, "/api/circle-battle/80001001/check");
        Assert.NotNull(check.Result);
        Assert.Single(check.Result);
        Assert.Null(check.Result[0]);

        var cbGet = await PostDecodedAsync<object?[]>(client, "/api/circle-battle/get");
        Assert.NotNull(cbGet.Result);
        Assert.Equal(11, cbGet.Result.Length);

        var cbReward = await PostDecodedAsync<object?[]>(client, "/api/circle-battle/get/reward");
        Assert.NotNull(cbReward.Result);
        Assert.Equal(3, cbReward.Result.Length);

        var cbRankReward = await PostDecodedAsync<object?[]>(client, "/api/circle-battle/1/ranking/getReward");
        Assert.NotNull(cbRankReward.Result);
        Assert.Equal(6, cbRankReward.Result.Length);
    }

    [Fact]
    public async Task FriendsEndpoints_ReturnUserProfileLength21WithNilSlot4()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var friends = await GetDecodedAsync<object?[][]>(client, "/api/friends");
        Assert.NotNull(friends.Result);
        Assert.NotEmpty(friends.Result);
        Assert.Equal(21, friends.Result[0].Length);
        Assert.Null(friends.Result[0][4]);

        var received = await GetDecodedAsync<object?[][]>(client, "/api/friends/receivedRequests");
        Assert.NotNull(received.Result);

        var sent = await GetDecodedAsync<object?[][]>(client, "/api/friends/sentRequests");
        Assert.NotNull(sent.Result);

        var search = await GetDecodedAsync<object?[]>(client, "/api/friends/search?userCode=LOCALPRIV01");
        Assert.NotNull(search.Result);
        Assert.Equal(21, search.Result.Length);
        Assert.Null(search.Result[4]);
    }

    [Fact]
    public async Task PartyAndMgBattleEndpoints_ReturnExactDtoLengths()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var saveStore = factory.Services.GetRequiredService<SaveStore>();
        saveStore.UpdateProfile(p =>
        {
            p.Characters.Add(new CharacterRecord(100301L, 100301L, 100L, 3, 100));
            UnlockAllBuilder.PopulateParties(p);
            return true;
        });

        var totalWarParty = await GetDecodedAsync<object?[]>(client, "/api/party/beforeBattle");
        Assert.NotNull(totalWarParty.Result);
        Assert.Equal(2, totalWarParty.Result.Length);
        var twChars = Assert.IsType<object?[]>(totalWarParty.Result[0]);
        Assert.NotEmpty(twChars);
        Assert.Equal(5, Assert.IsType<object?[]>(twChars[0]).Length);
        var twMems = Assert.IsType<object?[]>(totalWarParty.Result[1]);
        Assert.NotEmpty(twMems);
        Assert.Equal(4, Assert.IsType<object?[]>(twMems[0]).Length);

        var compParty = await GetDecodedAsync<object?[]>(client, "/api/party/beforeBattle/compositeTactic");
        Assert.NotNull(compParty.Result);
        Assert.Equal(2, compParty.Result.Length);

        var rental = await GetDecodedAsync<object?[][]>(client, "/api/party/rental");
        Assert.NotNull(rental.Result);
        Assert.NotEmpty(rental.Result);
        Assert.Equal(5, rental.Result[0].Length);

        var mgRank = await GetDecodedAsync<object?[]>(client, "/api/mg-battle-ranking?mMgBattleId=1");
        Assert.NotNull(mgRank.Result);
        Assert.Equal(5, mgRank.Result.Length);
        Assert.Null(mgRank.Result[3]);

        var rankUp = await PostDecodedAsync<object?[][]>(client, "/api/mg-battle/receive-rank-up-rewards");
        Assert.NotNull(rankUp.Result);

        var season = await PostDecodedAsync<object?[][]>(client, "/api/mg-battle/receive-season-rewards");
        Assert.NotNull(season.Result);
    }

    [Fact]
    public async Task TotalWarZartumWarAndGrandPrixEndpoints_ReturnExactDtoLengths()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var twGet = await PostDecodedAsync<object?[]>(client, "/api/total-war/get");
        Assert.NotNull(twGet.Result);
        Assert.Equal(5, twGet.Result.Length);
        Assert.Null(twGet.Result[1]);
        Assert.Null(twGet.Result[2]);

        var twReward = await PostDecodedAsync<object?[]>(client, "/api/total-war/get/reward");
        Assert.NotNull(twReward.Result);
        Assert.Single(twReward.Result);

        var zwGet = await PostDecodedAsync<object?[]>(client, "/api/zartum-war/get");
        Assert.NotNull(zwGet.Result);
        Assert.Equal(6, zwGet.Result.Length);
        Assert.Null(zwGet.Result[1]);
        Assert.Null(zwGet.Result[2]);

        var zwReward = await PostDecodedAsync<object?[]>(client, "/api/zartum-war/get/reward");
        Assert.NotNull(zwReward.Result);
        Assert.Single(zwReward.Result);

        var zwRankReward = await PostDecodedAsync<object?[]>(client, "/api/zartum-war/1/ranking/getReward");
        Assert.NotNull(zwRankReward.Result);
        Assert.Equal(6, zwRankReward.Result.Length);

        var gpPartInfo = await GetDecodedAsync<object?[]>(client, "/api/grand-prix/get-participant-info");
        Assert.NotNull(gpPartInfo.Result);
        Assert.Single(gpPartInfo.Result);

        var gpGroupInfo = await GetDecodedAsync<object?[]>(client, "/api/grand-prix/get-group-info?tournamentGroup=1");
        Assert.NotNull(gpGroupInfo.Result);
        Assert.Equal(3, gpGroupInfo.Result.Length);

        var gpBattleInfo = await GetDecodedAsync<object?[]>(client, "/api/grand-prix/get-battle-info?uGrandPrixBattleCardId=1");
        Assert.NotNull(gpBattleInfo.Result);
        Assert.Equal(5, gpBattleInfo.Result.Length);
        Assert.Null(gpBattleInfo.Result[0]);
        var u1Chars = Assert.IsType<object?[]>(gpBattleInfo.Result[1]);
        Assert.NotEmpty(u1Chars);
        var gpChar = Assert.IsType<object?[]>(u1Chars[0]);
        Assert.Equal(5, gpChar.Length);
        Assert.Null(gpChar[1]);

        var gpProfile = await GetDecodedAsync<object?[]>(client, "/api/grand-prix/get-participant-profile?userCode=LOCALPRIV01");
        Assert.NotNull(gpProfile.Result);
        Assert.Equal(5, gpProfile.Result.Length);
        var gpUserProfile = Assert.IsType<object?[]>(gpProfile.Result[0]);
        Assert.Equal(21, gpUserProfile.Length);
        Assert.Null(gpUserProfile[4]);
    }

    [Fact]
    public async Task LifecycleMutatorsSurveySerialCodeSoundtrackAndCatchAllFallback_WorkCorrectly()
    {
        var logCapture = new CapturingLoggerProvider();
        using var factory = CreateFactory(loggerProvider: logCapture);
        using var client = factory.CreateClient();

        foreach (string url in new[]
        {
            "/api/account/login",
            "/api/Spoilers/1/accept",
            "/api/unlockFunction/1/openViewed",
            "/api/unlockFunction/1/tutorialViewed",
            "/api/tutorial/help/view",
            "/api/announcements/articleTabs/1/read",
        })
        {
            var res = await PostDecodedAsync<bool[]>(client, url);
            Assert.NotNull(res.Result);
            Assert.Single(res.Result);
            Assert.True(res.Result[0]);
        }

        var eventViewed = await GetDecodedAsync<bool[]>(client, "/api/event/1/setFirstViewed");
        Assert.NotNull(eventViewed.Result);
        Assert.Single(eventViewed.Result);
        Assert.True(eventViewed.Result[0]);

        var survey = await PostDecodedAsync<bool[]>(client, "/api/survey/open");
        Assert.NotNull(survey.Result);
        Assert.Single(survey.Result);
        Assert.False(survey.Result[0]);

        var serial = await PostDecodedAsync<object?[]>(client, "/api/serial-code/use?code=TESTCODE");
        Assert.NotNull(serial.Result);
        Assert.Equal(2, serial.Result.Length);

        var bgm = await GetDecodedAsync<long[]>(client, "/api/home/soundtrack/configuration");
        Assert.NotNull(bgm.Result);
        Assert.Empty(bgm.Result);

        // Catch-all fallback: POST mutators / read / accept / view -> BooleanResult [true], list routes -> []
        foreach (string mutatorUrl in new[]
        {
            "/api/unmapped/custom/action",
            "/api/unmapped/item/read",
            "/api/unmapped/terms/accept",
            "/api/unmapped/modal/view",
        })
        {
            var mutRes = await PostDecodedAsync<bool[]>(client, mutatorUrl);
            Assert.NotNull(mutRes.Result);
            Assert.Single(mutRes.Result);
            Assert.True(mutRes.Result[0]);
        }

        var listGetRes = await GetDecodedAsync<object?[]>(client, "/api/unmapped/items");
        Assert.NotNull(listGetRes.Result);
        Assert.Empty(listGetRes.Result);

        var listPostRes = await PostDecodedAsync<object?[]>(client, "/api/unmapped/items/list");
        Assert.NotNull(listPostRes.Result);
        Assert.Empty(listPostRes.Result);

        Assert.Contains(
            logCapture.Entries,
            e => e.Level == LogLevel.Warning &&
                 e.Message.Contains("[UnhandledApi]", StringComparison.Ordinal) &&
                 e.Message.Contains("/api/unmapped/custom/action", StringComparison.Ordinal));
    }
}
