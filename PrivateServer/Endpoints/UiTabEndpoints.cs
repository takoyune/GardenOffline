using Microsoft.AspNetCore.Mvc;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

/// <summary>
/// Maps offline UI tabs, rankings, circles, friends, parties, event modes, and lifecycle mutators.
/// </summary>
public static class UiTabEndpoints
{
    public static IEndpointRouteBuilder MapUiTabEndpoints(this IEndpointRouteBuilder app)
    {
        MapRankingEndpoints(app);
        MapAnnouncementFlashAndGachaEndpoints(app);
        MapCircleAndCircleBattleEndpoints(app);
        MapFriendPartyAndMgBattleEndpoints(app);
        MapTotalWarZartumWarAndGrandPrixEndpoints(app);
        MapLifecycleMutatorEndpoints(app);
        return app;
    }

    private static void MapRankingEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/rankings", (SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateAllRankingsResults(saveStore.GetProfile())));

        app.MapGet("/api/tactic-rankings", (SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRankingResults(saveStore.GetProfile(), category: 6, rankingMasterId: 1L)));

        app.MapGet("/api/composite-tactic-rankings", (SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRankingResults(saveStore.GetProfile(), category: 10, rankingMasterId: 1L)));

        app.MapGet("/api/circle-rankings", (SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRankingResults(saveStore.GetProfile(), category: 8, rankingMasterId: 1L)));

        app.MapGet("/api/circle-battle-rankings", (SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRankingResults(saveStore.GetProfile(), category: 8, rankingMasterId: 1L)));

        app.MapGet("/api/pre-festival-maze-rankings/{mazeId:long}", (long mazeId, SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRankingResults(saveStore.GetProfile(), category: 11, rankingMasterId: mazeId)));

        app.MapGet("/api/unexplored-maze-rankings/{mazeId:long}", (long mazeId, SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRankingResults(saveStore.GetProfile(), category: 7, rankingMasterId: mazeId)));

        app.MapGet("/api/zartum-war-rankings/{mLocationId:long}/{mWorldId:long}", (long mLocationId, long mWorldId, SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRankingResults(saveStore.GetProfile(), category: 12, rankingMasterId: mLocationId)));

        app.MapGet("/api/zartum-war-top-rankings/{mLocationId:long}", (long mLocationId, SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRankingResults(saveStore.GetProfile(), category: 12, rankingMasterId: mLocationId)));

        app.MapPost("/api/rankings/receive", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapPost("/api/rankings/{rankingMasterId:long}/receive", (long rankingMasterId) =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapPost("/api/tactic/update", (SaveStore saveStore) =>
        {
            DateTimeOffset nowUtc = DateTimeOffset.UtcNow;
            saveStore.UpdateProfile(p =>
            {
                p.Tactic ??= new TacticRecord(p.User.Id, 15L, 1, 1);
                p.TacticDayResult = p.TacticDayResult is null
                    ? new TacticDayResultRecord(p.User.Id, nowUtc, 1)
                    : p.TacticDayResult with { LastReceivedAt = nowUtc };

                long activeTacticId = p.Tactic.TacticMasterId;
                var existingGroups = new HashSet<int>(
                    p.TacticCycleQuests
                        .Where(cq => cq.TacticMasterId == activeTacticId)
                        .Select(cq => cq.GroupNumber));

                if (existingGroups.Count == 0)
                {
                    long nextCycleId = p.TacticCycleQuests.Count > 0
                        ? p.TacticCycleQuests.Max(cq => cq.Id) + 1
                        : 900001L;

                    foreach (int groupNumber in new[] { 1, 2, 4 })
                    {
                        p.TacticCycleQuests.Add(new TacticCycleQuestRecord(
                            Id: nextCycleId++,
                            TacticMasterId: activeTacticId,
                            GroupNumber: groupNumber,
                            TacticDrawFlag: groupNumber == 1 ? 1 : 0));
                    }
                }

                return true;
            });

            return MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true));
        });

        app.MapPost("/api/tactic/{mTacticId:long}/{groupId:int}/setDraw", (long mTacticId, int groupId, [FromQuery] int? drawFlag, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                int idx = p.TacticCycleQuests.FindIndex(
                    cq => cq.TacticMasterId == mTacticId && cq.GroupNumber == groupId);
                if (idx >= 0)
                {
                    TacticCycleQuestRecord existing = p.TacticCycleQuests[idx];
                    p.TacticCycleQuests[idx] = existing with
                    {
                        TacticDrawFlag = drawFlag ?? existing.TacticDrawFlag,
                    };
                }
                else
                {
                    long nextId = p.TacticCycleQuests.Count > 0
                        ? p.TacticCycleQuests.Max(cq => cq.Id) + 1
                        : 900001L;
                    p.TacticCycleQuests.Add(new TacticCycleQuestRecord(
                        Id: nextId,
                        TacticMasterId: mTacticId,
                        GroupNumber: groupId,
                        TacticDrawFlag: drawFlag ?? 0));
                }

                return true;
            });

            return MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true));
        });

        app.MapPost("/api/tactic/{mTacticId:long}/ranking/getData", (long mTacticId) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRawRanking()));

        app.MapPost("/api/tactic/{mTacticId:long}/ranking/getReward", (long mTacticId) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRawRanking()));

        app.MapPost("/api/compositeTactic/{mCompositeTacticId:long}/ranking/getData", (long mCompositeTacticId) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRawRanking()));

        app.MapPost("/api/compositeTactic/{mCompositeTacticId:long}/ranking/getReward", (long mCompositeTacticId) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRawRanking()));

        app.MapPost("/api/compositeTactic/{mCompositeTacticId:long}/ranking/getData/isExistYesterday", (long mCompositeTacticId) =>
            MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(false)));
    }

    private static void MapAnnouncementFlashAndGachaEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/announcements/articles", () =>
            MsgPackResults.Ok(TabDtoFactory.CreateArticleAnnouncements()));

        app.MapGet("/api/announcements/gameGuides", () =>
            MsgPackResults.Ok(TabDtoFactory.CreateGameGuideData()));

        app.MapPost("/api/announcements/articleTabs/{tabCategory}/read", (string tabCategory) =>
            MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true)));

        app.MapGet("/api/flashes", (SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateFlashInformations(saveStore.GetProfile())));

        app.MapGet("/api/gachas/{mGachaId:long}/wishListPickup", (long mGachaId, SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateGachaWishListPickup(mGachaId, saveStore)));
    }

    private static void MapCircleAndCircleBattleEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/circle/current-status", () =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateCircleCurrentStatus()));

        app.MapGet("/api/circle/my-circle", () =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateCircleResult()));

        app.MapGet("/api/circle/search", (string? circleCode) =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateCircleResult(circleCode)));

        app.MapGet("/api/circle/available-thumbnails", () =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateCircleThumbnailResult()));

        app.MapGet("/api/circle/members", (SaveStore saveStore) =>
            MsgPackResults.Ok(new[] { EventTabDtoFactory.CreateCircleMemberResult(saveStore.GetProfile()) }));

        app.MapGet("/api/circle/recommendations", () =>
            MsgPackResults.Ok(new[] { EventTabDtoFactory.CreateCircleResult() }));

        app.MapGet("/api/circle/recommendations-from-tags", () =>
            MsgPackResults.Ok(new[] { EventTabDtoFactory.CreateCircleResult() }));

        app.MapGet("/api/circle/invitations", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapGet("/api/circle/invited-members", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapGet("/api/circle/requests", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapGet("/api/circle-battle/{mQuestId:long}/check", (long mQuestId) =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateCircleBattleFailReasonResult()));

        app.MapPost("/api/circle-battle/get", () =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateCircleBattleResult()));

        app.MapPost("/api/circle-battle/get/reward", () =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateCircleBattleRewardResult()));

        app.MapPost("/api/circle-battle/setGroup", () =>
            MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true)));

        app.MapPost("/api/circle-battle/{mCircleBattleId:long}/ranking/getReward", (long mCircleBattleId) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRawRanking()));

        app.MapGet("/api/circle-battle/{mCircleBattleId:long}/ranking/inCircle", (long mCircleBattleId, SaveStore saveStore) =>
            MsgPackResults.Ok(new[] { EventTabDtoFactory.CreateCircleBattleUserDataResult(saveStore.GetProfile()) }));
    }

    private static void MapFriendPartyAndMgBattleEndpoints(IEndpointRouteBuilder app)
    {
        app.MapGet("/api/friends", (SaveStore saveStore) =>
            MsgPackResults.Ok(new[] { TabDtoFactory.CreateUserProfile(saveStore.GetProfile(), "LOCALFRIEND01") }));

        app.MapGet("/api/friends/receivedRequests", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapGet("/api/friends/sentRequests", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapGet("/api/friends/search", (string? userCode, SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateUserProfile(saveStore.GetProfile(), userCode)));

        app.MapGet("/api/account/users/{userCode}", (string userCode, SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateUserProfile(saveStore.GetProfile(), userCode)));

        app.MapGet("/api/party/beforeBattle", (SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateBeforeBattlePartyResult(saveStore.GetProfile(), preferredPartyType: 16)));

        app.MapGet("/api/party/beforeBattle/compositeTactic", (SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateBeforeBattlePartyResult(saveStore.GetProfile(), preferredPartyType: 18)));

        app.MapGet("/api/party/rental", (SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateFriendMemoryRentals(saveStore.GetProfile())));

        app.MapGet("/api/mainQuest/chapterProgress", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapGet("/api/mainQuest/friendLocations", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapGet("/api/quest/{mQuestId:long}/clearParties", (long mQuestId) =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapGet("/api/mg-battle-ranking", (SaveStore saveStore) =>
            MsgPackResults.Ok(TabDtoFactory.CreateMyInformation(saveStore.GetProfile())));

        app.MapPost("/api/mg-battle/receive-rank-up-rewards", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));

        app.MapPost("/api/mg-battle/receive-season-rewards", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));
    }

    private static void MapTotalWarZartumWarAndGrandPrixEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/total-war/get", () =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateTotalWarResult()));

        app.MapPost("/api/total-war/get/reward", () =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateTotalWarRewardResult()));

        app.MapPost("/api/total-war/set/{eventId:long}/{sequence:int}", (long eventId, int sequence) =>
            MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true)));

        app.MapPost("/api/zartum-war/get", () =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateZartumWarResult()));

        app.MapPost("/api/zartum-war/get/reward", () =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateZartumWarRewardResult()));

        app.MapPost("/api/zartum-war/set/{eventId:long}", (long eventId) =>
            MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true)));

        app.MapPost("/api/zartum-war/set/{eventId:long}/{sequence:int}", (long eventId, int sequence) =>
            MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true)));

        app.MapPost("/api/zartum-war/{mZartumWarPhaseId:long}/ranking/getReward", (long mZartumWarPhaseId) =>
            MsgPackResults.Ok(TabDtoFactory.CreateRawRanking()));

        app.MapGet("/api/grand-prix/get-participant-info", () =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateGrandPrixParticipantInfoResult()));

        app.MapGet("/api/grand-prix/get-group-info", (int? tournamentGroup) =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateGrandPrixGroupInfoResult(tournamentGroup ?? 1)));

        app.MapGet("/api/grand-prix/get-battle-info", (SaveStore saveStore) =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateGrandPrixBattleInfoResult(saveStore.GetProfile())));

        app.MapGet("/api/grand-prix/get-participant-profile", (string? userCode, SaveStore saveStore) =>
            MsgPackResults.Ok(EventTabDtoFactory.CreateGrandPrixParticipantProfileResult(saveStore.GetProfile(), userCode)));

        app.MapGet("/api/grand-prix/get-bet-target-details", () =>
            MsgPackResults.Ok(Array.Empty<object?[]>()));
    }

    private static void MapLifecycleMutatorEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/account/login", () =>
            MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true)));

        app.MapGet("/api/event/{mEventGroupId:long}/setFirstViewed", (long mEventGroupId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                if (!p.UnlockedEventGroupIds.Contains(mEventGroupId))
                {
                    p.UnlockedEventGroupIds.Add(mEventGroupId);
                }
                return true;
            });
            return MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true));
        });

        app.MapPost("/api/Spoilers/{spoilerAlertMasterId:long}/accept", (long spoilerAlertMasterId) =>
            MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true)));

        app.MapPost("/api/unlockFunction/{mUnlockFunctionId:long}/openViewed", (long mUnlockFunctionId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                if (!p.UnlockedFunctionIds.Contains(mUnlockFunctionId))
                {
                    p.UnlockedFunctionIds.Add(mUnlockFunctionId);
                }
                return true;
            });
            return MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true));
        });

        app.MapPost("/api/unlockFunction/{mUnlockFunctionId:long}/tutorialViewed", (long mUnlockFunctionId, SaveStore saveStore) =>
        {
            saveStore.UpdateProfile(p =>
            {
                if (!p.UnlockFunctionTutorialIds.Contains(mUnlockFunctionId))
                {
                    p.UnlockFunctionTutorialIds.Add(mUnlockFunctionId);
                }
                return true;
            });
            return MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true));
        });

        app.MapPost("/api/tutorial/help/view", () =>
            MsgPackResults.Ok(TabDtoFactory.CreateBooleanResult(true)));

        app.MapPost("/api/survey/open", () =>
            MsgPackResults.Ok(TabDtoFactory.CreateSurveyOpenResult()));

        app.MapPost("/api/serial-code/use", () =>
            MsgPackResults.Ok(TabDtoFactory.CreateSerialCodeResult()));
    }
}
