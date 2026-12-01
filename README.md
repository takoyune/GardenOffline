# GardenOffline

Local offline server, dual-source `.bin` scene sync, and BepInEx redirect plugin for **Muv-Luv Girls Garden X** (Windows client).

> **Notice:** This repository contains source code and tooling only. Community `.bin` episode scripts live in **[GardenOffline-Scenes](https://github.com/takoyune/GardenOffline-Scenes)**.

---

## Folder Layout (Where Everything Goes)

When extracted into your game folder (next to `muv_luv_girlsgardenx_cl.exe`):

```text
<GameFolder>/
├── muv_luv_girlsgardenx_cl.exe
├── private_server.exe
├── Play_GardenOffline.bat
├── BepInEx/plugins/PrivateServerRedirect.dll
└── cache/
    └── episode_scenes/    <-- Put or sync {sceneId}.bin files here
```

- **If you download `GardenOffline-Scenes` manually:** Copy the `.bin` files from `GardenOffline-Scenes/scenes/` into `<GameFolder>\cache\episode_scenes\`.
- **Normally you don't need to download it manually** — Sync 2 below downloads missing scenes automatically!

---

## How the Two Syncs Work

Even if a new player has **zero characters** on their real account, `GardenOffline` unlocks every character, memory, and episode locally (`UnlockAllBuilder`), proxies public `.bundle` art/voices/BGM automatically, and uses **two automatic scene syncs**:

1. **Sync 1 — Local / Real-Account Cache Sync (on Startup):**
   - When `private_server.exe` starts, it scans your PC's official BestHTTP cache:
     ```
     %USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\
     ```
   - *(Note: That BestHTTP folder stores hashed folders with `content.cache`, **not** `.bin` filenames.)*
   - `private_server.exe` automatically finds the episode scripts inside `content.cache` and saves them as readable **`{sceneId}.bin`** files into **`<GameFolder>\cache\episode_scenes\`** (plus `master_data.bin` if missing).
2. **Sync 2 — Community GitHub Scene Sync (On-Demand):**
   - Whenever you open an episode in-game that is **not** in `<GameFolder>\cache\episode_scenes\`, `private_server.exe` automatically downloads `{sceneId}.bin` from **[GardenOffline-Scenes](https://github.com/takoyune/GardenOffline-Scenes)**, saves it into `<GameFolder>\cache\episode_scenes\`, and plays it immediately.

*(You can change or disable Sync 2 in `appsettings.json` via `PrivateServer:CommunityScenesBaseUrl`.)*

---

## How to Install & Play (Step by Step)

1. **Install BepInEx 6 (Unity IL2CPP win-x64):**
   - Download **`BepInEx-Unity.IL2CPP-win-x64`** from:
     https://builds.bepinex.dev/projects/bepinex_be
   - Extract it into your game folder (where `muv_luv_girlsgardenx_cl.exe` is).
2. **Install GardenOffline:**
   - Download **`GardenOffline-win-x64.zip`** from [Releases](https://github.com/takoyune/GardenOffline/releases) and extract it into the **same** game folder.
3. **Run the official game at least once** so `master_data.bin` is in your local cache.
4. **Double-click `Play_GardenOffline.bat`:**
   - Starts `private_server.exe`, runs Sync 1 on startup, enables `doorstop_config.ini`, and launches the game offline (with Sync 2 active for any uncached episodes).
   - When you close the game, `Play_GardenOffline.bat` restores `doorstop_config.ini` (`enabled = false`) so you can still launch the official client normally.

---

## How to Get & Upload Missing `.bin` Files

Want to help complete the missing Memory (`40*`) and Special Memory (`50*`) scenes?

1. **Convert your read episodes into `.bin` files:**
   - Read the episode once on your real account in the official client, then run `Play_GardenOffline.bat` once.
   - `private_server.exe` automatically converts BestHTTP `content.cache` into `{sceneId}.bin` files inside:
     ```
     <GameFolder>\cache\episode_scenes\
     ```
   - *(Or extract from a friend's `LocalCache\Content\` zip with `python import_besthttp_scenes.py "path\to\cache.zip"` — never share `Cookies\` or login files.)*
2. **Check which scenes are missing:**
   - See [MISSING_SCENES.md](https://github.com/takoyune/GardenOffline-Scenes/blob/main/MISSING_SCENES.md).
3. **Upload to GitHub:**
   - Fork **[takoyune/GardenOffline-Scenes](https://github.com/takoyune/GardenOffline-Scenes)**, place your missing `{sceneId}.bin` files from `<GameFolder>\cache\episode_scenes\` into `scenes/`, and open a **Pull Request**.

---

## Building from Source

Requires **.NET 10 SDK**:

```powershell
dotnet test PrivateServer.sln
.\build_release.ps1
```

See [PRIVATE_SERVER_API_GUIDE.md](PRIVATE_SERVER_API_GUIDE.md) for endpoint and protocol details.

---

## Panduan Bahasa Indonesia

### Cara Kerja 2 Sync Otomatis
Meskipun akun asli kamu masih baru (**belum punya karakter sama sekali**), `GardenOffline` membuka semua karakter, memory, dan episode secara lokal, lalu menjalankan **2 sync otomatis**:

1. **Sync 1 — Cache Lokal / Akun Asli (saat Startup):**
   - Saat `private_server.exe` dijalankan, server otomatis memindai folder cache BestHTTP di PC kamu (`%USERPROFILE%\AppData\LocalLow\KMS\マブラヴ・ガールズガーデン\com.Tivadar.Best.HTTP.v3\LocalCache\Content\`).
   - *Catatan:* Folder ini berisi file hash `content.cache`, **bukan** file `.bin`. `private_server.exe` otomatis mengubahnya menjadi file **`{sceneId}.bin`** ke dalam `<GameFolder>\cache\episode_scenes\` (dan mengambil `master_data.bin` jika belum ada).
   - **Tidak memakai token / login** — tetap jalan meskipun offline atau token kedaluwarsa.
2. **Sync 2 — Sync Komunitas GitHub (Otomatis saat Buka Episode):**
   - Saat kamu membuka episode yang belum ada di `<GameFolder>\cache\episode_scenes\`, server otomatis mengunduh `{sceneId}.bin` dari **[GardenOffline-Scenes](https://github.com/takoyune/GardenOffline-Scenes)**, menyimpannya ke `<GameFolder>\cache\episode_scenes\`, dan langsung memutarnya.

### Cara Install & Main
1. **Install BepInEx 6 (Unity IL2CPP win-x64):**
   - Unduh **`BepInEx-Unity.IL2CPP-win-x64`** dari https://builds.bepinex.dev/projects/bepinex_be
   - Ekstrak ke folder game (sejajar dengan `muv_luv_girlsgardenx_cl.exe`).
2. **Install GardenOffline:**
   - Unduh **`GardenOffline-win-x64.zip`** dari [Releases](https://github.com/takoyune/GardenOffline/releases) dan ekstrak ke folder game yang sama.
3. **Jalankan game resmi minimal 1 kali** agar `master_data.bin` tersimpan di cache lokal.
4. **Klik 2x `Play_GardenOffline.bat`** untuk bermain offline. (Saat game ditutup, `doorstop_config.ini` otomatis dikembalikan ke `enabled = false` agar game resmi tetap bisa dibuka normal.)

### Cara Ambil & Upload File `.bin` yang Masih Kurang
1. Buka episode di game resmi pada akun aslimu, lalu jalankan `Play_GardenOffline.bat` sekali.
2. File episode otomatis tersimpan sebagai **`{sceneId}.bin`** di `<GameFolder>\cache\episode_scenes\`.
3. Cek daftar scene yang masih kurang di [MISSING_SCENES.md](https://github.com/takoyune/GardenOffline-Scenes/blob/main/MISSING_SCENES.md).
4. Fork **[takoyune/GardenOffline-Scenes](https://github.com/takoyune/GardenOffline-Scenes)**, taruh file `{sceneId}.bin` ke folder `scenes/`, lalu buat **Pull Request** *(jangan pernah upload folder `Cookies\`, `.mlgg_session.json`, atau `private_save.json`)*.

