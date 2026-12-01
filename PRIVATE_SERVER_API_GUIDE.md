# Muv-Luv Girls Garden X — Private Server API & Architecture Guide

> **Authoritative Reference:** Cross-referenced against `04-artifacts/API_SEQUENCES_MASTER.md` and the standalone Phase 1 private server codebase in `05-reimplementation/private-account/`.
> **Scope & Safety:** Contains zero personal tokens, emails, or passwords. `SaveStore` automatically strips sensitive keys from any loaded save snapshot and operates purely on a synthetic local profile (`Id = 999999`, `Code = "LOCALPRIV01"`).

---

## 1. Architecture Overview

The private server runs entirely locally on Windows (`http://127.0.0.1:5055`) and is strictly isolated from normal live gameplay via a command-line toggle:

```text
Play_Private.bat
  ├── 1. Stops any prior private_server.exe
  ├── 2. Starts private_server.exe --urls http://127.0.0.1:5055
  ├── 3. Sets doorstop_config.ini: enabled = true
  ├── 4. Launches muv_luv_girlsgardenx_cl.exe --private-server (blocks until exit)
  │       └── Doorstop -> BepInEx 6 IL2CPP -> PrivateServerRedirect.dll
  │             ├── Sees "--private-server" -> installs Harmony HTTP redirect patches
  │             └── Rewrites live API & CDN hosts -> http://127.0.0.1:5055[/cdn]
  └── 5. On game exit: restores doorstop_config.ini (enabled = false) & stops private_server.exe
```

### 1.1 `Play_Private.bat` Safe Toggle
- Verifies `private_server.exe` and `muv_luv_girlsgardenx_cl.exe` exist in the game directory.
- Forces `doorstop_config.ini` `enabled = true` only for the duration of the private-server session, then restores `enabled = false` when the game closes.
- Launching `muv_luv_girlsgardenx_cl.exe` directly without `Play_Private.bat` leaves Doorstop disabled so the stock live client runs unmodified without a BepInEx console window.

### 1.2 `PrivateServerRedirect.dll` (BepInEx 6 IL2CPP Harmony Plugin)
Implemented in `05-reimplementation/private-account/PrivateServerRedirect/Plugin.cs` (`PluginGuid = "local.mlgg.privateserver.redirect"`, `PluginVersion = "1.0.0"`):
- **Activation Gate:** Checks `Environment.GetCommandLineArgs()` for `--private-server` (case-insensitive). If absent, `Load()` skips all Harmony patches so live mode is untouched.
- **Harmony Hook Targets:**
  1. `Assets.Api.Client.ApiClient`: `GetEnvironment(string)` and `SetEnvironment(string)`.
  2. `Best.HTTP.HTTPRequest` (fallback `BestHTTP.HTTPRequest`): `Create*` factory methods, `set_Uri`, `set_CurrentUri` (both `string` and `Uri` overloads), plus `Send()` (`BestHttpSendPrefix`, rewriting `Uri` and `CurrentUri` properties).
  3. `UnityEngine.Networking.UnityWebRequest`: `set_url`, `Get`, `Post`, `Put` (`string` overload).
- **URL Rewrite Rules (`TryRewriteUrl`):**
  - `https://www.liminalprotocol.com`, `http://www.liminalprotocol.com`, `https://liminalprotocol.com`, `http://liminalprotocol.com` -> `http://127.0.0.1:5055`
  - `https://yeuv.rwmoju.com`, `http://yeuv.rwmoju.com` -> `http://127.0.0.1:5055/cdn`
  - Matches only at host boundaries (end of string, `/`, `?`, `#`, or `:`).

### 1.3 `PrivateServer` Host & Wire Codec (`Program.cs` & `ApiEnvelope.cs`)
- **Listening URL:** Uses `PRIVATE_SERVER_URL`, `--urls`, or `ASPNETCORE_URLS`, defaulting to `http://127.0.0.1:5055`.
- **Logging:** `OverwriteFileLoggerProvider` truncates and writes `private_server.log` on every launch (skipped under `testhost`), paired with request timing middleware (`{Method} {Path} -> {StatusCode} ({ElapsedMs}ms)`).
- **Paths Resolved at Startup:**
  - `SavePath`: `PrivateServer:SavePath` or `data/private_save.json`
  - `MasterDataPath`: `PrivateServer:MasterDataPath` -> `data/master_data.bin` -> `master_data.bin`
  - `CacheDir`: `PrivateServer:CacheDir` or `cache/`
- **MessagePack Wire Codec (`ApiEnvelope.cs`):**
  - Matches `MessagePackResponseReader.OpenReader` documented in `API_SEQUENCES_MASTER.md` §1.2: encodes `ApiResponse<T>` as a **5-object sequential MessagePack root stream** (`Errors`, `Result`, `Present`, `Deleted`, `Notifications`) using `ContractlessStandardResolver.Instance`.
  - `ApiEnvelope.Encode` defaults to uncompressed output (`DefaultCompressionMinLength = int.MaxValue`) with optional `Lz4BlockArray` (`ExtType 98`, 64 KiB blocks).
  - `ApiEnvelope.Decode` transparently unwraps `Lz4BlockArray` (`ExtType 98`), 5-object sequential streams, and legacy 5-element arrays.
  - `ApiEnvelope.DecodeMasterData` handles optional GZip (`0x1F 0x8B`) decompression followed by `Lz4BlockArray` MessagePack `[objects, version]` decoding.

---

## 2. Implemented Routes in `PrivateServer`

All API responses below return HTTP `200` with `Content-Type: application/vnd.msgpack` wrapped in `ApiResponse<T>.Ok(...)` unless noted otherwise.

### 2.1 Auth, Boot & Account (`AuthAndBootEndpoints.cs`)

| Method & Route | Request Format | Response Payload (`Result`) | `SaveStore` Interaction | Purpose |
|---|---|---|---|---|
| `GET /api/environment/envConfiguration` | None | **JSON** `{"result": {...}}` with `backendUrl`, `assetsUrl` (`{baseUrl}/cdn/production-public/64-.../BundleAssets/`), `staticContentUrl` (`{baseUrl}/cdn/production-public/f99e9fcd-.../DirectAssets/`), `masterDataUrl` (`{baseUrl}/cdn/production-private/`), `isAdult: true`, `appId: "283"`, `isDebugMode/isMaintenance/isSandbox/isSubscription: false` | None | Boot environment discovery; derives `baseUrl` from request scheme/host (fallback `http://127.0.0.1:5055`). |
| `POST /api/Account/erolabs/auth` | Ignored | `ErolabsAuthResult`: `[[1, "local-auth-token", false], false, true, (int)User.WorldMasterId, User.Code, true, User.PlayerRank, false, null, null]` | Reads `GetProfile()` | Local EROLABS auth handshake returning `LOCALPRIV01` & synthetic token. |
| `GET /api/worlds` | None | `WorldResult`: `[[WorldGroup], 1, null]`, `WorldGroup` `[1, 0, "World 01", null, [World]]`, `World` `[1, 0, 2L, "World 01-02", null, OwnUser]`, `OwnUser` `[Name, PlayerRank, 13505L, firstCharMasterId_or_100201L, null, 10001L]` | Reads `GetProfile()` | Populates world selection screen with local `World 01-02`. |
| `POST /api/worlds/{worldId:long}/login` | Path: `worldId` | `AccountToken`: `[1, "local-session-token", false]` | None | Exchanges world login for local session token. |
| `GET /api/data/master` | None | `MasterDataManifest`: `["local/master_data.bin", "", "local_1", 1795616699L]` | None | Directs client to fetch local `master_data.bin` via CDN route. |
| `GET /api/data/user` | None | `List<IDataObject>`: all `[tag, row]` user state rows | Reads `GetUserDataObjects()` | Full MemoryDB hydration on boot. |
| `POST /api/loginBonuses/tryReceive` | Ignored | `[]` (`object[]`) | None | Stubs boot login bonus check without errors. |
| `GET /api/home/soundtrack/configuration` | None | `[]` (`long[]`) | None | Explicit `long[]` response so Home BGM boot does not hit the catch-all. |
| `POST /api/home/soundtrack/configuration` | Ignored | `BooleanResult` `[true]` | None (stubbed) | Accepts Home BGM save request without persisting. |
| `POST /api/gachas/{gachaId:long}/roll` | Path: `gachaId` | `GachaRollResult`: `[ReceivedThings(10), [], []]` where each entry is `[2, CharacterMasterId, 1, null, null, null, false]` sampled from `Characters` (`(abs(gachaId) + i*7) % Count`) | Reads `GetProfile()` (no currency spend or save mutation) | Deterministic 10-pull preview from unlocked roster. |
| `POST /api/account/birthday` | Ignored | `BooleanResult` `[true]` | None | Age-gate birthday prompt stub. |
| `POST /api/account/ageSegment` | Ignored | `BooleanResult` `[true]` | None | Age-gate segment prompt stub. |
| `POST /api/inboxes/check` | Ignored | `BooleanResult` `[false]` | None | Reports no pending inbox badge on Home. |
| `POST /api/announcements/images` | Ignored | `[]` (`object[]`) | None | Returns empty announcement banner list. |
| `POST /api/tutorial/progress` | Ignored | `[]` (`object[]`) | None | Tutorial progress stub returning empty `ReceivedThing[]`. |
| `POST /api/exchange/exchangeThing` | Ignored | `ReceivedThing[]`: `[[1, 1L, 1, null, null, null, false]]` | None (stubbed) | Returns 1 synthetic item (`ThingType=1`) without mutating currency/items. |
| `POST /api/tracking/trackEvent` | Ignored | `BooleanResult` `[true]` | None | Acknowledges client telemetry events locally. |
| `ANY /api/{**rest}` | Any | `[]` (`object[]`) | None | Catch-all fallback logging `[PrivateServer] Unmapped API: {Method} {Path}{QueryString}` to prevent 404 NREs. |

### 2.2 Episodes & Scenes (`EpisodeEndpoints.cs`)

| Method & Route | Request Format | Response Payload | `SaveStore` Interaction | Purpose |
|---|---|---|---|---|
| `POST /api/episodes/read` | Raw MessagePack `RegisterReadEpisodePayload` `[isSequenceUpdate, episodeId, locationId]` (400 if empty or missing `payload[1]`) | `BooleanResult` `[true]` | **Mutates** via `MarkEpisodeRead(episodeId, locationId)` and writes `private_save.json` | Marks story/location episode read and persists state. |
| `POST /api/episodes/{episodeId:long}/read` | Path: `episodeId` | `BooleanResult` `[true]` | **Mutates** via `MarkEpisodeRead(episodeId)` and writes `private_save.json` | Marks standalone episode read and persists state. |
| `GET /api/episode/scenes/{sceneId}/dataSource` | Path: `sceneId` (traversal-checked; 400 on `..`, `/`, `\`) | `StringResult` `[jsonText]` or `StringResult` `["local/empty_scene/{sceneId}.bin"]` (or raw `msgpack` bytes if upstream returns msgpack) | None (caches to `cache/episode_scenes/{sceneId}.json`) | Serves cached scene JSON, proxies upstream if online, or falls back to `empty_scene`. |
| `POST /api/episode/scenes/{sceneId}/branchSelection/{selId}` | Path: `sceneId`, `selId` | `BooleanResult` `[true]` | None | Accepts dialogue branch choice without error. |

### 2.3 CDN Proxy & Local Assets (`CdnProxyEndpoints.cs`)

| Method & Route | Request Format | Response Payload | Cache / Disk Behavior | Purpose |
|---|---|---|---|---|
| `GET /cdn/production-private/local/master_data.bin` | None | `application/octet-stream` (+ `Content-Encoding: gzip` if `0x1F 0x8B`), 404 if missing | Reads `MasterDataPath` | Serves local `master_data.bin` for `/api/data/master`. |
| `GET /cdn/production-private/local/empty_scene/{sceneId:long}.bin` | Path: `sceneId` (`long`) | `application/octet-stream` MessagePack `SceneFrameMaster[]` (1 frame) | Synthesized in-memory | Provides readable fallback dialogue frame when a scene is uncached/offline. |
| `GET /cdn/{**path}` | Catch-all CDN path (validated via `TryResolveCachePath`, 400 if invalid) | File bytes (`application/json` if `.json` in path, else `application/octet-stream`; `Content-Encoding: gzip` if gzipped) | Reads `cache/{path}`; on miss fetches `https://yeuv.rwmoju.com/{path}{QueryString}` and atomically saves to `cache/{path}` | Local disk-backed CDN pass-through cache (`502` on upstream network error). |

---

## 3. `UnlockAllBuilder` & `SaveStore` Hydration

### 3.1 Startup Seeding & Sanitization (`SaveStore.cs`)
When `SaveStore` initializes (`LoadOrSeed`):
1. **Fresh profile (`private_save.json` absent):** Creates `SaveProfile.CreateSyntheticDefault()`:
   - `User` (`tag 0`): `Id = 999999`, `Code = "LOCALPRIV01"`, `Name = "Commander"`, `Comment = "Local Private Server"`, `PlayerRank = 50`, `VipRank = 10`, `IsTutorialCompleted = true`, `WorldMasterId = 2`.
   - `Currency` (`tag 26`): `Money = 99,999,999`, `FreeGem = 999,999`.
   - If `master_data.bin` exists, runs `UnlockAllBuilder.PopulateFromMasterFile` and saves `private_save.json`.
2. **Existing save (`private_save.json` present):** Parses JSON, strips any sensitive keys (`AccessToken`, `Token`, `RefreshToken`, `GuestUpgradeToken`, `GameAccountId`, `DeviceId`, `SasToken`, `Authorization`, `Bearer`, `Secret`, `Password`), enforces `Id = 999999` and `Code = "LOCALPRIV01"`, and re-runs `UnlockAllBuilder.PopulateFromMasterFile` if `Characters`, `Locations`, `UnlockedFunctionIds`, or `UnlockedMazeIds` is empty.

### 3.2 Master Data Extraction (`UnlockAllBuilder.cs`)
`UnlockAllBuilder.PopulateFromObjects` decodes `[tag, row]` entries from `master_data.bin` and unlocks the following 13 master tables into `SaveProfile`:

| Master Tag | Master Type | Target `SaveProfile` Collection | Notes |
|---:|---|---|---|
| `41` | `CharacterBaseMaster` | `UnlockedCharacterBaseIds` | Base character entries |
| `53` | `CharacterMaster` | `Characters` (+ `UnlockedCharacterBaseIds`) | Seeded at `Level = 100`, `Rarity = MaxRarity > 0 ? MaxRarity : 5` |
| `8` | `EpisodeMaster` | `Episodes` | Marked `IsRead = true` |
| `104` | `CharacterEpisodeUnlockConditionMaster` | `Episodes` | Ensures character affection episodes are included & `IsRead = true` |
| `72` | `LocationMaster` | `Locations` | Ensures every location ID exists (min `MaxSequence = 1`) |
| `73` | `LocationNodeMaster` | `Locations` | Computes highest `Sequence` per `LocationMasterId` |
| `197` | `UnlockFunctionMaster` | `UnlockedFunctionIds` | Unlocks all game modes (Maze Dive, Simulation, Exercises, etc.) |
| `37` | `MemoryMaster` | `UnlockedMemoryIds` | Unlocks all Memories |
| `19` | `HomeBackgroundMaster` | `UnlockedHomeBackgroundIds` | Unlocks all Home backgrounds |
| `21` | `HomeSoundtrackMaster` | `UnlockedHomeSoundtrackIds` | Unlocks all Home soundtracks |
| `210` | `EventGroupMaster` | `UnlockedEventGroupIds` | Unlocks all event groups |
| `296` | `ChapterActivateMaster` | `UnlockedChapterActivateIds` | Unlocks all story chapter activations |
| `193` | `MazeMaster` | `UnlockedMazeIds` | Unlocks all Maze modes |

### 3.3 `GET /api/data/user` `IDataObject` Serialization
`SaveStore.GetUserDataObjects()` emits `[tag, payload]` rows for both the persisted `SaveProfile` collections and required Home/UI singleton rows:
- **Profile-backed rows:**
  - `0` (`User`, 13 fields), `26` (`Currency`), `40` (`Character`, emitted with `AffectionLevel = 20`, `AffectionLevelPoint = 999999`, `OperatingSystemLevel = 10`, `CombatPower = 50000`), `119` (`CharacterBase`), `7` (`Episode`), `20` (`HomeBackground`, fallback `[10001, 1]`), `22` (`HomeSoundtrack`, fallback `[10001, 2]`), `75` (`Location`, `ClearedSequence = LastViewedChangeStageSequence = MaxSequence`), `232` (`UnlockFunction`, `ViewPhase = 2 OpenViewed`), `38` (`Memory`), `280` (`EventGroup`, `IsFirstViewed = true`), `297` (`ChapterActivate`), `192` (`Maze`, `CanReceiveDailyRewards = true`).
- **Synthesized singleton & default UI rows** (prevent `NullReferenceException` / `InvalidOperationException` in client services such as `LevelLinkService.GetLevelLinkData`, `LocationService.CanAccessSimulate`, `BadgeService.HasAttributeBattleSimulatorBadge`, and `TutorialService.NeedsShowFreeMiningNavigation`):
  - `68` (`Party`: default party `100001`, `PartyType = 3` MainQuest) & `69` (`PartyCharacter`: slots `1..6`, first up to 5 populated from `Characters`)
  - `1` (`UserThumbnail`), `3` (`HomeBackgroundConfigurationSlot`: 8 slots, slots `1..4` `isAdult = true`), `4` (`HomeSoundtrackConfiguration`), `24` (`ThumbnailFrame`)
  - `45` (`MiningMinute`: encodes native `DateTimeOffset.UtcNow`), `230` (`Mining`)
  - `60` (`LevelLink`), `62` (`LevelLinkSlot`: up to 5 slots), `140` (`LevelLinkSyncLevel`: up to 5 characters)
  - `85` (`Simulation`: `CurrentStage = 1`), `146` (`Tutorial`: 8x `-1` all-bits-set bitmask)
  - `167` (`Tactic`), `190` (`HomeBackgroundConfiguration`: `LastViewSlotNumber = 1`), `267` (`SerialCodeStatus`), `272` (`Account`)

---

## 4. CDN & Episode Scene Caching + `empty_scene` Fallback

1. **CDN Asset Cache (`cache/`):**
   - Requests to `https://yeuv.rwmoju.com/...` are rewritten by `PrivateServerRedirect` to `http://127.0.0.1:5055/cdn/...`.
   - `CdnProxyEndpoints` resolves paths safely inside `cache/` (rejecting `.`, `..`, and invalid path characters).
   - On cache hit, files are served directly from disk; on cache miss, `PrivateServer` fetches upstream `https://yeuv.rwmoju.com/{path}{query}`, writes atomically via a `.tmp` file, and serves the bytes (preserving `Content-Encoding: gzip` when `0x1F 0x8B` is detected).
2. **Episode Scene Cache (`cache/episode_scenes/{sceneId}.json`):**
   - `GET /api/episode/scenes/{sceneId}/dataSource` checks `cache/episode_scenes/{sceneId}.json` first and returns `StringResult` `[cachedJson]`.
   - On cache miss, it attempts `GET https://www.liminalprotocol.com/api/episode/scenes/{sceneId}/dataSource`. If upstream succeeds with text/JSON, it caches `{sceneId}.json` atomically and returns `StringResult` `[text]` (or passes through raw `msgpack` bytes).
   - If the server is offline or upstream returns non-2xx (for example `401` because `ApiUpstream` sends no live user Bearer token), it returns `StringResult` `["local/empty_scene/{sceneId}.bin"]`.
3. **Synthetic `empty_scene/{sceneId}.bin` Frame:**
   - The client resolves `"local/empty_scene/{sceneId}.bin"` against `MasterDataUrl` (`http://127.0.0.1:5055/cdn/production-private/`), hitting `GET /cdn/production-private/local/empty_scene/{sceneId}.bin`.
   - The endpoint builds a 1-frame `SceneFrameMaster[]` MessagePack array `[[1, sceneId, null, null, configJson]]` where `configJson` contains `ScenarioConfiguration.Phrase`:
     - `SpeakerName`: `"Private Server"`
     - `Text`: `"Offline / uncached scene (ID {sceneId}). Connect online once or press Skip to continue."`
   - This prevents blank/hanging story screens on uncached scenes while letting the user advance or skip cleanly.

---

## 5. Catch-All Fallback & Coverage Gaps vs. `API_SEQUENCES_MASTER.md`

### 5.1 Catch-All Behavior (`/api/{**rest}`)
Any unmapped route under `/api/*` logs `[PrivateServer] Unmapped API: {Method} {Path}{QueryString}` and returns `ApiResponse` with `Result = []` (`Array.Empty<object?>()`).

- **Why this differs from `API_SEQUENCES_MASTER.md`:** In `API_SEQUENCES_MASTER.md`, most mutating endpoints return `ApiResponse<BooleanResult>` (`[true]`, a 1-element array), while gameplay endpoints return specific positional DTOs or typed arrays (`RealBattleResult`, `MazeState`, `List<long>`, `List<ReceivedThing>`, etc.).
- Returning `[]` suppresses HTTP 404 exceptions, and works for endpoints where the client ignores `Result` or treats empty lists as empty data. However, endpoints that index into `Result` (such as `BooleanResult[0]` if strictly checked, `GET /api/home/soundtrack/configuration` expecting `List<long>`, or `RealBattleResult`/`MazeState` readers) require explicit handlers — which is why `GET /api/home/soundtrack/configuration` (`Array.Empty<long>()`) and `POST /api/home/soundtrack/configuration` (`[true]`) were explicitly mapped.

### 5.2 Implemented vs. Unimplemented Gameplay Coverage (`25` Mapped Routes vs. `331` `ApiClient` Routes)

| Subsystem (`API_SEQUENCES_MASTER.md`) | Status in `PrivateServer` | Details & Behavior |
|---|---|---|
| Boot, Auth, Worlds, Master & User Data Sync (§2.1–2.2) | **Implemented** (6 routes + local `master_data.bin`) | Full offline boot, synthetic user `999999`, and unlock-all `IDataObject` hydration. Note: `POST /api/account/login` hits catch-all `[]`. |
| Episodes & Scene Viewer (§2.11) | **Implemented** (4 routes + `empty_scene`) | `/api/episodes/read` and `/api/episodes/{id}/read` persist `IsRead` to `private_save.json`; scene `dataSource` caches or falls back to `empty_scene`; `branchSelection` returns `[true]`. (`switchFavorite` and `activate-chapter` hit catch-all.) |
| CDN Asset Caching | **Implemented** (3 routes) | Disk-backed caching proxy for `yeuv.rwmoju.com` + local `master_data.bin` + synthetic `empty_scene`. |
| Gacha Roll (`POST /api/gachas/{id}/roll`) | **Mocked** | Returns 10 unlocked characters (`ReceivedThing[]`) without spending currency or mutating `SaveStore`. `wishList` / `wishListPickup` hit catch-all. |
| Home Config, Login Bonus, Inbox Check, Announcements, Tutorial, Exchange, Tracking | **Minimal Stubs** | `loginBonuses/tryReceive` (`[]`), `home/soundtrack/configuration` GET (`[]`) / POST (`[true]`), `account/birthday` & `ageSegment` (`[true]`), `inboxes/check` (`[false]`), `announcements/images` (`[]`), `tutorial/progress` (`[]`), `exchange/exchangeThing` (1 synthetic item), `tracking/trackEvent` (`[true]`). Home background config/random routes hit catch-all and do not persist. |
| **PvE Battles & Locations** (`/api/battle/start*`, `/api/tactic/*`, `/api/total-war/*`, `/api/zartum-war/*`) | **Unimplemented** | Server-side `BattleEngine` (`RealBattleResult` + `IBattleEngineEvent[]`) is not simulated locally; battles hit catch-all `[]` and do not run or persist progression. |
| **Maze Dive** (`/api/maze/*`) | **Unimplemented** | `MazeState`, `IMazeCommand` (`0..13`), `IMazePhaseData` (`0..16`), and `/query` are not implemented. |
| **MG Battle PvP & Grand Prix** (`/api/mg-battle/*`, `/api/grand-prix/*`) | **Unimplemented** | Hits catch-all `[]`; opponent lists and PvP `RealBattleResult` are unavailable offline. |
| **Character, Skill, OS, LevelLink, Actuator, Module, Party Mutations** (`/api/character/*`, `/api/actuators/*`, `/api/modules/*`, `/api/party/*`) | **Unimplemented (Pre-maxed at Boot)** | Mutations hit catch-all `[]` and do not persist (`Characters` are already unlocked at Level 100, MaxRarity, `AffectionLevel = 20`, with default `Party` `100001` and `LevelLink` slots seeded at boot). |
| **Mining, Volunteers, Shop, Items, Missions, Inboxes (Claim), Circles, Friends, SNS, Spot, MiniGames, Payments, Debug** | **Unimplemented** | Not persisted or simulated; all routes fall through to `/api/{**rest}` (`[]`). |
