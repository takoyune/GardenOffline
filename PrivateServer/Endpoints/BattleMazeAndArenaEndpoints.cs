using System.Collections.Concurrent;
using PrivateServer.State;

namespace PrivateServer.Endpoints;

/// <summary>
/// Maps offline PvE battle, Maze exploration, and MG Battle (PvP) endpoints.
/// </summary>
public static class BattleMazeAndArenaEndpoints
{
    private sealed class ActiveMazeSession
    {
        public long MazeLevelMasterId { get; set; }
        public int CurrentStep { get; set; } = 1;
        public int TotalSteps { get; set; } = 5;
        public int OreAmount { get; set; } = 100;
        public bool Active { get; set; }
    }

    private static readonly ConcurrentDictionary<long, ActiveMazeSession> MazeSessions = new();

    public static IEndpointRouteBuilder MapBattleMazeAndArenaEndpoints(this IEndpointRouteBuilder app)
    {
        MapBattleEndpoints(app);
        MapMazeEndpoints(app);
        MapMgBattleEndpoints(app);
        return app;
    }

    private static void MapBattleEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/battle/start", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false)));

        app.MapPost("/api/battle/start-composite-tactic", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false)));

        app.MapPost("/api/battle/start-total-war", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false)));

        app.MapPost("/api/battle/start-debug", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false)));

        app.MapPost("/api/battle/start-debug-json", (SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: false)));

        app.MapPost("/api/locations/{mLocationId:long}/viewChangeStage", (long mLocationId) =>
            MsgPackResults.Ok(MsgPackResults.Bool(true)));
    }

    private static void MapMazeEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/maze/combatPowers", (SaveStore saveStore) =>
        {
            SaveProfile profile = saveStore.GetProfile();
            object?[][] ratings = profile.Characters
                .Select(c => new object?[] { c.Id, c.CombatPower })
                .ToArray();
            return MsgPackResults.Ok(ratings);
        });

        app.MapGet("/api/maze/{mazeId:long}/clears", (long mazeId) =>
        {
            object?[][] clears =
            {
                new object?[] { 1, true, 100.0f },
            };
            return MsgPackResults.Ok(clears);
        });

        app.MapPost("/api/maze/{mazeId:long}", (long mazeId, SaveStore saveStore) =>
        {
            ActiveMazeSession session = MazeSessions.GetOrAdd(mazeId, _ => new ActiveMazeSession { MazeLevelMasterId = mazeId * 10000L + 1L });
            return MsgPackResults.Ok(BuildMazeState(saveStore.GetProfile(), session, justFinished: false));
        });

        app.MapPost("/api/maze/{mazeId:long}/start", async (long mazeId, HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            int levelNum = body.Length > 1 ? (MsgPackResults.ToNullableInt(body[1]) ?? 1) : 1;
            ActiveMazeSession session = new()
            {
                MazeLevelMasterId = mazeId * 10000L + Math.Max(1, levelNum),
                CurrentStep = 1,
                TotalSteps = 5,
                OreAmount = 150,
                Active = true,
            };
            MazeSessions[mazeId] = session;
            return MsgPackResults.Ok(BuildMazeState(saveStore.GetProfile(), session, justFinished: false));
        });

        app.MapPost("/api/maze/{mazeId:long}/command", async (long mazeId, HttpRequest req, SaveStore saveStore) =>
        {
            object?[] body = await MsgPackResults.ReadBodyArrayAsync(req);
            object?[] cmd = body.Length > 0 ? MsgPackResults.ToArray(body[0]) : Array.Empty<object?>();
            int cmdTag = cmd.Length > 0 ? (MsgPackResults.ToNullableInt(cmd[0]) ?? 1) : 1;

            ActiveMazeSession session = MazeSessions.GetOrAdd(mazeId, _ => new ActiveMazeSession { MazeLevelMasterId = mazeId * 10000L + 1L, Active = true });
            bool justFinished = false;

            // CancelExplorationCommand=6, RetrieveCommand=4 -> end active run cleanly
            if (cmdTag is 4 or 6)
            {
                session.Active = false;
                justFinished = true;
            }
            else if (cmdTag == 1) // GoNextCommand
            {
                if (session.CurrentStep >= session.TotalSteps)
                {
                    session.Active = false;
                    justFinished = true;
                }
                else
                {
                    session.CurrentStep++;
                    session.OreAmount += 50;
                }
            }

            return MsgPackResults.Ok(BuildMazeState(saveStore.GetProfile(), session, justFinished));
        });

        app.MapPost("/api/maze/{mazeId:long}/query", (long mazeId) =>
        {
            // MazeQueryResult union [tag=0 SimulateRelicCraftQueryResult, payload]
            object?[] queryResult = { 0, new object?[] { 1, 1, 3, 25.0f } };
            return MsgPackResults.Ok(new object?[] { queryResult });
        });

        app.MapPost("/api/maze/{mazeId:long}/editAfflictions", (long mazeId) =>
            MsgPackResults.Ok(MsgPackResults.Bool(true)));
    }

    private static void MapMgBattleEndpoints(IEndpointRouteBuilder app)
    {
        app.MapPost("/api/mg-battle/decide-opponents", (SaveStore saveStore) =>
            MsgPackResults.Ok(BuildMgBattleOpponents(saveStore.GetProfile())));

        app.MapPost("/api/mg-battle/change-opponent", (long? uMgBattleOpponentId, int? opponentSelectType, SaveStore saveStore) =>
            MsgPackResults.Ok(BuildMgBattleOpponents(saveStore.GetProfile())));

        app.MapPost("/api/mg-battle/start", (long? uMgBattleOpponentId, SaveStore saveStore) =>
            MsgPackResults.Ok(ExecuteOfflineBattle(saveStore, includeMgResult: true)));

        app.MapPost("/api/mg-battle/change-event-entry", (bool? isEventEntryGranted) =>
            MsgPackResults.Ok(MsgPackResults.Bool(true)));
    }

    private static object?[] ExecuteOfflineBattle(SaveStore saveStore, bool includeMgResult)
    {
        saveStore.UpdateProfile(p =>
        {
            p.Currency.Money += 2500;
            p.User.RankPoint += 100;
            return true;
        });

        object?[] events =
        {
            new object?[] { 8, new object?[] { 120, 1 } }, // BattleEndedEvent(Tick=120, Outcome=Victory)
        };
        object?[] rewards =
        {
            MsgPackResults.ReceivedThing(5, 0L, 2500),
            MsgPackResults.ReceivedThing(7, 0L, 100),
        };
        object?[] battleResult = { true, rewards };
        object?[]? mgResult = includeMgResult
            ? new object?[] { 1000, 1000, 500, 1500, 4000 }
            : null;

        return new object?[]
        {
            events,
            battleResult,
            null,
            true,
            null,
            mgResult,
            null,
        };
    }

    private static object?[] BuildMazeState(SaveProfile profile, ActiveMazeSession session, bool justFinished)
    {
        int phase = session.Active ? 2 : 1; // MazePhases: NoActiveMaze=1, RouteSelection=2
        object?[] phaseData = session.Active
            ? new object?[]
            {
                2, // RouteSelectionPhaseData
                new object?[]
                {
                    new object?[]
                    {
                        new object?[] { 1L, 1, null, false, Array.Empty<object?>() },
                        new object?[] { 2L, 2, null, false, Array.Empty<object?>() },
                    },
                    session.CurrentStep,
                },
            }
            : new object?[]
            {
                1, // NoActiveMazePhaseData
                new object?[] { false, Array.Empty<object?>(), Array.Empty<object?>(), Array.Empty<object?>(), justFinished },
            };

        object?[][] mazeChars = profile.Characters
            .Take(5)
            .Select((c, idx) => new object?[]
            {
                c.Id,
                c.Id,
                c.CharacterMasterId,
                idx + 1,
                100,
                100,
                c.Level,
                false,
                false,
                c.Rarity,
                Array.Empty<int>(),
                c.AffectionLevel,
                Array.Empty<object?>(),
            })
            .ToArray();

        return new object?[]
        {
            session.MazeLevelMasterId,
            phase,
            phaseData,
            session.OreAmount,
            "1",
            "1",
            Array.Empty<object?>(),
            Array.Empty<object?>(),
            mazeChars,
            Array.Empty<object?>(),
            Array.Empty<object?>(),
            new object?[] { session.CurrentStep, session.TotalSteps }, // MazeProgress
            Array.Empty<object?>(),
            Array.Empty<object?>(),
        };
    }

    private static object?[] BuildMgBattleOpponents(SaveProfile profile)
    {
        long leadCharMasterId = profile.Characters.Count > 0 ? profile.Characters[0].CharacterMasterId : 100201L;
        var parties = new object?[3];
        for (int i = 0; i < 3; i++)
        {
            long oppId = 900100L + i;
            object?[] opp =
            {
                oppId,
                1L,
                leadCharMasterId,
                profile.User.TrophyMasterId,
                0, // None
                1200 + i * 150,
                $"SimOpponent{i + 1}",
                1,
                50,
            };

            object?[][] oppChars = profile.Characters
                .Take(5)
                .Select((c, slot) => new object?[] { c.CharacterMasterId, slot + 1, c.Level, c.Rarity, c.CombatPower })
                .ToArray();

            parties[i] = new object?[] { opp, oppChars };
        }

        return new object?[] { parties };
    }
}
