using PrivateServer.State;

namespace PrivateServer.Endpoints;

/// <summary>
/// Clean-room MessagePack positional-array DTO builders for Circle, CircleBattle, TotalWar, ZartumWar, and GrandPrix endpoints.
/// </summary>
internal static class EventTabDtoFactory
{
    public const string DefaultCircleCode = "LOCALCRC01";

    /// <summary>
    /// CircleCurrentStatusResult (len=3): [Status, CircleCode, AvailableAt].
    /// </summary>
    public static object?[] CreateCircleCurrentStatus() => new object?[] { 1, DefaultCircleCode, null };

    /// <summary>
    /// CircleResult (len=16).
    /// </summary>
    public static object?[] CreateCircleResult(string? circleCode = null) => new object?[]
    {
        string.IsNullOrWhiteSpace(circleCode) ? DefaultCircleCode : circleCode, // [0] CircleCode
        1,                      // [1] Rank
        0,                      // [2] RankPoint
        0,                      // [3] RewardPoint
        1,                      // [4] MemberCount
        "Local Brigade",        // [5] Name
        "Offline Private Circle", // [6] Introduction
        "Welcome!",             // [7] Message
        1,                      // [8] JoinType (FreeEntry)
        1L,                     // [9] CircleThumbnailFrameMasterId
        1L,                     // [10] CircleThumbnailIconMasterId
        null,                   // [11] InviteExpiredAt
        0, 0, 0, 0,             // [12..15] Recruitment/ActivityTime/ActivityStyle/CommunicationStyle tags
    };

    /// <summary>
    /// CircleThumbnailResult (len=2): [CircleThumbnailFrameMasterIds, CircleThumbnailIconMasterIds].
    /// </summary>
    public static object?[] CreateCircleThumbnailResult() => new object?[]
    {
        new[] { 1L },
        new[] { 1L, 2L, 3L },
    };

    /// <summary>
    /// CircleMemberResult (len=21).
    /// </summary>
    public static object?[] CreateCircleMemberResult(SaveProfile profile)
    {
        CharacterRecord? firstChar = profile.Characters.FirstOrDefault();
        return new object?[]
        {
            1L,                                                 // [0] CircleMemberId
            profile.User.Code,                                  // [1] UserCode
            profile.User.Name,                                  // [2] UserName
            profile.User.PlayerRank,                            // [3] PlayerRank
            profile.User.TrophyMasterId,                        // [4] TrophyMasterId
            13505L,                                             // [5] ThumbnailFrameMasterId
            firstChar?.CharacterMasterId,                       // [6] ThumbnailCharacterMasterId
            null,                                               // [7] ThumbnailMemoryMasterId
            DateTimeOffset.UtcNow,                              // [8] LastPlayedAt
            TabDtoFactory.ComputeTotalCombatPower(profile),     // [9] AllCombatPower
            1,                                                  // [10] RoleType (Leader)
            0,                                                  // [11] ContributionPoint
            true,                                               // [12] IsOwn
            firstChar?.CharacterMasterId,                       // [13] AttackerCharacterMasterId
            firstChar?.Rarity,                                  // [14] AttackerCharacterRarity
            null, null, null, null, null,                       // [15..19] Defender/Supporter/ReceivedSupportPoints
            10001L,                                             // [20] ThumbnailPlayerMasterId
        };
    }

    public static object?[] CreateCircleBattleFailReasonResult(int? reason = null) => new object?[] { reason };

    /// <summary>
    /// CircleBattleResult (len=11).
    /// </summary>
    public static object?[] CreateCircleBattleResult() => new object?[]
    {
        1, 1.0f, null, null, 1L, 0.0f, 0, null, 1L, false, null,
    };

    /// <summary>
    /// CircleBattleRewardResult (len=3).
    /// </summary>
    public static object?[] CreateCircleBattleRewardResult() => new object?[]
    {
        Array.Empty<object?[]>(),
        Array.Empty<object?[]>(),
        Array.Empty<object?[]>(),
    };

    /// <summary>
    /// CircleBattleUserDataResult (len=9).
    /// </summary>
    public static object?[] CreateCircleBattleUserDataResult(SaveProfile profile) => new object?[]
    {
        profile.User.Code,
        profile.User.Name,
        0L,
        0.0f,
        13505L,
        profile.Characters.FirstOrDefault()?.CharacterMasterId,
        null,
        true,
        10001L,
    };

    /// <summary>
    /// TotalWarResult (len=5): slots [1] and [2] are WriteNil placeholders.
    /// </summary>
    public static object?[] CreateTotalWarResult() => new object?[]
    {
        1L, null, null, false, Array.Empty<object?[]>(),
    };

    public static object?[] CreateTotalWarRewardResult() => new object?[] { Array.Empty<object?[]>() };

    /// <summary>
    /// ZartumWarResult (len=6): slots [1] and [2] are WriteNil placeholders.
    /// </summary>
    public static object?[] CreateZartumWarResult() => new object?[]
    {
        2L, null, null, false, Array.Empty<object?[]>(), false,
    };

    public static object?[] CreateZartumWarRewardResult() => new object?[] { Array.Empty<object?[]>() };

    public static object?[] CreateGrandPrixParticipantInfoResult() => new object?[] { false };

    /// <summary>
    /// GrandPrixGroupInfoResult (len=3): [TournamentGroup, BattleCards, Participants].
    /// </summary>
    public static object?[] CreateGrandPrixGroupInfoResult(int tournamentGroup) => new object?[]
    {
        tournamentGroup, Array.Empty<object?[]>(), Array.Empty<object?[]>(),
    };

    /// <summary>
    /// GrandPrixBattleInfoResult (len=5): slot [0] is WriteNil; GrandPrixPartyCharacterResult (len=5) has WriteNil at slot [1].
    /// </summary>
    public static object?[] CreateGrandPrixBattleInfoResult(SaveProfile profile)
    {
        object?[][] partyChars = BuildGrandPrixPartyCharacters(profile);
        return new object?[] { null, partyChars, partyChars, profile.User.Code, profile.User.Code };
    }

    /// <summary>
    /// GrandPrixParticipantProfileResult (len=5): [UserProfile(21), PartyCharacters, BetStatus, OutrightBetStatus, IsPartiesSecret].
    /// </summary>
    public static object?[] CreateGrandPrixParticipantProfileResult(SaveProfile profile, string? userCode) => new object?[]
    {
        TabDtoFactory.CreateUserProfile(profile, userCode),
        BuildGrandPrixPartyCharacters(profile),
        1,
        1,
        false,
    };

    private static object?[][] BuildGrandPrixPartyCharacters(SaveProfile profile)
    {
        if (profile.Characters.Count == 0)
        {
            return new[] { new object?[] { 0, null, 100201L, 100, 3 } };
        }

        return profile.Characters
            .Take(5)
            .Select(ch => new object?[] { 0, null, ch.CharacterMasterId, ch.Level, ch.Rarity })
            .ToArray();
    }
}
