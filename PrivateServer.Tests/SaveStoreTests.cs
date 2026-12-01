using System.IO.Compression;
using System.Text.Json;
using MessagePack;
using MessagePack.Resolvers;
using PrivateServer.Codec;
using PrivateServer.State;

namespace PrivateServer.Tests;

public class SaveStoreTests : IDisposable
{
    private readonly string _tempDir;

    public SaveStoreTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "mlgg_priv_tests_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tempDir))
        {
            Directory.Delete(_tempDir, recursive: true);
        }
    }

    [Fact]
    public void SaveStore_CreatesSyntheticUser_WhenSaveFileDoesNotExist()
    {
        string savePath = Path.Combine(_tempDir, "private_save.json");

        var store = new SaveStore(savePath);
        SaveProfile profile = store.GetProfile();

        Assert.True(File.Exists(savePath));
        Assert.Equal(999999L, profile.User.Id);
        Assert.Equal("Commander", profile.User.Name);
        Assert.Equal("LOCALPRIV01", profile.User.Code);
        Assert.Equal(2L, profile.User.WorldMasterId);
        Assert.Equal(50, profile.User.PlayerRank);
        Assert.Equal(99999999L, profile.Currency.Money);
        Assert.Equal(999999L, profile.Currency.FreeGem);

        List<object?[]> objects = store.GetUserDataObjects();
        object?[] userEntry = Assert.Single(objects, o => Convert.ToInt32(o[0]) == 0);
        var userPayload = Assert.IsType<object?[]>(userEntry[1]);
        Assert.Equal(13, userPayload.Length);
        Assert.Equal(999999L, Convert.ToInt64(userPayload[0]));
        Assert.Equal("LOCALPRIV01", userPayload[8]?.ToString());
    }

    [Fact]
    public void UnlockAllBuilder_UnlocksAllCharactersAndEpisodes_WithoutDuplicates()
    {
        var masterObjects = new List<object?>
        {
            // CharacterBaseMaster (tag 41)
            new object?[] { 41, new object?[] { 100L, "Meru Momozono" } },
            new object?[] { 41, new object?[] { 100L, "Meru Momozono" } }, // duplicate
            // CharacterMaster (tag 53)
            new object?[] { 53, new object?[] { 100201L, 100L, true, "Clumsy Future Ace", 1, 3 } },
            new object?[] { 53, new object?[] { 100201L, 100L, true, "Clumsy Future Ace", 1, 3 } }, // duplicate
            new object?[] { 53, new object?[] { 100301L, 100L, false, "Sirius Sugar's Ace", 2, 5 } },
            // EpisodeMaster (tag 8)
            new object?[] { 8, new object?[] { 100001L, 100001L, "Prologue Ep. 1", "Farewell", 1 } },
            new object?[] { 8, new object?[] { 100001L, 100001L, "Prologue Ep. 1", "Farewell", 1 } }, // duplicate
            new object?[] { 8, new object?[] { 100002L, 100001L, "Prologue Ep. 2", "Awakening", 2 } },
            // CharacterEpisodeUnlockConditionMaster (tag 104)
            new object?[] { 104, new object?[] { 100201L, 100201L, 400001L, 10 } },
            new object?[] { 104, new object?[] { 100201L, 100201L, 100002L, 10 } }, // overlaps EpisodeMaster 100002
        };

        var profile = SaveProfile.CreateSyntheticDefault();
        UnlockAllBuilder.PopulateFromObjects(profile, masterObjects);

        Assert.Equal(2, profile.Characters.Count);
        Assert.Contains(profile.Characters, c => c.CharacterMasterId == 100201L && c.Rarity == 3);
        Assert.Contains(profile.Characters, c => c.CharacterMasterId == 100301L && c.Rarity == 5);

        Assert.Equal(3, profile.Episodes.Count);
        Assert.Contains(profile.Episodes, e => e.EpisodeMasterId == 100001L && e.IsRead);
        Assert.Contains(profile.Episodes, e => e.EpisodeMasterId == 100002L && e.IsRead);
        Assert.Contains(profile.Episodes, e => e.EpisodeMasterId == 400001L && e.IsRead);

        Assert.Single(profile.UnlockedCharacterBaseIds);
        Assert.Equal(100L, profile.UnlockedCharacterBaseIds[0]);
    }

    [Fact]
    public void SaveStore_PersistsMarkEpisodeRead_AcrossReloadFromDisk()
    {
        string savePath = Path.Combine(_tempDir, "private_save.json");

        var store1 = new SaveStore(savePath);
        EpisodeRecord marked = store1.MarkEpisodeRead(400099L, 7001L);
        Assert.Equal(400099L, marked.EpisodeMasterId);
        Assert.True(marked.IsRead);
        Assert.Equal(7001L, marked.LocationId);

        // Reload from disk into a fresh SaveStore instance
        var store2 = new SaveStore(savePath);
        SaveProfile reloaded = store2.GetProfile();
        EpisodeRecord ep = Assert.Single(reloaded.Episodes, e => e.EpisodeMasterId == 400099L);
        Assert.True(ep.IsRead);
        Assert.Equal(7001L, ep.LocationId);
    }

    [Fact]
    public void SaveStore_StripsLiveTokensAndSecrets_WhenLoadedFromSnapshot()
    {
        string savePath = Path.Combine(_tempDir, "private_save.json");
        string snapshotJson = JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["AccessToken"] = "live-jwt-secret",
            ["Token"] = new Dictionary<string, object?> { ["Value"] = "live-bearer-token" },
            ["GuestUpgradeToken"] = "live-guest-token",
            ["GameAccountId"] = "live-account-id",
            ["User"] = new Dictionary<string, object?>
            {
                ["Id"] = 123456L,
                ["Name"] = "LivePlayer",
                ["Code"] = "LIVEUSER99",
                ["PlayerRank"] = 25,
                ["WorldMasterId"] = 2L
            },
            ["Currency"] = new Dictionary<string, object?>
            {
                ["Money"] = 500L,
                ["FreeGem"] = 100L
            }
        });
        File.WriteAllText(savePath, snapshotJson);

        var store = new SaveStore(savePath);
        SaveProfile profile = store.GetProfile();

        // Synthetic local identity enforced; no live tokens persisted on disk
        Assert.Equal(999999L, profile.User.Id);
        Assert.Equal("LOCALPRIV01", profile.User.Code);

        string persisted = File.ReadAllText(savePath);
        Assert.DoesNotContain("live-jwt-secret", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("live-bearer-token", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("live-guest-token", persisted, StringComparison.Ordinal);
        Assert.DoesNotContain("live-account-id", persisted, StringComparison.Ordinal);
    }

    [Fact]
    public void SaveStore_WithMasterDataFile_UnlocksAndEncodesUserDataObjects()
    {
        string savePath = Path.Combine(_tempDir, "private_save.json");
        string masterPath = Path.Combine(_tempDir, "master_data.bin");

        var masterRows = new List<object?[]>
        {
            new object?[] { 41, new object?[] { 100L, "Meru Momozono" } },
            new object?[] { 53, new object?[] { 100201L, 100L, true, "Clumsy Future Ace", 1, 3 } },
            new object?[] { 8, new object?[] { 100001L, 100001L, "Prologue Ep. 1", "Farewell", 1 } },
            new object?[] { 104, new object?[] { 100201L, 100201L, 400001L, 10 } },
        };
        var package = new object[] { masterRows, "1.0.0-test" };
        byte[] msgpackBytes = MessagePackSerializer.Serialize(
            package,
            MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance));

        using (var fs = File.Create(masterPath))
        using (var gzip = new GZipStream(fs, CompressionLevel.Fastest))
        {
            gzip.Write(msgpackBytes, 0, msgpackBytes.Length);
        }

        var store = new SaveStore(savePath, masterPath);
        SaveProfile profile = store.GetProfile();

        Assert.Equal("1.0.0-test", profile.MasterDataVersion);
        Assert.Single(profile.Characters);
        Assert.Equal(2, profile.Episodes.Count);

        List<object?[]> userObjects = store.GetUserDataObjects();
        byte[] encoded = ApiEnvelope.Encode(ApiResponse<List<object?[]>>.Ok(userObjects));
        ApiResponse<List<object?[]>> decoded = ApiEnvelope.Decode<List<object?[]>>(encoded);

        Assert.Empty(decoded.Errors);
        Assert.NotNull(decoded.Result);

        // Verify expected IDataObject tags and exact payload lengths match upgrade_dto_specs.json / live_user_data_final.json
        AssertAllEmittedDataObjectSchemasValid(decoded.Result);
        Assert.All(decoded.Result, entry =>
        {
            int tag = Convert.ToInt32(entry[0]);
            var payload = Assert.IsType<object?[]>(entry[1]);
            if (tag == 162) // ShopProduct.BoughtDate is non-nullable DateTimeOffset
            {
                Assert.NotNull(payload[2]);
            }
        });
        Assert.Contains(decoded.Result, o => Convert.ToInt32(o[0]) == SaveStore.CharacterObjectTag);
        Assert.Contains(decoded.Result, o => Convert.ToInt32(o[0]) == SaveStore.CharacterBaseObjectTag);
        Assert.Contains(decoded.Result, o => Convert.ToInt32(o[0]) == SaveStore.EpisodeObjectTag);
    }

    private static readonly IReadOnlyDictionary<int, int> ExpectedDataObjectLengths = new Dictionary<int, int>
    {
        [0] = 13,   // User
        [1] = 5,    // UserThumbnail
        [3] = 12,   // HomeBackgroundConfigurationSlot
        [4] = 3,    // HomeSoundtrackConfiguration
        [7] = 3,    // Episode
        [18] = 4,   // Item
        [20] = 2,   // HomeBackground
        [22] = 2,   // HomeSoundtrack
        [23] = 3,   // Trophy
        [24] = 2,   // ThumbnailFrame
        [26] = 3,   // Currency
        [33] = 3,   // Actuator
        [36] = 7,   // Volunteer
        [38] = 3,   // Memory
        [40] = 10,  // Character
        [45] = 3,   // MiningMinute
        [47] = 5,   // MiningBonus
        [55] = 4,   // CharacterSkill
        [60] = 5,   // LevelLink
        [62] = 5,   // LevelLinkSlot
        [68] = 4,   // Party
        [69] = 6,   // PartyCharacter
        [70] = 4,   // PartyMemory
        [75] = 6,   // Location
        [81] = 4,   // ExchangeThing
        [85] = 2,   // Simulation
        [101] = 9,  // Mission
        [102] = 3,  // MissionPoint
        [117] = 7,  // LoginBonus
        [118] = 4,  // LoginBonusCollection
        [119] = 4,  // CharacterBase
        [124] = 3,  // GachaStep
        [125] = 21, // GachaWish
        [133] = 6,  // MazeBonus
        [140] = 3,  // LevelLinkSyncLevel
        [146] = 2,  // Tutorial
        [151] = 3,  // MazeMission
        [162] = 4,  // ShopProduct
        [167] = 4,  // Tactic
        [168] = 3,  // TacticDayResult
        [176] = 4,  // TacticCycleQuest
        [180] = 3,  // Flash
        [181] = 5,  // VipRank
        [182] = 2,  // ViewedShopProduct
        [190] = 3,  // HomeBackgroundConfiguration
        [192] = 5,  // Maze
        [196] = 7,  // TypeEquipment
        [202] = 3,  // SpotAreaOpen
        [203] = 2,  // SpotMeeting
        [204] = 3,  // SpotDaily
        [206] = 3,  // SpotCharacter
        [207] = 3,  // Gacha
        [225] = 5,  // Module
        [230] = 6,  // Mining
        [232] = 3,  // UnlockFunction
        [239] = 5,  // GradualMissionGroup
        [267] = 2,  // SerialCodeStatus
        [269] = 2,  // UnlockFunctionTutorial
        [272] = 6,  // Account
        [280] = 3,  // EventGroup
        [283] = 4,  // RegistrationLimitedShopProduct
        [295] = 3,  // SdCharacter
        [297] = 2,  // ChapterActivate
    };

    private static void AssertAllEmittedDataObjectSchemasValid(IEnumerable<object?[]> objects)
    {
        foreach (object?[] entry in objects)
        {
            Assert.True(entry.Length >= 2, "IDataObject entry must be [tag, payload].");
            int tag = Convert.ToInt32(entry[0]);
            var payload = Assert.IsType<object?[]>(entry[1]);
            Assert.True(
                ExpectedDataObjectLengths.TryGetValue(tag, out int expectedLen),
                $"Unexpected IDataObject tag {tag} without registered schema length.");
            Assert.Equal(expectedLen, payload.Length);
        }
    }

    [Fact]
    public void SaveStore_EmitsSchemaAccurateParties_WithCharacterIdAtIndex4_AndAllPartyTypes()
    {
        string savePath = Path.Combine(_tempDir, "private_save.json");
        string masterPath = Path.Combine(_tempDir, "master_data.bin");

        var masterRows = new List<object?[]>
        {
            new object?[] { 41, new object?[] { 100L, "Meru Momozono" } },
            new object?[] { 53, new object?[] { 100201L, 100L, true, "Clumsy Future Ace", 1, 3, 2, 1 } },
            new object?[] { 37, new object?[] { 10001L, "Memory 1" } },
        };
        WriteMasterFile(masterPath, masterRows, "1.0.0-party");

        var store = new SaveStore(savePath, masterPath);
        List<object?[]> objects = store.GetUserDataObjects();

        AssertAllEmittedDataObjectSchemasValid(objects);

        // Party (tag 68): covers PartyTypes [1, 2 (orders 2..11), 3..10, 12..18]
        var parties = objects
            .Where(o => Convert.ToInt32(o[0]) == 68)
            .Select(o => (object?[])o[1]!)
            .ToList();

        Assert.Contains(parties, p => Convert.ToInt32(p[1]) == 1 && Convert.ToInt32(p[2]) == 1);
        for (int order = 2; order <= 11; order++)
        {
            Assert.Contains(parties, p => Convert.ToInt32(p[1]) == 2 && Convert.ToInt32(p[2]) == order);
        }
        int[] singlePartyTypes = { 3, 4, 5, 6, 7, 8, 9, 10, 12, 13, 14, 15, 16, 17, 18 };
        foreach (int partyType in singlePartyTypes)
        {
            Assert.Contains(parties, p => Convert.ToInt32(p[1]) == partyType && Convert.ToInt32(p[2]) == 1);
        }

        // PartyCharacter (tag 69): 6 elements [Id, PartyId, Position, null, CharacterId, null]
        var partyChars = objects
            .Where(o => Convert.ToInt32(o[0]) == 69)
            .Select(o => (object?[])o[1]!)
            .ToList();
        Assert.NotEmpty(partyChars);
        foreach (object?[] pc in partyChars)
        {
            Assert.Equal(6, pc.Length);
            Assert.Null(pc[3]);
            Assert.Null(pc[5]);
        }
        Assert.Contains(partyChars, pc => Convert.ToInt32(pc[2]) == 1 && pc[4] is not null && Convert.ToInt64(pc[4]) == 100201L);

        // PartyMemory (tag 70): 4 elements [Id, PartyId, Position, MemoryId]
        var partyMemories = objects
            .Where(o => Convert.ToInt32(o[0]) == 70)
            .Select(o => (object?[])o[1]!)
            .ToList();
        Assert.NotEmpty(partyMemories);
        Assert.Contains(partyMemories, pm => Convert.ToInt32(pm[2]) == 1 && pm[3] is not null && Convert.ToInt64(pm[3]) == 10001L);
    }

    [Fact]
    public void SaveStore_EmitsAllRequiredGameplayTags_WithValidMasterHydrationAndSafeFallbacks()
    {
        string savePath = Path.Combine(_tempDir, "private_save.json");
        string masterPath = Path.Combine(_tempDir, "master_data.bin");

        var masterRows = new List<object?[]>
        {
            // CharacterBases (tag 41) & Characters across all 6 attributes (tag 53: r[5]=Rarity, r[6]=Type, r[7]=Attribute)
            new object?[] { 41, new object?[] { 100L, "Meru" } },
            new object?[] { 53, new object?[] { 100301L, 100L, false, "Aggro", 1, 5, 3, 1 } },
            new object?[] { 53, new object?[] { 101201L, 100L, false, "Smart", 2, 5, 1, 2 } },
            new object?[] { 53, new object?[] { 102201L, 100L, false, "Shy", 3, 5, 2, 3 } },
            new object?[] { 53, new object?[] { 103201L, 100L, false, "Cute", 4, 5, 1, 4 } },
            new object?[] { 53, new object?[] { 100302L, 100L, false, "Comical", 5, 5, 3, 5 } },
            new object?[] { 53, new object?[] { 110303L, 100L, false, "Clever", 6, 5, 2, 6 } },
            // CharacterSkillMaster (tag 56)
            new object?[] { 56, new object?[] { 1003011L, 100301L, 110003L } },
            // ModuleMaster (tag 218): [Id, Type, Order, Name, ...]
            new object?[] { 218, new object?[] { 11L, 1, 1, "HP Module", 1 } },
            new object?[] { 218, new object?[] { 21L, 2, 1, "HP Module", 1 } },
            new object?[] { 218, new object?[] { 31L, 3, 1, "HP Module", 1 } },
            // ItemMaster (tag 17)
            new object?[] { 17, new object?[] { 10001L, 1, 1, "Upgrade Kit", "Desc", 999999999 } },
            // ActuatorMaster (tag 28)
            new object?[] { 28, new object?[] { 1L, 1, null, 1 } },
            // VolunteerMaster (tag 34)
            new object?[] { 34, new object?[] { 1001L, 1, 30, 2 } },
            // MiningBonusMaster (tag 46)
            new object?[] { 46, new object?[] { 1L, 1, null, 0.1f } },
            // ExchangeThingMaster (tag 82)
            new object?[] { 82, new object?[] { 10001L, 1000L } },
            // MissionMaster (tag 98) & MissionStageMaster (tag 99) & MissionPointMaster (tag 100)
            new object?[] { 98, new object?[] { 100001L, "", "Clear quests", null, null, null, 1, 1 } },
            new object?[] { 99, new object?[] { 1000011L, 100001L, 1, 1 } },
            new object?[] { 100, new object?[] { 1L, 1, true } },
            // LoginBonusMaster (tag 110)
            new object?[] { 110, new object?[] { 1015L, "Monthly", 1, 1 } },
            // GachaMaster (tag 121): len >= 15, index 14 = GachaWishMasterId
            new object?[] { 121, new object?[] { 1L, 1, "Standard", "", null, null, 7000, "1", "1", 1004, null, 2, false, null, 1L, 65531 } },
            new object?[] { 122, new object?[] { 13L, 1L, null, 3, 10 } },
            // MazeBonusMaster (tag 138)
            new object?[] { 138, new object?[] { 1L, 1, "HP", "Desc", "icon", 1, 1, null, 1.0f } },
            new object?[] { 138, new object?[] { 13L, 1, "CRT", "Desc", "icon", 5, 1, 0.1f, null } },
            // TypeEquipmentMaster (tag 139)
            new object?[] { 139, new object?[] { 11L, 1, 1, "Phys Sensor" } },
            // ShopProductMaster (tag 156): normal (cat 4) and registration-limited (cat 12)
            new object?[] { 156, new object?[] { 13L, 4, 1, 0, "Daily Free" } },
            new object?[] { 156, new object?[] { 63L, 12, 10, 0, "Welcome Pack" } },
            // TacticMaster (tag 164) & TacticCycleQuestMaster (tag 170)
            new object?[] { 164, new object?[] { 15L, 12001L, "Season 15" } },
            new object?[] { 170, new object?[] { 1L, 15, 400006L, 1, 1 } },
            new object?[] { 170, new object?[] { 6L, 15, 400011L, 2, 1 } },
            new object?[] { 170, new object?[] { 16L, 15, 400001L, 4, 1 } },
            // FlashMaster (tag 179)
            new object?[] { 179, new object?[] { 1003L, 1, 24, 1 } },
            // MazeMissionMaster (tag 186) & MazeMaster (tag 193)
            new object?[] { 186, new object?[] { 10001L, 1 } },
            new object?[] { 193, new object?[] { 1L, "60010", 300101L, "Maze", 1 } },
            // UnlockFunctionMaster (tag 197)
            new object?[] { 197, new object?[] { 3L, "Tactic" } },
            // SpotAreaMaster (tag 199) & SpotCharacterMaster (tag 201)
            new object?[] { 199, new object?[] { 1L, "Hiiragi" } },
            new object?[] { 201, new object?[] { 1003011L, 100, 100301L } },
            // GradualMissionGroupMaster (tag 237)
            new object?[] { 237, new object?[] { 1L, "Beginner" } },
            // TrophyMaster (tag 27) & SdCharacterMaster (tag 294)
            new object?[] { 27, new object?[] { 10011L, "Trophy 1" } },
            new object?[] { 294, new object?[] { 2L, 2, "PICO" } },
        };
        WriteMasterFile(masterPath, masterRows, "1.0.0-full");

        var store = new SaveStore(savePath, masterPath);
        List<object?[]> objects = store.GetUserDataObjects();

        AssertAllEmittedDataObjectSchemasValid(objects);

        int[] requiredTags =
        {
            18, 23, 33, 36, 47, 55, 68, 69, 70, 81, 101, 102,
            117, 118, 124, 125, 133, 151, 162, 167, 168, 176, 180, 181,
            182, 196, 202, 203, 204, 206, 207, 225, 239, 269, 283, 295,
        };
        foreach (int tag in requiredTags)
        {
            Assert.Contains(objects, o => Convert.ToInt32(o[0]) == tag);
        }

        // Verify Tactic (167) and TacticCycleQuest (176) match active TacticMaster 15
        object?[] tactic = (object?[])Assert.Single(objects, o => Convert.ToInt32(o[0]) == 167)[1]!;
        Assert.Equal(15L, Convert.ToInt64(tactic[1]));
        var cycleQuests = objects.Where(o => Convert.ToInt32(o[0]) == 176).Select(o => (object?[])o[1]!).ToList();
        Assert.NotEmpty(cycleQuests);
        Assert.All(cycleQuests, cq => Assert.Equal(15L, Convert.ToInt64(cq[1])));

        // Verify GachaWish (125) has length 21 and populated attribute slots from unlocked characters
        object?[] gachaWish = (object?[])Assert.Single(objects, o => Convert.ToInt32(o[0]) == 125)[1]!;
        Assert.Equal(21, gachaWish.Length);
        Assert.Equal(1L, Convert.ToInt64(gachaWish[1]));
        Assert.True(Convert.ToBoolean(gachaWish[2]));
        Assert.Equal(100301L, Convert.ToInt64(gachaWish[3]));  // Aggressive1
        Assert.Equal(101201L, Convert.ToInt64(gachaWish[7]));  // Smart1
        Assert.Equal(102201L, Convert.ToInt64(gachaWish[11])); // Shy1
        Assert.Equal(103201L, Convert.ToInt64(gachaWish[15])); // Cute1
        Assert.Equal(100302L, Convert.ToInt64(gachaWish[19])); // Comical1
        Assert.Equal(110303L, Convert.ToInt64(gachaWish[20])); // Clever1

        // Verify RegistrationLimitedShopProduct (283) includes category-12 shop product 63
        Assert.Contains(objects, o => Convert.ToInt32(o[0]) == 283 && Convert.ToInt64(((object?[])o[1]!)[1]) == 63L);

        // Verify fallback mode (no master file at all) also emits valid schemas for all key tags
        string fallbackSavePath = Path.Combine(_tempDir, "fallback_save.json");
        var fallbackStore = new SaveStore(fallbackSavePath);
        List<object?[]> fallbackObjects = fallbackStore.GetUserDataObjects();
        AssertAllEmittedDataObjectSchemasValid(fallbackObjects);
        Assert.Contains(fallbackObjects, o => Convert.ToInt32(o[0]) == 167);
        Assert.Contains(fallbackObjects, o => Convert.ToInt32(o[0]) == 176);
        Assert.Contains(fallbackObjects, o => Convert.ToInt32(o[0]) == 168);
        Assert.Contains(fallbackObjects, o => Convert.ToInt32(o[0]) == 125);
        Assert.Contains(fallbackObjects, o => Convert.ToInt32(o[0]) == 181);
    }

    [Fact]
    public void SaveStore_UpdateProfile_PersistsMutableStateAcrossReload()
    {
        string savePath = Path.Combine(_tempDir, "mutable_save.json");
        var store1 = new SaveStore(savePath);

        store1.UpdateProfile(p =>
        {
            p.Currency.FreeGem = 12345L;
            p.Items.Add(new ItemRecord(9001L, 30001L, 50, 50));
            return true;
        });

        var store2 = new SaveStore(savePath);
        SaveProfile reloaded = store2.GetProfile();
        Assert.Equal(12345L, reloaded.Currency.FreeGem);
        Assert.Contains(reloaded.Items, i => i.ItemMasterId == 30001L && i.Stock == 50);

        // Verify HomeBackgroundConfigurationSlot (tag 3) emits 10 slots: 1..5 IsAdult=true, 6..10 IsAdult=false
        var bgSlots = store2.GetUserDataObjects()
            .Where(o => Convert.ToInt32(o[0]) == 3)
            .Select(o => (object?[])o[1]!)
            .ToList();
        Assert.Equal(10, bgSlots.Count);
        for (int i = 0; i < 10; i++)
        {
            Assert.Equal(i + 1, Convert.ToInt32(bgSlots[i][1]));
            Assert.Equal(i < 5, Convert.ToBoolean(bgSlots[i][10]));
        }
    }

    [Fact]
    public void SaveStore_UpgradesFallbackSaveWithMasterData_PopulatesPartyCharactersAndMissingTacticCycleGroups()
    {
        string savePath = Path.Combine(_tempDir, "upgrade_save.json");
        string masterPath = Path.Combine(_tempDir, "upgrade_master.bin");

        // 1. Seed without master_data.bin (fallback mode)
        var fallbackStore = new SaveStore(savePath);
        SaveProfile fallbackProfile = fallbackStore.GetProfile();
        Assert.All(fallbackProfile.PartyCharacters, pc => Assert.Null(pc.CharacterId));
        Assert.DoesNotContain(fallbackProfile.TacticCycleQuests, cq => cq.GroupNumber == 3);

        // 2. Re-open with master_data.bin containing characters, memories, and tactic cycle groups 1..4
        var masterRows = new List<object?[]>
        {
            new object?[] { 41, new object?[] { 100L, "Meru" } },
            new object?[] { 53, new object?[] { 100201L, 100L, true, "Meru Ace", 1, 3, 2, 1 } },
            new object?[] { 37, new object?[] { 10001L, "Memory 1" } },
            new object?[] { 164, new object?[] { 15L, 12001L, "Season 15" } },
            new object?[] { 170, new object?[] { 1L, 15, 400006L, 1, 1 } },
            new object?[] { 170, new object?[] { 6L, 15, 400011L, 2, 1 } },
            new object?[] { 170, new object?[] { 11L, 15, 400016L, 3, 1 } },
            new object?[] { 170, new object?[] { 16L, 15, 400001L, 4, 1 } },
        };
        WriteMasterFile(masterPath, masterRows, "1.0.0-upgrade");

        var upgradedStore = new SaveStore(savePath, masterPath);
        SaveProfile upgraded = upgradedStore.GetProfile();

        Assert.Contains(upgraded.PartyCharacters, pc => pc.Position == 1 && pc.CharacterId == 100201L);
        Assert.Contains(upgraded.PartyMemories, pm => pm.Position == 1 && pm.MemoryId == 10001L);
        for (int group = 1; group <= 4; group++)
        {
            Assert.Contains(upgraded.TacticCycleQuests, cq => cq.TacticMasterId == 15L && cq.GroupNumber == group);
        }
    }

    [Fact]
    public void UnlockAllBuilder_MatchesModuleMasterByCharacterType()
    {
        var masterObjects = new List<object?>
        {
            new object?[] { 53, new object?[] { 100101L, 100L, true, "Phys Char", 1, 3, 1, 1 } },
            new object?[] { 53, new object?[] { 100201L, 100L, true, "EN Char", 2, 3, 2, 1 } },
            new object?[] { 53, new object?[] { 100301L, 100L, true, "Agile Char", 3, 5, 3, 1 } },
            new object?[] { 218, new object?[] { 11L, 1, 1, "Phys HP", 1 } },
            new object?[] { 218, new object?[] { 12L, 1, 2, "Phys ATK", 2 } },
            new object?[] { 218, new object?[] { 21L, 2, 1, "EN HP", 1 } },
            new object?[] { 218, new object?[] { 22L, 2, 2, "EN ATK", 2 } },
            new object?[] { 218, new object?[] { 31L, 3, 1, "Agile HP", 1 } },
            new object?[] { 218, new object?[] { 32L, 3, 2, "Agile ATK", 2 } },
        };

        var profile = SaveProfile.CreateSyntheticDefault();
        UnlockAllBuilder.PopulateFromObjects(profile, masterObjects);

        Assert.Equal(new[] { 11L, 12L }, profile.Modules.Where(m => m.CharacterId == 100101L).Select(m => m.ModuleMasterId).OrderBy(x => x).ToArray());
        Assert.Equal(new[] { 21L, 22L }, profile.Modules.Where(m => m.CharacterId == 100201L).Select(m => m.ModuleMasterId).OrderBy(x => x).ToArray());
        Assert.Equal(new[] { 31L, 32L }, profile.Modules.Where(m => m.CharacterId == 100301L).Select(m => m.ModuleMasterId).OrderBy(x => x).ToArray());
    }

    [Fact]
    public void UnlockAllBuilder_AggregatesMaxSequenceAcrossLocationNodes_AndHandlesDuplicateProfileEntries()
    {
        var profile = SaveProfile.CreateSyntheticDefault();
        profile.Locations.Add(new LocationClearRecord(10001L, 2));
        profile.Locations.Add(new LocationClearRecord(10001L, 4)); // duplicate LocationMasterId
        profile.Parties.Add(new PartyRecord(100001L, 1, 1));
        profile.Parties.Add(new PartyRecord(100002L, 1, 1)); // duplicate (Type, Order)

        var masterObjects = new List<object?>
        {
            new object?[] { 72, new object?[] { 10001L } },
            new object?[] { 73, new object?[] { 1L, 10001L, 1, 3 } },
            new object?[] { 73, new object?[] { 2L, 10001L, 2, 10 } },
            new object?[] { 73, new object?[] { 3L, 10001L, 3, 5 } },
        };

        UnlockAllBuilder.PopulateFromObjects(profile, masterObjects);

        LocationClearRecord loc = Assert.Single(profile.Locations, l => l.LocationMasterId == 10001L);
        Assert.Equal(10, loc.MaxSequence);
    }

    [Fact]
    public void SaveStore_DefensiveCopiesIsolateProfileAndUserDataObjects()
    {
        string savePath = Path.Combine(_tempDir, "isolation_save.json");
        var store = new SaveStore(savePath);
        store.UpdateProfile(p =>
        {
            p.LoginBonuses.Clear();
            p.LoginBonuses.Add(new LoginBonusRecord(801015L, 1015L, 2, 2, new[] { 1, 2 }, false, null));
            return true;
        });

        // Mutate cloned profile lists and nested CollectableDays
        SaveProfile profileCopy = store.GetProfile();
        profileCopy.Characters.Add(new CharacterRecord(999L, 999L, 100L, 5, 100));
        profileCopy.LoginBonuses[0].CollectableDays![0] = 999;
        profileCopy.SpotMeetingCharacterMasterIds.Add(888L);

        // Mutate GetUserDataObjects() LoginBonus CollectableDays array
        object?[] lbEntry = Assert.Single(store.GetUserDataObjects(), o => Convert.ToInt32(o[0]) == 117);
        var lbPayload = (object?[])lbEntry[1]!;
        var emittedDays = Assert.IsType<int[]>(lbPayload[4]);
        Assert.Equal(new[] { 1, 2 }, emittedDays);
        emittedDays[0] = 777;

        // Verify store state remains untouched
        SaveProfile freshProfile = store.GetProfile();
        Assert.Empty(freshProfile.Characters);
        Assert.Equal(new[] { 1, 2 }, freshProfile.LoginBonuses[0].CollectableDays);
        Assert.Empty(freshProfile.SpotMeetingCharacterMasterIds);
    }

    private static void WriteMasterFile(string masterPath, List<object?[]> masterRows, string version)
    {
        var package = new object[] { masterRows, version };
        byte[] msgpackBytes = MessagePackSerializer.Serialize(
            package,
            MessagePackSerializerOptions.Standard.WithResolver(ContractlessStandardResolver.Instance));

        using var fs = File.Create(masterPath);
        using var gzip = new GZipStream(fs, CompressionLevel.Fastest);
        gzip.Write(msgpackBytes, 0, msgpackBytes.Length);
    }
}
