<p align="center">
  <img src="docs/hero.png" alt="Xbox Library Manager: the Library, Streaming and OptiHelper tabs" width="100%">
</p>

<p align="center">
  <a href="https://github.com/ykyritsis/steamgriddb-xbox/releases/latest"><img src="https://img.shields.io/github/v/release/ykyritsis/steamgriddb-xbox?label=download&color=107C10" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/x64%20%7C%20ARM64-555" alt="x64 and ARM64">
  <a href="LICENSE.txt"><img src="https://img.shields.io/github/license/ykyritsis/steamgriddb-xbox?color=555" alt="Licence"></a>
</p>

**Xbox Library Manager** is one Xbox Game Bar widget for looking after your PC games. It gives every game in the Xbox app a proper cover, brings back the Steam, EA and Ubisoft games the app misses, streams the games of your gaming PC, tunes the game you are playing, and shows what your PC is busy with. It is made for handhelds like the ROG Xbox Ally and works the same on a desktop.

[**Download**](https://github.com/ykyritsis/steamgriddb-xbox/releases/latest) · [Install](#install) · [What it does](#what-it-does) · [How it differs from the original](#how-it-differs-from-the-original) · [Is it safe?](#is-it-safe) · [Changelog](CHANGELOG.md)

> Were you using **SteamGridDB (Community)**? This is the same widget with a new name. It updates in place and keeps your covers and settings.

<p align="center">
  <a href="docs/trailer.mp4"><img src="docs/trailer.webp" alt="A short tour of the four tabs" width="100%"></a>
</p>

## Why this exists

The Xbox app and full screen mode put the games of every store in one place, but they leave gaps. Covers are missing, blurry or the wrong shape. Some installed games never show up. And once you are in a game on a handheld, changing upscaling or closing a stuck program means leaving full screen for a desktop and a mouse.

This started as a fork of [SteamGridDB for Xbox](https://github.com/lirrik/steamgriddb-xbox), to fix covers that would not stick and games that vanished from the list. It grew from there, one gap at a time, until the name no longer fitted.

## What it does

### Library

<img src="docs/library.png" alt="The Library tab with a cover for every game" width="330" align="right">

- **One list, one Fix button.** The top line says how many games you have or what is wrong. Fix shows only when it is needed: it brings back missing games, removes doubles, finds games that moved and finds covers, in one press.
- **Steam, EA, Ubisoft and Battle.net games show by themselves.** The widget repairs what the Xbox app reads from each launcher, so they are real entries, not copies.
- **Square art from more places:** SteamGridDB, plus the Xbox, PlayStation and Nintendo stores and IGN. It works without a SteamGridDB key too.
- **Your own image** from a link or a file.
- **Covers that stay:** the ones you picked are put back if the Xbox app resets them, and newly installed games get a cover by themselves.
- **Edit** next to each game opens its covers. Press the game itself to go back to the original or remove one you added. Games that moved are found again by Fix.
- **Apps too:** what you added to My apps in the Xbox app has a list of its own here, with names and covers you can change.

<br clear="right">

### Streaming

<img src="docs/streaming.png" alt="The Streaming tab: Moonlight connected to a PC, with a game streaming" width="330" align="right">

Your gaming PC's games on your handheld, next to the ones installed on it.

- **Nothing extra to install:** [Moonlight](https://moonlight-stream.org/) here, and [Sunshine](https://github.com/LizardByte/Sunshine), Vibeshine or Apollo on the PC, as you use them already.
- **Add to the Xbox app:** streamed games get their cover with a small cloud on it. Press one and it plays. The PC's desktop can be added too, for games that aren't in the list.
- **Clear status:** whether the PC is on, what is streaming and for how long. Wake a sleeping PC with one press.
- **Disconnect** to change settings and **reconnect** where you were, or **end the stream**: the game closes and the PC gets its screen back.
- **Picture settings** in one row: resolution, frame rate, bitrate, HDR, VRR and the stats overlay. The bitrate can follow the other two by itself, by Moonlight's own rule.

<br clear="right">

### OptiHelper

<img src="docs/optihelper.png" alt="The OptiHelper tab for the game being played" width="330" align="right">

Tuning for the game in front of you, without leaving it.

- **[OptiScaler](https://github.com/optiscaler/OptiScaler)** in one press, for games that ship DLSS, FSR or XeSS. It is downloaded from its official releases, original files are backed up, and removing it puts them back.
  - **Upscaler:** FSR 4, FSR 3.1, FSR 2 or XeSS.
  - **Frame generation:** FSR or XeSS, with a fix for ghosting HUDs.
  - **Anti-lag:** Anti-Lag 2, XeLL or LatencyFlex. Anti-Lag 2 and LatencyFlex can be switched while you play.
  - **Stats overlay** that names the anti-lag method in use.
- **Clear status:** settings in use are green, and one line lists what waits for a restart of the game.
- **Undo after a crash:** if a game closes soon after a change, one button puts the old settings back.
- **Repair after a game update** that removed OptiScaler's files, in one press.
- **Borderless** for any windowed game, applied again every time it starts.
- **Lossless Scaling** profiles per game, using your own copy from Steam.

<br clear="right">

### Controllers

- **What is connected:** every controller with its picture, name, how it is connected and its battery. Xbox, PlayStation, Nintendo, 8BitDo, GameSir, Flydigi, Razer and many other makes are recognised. Press the picture to use your own photo; a plain background is removed for you. The built-in photos are from Wikimedia Commons ([credits](SteamGridDB.Xbox/Assets/Pads/CREDITS.md)).
- **Player order:** give a controller another player number, without reconnecting anything. Games use the new order the next time they start.
- **Which one is it?** Vibrate a controller to find out.

PlayStation and Nintendo controllers are listed too. They only have a player number when Steam or another program makes them look like an Xbox controller. Games that use Steam Input follow the order in Steam instead.

### Task Manager

<img src="docs/task-manager.png" alt="The Task Manager tab with CPU, GPU, RAM and VRAM graphs" width="330" align="right">

- **CPU, GPU, RAM and VRAM** at a glance, with the numbers in GB.
- **Live graphs** of the last minute, disk included.
- **End a task** or change its priority with a controller. Programs Windows needs are protected.
- **Nothing runs** while the tab is closed.

<br clear="right">

## Install

**Easiest:** get the zip from the [latest release](https://github.com/ykyritsis/steamgriddb-xbox/releases/latest) (**x64** for most PCs and the ROG Ally, **ARM64** for Snapdragon), unzip it and double-click **`Install.cmd`**.

**Or** paste this into PowerShell, which picks the right one for your PC:

```powershell
irm https://raw.githubusercontent.com/ykyritsis/steamgriddb-xbox/master/install.ps1 | iex
```

Then:

1. Turn on **Xbox Library Manager** under *Settings > Privacy & security > File system*. The installer opens this page.
2. Open Game Bar (**Win+G** or the Xbox button) and pick **Xbox Library Manager** from the widget menu.
3. The setup guide takes it from there. It also has a place for a free [SteamGridDB API key](https://www.steamgriddb.com/profile/preferences/api), which is optional and gives the widest choice of covers.

Something not working? Press the **gear** at the top and pick **Report a problem**.

**Updates** appear at the top of the widget: press **Update** and open it again. Running the installer again works too. It replaces older versions, and takes over from the separate OptiHelper and Task Manager widgets if you had them.

## How it differs from the original

| | SteamGridDB for Xbox, when forked (May 2026) | Xbox Library Manager |
|---|---|---|
| **Cover sources** | SteamGridDB | SteamGridDB, Xbox, PlayStation, Nintendo, IGN, your own image |
| **Without an API key** | Nothing loads | Works, with store covers |
| **Covers** | Saved as downloaded, could be overwritten | Converted to the right format, cropped square, protected |
| **Missing games** | One bad entry hid the rest of that store | Every entry is read on its own |
| **Games the Xbox app misses** | – | What the app reads from Steam, EA and Ubisoft is repaired, so it finds them itself |
| **Games and apps you added** | Covers, if they had one already | Covers, icons, rename, repair, remove, doubles found |
| **Streaming from your PC** | – | Moonlight games, also as covers in the Xbox app |
| **Game tuning** | – | OptiScaler, Lossless Scaling, borderless |
| **System monitor** | – | Task Manager tab |
| **Controllers** | – | Battery, player order |

The full list, with the reasons, is in the [changelog](CHANGELOG.md).

## Is it safe?

- **Anti-cheat:** OptiScaler works by placing files that the game loads, so the widget never installs it where it finds anti-cheat. Detection covers the common systems but can't promise to know every one, so don't use OptiScaler in competitive online games. Borderless and Lossless Scaling stay outside the game.
- **What it changes:** the Xbox app's cover images and its list of custom games, files of games you install OptiScaler in, and Lossless Scaling's settings. It backs up what it replaces.
- **What it does for missing games:** it writes the game details of Steam and the game list of Ubisoft Connect in the form the Xbox app reads. With regular Steam it adds the program of EA games you have on Steam to Steam's own details file. For some EA games it makes an empty folder in the game's folder, and it can set EA to connect when the Xbox app starts. A small background part starts with Windows to keep this right. You can turn it off in Windows' Settings > Apps > Startup.
- **Why file system access:** Game Bar widgets run in a sandbox. Without this permission the widget can't see the Xbox app's covers or your games.
- **What it sends:** game names and IDs, to the art and store services above, to find names and covers. It asks GitHub for updates. Streaming stays between your device and your PC. There is no account and no tracking.
- **Antivirus warnings:** the package is signed with the project's own certificate, so Windows asks you to trust it once. A single scanner may flag the helper program, because it ends tasks and edits game files. All the source is here, and releases are built from it by [GitHub Actions](.github/workflows/build.yml).

## Known limits

- The Xbox app shows a new cover after it restarts. **Show in Xbox app** does that for you.
- The built-in launcher tiles (Steam, Battle.net, EA app and so on) are part of the Xbox app and can't be changed.
- The Xbox app's custom game list has no official documentation, so an update to the app could break changing it until this widget catches up.
- Streaming needs a PC that is already paired in Moonlight. **End stream** depends on the PC: while a game is still loading, Vibeshine has taken up to three minutes to close it, and it can lose track of slow starting games and leave them open.
- SteamGridDB results show the first 50 square covers and 50 icons. Demos need a manual search.
- 3x and 4x XeSS frame generation need an Intel Arc GPU.

## Building

Push to a fork and run the **Build** workflow, or build `SteamGridDB.Xbox.sln` in Visual Studio with the Universal Windows Platform and C++ desktop workloads. It builds the helper and the plugin by itself.

| Folder | What it is |
|---|---|
| `SteamGridDB.Xbox/` | The widget (UWP, C#) |
| `Helper/` | The small program that does what the sandbox can't (.NET Framework 4.8) |
| `Live/` | The OptiScaler plugin behind live switching and the overlay label (C++) |
| `tools/` | Side-by-side test install and UI checks |

## Credits

- **[lirrik](https://github.com/lirrik/steamgriddb-xbox)** for SteamGridDB for Xbox, which this is built on, and **[SteamGridDB](https://www.steamgriddb.com/)** and its artists for the covers.
- **[OptiScaler](https://github.com/optiscaler/OptiScaler)** and its team, and **[decky-optiscaler](https://github.com/saboya/decky-optiscaler)**, which the live plugin is ported from.
- **[Moonlight](https://github.com/moonlight-stream/moonlight-qt)** for streaming itself and for how to pick a bitrate.
- **[PlayniteExtensions](https://github.com/Jeshibu/PlayniteExtensions)** for how to search the Xbox and IGN catalogues, **[xbox-rom-manager](https://github.com/izzyjade06/xbox-rom-manager)** for the custom library format, **[items-tracker](https://github.com/nachoaldamav/items-tracker)** for Epic names and **[UPLAY_GAME_ID](https://github.com/Haoose/UPLAY_GAME_ID)** for Ubisoft names.

## Licence

[MIT](LICENSE.txt), except `Live/`, which is [GPL-3.0](Live/LICENSE) because it is built on OptiScaler's source. See [Live/README.md](Live/README.md).

Not affiliated with Microsoft, Xbox, Moonlight, Sunshine, Vibeshine, Apollo, SteamGridDB, Valve, Epic Games, Electronic Arts, Ubisoft, AMD, Intel or NVIDIA. All trademarks belong to their owners.
