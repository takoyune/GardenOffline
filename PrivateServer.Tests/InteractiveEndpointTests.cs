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

public class InteractiveEndpointTests : IDisposable
{
    private static readonly MessagePackSerializerOptions MsgPackOpts =
        MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance);

    private readonly string _tempDir;

    public InteractiveEndpointTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "mlgg_t3_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    private WebApplicationFactory<Program> CreateFactory(string? masterDataPath = null, string? savePathOverride = null)
    {
        string savePath = savePathOverride ?? Path.Combine(_tempDir, "private_save.json");
        string cacheDir = Path.Combine(_tempDir, "cache");
        string masterPath = masterDataPath ?? TestHelpers.WriteDefaultGachaMasterData(Path.Combine(_tempDir, "master_data.bin"));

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
    public async Task PartyMutationEndpoints_PersistCharactersMemoriesAndNameAcrossDiskReload()
    {
        string savePath = Path.Combine(_tempDir, "party_save.json");
        string masterPath = TestHelpers.WriteDefaultGachaMasterData(Path.Combine(_tempDir, "master_party.bin"));

        using (var factory = CreateFactory(masterPath, savePath))
        using (var client = factory.CreateClient())
        {
            var store = factory.Services.GetRequiredService<SaveStore>();
            SaveProfile profile = store.GetProfile();
            long partyId = profile.Parties.First(p => p.Type == 3).Id;
            long charId0 = profile.Characters[0].Id;
            long charId1 = profile.Characters[1].Id;

            // Swap characters into slots 1 and 2 via POST /api/party/{partyId}/characters
            object?[] charPayload =
            {
                new object?[]
                {
                    new object?[] { charId1, null, 1, null },
                    new object?[] { charId0, null, 2, null },
                    new object?[] { null, null, 3, null },
                    new object?[] { null, null, 4, null },
                    new object?[] { null, null, 5, null },
                    new object?[] { null, null, 6, null },
                }
            };
            HttpResponseMessage charResp = await PostMsgPackAsync(client, $"/api/party/{partyId}/characters", charPayload);
            charResp.EnsureSuccessStatusCode();
            var charEnv = ApiEnvelope.Decode<bool[]>(await charResp.Content.ReadAsByteArrayAsync());
            Assert.True(charEnv.Result![0]);

            // Rename party via POST /api/party/{partyId}/name?name=AlphaSquad
            HttpResponseMessage nameResp = await PostMsgPackAsync(client, $"/api/party/{partyId}/name?name=AlphaSquad", Array.Empty<object?>());
            nameResp.EnsureSuccessStatusCode();

            // Batch save memories via POST /api/party/save-parties
            object?[] batchPayload =
            {
                new object?[]
                {
                    new object?[]
                    {
                        partyId,
                        new object?[]
                        {
                            new object?[] { charId1, 10001L, 1, null },
                            new object?[] { charId0, 10002L, 2, null },
                        }
                    }
                }
            };
            HttpResponseMessage batchResp = await PostMsgPackAsync(client, "/api/party/save-parties", batchPayload);
            batchResp.EnsureSuccessStatusCode();
        }

        // Reload from disk with a fresh factory & check /api/data/user
        using (var reloadedFactory = CreateFactory(masterPath, savePath))
        using (var client = reloadedFactory.CreateClient())
        {
            HttpResponseMessage userResp = await client.GetAsync("/api/data/user");
            userResp.EnsureSuccessStatusCode();
            var userEnv = ApiEnvelope.Decode<List<object?[]>>(await userResp.Content.ReadAsByteArrayAsync());

            var partyRow = userEnv.Result!
                .Where(o => Convert.ToInt32(o[0]) == 68)
                .Select(o => (object?[])o[1]!)
                .First(p => p[3]?.ToString() == "AlphaSquad");
            long partyId = Convert.ToInt64(partyRow[0]);

            var pcRows = userEnv.Result!
                .Where(o => Convert.ToInt32(o[0]) == 69)
                .Select(o => (object?[])o[1]!)
                .Where(pc => Convert.ToInt64(pc[1]) == partyId)
                .ToList();
            Assert.Contains(pcRows, pc => pc.Length == 6 && Convert.ToInt32(pc[2]) == 1 && pc[3] is null && Convert.ToInt64(pc[4]) != 0L);

            var pmRows = userEnv.Result!
                .Where(o => Convert.ToInt32(o[0]) == 70)
                .Select(o => (object?[])o[1]!)
                .Where(pm => Convert.ToInt64(pm[1]) == partyId)
                .ToList();
            Assert.Contains(pmRows, pm => Convert.ToInt32(pm[2]) == 1 && Convert.ToInt64(pm[3]) == 10001L);
        }
    }

    [Fact]
    public async Task CharacterActuatorModuleAndLevelLinkUpgrades_PersistDeltasAcrossReload()
    {
        string savePath = Path.Combine(_tempDir, "prog_save.json");
        string masterPath = TestHelpers.WriteDefaultGachaMasterData(Path.Combine(_tempDir, "master_prog.bin"));

        long charId;
        long skillId;
        long actuatorId;
        long moduleId;
        int initialLevel;
        int initialRarity;
        int initialSkillLv;
        int initialActuatorLv;
        int initialModuleTier;
        int initialModuleLv;

        using (var factory = CreateFactory(masterPath, savePath))
        using (var client = factory.CreateClient())
        {
            SaveProfile profile = factory.Services.GetRequiredService<SaveStore>().GetProfile();
            CharacterRecord ch = profile.Characters[0];
            charId = ch.Id;
            initialLevel = ch.Level;
            initialRarity = ch.Rarity;
            CharacterSkillRecord sk = profile.CharacterSkills[0];
            skillId = sk.CharacterSkillMasterId;
            initialSkillLv = sk.Level;
            ActuatorRecord act = profile.Actuators[0];
            actuatorId = act.ActuatorMasterId;
            initialActuatorLv = act.Level;
            ModuleRecord mod = profile.Modules.First(m => m.CharacterId == charId);
            moduleId = mod.Id;
            initialModuleTier = mod.Tier;
            initialModuleLv = mod.Level;

            Assert.True((await PostMsgPackAsync(client, $"/api/character/{charId}/levelup?fromLevel={initialLevel}&toLevel={initialLevel + 5}", Array.Empty<object?>())).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, $"/api/character/rarity/activate/{charId}", new object?[] { Array.Empty<object?>() })).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, $"/api/character/skills/{charId}/{skillId}/levelup", Array.Empty<object?>())).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, $"/api/character/{charId}/operatingSystem/levelUp", Array.Empty<object?>())).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, $"/api/characters/{charId}/present", new object?[] { new object?[] { new object?[] { 10001L, 2 } } })).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, $"/api/actuators/{actuatorId}/levelUp", Array.Empty<object?>())).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, $"/api/modules/{moduleId}/level-up?toLevel={initialModuleLv + 3}", Array.Empty<object?>())).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, $"/api/modules/{moduleId}/tier-up", Array.Empty<object?>())).IsSuccessStatusCode);

            HttpResponseMessage gearResp = await PostMsgPackAsync(client, $"/api/modules/{moduleId}/gears/custom?moduleGearItemMasterId=1", Array.Empty<object?>());
            gearResp.EnsureSuccessStatusCode();
            var gearEnv = ApiEnvelope.Decode<object?[]>(await gearResp.Content.ReadAsByteArrayAsync());
            Assert.NotNull(gearEnv.Result);
            Assert.NotEmpty(gearEnv.Result);

            Assert.True((await PostMsgPackAsync(client, $"/api/account/user/profile", new object?[] { "CommanderX", "Updated Bio", true })).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, "/api/character/levelLink/open/11", Array.Empty<object?>())).IsSuccessStatusCode);
        }

        using (var reloaded = CreateFactory(masterPath, savePath))
        {
            SaveProfile profile = reloaded.Services.GetRequiredService<SaveStore>().GetProfile();
            CharacterRecord ch = profile.Characters.First(c => c.Id == charId);
            Assert.Equal(initialLevel + 5, ch.Level);
            Assert.Equal(initialRarity + 1, ch.Rarity);
            Assert.Equal(initialSkillLv + 1, profile.CharacterSkills.First(s => s.CharacterSkillMasterId == skillId).Level);
            Assert.Equal(initialActuatorLv + 1, profile.Actuators.First(a => a.ActuatorMasterId == actuatorId).Level);
            ModuleRecord mod = profile.Modules.First(m => m.Id == moduleId);
            Assert.Equal(initialModuleLv + 3, mod.Level);
            Assert.Equal(initialModuleTier + 1, mod.Tier);
            Assert.Equal("CommanderX", profile.User.Name);
            Assert.Equal("Updated Bio", profile.User.Comment);
        }
    }

    [Fact]
    public async Task GachaShopExchangeItemsVolunteersMiningMissionsLoginAndHome_PersistAcrossReload()
    {
        string savePath = Path.Combine(_tempDir, "econ_save.json");
        string masterPath = TestHelpers.WriteDefaultGachaMasterData(Path.Combine(_tempDir, "master_econ.bin"));

        using (var factory = CreateFactory(masterPath, savePath))
        using (var client = factory.CreateClient())
        {
            // 1. Gacha roll (detail 15 -> exists in WriteDefaultGachaMasterData) & wishList
            object?[] wishPayload = Enumerable.Repeat((object?)100301L, 18).ToArray();
            Assert.True((await PostMsgPackAsync(client, "/api/gachas/1/wishList", wishPayload)).IsSuccessStatusCode);

            HttpResponseMessage rollResp = await PostMsgPackAsync(client, "/api/gachas/15/roll", Array.Empty<object?>());
            rollResp.EnsureSuccessStatusCode();
            var rollEnv = ApiEnvelope.Decode<object?[]>(await rollResp.Content.ReadAsByteArrayAsync());
            Assert.Equal(3, rollEnv.Result!.Length);
            var received = Assert.IsType<object?[]>(rollEnv.Result[0]);
            Assert.NotEmpty(received);
            Assert.Equal(7, ((object?[])received[0]!).Length);

            // 2. Shop purchase + viewed, item consume, exchange
            HttpResponseMessage shopResp = await PostMsgPackAsync(client, "/api/shop/13/purchase", Array.Empty<object?>());
            shopResp.EnsureSuccessStatusCode();
            Assert.True((await PostMsgPackAsync(client, "/api/shop/13/viewed", Array.Empty<object?>())).IsSuccessStatusCode);

            HttpResponseMessage exResp = await PostMsgPackAsync(client, "/api/exchange/exchangeThing?mExchangeThingId=10001", new object?[] { 2 });
            exResp.EnsureSuccessStatusCode();

            long sampleItemId = factory.Services.GetRequiredService<SaveStore>().GetProfile().Items[0].ItemMasterId;
            int beforeStock = factory.Services.GetRequiredService<SaveStore>().GetProfile().Items[0].Stock;
            HttpResponseMessage consumeResp = await PostMsgPackAsync(client, "/api/items/consume", new object?[] { sampleItemId, 3, 0L });
            consumeResp.EnsureSuccessStatusCode();
            int afterStock = factory.Services.GetRequiredService<SaveStore>().GetProfile().Items.First(i => i.ItemMasterId == sampleItemId).Stock;
            Assert.Equal(beforeStock - 3, afterStock);

            // 3. Volunteers begin/endAll, Mining receive/skip, Missions claim, LoginBonus tryReceive
            SaveProfile prof = factory.Services.GetRequiredService<SaveStore>().GetProfile();
            long volId = prof.Volunteers[0].Id;
            long c1 = prof.Characters[0].Id;
            Assert.True((await PostMsgPackAsync(client, $"/api/volunteers/{volId}/begin?uCharacterId1={c1}", Array.Empty<object?>())).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, "/api/volunteers/endAll", Array.Empty<object?>())).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, "/api/mining/skip", Array.Empty<object?>())).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, "/api/mining/receive", Array.Empty<object?>())).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, "/api/missions/receive-all-current-rewards", new object?[] { 1, null, null })).IsSuccessStatusCode);

            HttpResponseMessage loginResp = await PostMsgPackAsync(client, "/api/loginBonuses/tryReceive", Array.Empty<object?>());
            loginResp.EnsureSuccessStatusCode();

            // 4. Home background, random setting, and soundtrack configuration
            object?[] homeBgPayload =
            {
                new object?[]
                {
                    new object?[] { 1, 2, 1L, 100301L, "{}", null, null, null, null, true, null }
                }
            };
            Assert.True((await PostMsgPackAsync(client, "/api/home/background/configuration", homeBgPayload)).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, "/api/home/random/configuration", new object?[] { true, 3 })).IsSuccessStatusCode);
            Assert.True((await PostMsgPackAsync(client, "/api/home/soundtrack/configuration", new object?[] { 5L, new long[] { 2L, 5L }, true })).IsSuccessStatusCode);
        }

        using (var reloaded = CreateFactory(masterPath, savePath))
        using (var client = reloaded.CreateClient())
        {
            SaveProfile profile = reloaded.Services.GetRequiredService<SaveStore>().GetProfile();
            Assert.Contains(profile.ShopProducts, s => s.ShopProductMasterId == 13L && s.BoughtCount >= 1);
            Assert.Contains(13L, profile.ViewedShopProductIds);
            Assert.Contains(profile.Gachas, g => g.GachaDetailMasterId == 15L);
            Assert.Equal(100301L, profile.GachaWishes.First(w => w.GachaMasterId == 1L).Aggressive1);
            Assert.Contains(profile.Volunteers, v => v.CompletedCount >= 1);

            HttpResponseMessage bgmGet = await client.GetAsync("/api/home/soundtrack/configuration");
            bgmGet.EnsureSuccessStatusCode();
            var bgmEnv = ApiEnvelope.Decode<long[]>(await bgmGet.Content.ReadAsByteArrayAsync());
            Assert.Equal(new long[] { 2L, 5L }, bgmEnv.Result);
        }
    }

    [Fact]
    public async Task HomeBgLz4_CostumeMerge_AndRarityPresent_WorkEndToEnd()
    {
        string savePath = Path.Combine(_tempDir, "present_save.json");
        string masterPath = TestHelpers.WriteDefaultGachaMasterData(Path.Combine(_tempDir, "master_present.bin"));

        using var factory = CreateFactory(masterPath, savePath);
        using var client = factory.CreateClient();

        // 1. Lz4BlockArray (ExtType 0x62) compressed request body on /api/home/background/configuration
        object?[] homeBgPayload =
        {
            new object?[]
            {
                new object?[] { 1, 2, 1L, 100301L, "{}", null, null, null, null, true, null }
            }
        };
        byte[] lz4Body = MessagePack.MessagePackSerializer.Serialize(
            homeBgPayload,
            ApiEnvelope.CompressedOptions);
        using var lz4Content = new ByteArrayContent(lz4Body);
        lz4Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/vnd.msgpack");
        HttpResponseMessage homeResp = await client.PostAsync("/api/home/background/configuration", lz4Content);
        homeResp.EnsureSuccessStatusCode();
        var homeEnv = ApiEnvelope.Decode<object?[]>(await homeResp.Content.ReadAsByteArrayAsync());
        Assert.NotEmpty(Assert.IsType<object?[]>(homeEnv.Present));

        // 2. Costume update returns CharacterBase (tag 119) in Present AND keeps all UnlockedCharacterBaseIds in /api/data/user
        HttpResponseMessage costumeResp = await PostMsgPackAsync(client, "/api/character/costume", new object?[] { 100L, 100301L, null });
        costumeResp.EnsureSuccessStatusCode();
        var costumeEnv = ApiEnvelope.Decode<object?[]>(await costumeResp.Content.ReadAsByteArrayAsync());
        Assert.Single(Assert.IsType<object?[]>(costumeEnv.Present));

        HttpResponseMessage userDataResp = await client.GetAsync("/api/data/user");
        userDataResp.EnsureSuccessStatusCode();
        var userDataEnv = ApiEnvelope.Decode<object?[][]>(await userDataResp.Content.ReadAsByteArrayAsync());
        var baseRows = userDataEnv.Result!.Where(r => Convert.ToInt32(r[0]) == SaveStore.CharacterBaseObjectTag).ToList();
        Assert.True(baseRows.Count >= 2, $"Expected all unlocked CharacterBases to remain emitted, got {baseRows.Count}");
        Assert.All(baseRows, row =>
        {
            object?[] dto = Assert.IsType<object?[]>(row[1]);
            Assert.NotNull(dto[2]); // CostumeCharacterMasterId populated so Character Portal renders every girl
        });

        // 3. Rarity / Limit break returns updated Character (tag 40) in Present and advances past SSR+ (6) to UR (7)
        HttpResponseMessage rarityResp = null!;
        for (int i = 0; i < 4; i++)
        {
            rarityResp = await client.PostAsync("/api/character/rarity/activate/100301", new ByteArrayContent(Array.Empty<byte>()));
            rarityResp.EnsureSuccessStatusCode();
        }
        var rarityEnv = ApiEnvelope.Decode<object?[]>(await rarityResp.Content.ReadAsByteArrayAsync());
        object?[] presentEntries = Assert.IsType<object?[]>(rarityEnv.Present);
        Assert.Single(presentEntries);
        SaveProfile updatedProfile = factory.Services.GetRequiredService<SaveStore>().GetProfile();
        Assert.Equal(7, updatedProfile.Characters.First(c => c.CharacterMasterId == 100301L).Rarity);
    }
}
