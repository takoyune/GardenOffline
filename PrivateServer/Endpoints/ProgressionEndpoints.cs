using PrivateServer.State;

namespace PrivateServer.Endpoints;

/// <summary>
/// Maps persistent offline mutation endpoints for parties, characters, skills, OS, rarity,
/// LevelLink, actuators, modules, and profile cosmetics.
/// </summary>
public static class ProgressionEndpoints
{
    public static IEndpointRouteBuilder MapProgressionEndpoints(this IEndpointRouteBuilder app)
    {
        MapPartyEndpoints(app);
        MapCharacterEndpoints(app);
        MapLevelLinkEndpoints(app);
        MapActuatorAndModuleEndpoints(app);
        MapProfileCosmeticEndpoints(app);
        return app;
    }

    private static void MapPartyEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/party/save-parties", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            object?[] editParties = body.Length > 0 ? MsgPackResults.ToArray(body[0]) : Array.Empty<object?>();
            saveStore.UpdateProfile(p =>
            {
                foreach (object? entry in editParties)
                {
                    object?[] partyEdit = MsgPackResults.ToArray(entry);
                    long? partyId = partyEdit.Length > 0 ? MsgPackResults.ToNullableLong(partyEdit[0]) : null;
                    object?[] slots = partyEdit.Length > 1 ? MsgPackResults.ToArray(partyEdit[1]) : Array.Empty<object?>();
                    if (partyId is long pid)
                    {
                        ApplyPartySlots(p, pid, slots, updateCharacters: true, updateMemories: true);
                    }
                }
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/party/{partyId:long}", async (long partyId, HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            object?[] slots = body.Length > 0 ? MsgPackResults.ToArray(body[0]) : Array.Empty<object?>();
            saveStore.UpdateProfile(p => ApplyPartySlots(p, partyId, slots, updateCharacters: true, updateMemories: true));
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/party/{partyId:long}/characters", async (long partyId, HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            object?[] slots = body.Length > 0 ? MsgPackResults.ToArray(body[0]) : Array.Empty<object?>();
            saveStore.UpdateProfile(p => ApplyPartySlots(p, partyId, slots, updateCharacters: true, updateMemories: false));
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/party/{partyId:long}/memories", async (long partyId, HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            object?[] slots = body.Length > 0 ? MsgPackResults.ToArray(body[0]) : Array.Empty<object?>();
            saveStore.UpdateProfile(p => ApplyPartySlots(p, partyId, slots, updateCharacters: false, updateMemories: true));
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/party/{partyId:long}/name", (long partyId, string? name, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                int idx = p.Parties.FindIndex(x => x.Id == partyId);
                if (idx >= 0)
                {
                    p.Parties[idx] = p.Parties[idx] with { Name = name ?? "" };
                }
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });
    }

    private static void MapCharacterEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/character/levelups", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            object?[] present = saveStore.UpdateProfile(p =>
            {
                var updated = new List<object?>();
                foreach (object? item in body)
                {
                    object?[] row = MsgPackResults.ToArray(item);
                    long? charId = row.Length > 0 ? MsgPackResults.ToNullableLong(row[0]) : null;
                    int? toLevel = row.Length > 2 ? MsgPackResults.ToNullableInt(row[2]) : null;
                    if (charId is long cid && toLevel is int targetLv)
                    {
                        UpdateCharacterLevel(p, cid, targetLv);
                        CharacterRecord? ch = p.Characters.FirstOrDefault(c => c.Id == cid || c.CharacterMasterId == cid);
                        if (ch is not null) updated.Add(SaveStore.ToTaggedCharacter(ch));
                    }
                }
                return updated.ToArray();
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/character/{uCharacterId:long}/levelup", (long uCharacterId, int? fromLevel, int? toLevel, SaveStore saveStore) =>
        {
            object?[] present = saveStore.UpdateProfile(p =>
            {
                int idx = p.Characters.FindIndex(c => c.Id == uCharacterId || c.CharacterMasterId == uCharacterId);
                if (idx >= 0)
                {
                    int target = toLevel ?? (p.Characters[idx].Level + 1);
                    UpdateCharacterLevel(p, p.Characters[idx].Id, target);
                    return new object?[] { SaveStore.ToTaggedCharacter(p.Characters[idx]) };
                }
                return Array.Empty<object?>();
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/character/rarity/activate/{uCharacterId:long}", (long uCharacterId, SaveStore saveStore) =>
        {
            object?[] present = saveStore.UpdateProfile(p =>
            {
                int idx = p.Characters.FindIndex(c => c.Id == uCharacterId || c.CharacterMasterId == uCharacterId);
                if (idx >= 0)
                {
                    CharacterRecord c = p.Characters[idx];
                    p.Characters[idx] = c with { Rarity = Math.Min(14, c.Rarity + 1), CombatPower = c.CombatPower + 500 };
                    return new object?[] { SaveStore.ToTaggedCharacter(p.Characters[idx]) };
                }
                return Array.Empty<object?>();
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/character/skills/{uCharacterId:long}/{mCharacterSkillId:long}/levelup", (long uCharacterId, long mCharacterSkillId, SaveStore saveStore) =>
        {
            object?[] present = saveStore.UpdateProfile(p =>
            {
                int idx = p.CharacterSkills.FindIndex(s => s.CharacterSkillMasterId == mCharacterSkillId);
                CharacterSkillRecord sk;
                if (idx >= 0)
                {
                    sk = p.CharacterSkills[idx] with { Level = p.CharacterSkills[idx].Level + 1 };
                    p.CharacterSkills[idx] = sk;
                }
                else
                {
                    CharacterRecord? ch = p.Characters.FirstOrDefault(c => c.Id == uCharacterId || c.CharacterMasterId == uCharacterId);
                    long nextId = p.CharacterSkills.Count > 0 ? p.CharacterSkills.Max(s => s.Id) + 1 : 100001L;
                    sk = new CharacterSkillRecord(nextId, ch?.CharacterMasterId ?? uCharacterId, mCharacterSkillId, 2);
                    p.CharacterSkills.Add(sk);
                }
                return new object?[] { new object?[] { 55, new object?[] { sk.Id, sk.CharacterMasterId, sk.CharacterSkillMasterId, sk.Level } } };
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/character/{uCharacterId:long}/operatingSystem/levelUp", (long uCharacterId, SaveStore saveStore) =>
        {
            object?[] present = saveStore.UpdateProfile(p =>
            {
                int idx = p.Characters.FindIndex(c => c.Id == uCharacterId || c.CharacterMasterId == uCharacterId);
                if (idx >= 0)
                {
                    CharacterRecord c = p.Characters[idx];
                    p.Characters[idx] = c with { OperatingSystemLevel = c.OperatingSystemLevel + 1, CombatPower = c.CombatPower + 120 };
                    return new object?[] { SaveStore.ToTaggedCharacter(p.Characters[idx]) };
                }
                return Array.Empty<object?>();
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/character/{uCharacterId:long}/levelReset", (long uCharacterId, SaveStore saveStore) =>
        {
            object?[] present = saveStore.UpdateProfile(p =>
            {
                int idx = p.Characters.FindIndex(c => c.Id == uCharacterId || c.CharacterMasterId == uCharacterId);
                if (idx >= 0)
                {
                    p.Characters[idx] = p.Characters[idx] with { Level = 1 };
                    return new object?[] { SaveStore.ToTaggedCharacter(p.Characters[idx]) };
                }
                return Array.Empty<object?>();
            });
            return MsgPackResults.Ok(Array.Empty<object?[]>(), present: present);
        });

        app.MapPost("/api/characters/{uCharacterId:long}/present", async (long uCharacterId, HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            object?[] presents = body.Length > 0 ? MsgPackResults.ToArray(body[0]) : Array.Empty<object?>();
            object?[] present = saveStore.UpdateProfile(p =>
            {
                int totalQty = 0;
                foreach (object? gift in presents)
                {
                    object?[] pair = MsgPackResults.ToArray(gift);
                    long? itemId = pair.Length > 0 ? MsgPackResults.ToNullableLong(pair[0]) : null;
                    int qty = pair.Length > 1 ? (MsgPackResults.ToNullableInt(pair[1]) ?? 1) : 1;
                    totalQty += Math.Max(1, qty);
                    if (itemId is long iid)
                    {
                        ConsumeItemStockLocked(p, iid, qty);
                    }
                }

                int idx = p.Characters.FindIndex(c => c.Id == uCharacterId || c.CharacterMasterId == uCharacterId);
                if (idx >= 0)
                {
                    CharacterRecord c = p.Characters[idx];
                    int gainedPts = Math.Max(1, totalQty) * 100;
                    p.Characters[idx] = c with
                    {
                        AffectionLevel = Math.Min(30, c.AffectionLevel + Math.Max(1, totalQty)),
                        AffectionLevelPoint = c.AffectionLevelPoint + gainedPts,
                    };
                    return new object?[] { SaveStore.ToTaggedCharacter(p.Characters[idx]) };
                }
                return Array.Empty<object?>();
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/character/costume", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            long? baseId = body.Length > 0 ? MsgPackResults.ToNullableLong(body[0]) : null;
            long? costumeCharId = body.Length > 1 ? MsgPackResults.ToNullableLong(body[1]) : null;
            long? extId = body.Length > 2 ? MsgPackResults.ToNullableLong(body[2]) : null;
            object?[] present = Array.Empty<object?>();
            if (baseId is long bid && costumeCharId is long ccid)
            {
                present = saveStore.UpdateProfile(p =>
                {
                    int idx = p.CharacterBases.FindIndex(cb => cb.CharacterBaseMasterId == bid);
                    CharacterBaseRecord rec = new(bid, bid, ccid, extId);
                    if (idx >= 0)
                    {
                        rec = p.CharacterBases[idx] with
                        {
                            CostumeCharacterMasterId = ccid,
                            CostumeCharacterExtensionMasterId = extId,
                        };
                        p.CharacterBases[idx] = rec;
                    }
                    else
                    {
                        p.CharacterBases.Add(rec);
                    }
                    return new object?[] { SaveStore.ToTaggedCharacterBase(rec) };
                });
            }
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/characters/change-view", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            long? charId = body.Length > 0 ? MsgPackResults.ToNullableLong(body[0]) : null;
            long? viewCharMasterId = body.Length > 1 ? MsgPackResults.ToNullableLong(body[1]) : null;
            int viewType = body.Length > 2 ? (MsgPackResults.ToNullableInt(body[2]) ?? 0) : 0;
            if (charId is long cid)
            {
                saveStore.UpdateProfile(p =>
                {
                    int idx = p.Characters.FindIndex(c => c.Id == cid || c.CharacterMasterId == cid);
                    if (idx >= 0)
                    {
                        CharacterRecord c = p.Characters[idx];
                        p.Characters[idx] = viewType == 1
                            ? c with { ViewCockpitCharacterMasterId = viewCharMasterId }
                            : c with { ViewExSkillCharacterMasterId = viewCharMasterId };
                    }
                    return true;
                });
            }
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });
    }

    private static void MapLevelLinkEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/character/levelLink/open/{position:int}", (int position, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                LevelLinkStateRecord ll = p.LevelLinkState ?? new LevelLinkStateRecord(p.User.Id, 10, 200, 206, false);
                p.LevelLinkState = ll with { MaxSlot = Math.Max(ll.MaxSlot, position) };
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/character/levelLink/unlock", (SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                LevelLinkStateRecord ll = p.LevelLinkState ?? new LevelLinkStateRecord(p.User.Id, 10, 200, 206, false);
                p.LevelLinkState = ll with { MaxLevel = ll.MaxLevel + 5, UpperLevel = ll.UpperLevel + 5, IsLock = false };
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/character/levelLinks/lock", (SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                LevelLinkStateRecord ll = p.LevelLinkState ?? new LevelLinkStateRecord(p.User.Id, 10, 200, 206, false);
                p.LevelLinkState = ll with { IsLock = true };
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/character/levelLinks/{position:int}/set/{uCharacterId:long}", (int position, long uCharacterId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                CharacterRecord? ch = p.Characters.FirstOrDefault(c => c.Id == uCharacterId || c.CharacterMasterId == uCharacterId);
                long charMasterId = ch?.CharacterMasterId ?? uCharacterId;
                int idx = p.LevelLinkSlots.FindIndex(s => s.Position == position);
                var updated = new LevelLinkSlotRecord(200000L + position, p.User.Id, charMasterId, null, position);
                if (idx >= 0) p.LevelLinkSlots[idx] = updated;
                else p.LevelLinkSlots.Add(updated);
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/character/levelLinks/{position:int}/remove", (int position, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                p.LevelLinkSlots.RemoveAll(s => s.Position == position);
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/character/levelLinks/{position:int}/coolTime/release", (int position, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                int idx = p.LevelLinkSlots.FindIndex(s => s.Position == position);
                if (idx >= 0)
                {
                    p.LevelLinkSlots[idx] = p.LevelLinkSlots[idx] with { FinishCoolTime = null };
                }
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });
    }

    private static void MapActuatorAndModuleEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/actuators/{mActuatorId:long}/levelUp", (long mActuatorId, SaveStore saveStore) =>
        {
            object?[] present = saveStore.UpdateProfile(p =>
            {
                int idx = p.Actuators.FindIndex(a => a.ActuatorMasterId == mActuatorId || a.Id == mActuatorId);
                ActuatorRecord act;
                if (idx >= 0)
                {
                    act = p.Actuators[idx] with { Level = p.Actuators[idx].Level + 1 };
                    p.Actuators[idx] = act;
                }
                else
                {
                    long nextId = p.Actuators.Count > 0 ? p.Actuators.Max(a => a.Id) + 1 : 40001L;
                    act = new ActuatorRecord(nextId, mActuatorId, 2);
                    p.Actuators.Add(act);
                }
                return new object?[] { new object?[] { 33, new object?[] { act.Id, act.ActuatorMasterId, act.Level } } };
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/modules/{moduleId:long}/level-up", (long moduleId, int? toLevel, SaveStore saveStore) =>
        {
            object?[] present = saveStore.UpdateProfile(p =>
            {
                int idx = p.Modules.FindIndex(m => m.Id == moduleId);
                if (idx >= 0)
                {
                    ModuleRecord m = p.Modules[idx];
                    ModuleRecord updated = m with { Level = Math.Max(m.Level + 1, toLevel ?? (m.Level + 1)) };
                    p.Modules[idx] = updated;
                    return new object?[] { new object?[] { 225, new object?[] { updated.Id, updated.CharacterId, updated.ModuleMasterId, updated.Tier, updated.Level } } };
                }
                return Array.Empty<object?>();
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/modules/{moduleId:long}/tier-up", (long moduleId, SaveStore saveStore) =>
        {
            object?[] present = saveStore.UpdateProfile(p =>
            {
                int idx = p.Modules.FindIndex(m => m.Id == moduleId);
                if (idx >= 0)
                {
                    ModuleRecord m = p.Modules[idx];
                    ModuleRecord updated = m with { Tier = m.Tier + 1 };
                    p.Modules[idx] = updated;
                    return new object?[] { new object?[] { 225, new object?[] { updated.Id, updated.CharacterId, updated.ModuleMasterId, updated.Tier, updated.Level } } };
                }
                return Array.Empty<object?>();
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/modules/gears/customAndLockSetting", () =>
            MsgPackResults.Ok(CreateSyntheticModuleGears()));

        app.MapPost("/api/modules/{moduleId:long}/gears/custom", (long moduleId, long? moduleGearItemMasterId) =>
            MsgPackResults.Ok(CreateSyntheticModuleGears()));

        app.MapPost("/api/modules/{uModuleId:long}/gears/accept", (long uModuleId) =>
            MsgPackResults.Ok(MsgPackResults.Bool(true)));
    }

    private static void MapProfileCosmeticEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/account/user/profile", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            saveStore.UpdateProfile(p =>
            {
                if (body.Length > 0 && body[0] is string name && !string.IsNullOrWhiteSpace(name))
                    p.User.Name = name;
                if (body.Length > 1 && body[1] is string comment)
                    p.User.Comment = comment;
                if (body.Length > 2 && MsgPackResults.ToNullableBool(body[2]) is bool recv)
                    p.User.IsReceiveCircleInvitation = recv;
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/account/user/comment", async (HttpRequest req, string? comment, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            string? next = comment ?? (body.Length > 0 ? body[0]?.ToString() : null);
            if (next is not null)
            {
                saveStore.UpdateProfile(p => { p.User.Comment = next; return true; });
            }
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/account/user/trophy", (long? mTrophyId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p => { p.User.TrophyMasterId = mTrophyId; return true; });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/account/user/trophies/{mTrophyId:long}/viewed", (long mTrophyId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                int idx = p.Trophies.FindIndex(t => t.TrophyMasterId == mTrophyId);
                if (idx >= 0) p.Trophies[idx] = p.Trophies[idx] with { IsNew = false };
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/account/user/friendMemory", (long? mMemoryId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p => { p.User.FriendMemoryMasterId = mMemoryId; return true; });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/account/user/memory-thumbnail", (long? thumbnailMasterId, long? memoryMasterId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                UserThumbnailRecord cur = p.UserThumbnail ?? new UserThumbnailRecord(p.User.Id, 8L, null, 10001L, null);
                p.UserThumbnail = cur with { ThumbnailFrameMasterId = thumbnailMasterId ?? cur.ThumbnailFrameMasterId, MemoryMasterId = memoryMasterId, CharacterMasterId = null, PlayerThumbnailMasterId = null };
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/account/user/player-thumbnail", (long? thumbnailMasterId, long? playerThumbnailMasterId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                UserThumbnailRecord cur = p.UserThumbnail ?? new UserThumbnailRecord(p.User.Id, 8L, null, 10001L, null);
                p.UserThumbnail = cur with { ThumbnailFrameMasterId = thumbnailMasterId ?? cur.ThumbnailFrameMasterId, PlayerThumbnailMasterId = playerThumbnailMasterId, CharacterMasterId = null, MemoryMasterId = null };
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });
    }

    private static bool ApplyPartySlots(SaveProfile p, long partyId, object?[] slots, bool updateCharacters, bool updateMemories)
    {
        foreach (object? rawSlot in slots)
        {
            object?[] slot = MsgPackResults.ToArray(rawSlot);
            if (slot.Length < 3)
            {
                continue;
            }

            long? charId = MsgPackResults.ToNullableLong(slot[0]);
            long? memId = MsgPackResults.ToNullableLong(slot[1]);
            int pos = MsgPackResults.ToNullableInt(slot[2]) ?? 0;
            long? trialId = slot.Length > 3 ? MsgPackResults.ToNullableLong(slot[3]) : null;
            if (pos <= 0)
            {
                continue;
            }

            if (updateCharacters)
            {
                int idx = p.PartyCharacters.FindIndex(pc => pc.PartyId == partyId && pc.Position == pos);
                if (idx >= 0)
                {
                    p.PartyCharacters[idx] = p.PartyCharacters[idx] with { CharacterId = charId, TrialPartyCharacterMasterId = trialId };
                }
                else
                {
                    long nextId = p.PartyCharacters.Count > 0 ? p.PartyCharacters.Max(x => x.Id) + 1 : 300001L;
                    p.PartyCharacters.Add(new PartyCharacterRecord(nextId, partyId, pos, charId, trialId));
                }
            }

            if (updateMemories)
            {
                int idx = p.PartyMemories.FindIndex(pm => pm.PartyId == partyId && pm.Position == pos);
                if (idx >= 0)
                {
                    p.PartyMemories[idx] = p.PartyMemories[idx] with { MemoryId = memId };
                }
                else
                {
                    long nextId = p.PartyMemories.Count > 0 ? p.PartyMemories.Max(x => x.Id) + 1 : 400001L;
                    p.PartyMemories.Add(new PartyMemoryRecord(nextId, partyId, pos, memId));
                }
            }
        }
        return true;
    }

    private static void UpdateCharacterLevel(SaveProfile p, long charId, int targetLevel)
    {
        int idx = p.Characters.FindIndex(c => c.Id == charId || c.CharacterMasterId == charId);
        if (idx >= 0)
        {
            CharacterRecord c = p.Characters[idx];
            int clamped = Math.Max(1, targetLevel);
            int delta = Math.Max(0, clamped - c.Level);
            p.Characters[idx] = c with { Level = clamped, CombatPower = c.CombatPower + delta * 150 };
        }
    }

    internal static void ConsumeItemStockLocked(SaveProfile p, long itemMasterId, int qty)
    {
        if (qty <= 0) return;
        int idx = p.Items.FindIndex(i => i.ItemMasterId == itemMasterId);
        if (idx >= 0)
        {
            ItemRecord item = p.Items[idx];
            p.Items[idx] = item with { Stock = Math.Max(0, item.Stock - qty) };
        }
    }

    private static object?[] CreateSyntheticModuleGears() =>
        new object?[]
        {
            new object?[] { 1, "ATK Boost", 1, 120.0f, 3 },
            new object?[] { 2, "CRIT Rate", 2, 4.5f, 3 },
            new object?[] { 3, "HP Boost", 3, 450.0f, 2 },
        };
}
