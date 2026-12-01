using System.Net.Http.Headers;
using MessagePack;
using MessagePack.Resolvers;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Tests;

public class BattleMazeAndArenaEndpointTests : IDisposable
{
    private static readonly MessagePackSerializerOptions MsgPackOpts =
        MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance);

    private readonly string _tempDir;

    public BattleMazeAndArenaEndpointTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "mlgg_t4_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private WebApplicationFactory<Program> CreateFactory(string? savePathOverride = null)
    {
        string savePath = savePathOverride ?? Path.Combine(_tempDir, "private_save.json");
        string cacheDir = Path.Combine(_tempDir, "cache");
        string masterPath = TestHelpers.WriteDefaultGachaMasterData(Path.Combine(_tempDir, "master_data.bin"));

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
                });
            });
        });
    }

    private static async Task<HttpResponseMessage> PostMsgPackAsync(HttpClient client, string url, object? payload)
    {
        byte[] bytes = MessagePackSerializer.Serialize(payload, MsgPackOpts);
        using var content = new ByteArrayContent(bytes);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/vnd.msgpack");
        return await client.PostAsync(url, content);
    }

    [Fact]
    public async Task BattleStartEndpoints_ReturnValidRealBattleResultAndAdvanceMoney()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        var store = factory.Services.GetRequiredService<SaveStore>();
        long partyId = store.GetProfile().Parties.First(p => p.Type == 3).Id;
        long beforeMoney = store.GetProfile().Currency.Money;

        foreach (string route in new[]
        {
            "/api/battle/start",
            "/api/battle/start-composite-tactic",
            "/api/battle/start-total-war",
            "/api/battle/start-debug",
            "/api/battle/start-debug-json",
        })
        {
            HttpResponseMessage resp = await PostMsgPackAsync(client, route, new object?[] { partyId, 10001L });
            resp.EnsureSuccessStatusCode();
            var env = ApiEnvelope.Decode<object?[]>(await resp.Content.ReadAsByteArrayAsync());
            Assert.Empty(env.Errors);
            Assert.NotNull(env.Result);
            Assert.Equal(7, env.Result.Length);
            Assert.True(Convert.ToBoolean(env.Result[3])); // IsSuccess

            var events = Assert.IsType<object?[]>(env.Result[0]);
            Assert.NotEmpty(events);
            var endEv = Assert.IsType<object?[]>(events[0]);
            Assert.Equal(8, Convert.ToInt32(endEv[0])); // BattleEndedEvent

            var battleRes = Assert.IsType<object?[]>(env.Result[1]);
            Assert.Equal(2, battleRes.Length);
            Assert.True(Convert.ToBoolean(battleRes[0])); // IsWin
        }

        Assert.True(store.GetProfile().Currency.Money > beforeMoney);
        Assert.True((await PostMsgPackAsync(client, "/api/locations/10001/viewChangeStage", Array.Empty<object?>())).IsSuccessStatusCode);
    }

    [Fact]
    public async Task MazeEndpoints_SupportFullOfflineLifecycle()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        long partyId = factory.Services.GetRequiredService<SaveStore>().GetProfile().Parties.First(p => p.Type == 14).Id;

        // 1. Query idle state -> NoActiveMaze (Phase=1)
        HttpResponseMessage idleResp = await PostMsgPackAsync(client, "/api/maze/1", Array.Empty<object?>());
        idleResp.EnsureSuccessStatusCode();
        var idleEnv = ApiEnvelope.Decode<object?[]>(await idleResp.Content.ReadAsByteArrayAsync());
        Assert.Equal(14, idleEnv.Result!.Length);
        Assert.Equal(1, Convert.ToInt32(idleEnv.Result[1]));

        // 2. Start maze -> RouteSelection (Phase=2)
        HttpResponseMessage startResp = await PostMsgPackAsync(client, "/api/maze/1/start", new object?[] { partyId, 1 });
        startResp.EnsureSuccessStatusCode();
        var startEnv = ApiEnvelope.Decode<object?[]>(await startResp.Content.ReadAsByteArrayAsync());
        Assert.Equal(14, startEnv.Result!.Length);
        Assert.Equal(2, Convert.ToInt32(startEnv.Result[1]));

        // 3. Command GoNext (union 1) -> advances step; Cancel (union 6) -> NoActiveMaze (Phase=1)
        HttpResponseMessage nextResp = await PostMsgPackAsync(client, "/api/maze/1/command", new object?[] { new object?[] { 1 } });
        nextResp.EnsureSuccessStatusCode();
        var nextEnv = ApiEnvelope.Decode<object?[]>(await nextResp.Content.ReadAsByteArrayAsync());
        var progress = Assert.IsType<object?[]>(nextEnv.Result![11]);
        Assert.Equal(2, Convert.ToInt32(progress[0]));

        HttpResponseMessage cancelResp = await PostMsgPackAsync(client, "/api/maze/1/command", new object?[] { new object?[] { 6 } });
        cancelResp.EnsureSuccessStatusCode();
        var cancelEnv = ApiEnvelope.Decode<object?[]>(await cancelResp.Content.ReadAsByteArrayAsync());
        Assert.Equal(1, Convert.ToInt32(cancelEnv.Result![1]));

        // 4. Supporting endpoints: combatPowers, clears, query, editAfflictions
        Assert.True((await PostMsgPackAsync(client, "/api/maze/combatPowers", Array.Empty<object?>())).IsSuccessStatusCode);
        Assert.True((await client.GetAsync("/api/maze/1/clears")).IsSuccessStatusCode);
        Assert.True((await PostMsgPackAsync(client, "/api/maze/1/editAfflictions", new object?[] { Array.Empty<object?>() })).IsSuccessStatusCode);
        HttpResponseMessage queryResp = await PostMsgPackAsync(client, "/api/maze/1/query", new object?[] { new object?[] { 0, Array.Empty<object?>() } });
        queryResp.EnsureSuccessStatusCode();
        var queryEnv = ApiEnvelope.Decode<object?[]>(await queryResp.Content.ReadAsByteArrayAsync());
        Assert.NotNull(queryEnv.Result);
    }

    [Fact]
    public async Task MgBattleEndpoints_ReturnOpponentsAndExecutePvpBattle()
    {
        using var factory = CreateFactory();
        using var client = factory.CreateClient();

        HttpResponseMessage oppResp = await PostMsgPackAsync(client, "/api/mg-battle/decide-opponents", Array.Empty<object?>());
        oppResp.EnsureSuccessStatusCode();
        var oppEnv = ApiEnvelope.Decode<object?[]>(await oppResp.Content.ReadAsByteArrayAsync());
        Assert.Empty(oppEnv.Errors);
        var parties = Assert.IsType<object?[]>(oppEnv.Result![0]);
        Assert.Equal(3, parties.Length);
        var firstEntry = Assert.IsType<object?[]>(parties[0]);
        var opponent = Assert.IsType<object?[]>(firstEntry[0]);
        Assert.Equal(9, opponent.Length);
        long oppId = Convert.ToInt64(opponent[0]);

        HttpResponseMessage chgResp = await PostMsgPackAsync(client, $"/api/mg-battle/change-opponent?uMgBattleOpponentId={oppId}&opponentSelectType=1", Array.Empty<object?>());
        chgResp.EnsureSuccessStatusCode();

        HttpResponseMessage startResp = await PostMsgPackAsync(client, $"/api/mg-battle/start?uMgBattleOpponentId={oppId}", Array.Empty<object?>());
        startResp.EnsureSuccessStatusCode();
        var startEnv = ApiEnvelope.Decode<object?[]>(await startResp.Content.ReadAsByteArrayAsync());
        Assert.Equal(7, startEnv.Result!.Length);
        Assert.True(Convert.ToBoolean(startEnv.Result[3])); // IsSuccess
        var mgResult = Assert.IsType<object?[]>(startEnv.Result[5]);
        Assert.Equal(5, mgResult.Length);

        Assert.True((await PostMsgPackAsync(client, "/api/mg-battle/change-event-entry?isEventEntryGranted=true", Array.Empty<object?>())).IsSuccessStatusCode);
    }
}
