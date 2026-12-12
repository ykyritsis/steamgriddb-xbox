# Changelog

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
