namespace PrivateServer.State;

/// <summary>
/// Synthetic or persisted local player profile (mirrors User IDataObject tag=0).
/// </summary>
public sealed class UserProfile
{
    public const long SyntheticUserId = 999999L;
    public const string SyntheticUserCode = "LOCALPRIV01";

    public long Id { get; set; } = SyntheticUserId;
    public string Name { get; set; } = "Commander";
    public string Comment { get; set; } = "Local Private Server";
    public int PlayerRank { get; set; } = 50;
    public int RankPoint { get; set; } = 0;
    public int VipRank { get; set; } = 10;
    public long? FriendMemoryMasterId { get; set; } = null;
    public long? TrophyMasterId { get; set; } = null;
    public string Code { get; set; } = SyntheticUserCode;
    public bool IsTutorialCompleted { get; set; } = true;
    public long TotalCombatPower { get; set; } = 0;
    public bool IsReceiveCircleInvitation { get; set; } = false;
    public long WorldMasterId { get; set; } = 2L;

    public UserProfile Clone() => new()
    {
        Id = Id,
        Name = Name,
        Comment = Comment,
        PlayerRank = PlayerRank,
        RankPoint = RankPoint,
        VipRank = VipRank,
        FriendMemoryMasterId = FriendMemoryMasterId,
        TrophyMasterId = TrophyMasterId,
        Code = Code,
        IsTutorialCompleted = IsTutorialCompleted,
        TotalCombatPower = TotalCombatPower,
        IsReceiveCircleInvitation = IsReceiveCircleInvitation,
        WorldMasterId = WorldMasterId,
    };
}

/// <summary>
/// Player currency balances (mirrors Currency IDataObject tag=26).
/// </summary>
public sealed class CurrencyProfile
{
    public long Money { get; set; } = 99999999L;
    public long FreeGem { get; set; } = 999999L;

    public CurrencyProfile Clone() => new()
    {
        Money = Money,
        FreeGem = FreeGem,
    };
}

/// <summary>
/// Unlocked character instance (mirrors Character IDataObject tag=40).
/// </summary>
public sealed record CharacterRecord(
    long Id,
    long CharacterMasterId,
    long CharacterBaseId,
    int Rarity,
    int Level,
    int CharacterType = 1,
    int Attribute = 1,
    int AffectionLevel = 20,
    int AffectionLevelPoint = 999999,
    int OperatingSystemLevel = 10,
    int CombatPower = 50000,
    long? ViewExSkillCharacterMasterId = null,
    long? ViewCockpitCharacterMasterId = null);

/// <summary>
/// Unlocked / read episode record (mirrors Episode IDataObject tag=7).
/// </summary>
public sealed record EpisodeRecord(
    long Id,
    long EpisodeMasterId,
    bool IsRead,
    long? LocationId = null);

/// <summary>
/// Cleared location progression record (mirrors Location IDataObject tag=75).
/// </summary>
public sealed record LocationClearRecord(
    long LocationMasterId,
    int MaxSequence);

/// <summary>
/// Player party header (mirrors Party IDataObject tag=68).
/// </summary>
public sealed record PartyRecord(
    long Id,
    int Type,
    int Order,
    string Name = "");

/// <summary>
/// Party character slot (mirrors PartyCharacter IDataObject tag=69, 6 elements with CharacterId at index 4).
/// </summary>
public sealed record PartyCharacterRecord(
    long Id,
    long PartyId,
    int Position,
    long? CharacterId,
    long? TrialPartyCharacterMasterId = null);

/// <summary>
/// Party memory slot (mirrors PartyMemory IDataObject tag=70).
/// </summary>
public sealed record PartyMemoryRecord(
    long Id,
    long PartyId,
    int Position,
    long? MemoryId);

/// <summary>
/// Inventory item stock (mirrors Item IDataObject tag=18).
/// </summary>
public sealed record ItemRecord(
    long Id,
    long ItemMasterId,
    int Stock,
    int OverallStock);

/// <summary>
/// Base actuator upgrade state (mirrors Actuator IDataObject tag=33).
/// </summary>
public sealed record ActuatorRecord(
    long Id,
    long ActuatorMasterId,
    int Level);

/// <summary>
/// Character skill level state (mirrors CharacterSkill IDataObject tag=55).
/// </summary>
public sealed record CharacterSkillRecord(
    long Id,
    long CharacterMasterId,
    long CharacterSkillMasterId,
    int Level);

/// <summary>
/// Character module state (mirrors Module IDataObject tag=225).
/// </summary>
public sealed record ModuleRecord(
    long Id,
    long CharacterId,
    long ModuleMasterId,
    int Tier,
    int Level);

/// <summary>
/// Type equipment upgrade state (mirrors TypeEquipment IDataObject tag=196).
/// </summary>
public sealed record TypeEquipmentRecord(
    long Id,
    long TypeEquipmentMasterId,
    int Level,
    float Progress,
    int Hp,
    int Attack,
    int Defense);

/// <summary>
/// Mining bonus upgrade state (mirrors MiningBonus IDataObject tag=47).
/// </summary>
public sealed record MiningBonusRecord(
    long Id,
    long MiningBonusMasterId,
    int Level,
    float Progress,
    float BonusValue);

/// <summary>
/// Maze bonus upgrade state (mirrors MazeBonus IDataObject tag=133).
/// </summary>
public sealed record MazeBonusRecord(
    long Id,
    long MazeBonusMasterId,
    int Level,
    float Progress,
    float? BonusValue,
    float? BonusPercent);

/// <summary>
/// Maze mission progress (mirrors MazeMission IDataObject tag=151).
/// </summary>
public sealed record MazeMissionRecord(
    long Id,
    long MazeMissionMasterId,
    int CurrentCount);

/// <summary>
/// Maze exploration summary (mirrors Maze IDataObject tag=192).
/// </summary>
public sealed record MazeRecord(
    long Id,
    long MazeMasterId,
    long? MaxClearedLevelMasterId,
    bool CanReceiveDailyRewards,
    int MaxClearedThreatLevel);

/// <summary>
/// Player mission progress (mirrors Mission IDataObject tag=101).
/// </summary>
public sealed record MissionRecord(
    long Id,
    long MissionMasterId,
    long CurrentStageId,
    long CurrentCount,
    int ClearedStageOrder,
    int RewardReceivedStageOrder,
    bool IsCleared,
    bool IsRewardReceived,
    int Category);

/// <summary>
/// Mission point balance (mirrors MissionPoint IDataObject tag=102).
/// </summary>
public sealed record MissionPointRecord(
    long Id,
    long MissionPointMasterId,
    int Quantity);

/// <summary>
/// Gradual mission group activation (mirrors GradualMissionGroup IDataObject tag=239).
/// </summary>
public sealed record GradualMissionGroupRecord(
    long Id,
    long GradualMissionGroupMasterId,
    DateTimeOffset StartDate,
    DateTimeOffset? EndDate,
    bool IsCompleted);

/// <summary>
/// Volunteer dispatch entry (mirrors Volunteer IDataObject tag=36).
/// </summary>
public sealed record VolunteerRecord(
    long Id,
    long VolunteerMasterId,
    int CompletedCount,
    DateTimeOffset? StartedAt,
    long? CharacterId1,
    long? CharacterId2,
    long? CharacterId3);

/// <summary>
/// Gacha step counter (mirrors GachaStep IDataObject tag=124).
/// </summary>
public sealed record GachaStepRecord(
    long Id,
    long GachaMasterId,
    int Step);

/// <summary>
/// Gacha wishlist configuration (mirrors GachaWish IDataObject tag=125, 21 elements).
/// </summary>
public sealed record GachaWishRecord(
    long Id,
    long GachaMasterId,
    bool IsUnlocked,
    long? Aggressive1 = null,
    long? Aggressive2 = null,
    long? Aggressive3 = null,
    long? Aggressive4 = null,
    long? Smart1 = null,
    long? Smart2 = null,
    long? Smart3 = null,
    long? Smart4 = null,
    long? Shy1 = null,
    long? Shy2 = null,
    long? Shy3 = null,
    long? Shy4 = null,
    long? Cute1 = null,
    long? Cute2 = null,
    long? Cute3 = null,
    long? Cute4 = null,
    long? Comical1 = null,
    long? Clever1 = null);

/// <summary>
/// Gacha roll timestamp record (mirrors Gacha IDataObject tag=207).
/// </summary>
public sealed record GachaRecord(
    long Id,
    long GachaDetailMasterId,
    DateTimeOffset RolledAt);

/// <summary>
/// Shop product purchase tracking (mirrors ShopProduct IDataObject tag=162).
/// </summary>
public sealed record ShopProductRecord(
    long Id,
    long ShopProductMasterId,
    DateTimeOffset? BoughtDate,
    int BoughtCount);

/// <summary>
/// Registration-limited shop product window (mirrors RegistrationLimitedShopProduct IDataObject tag=283).
/// </summary>
public sealed record RegistrationLimitedShopProductRecord(
    long Id,
    long ShopProductMasterId,
    DateTimeOffset StartDate,
    DateTimeOffset EndDate);

/// <summary>
/// Exchange purchase counter (mirrors ExchangeThing IDataObject tag=81).
/// </summary>
public sealed record ExchangeThingRecord(
    long Id,
    long ExchangeMasterId,
    long ExchangeThingMasterId,
    int Quantity);

/// <summary>
/// Login bonus progress (mirrors LoginBonus IDataObject tag=117).
/// </summary>
public sealed record LoginBonusRecord(
    long Id,
    long LoginBonusMasterId,
    int LoginCount,
    int Day,
    int[]? CollectableDays,
    bool IsFinish,
    DateTimeOffset? EndAt)
{
    public LoginBonusRecord DeepCopy() => this with
    {
        CollectableDays = CollectableDays is null ? null : (int[])CollectableDays.Clone(),
    };
}

/// <summary>
/// Login bonus collection progress (mirrors LoginBonusCollection IDataObject tag=118).
/// </summary>
public sealed record LoginBonusCollectionRecord(
    long Id,
    long LoginBonusMasterId,
    int CollectedCount,
    int AdditionalCount);

/// <summary>
/// Active flash sale banner (mirrors Flash IDataObject tag=180).
/// </summary>
public sealed record FlashRecord(
    long Id,
    long FlashMasterId,
    DateTimeOffset CloseDateTime);

/// <summary>
/// Tactical exercises season state (mirrors Tactic IDataObject tag=167).
/// </summary>
public sealed record TacticRecord(
    long Id,
    long TacticMasterId,
    int CurrentGroupNumber,
    int DrawCount);

/// <summary>
/// Tactical exercises cycle quest state (mirrors TacticCycleQuest IDataObject tag=176).
/// </summary>
public sealed record TacticCycleQuestRecord(
    long Id,
    long TacticMasterId,
    int GroupNumber,
    int TacticDrawFlag);

/// <summary>
/// Tactical exercises daily result state (mirrors TacticDayResult IDataObject tag=168).
/// </summary>
public sealed record TacticDayResultRecord(
    long Id,
    DateTimeOffset LastReceivedAt,
    int FirstDifficultSequence);

/// <summary>
/// VIP rank state (mirrors VipRank IDataObject tag=181).
/// </summary>
public sealed record VipRankRecord(
    long Id,
    int Rank,
    int Point,
    DateTimeOffset? RewardReceivableAt,
    DateTimeOffset? ProductPurchasableAt);

/// <summary>
/// Spot area unlock state (mirrors SpotAreaOpen IDataObject tag=202).
/// </summary>
public sealed record SpotAreaOpenRecord(
    long Id,
    long SpotAreaMasterId,
    bool IsFirstView);

/// <summary>
/// Spot character conversation state (mirrors SpotCharacter IDataObject tag=206).
/// </summary>
public sealed record SpotCharacterRecord(
    long Id,
    long SpotCharacterMasterId,
    DateTimeOffset? FirstReadAt);

/// <summary>
/// Unlocked profile trophy (mirrors Trophy IDataObject tag=23).
/// </summary>
public sealed record TrophyRecord(
    long Id,
    long TrophyMasterId,
    bool IsNew);

/// <summary>
/// Unlocked mining SD mascot character (mirrors SdCharacter IDataObject tag=295).
/// </summary>
public sealed record SdCharacterRecord(
    long Id,
    long SdCharacterMasterId,
    bool IsNew);

/// <summary>
/// Home background slot configuration (mirrors HomeBackgroundConfigurationSlot IDataObject tag=3, 12 elements).
/// </summary>
public sealed record HomeBackgroundSlotRecord(
    long Id,
    int Slot,
    int Type,
    long HomeBackgroundMasterId,
    long? CharacterMasterId1 = null,
    string? CharacterMasterJson1 = null,
    long? CharacterMasterId2 = null,
    string? CharacterMasterJson2 = null,
    long? MemoryMasterId = null,
    long? HomeScenarioMasterId = null,
    bool IsAdult = true,
    long? HomeIllustrationMasterId = null);

/// <summary>
/// Home background global settings (mirrors HomeBackgroundConfiguration IDataObject tag=190).
/// </summary>
public sealed record HomeBackgroundConfigRecord(
    long Id,
    bool IsRandom,
    int LastViewSlotNumber);

/// <summary>
/// Home soundtrack configuration (mirrors HomeSoundtrackConfiguration IDataObject tag=4).
/// </summary>
public sealed record HomeSoundtrackConfigRecord(
    long Id,
    long HomeSoundtrackMasterId,
    bool IsRandom,
    long[]? RandomSoundtrackMasterIds = null)
{
    public HomeSoundtrackConfigRecord DeepCopy() => this with
    {
        RandomSoundtrackMasterIds = RandomSoundtrackMasterIds is null
            ? null
            : (long[])RandomSoundtrackMasterIds.Clone(),
    };
}

/// <summary>
/// Mining state & timer (mirrors Mining tag=230 & MiningMinute tag=45).
/// </summary>
public sealed record MiningStateRecord(
    long Id,
    long MiningMasterId,
    int CurrentLevel,
    int Point,
    int TodaySkipCount,
    long? SdCharacterMasterId,
    DateTimeOffset StartedAt);

/// <summary>
/// LevelLink global state (mirrors LevelLink IDataObject tag=60).
/// </summary>
public sealed record LevelLinkStateRecord(
    long Id,
    int MaxSlot,
    int MaxLevel,
    int UpperLevel,
    bool IsLock);

/// <summary>
/// LevelLink slot assignment (mirrors LevelLinkSlot IDataObject tag=62).
/// </summary>
public sealed record LevelLinkSlotRecord(
    long Id,
    long LevelLinkId,
    long CharacterMasterId,
    DateTimeOffset? FinishCoolTime,
    int Position);

/// <summary>
/// User profile icon/frame state (mirrors UserThumbnail IDataObject tag=1).
/// </summary>
public sealed record UserThumbnailRecord(
    long Id,
    long? ThumbnailFrameMasterId,
    long? CharacterMasterId,
    long? MemoryMasterId,
    long? PlayerThumbnailMasterId);

/// <summary>
/// Character base costume override (mirrors CharacterBase IDataObject tag=119).
/// </summary>
public sealed record CharacterBaseRecord(
    long Id,
    long CharacterBaseMasterId,
    long CostumeCharacterMasterId,
    long? CostumeCharacterExtensionMasterId);

/// <summary>
/// Complete local save state persisted to private_save.json.
/// </summary>
public sealed class SaveProfile
{
    public UserProfile User { get; set; } = new();
    public CurrencyProfile Currency { get; set; } = new();
    public List<CharacterRecord> Characters { get; set; } = new();
    public List<EpisodeRecord> Episodes { get; set; } = new();
    public List<long> UnlockedCharacterBaseIds { get; set; } = new();
    public List<LocationClearRecord> Locations { get; set; } = new();
    public List<long> UnlockedFunctionIds { get; set; } = new();
    public List<long> UnlockedMemoryIds { get; set; } = new();
    public List<long> UnlockedHomeBackgroundIds { get; set; } = new();
    public List<long> UnlockedHomeSoundtrackIds { get; set; } = new();
    public List<long> UnlockedEventGroupIds { get; set; } = new();
    public List<long> UnlockedChapterActivateIds { get; set; } = new();
    public List<long> UnlockedMazeIds { get; set; } = new();
    public List<MazeRecord> Mazes { get; set; } = new();
    public List<PartyRecord> Parties { get; set; } = new();
    public List<PartyCharacterRecord> PartyCharacters { get; set; } = new();
    public List<PartyMemoryRecord> PartyMemories { get; set; } = new();
    public List<ItemRecord> Items { get; set; } = new();
    public List<ActuatorRecord> Actuators { get; set; } = new();
    public List<CharacterSkillRecord> CharacterSkills { get; set; } = new();
    public List<ModuleRecord> Modules { get; set; } = new();
    public List<TypeEquipmentRecord> TypeEquipments { get; set; } = new();
    public List<MiningBonusRecord> MiningBonuses { get; set; } = new();
    public List<MazeBonusRecord> MazeBonuses { get; set; } = new();
    public List<MazeMissionRecord> MazeMissions { get; set; } = new();
    public List<MissionRecord> Missions { get; set; } = new();
    public List<MissionPointRecord> MissionPoints { get; set; } = new();
    public List<GradualMissionGroupRecord> GradualMissionGroups { get; set; } = new();
    public List<VolunteerRecord> Volunteers { get; set; } = new();
    public List<GachaStepRecord> GachaSteps { get; set; } = new();
    public List<GachaWishRecord> GachaWishes { get; set; } = new();
    public List<GachaRecord> Gachas { get; set; } = new();
    public List<ShopProductRecord> ShopProducts { get; set; } = new();
    public List<long> ViewedShopProductIds { get; set; } = new();
    public List<RegistrationLimitedShopProductRecord> RegistrationLimitedShopProducts { get; set; } = new();
    public List<ExchangeThingRecord> ExchangeThings { get; set; } = new();
    public List<LoginBonusRecord> LoginBonuses { get; set; } = new();
    public List<LoginBonusCollectionRecord> LoginBonusCollections { get; set; } = new();
    public List<FlashRecord> Flashes { get; set; } = new();
    public TacticRecord? Tactic { get; set; }
    public List<TacticCycleQuestRecord> TacticCycleQuests { get; set; } = new();
    public TacticDayResultRecord? TacticDayResult { get; set; }
    public VipRankRecord? VipRank { get; set; }
    public List<SpotAreaOpenRecord> SpotAreaOpens { get; set; } = new();
    public List<long> SpotMeetingCharacterMasterIds { get; set; } = new();
    public List<SpotCharacterRecord> SpotCharacters { get; set; } = new();
    public List<TrophyRecord> Trophies { get; set; } = new();
    public List<SdCharacterRecord> SdCharacters { get; set; } = new();
    public List<long> UnlockFunctionTutorialIds { get; set; } = new();
    public List<HomeBackgroundSlotRecord> HomeBackgroundSlots { get; set; } = new();
    public HomeBackgroundConfigRecord? HomeBackgroundConfig { get; set; }
    public HomeSoundtrackConfigRecord? HomeSoundtrackConfig { get; set; }
    public MiningStateRecord? MiningState { get; set; }
    public LevelLinkStateRecord? LevelLinkState { get; set; }
    public List<LevelLinkSlotRecord> LevelLinkSlots { get; set; } = new();
    public UserThumbnailRecord? UserThumbnail { get; set; }
    public List<CharacterBaseRecord> CharacterBases { get; set; } = new();
    public string? MasterDataVersion { get; set; }

    public static SaveProfile CreateSyntheticDefault() => new()
    {
        User = new UserProfile(),
        Currency = new CurrencyProfile(),
    };

    public SaveProfile Clone() => new()
    {
        User = User.Clone(),
        Currency = Currency.Clone(),
        Characters = new List<CharacterRecord>(Characters),
        Episodes = new List<EpisodeRecord>(Episodes),
        UnlockedCharacterBaseIds = new List<long>(UnlockedCharacterBaseIds),
        Locations = new List<LocationClearRecord>(Locations),
        UnlockedFunctionIds = new List<long>(UnlockedFunctionIds),
        UnlockedMemoryIds = new List<long>(UnlockedMemoryIds),
        UnlockedHomeBackgroundIds = new List<long>(UnlockedHomeBackgroundIds),
        UnlockedHomeSoundtrackIds = new List<long>(UnlockedHomeSoundtrackIds),
        UnlockedEventGroupIds = new List<long>(UnlockedEventGroupIds),
        UnlockedChapterActivateIds = new List<long>(UnlockedChapterActivateIds),
        UnlockedMazeIds = new List<long>(UnlockedMazeIds),
        Mazes = new List<MazeRecord>(Mazes),
        Parties = new List<PartyRecord>(Parties),
        PartyCharacters = new List<PartyCharacterRecord>(PartyCharacters),
        PartyMemories = new List<PartyMemoryRecord>(PartyMemories),
        Items = new List<ItemRecord>(Items),
        Actuators = new List<ActuatorRecord>(Actuators),
        CharacterSkills = new List<CharacterSkillRecord>(CharacterSkills),
        Modules = new List<ModuleRecord>(Modules),
        TypeEquipments = new List<TypeEquipmentRecord>(TypeEquipments),
        MiningBonuses = new List<MiningBonusRecord>(MiningBonuses),
        MazeBonuses = new List<MazeBonusRecord>(MazeBonuses),
        MazeMissions = new List<MazeMissionRecord>(MazeMissions),
        Missions = new List<MissionRecord>(Missions),
        MissionPoints = new List<MissionPointRecord>(MissionPoints),
        GradualMissionGroups = new List<GradualMissionGroupRecord>(GradualMissionGroups),
        Volunteers = new List<VolunteerRecord>(Volunteers),
        GachaSteps = new List<GachaStepRecord>(GachaSteps),
        GachaWishes = new List<GachaWishRecord>(GachaWishes),
        Gachas = new List<GachaRecord>(Gachas),
        ShopProducts = new List<ShopProductRecord>(ShopProducts),
        ViewedShopProductIds = new List<long>(ViewedShopProductIds),
        RegistrationLimitedShopProducts = new List<RegistrationLimitedShopProductRecord>(RegistrationLimitedShopProducts),
        ExchangeThings = new List<ExchangeThingRecord>(ExchangeThings),
        LoginBonuses = LoginBonuses.Select(lb => lb.DeepCopy()).ToList(),
        LoginBonusCollections = new List<LoginBonusCollectionRecord>(LoginBonusCollections),
        Flashes = new List<FlashRecord>(Flashes),
        Tactic = Tactic,
        TacticCycleQuests = new List<TacticCycleQuestRecord>(TacticCycleQuests),
        TacticDayResult = TacticDayResult,
        VipRank = VipRank,
        SpotAreaOpens = new List<SpotAreaOpenRecord>(SpotAreaOpens),
        SpotMeetingCharacterMasterIds = new List<long>(SpotMeetingCharacterMasterIds),
        SpotCharacters = new List<SpotCharacterRecord>(SpotCharacters),
        Trophies = new List<TrophyRecord>(Trophies),
        SdCharacters = new List<SdCharacterRecord>(SdCharacters),
        UnlockFunctionTutorialIds = new List<long>(UnlockFunctionTutorialIds),
        HomeBackgroundSlots = new List<HomeBackgroundSlotRecord>(HomeBackgroundSlots),
        HomeBackgroundConfig = HomeBackgroundConfig,
        HomeSoundtrackConfig = HomeSoundtrackConfig?.DeepCopy(),
        MiningState = MiningState,
        LevelLinkState = LevelLinkState,
        LevelLinkSlots = new List<LevelLinkSlotRecord>(LevelLinkSlots),
        UserThumbnail = UserThumbnail,
        CharacterBases = new List<CharacterBaseRecord>(CharacterBases),
        MasterDataVersion = MasterDataVersion,
    };
}
