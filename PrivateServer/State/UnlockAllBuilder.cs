using System.Collections;
using PrivateServer.Codec;

namespace PrivateServer.State;

/// <summary>
/// Populates a <see cref="SaveProfile"/> with all characters, progression, gacha, shop, tactic,
/// and base/maze data found in master_data.bin, with safe defaults for minimal test master files.
/// </summary>
public static class UnlockAllBuilder
{
    public const int MasterEpisodeTag = 8;
    public const int MasterItemTag = 17;
    public const int MasterHomeBackgroundTag = 19;
    public const int MasterHomeSoundtrackTag = 21;
    public const int MasterTrophyTag = 27;
    public const int MasterActuatorTag = 28;
    public const int MasterVolunteerTag = 34;
    public const int MasterMemoryTag = 37;
    public const int MasterCharacterBaseTag = 41;
    public const int MasterMiningBonusTag = 46;
    public const int MasterCharacterTag = 53;
    public const int MasterCharacterSkillTag = 56;
    public const int MasterLocationTag = 72;
    public const int MasterLocationNodeTag = 73;
    public const int MasterExchangeThingTag = 82;
    public const int MasterMissionTag = 98;
    public const int MasterMissionStageTag = 99;
    public const int MasterMissionPointTag = 100;
    public const int MasterCharacterEpisodeUnlockConditionTag = 104;
    public const int MasterLoginBonusTag = 110;
    public const int MasterGachaTag = 121;
    public const int MasterGachaDetailTag = 122;
    public const int MasterMazeBonusTag = 138;
    public const int MasterTypeEquipmentTag = 139;
    public const int MasterShopProductTag = 156;
    public const int MasterTacticTag = 164;
    public const int MasterTacticCycleQuestTag = 170;
    public const int MasterFlashTag = 179;
    public const int MasterMazeMissionTag = 186;
    public const int MasterMazeTag = 193;
    public const int MasterUnlockFunctionTag = 197;
    public const int MasterSpotAreaTag = 199;
    public const int MasterSpotCharacterTag = 201;
    public const int MasterEventGroupTag = 210;
    public const int MasterModuleTag = 218;
    public const int MasterGradualMissionGroupTag = 237;
    public const int MasterSdCharacterTag = 294;
    public const int MasterChapterActivateTag = 296;

    /// <summary>
    /// All PartyTypes expected by the client (PartyTypes 1..18 excluding 0 and 11, with General orders 2..11).
    /// </summary>
    public static readonly (int Type, int Order)[] StandardPartySlots = BuildStandardPartySlots();

    private static (int Type, int Order)[] BuildStandardPartySlots()
    {
        var slots = new List<(int Type, int Order)> { (1, 1) };
        for (int order = 2; order <= 11; order++)
        {
            slots.Add((2, order));
        }

        int[] singleTypes = { 3, 4, 5, 6, 7, 8, 9, 10, 12, 13, 14, 15, 16, 17, 18 };
        foreach (int partyType in singleTypes)
        {
            slots.Add((partyType, 1));
        }

        return slots.ToArray();
    }

    /// <summary>
    /// Decode <paramref name="masterDataPath"/> and populate unlocked state on <paramref name="profile"/>.
    /// </summary>
    public static void PopulateFromMasterFile(SaveProfile profile, string masterDataPath)
    {
        MasterDataPackage package = ApiEnvelope.DecodeMasterDataFile(masterDataPath);
        profile.MasterDataVersion = package.Version;
        PopulateFromObjects(profile, package.Objects);
    }

    /// <summary>
    /// Unlock all characters, episodes, parties, progression, gacha, shop, tactic, and base records from master rows.
    /// </summary>
    public static void PopulateFromObjects(SaveProfile profile, IReadOnlyList<object?> masterObjects)
    {
        MasterCollection collector = CollectMasterData(profile, masterObjects);

        profile.Locations.Clear();
        foreach (long locId in collector.LocationIds.OrderBy(id => id))
        {
            int maxSeq = collector.MaxSequenceByLocation.TryGetValue(locId, out int seq) && seq > 0 ? seq : 1;
            profile.Locations.Add(new LocationClearRecord(locId, maxSeq));
        }

        DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
        PopulateMazes(profile);
        PopulateSkillsAndModules(profile, collector.Skills, collector.ModulesByType);
        PopulateParties(profile);
        PopulateGachaState(profile, collector.Gachas, collector.GachaDetails, nowUtc);
        PopulateTacticState(profile, collector.IdLists[MasterTacticTag], collector.TacticCycleGroupsByTactic, nowUtc);
        PopulateShopAndExchange(profile, collector.ShopProducts, collector.ExchangeThings, nowUtc);
        PopulateMissionsAndBonuses(profile, collector, nowUtc);
        PopulateBaseAndSpot(profile, collector);
    }

    private sealed class MasterCollection
    {
        public Dictionary<int, List<long>> IdLists { get; } = new();
        public Dictionary<long, int> MaxSequenceByLocation { get; } = new();
        public HashSet<long> LocationIds { get; } = new();
        public List<(long Id, int MaxStock)> Items { get; } = new();
        public List<(long Id, float BonusValue)> MiningBonuses { get; } = new();
        public List<(long Id, long CharMasterId)> Skills { get; } = new();
        public List<(long Id, long ExchangeMasterId)> ExchangeThings { get; } = new();
        public List<(long Id, int Category)> Missions { get; } = new();
        public Dictionary<long, long> FirstMissionStageByMission { get; } = new();
        public List<(long Id, long? WishMasterId)> Gachas { get; } = new();
        public List<(long Id, long GachaMasterId)> GachaDetails { get; } = new();
        public List<(long Id, float? BonusValue, float? BonusPercent)> MazeBonuses { get; } = new();
        public List<(long Id, int Category)> ShopProducts { get; } = new();
        public Dictionary<long, SortedSet<int>> TacticCycleGroupsByTactic { get; } = new();
        public Dictionary<int, List<long>> ModulesByType { get; } = new();
    }

    private static MasterCollection CollectMasterData(SaveProfile profile, IReadOnlyList<object?> masterObjects)
    {
        var c = new MasterCollection();
        foreach (LocationClearRecord loc in profile.Locations)
        {
            c.LocationIds.Add(loc.LocationMasterId);
            if (!c.MaxSequenceByLocation.TryGetValue(loc.LocationMasterId, out int existing) || loc.MaxSequence > existing)
            {
                c.MaxSequenceByLocation[loc.LocationMasterId] = loc.MaxSequence;
            }
        }

        var seenCharacters = new HashSet<long>(profile.Characters.Select(ch => ch.CharacterMasterId));
        var seenEpisodes = new HashSet<long>(profile.Episodes.Select(ep => ep.EpisodeMasterId));
        var seenBases = new HashSet<long>(profile.UnlockedCharacterBaseIds);

        // Dispatch table for ID-only master tables (Id at index 0)
        var profileIdTargets = new Dictionary<int, (HashSet<long> Seen, List<long> Target)>
        {
            [MasterCharacterBaseTag] = (seenBases, profile.UnlockedCharacterBaseIds),
            [MasterUnlockFunctionTag] = (new HashSet<long>(profile.UnlockedFunctionIds), profile.UnlockedFunctionIds),
            [MasterMemoryTag] = (new HashSet<long>(profile.UnlockedMemoryIds), profile.UnlockedMemoryIds),
            [MasterHomeBackgroundTag] = (new HashSet<long>(profile.UnlockedHomeBackgroundIds), profile.UnlockedHomeBackgroundIds),
            [MasterHomeSoundtrackTag] = (new HashSet<long>(profile.UnlockedHomeSoundtrackIds), profile.UnlockedHomeSoundtrackIds),
            [MasterEventGroupTag] = (new HashSet<long>(profile.UnlockedEventGroupIds), profile.UnlockedEventGroupIds),
            [MasterChapterActivateTag] = (new HashSet<long>(profile.UnlockedChapterActivateIds), profile.UnlockedChapterActivateIds),
            [MasterMazeTag] = (new HashSet<long>(profile.UnlockedMazeIds), profile.UnlockedMazeIds),
        };

        int[] collectedIdTags =
        {
            MasterTrophyTag, MasterActuatorTag, MasterVolunteerTag, MasterMissionPointTag,
            MasterLoginBonusTag, MasterTypeEquipmentTag, MasterTacticTag, MasterFlashTag,
            MasterMazeMissionTag, MasterSpotAreaTag, MasterSpotCharacterTag,
            MasterGradualMissionGroupTag, MasterSdCharacterTag,
        };
        foreach (int idTag in collectedIdTags)
        {
            c.IdLists[idTag] = new List<long>();
        }

        foreach (object? entry in masterObjects)
        {
            if (!TryReadTaggedRow(entry, out int tag, out object? rowObj) || rowObj is null)
            {
                continue;
            }

            if (profileIdTargets.TryGetValue(tag, out (HashSet<long> Seen, List<long> Target) profileTarget))
            {
                AddUniqueId(rowObj, 0, "Id", profileTarget.Seen, profileTarget.Target);
                continue;
            }

            if (c.IdLists.TryGetValue(tag, out List<long>? idList))
            {
                if (TryReadLong(rowObj, 0, "Id", out long simpleId))
                {
                    idList.Add(simpleId);
                }
                continue;
            }

            CollectStructuredMasterRow(tag, rowObj, profile, c, seenCharacters, seenEpisodes, seenBases);
        }

        return c;
    }

    private static void CollectStructuredMasterRow(
        int tag,
        object rowObj,
        SaveProfile profile,
        MasterCollection c,
        HashSet<long> seenCharacters,
        HashSet<long> seenEpisodes,
        HashSet<long> seenBases)
    {
        switch (tag)
        {
            case MasterCharacterTag:
                ReadMasterCharacter(rowObj, profile, seenCharacters, seenBases);
                break;

            case MasterEpisodeTag:
                AddUniqueEpisode(rowObj, 0, "Id", seenEpisodes, profile.Episodes);
                break;

            case MasterCharacterEpisodeUnlockConditionTag:
                AddUniqueEpisode(rowObj, 2, "EpisodeMasterId", seenEpisodes, profile.Episodes);
                break;

            case MasterLocationTag:
                if (TryReadLong(rowObj, 0, "Id", out long locId))
                {
                    c.LocationIds.Add(locId);
                }
                break;

            case MasterLocationNodeTag:
                if (TryReadLong(rowObj, 1, "LocationMasterId", out long nodeLocId))
                {
                    c.LocationIds.Add(nodeLocId);
                    int seq = TryReadInt(rowObj, 3, "Sequence", out int parsedSeq) ? parsedSeq : 1;
                    if (!c.MaxSequenceByLocation.TryGetValue(nodeLocId, out int existingSeq) || seq > existingSeq)
                    {
                        c.MaxSequenceByLocation[nodeLocId] = seq;
                    }
                }
                break;

            case MasterItemTag:
                if (TryReadLong(rowObj, 0, "Id", out long itemId))
                {
                    int maxStock = TryReadInt(rowObj, 5, "MaxStock", out int parsedMax) && parsedMax > 0 ? parsedMax : 999;
                    c.Items.Add((itemId, Math.Min(999, maxStock)));
                }
                break;

            case MasterMiningBonusTag:
                if (TryReadLong(rowObj, 0, "Id", out long mbId))
                {
                    float bonusVal = TryReadFloat(rowObj, 3, "BonusValuePerLevel", out float parsedBonus) ? parsedBonus : 0.1f;
                    c.MiningBonuses.Add((mbId, bonusVal));
                }
                break;

            case MasterCharacterSkillTag:
                if (TryReadLong(rowObj, 0, "Id", out long csId) &&
                    TryReadLong(rowObj, 1, "CharacterMasterId", out long csCharId))
                {
                    c.Skills.Add((csId, csCharId));
                }
                break;

            case MasterExchangeThingTag:
                if (TryReadLong(rowObj, 0, "Id", out long etId) &&
                    TryReadLong(rowObj, 1, "ExchangeMasterId", out long exId))
                {
                    c.ExchangeThings.Add((etId, exId));
                }
                break;

            case MasterMissionTag:
                if (TryReadLong(rowObj, 0, "Id", out long mId))
                {
                    int cat = TryReadInt(rowObj, 7, "Category", out int parsedCat) ? parsedCat : 1;
                    c.Missions.Add((mId, cat));
                }
                break;

            case MasterMissionStageTag:
                if (TryReadLong(rowObj, 0, "Id", out long stageId) &&
                    TryReadLong(rowObj, 1, "MissionMasterId", out long stageMissionId))
                {
                    int order = TryReadInt(rowObj, 2, "MissionStageOrder", out int parsedOrder) ? parsedOrder : 1;
                    if (order == 1 || !c.FirstMissionStageByMission.ContainsKey(stageMissionId))
                    {
                        c.FirstMissionStageByMission[stageMissionId] = stageId;
                    }
                }
                break;

            case MasterGachaTag:
                if (TryReadLong(rowObj, 0, "Id", out long gId))
                {
                    long? wishId = TryReadLong(rowObj, 14, "GachaWishMasterId", out long parsedWish) && parsedWish > 0
                        ? parsedWish
                        : null;
                    c.Gachas.Add((gId, wishId));
                }
                break;

            case MasterGachaDetailTag:
                if (TryReadLong(rowObj, 0, "Id", out long gdId) &&
                    TryReadLong(rowObj, 1, "GachaMasterId", out long gdGachaId))
                {
                    c.GachaDetails.Add((gdId, gdGachaId));
                }
                break;

            case MasterMazeBonusTag:
                if (TryReadLong(rowObj, 0, "Id", out long mazeBonusId))
                {
                    float? bv = TryReadFloat(rowObj, 7, "BonusValuePerLevel", out float parsedBv) ? parsedBv : null;
                    float? bp = TryReadFloat(rowObj, 8, "BonusPercentPerLevel", out float parsedBp) ? parsedBp : null;
                    c.MazeBonuses.Add((mazeBonusId, bv, bp));
                }
                break;

            case MasterShopProductTag:
                if (TryReadLong(rowObj, 0, "Id", out long spId))
                {
                    int spCat = TryReadInt(rowObj, 1, "Category", out int parsedSpCat) ? parsedSpCat : 0;
                    c.ShopProducts.Add((spId, spCat));
                }
                break;

            case MasterTacticCycleQuestTag:
                if (TryReadLong(rowObj, 1, "TacticMasterId", out long tcqTacticId) &&
                    TryReadInt(rowObj, 3, "GroupNumber", out int tcqGroup))
                {
                    if (!c.TacticCycleGroupsByTactic.TryGetValue(tcqTacticId, out SortedSet<int>? groups))
                    {
                        groups = new SortedSet<int>();
                        c.TacticCycleGroupsByTactic[tcqTacticId] = groups;
                    }
                    groups.Add(tcqGroup);
                }
                break;

            case MasterModuleTag:
                if (TryReadLong(rowObj, 0, "Id", out long modId))
                {
                    int modType = TryReadInt(rowObj, 1, "Type", out int parsedType) ? parsedType : 1;
                    if (!c.ModulesByType.TryGetValue(modType, out List<long>? mods))
                    {
                        mods = new List<long>();
                        c.ModulesByType[modType] = mods;
                    }
                    mods.Add(modId);
                }
                break;
        }
    }

    private static IEnumerable<T> OrDefault<T>(List<T> items, params T[] fallback) =>
        items.Count > 0 ? items : fallback;

    private static void ReadMasterCharacter(
        object rowObj,
        SaveProfile profile,
        HashSet<long> seenCharacters,
        HashSet<long> seenBases)
    {
        if (!TryReadLong(rowObj, 0, "Id", out long charMasterId) || !seenCharacters.Add(charMasterId))
        {
            return;
        }

        long baseId = TryReadLong(rowObj, 1, "CharacterBaseMasterId", out long parsedBase) ? parsedBase : 0L;
        int rarity = TryReadInt(rowObj, 5, "DefaultRarity", out int parsedRarity) && parsedRarity > 0 ? parsedRarity : 5;
        int charType = TryReadInt(rowObj, 6, "Type", out int parsedType) && parsedType > 0 ? parsedType : 1;
        int attribute = TryReadInt(rowObj, 7, "Attribute", out int parsedAttr) && parsedAttr > 0 ? parsedAttr : 1;

        profile.Characters.Add(new CharacterRecord(
            Id: charMasterId,
            CharacterMasterId: charMasterId,
            CharacterBaseId: baseId,
            Rarity: rarity,
            Level: 100,
            CharacterType: charType,
            Attribute: attribute));

        if (baseId > 0 && seenBases.Add(baseId))
        {
            profile.UnlockedCharacterBaseIds.Add(baseId);
        }
    }

    private static void AddUniqueId(
        object rowObj,
        int index,
        string key,
        HashSet<long> seen,
        List<long> target)
    {
        if (TryReadLong(rowObj, index, key, out long id) && seen.Add(id))
        {
            target.Add(id);
        }
    }

    private static void AddUniqueEpisode(
        object rowObj,
        int index,
        string key,
        HashSet<long> seen,
        List<EpisodeRecord> target)
    {
        if (TryReadLong(rowObj, index, key, out long episodeId) && seen.Add(episodeId))
        {
            target.Add(new EpisodeRecord(
                Id: episodeId,
                EpisodeMasterId: episodeId,
                IsRead: true));
        }
    }

    private static void PopulateMazes(SaveProfile profile)
    {
        var seenMazes = new HashSet<long>(profile.Mazes.Select(m => m.MazeMasterId));
        foreach (long mazeId in OrDefault(profile.UnlockedMazeIds, 1L))
        {
            if (seenMazes.Add(mazeId))
            {
                profile.Mazes.Add(new MazeRecord(mazeId, mazeId, null, true, 0));
            }
        }
    }

    private static void PopulateSkillsAndModules(
        SaveProfile profile,
        List<(long Id, long CharMasterId)> masterSkills,
        Dictionary<int, List<long>> masterModulesByType)
    {
        var skillsByChar = masterSkills
            .GroupBy(s => s.CharMasterId)
            .ToDictionary(g => g.Key, g => g.Select(x => x.Id).Distinct().ToList());

        var existingSkills = new HashSet<(long CharMasterId, long SkillMasterId)>(
            profile.CharacterSkills.Select(s => (s.CharacterMasterId, s.CharacterSkillMasterId)));
        long nextSkillId = profile.CharacterSkills.Count > 0
            ? profile.CharacterSkills.Max(s => s.Id) + 1
            : 100001L;

        var existingModules = new HashSet<(long CharacterId, long ModuleMasterId)>(
            profile.Modules.Select(m => (m.CharacterId, m.ModuleMasterId)));
        long nextModuleId = profile.Modules.Count > 0
            ? profile.Modules.Max(m => m.Id) + 1
            : 200001L;

        foreach (CharacterRecord ch in profile.Characters)
        {
            if (skillsByChar.TryGetValue(ch.CharacterMasterId, out List<long>? charSkills) && charSkills.Count > 0)
            {
                foreach (long skillMasterId in charSkills)
                {
                    if (existingSkills.Add((ch.CharacterMasterId, skillMasterId)))
                    {
                        profile.CharacterSkills.Add(new CharacterSkillRecord(nextSkillId++, ch.CharacterMasterId, skillMasterId, 5));
                    }
                }
            }
            else if (!profile.CharacterSkills.Any(s => s.CharacterMasterId == ch.CharacterMasterId))
            {
                long fallbackSkillId = ch.CharacterMasterId * 10L + 1L;
                if (existingSkills.Add((ch.CharacterMasterId, fallbackSkillId)))
                {
                    profile.CharacterSkills.Add(new CharacterSkillRecord(nextSkillId++, ch.CharacterMasterId, fallbackSkillId, 5));
                }
            }

            IReadOnlyList<long> typeModules = masterModulesByType.TryGetValue(ch.CharacterType, out List<long>? foundMods) && foundMods.Count > 0
                ? foundMods
                : GetDefaultModulesForType(ch.CharacterType);

            foreach (long moduleMasterId in typeModules)
            {
                if (existingModules.Add((ch.Id, moduleMasterId)))
                {
                    profile.Modules.Add(new ModuleRecord(nextModuleId++, ch.Id, moduleMasterId, 1, 1));
                }
            }
        }
    }

    internal static long[] GetDefaultModulesForType(int charType) => charType switch
    {
        2 => new[] { 21L, 22L, 23L },
        3 => new[] { 31L, 32L, 33L },
        _ => new[] { 11L, 12L, 13L },
    };

    /// <summary>
    /// Ensure all standard PartyTypes exist in <paramref name="profile"/> with 6 PartyCharacter slots and 6 PartyMemory slots.
    /// Upgrades empty all-null fallback slots when characters or memories become available.
    /// </summary>
    public static void PopulateParties(SaveProfile profile)
    {
        var existingByKey = new Dictionary<(int Type, int Order), PartyRecord>();
        foreach (PartyRecord p in profile.Parties)
        {
            existingByKey.TryAdd((p.Type, p.Order), p);
        }

        long nextPartyId = profile.Parties.Count > 0 ? profile.Parties.Max(p => p.Id) + 1 : 100001L;
        long nextPcId = profile.PartyCharacters.Count > 0 ? profile.PartyCharacters.Max(pc => pc.Id) + 1 : 200001L;
        long nextPmId = profile.PartyMemories.Count > 0 ? profile.PartyMemories.Max(pm => pm.Id) + 1 : 300001L;

        foreach ((int type, int order) in StandardPartySlots)
        {
            if (!existingByKey.TryGetValue((type, order), out PartyRecord? party))
            {
                party = new PartyRecord(nextPartyId++, type, order, "");
                profile.Parties.Add(party);
                existingByKey[(type, order)] = party;
            }

            EnsurePartyCharacterSlots(profile, party.Id, ref nextPcId);
            EnsurePartyMemorySlots(profile, party.Id, ref nextPmId);
        }
    }

    private static void EnsurePartyCharacterSlots(SaveProfile profile, long partyId, ref long nextPcId)
    {
        var indicesByPosition = new Dictionary<int, int>();
        bool hasAnyAssignedCharacter = false;
        for (int i = 0; i < profile.PartyCharacters.Count; i++)
        {
            PartyCharacterRecord pc = profile.PartyCharacters[i];
            if (pc.PartyId == partyId)
            {
                indicesByPosition.TryAdd(pc.Position, i);
                if (pc.CharacterId is not null)
                {
                    hasAnyAssignedCharacter = true;
                }
            }
        }

        for (int pos = 1; pos <= 6; pos++)
        {
            long? defaultCharId = pos <= Math.Min(5, profile.Characters.Count)
                ? profile.Characters[pos - 1].Id
                : null;

            if (!indicesByPosition.TryGetValue(pos, out int existingIdx))
            {
                profile.PartyCharacters.Add(new PartyCharacterRecord(nextPcId++, partyId, pos, defaultCharId));
            }
            else if (!hasAnyAssignedCharacter && defaultCharId is not null)
            {
                profile.PartyCharacters[existingIdx] = profile.PartyCharacters[existingIdx] with { CharacterId = defaultCharId };
            }
        }
    }

    private static void EnsurePartyMemorySlots(SaveProfile profile, long partyId, ref long nextPmId)
    {
        var indicesByPosition = new Dictionary<int, int>();
        bool hasAnyAssignedMemory = false;
        for (int i = 0; i < profile.PartyMemories.Count; i++)
        {
            PartyMemoryRecord pm = profile.PartyMemories[i];
            if (pm.PartyId == partyId)
            {
                indicesByPosition.TryAdd(pm.Position, i);
                if (pm.MemoryId is not null)
                {
                    hasAnyAssignedMemory = true;
                }
            }
        }

        for (int pos = 1; pos <= 6; pos++)
        {
            long? defaultMemId = pos <= Math.Min(2, profile.UnlockedMemoryIds.Count)
                ? profile.UnlockedMemoryIds[pos - 1]
                : null;

            if (!indicesByPosition.TryGetValue(pos, out int existingIdx))
            {
                profile.PartyMemories.Add(new PartyMemoryRecord(nextPmId++, partyId, pos, defaultMemId));
            }
            else if (!hasAnyAssignedMemory && defaultMemId is not null)
            {
                profile.PartyMemories[existingIdx] = profile.PartyMemories[existingIdx] with { MemoryId = defaultMemId };
            }
        }
    }

    private static void PopulateGachaState(
        SaveProfile profile,
        List<(long Id, long? WishMasterId)> masterGachas,
        List<(long Id, long GachaMasterId)> masterGachaDetails,
        DateTimeOffset nowUtc)
    {
        var seenSteps = new HashSet<long>(profile.GachaSteps.Select(s => s.GachaMasterId));
        IEnumerable<long> gachaIds = masterGachas.Count > 0
            ? masterGachas.Select(g => g.Id).Distinct()
            : new[] { 1L, 2L, 5L, 60001L };

        foreach (long gachaId in gachaIds)
        {
            if (seenSteps.Add(gachaId))
            {
                profile.GachaSteps.Add(new GachaStepRecord(gachaId, gachaId, 0));
            }
        }

        var wishGachaIds = masterGachas
            .Where(g => g.WishMasterId is > 0)
            .Select(g => g.Id)
            .Distinct()
            .ToList();
        if (wishGachaIds.Count == 0)
        {
            wishGachaIds.Add(1L);
        }

        foreach (long wishGachaId in wishGachaIds)
        {
            int idx = profile.GachaWishes.FindIndex(w => w.GachaMasterId == wishGachaId);
            if (idx < 0)
            {
                profile.GachaWishes.Add(BuildDefaultGachaWish(wishGachaId, profile.Characters));
            }
            else if (profile.Characters.Count > 0 && IsEmptyWishlist(profile.GachaWishes[idx]))
            {
                profile.GachaWishes[idx] = BuildDefaultGachaWish(wishGachaId, profile.Characters);
            }
        }

        if (profile.Gachas.Count == 0)
        {
            long detailId = masterGachaDetails.Count > 0 ? masterGachaDetails[0].Id : 13L;
            profile.Gachas.Add(new GachaRecord(1L, detailId, nowUtc));
        }
    }

    private static bool IsEmptyWishlist(GachaWishRecord w) =>
        w.Aggressive1 is null && w.Aggressive2 is null && w.Aggressive3 is null && w.Aggressive4 is null &&
        w.Smart1 is null && w.Smart2 is null && w.Smart3 is null && w.Smart4 is null &&
        w.Shy1 is null && w.Shy2 is null && w.Shy3 is null && w.Shy4 is null &&
        w.Cute1 is null && w.Cute2 is null && w.Cute3 is null && w.Cute4 is null &&
        w.Comical1 is null && w.Clever1 is null;

    internal static GachaWishRecord BuildDefaultGachaWish(long gachaMasterId, IReadOnlyList<CharacterRecord> characters)
    {
        long?[] PickByAttribute(int attr, int count)
        {
            var picked = characters
                .Where(c => c.Attribute == attr)
                .OrderByDescending(c => c.Rarity)
                .ThenBy(c => c.CharacterMasterId)
                .Take(count)
                .Select(c => (long?)c.CharacterMasterId)
                .ToList();
            while (picked.Count < count)
            {
                picked.Add(null);
            }
            return picked.ToArray();
        }

        long?[] agg = PickByAttribute(1, 4);
        long?[] smart = PickByAttribute(2, 4);
        long?[] shy = PickByAttribute(3, 4);
        long?[] cute = PickByAttribute(4, 4);
        long?[] comical = PickByAttribute(5, 1);
        long?[] clever = PickByAttribute(6, 1);

        return new GachaWishRecord(
            Id: 400000L + gachaMasterId,
            GachaMasterId: gachaMasterId,
            IsUnlocked: true,
            Aggressive1: agg[0], Aggressive2: agg[1], Aggressive3: agg[2], Aggressive4: agg[3],
            Smart1: smart[0], Smart2: smart[1], Smart3: smart[2], Smart4: smart[3],
            Shy1: shy[0], Shy2: shy[1], Shy3: shy[2], Shy4: shy[3],
            Cute1: cute[0], Cute2: cute[1], Cute3: cute[2], Cute4: cute[3],
            Comical1: comical[0],
            Clever1: clever[0]);
    }

    private static void PopulateTacticState(
        SaveProfile profile,
        List<long> masterTactics,
        Dictionary<long, SortedSet<int>> tacticCycleGroupsByTactic,
        DateTimeOffset nowUtc)
    {
        long activeTacticId = masterTactics.Count > 0 ? masterTactics[^1] : 15L;
        profile.Tactic ??= new TacticRecord(profile.User.Id, activeTacticId, 1, 1);

        IEnumerable<int> groups = tacticCycleGroupsByTactic.TryGetValue(profile.Tactic.TacticMasterId, out SortedSet<int>? foundGroups) && foundGroups.Count > 0
            ? foundGroups
            : new[] { 1, 2, 4 };

        var seenCycleQuests = new HashSet<(long TacticMasterId, int GroupNumber)>(
            profile.TacticCycleQuests.Select(cq => (cq.TacticMasterId, cq.GroupNumber)));
        long nextCycleId = profile.TacticCycleQuests.Count > 0
            ? profile.TacticCycleQuests.Max(cq => cq.Id) + 1
            : 900001L;

        foreach (int groupNumber in groups)
        {
            if (seenCycleQuests.Add((profile.Tactic.TacticMasterId, groupNumber)))
            {
                profile.TacticCycleQuests.Add(new TacticCycleQuestRecord(
                    Id: nextCycleId++,
                    TacticMasterId: profile.Tactic.TacticMasterId,
                    GroupNumber: groupNumber,
                    TacticDrawFlag: groupNumber == 1 ? 1 : 0));
            }
        }

        profile.TacticDayResult ??= new TacticDayResultRecord(profile.User.Id, nowUtc, 1);
        profile.VipRank ??= new VipRankRecord(profile.User.Id, profile.User.VipRank, 0, nowUtc, null);
    }

    private static void PopulateShopAndExchange(
        SaveProfile profile,
        List<(long Id, int Category)> masterShopProducts,
        List<(long Id, long ExchangeMasterId)> masterExchangeThings,
        DateTimeOffset nowUtc)
    {
        var seenProducts = new HashSet<long>(profile.ShopProducts.Select(p => p.ShopProductMasterId));
        var seenViewed = new HashSet<long>(profile.ViewedShopProductIds);
        var seenLimited = new HashSet<long>(profile.RegistrationLimitedShopProducts.Select(p => p.ShopProductMasterId));

        IEnumerable<(long Id, int Category)> products = OrDefault(
            masterShopProducts,
            (13L, 4), (20L, 5), (25L, 6), (43L, 2), (63L, 12));

        foreach ((long prodId, int category) in products)
        {
            if (seenProducts.Add(prodId))
            {
                profile.ShopProducts.Add(new ShopProductRecord(100000L + prodId, prodId, DateTimeOffset.UnixEpoch, 0));
            }

            if (seenViewed.Add(prodId))
            {
                profile.ViewedShopProductIds.Add(prodId);
            }

            if (category == 12 && seenLimited.Add(prodId))
            {
                profile.RegistrationLimitedShopProducts.Add(
                    new RegistrationLimitedShopProductRecord(200000L + prodId, prodId, nowUtc.AddDays(-1), nowUtc.AddDays(30)));
            }
        }

        var seenExchanges = new HashSet<long>(profile.ExchangeThings.Select(e => e.ExchangeThingMasterId));
        foreach ((long etId, long exId) in OrDefault(masterExchangeThings, (10001L, 1000L)))
        {
            if (seenExchanges.Add(etId))
            {
                profile.ExchangeThings.Add(new ExchangeThingRecord(300000L + etId, exId, etId, 0));
            }
        }
    }

    private static void PopulateMissionsAndBonuses(
        SaveProfile profile,
        MasterCollection c,
        DateTimeOffset nowUtc)
    {
        var seenMissions = new HashSet<long>(profile.Missions.Select(m => m.MissionMasterId));
        foreach ((long missionId, int category) in OrDefault(c.Missions, (100001L, 1)))
        {
            if (seenMissions.Add(missionId))
            {
                long stageId = c.FirstMissionStageByMission.TryGetValue(missionId, out long foundStage)
                    ? foundStage
                    : missionId * 10L + 1L;
                profile.Missions.Add(new MissionRecord(
                    Id: 500000L + missionId,
                    MissionMasterId: missionId,
                    CurrentStageId: stageId,
                    CurrentCount: 0L,
                    ClearedStageOrder: 0,
                    RewardReceivedStageOrder: 0,
                    IsCleared: false,
                    IsRewardReceived: false,
                    Category: category));
            }
        }

        var seenMissionPoints = new HashSet<long>(profile.MissionPoints.Select(mp => mp.MissionPointMasterId));
        foreach (long mpId in OrDefault(c.IdLists[MasterMissionPointTag], 1L, 2L))
        {
            if (seenMissionPoints.Add(mpId))
            {
                profile.MissionPoints.Add(new MissionPointRecord(600000L + mpId, mpId, 0));
            }
        }

        var seenGradual = new HashSet<long>(profile.GradualMissionGroups.Select(g => g.GradualMissionGroupMasterId));
        foreach (long groupId in OrDefault(c.IdLists[MasterGradualMissionGroupTag], 1L))
        {
            if (seenGradual.Add(groupId))
            {
                profile.GradualMissionGroups.Add(new GradualMissionGroupRecord(700000L + groupId, groupId, nowUtc.AddDays(-1), null, false));
            }
        }

        var seenLoginBonuses = new HashSet<long>(profile.LoginBonuses.Select(lb => lb.LoginBonusMasterId));
        var seenCollections = new HashSet<long>(profile.LoginBonusCollections.Select(col => col.LoginBonusMasterId));
        foreach (long lbId in OrDefault(c.IdLists[MasterLoginBonusTag], 1015L, 3002L))
        {
            if (seenLoginBonuses.Add(lbId))
            {
                profile.LoginBonuses.Add(new LoginBonusRecord(800000L + lbId, lbId, 1, 1, Array.Empty<int>(), false, null));
            }
            if (seenCollections.Add(lbId))
            {
                profile.LoginBonusCollections.Add(new LoginBonusCollectionRecord(810000L + lbId, lbId, 0, 0));
            }
        }

        var seenFlashes = new HashSet<long>(profile.Flashes.Select(f => f.FlashMasterId));
        foreach (long flashId in OrDefault(c.IdLists[MasterFlashTag], 1003L).Take(1))
        {
            if (seenFlashes.Add(flashId))
            {
                profile.Flashes.Add(new FlashRecord(68000L + flashId, flashId, nowUtc.AddDays(1)));
            }
        }
    }

    private static void PopulateBaseAndSpot(SaveProfile profile, MasterCollection c)
    {
        var seenItems = new HashSet<long>(profile.Items.Select(i => i.ItemMasterId));
        foreach ((long itemId, int stock) in OrDefault(c.Items, (10001L, 999), (10002L, 999), (10003L, 999)))
        {
            if (seenItems.Add(itemId))
            {
                profile.Items.Add(new ItemRecord(1000000L + itemId, itemId, stock, stock));
            }
        }

        var seenActuators = new HashSet<long>(profile.Actuators.Select(a => a.ActuatorMasterId));
        foreach (long actId in OrDefault(c.IdLists[MasterActuatorTag], 1L, 2L, 3L, 4L, 5L, 6L, 7L, 8L, 9L))
        {
            if (seenActuators.Add(actId))
            {
                profile.Actuators.Add(new ActuatorRecord(40000L + actId, actId, 1));
            }
        }

        var seenTypeEq = new HashSet<long>(profile.TypeEquipments.Select(t => t.TypeEquipmentMasterId));
        foreach (long teId in OrDefault(c.IdLists[MasterTypeEquipmentTag], 11L))
        {
            if (seenTypeEq.Add(teId))
            {
                profile.TypeEquipments.Add(new TypeEquipmentRecord(120000L + teId, teId, 1, 0f, 0, 0, 0));
            }
        }

        var seenMiningBonuses = new HashSet<long>(profile.MiningBonuses.Select(m => m.MiningBonusMasterId));
        foreach ((long mbId, float bv) in OrDefault(c.MiningBonuses, (1L, 0.1f)))
        {
            if (seenMiningBonuses.Add(mbId))
            {
                profile.MiningBonuses.Add(new MiningBonusRecord(50000L + mbId, mbId, 1, 0f, bv));
            }
        }

        var seenMazeBonuses = new HashSet<long>(profile.MazeBonuses.Select(m => m.MazeBonusMasterId));
        foreach ((long mbId, float? bv, float? bp) in OrDefault(c.MazeBonuses, (1L, (float?)null, (float?)1.0f)))
        {
            if (seenMazeBonuses.Add(mbId))
            {
                profile.MazeBonuses.Add(new MazeBonusRecord(100000L + mbId, mbId, 1, 0f, bv, bp));
            }
        }

        var seenMazeMissions = new HashSet<long>(profile.MazeMissions.Select(m => m.MazeMissionMasterId));
        foreach (long mmId in OrDefault(c.IdLists[MasterMazeMissionTag], 10001L))
        {
            if (seenMazeMissions.Add(mmId))
            {
                profile.MazeMissions.Add(new MazeMissionRecord(180000L + mmId, mmId, 100));
            }
        }

        if (profile.Volunteers.Count == 0)
        {
            long volInstanceId = 2700001L;
            foreach (long volMasterId in OrDefault(c.IdLists[MasterVolunteerTag], 1001L, 1002L, 1003L, 1004L, 1005L).Take(5))
            {
                profile.Volunteers.Add(new VolunteerRecord(volInstanceId++, volMasterId, 0, null, null, null, null));
            }
        }

        var seenSpotAreas = new HashSet<long>(profile.SpotAreaOpens.Select(s => s.SpotAreaMasterId));
        foreach (long saId in OrDefault(c.IdLists[MasterSpotAreaTag], 1L))
        {
            if (seenSpotAreas.Add(saId))
            {
                profile.SpotAreaOpens.Add(new SpotAreaOpenRecord(1600000L + saId, saId, true));
            }
        }

        if (profile.SpotMeetingCharacterMasterIds.Count == 0 && profile.Characters.Count > 0)
        {
            profile.SpotMeetingCharacterMasterIds.AddRange(profile.Characters.Take(3).Select(ch => ch.CharacterMasterId));
        }

        var seenSpotChars = new HashSet<long>(profile.SpotCharacters.Select(s => s.SpotCharacterMasterId));
        foreach (long scId in OrDefault(c.IdLists[MasterSpotCharacterTag], 1002011L))
        {
            if (seenSpotChars.Add(scId))
            {
                profile.SpotCharacters.Add(new SpotCharacterRecord(22000000L + scId, scId, null));
            }
        }

        var seenTrophies = new HashSet<long>(profile.Trophies.Select(t => t.TrophyMasterId));
        foreach (long trophyId in OrDefault(c.IdLists[MasterTrophyTag], 10011L))
        {
            if (seenTrophies.Add(trophyId))
            {
                profile.Trophies.Add(new TrophyRecord(1900000L + trophyId, trophyId, false));
            }
        }

        var seenSdChars = new HashSet<long>(profile.SdCharacters.Select(s => s.SdCharacterMasterId));
        foreach (long sdId in OrDefault(c.IdLists[MasterSdCharacterTag], 1L, 2L))
        {
            if (seenSdChars.Add(sdId))
            {
                profile.SdCharacters.Add(new SdCharacterRecord(790000L + sdId, sdId, false));
            }
        }

        var seenUfTutorials = new HashSet<long>(profile.UnlockFunctionTutorialIds);
        foreach (long ufId in profile.UnlockedFunctionIds)
        {
            if (seenUfTutorials.Add(ufId))
            {
                profile.UnlockFunctionTutorialIds.Add(ufId);
            }
        }
    }

    private static bool TryReadTaggedRow(object? entry, out int tag, out object? row)
    {
        tag = 0;
        row = null;

        if (entry is object?[] arr && arr.Length >= 2 && TryConvertToInt(arr[0], out tag))
        {
            row = arr[1];
            return true;
        }

        if (entry is IList list && list.Count >= 2 && TryConvertToInt(list[0], out tag))
        {
            row = list[1];
            return true;
        }

        return false;
    }

    private static bool TryReadLong(object row, int index, string key, out long value)
    {
        value = 0;
        return TryGetField(row, index, key, out object? raw) && raw is not null && TryConvertToLong(raw, out value);
    }

    private static bool TryReadInt(object row, int index, string key, out int value)
    {
        value = 0;
        return TryGetField(row, index, key, out object? raw) && raw is not null && TryConvertToInt(raw, out value);
    }

    private static bool TryReadFloat(object row, int index, string key, out float value)
    {
        value = 0;
        if (!TryGetField(row, index, key, out object? raw) || raw is null)
        {
            return false;
        }

        switch (raw)
        {
            case float f:
                value = f;
                return true;
            case double d:
                value = (float)d;
                return true;
            case decimal dec:
                value = (float)dec;
                return true;
            default:
                if (TryConvertToLong(raw, out long l))
                {
                    value = l;
                    return true;
                }
                return false;
        }
    }

    private static bool TryGetField(object row, int index, string key, out object? value)
    {
        value = null;

        if (row is object?[] arr)
        {
            if ((uint)index < (uint)arr.Length)
            {
                value = arr[index];
                return true;
            }
            return false;
        }

        if (row is IList list)
        {
            if ((uint)index < (uint)list.Count)
            {
                value = list[index];
                return true;
            }
            return false;
        }

        if (row is IDictionary dict && dict.Contains(key))
        {
            value = dict[key];
            return true;
        }

        return false;
    }

    private static bool TryConvertToLong(object? raw, out long value)
    {
        switch (raw)
        {
            case long l:
                value = l;
                return true;
            case int i:
                value = i;
                return true;
            case short s:
                value = s;
                return true;
            case sbyte sb:
                value = sb;
                return true;
            case byte b:
                value = b;
                return true;
            case ushort us:
                value = us;
                return true;
            case uint ui:
                value = ui;
                return true;
            case ulong ul when ul <= long.MaxValue:
                value = (long)ul;
                return true;
            case string str when long.TryParse(str, out long parsed):
                value = parsed;
                return true;
            default:
                value = 0;
                return false;
        }
    }

    private static bool TryConvertToInt(object? raw, out int value)
    {
        if (TryConvertToLong(raw, out long l) && l >= int.MinValue && l <= int.MaxValue)
        {
            value = (int)l;
            return true;
        }

        value = 0;
        return false;
    }
}
