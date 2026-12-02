using Microsoft.AspNetCore.Mvc;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

/// <summary>
/// Maps persistent offline mutation endpoints for gacha, shop, exchange, items, volunteers,
/// mining, missions, login bonuses, and home background/soundtrack settings.
/// </summary>
public static class EconomyAndActivityEndpoints
{
    public static IEndpointRouteBuilder MapEconomyAndActivityEndpoints(this IEndpointRouteBuilder app)
    {
        MapGachaEndpoints(app);
        MapShopExchangeAndItemEndpoints(app);
        MapVolunteerAndMiningEndpoints(app);
        MapMissionAndLoginBonusEndpoints(app);
        MapHomeConfigEndpoints(app);
        return app;
    }

    private static void MapGachaEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/gachas/{mGachaDetailsId:long}/roll", (long mGachaDetailsId, SaveStore saveStore) =>
        {
            int pullCount = saveStore.GetGachaRollCount(mGachaDetailsId);
            object?[][] received = saveStore.UpdateProfile(p =>
            {
                var list = new List<object?[]>(pullCount);
                if (p.Characters.Count > 0)
                {
                    int start = (int)(Math.Abs(mGachaDetailsId + p.Gachas.Count) % p.Characters.Count);
                    for (int i = 0; i < pullCount; i++)
                    {
                        CharacterRecord ch = p.Characters[(start + i * 7) % p.Characters.Count];
                        list.Add(MsgPackResults.ReceivedThing(2, ch.CharacterMasterId, 1));
                    }
                }

                long nextId = p.Gachas.Count > 0 ? p.Gachas.Max(g => g.Id) + 1 : 3500001L;
                p.Gachas.Add(new GachaRecord(nextId, mGachaDetailsId, DateTimeOffset.UtcNow));
                return list.ToArray();
            });

            return MsgPackResults.Ok(new object?[]
            {
                received,
                Array.Empty<object?>(),
                Array.Empty<object?>(),
            });
        });

        app.MapPost("/api/gachas/{mGachaId:long}/wishList", async (long mGachaId, HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            saveStore.UpdateProfile(p =>
            {
                long? Slot(int i) => i < body.Length ? MsgPackResults.ToNullableLong(body[i]) : null;
                int idx = p.GachaWishes.FindIndex(w => w.GachaMasterId == mGachaId);
                long id = idx >= 0 ? p.GachaWishes[idx].Id : (418590L + mGachaId);
                var updated = new GachaWishRecord(
                    id, mGachaId, true,
                    Slot(0), Slot(1), Slot(2), Slot(3),
                    Slot(4), Slot(5), Slot(6), Slot(7),
                    Slot(8), Slot(9), Slot(10), Slot(11),
                    Slot(12), Slot(13), Slot(14), Slot(15),
                    Slot(16), Slot(17));
                if (idx >= 0) p.GachaWishes[idx] = updated;
                else p.GachaWishes.Add(updated);
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });
    }

    private static void MapShopExchangeAndItemEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/shop/{shopProductMasterId:long}/purchase", (long shopProductMasterId, SaveStore saveStore) =>
        {
            DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
            saveStore.UpdateProfile(p =>
            {
                int idx = p.ShopProducts.FindIndex(s => s.ShopProductMasterId == shopProductMasterId);
                if (idx >= 0)
                {
                    ShopProductRecord s = p.ShopProducts[idx];
                    p.ShopProducts[idx] = s with { BoughtDate = nowUtc, BoughtCount = s.BoughtCount + 1 };
                }
                else
                {
                    long nextId = p.ShopProducts.Count > 0 ? p.ShopProducts.Max(s => s.Id) + 1 : 460001L;
                    p.ShopProducts.Add(new ShopProductRecord(nextId, shopProductMasterId, nowUtc, 1));
                }
                return true;
            });
            return MsgPackResults.Ok(new object?[] { MsgPackResults.ReceivedThing(5, 0L, 1000) });
        });

        app.MapPost("/api/shop/{shopProductMasterId:long}/viewed", (long shopProductMasterId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                if (!p.ViewedShopProductIds.Contains(shopProductMasterId))
                {
                    p.ViewedShopProductIds.Add(shopProductMasterId);
                }
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/exchange/exchangeThing", async (long? mExchangeThingId, HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            int qty = Math.Max(1, body.Length > 0 ? (MsgPackResults.ToNullableInt(body[0]) ?? 1) : 1);
            long thingId = mExchangeThingId ?? 10001L;
            saveStore.UpdateProfile(p =>
            {
                int idx = p.ExchangeThings.FindIndex(e => e.ExchangeThingMasterId == thingId);
                if (idx >= 0)
                {
                    ExchangeThingRecord e = p.ExchangeThings[idx];
                    p.ExchangeThings[idx] = e with { Quantity = e.Quantity + qty };
                }
                else
                {
                    long nextId = p.ExchangeThings.Count > 0 ? p.ExchangeThings.Max(e => e.Id) + 1 : 325001L;
                    p.ExchangeThings.Add(new ExchangeThingRecord(nextId, thingId / 10L, thingId, qty));
                }
                return true;
            });
            return MsgPackResults.Ok(new object?[] { MsgPackResults.ReceivedThing(1, thingId, qty) });
        });

        app.MapPost("/api/exchange/manualReset", (long? mExchangeId) =>
            MsgPackResults.Ok(MsgPackResults.Bool(true)));

        app.MapPost("/api/items/consume", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            long itemMasterId = body.Length > 0 ? (MsgPackResults.ToNullableLong(body[0]) ?? 0L) : 0L;
            int qty = Math.Max(1, body.Length > 1 ? (MsgPackResults.ToNullableInt(body[1]) ?? 1) : 1);
            saveStore.UpdateProfile(p =>
            {
                if (itemMasterId > 0)
                {
                    ProgressionEndpoints.ConsumeItemStockLocked(p, itemMasterId, qty);
                }
                return true;
            });
            return MsgPackResults.Ok(new object?[] { MsgPackResults.ReceivedThing(5, 0L, qty * 1000) });
        });
    }

    private static void MapVolunteerAndMiningEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/volunteers/{uVolunteerId:long}/begin", (
            long uVolunteerId,
            long? uCharacterId1,
            long? uCharacterId2,
            long? uCharacterId3,
            SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                int idx = p.Volunteers.FindIndex(v => v.Id == uVolunteerId || v.VolunteerMasterId == uVolunteerId);
                if (idx >= 0)
                {
                    p.Volunteers[idx] = p.Volunteers[idx] with
                    {
                        StartedAt = DateTimeOffset.UtcNow,
                        CharacterId1 = uCharacterId1,
                        CharacterId2 = uCharacterId2,
                        CharacterId3 = uCharacterId3,
                    };
                }
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/volunteers/{uVolunteerId:long}/end", (long uVolunteerId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                int idx = p.Volunteers.FindIndex(v => v.Id == uVolunteerId || v.VolunteerMasterId == uVolunteerId);
                if (idx >= 0)
                {
                    VolunteerRecord v = p.Volunteers[idx];
                    p.Volunteers[idx] = v with { CompletedCount = v.CompletedCount + 1, StartedAt = null, CharacterId1 = null, CharacterId2 = null, CharacterId3 = null };
                }
                return true;
            });
            return MsgPackResults.Ok(new object?[] { MsgPackResults.ReceivedThing(5, 0L, 5000) });
        });

        app.MapPost("/api/volunteers/endAll", (SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                for (int i = 0; i < p.Volunteers.Count; i++)
                {
                    VolunteerRecord v = p.Volunteers[i];
                    if (v.StartedAt is not null)
                    {
                        p.Volunteers[i] = v with { CompletedCount = v.CompletedCount + 1, StartedAt = null, CharacterId1 = null, CharacterId2 = null, CharacterId3 = null };
                    }
                }
                return true;
            });
            return MsgPackResults.Ok(new object?[] { MsgPackResults.ReceivedThing(5, 0L, 10000) });
        });

        app.MapPost("/api/volunteers/select", () => MsgPackResults.Ok(MsgPackResults.Bool(true)));

        app.MapPost("/api/mining/receive", (SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                MiningStateRecord m = p.MiningState ?? new MiningStateRecord(p.User.Id, 1L, 29, 2, 0, 8L, DateTimeOffset.UtcNow);
                p.MiningState = m with { Point = m.Point + 10, StartedAt = DateTimeOffset.UtcNow };
                p.Currency.Money += 10000;
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/mining/skip", (SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                MiningStateRecord m = p.MiningState ?? new MiningStateRecord(p.User.Id, 1L, 29, 2, 0, 8L, DateTimeOffset.UtcNow);
                p.MiningState = m with { TodaySkipCount = m.TodaySkipCount + 1, Point = m.Point + 10 };
                p.Currency.Money += 10000;
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/mining/set-sd-character", (long? mMiningId, long? mSdCharacterId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                MiningStateRecord m = p.MiningState ?? new MiningStateRecord(p.User.Id, mMiningId ?? 1L, 29, 2, 0, mSdCharacterId, DateTimeOffset.UtcNow);
                p.MiningState = m with { SdCharacterMasterId = mSdCharacterId };
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/mining/view-sd-character", (long? mSdCharacterId, SaveStore saveStore) =>
        {
            if (mSdCharacterId is long sid)
            {
                saveStore.UpdateProfile(p =>
                {
                    int idx = p.SdCharacters.FindIndex(s => s.SdCharacterMasterId == sid);
                    if (idx >= 0) p.SdCharacters[idx] = p.SdCharacters[idx] with { IsNew = false };
                    return true;
                });
            }
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });
    }

    private static void MapMissionAndLoginBonusEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/missions/receive-all-current-rewards", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            int? category = body.Length > 0 ? MsgPackResults.ToNullableInt(body[0]) : null;
            saveStore.UpdateProfile(p =>
            {
                for (int i = 0; i < p.Missions.Count; i++)
                {
                    MissionRecord m = p.Missions[i];
                    if (category is null || m.Category == category.Value)
                    {
                        p.Missions[i] = m with { IsCleared = true, IsRewardReceived = true, RewardReceivedStageOrder = Math.Max(m.RewardReceivedStageOrder, 1) };
                    }
                }
                return true;
            });
            return MsgPackResults.Ok(new object?[] { MsgPackResults.ReceivedThing(6, 0L, 100) });
        });

        app.MapPost("/api/missions/{mMissionId:long}/receive-current-rewards", (long mMissionId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                int idx = p.Missions.FindIndex(m => m.MissionMasterId == mMissionId || m.Id == mMissionId);
                if (idx >= 0)
                {
                    MissionRecord m = p.Missions[idx];
                    p.Missions[idx] = m with { IsCleared = true, IsRewardReceived = true, RewardReceivedStageOrder = Math.Max(m.RewardReceivedStageOrder, 1) };
                }
                return true;
            });
            return MsgPackResults.Ok(new object?[] { MsgPackResults.ReceivedThing(6, 0L, 50) });
        });

        app.MapPost("/api/missions/receive-gradual-rewards", (long? mGradualMissionId) =>
            MsgPackResults.Ok(new object?[] { MsgPackResults.ReceivedThing(6, 0L, 100) }));

        app.MapPost("/api/missions/receive-pass-rewards", (long? mMissionId) =>
            MsgPackResults.Ok(new object?[] { MsgPackResults.ReceivedThing(6, 0L, 100) }));

        app.MapPost("/api/loginBonuses/tryReceive", (SaveStore saveStore) =>
        {
            object?[][] results = saveStore.UpdateProfile(p =>
            {
                var list = new List<object?[]>();
                for (int i = 0; i < p.LoginBonuses.Count; i++)
                {
                    LoginBonusRecord lb = p.LoginBonuses[i];
                    if (lb.CollectableDays is { Length: > 0 })
                    {
                        p.LoginBonuses[i] = lb with { CollectableDays = Array.Empty<int>() };
                        list.Add(new object?[]
                        {
                            lb.LoginBonusMasterId,
                            new object?[] { MsgPackResults.ReceivedThing(6, 0L, 100) },
                            null,
                        });
                    }
                }
                return list.ToArray();
            });
            return MsgPackResults.Ok(results);
        });

        app.MapPost("/api/loginBonuses/{mLoginBonusId:long}/{day:int}/receive", (long mLoginBonusId, int day, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                int idx = p.LoginBonuses.FindIndex(l => l.LoginBonusMasterId == mLoginBonusId);
                if (idx >= 0)
                {
                    LoginBonusRecord lb = p.LoginBonuses[idx];
                    int[] remaining = lb.CollectableDays?.Where(d => d != day).ToArray() ?? Array.Empty<int>();
                    p.LoginBonuses[idx] = lb with { CollectableDays = remaining };
                }
                return true;
            });
            return MsgPackResults.Ok(new object?[]
            {
                new object?[] { mLoginBonusId, new object?[] { MsgPackResults.ReceivedThing(6, 0L, 100) }, null }
            });
        });

        app.MapPost("/api/loginBonuses/{mLoginBonusId:long}/receiveCountUp", (long mLoginBonusId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                int idx = p.LoginBonuses.FindIndex(l => l.LoginBonusMasterId == mLoginBonusId);
                if (idx >= 0)
                {
                    LoginBonusRecord lb = p.LoginBonuses[idx];
                    p.LoginBonuses[idx] = lb with { LoginCount = lb.LoginCount + 1 };
                }
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });
    }

    private static void MapHomeConfigEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/home/background/configuration", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            object?[] slotParams = body.Length > 0 ? MsgPackResults.ToArray(body[0]) : Array.Empty<object?>();
            object?[] present = saveStore.UpdateProfile(p =>
            {
                EnsureHomeSlotsSeeded(p);
                var updated = new List<object?>();
                foreach (object? raw in slotParams)
                {
                    object?[] sp = MsgPackResults.ToArray(raw);
                    if (sp.Length < 3) continue;
                    int slotNum = MsgPackResults.ToNullableInt(sp[0]) ?? 1;
                    int type = MsgPackResults.ToNullableInt(sp[1]) ?? 1;
                    long bgId = MsgPackResults.ToNullableLong(sp[2]) ?? 1L;
                    long? c1 = sp.Length > 3 ? MsgPackResults.ToNullableLong(sp[3]) : null;
                    string? j1 = sp.Length > 4 ? sp[4]?.ToString() : null;
                    long? c2 = sp.Length > 5 ? MsgPackResults.ToNullableLong(sp[5]) : null;
                    string? j2 = sp.Length > 6 ? sp[6]?.ToString() : null;
                    long? mem = sp.Length > 7 ? MsgPackResults.ToNullableLong(sp[7]) : null;
                    long? scen = sp.Length > 8 ? MsgPackResults.ToNullableLong(sp[8]) : null;
                    bool isAdult = sp.Length > 9 ? (MsgPackResults.ToNullableBool(sp[9]) ?? slotNum <= 5) : slotNum <= 5;
                    long? illust = sp.Length > 10 ? MsgPackResults.ToNullableLong(sp[10]) : null;

                    int idx = p.HomeBackgroundSlots.FindIndex(s => s.Slot == slotNum);
                    var record = new HomeBackgroundSlotRecord(10010L + slotNum, slotNum, type, bgId, c1, j1, c2, j2, mem, scen, isAdult, illust);
                    if (idx >= 0) p.HomeBackgroundSlots[idx] = record;
                    else p.HomeBackgroundSlots.Add(record);
                    updated.Add(SaveStore.ToTaggedHomeBackgroundSlot(record));
                }
                return updated.ToArray();
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true), present: present);
        });

        app.MapPost("/api/home/background/unlock", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            long? bgId = body.Length > 0 ? MsgPackResults.ToNullableLong(body[0]) : null;
            if (bgId is long id)
            {
                saveStore.UpdateProfile(p =>
                {
                    if (!p.UnlockedHomeBackgroundIds.Contains(id)) p.UnlockedHomeBackgroundIds.Add(id);
                    return true;
                });
            }
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapPost("/api/home/random/configuration", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            bool isRandom = body.Length > 0 && (MsgPackResults.ToNullableBool(body[0]) ?? false);
            int lastSlot = body.Length > 1 ? (MsgPackResults.ToNullableInt(body[1]) ?? 1) : 1;
            saveStore.UpdateProfile(p =>
            {
                p.HomeBackgroundConfig = new HomeBackgroundConfigRecord(p.User.Id, isRandom, lastSlot);
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });

        app.MapGet("/api/home/soundtrack/configuration", (SaveStore saveStore) =>
        {
            HomeSoundtrackConfigRecord? cfg = saveStore.GetProfile().HomeSoundtrackConfig;
            return MsgPackResults.Ok(cfg?.RandomSoundtrackMasterIds ?? Array.Empty<long>());
        });

        app.MapPost("/api/home/soundtrack/configuration", async (HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            long bgmId = body.Length > 0 ? (MsgPackResults.ToNullableLong(body[0]) ?? 2L) : 2L;
            object?[] randRaw = body.Length > 1 ? MsgPackResults.ToArray(body[1]) : Array.Empty<object?>();
            long[] randIds = randRaw.Select(MsgPackResults.ToNullableLong).Where(x => x.HasValue).Select(x => x!.Value).ToArray();
            bool isRandom = body.Length > 2 && (MsgPackResults.ToNullableBool(body[2]) ?? false);
            saveStore.UpdateProfile(p =>
            {
                p.HomeSoundtrackConfig = new HomeSoundtrackConfigRecord(p.User.Id, bgmId, isRandom, randIds);
                return true;
            });
            return MsgPackResults.Ok(MsgPackResults.Bool(true));
        });
    }

    private static void EnsureHomeSlotsSeeded(SaveProfile p)
    {
        if (p.HomeBackgroundSlots.Count > 0) return;
        long? firstChar = p.Characters.Count > 0 ? p.Characters[0].CharacterMasterId : null;
        for (int s = 1; s <= 10; s++)
        {
            p.HomeBackgroundSlots.Add(new HomeBackgroundSlotRecord(10010L + s, s, 1, 1L, firstChar, null, null, null, null, null, s <= 5, null));
        }
    }
}
