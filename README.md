# GardenOffline

Local offline server, BestHTTP cache auto-sync, and BepInEx redirect plugin for **Muv-Luv Girls Garden X** (Windows client).

> **Notice:** This repository contains source code and tooling only. Game binaries, `master_data.bin`, `.bundle` assets, and `.bin` episode scripts are excluded from git.

---

## What It Does

- **Unlock-All Offline Save:** Automatically unlocks all characters, items, memories, and episodes from your local `master_data.bin` into `data/private_save.json`.
- **Automatic First-Run Cache Sync:** On startup, `private_server.exe` scans your PC's official BestHTTP cache:
  ```
  %USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\
  ```
  and automatically:
  - Extracts any cached episode scripts as `{sceneId}.bin` into `cache\episode_scenes\`.
  - Extracts `master_data.bin` if it is missing from your game folder.
- **Full Offline UI & Gameplay:** Home, Students, Equipment/Modules, Gacha, Shop, Maze, Battle Sim, Arena, and Episode playback.

---

## How to Install & Play (Step by Step)

1. **Install BepInEx 6 (Unity IL2CPP win-x64):**
   - Download the latest **`BepInEx-Unity.IL2CPP-win-x64`** build from:
     https://builds.bepinex.dev/projects/bepinex_be
   - Extract it into your game folder (the folder containing `muv_luv_girlsgardenx_cl.exe`).
2. **Install GardenOffline:**
   - Download **`GardenOffline-win-x64.zip`** from [Releases](https://github.com/takoyune/GardenOffline/releases).
   - Extract it into the **same** game folder (it adds `private_server.exe`, `Play_GardenOffline.bat`, and `BepInEx/plugins/PrivateServerRedirect.dll`).
3. **Run the official game at least once** (if you haven't already) so `master_data.bin` is in your local cache.
4. **Launch:**
   - Double-click **`Play_GardenOffline.bat`**.
   - On first launch, `private_server.exe` imports your cached `.bin` scenes and `master_data.bin`, then starts the game offline.
   - *(When you close the game, `Play_GardenOffline.bat` automatically disables `doorstop_config.ini` so you can still launch the official client normally.)*

---

## How to Share or Import Episode `.bin` Files

### Where your downloaded `.bin` files are stored
After running `Play_GardenOffline.bat` once, all extracted episode scripts are saved as `{sceneId}.bin` inside:
```
<GameFolder>\cache\episode_scenes\
```

### Sharing with friends / community
- **Option A (Share extracted `.bin` files):** Copy or zip `{sceneId}.bin` files from `<GameFolder>\cache\episode_scenes\`. Anyone who receives them just drops them into their own `<GameFolder>\cache\episode_scenes\` folder.
- **Option B (Share BestHTTP cache):** Zip **only** `%USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\` *(never include `Cookies\` or login files)*, and the receiver extracts it with:
  ```powershell
  python import_besthttp_scenes.py "path\to\friend_cache.zip"
  ```

---

## Building from Source

Requires **.NET 10 SDK**:

```powershell
dotnet test PrivateServer.sln
.\build_release.ps1
```

See [PRIVATE_SERVER_API_GUIDE.md](PRIVATE_SERVER_API_GUIDE.md) for endpoint and protocol details.
