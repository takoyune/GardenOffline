using PrivateServer.State;

namespace PrivateServer.Endpoints;

/// <summary>
/// Clean-room MessagePack positional-array DTO builders for rankings, announcements, flashes, gacha, friends, and party tabs.
/// </summary>
internal static class TabDtoFactory
{
    public static object?[] CreateBooleanResult(bool value) => new object?[] { value };

    public static object?[] CreateRankingScore(SaveProfile profile) => new object?[]
    {
        ComputeTotalCombatPower(profile), // [0] CombatPower (long?)
        null,                             // [1] LocationMasterId (long?)
        null,                             // [2] LocationSequence (int?)
        null,                             // [3] MazeLevel (int?)
        0L,                               // [4] Damage (long?)
        null,                             // [5] ControlRate (float?)
        null,                             // [6] KillCount (int?)
    };

    public static object?[] CreateRankingSegmentation() => new object?[] { null, null, null };

    /// <summary>
    /// MyInformation (len=5): [RankNumber, RankRange, Score, NIL(slot 3), Segmentation].
    /// </summary>
    public static object?[] CreateMyInformation(SaveProfile profile, int? rankNumber = 1, float? rankRange = 1.0f) => new object?[]
    {
        rankNumber,                  // [0] RankNumber
        rankRange,                   // [1] RankRange
        CreateRankingScore(profile), // [2] Score
        null,                        // [3] WriteNil slot in MyInformationFormatter
        CreateRankingSegmentation(), // [4] Segmentation
    };

    /// <summary>
    /// RankingResult (len=12).
    /// </summary>
    public static object?[][] CreateRankingResults(
        SaveProfile profile,
        int category = 1,
        long rankingMasterId = 1L,
        string title = "Local Private Server Ranking",
        string subTitle = "Offline Mode",
        int? attribute = null) => new[]
    {
        CreateRankingResult(profile, category, rankingMasterId, title, subTitle, attribute),
    };

    /// <summary>
    /// Returns the full set of RankingResult entries expected by GET /api/rankings
    /// (PWR, Maze Quest: Hard, Maze Dive, Attribute PWR, Battle Sim).
    /// </summary>
    public static object?[][] CreateAllRankingsResults(SaveProfile profile) => new[]
    {
        CreateRankingResult(profile, category: 1, rankingMasterId: 11L, title: "PWR", subTitle: "PWR", attribute: 99),
        CreateRankingResult(profile, category: 2, rankingMasterId: 21L, title: "Maze Quest: Hard", subTitle: "Maze Quest: Hard", attribute: null),
        CreateRankingResult(profile, category: 3, rankingMasterId: 31L, title: "Maze Dive", subTitle: "Maze Dive", attribute: null),
        CreateRankingResult(profile, category: 4, rankingMasterId: 41L, title: "Attribute PWR", subTitle: "Attribute PWR: Aggressive", attribute: 1),
        CreateRankingResult(profile, category: 4, rankingMasterId: 42L, title: "Attribute PWR", subTitle: "Attribute PWR: Smart", attribute: 2),
        CreateRankingResult(profile, category: 4, rankingMasterId: 43L, title: "Attribute PWR", subTitle: "Attribute PWR: Shy", attribute: 3),
        CreateRankingResult(profile, category: 4, rankingMasterId: 44L, title: "Attribute PWR", subTitle: "Attribute PWR: Cute", attribute: 4),
        CreateRankingResult(profile, category: 4, rankingMasterId: 45L, title: "Attribute PWR", subTitle: "Attribute PWR: Comical", attribute: 5),
        CreateRankingResult(profile, category: 4, rankingMasterId: 46L, title: "Attribute PWR", subTitle: "Attribute PWR: Clever", attribute: 6),
        CreateRankingResult(profile, category: 5, rankingMasterId: 51L, title: "Battle Sim", subTitle: "Battle Sim.: All", attribute: 99),
        CreateRankingResult(profile, category: 5, rankingMasterId: 52L, title: "Battle Sim", subTitle: "Battle Sim.: Aggressive", attribute: 1),
        CreateRankingResult(profile, category: 5, rankingMasterId: 53L, title: "Battle Sim", subTitle: "Battle Sim.: Smart", attribute: 2),
        CreateRankingResult(profile, category: 5, rankingMasterId: 54L, title: "Battle Sim", subTitle: "Battle Sim.: Shy", attribute: 3),
        CreateRankingResult(profile, category: 5, rankingMasterId: 55L, title: "Battle Sim", subTitle: "Battle Sim.: Cute", attribute: 4),
    };

    private static object?[] CreateRankingResult(
        SaveProfile profile,
        int category,
        long rankingMasterId,
        string title,
        string subTitle,
        int? attribute) => new object?[]
    {
        category,                       // [0] RankingCategory
        rankingMasterId,                // [1] RankingMasterId
        title,                          // [2] Title
        subTitle,                       // [3] SubTitle
        attribute,                      // [4] Attribute
        false,                          // [5] HasReward
        null,                           // [6] TopRecord
        CreateMyInformation(profile),   // [7] MyRecord
        Array.Empty<object?[]>(),       // [8] RankingUsers
        Array.Empty<object?[]>(),       // [9] RankingGoals
        Array.Empty<object?[]>(),       // [10] RankingCircleBattles
        Array.Empty<object?[]>(),       // [11] TopRecordZartumWars
    };

    /// <summary>
    /// RawRanking (len=6): [Rank, Percent, ReceivedThings, DamageUpdateFlag, Score, IsReceivedAdditionalRankingReward].
    /// </summary>
    public static object?[] CreateRawRanking(long? rank = 1L, float? percent = 1.0f, long? score = 0L) => new object?[]
    {
        rank, percent, Array.Empty<object?[]>(), false, score, false,
    };

    /// <summary>
    /// ArticleAnnouncementMaster (len=10).
    /// </summary>
    public static object?[][] CreateArticleAnnouncements()
    {
        DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
        return new[]
        {
            new object?[]
            {
                1L, 1, 1, false, "", "Offline Private Server",
                Array.Empty<object?[]>(), nowUtc.AddDays(-1), nowUtc, 1,
            },
        };
    }

    /// <summary>
    /// GameGuideData (len=2): [Groups, Guides].
    /// </summary>
    public static object?[] CreateGameGuideData() => new object?[]
    {
        Array.Empty<object?[]>(),
        Array.Empty<object?[]>(),
    };

    /// <summary>
    /// List&lt;FlashInformation&gt; (len=5 each), with FlashSaleInformation (len=8).
    /// </summary>
    public static object?[][] CreateFlashInformations(SaveProfile profile)
    {
        if (profile.Flashes.Count == 0)
        {
            return Array.Empty<object?[]>();
        }

        return profile.Flashes.Select(f =>
        {
            object?[] flashSale = { "Private Server Offer", "", "", 0, "", 1L, Array.Empty<object?>(), "" };
            return new object?[] { f.FlashMasterId, 1, f.CloseDateTime, null, flashSale };
        }).ToArray();
    }

    /// <summary>
    /// List&lt;GachaLineup&gt; (len=3): [Id, GachaDetailMasterId, Boxes(len=5)].
    /// </summary>
    public static object?[][] CreateGachaWishListPickup(long gachaId, SaveStore saveStore)
    {
        (IReadOnlyList<long> detailIds, IReadOnlyList<(long CharacterMasterId, float Probability)> selectable) =
            saveStore.GetGachaWishListLookup(gachaId);

        object?[][] thingProbabilities = selectable
            .Select(item => new object?[] { 2, item.CharacterMasterId, 1L, item.Probability, true })
            .ToArray();

        var rarityProbabilities = new Dictionary<int, float> { [3] = 0.04f };
        long primaryDetailId = detailIds[0];
        object?[] box =
        {
            primaryDetailId * 10L + 1L, rarityProbabilities, 1, thingProbabilities, Array.Empty<object?[]>(),
        };

        return new[] { new object?[] { primaryDetailId, primaryDetailId, new object?[] { box } } };
    }

    /// <summary>
    /// UserProfile (len=21): slot [4] is WriteNil placeholder per UserProfileFormatter disassembly.
    /// </summary>
    public static object?[] CreateUserProfile(SaveProfile profile, string? userCodeOverride = null)
    {
        CharacterRecord? firstChar = profile.Characters.FirstOrDefault();
        object?[][] showOffChars = BuildShowOffCharacters(profile);
        object?[] progressProfile = { "", "", "", "", "", Array.Empty<object?[]>() };

        return new object?[]
        {
            string.IsNullOrWhiteSpace(userCodeOverride) ? profile.User.Code : userCodeOverride, // [0] UserCode
            "World 01-02",                       // [1] WorldName
            profile.User.Name,                   // [2] UserName
            "Local Brigade",                     // [3] CircleName
            null,                                // [4] WriteNil slot in UserProfileFormatter
            13505L,                              // [5] ThumbnailFrameMasterId
            firstChar?.CharacterMasterId,        // [6] ThumbnailCharacterMasterId
            null,                                // [7] ThumbnailMemoryMasterId
            profile.User.Comment,                // [8] Comment
            profile.User.PlayerRank,             // [9] PlayerRank
            profile.User.RankPoint,              // [10] RankPoint
            profile.User.VipRank,                // [11] VipRank
            profile.User.FriendMemoryMasterId,   // [12] FriendMemoryMasterId
            profile.User.TrophyMasterId,         // [13] TrophyMasterId
            DateTimeOffset.UtcNow,               // [14] LastPlayedAt
            showOffChars,                        // [15] ShowOffCharacters
            ComputeTotalCombatPower(profile),    // [16] AllCombatPower
            "",                                  // [17] ChatChannelId
            profile.User.IsReceiveCircleInvitation, // [18] IsReceiveCircleInvitation
            10001L,                              // [19] ThumbnailPlayerMasterId
            progressProfile,                     // [20] BattleProgressProfile (ProgressProfile len=6)
        };
    }

    private static object?[][] BuildShowOffCharacters(SaveProfile profile)
    {
        PartyRecord? showOffParty = profile.Parties.FirstOrDefault(p => p.Type == 1);
        if (showOffParty is null)
        {
            return Array.Empty<object?[]>();
        }

        var charsById = new Dictionary<long, CharacterRecord>();
        foreach (CharacterRecord ch in profile.Characters)
        {
            charsById.TryAdd(ch.Id, ch);
        }
        var list = new List<object?[]>();
        foreach (PartyCharacterRecord pc in profile.PartyCharacters.Where(c => c.PartyId == showOffParty.Id).OrderBy(c => c.Position))
        {
            if (pc.CharacterId is long cid && charsById.TryGetValue(cid, out CharacterRecord? ch))
            {
                list.Add(new object?[] { pc.Position, ch.CharacterMasterId, ch.Rarity, ch.Level });
            }
        }

        return list.ToArray();
    }

    /// <summary>
    /// BeforeTotalWarPartyResult / BeforeCompositeTacticPartyResult (len=2):
    /// PartyCharacterModel (len=5) + PartyMemoryModel (len=4).
    /// </summary>
    public static object?[] CreateBeforeBattlePartyResult(SaveProfile profile, int preferredPartyType)
    {
        PartyRecord? party = profile.Parties.FirstOrDefault(p => p.Type == preferredPartyType)
            ?? profile.Parties.FirstOrDefault(p => p.Type == 3)
            ?? profile.Parties.FirstOrDefault();

        if (party is null)
        {
            return new object?[] { Array.Empty<object?[]>(), Array.Empty<object?[]>() };
        }

        object?[][] chars = profile.PartyCharacters
            .Where(pc => pc.PartyId == party.Id)
            .OrderBy(pc => pc.Position)
            .Select(pc => new object?[] { pc.PartyId, (long)party.Order, pc.CharacterId, pc.TrialPartyCharacterMasterId, pc.Position })
            .ToArray();

        object?[][] mems = profile.PartyMemories
            .Where(pm => pm.PartyId == party.Id)
            .OrderBy(pm => pm.Position)
            .Select(pm => new object?[] { pm.PartyId, (long)party.Order, pm.MemoryId, pm.Position })
            .ToArray();

        return new object?[] { chars, mems };
    }

    /// <summary>
    /// List&lt;FriendMemoryResult&gt; (len=5 each).
    /// </summary>
    public static object?[][] CreateFriendMemoryRentals(SaveProfile profile)
    {
        long rentalMem = profile.UnlockedMemoryIds.Count > 0 ? profile.UnlockedMemoryIds[0] : 10001L;

        return new[]
        {
            new object?[]
            {
                profile.User.Id,
                13505L,
                profile.Characters.FirstOrDefault()?.CharacterMasterId,
                rentalMem,
                rentalMem,
            },
        };
    }

    public static object?[] CreateSurveyOpenResult(bool isOpen = false) => new object?[] { isOpen };

    public static object?[] CreateSerialCodeResult() => new object?[] { 0, Array.Empty<object?[]>() };

    internal static long ComputeTotalCombatPower(SaveProfile profile) =>
        profile.User.TotalCombatPower > 0 ? profile.User.TotalCombatPower : profile.Characters.Sum(c => c.CombatPower);
}
