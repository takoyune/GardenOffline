# GardenOffline

Local offline server and BepInEx redirect plugin for **Muv-Luv Girls Garden X** (Windows client).

> **Legal / Asset Notice:** This repository contains **source code and tooling only**. Game binaries, `master_data.bin`, `.bundle` assets, and `.bin` episode scripts are not included in git.

---

## Features

- **Unlock-All Offline Save:** Automatically seeds all characters, items, memories, and episodes from your local `master_data.bin` into `data/private_save.json`.
- **Automatic First-Run Cache Sync:** On startup, `private_server.exe` scans your PC's official BestHTTP cache (`%USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\`) and automatically:
  - Extracts any cached episode scripts as `{sceneId}.bin` into `cache\episode_scenes\`.
  - Extracts `master_data.bin` if it is missing from your game folder.
- **Full Offline UI & Gameplay Loops:** Supports Home, Students, Equipment/Modules, Gacha, Shop, Maze, Battle Sim, Arena, and Episode playback.
- **Community `.bin` Importer (`import_besthttp_scenes.py`):** Easily import `{sceneId}.bin` episode scripts from a friend's shared `LocalCache\Content\` folder or `.zip`.

---

## Quick Start (Release Package)

1. Install **BepInEx 6 (IL2CPP)** into your game directory (where `muv_luv_girlsgardenx_cl.exe` lives).
2. Download `GardenOffline-win-x64.zip` from **Releases** and extract it into your game directory.
3. Make sure you have launched the official game at least once (so `master_data.bin` exists in your BestHTTP cache, or copy `master_data.bin` into the game directory).
4. Double-click **`Play_GardenOffline.bat`**.
   - On startup, `private_server.exe` will automatically sync your local BestHTTP `.bin` scenes and `master_data.bin`, then launch the game in offline mode.
   - When you close the game, `Play_GardenOffline.bat` automatically restores `doorstop_config.ini` (`enabled = false`) so you can still launch the official client normally.

---

## Sharing & Importing Episode `.bin` Files (Community)

If you have read **Memory Episodes** (`40*`) or **Special Memory Episodes** (`50*`) on your own account and want to back them up or share them:

1. Launch `Play_GardenOffline.bat` once—your read episodes are automatically extracted to `cache\episode_scenes\{sceneId}.bin`.
2. Or share **only** your BestHTTP `LocalCache\Content\` folder (never share `Cookies\` or login/session files):
   ```
   %USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\
   ```
3. Another player can extract `.bin` files from that folder or `.zip` with:
   ```powershell
   python import_besthttp_scenes.py "path\to\friend_cache.zip"
   ```

---

## Building from Source

Requirements: **.NET 10 SDK**

```powershell
# Run unit & integration tests
dotnet test PrivateServer.sln

# Build Release zip in release/GardenOffline-win-x64.zip
.\build_release.ps1
```

See [PRIVATE_SERVER_API_GUIDE.md](PRIVATE_SERVER_API_GUIDE.md) for endpoint and protocol details.
