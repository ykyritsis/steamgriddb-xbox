<p align="center">
  <img src="docs/hero.png" alt="The Xbox app on a ROG Ally, showing games from Steam, the EA app and Ubisoft Connect" width="100%">
</p>

<p align="center">
  <a href="https://github.com/ykyritsis/steamgriddb-xbox/releases/latest"><img src="https://img.shields.io/github/v/release/ykyritsis/steamgriddb-xbox?label=download&color=107C10" alt="Latest release"></a>
  <img src="https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4" alt="Windows 10 and 11">
  <img src="https://img.shields.io/badge/x64%20%7C%20ARM64-555" alt="x64 and ARM64">
  <a href="LICENSE.txt"><img src="https://img.shields.io/github/license/ykyritsis/steamgriddb-xbox?color=555" alt="Licence"></a>
</p>

The Xbox app can show the games of your other launchers, but for many people it stopped finding them. **Xbox Library Manager** is a Game Bar widget that repairs that. Your Steam, EA and Ubisoft games show up in the Xbox app by themselves, under the name of their launcher, and start the way they always did.

It also changes covers, streams games from your PC, and has tools for the game you are playing. It's made for handhelds like the ROG Xbox Ally and works the same on a desktop.

[**Download**](https://github.com/ykyritsis/steamgriddb-xbox/releases/latest) · [Install](#install) · [What it does](#what-it-does) · [How it differs from the original](#how-it-differs-from-the-original) · [Is it safe?](#is-it-safe) · [Changelog](CHANGELOG.md)

> Were you using **SteamGridDB (Community)**? This is the same widget with a new name. It updates in place and keeps your covers and settings.

## Why games go missing

The Xbox app finds your games by reading files that Steam, Ubisoft Connect and the EA app keep on your PC. Some of those files moved or changed format, and the Xbox app still looks for the old ones:

| | What went wrong | What the widget does |
|---|---|---|
| **Steam** | Newer versions keep game details in a format the Xbox app can't read | Writes them in the old format too, from Steam's own data |
| **Ubisoft Connect** | The game list moved to another file | Writes the list the Xbox app looks for |
| **EA app** | Games are skipped when their program isn't at the top of the game's folder | Fix adds an empty folder with that name, which is all the Xbox app checks for |
| **EA games on Steam** | Steam starts them through a link, so the Xbox app finds no program | Looks the program up in the game's folder |
| **Some Steam games,** like STAR WARS Zero Company | They have start options for testers, and the Xbox app picks one of those | Points it to the normal one |

Earlier versions of this widget worked around the problem by adding a copy of each missing game. That gave you doubles, games marked "From device", and covers to look after by hand. **That's gone.** The Xbox app now finds the games itself, and new ones appear when you install them. If you still have copies from before, Fix removes them and keeps your covers.

This started as a fork of [SteamGridDB for Xbox](https://github.com/lirrik/steamgriddb-xbox).

## Is it safe?

| | |
|---|---|
| **What it changes** | The Xbox app's covers and its list of games you added, and the files it reads about Steam, Ubisoft and EA games. The Steam and Ubisoft repair runs by itself. Fix says what it does and asks the first time. |
| **What it sends** | Game names and IDs, to find covers. No account, no tracking. |
| **How to undo it** | **Undo everything** in its settings, or **`Uninstall.cmd`** |
| **Where it comes from** | Built by GitHub from the source you see here, with [proof you can check](SECURITY.md#check-a-download) |

Tuning games and the task manager are extras. The installer asks if you want them, and you can turn them on or off in Settings.

## What it does

### Library

<img src="docs/library.png" alt="The Library tab on a ROG Ally, with the Edit button of a game selected" width="330" align="right">

- **Usually there's nothing to do.** The line at the top says "All set". If something is wrong it says what, and one button fixes it: missing games, doubles, moved games and covers.
- **Games and apps** have a list each. What you add in the Xbox app shows up here too.
- **Edit** next to each game opens its covers. Pick one and it's changed.
- **Square art from more places:** SteamGridDB, plus the Xbox, PlayStation and Nintendo stores and IGN. It works without a SteamGridDB key too.
- **Your own image** from a link or a file.
- **Covers that stay:** the ones you picked are put back if the Xbox app resets them, and newly installed games get a cover by themselves.
- **Press a game** to go back to its original cover, or to rename or remove one you added.

<img src="docs/covers.png" alt="Choosing a cover for Dying Light" width="330">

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

1. **Download** the zip from the [latest release](https://github.com/ykyritsis/steamgriddb-xbox/releases/latest): **x64** for most PCs and the ROG Ally, **ARM64** for Snapdragon.
2. **Unzip it** and double-click **`Install.cmd`**. Windows asks once to trust the project's certificate, and the installer asks which extras you want.
3. **Turn on Xbox Library Manager** on the Windows page the installer opens (*File system*), so it can see the Xbox app's covers.
4. **Open Game Bar** (**Win+G** or the Xbox button) and pick **Xbox Library Manager** from the widget menu. Its guide does the rest.

**Updates** appear at the top of the widget: press **Update** and open it again.

Something not working? Press the **gear** at the top and pick **Report a problem**.

<details>
<summary>Install with one PowerShell command instead</summary>

This runs [install.ps1](install.ps1), which downloads the right zip, checks it and installs it:

```powershell
irm https://raw.githubusercontent.com/ykyritsis/steamgriddb-xbox/master/install.ps1 | iex
```

</details>

## Uninstall

- **Only undo the changes:** press the **gear**, then **Undo everything**. The widget stays, and its repairs stay off until you press Fix.
- **Remove it all:** double-click **`Uninstall.cmd`** from the zip. It undoes the changes, removes the widget and its settings, and can remove the certificate too.

Uninstalling from Windows' Settings works as well, but leaves the covers and other changes in place. Press **Undo everything** first.

**What stays:** games you added to the Xbox app, games you removed, the Xbox app's setting to connect EA at startup if you let Fix turn it on, and Lossless Scaling's settings.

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

## More about safety

- **Missing games:** the widget writes the game details of Steam and the game list of Ubisoft Connect in the form the Xbox app reads. With regular Steam it adds the program of EA games you have on Steam to Steam's own details file, and marks the normal start option of games the Xbox app gets wrong. For some EA games it makes an empty folder in the game's folder. A small background part starts with Windows to keep this right. You can turn it off in Windows' Settings > Apps > Startup.
- **Anti-cheat:** OptiScaler works by placing files that the game loads, so the widget never installs it where it finds anti-cheat. Detection covers the common systems but can't promise to know every one, so don't use OptiScaler in competitive online games. Borderless and Lossless Scaling stay outside the game.
- **File system access:** Game Bar widgets run in a sandbox. Without this permission the widget can't see the Xbox app's covers or your games.
- **Antivirus warnings:** a single scanner may flag the helper program, because it ends tasks and edits game files.
- **The certificate** is the project's own, so Windows asks you to trust it once. The installer refuses packages signed by anyone else.

[SECURITY.md](SECURITY.md) says how to check a download and how to report a security problem.

## Known limits

- The Xbox app shows a new cover after it restarts. **Show in Xbox app** does that for you.
- The built-in launcher tiles (Steam, Battle.net, EA app and so on) are part of the Xbox app and can't be changed.
- Games of other launchers (Epic, GOG, Amazon Games, Heroic, Irori, and Battle.net games the Xbox app misses) are experimental and off by default. The Xbox app can't show these games by itself, so with the switch in Settings on, Fix adds them as games of your own.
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
