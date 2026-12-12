# Xbox Library Manager

One Xbox Game Bar widget with three tabs:

- **Library:** covers for every game in the Xbox app, adding games it misses, and removing several at once.
- **OptiHelper:** borderless, Lossless Scaling, and OptiScaler (upscaler, frame generation, anti-lag, stats overlay) for the game you are playing. Every setting says whether it is active or waits for a game restart. OptiScaler stays out of games with anti-cheat.
- **Task Manager:** what uses your CPU, GPU, RAM and VRAM, and a way to end it.

It was called **SteamGridDB (Community)** before version 2. Your settings and covers carry over, and the widget updates itself as before.

> **Community fork** of [lirrik/steamgriddb-xbox](https://github.com/lirrik/steamgriddb-xbox) (SteamGridDB for Xbox) with fixes for games going missing from the list and artwork changes not sticking, plus extra square artwork sources.
>
> **Fixed**
> - **Games missing or a different number found on every refresh** ([upstream #7](https://github.com/lirrik/steamgriddb-xbox/issues/7)): one unreadable manifest entry or locked image used to silently drop every remaining game from that store. Each entry is now handled on its own, manifests are re-read if the Xbox app is mid-write, and refreshes can no longer overlap.
> - **Artwork changes not applying or being reset**: downloaded images (often JPEG, WebP or ICO) were saved as-is under a `.png` name. Every image is now decoded, cropped to a square and re-encoded properly. Customised files are also made read-only, so the Xbox app can no longer overwrite them (you can turn this off in Settings).
> - The widget kept every cover image file open while it ran, which blocked the Xbox app from updating them. Images are now loaded into memory.
> - Epic games matched on SteamGridDB but then showed no artwork, because the wrong ID was used for the artwork lookup. Lookups now use the SteamGridDB game ID.
> - Backups for custom games with non-`.png` images overwrote the original.
> - Without a `STEAMGRIDDB_API_KEY` environment variable, nothing loaded at all. There is now a Settings dialog for the key, and the list loads without one.
> - SteamGridDB rate limiting during big library loads is retried, and name lookups run in parallel.
>
> **New**
> - **Square artwork from the Xbox Store (box art), PlayStation Store (master art) and IGN**, shown next to SteamGridDB results with a source badge. Search uses the same public endpoints as the Playnite [XboxMetadata / IgnMetadata](https://github.com/Jeshibu/PlayniteExtensions) extensions and the PlayStation Store website.
> - "Fix my library" falls back to store artwork when SteamGridDB has nothing and the store title matches exactly.
> - **Add games** tab: finds games the Xbox app doesn't list and adds the ones you tick to its library. It looks in Steam, Epic Games, the EA app, Ubisoft Connect, Battle.net and [RecompLauncher](https://github.com/elripalda/RecompLauncher), and in the game folders you choose for DRM-free games (GOG, itch.io and anything else with its own program) and `.url` shortcuts. It finds each game's program, full name and cover by itself, and asks you when it isn't sure. Games you added are listed below the new ones, where you can change their artwork, name and the `.exe`, `.bat`, `.cmd` or `.url` file they start with. When an update renames or moves a game, the widget says so and offers to point the Xbox app at the new file.
>   - **No duplicates:** games the Xbox app already lists (through their launcher, as a custom game, or with the same name) are kept out of the new ones and listed under *Already in your library*, and so is a second copy of the same game. The Xbox app hides some games it did detect, for example EA SPORTS FC 27; tick it there to add it anyway.
>   - Steam, Ubisoft and Epic games start through their launcher, EA and Battle.net games with the program their launcher uses, and recomps with `recomplauncher.exe --play <id>`, so achievements and play time keep working.
>   - The Xbox app is restarted while its library is updated, because it would save over the change otherwise, and the previous library file is backed up first. The custom library format follows [xbox-rom-manager](https://github.com/izzyjade06/xbox-rom-manager). It is not officially documented, so future Xbox app updates may change it.
> - **Edit artwork for custom games** (games and apps added in the Xbox app or by this widget): every custom game gets an Edit button, using the closest SteamGridDB match for its name plus store art. Custom games with no image get a cover created for them.
> - **Custom apps** from the Xbox app's new Apps tab (apps you added with +) are listed on their own Apps tab (next to Games), and their icons can be changed the same way. For apps no artwork site knows (Task Manager, driver tools...), the widget builds a cover from the app's own icon on your PC, centred on a dark or colour-matched tile like the Xbox app's built-in launchers. The built-in launcher tiles on that tab (Steam, Battle.net, EA app, Epic, GOG, Ubisoft Connect, Edge) ship inside the Xbox app itself and can't be changed.
> - **Built-in updater:** when a newer release exists, an *Update* button appears at the top of the widget, whichever tab is open; one click downloads and installs it.
> - **Xbox app 2701 cover names:** supports the new `_v2` cover files and moves covers you had already customised over to them.
> - **New Steam installs** show up in the widget before the Xbox app lists them, so their covers can be set in advance.
> - **Use your own image** for any game, from a link or (where Game Bar allows it) an image file on your PC. Use **Search another name** if the closest match is the wrong game.
> - Manual search has a "store artwork only" result, so it works even without a SteamGridDB key.
> - Games whose name is known (custom games, Epic, Ubisoft) are matched to SteamGridDB by exact name.
> - Steam games SteamGridDB doesn't know by ID yet (new releases) get their name from the Steam store, so they no longer show as Unknown.
> - The list reloads automatically when the Xbox app adds or removes games while the widget is open.
> - Faster and lighter: game lookups are cached between sessions, covers are decoded at display size, store searches are cached, and "Fix my library" processes several games at once.
>
## Install
>
> **Option 1:** go to the [latest release](https://github.com/ykyritsis/steamgriddb-xbox/releases/latest), download the zip for your PC (**x64** for most PCs and the ROG Ally / Xbox Ally, **ARM64** for Snapdragon), unzip it and double-click **`Install.cmd`**.
>
> **Option 2:** paste this into PowerShell (it picks the right download for your PC automatically):
>
> ```powershell
> irm https://raw.githubusercontent.com/ykyritsis/steamgriddb-xbox/master/install.ps1 | iex
> ```
>
> The installer asks for administrator permission **once** to trust the package's signing certificate, then installs the widget and anything it needs. Run it again any time to update; updates don't need the admin prompt. It replaces any older version, and removes the separate OptiHelper and Task Manager widgets after taking over their games and settings.
>
> **After installing:**
> 1. Turn on **Xbox Library Manager** under *Settings > Privacy & security > File system* (the installer opens this page).
> 2. Open Game Bar (**Win+G**), open the widget menu and pick **Xbox Library Manager**.
> 3. Click the gear icon and paste your free [SteamGridDB API key](https://www.steamgriddb.com/profile/preferences/api).
>
> This build is standalone: you don't need the Microsoft Store version. If you have it, you can keep it or uninstall it.


Xbox Game Bar widget to customise Xbox PC app game artwork with images from [SteamGridDB](https://www.steamgriddb.com/). Replace wrong, low-resolution or missing images for games from third-party stores (Steam, GOG, Epic Games Store, EA App, Ubisoft Connect or manually added games) with high-quality artwork submitted by community.

Automatically detects correct artwork for Steam games and most popular GOG titles through SteamGridDB's platform ID matching. For all other games use the built-in search feature to manually select the correct game - game names will be pre-populated where possible by using other external APIs.

Battle.net is unlikely to be ever supported because the Xbox app does not store images for Battle.net games in the same way as the other stores, and games from Battle.net usually already have high-quality cover art in the Xbox app.

The widget requires user to enable File system access under ***Settings > Privacy & security > File system > Let apps access your file system***, because by default it runs in a sandboxed environment where it is not allowed to access data of the other apps such as the Xbox app - this is the only way to enable such functionality. The only files being accessed are the Xbox app images downloaded for games installed from the third-party libraries.

### Currently known issues and/or limitations
- Demos are not supported for automatic matching, even from Steam - their ID is different from the main game, but their artwork can still be changed with manual search.
- The widget is specifically looking for square grids (512x512 or 1024x1024) or icons (which are always square), because the Xbox app is designed to show square artwork. That is why results from SteamGridDB are filtered and do not show all available images.
- Freshly uploaded SteamGridDB artwork might not show up in the widget immediately due to SteamGridDB API caching.
- Currently, there is no source to resolve names for games from the EA App.
- Sometimes the Xbox app leaves behind manifest entries for removed games, causing them to appear in the widget. Conversely, some installed games can be missing from the manifest and not show up in the widget. To solve this, delete the `ThirdPartyLibraries` folder (located in `C:\Users\{yourWindowsUsername}\AppData\Local\Packages\Microsoft.GamingApp_8wekyb3d8bbwe\LocalState\`) or the manifest files (in `ThirdPartyLibraries` subfolders for corresponding stores) — the Xbox app will recreate them correctly.
- Only first 50 square grids and first 50 icons are loaded from SteamGridDB (paging is not implemented yet).

If you are building the project yourself, you will need your own SteamGridDB API key that can be obtained [here](https://www.steamgriddb.com/profile/preferences/api).

Powered by SteamGridDB API and GOG API. Not affiliated with SteamGridDB, Xbox, Steam, GOG, Epic Games, Electronic Arts, Ubisoft or their subsidiaries. All trademarks are property of their respective owners.

Credit to https://github.com/nachoaldamav/items-tracker for Epic Games Store database.

Credit to https://github.com/Haoose/UPLAY_GAME_ID for Ubisoft Connect database. 
