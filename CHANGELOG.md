# Changelog

## 2.6.21

**More launchers for Games of other launchers,** the experimental switch in Settings. Thanks to Dragonk for testing 2.6.20 on a real device and for the code.

**New**
- **Epic's new launcher** (the preview): its games are found. It no longer keeps the records the widget read, so it now reads the new ones, with the old ones as a fallback.
- **Irori:** its Epic, GOG, Amazon Games and itch.io games can be added. They start through Irori.
- **Battle.net games the Xbox app can't see,** such as World of Warcraft: Forever. Battle.net leaves some games out of the list it keeps for the Xbox app. The widget reads Battle.net's own record and Fix offers to add the missing ones. They start with the game's launcher, which opens Battle.net.

**Changed**
- **Report a problem** says how many games the widget finds for each launcher, so a launcher it can't read shows.
- The switch in Settings is now called **Games of other launchers.**

## 2.6.20

**Easier to trust, and easier to undo.**

**New**
- **Undo everything,** in Settings: original covers come back, the files of Steam, Ubisoft Connect and EA go back to how they were, and OptiScaler is removed from your games. Games you added to the Xbox app stay. Repairs then stay off until you press Fix.
- **Uninstall.cmd** in the download does the same, removes the widget and can remove its certificate.
- **Fix says what it changes** before the first time, and asks.
- **More contrast,** in Settings. It is on by itself when Windows uses a contrast theme.
- **Proof of where a release was built,** and checksums. The installer checks its download and only accepts packages signed by this project. See [SECURITY.md](SECURITY.md).

**Experimental**
- **Epic, GOG, Amazon Games and Heroic:** the Xbox app can't show games from these launchers by itself. Turn on "Epic, GOG, Amazon and Heroic games" in Settings, and Fix offers to add the installed ones as games of your own, with a cover. Epic, Amazon and Heroic games start through their launcher, GOG games with their own program. It is off by default and has only been tested with made-up launcher data so far, so please report what doesn't work. Epic's new launcher preview is only supported if it keeps the same install records as the current one.

**Changed**
- **OptiHelper and Task Manager are optional.** The installer asks if you want them, and you can turn them on or off under Tabs in Settings. If you already have the widget, nothing changes.
- **Better names for screen readers** on the buttons that only show an icon.

**Fixed**
- **Steam games that only have start options for beta branches,** such as STAR WARS Zero Company, show in the Xbox app. The Xbox app picked an option for testers, whose program isn't there, and left the game out.
- **Battle.net games** are also read from the list Battle.net keeps itself, so a game Windows doesn't list is found, and new games have a name.
- **Report a problem** includes what the widget did for Steam.
- **"1 missing" after you removed a game yourself:** a game you take out of the Xbox app no longer counts as missing. When the Xbox app did drop games, Fix asks before it puts them back.

## 2.6.19

**Games missing from the Xbox app? This version brings them back.** The Xbox app can show your Steam, Ubisoft, EA and Battle.net games by itself, but launcher updates broke that. The widget repairs what the Xbox app reads, so they show up as real games of their launcher instead of copies.

- **One Fix button** finds missing games, removes doubles and fills in covers.
- **A simpler Library,** with games and apps apart and an Edit button you can reach with a controller.
- **Gone:** adding games from the widget. Add them in the Xbox app, and the widget picks them up.

The details:

**New**
- **Steam games show by themselves again:** newer Steam versions (first seen in the Steam beta) keep their game details in a new format and remove the file the Xbox app reads. The widget makes that file from Steam's own data and puts it back each time Steam removes it.
- **EA games you have on Steam, such as EA SPORTS FC 27, show as Steam games:** Steam starts these through a link to the EA app, and the Xbox app leaves out a game it finds no program for. The widget now looks the program up in the game's own folder. The game still starts through Steam. This works with the Steam beta and with regular Steam. On regular Steam the widget adds the program to Steam's own file, only for these games, and changes nothing else in it.
- **Ubisoft Connect games show by themselves again:** Ubisoft Connect moved its game list to a file the Xbox app can't read. The widget writes the small list the Xbox app looks for. It only contains what is installed on your PC, and the files Ubisoft Connect uses are not changed. A new game shows within seconds after its download, without restarting the Xbox app. A download that is not finished, or was cancelled, is left out.
- **EA games the Xbox app leaves out:** it looks for a game's program at the top of the game's folder and skips games that keep it further down, such as Syndicate. Fix adds an empty folder with the program's name there, which is all the Xbox app checks for. No game files are changed. Windows may ask for permission once.
- **EA games that come and go:** if EA is connected to the Xbox app but not set to connect at startup, its games only appear after you open one of them. Fix can now turn that on for you.
- A small background part starts with Windows to do this. On regular Steam it ends at once unless you have such an EA game installed. You can turn it off in Windows' Settings > Apps > Startup.

**Changed**
- **The Library tab is one list, with Games and Apps apart.** LT and RT change between them. The line at the top says what is wrong, and the Fix button only shows when there is something to fix. Games with a problem come first.
- **An Edit button next to each game and app:** it opens the covers at once, and the name for the ones you added. On a controller, press right to reach it: it turns green.
- **Games you have twice** are found by themselves, also when only the name is the same. They are at the top of the list, marked Double. Press Fix: the launcher's own entry stays, with the cover you chose, and the copy goes. It asks first when only the name says they are the same.
- **Fix is one press:** it brings back missing games, finds games that moved, removes doubles, finds missing covers and restarts the Xbox app, one after the other. It asks before it removes a game that is not installed any more.
- **Press a game** to change its cover, restore the original one, change its name or remove it.
- **B closes the covers.**
- **Show in Xbox app** appears after you change a cover. Check again, Find better covers and Restart the Xbox app are under the line at the top.
- **Gone:** adding games from the widget, the filter and sort menu, the More menu, Remove several, Check covers and Undo last cover change. Add games and apps in the Xbox app: the widget picks them up by itself. What you added before stays.

**Fixed**
- **Call of Duty: Black Ops II listed although only Zombies is installed:** Zombies shares files with the campaign, and Steam then marks the campaign as installed too. The widget took it for a game and could add it. It now tells the two apart, for every game that shares files like this. A campaign that was added this way says "Not installed", and Fix offers to remove it.
- **The cover of your first EA, Ubisoft or Battle.net game did not show in the Xbox app:** the widget saved it under the name older Xbox apps read. A cover saved that way is put right by itself.
- **A removed game came back in the Xbox app for half a minute, without its cover:** it showed the tiles saved before. The game is now taken out of those too.
- **Games called "Unknown":** the widget now takes the name the Xbox app shows when no site knows one.
- "Ubisoft Connect Services" was listed as a game.
- "Not in the Xbox app" was not shown for games when the Xbox app had not changed its own list for a while.

## 2.6.8

**New**
- **One Fix my library for everything:** it checks the whole library and lists what is wrong in one dialog: games the Xbox app removed by itself, Steam games it doesn't show, games that are in it twice, games that are not installed any more, and games without a cover. Tick what to fix and press Fix. When something is wrong, a line above your games says so, with a Fix button.
- **Knows what the Xbox app really shows:** the widget now reads what the Xbox app puts on screen, not just the lists it was given. A game it doesn't show says "Not in the Xbox app".
- **Steam games the Xbox app says were uninstalled:** a Steam update moved a file the Xbox app reads, so after a restart the Xbox app shows no Steam games and says each was uninstalled. They are still installed. Fix my library adds them back as games of your own that start through Steam. Refresh Xbox app warns you before a restart would do this.
- **Games the Xbox app removed by itself** come back with Fix my library exactly as they were, cover and play time included. A game whose files are gone is left out, because the Xbox app would only remove it again.

**Fixed**
- **Covers that showed in the widget but not in the Xbox app:** after an Xbox app update reset the covers, putting them back only changed the widget. Games you added now keep their cover in a file of the widget's own, which the Xbox app does not make again, and Steam games get the cover under both names Xbox app versions use.
- **Covers lost after an Xbox app update:** when the update gave an added game its own icon, the widget took that as a picture you chose and forgot your cover. It now puts your cover back. A real picture you pick in the Xbox app is still kept.
- **Re-apply my covers** now reaches the Xbox app for games you added, not only the widget.
- A cover changed while the Xbox app is open no longer closes it. It shows in the widget at once, and in the Xbox app when you press Refresh Xbox app or after you close it.

**Changed**
- Smaller top of every tab, so a handheld like the ROG Ally shows more games: the games and Xbox app card is one short row, and the tabs are lower.
- Sorting moved into the filter menu, so the search box gets the whole width.
- Every tab uses the same, narrower margins.

## 2.6.5

**New**
- **Show each game once:** when a Steam game you added was found by the Xbox app as well, it is there twice. The Library tab says so and removes the second copy for you, and your cover stays. Nothing is uninstalled. When the Xbox app only shows the one you added, the widget lists only that one too.
- **Uninstalled games are marked:** their cover is dimmed and the row says "Not installed". Remove them all at once with the button above the list. Games that are updating, or on a drive that is unplugged, are not marked.
- **Real covers for added Steam games:** when no site has one, the widget uses the cover from your Steam library, then the icon of the game itself. Games that had the Steam icon get a better cover by themselves.
- **End stream works in every situation:** while a stream is starting or reconnecting, when its window hangs, and after it failed. If the PC does not answer, it is ended as soon as it does.
- A stop button next to the games ends whatever is open on the PC, also when it was started elsewhere.

**Changed**
- The Streaming tab shows your games the moment it opens, and you can press Play straight away. The list updates quietly, and a new game shows up without waiting for all the pictures.
- Removing games no longer restarts the Xbox app while it is open. They go from the widget right away, and from the Xbox app when you press Refresh Xbox app or after you close it.
- Choosing a cover is faster: every site is asked at the same time, covers show up as they arrive, and opening the same game again is instant.
- The Library tab keeps only the covers of the rows on screen in memory, and none while you use another tab or play.
- Add games no longer ticks Steam games right after the Xbox app was reset: it finds those itself a few minutes later.

**Fixed**
- **Refresh Xbox app** now really restarts it. The new Xbox app can keep running in the background after it is closed, and then went on showing the old covers.
- When SteamGridDB gives no covers because the key is missing or refused, or because it is busy or down, the widget says so. Before, it looked as if the game had none.
- Updating or shutting down took longer than needed, because Windows could not ask the widget's helper to close.
- When a stream could not start, the PC had already opened it and kept its own screen off, with no way to end it from the widget. What was just opened is now closed again, and what was open before stays on the tab with End stream.
- A stream that fails because the picture cannot get through says so, and what to check on the PC: a mobile hotspot, VPN or firewall.
- Leaving the Streaming tab while it read the games could leave a hidden Moonlight running, which used battery. That cannot happen any more, and ones left behind are ended.

## 2.5.2

**Changed**
- **End stream** now really ends it: the game closes and the PC takes its own screen back. Before, it only closed the window here, and the PC stayed waiting with its screen off.
- **Disconnect** is new, for what End stream used to do: everything stays open on the PC while you change settings, and **Reconnect** goes back with the new ones. It replaces Quit game, which End stream now does.
- Works with the Xbox app that was rewritten in Rust (preview 2702): it is restarted after a change to the library, so new games and covers show up.

**Fixed**
- A stream you left shows as paused on the Streaming tab, with a Vibeshine PC too.
- Turning the stats on or off during a stream gave an error.
- On a PC that runs two streaming programs, the tab could jump from one to the other in the middle of things and leave the first one holding the PC's screen. Both are listed now, and it stays with the one you use.

## 2.5

**New**
- **Controllers tab:** which controllers are connected (Xbox, PlayStation, Nintendo, 8BitDo, GameSir and more, with a real photo of it, or one you choose yourself), how, how full their battery is and which player they are. Vibrate one to see which it is, and change the player order without reconnecting. Games use the new order the next time they start.
- **Settings tab**, behind the gear at the top: hide the tabs you do not use and put the rest in your own order. The first one is the one the widget opens with. The setup guide, what's new and reporting a problem moved here, and so did the library's settings.
- **Automatic bitrate** for streaming, by Moonlight's own rule: it goes with the resolution and frame rate, also when you change them in the widget.

**Changed**
- **Less memory, quicker to open.** Covers are unpacked once instead of on every open, and RecompLauncher's large catalogue is read in small pieces, and only when it changed.
- **Lighter while open.** The Task Manager and Streaming tabs only redraw what changed.
- **Sleeps while nobody looks.** With the widget closed, OptiHelper's helper went from about 3% of a processor core to almost nothing and hands its memory back. It stops by itself when no game needs it.

**Fixed**
- A SteamGridDB key saved while the library was still loading was only used after a refresh.
- Installing an update started OptiHelper's helper later on for people who never opened that tab.
- The Streaming tab's helper now stops before an update is installed, like the others.
- A settings file damaged by a power cut no longer keeps the Streaming tab or OptiHelper from starting.
- Two buttons pressed in the same moment both count.
- **Browse** in Add games failed when it was pressed while the library was still loading.
- A closed widget kept watching the Xbox app's library, which caused errors after it was opened again.
- Ending the widget itself from its own Task Manager is no longer possible.
- A photo chosen for a controller whose name is not in Latin letters is no longer shared with every other such controller.

## 2.4

**New**
- **Streaming tab:** play the games of your gaming PC on this device, with [Moonlight](https://moonlight-stream.org/) here and Sunshine, Vibeshine or Apollo on the PC. Nothing else has to be installed on either side.
  - **In the Xbox app:** add a streamed game, or the PC's desktop, with its cover and a small cloud on it. Pressing it starts the stream.
  - **Always clear what is going on:** whether Moonlight is found, whether the PC is on, and which game is streaming. A sleeping PC can be woken from here.
  - **Picture settings:** resolution, frame rate, bitrate, HDR, VRR and the stats overlay. Stats can be switched while you play.
  - **End stream** keeps the game open on the PC. **Quit game** asks the PC to close it and waits for the answer, which can take a few minutes while a game is still loading.

**Changed**
- **One look for every tab.** Each opens with a card that shows how things are. Rows, tiles, fields and colours are the same everywhere, and results show in one bar that leaves by itself.
- The d-pad and arrow keys reach everything. Before, lists could take the focus and only scroll.

## 2.3

**New**
- **Covers come back by themselves.** The widget keeps its own copy of every cover you chose and puts it back when the Xbox app resets it. Newly installed games without a cover get one. There is a switch for this in the Library settings.
- **Undo after a crash.** When a game closes soon after an OptiHelper change, one button puts the settings that worked back, or takes OptiScaler out if it never worked there.
- **Repair after a game update.** OptiHelper notices when an update removed or replaced OptiScaler's files, and puts them back with your settings.
- **Opens where you need it:** on OptiHelper while a game is running, otherwise on Library.
- **Setup guide** for the first time: file access, an optional SteamGridDB key, and your covers. You can open it again from the **?** at the top.
- **Filters** for the Library: no cover, covers you chose, Xbox app covers, added by you, has OptiScaler.
- **Button hints** at the bottom when you use a controller.
- **Report a problem** under the **?** puts the logs in one file for a GitHub report. Your SteamGridDB key and Windows user name are left out.
- **What's new** after an update.

**Fixed**
- The anti-cheat check is made again right before OptiScaler goes into a game. Before, an answer up to ten minutes old could be used.
- Removing OptiScaler no longer leaves `fakenvapi.ini` behind.

## 2.2 – one widget, new name

SteamGridDB (Community) is now **Xbox Library Manager**. The widget, OptiHelper and the task manager were three separate widgets. On a handheld that meant three things to pin and update, so they are now three tabs with one look.

**New**
- **OptiHelper tab:** OptiScaler, Lossless Scaling and borderless for the game being played, also for games you added yourself.
  - Anti-lag methods (Anti-Lag 2, XeLL, LatencyFlex) and a frame generation multiplier.
  - The stats overlay names the anti-lag method in use and can show its timing.
  - Every setting says whether it is active or waits for a restart of the game. Before, you had to guess.
- **Add games tab:** finds installed games the Xbox app doesn't list, because some never show up there by themselves. This only worked for Steam before. Now it covers Epic, EA, Ubisoft Connect, Battle.net, RecompLauncher and folders of DRM-free games too, and added games can be edited, or repaired when an update moves them.
- **Task Manager tab:** CPU, GPU, RAM and VRAM use with graphs, and a way to end tasks or change their priority.
- **Remove several** added games at once, whichever launcher they came from.

**Changed**
- Games you already have are never offered again. They are listed under *Already in your library*.
- The update offer shows on every tab, is checked every few hours, and keeps working if this repository is ever renamed.
- The installer removes the separate OptiHelper and Task Manager widgets after taking over OptiHelper's games and settings, and restarts Game Bar so its menu shows the new name.

## 1.7.28

- The installer no longer uses patterns that antivirus programs mistake for malware.

## 1.7.16 – 1.7.27

- Review and undo for *Fix my library*, list filter and sort, controller shortcuts.
- Nintendo eShop covers, and names for EA app games from their installer data.
- *Refresh Xbox app* button, instead of restarting the app after every change.
- Fixed crashes when opening the widget.

## 1.7.13 – 1.7.15

- Built-in updater.
- Support for the Xbox app's new `_v2` cover names, moving over covers you had already chosen.
- Newly installed Steam games show up before the Xbox app lists them.
- Artwork for Battle.net games.

## 1.6 – 1.7.9

- *Add missing Steam games* puts Steam games the Xbox app doesn't list in its library.
- Covers and icons for custom games and the Xbox app's Apps tab, built from the program's own icon when no site has one.
- Your own image from a link or a file.
- Covers are written in one step and never smaller than 512 px, so the Xbox app can't pick up half a file.
- Changes to the custom library go through a helper while the Xbox app is closed, because it would save over them otherwise.

## First changes after the fork

- **Games no longer vanish from the list.** One unreadable entry or locked image used to drop every remaining game of that store ([upstream #7](https://github.com/lirrik/steamgriddb-xbox/issues/7)).
- **Covers stick.** Images were saved under a `.png` name whatever they were, and the Xbox app could overwrite them. They are now converted, cropped square and protected.
- The widget no longer keeps cover files open, which blocked the Xbox app from updating them.
- Square covers from the Xbox Store, PlayStation Store and IGN.
- A settings page for the API key, and a list that loads without one.
- Epic games match again, rate limits are retried, and lookups are cached.
- Releases with a one-click installer.
