using System.Text.Json;
using System.Text.Json.Nodes;
using PrivateServer.Codec;

namespace PrivateServer.State;

/// <summary>
/// Thread-safe JSON persistence for the local private server profile (private_save.json).
/// </summary>
public sealed class SaveStore
{
    public const int UserObjectTag = 0;
    public const int EpisodeObjectTag = 7;
    public const int CurrencyObjectTag = 26;
    public const int CharacterObjectTag = 40;
    public const int CharacterBaseObjectTag = 119;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
    };

    private static readonly string[] SensitiveKeys =
    {
        "AccessToken",
        "Token",
        "RefreshToken",
        "GuestUpgradeToken",
        "GameAccountId",
        "DeviceId",
        "SasToken",
        "Authorization",
        "Bearer",
        "Secret",
        "Password",
    };

    private readonly string _savePath;
    private readonly object _sync = new();
    private readonly Dictionary<long, List<long>> _gachaDetailsByGachaId = new();
    private readonly Dictionary<long, int> _gachaRollCountByDetailId = new();
    private readonly Dictionary<long, List<(long CharacterMasterId, float Probability)>> _selectableWishByDetailId = new();
    private SaveProfile _profile;

    public SaveStore(string savePath, string? masterDataPath = null)
    {
        if (string.IsNullOrWhiteSpace(savePath))
        {
            throw new ArgumentException("Save path must not be empty.", nameof(savePath));
        }

        _savePath = Path.GetFullPath(savePath);
        _profile = LoadOrSeed(masterDataPath);
    }

    /// <summary>
    /// Return a defensive copy of the current save profile.
    /// </summary>
    public SaveProfile GetProfile()
    {
        lock (_sync)
        {
            return _profile.Clone();
        }
    }

    /// <summary>
    /// Return read-only gacha detail IDs and wish-selectable characters hydrated from master_data.bin and SaveProfile.
    /// </summary>
    public (IReadOnlyList<long> DetailMasterIds, IReadOnlyList<(long CharacterMasterId, float Probability)> SelectableCharacters)
        GetGachaWishListLookup(long gachaMasterId)
    {
        lock (_sync)
        {
            List<long> detailIds = _gachaDetailsByGachaId.TryGetValue(gachaMasterId, out List<long>? foundDetails) && foundDetails.Count > 0
                ? new List<long>(foundDetails)
                : new List<long> { gachaMasterId * 10L + 1L };

            var selectable = new List<(long CharacterMasterId, float Probability)>();
            var seenChars = new HashSet<long>();
            foreach (long detailId in detailIds)
            {
                if (_selectableWishByDetailId.TryGetValue(detailId, out List<(long CharacterMasterId, float Probability)>? entries))
                {
                    foreach ((long charId, float prob) in entries)
                    {
                        if (seenChars.Add(charId))
                        {
                            selectable.Add((charId, prob));
                        }
                    }
                }
            }

            if (selectable.Count == 0 && _profile.Characters.Count > 0)
            {
                List<CharacterRecord> preferred = _profile.Characters.Where(c => c.Rarity >= 3).ToList();
                IReadOnlyList<CharacterRecord> source = preferred.Count > 0 ? preferred : _profile.Characters;
                float prob = 1.0f / source.Count;
                foreach (CharacterRecord ch in source.OrderBy(c => c.CharacterMasterId))
                {
                    if (seenChars.Add(ch.CharacterMasterId))
                    {
                        selectable.Add((ch.CharacterMasterId, prob));
                    }
                }
            }

            return (detailIds, selectable);
        }
    }

    /// <summary>
    /// Return expected pull count (1 or 10) for a GachaDetailMasterId, defaulting to 10.
    /// </summary>
    public int GetGachaRollCount(long gachaDetailMasterId)
    {
        lock (_sync)
        {
            return _gachaRollCountByDetailId.TryGetValue(gachaDetailMasterId, out int cnt) && cnt > 0
                ? cnt
                : 10;
        }
    }

    /// <summary>
    /// Apply a thread-safe mutation to the persisted <see cref="SaveProfile"/> and flush to disk.
    /// </summary>
    public T UpdateProfile<T>(Func<SaveProfile, T> mutator)
    {
        ArgumentNullException.ThrowIfNull(mutator);
        lock (_sync)
        {
            T result = mutator(_profile);
            SaveToDiskLocked();
            return result;
        }
    }

    /// <summary>
    /// Build the list of [tag, payload] IDataObject entries for GET /api/data/user.
    /// </summary>
    public List<object?[]> GetUserDataObjects()
    {
        lock (_sync)
        {
            UserProfile u = _profile.User;
            CurrencyProfile c = _profile.Currency;
            DateTimeOffset nowUtc = DateTimeOffset.UtcNow;

            var objects = new List<object?[]>(256);

            // User (tag 0): 13-element positional array
            AddTagged(objects, UserObjectTag,
                u.Id,
                u.Name,
                u.Comment,
                u.PlayerRank,
                u.RankPoint,
                u.VipRank,
                u.FriendMemoryMasterId,
                u.TrophyMasterId,
                u.Code,
                u.IsTutorialCompleted,
                u.TotalCombatPower,
                u.IsReceiveCircleInvitation,
                u.WorldMasterId);

            // Currency (tag 26): [UserId, Money, FreeGem]
            AddTagged(objects, CurrencyObjectTag, u.Id, c.Money, c.FreeGem);

            AppendCharacterAndStoryObjects(objects, nowUtc);
            AppendPartyObjects(objects);
            AppendHomeAndProgressionObjects(objects, u, nowUtc);
            AppendBaseAndMazeObjects(objects, u, nowUtc);
            AppendGachaShopAndMissionObjects(objects, u, nowUtc);

            return objects;
        }
    }

    private void AppendCharacterAndStoryObjects(List<object?[]> objects, DateTimeOffset nowUtc)
    {
        var defaultCostumeByBase = new Dictionary<long, long>();
        foreach (CharacterRecord ch in _profile.Characters)
        {
            objects.Add(ToTaggedCharacter(ch));
            if (ch.CharacterBaseId > 0 && !defaultCostumeByBase.ContainsKey(ch.CharacterBaseId))
            {
                defaultCostumeByBase[ch.CharacterBaseId] = ch.CharacterMasterId;
            }
        }

        var emittedBases = new HashSet<long>();
        foreach (CharacterBaseRecord cb in _profile.CharacterBases)
        {
            emittedBases.Add(cb.CharacterBaseMasterId);
            long costumeId = cb.CostumeCharacterMasterId > 0
                ? cb.CostumeCharacterMasterId
                : (defaultCostumeByBase.TryGetValue(cb.CharacterBaseMasterId, out long fallbackCostume)
                    ? fallbackCostume
                    : 0L);
            objects.Add(ToTaggedCharacterBase(cb with { CostumeCharacterMasterId = costumeId }));
        }

        foreach (long baseId in _profile.UnlockedCharacterBaseIds)
        {
            if (emittedBases.Add(baseId))
            {
                long? defaultCostume = defaultCostumeByBase.TryGetValue(baseId, out long cid) ? cid : null;
                AddTagged(objects, CharacterBaseObjectTag, baseId, baseId, defaultCostume, null);
            }
        }

        foreach (EpisodeRecord ep in _profile.Episodes)
        {
            // Episode (tag 7): [Id, EpisodeMasterId, IsRead]
            AddTagged(objects, EpisodeObjectTag, ep.Id, ep.EpisodeMasterId, ep.IsRead);
        }

        foreach (CharacterSkillRecord sk in _profile.CharacterSkills)
        {
            // CharacterSkill (tag 55): [Id, CharacterMasterId, CharacterSkillMasterId, Level]
            AddTagged(objects, 55, sk.Id, sk.CharacterMasterId, sk.CharacterSkillMasterId, sk.Level);
        }

        foreach (ModuleRecord mod in _profile.Modules)
        {
            // Module (tag 225): [Id, CharacterId, ModuleMasterId, Tier, Level]
            AddTagged(objects, 225, mod.Id, mod.CharacterId, mod.ModuleMasterId, mod.Tier, mod.Level);
        }

        foreach (LocationClearRecord loc in _profile.Locations)
        {
            // Location (tag 75): [Id, LocationMasterId, ClearedSequence, LastViewedChangeStageSequence, SequenceUpdatedAt, DailyTryCount]
            AddTagged(objects, 75, loc.LocationMasterId, loc.LocationMasterId, loc.MaxSequence, loc.MaxSequence, nowUtc, 0);
        }

        foreach (long memId in _profile.UnlockedMemoryIds)
        {
            // Memory (tag 38): [Id, MMemoryId, ReceivedAt]
            AddTagged(objects, 38, memId, memId, nowUtc);
        }
    }

    private void AppendPartyObjects(List<object?[]> objects)
    {
        foreach (PartyRecord party in _profile.Parties)
        {
            // Party (tag 68): [Id, Type, Order, Name]
            AddTagged(objects, 68, party.Id, party.Type, party.Order, party.Name);
        }

        foreach (PartyCharacterRecord pc in _profile.PartyCharacters)
        {
            // PartyCharacter (tag 69): 6-element [Id, PartyId, Position, null, CharacterId, TrialPartyCharacterMasterId]
            AddTagged(objects, 69, pc.Id, pc.PartyId, pc.Position, null, pc.CharacterId, pc.TrialPartyCharacterMasterId);
        }

        foreach (PartyMemoryRecord pm in _profile.PartyMemories)
        {
            // PartyMemory (tag 70): [Id, PartyId, Position, MemoryId]
            AddTagged(objects, 70, pm.Id, pm.PartyId, pm.Position, pm.MemoryId);
        }
    }

    private void AppendHomeAndProgressionObjects(List<object?[]> objects, UserProfile u, DateTimeOffset nowUtc)
    {
        UserThumbnailRecord thumb = _profile.UserThumbnail ?? new UserThumbnailRecord(u.Id, 8L, null, 10001L, null);
        AddTagged(objects, 1, thumb.Id, thumb.ThumbnailFrameMasterId, thumb.CharacterMasterId, thumb.MemoryMasterId, thumb.PlayerThumbnailMasterId); // UserThumbnail

        IReadOnlyList<long> bgIds = _profile.UnlockedHomeBackgroundIds.Count > 0
            ? _profile.UnlockedHomeBackgroundIds
            : new[] { 1L };
        foreach (long bgId in bgIds)
        {
            AddTagged(objects, 20, 10000L + bgId, bgId); // HomeBackground
        }

        IReadOnlyList<long> bgmIds = _profile.UnlockedHomeSoundtrackIds.Count > 0
            ? _profile.UnlockedHomeSoundtrackIds
            : new[] { 2L };
        foreach (long bgmId in bgmIds)
        {
            AddTagged(objects, 22, 10000L + bgmId, bgmId); // HomeSoundtrack
        }

        foreach (long ufId in _profile.UnlockedFunctionIds)
        {
            AddTagged(objects, 232, ufId, ufId, 2); // UnlockFunction (OpenViewed)
        }

        foreach (long uftId in _profile.UnlockFunctionTutorialIds)
        {
            AddTagged(objects, 269, 10000L + uftId, uftId); // UnlockFunctionTutorial
        }

        foreach (long egId in _profile.UnlockedEventGroupIds)
        {
            AddTagged(objects, 280, egId, egId, true); // EventGroup
        }

        foreach (long caId in _profile.UnlockedChapterActivateIds)
        {
            AddTagged(objects, 297, caId, caId); // ChapterActivate
        }

        if (_profile.HomeBackgroundSlots.Count > 0)
        {
            foreach (HomeBackgroundSlotRecord s in _profile.HomeBackgroundSlots)
            {
                objects.Add(ToTaggedHomeBackgroundSlot(s));
            }
        }
        else
        {
            long? firstCharMasterId = _profile.Characters.Count > 0 ? _profile.Characters[0].CharacterMasterId : null;
            for (int bgSlot = 1; bgSlot <= 10; bgSlot++)
            {
                bool isAdultSlot = bgSlot <= 5;
                AddTagged(objects, 3,
                    10010L + bgSlot, bgSlot, 1, 1L, firstCharMasterId,
                    null, null, null, null, null, isAdultSlot, null); // HomeBackgroundConfigurationSlot
            }
        }

        HomeSoundtrackConfigRecord bgmCfg = _profile.HomeSoundtrackConfig ?? new HomeSoundtrackConfigRecord(u.Id, 2L, false, Array.Empty<long>());
        AddTagged(objects, 4, bgmCfg.Id, bgmCfg.HomeSoundtrackMasterId, bgmCfg.IsRandom); // HomeSoundtrackConfiguration
        AddTagged(objects, 24, 13505L, 8); // ThumbnailFrame

        HomeBackgroundConfigRecord bgCfg = _profile.HomeBackgroundConfig ?? new HomeBackgroundConfigRecord(u.Id, false, 1);
        AddTagged(objects, 190, bgCfg.Id, bgCfg.IsRandom, bgCfg.LastViewSlotNumber); // HomeBackgroundConfiguration
        AddTagged(objects, 85, u.Id, 1); // Simulation

        LevelLinkStateRecord llState = _profile.LevelLinkState ?? new LevelLinkStateRecord(u.Id, 10, 200, 206, false);
        AddTagged(objects, 60, llState.Id, llState.MaxSlot, llState.MaxLevel, llState.UpperLevel, llState.IsLock); // LevelLink

        if (_profile.LevelLinkSlots.Count > 0)
        {
            foreach (LevelLinkSlotRecord slot in _profile.LevelLinkSlots)
            {
                AddTagged(objects, 62, slot.Id, slot.LevelLinkId, slot.CharacterMasterId, slot.FinishCoolTime, slot.Position);
                CharacterRecord? ch = _profile.Characters.FirstOrDefault(c => c.CharacterMasterId == slot.CharacterMasterId);
                AddTagged(objects, 140, 210000L + slot.Position, slot.CharacterMasterId, ch?.Level ?? 100);
            }
        }
        else
        {
            for (int llSlot = 0; llSlot < Math.Min(5, _profile.Characters.Count); llSlot++)
            {
                CharacterRecord llChar = _profile.Characters[llSlot];
                AddTagged(objects, 62, 200001L + llSlot, u.Id, llChar.CharacterMasterId, null, llSlot + 1); // LevelLinkSlot
                AddTagged(objects, 140, 210001L + llSlot, llChar.CharacterMasterId, llChar.Level); // LevelLinkSyncLevel
            }
        }

        AddTagged(objects, 267, u.Id, null); // SerialCodeStatus
        AddTagged(objects, 272, u.Id, 5, 1, true, null, false); // Account
        AddTagged(objects, 146, u.Id, new int[] { -1, -1, -1, -1, -1, -1, -1, -1 }); // Tutorial

        VipRankRecord vip = _profile.VipRank ?? new VipRankRecord(u.Id, u.VipRank, 0, nowUtc, null);
        AddTagged(objects, 181, vip.Id, vip.Rank, vip.Point, vip.RewardReceivableAt, vip.ProductPurchasableAt); // VipRank

        foreach (TrophyRecord tr in _profile.Trophies)
        {
            AddTagged(objects, 23, tr.Id, tr.TrophyMasterId, tr.IsNew); // Trophy
        }

        foreach (SdCharacterRecord sd in _profile.SdCharacters)
        {
            AddTagged(objects, 295, sd.Id, sd.SdCharacterMasterId, sd.IsNew); // SdCharacter
        }
    }

    private void AppendBaseAndMazeObjects(List<object?[]> objects, UserProfile u, DateTimeOffset nowUtc)
    {
        MiningStateRecord mining = _profile.MiningState ?? new MiningStateRecord(u.Id, 1L, 29, 2, 1, 8L, nowUtc);
        AddTagged(objects, 45, mining.Id, mining.CurrentLevel, mining.StartedAt); // MiningMinute
        AddTagged(objects, 230, mining.Id, mining.MiningMasterId, mining.CurrentLevel, mining.Point, mining.TodaySkipCount, mining.SdCharacterMasterId); // Mining

        foreach (ItemRecord item in _profile.Items)
        {
            AddTagged(objects, 18, item.Id, item.ItemMasterId, item.Stock, item.OverallStock); // Item
        }

        foreach (ActuatorRecord act in _profile.Actuators)
        {
            AddTagged(objects, 33, act.Id, act.ActuatorMasterId, act.Level); // Actuator
        }

        foreach (TypeEquipmentRecord eq in _profile.TypeEquipments)
        {
            AddTagged(objects, 196, eq.Id, eq.TypeEquipmentMasterId, eq.Level, eq.Progress, eq.Hp, eq.Attack, eq.Defense); // TypeEquipment
        }

        foreach (MiningBonusRecord mb in _profile.MiningBonuses)
        {
            AddTagged(objects, 47, mb.Id, mb.MiningBonusMasterId, mb.Level, mb.Progress, mb.BonusValue); // MiningBonus
        }

        foreach (MazeRecord maze in _profile.Mazes)
        {
            AddTagged(objects, 192, maze.Id, maze.MazeMasterId, maze.MaxClearedLevelMasterId, maze.CanReceiveDailyRewards, maze.MaxClearedThreatLevel); // Maze
        }

        foreach (MazeBonusRecord mb in _profile.MazeBonuses)
        {
            AddTagged(objects, 133, mb.Id, mb.MazeBonusMasterId, mb.Level, mb.Progress, mb.BonusValue, mb.BonusPercent); // MazeBonus
        }

        foreach (MazeMissionRecord mm in _profile.MazeMissions)
        {
            AddTagged(objects, 151, mm.Id, mm.MazeMissionMasterId, mm.CurrentCount); // MazeMission
        }

        foreach (VolunteerRecord vol in _profile.Volunteers)
        {
            AddTagged(objects, 36, vol.Id, vol.VolunteerMasterId, vol.CompletedCount, vol.StartedAt, vol.CharacterId1, vol.CharacterId2, vol.CharacterId3); // Volunteer
        }

        TacticRecord tactic = _profile.Tactic ?? new TacticRecord(u.Id, 15L, 1, 1);
        AddTagged(objects, 167, tactic.Id, tactic.TacticMasterId, tactic.CurrentGroupNumber, tactic.DrawCount); // Tactic

        IEnumerable<TacticCycleQuestRecord> cycleQuests = _profile.TacticCycleQuests.Count > 0
            ? _profile.TacticCycleQuests
            : new[] { new TacticCycleQuestRecord(900001L, tactic.TacticMasterId, 1, 1) };
        foreach (TacticCycleQuestRecord cq in cycleQuests)
        {
            AddTagged(objects, 176, cq.Id, cq.TacticMasterId, cq.GroupNumber, cq.TacticDrawFlag); // TacticCycleQuest
        }

        TacticDayResultRecord dayResult = _profile.TacticDayResult ?? new TacticDayResultRecord(u.Id, nowUtc, 1);
        AddTagged(objects, 168, dayResult.Id, dayResult.LastReceivedAt, dayResult.FirstDifficultSequence); // TacticDayResult

        foreach (SpotAreaOpenRecord sa in _profile.SpotAreaOpens)
        {
            AddTagged(objects, 202, sa.Id, sa.SpotAreaMasterId, sa.IsFirstView); // SpotAreaOpen
        }

        AddTagged(objects, 203, u.Id, _profile.SpotMeetingCharacterMasterIds.ToArray()); // SpotMeeting

        long[] dailySpotIds = _profile.SpotCharacters.Take(5).Select(sc => sc.Id).ToArray();
        AddTagged(objects, 204, u.Id, 0, dailySpotIds); // SpotDaily

        foreach (SpotCharacterRecord sc in _profile.SpotCharacters)
        {
            AddTagged(objects, 206, sc.Id, sc.SpotCharacterMasterId, sc.FirstReadAt); // SpotCharacter
        }
    }

    private void AppendGachaShopAndMissionObjects(List<object?[]> objects, UserProfile u, DateTimeOffset nowUtc)
    {
        foreach (GachaStepRecord gs in _profile.GachaSteps)
        {
            AddTagged(objects, 124, gs.Id, gs.GachaMasterId, gs.Step); // GachaStep
        }

        foreach (GachaWishRecord gw in _profile.GachaWishes)
        {
            // GachaWish (tag 125): 21 elements
            AddTagged(objects, 125,
                gw.Id, gw.GachaMasterId, gw.IsUnlocked,
                gw.Aggressive1, gw.Aggressive2, gw.Aggressive3, gw.Aggressive4,
                gw.Smart1, gw.Smart2, gw.Smart3, gw.Smart4,
                gw.Shy1, gw.Shy2, gw.Shy3, gw.Shy4,
                gw.Cute1, gw.Cute2, gw.Cute3, gw.Cute4,
                gw.Comical1, gw.Clever1);
        }

        foreach (GachaRecord g in _profile.Gachas)
        {
            AddTagged(objects, 207, g.Id, g.GachaDetailMasterId, g.RolledAt); // Gacha
        }

        foreach (ShopProductRecord sp in _profile.ShopProducts)
        {
            AddTagged(objects, 162, sp.Id, sp.ShopProductMasterId, sp.BoughtDate ?? DateTimeOffset.UnixEpoch, sp.BoughtCount); // ShopProduct
        }

        foreach (long viewedId in _profile.ViewedShopProductIds)
        {
            AddTagged(objects, 182, 10000L + viewedId, viewedId); // ViewedShopProduct
        }

        foreach (RegistrationLimitedShopProductRecord rl in _profile.RegistrationLimitedShopProducts)
        {
            AddTagged(objects, 283, rl.Id, rl.ShopProductMasterId, rl.StartDate, rl.EndDate); // RegistrationLimitedShopProduct
        }

        foreach (ExchangeThingRecord ex in _profile.ExchangeThings)
        {
            AddTagged(objects, 81, ex.Id, ex.ExchangeMasterId, ex.ExchangeThingMasterId, ex.Quantity); // ExchangeThing
        }

        foreach (MissionRecord m in _profile.Missions)
        {
            AddTagged(objects, 101,
                m.Id, m.MissionMasterId, m.CurrentStageId, m.CurrentCount,
                m.ClearedStageOrder, m.RewardReceivedStageOrder,
                m.IsCleared, m.IsRewardReceived, m.Category); // Mission
        }

        foreach (MissionPointRecord mp in _profile.MissionPoints)
        {
            AddTagged(objects, 102, mp.Id, mp.MissionPointMasterId, mp.Quantity); // MissionPoint
        }

        foreach (GradualMissionGroupRecord gm in _profile.GradualMissionGroups)
        {
            AddTagged(objects, 239, gm.Id, gm.GradualMissionGroupMasterId, gm.StartDate, gm.EndDate, gm.IsCompleted); // GradualMissionGroup
        }

        foreach (LoginBonusRecord lb in _profile.LoginBonuses)
        {
            AddTagged(objects, 117, lb.Id, lb.LoginBonusMasterId, lb.LoginCount, lb.Day, lb.CollectableDays?.ToArray(), lb.IsFinish, lb.EndAt); // LoginBonus
        }

        foreach (LoginBonusCollectionRecord lbc in _profile.LoginBonusCollections)
        {
            AddTagged(objects, 118, lbc.Id, lbc.LoginBonusMasterId, lbc.CollectedCount, lbc.AdditionalCount); // LoginBonusCollection
        }

        foreach (FlashRecord fl in _profile.Flashes)
        {
            AddTagged(objects, 180, fl.Id, fl.FlashMasterId, fl.CloseDateTime); // Flash
        }
    }

    public static object?[] ToTaggedCharacter(CharacterRecord ch) => new object?[]
    {
        CharacterObjectTag,
        new object?[]
        {
            ch.Id,
            ch.CharacterMasterId,
            ch.Rarity,
            ch.Level,
            ch.AffectionLevel,
            ch.AffectionLevelPoint,
            ch.OperatingSystemLevel,
            ch.CombatPower,
            ch.ViewExSkillCharacterMasterId,
            ch.ViewCockpitCharacterMasterId,
        },
    };

    public static object?[] ToTaggedCharacterBase(CharacterBaseRecord cb) => new object?[]
    {
        CharacterBaseObjectTag,
        new object?[]
        {
            cb.Id,
            cb.CharacterBaseMasterId,
            cb.CostumeCharacterMasterId,
            cb.CostumeCharacterExtensionMasterId,
        },
    };

    public static object?[] ToTaggedHomeBackgroundSlot(HomeBackgroundSlotRecord s) => new object?[]
    {
        3,
        new object?[]
        {
            s.Id,
            s.Slot,
            s.Type,
            s.HomeBackgroundMasterId,
            s.CharacterMasterId1,
            s.CharacterMasterJson1,
            s.CharacterMasterId2,
            s.CharacterMasterJson2,
            s.MemoryMasterId,
            s.HomeScenarioMasterId,
            s.IsAdult,
            s.HomeIllustrationMasterId,
        },
    };

    private static void AddTagged(List<object?[]> objects, int tag, params object?[] payload)
    {
        objects.Add(new object?[] { tag, payload });
    }

    /// <summary>
    /// Mark an episode as read and persist the updated save file to disk.
    /// </summary>
    public EpisodeRecord MarkEpisodeRead(long episodeId, long? locationId = null)
    {
        return UpdateProfile(profile =>
        {
            int idx = profile.Episodes.FindIndex(e => e.EpisodeMasterId == episodeId || e.Id == episodeId);
            EpisodeRecord updated;
            if (idx >= 0)
            {
                EpisodeRecord existing = profile.Episodes[idx];
                updated = existing with
                {
                    IsRead = true,
                    LocationId = locationId ?? existing.LocationId,
                };
                profile.Episodes[idx] = updated;
            }
            else
            {
                updated = new EpisodeRecord(
                    Id: episodeId,
                    EpisodeMasterId: episodeId,
                    IsRead: true,
                    LocationId: locationId);
                profile.Episodes.Add(updated);
            }

            return updated;
        });
    }

    private SaveProfile LoadOrSeed(string? masterDataPath)
    {
        lock (_sync)
        {
            MasterDataPackage? masterPkg = null;
            if (masterDataPath is not null && File.Exists(masterDataPath))
            {
                masterPkg = ApiEnvelope.DecodeMasterDataFile(masterDataPath);
                IndexGachaMasterLookupLocked(masterPkg.Objects);
            }

            if (File.Exists(_savePath))
            {
                string rawJson = File.ReadAllText(_savePath);
                bool modified;
                SaveProfile loaded = LoadAndSanitizeSnapshot(rawJson, out modified);

                if (masterPkg is not null &&
                    (NeedsMasterHydration(loaded) ||
                     !string.Equals(loaded.MasterDataVersion, masterPkg.Version, StringComparison.Ordinal)))
                {
                    loaded.MasterDataVersion = masterPkg.Version;
                    UnlockAllBuilder.PopulateFromObjects(loaded, masterPkg.Objects);
                    modified = true;
                }
                else if (NeedsFallbackHydration(loaded))
                {
                    UnlockAllBuilder.PopulateFromObjects(loaded, Array.Empty<object?>());
                    modified = true;
                }

                if (loaded.UnlockFunctionTutorialIds.Count == 0)
                {
                    loaded.UnlockFunctionTutorialIds.AddRange(new[] { 1L, 3L });
                    modified = true;
                }

                _profile = loaded;
                if (modified)
                {
                    SaveToDiskLocked();
                }

                return _profile;
            }

            SaveProfile seeded = SaveProfile.CreateSyntheticDefault();
            if (masterPkg is not null)
            {
                seeded.MasterDataVersion = masterPkg.Version;
                UnlockAllBuilder.PopulateFromObjects(seeded, masterPkg.Objects);
            }
            else
            {
                UnlockAllBuilder.PopulateFromObjects(seeded, Array.Empty<object?>());
            }

            if (seeded.UnlockFunctionTutorialIds.Count == 0)
            {
                seeded.UnlockFunctionTutorialIds.AddRange(new[] { 1L, 3L });
            }

            _profile = seeded;
            SaveToDiskLocked();
            return _profile;
        }
    }

    private void IndexGachaMasterLookupLocked(IReadOnlyList<object?> masterObjects)
    {
        foreach (object? entry in masterObjects)
        {
            if (entry is not System.Collections.IList pair || pair.Count < 2 || pair[0] is null || pair[1] is not System.Collections.IList row)
            {
                continue;
            }

            int tag = Convert.ToInt32(pair[0]);
            if (tag == UnlockAllBuilder.MasterGachaDetailTag && row.Count >= 2 && row[0] is not null && row[1] is not null)
            {
                long detailId = Convert.ToInt64(row[0]);
                long gachaId = Convert.ToInt64(row[1]);
                if (!_gachaDetailsByGachaId.TryGetValue(gachaId, out List<long>? details))
                {
                    details = new List<long>();
                    _gachaDetailsByGachaId[gachaId] = details;
                }
                if (!details.Contains(detailId))
                {
                    details.Add(detailId);
                }
                if (row.Count >= 5 && row[4] is not null)
                {
                    _gachaRollCountByDetailId[detailId] = Math.Clamp(Convert.ToInt32(row[4]), 1, 10);
                }
            }
            else if (tag == 149 && row.Count >= 3 && row[1] is not null && row[2] is System.Collections.IList boxes)
            {
                long detailId = Convert.ToInt64(row[1]);
                var list = new List<(long, float)>();
                foreach (object? boxObj in boxes)
                {
                    if (boxObj is System.Collections.IList box && box.Count >= 4 && box[3] is System.Collections.IList things)
                    {
                        foreach (object? thingObj in things)
                        {
                            if (thingObj is System.Collections.IList thing && thing.Count >= 5 &&
                                thing[0] is not null && Convert.ToInt32(thing[0]) == 2 &&
                                thing[1] is not null && thing[4] is not null && Convert.ToBoolean(thing[4]))
                            {
                                long charId = Convert.ToInt64(thing[1]);
                                float prob = thing[3] is not null ? Convert.ToSingle(thing[3]) : 0.01f;
                                list.Add((charId, prob));
                            }
                        }
                    }
                }
                if (list.Count > 0)
                {
                    _selectableWishByDetailId[detailId] = list;
                }
            }
        }
    }

    private static bool NeedsMasterHydration(SaveProfile p) =>
        p.Characters.Count == 0 ||
        p.Locations.Count == 0 ||
        p.UnlockedFunctionIds.Count == 0 ||
        p.Mazes.Count == 0 ||
        p.Parties.Count < UnlockAllBuilder.StandardPartySlots.Length ||
        p.Items.Count == 0 ||
        p.Tactic is null ||
        p.TacticCycleQuests.Count == 0 ||
        p.TacticDayResult is null ||
        p.VipRank is null ||
        p.GachaSteps.Count == 0 ||
        p.GachaWishes.Count == 0 ||
        p.ShopProducts.Count == 0 ||
        p.Missions.Count == 0;

    private static bool NeedsFallbackHydration(SaveProfile p) =>
        p.Parties.Count < UnlockAllBuilder.StandardPartySlots.Length ||
        p.Items.Count == 0 ||
        p.Tactic is null ||
        p.TacticCycleQuests.Count == 0 ||
        p.TacticDayResult is null ||
        p.VipRank is null ||
        p.GachaWishes.Count == 0 ||
        p.GachaSteps.Count == 0 ||
        p.Gachas.Count == 0 ||
        p.ShopProducts.Count == 0 ||
        p.Missions.Count == 0 ||
        p.Mazes.Count == 0;

    private static SaveProfile LoadAndSanitizeSnapshot(string rawJson, out bool modified)
    {
        modified = false;
        JsonNode? root = JsonNode.Parse(rawJson);
        if (root is JsonObject obj && StripSensitiveProperties(obj))
        {
            modified = true;
        }

        SaveProfile profile = (root is not null ? root.Deserialize<SaveProfile>(JsonOptions) : null)
            ?? SaveProfile.CreateSyntheticDefault();

        EnsureListsInitialized(profile);

        if (profile.User.Id != UserProfile.SyntheticUserId)
        {
            profile.User.Id = UserProfile.SyntheticUserId;
            modified = true;
        }

        if (!string.Equals(profile.User.Code, UserProfile.SyntheticUserCode, StringComparison.Ordinal))
        {
            profile.User.Code = UserProfile.SyntheticUserCode;
            modified = true;
        }

        if (string.IsNullOrWhiteSpace(profile.User.Name))
        {
            profile.User.Name = "Commander";
            modified = true;
        }

        if (profile.User.WorldMasterId <= 0)
        {
            profile.User.WorldMasterId = 2L;
            modified = true;
        }

        return profile;
    }

    private static void EnsureListsInitialized(SaveProfile profile)
    {
        profile.User ??= new UserProfile();
        profile.Currency ??= new CurrencyProfile();
        profile.Characters ??= new List<CharacterRecord>();
        profile.Episodes ??= new List<EpisodeRecord>();
        profile.UnlockedCharacterBaseIds ??= new List<long>();
        profile.Locations ??= new List<LocationClearRecord>();
        profile.UnlockedFunctionIds ??= new List<long>();
        profile.UnlockedMemoryIds ??= new List<long>();
        profile.UnlockedHomeBackgroundIds ??= new List<long>();
        profile.UnlockedHomeSoundtrackIds ??= new List<long>();
        profile.UnlockedEventGroupIds ??= new List<long>();
        profile.UnlockedChapterActivateIds ??= new List<long>();
        profile.UnlockedMazeIds ??= new List<long>();
        profile.Mazes ??= new List<MazeRecord>();
        profile.Parties ??= new List<PartyRecord>();
        profile.PartyCharacters ??= new List<PartyCharacterRecord>();
        profile.PartyMemories ??= new List<PartyMemoryRecord>();
        profile.Items ??= new List<ItemRecord>();
        profile.Actuators ??= new List<ActuatorRecord>();
        profile.CharacterSkills ??= new List<CharacterSkillRecord>();
        profile.Modules ??= new List<ModuleRecord>();
        profile.TypeEquipments ??= new List<TypeEquipmentRecord>();
        profile.MiningBonuses ??= new List<MiningBonusRecord>();
        profile.MazeBonuses ??= new List<MazeBonusRecord>();
        profile.MazeMissions ??= new List<MazeMissionRecord>();
        profile.Missions ??= new List<MissionRecord>();
        profile.MissionPoints ??= new List<MissionPointRecord>();
        profile.GradualMissionGroups ??= new List<GradualMissionGroupRecord>();
        profile.Volunteers ??= new List<VolunteerRecord>();
        profile.GachaSteps ??= new List<GachaStepRecord>();
        profile.GachaWishes ??= new List<GachaWishRecord>();
        profile.Gachas ??= new List<GachaRecord>();
        profile.ShopProducts ??= new List<ShopProductRecord>();
        profile.ViewedShopProductIds ??= new List<long>();
        profile.RegistrationLimitedShopProducts ??= new List<RegistrationLimitedShopProductRecord>();
        profile.ExchangeThings ??= new List<ExchangeThingRecord>();
        profile.LoginBonuses ??= new List<LoginBonusRecord>();
        profile.LoginBonusCollections ??= new List<LoginBonusCollectionRecord>();
        profile.Flashes ??= new List<FlashRecord>();
        profile.TacticCycleQuests ??= new List<TacticCycleQuestRecord>();
        profile.SpotAreaOpens ??= new List<SpotAreaOpenRecord>();
        profile.SpotMeetingCharacterMasterIds ??= new List<long>();
        profile.SpotCharacters ??= new List<SpotCharacterRecord>();
        profile.Trophies ??= new List<TrophyRecord>();
        profile.SdCharacters ??= new List<SdCharacterRecord>();
        profile.UnlockFunctionTutorialIds ??= new List<long>();
        profile.HomeBackgroundSlots ??= new List<HomeBackgroundSlotRecord>();
        profile.LevelLinkSlots ??= new List<LevelLinkSlotRecord>();
        profile.CharacterBases ??= new List<CharacterBaseRecord>();
    }

    private static bool StripSensitiveProperties(JsonNode node)
    {
        bool stripped = false;
        if (node is JsonObject obj)
        {
            foreach (string key in obj.Select(kv => kv.Key).ToList())
            {
                if (SensitiveKeys.Any(sk => string.Equals(sk, key, StringComparison.OrdinalIgnoreCase)))
                {
                    obj.Remove(key);
                    stripped = true;
                    continue;
                }

                if (obj[key] is JsonNode child && StripSensitiveProperties(child))
                {
                    stripped = true;
                }
            }
        }
        else if (node is JsonArray arr)
        {
            foreach (JsonNode? item in arr)
            {
                if (item is not null && StripSensitiveProperties(item))
                {
                    stripped = true;
                }
            }
        }

        return stripped;
    }

    private void SaveToDiskLocked()
    {
        string? dir = Path.GetDirectoryName(_savePath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        string json = JsonSerializer.Serialize(_profile, JsonOptions);
        string tempPath = _savePath + ".tmp";
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, _savePath, overwrite: true);
    }
}
