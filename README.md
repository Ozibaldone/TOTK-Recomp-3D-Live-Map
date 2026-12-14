# TOTK Recomp 3D Live Map

**English** · [Français](README.fr.md)

A live 3D map of *Tears of the Kingdom* for the PC port (the "recomp"), in your browser, with the game's three
layers: Surface, Sky and Depths. It shows the terrain, buildings, trees, water, caves, the game's map markers
(shrines, towers, Koroks, quest givers…) and the dragons on their routes. While the game is running, it follows Link
live and shows your progress.

**This repository contains code only.** No game data is included: the map is built on your machine, from **your own
game files**.

## Requirements

- Windows 10 or 11, 64-bit, and a recent browser (WebGL 2).
- **The PC port of the game, version 1.4.3** (the `totk.exe` whose installer produces `romfs\romfs.bin` and
  `romfs\index.json`). This is the only supported format: Switch dumps are not read directly.
- About 5 GB of free disk space.

## Install the map

1. Download **`TotkRecomp3DLiveMap-win-Setup.exe`** from the repository's [Releases](../../releases/latest) and run it. It
   installs the map in your user folder, without administrator rights, and adds a shortcut to the desktop and the
   Start menu. Windows may warn that the program is not signed (SmartScreen): click "More info", then "Run anyway".
2. On first launch, the map asks you to pick `totk.exe`, then builds its data from your game files, with a progress
   bar (5 to 15 minutes, 4.5 GB). It then opens in its own window; from then on it opens straight away.
3. The map keeps running in the background, with an icon in the notification area (near the clock). Click the icon
   to reopen the map; right-click it to open the map in your browser instead, or to **Quit**, which stops the map.

If a step fails, the window says why and keeps the full log (`work\fabrication.log`); "Retry" resumes where it
stopped.

**App window or browser**: the app window is the "app mode" of your Chromium browser (Chrome, Edge, Brave or
Vivaldi if it is your default browser, otherwise Edge), so it has the same speed and the same map settings as a tab.
"Open in the browser" in the icon's menu opens a normal tab, and "On launch: in the browser" makes that the default.
Starting the program again while it is running reopens the map.

**Updates**: when a new version is published, the icon says so and its menu offers to install it. Your data and
settings are kept.

**Where the files are**: everything is in `%LocalAppData%\TotkRecomp3DLiveMap\` — the program in `current\`, the data in
`donnees\`, the settings in `local.ini`. To put the data on another drive, add `donnees=D:\some\folder` to `local.ini`.
Uninstalling the map (Windows Settings, Apps) deletes that whole folder, data included. Nothing is ever written to the
game folder.

## From source

For those who want to read, change or build the code. The C# compiler of .NET Framework 4, which ships with Windows,
is enough; you also need `libzstd.dll` (64-bit, 1.5.x), provided by [Git for Windows](https://git-scm.com/download/win)
or copied into `tools\`.

1. **Put the repository** in the game folder, next to `romfs\` and `totk.exe` (for example
   `…\Tears of the Kingdom\carte-3d\`). If you put it elsewhere, create a `local.ini` file at its root with the line:
   ```
   jeu=D:\Games\Tears of the Kingdom
   ```
   (or set the `TOTK_JEU` environment variable).
2. **Build the tools**: `tools\construire.cmd` (it also builds `serveur.exe` and the launcher `Carte 3D.exe`).
3. **Build the data**: `fabriquer.cmd` (5 to 15 minutes, 4.5 GB in `site\data\`), or `Carte 3D.exe`. The list and order
   of the steps are in `tools\etapes.txt`; a finished step is not redone. For the game's texts in another language:
   `fabriquer.cmd site\data EUde` (see "Languages"). The
   script stops at the first error, with its message.
4. **Open the map**: `Carte 3D.exe` (it stays in the notification area, as described above), or
   `Lancer la carte 3D.cmd`, which starts the small local server in a window to keep open and opens
   `http://localhost:8137/` in your browser.

**Building the installer**: `tools\installateur.cmd 0.9.0 "Author"` produces `Setup.exe` and the update files in
`work\installateur\Releases\`, with [Velopack](https://velopack.io). This needs the .NET SDK and the `vpk` tool
(`dotnet tool install -g vpk`). The installer contains no game data.

## Languages

- **The map** is in English or French: it follows your browser's language, and "Language" in the display panel
  changes it.
- **The launcher and the tools** follow Windows (French on a French Windows, English otherwise); `interface=en` or
  `interface=fr` in `local.ini` forces one.
- **The texts taken from the game** (place, character and quest names) are in the language the data was built with:
  `EUfr` on a French Windows, `USen` otherwise. To choose another one, add for example `langue=EUde` to `local.ini`
  before building the data (codes: `USen`, `EUen`, `EUfr`, `EUde`, `EUes`, `EUit`, `JPja`…), then "Rebuild the data".

## With the game running

Start the game, then click **"Follow Link"** in the map. The server **reads** the memory of `totk.exe`:
Link's position, the entities around him, the progress flags (shrines completed, Koroks found…). Without the game,
progress is read from the most recent save (`profile\save`).

The memory addresses used are valid **for this port and game version 1.4.3 only**. With another version, live
tracking and live progress are not shown; the rest of the map works.

### Writing to the game (off by default)

The map can also **write** to the game: place or remove stamps and pins, and teleport Link to a shrine or tower that
is already unlocked. This is off by default, and the map then does not offer these actions. To turn it on, add to
`local.ini`:

```
ecritures=oui
```

These writes change the memory of the running game and, when the game is closed, your save file (a copy is kept in
`work\sauvegardes\` before each change). Use them at your own risk, preferably after backing up your saves.

## Limits

- Windows only; a single game format (PC port 1.4.3).
- The interface exists in English and French only (see "Languages" below).
- The finest terrain detail level and the detailed models are heavy: a decent graphics card helps.

## Contents

| Item | Role |
|---|---|
| `site/` | the map (WebGL 2, no library); `site/data/` is built by `fabriquer.cmd` |
| `tools/*.cs` | extraction tools and local server, in C#; `tools/construire.cmd` builds them |
| `Carte 3D.exe` (`tools/lanceur.cs`) | the launcher: game folder, data build with progress, opening the map |
| `tools/etapes.txt`, `tools/etapes.cs` | the list of build steps and the engine shared by the launcher and `fabriquer.cmd` |
| `fabriquer.cmd` | the same build, from the command line |
| `tools/installateur.cmd`, `tools/velopack/` | builds the installer (Setup.exe and update files) |
| `tools/paquet.cmd` | builds a plain zip of the map (no game data) |
| `Lancer la carte 3D.cmd` | starts the server and opens the map |

The code and its comments are written in French.

## Credits and license

- Idea, direction and in-game testing: **Ozibaldone**.
- Code written with **Claude** (Anthropic), in Claude Code.
- Installer and updates: [Velopack](https://velopack.io). Decompression: [Zstandard](https://github.com/facebook/zstd)
  (`libzstd`, BSD license, shipped in the installer with its license).

Code under the MIT license, see [LICENSE](LICENSE). It covers the code of this repository only.

Unofficial fan project, not affiliated with Nintendo. No game file is distributed: use your own copy.
