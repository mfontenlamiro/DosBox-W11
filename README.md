# DOSBox W11

A Windows 11 game launcher for DOS games, in the spirit of Steam: add your game files once, then
launch everything from a modern library with box art. No DOS prompt, no `mount c`, no `cd`.

DOSBox W11 runs the games with [DOSBox Staging](https://www.dosbox-staging.org/), the actively
maintained successor of the original DOSBox, and adds a Fluent / Mica Windows 11 interface around it.
DOSBox-X and classic DOSBox 0.74 also work as alternative engines.

## Features

**Library**
- Steam-style library with a sidebar list, a cover grid, "Recently played", favourites, search, filters
  and sorting.
- A game page for each game with a hero banner, a big PLAY / INSTALL button, play time, last played,
  screenshots, notes and details.
- Play-time tracking, launch count and a "Now playing" bar with *Show game* and *Stop* buttons.
- Right-click any game (in the grid, the side list or "Recently played") to play or install it, open
  its game folder or installation files folder, change settings, mark it as a favourite, identify it,
  create a desktop shortcut or remove it. Removing keeps the files on disk unless you tick "Also delete
  the game's files from disk" (sent to the Recycle Bin); folders and images other games use are never deleted.
- The game list on the left can be made wider or narrower by dragging its edge (double-click the edge to
  reset); the width is remembered.
- **Delete games** (below the game list on the left)
  shows tick boxes next to every game in the list. Tick games (search and the filter help, "All" ticks the
  games shown), then click **Delete N games**. Deleting their files is again opt-in and asked once more
  with the list of paths.
- Custom cover and banner art, and desktop shortcuts that launch a game directly (`DOSBoxW11.exe --play <id>`).

**Adding games** (Add folder of games, Add folder, Add game, or drag and drop onto the window)
- Folders of games: choose a folder such as `D:\Games` and every game in it is found and added
  at once (game folders, category sub-folders, ZIP and 7z archives, CD images and floppy sets). Before anything is
  added, a list shows every game found, its recognised name and what will happen to it: **Ready to
  play**, **Needs installing** or **Can't be added**. Untick games you don't want. A spinning indicator
  at the top of the window shows what the launcher is doing, with a button to stop.
- Names as game collections write them are understood: `Captive (1990)(Mindscape Inc)` is added as
  **Captive**, 1990, published by Mindscape Inc, and looked up by that name (extra tags such as
  `(Rev)`, `(Disk 1 of 2)` or `[cr]`, versions like `v1.9` and `Bard's Tale, The` are handled too).
  The year in the name helps pick the right game (`Cadaver (1990)` rather than `Cadaver: The Payoff`).
  Games added by earlier versions with such names are cleaned up and looked up again.
- Game folders: the launcher finds the main program, the sound setup program and the installer
  automatically. It ranks candidates and recognises launcher `.bat` files, so you can override its choice.
- `.zip` and `.7z` archives: extracted into your games folder. A game that needs installing keeps its
  installer files in `Installers\<game>` inside the games folder while it installs; once the game is
  installed they are deleted (the archive itself is untouched). A game that keeps reading its CD while
  playing (a small install from a big CD) keeps the CD's files in a `CD` folder inside its own folder. 7z archives with any of the usual
  compression methods (LZMA, LZMA2, BCJ/BCJ2, PPMd, BZip2, Deflate) work; password-protected ones
  must be extracted with 7-Zip first.
- CD images (`.iso`, `.cue/.bin`, GOG `.ins/.gog`): read without mounting them, to find the installer.
- Floppy images (`.img`, `.ima`, `.vfd`): multi-disk sets (`Disk 1`, `Disk 2`, …) are grouped together.
- GOG.com DOS games: their `goggame-*.info` and `dosbox*.conf` files are imported, including mounts
  and settings.

**Repository** (browse a game collection before adding anything)
- Choose a folder in **Settings → Library → Repository folder** (or on the Repository tab). Every game
  in it is shown in the **REPOSITORY** tab with its cover art, recognised name, year, genre, developer
  and description, without being added to your library or changed in any way.
- Badges show what each game is: **Ready to play**, **Needs installing**, **In library**, **Windows
  game** or **Can't be added**. Search, and filter by those, or by games not recognised.
- Games you already have are marked **INSTALLED** (or **IN LIBRARY** while they still need installing):
  the copy you added, even after it was extracted or installed, and other copies of the same game (same
  game database entry, or same title and year). Adding a game you already have asks first, so it is not
  installed twice.
- Versions of the same game (`A-Train (1992)(Maxis)`, `A-Train (1992)(Maxis)(Rev)`…) share one cover
  marked "N versions"; its details list every version with its own Add / Install button.
- Click a game to see its details. **Add to library** (or **Add and install**) opens the usual Add game
  window, where the game can also be copied into your games folder; the cover art and description
  already downloaded go with it.
- Right-click a game → **Delete from repository folder** sends its files (the folder or archive, a CD
  image with its data files, or every disk of a floppy set) to the Recycle Bin, after asking. Games with
  several versions let you delete one version or all of them. Library games that play from those files
  are named in the question.
- What was found is remembered in a `Repository` folder next to `DOSBoxW11.exe` (`repository.json` and
  the downloaded artwork), so the tab opens instantly. When the launcher starts it checks the folder
  in the background for new or changed games; **Refresh** does the same on demand.
- The grid only creates the rows on screen and decodes covers in the background, so it scrolls
  smoothly through thousands of games.
- Covers, screenshots and descriptions are looked for in several free sources, best first: the
  libretro-thumbnails collection, the LaunchBox Games Database, Wikipedia, Steam and GOG. The
  LaunchBox database is downloaded once (and every 3 months); only its DOS games are kept, in a small
  file. When no box art exists anywhere, a title screen or a screenshot is used as the cover; games
  found nowhere keep a coloured placeholder.

**Install or play**
- Games that need no install are ready to play at once.
- Games that need installing get a guided install: the CD or floppy is mounted, the installer starts,
  and you install to `C:`. Afterwards the launcher finds the installed game and asks you to confirm
  the program to run. The CD image stays mounted for games that need it to play.
- **Automatic install (experimental):** the launcher can install games by itself, one at a time, in
  the background. Each installer runs in a minimised DOSBox Staging window that presses Enter (with
  the `AUTOTYPE` command) to accept the suggested choices; a watchdog closes installers that stop
  making progress. Afterwards the installed game is detected. DOS installers are interactive, so
  this does not work for every game.
- Games that still need installing carry an orange **NEEDS INSTALL** badge (wrench icon); games
  whose automatic install failed are marked **MANUAL INSTALL**, and their page says why.
- **GOG.com offline installers** (`setup_*.exe`) are Windows programs that hold a DOS game with its own
  DOSBox setup. They run on Windows, silently, into the games folder (Windows may ask for permission),
  and the installed game is then played with GOG's own DOSBox settings. GOG installers for games
  released after 1997 that are not in the DOS game database are treated as Windows games.
- Windows games (whose programs are Windows executables) are recognised and marked **WINDOWS GAME**:
  DOSBox runs DOS games only.
- Release dates in folder names ("Doom (December 10, 1993)") are removed from titles and used as the year. The home page shows how many are
  left, with buttons to list them or install them automatically.
- DOSBox exits when the game exits, so you go straight from the library to the game and back.

**Multi-monitor control** (built for multi-monitor setups)
- Choose which monitor games run on (default: the primary monitor).
- The game window is held on that monitor: if Windows or the game moves it, it is moved back.
- Optionally confine the mouse cursor to the game monitor while the game has focus.
- Optionally minimise the launcher while you play.

**Image enhancement** (DOSBox Staging 0.83)
- Adaptive CRT shaders (`crt-auto`, arcade, sharp) plus sharp, nearest, bilinear, Catmull-Rom,
  xBR and AdvMAME scaling.
- Aspect-ratio correction, integer scaling, viewport options and CRT colour profiles.
- De-dithering and de-interlacing for FMV games.
- Brightness, contrast, gamma and saturation adjustments, and VSync.

**Compatibility and sound**
- Per-game emulation profiles: machine type (S3, ET4000, VGA, EGA, CGA, Tandy, Hercules…),
  memory, CPU speed (auto, max, or fixed cycles with era presets), CPU core and type, and
  3dfx Voodoo emulation.
- Sound Blaster (up to SB16), Gravis Ultrasound and PC speaker. MIDI through Windows, Roland MT-32
  (point it at your ROMs) or FluidSynth (point it at a SoundFont).
- Per-game start-up commands, a fully custom autoexec, and raw DOSBox config overrides for edge cases.
- A DOS prompt for any game, if you ever need one.

**STAR WARS: Dark Forces in 4K** (experimental)
- For Dark Forces (any game whose folder holds `DARK.GOB`), the game page has a *4K with The Force
  Engine* card. Turn it on and the game plays with [The Force Engine](https://theforceengine.github.io/)
  instead of DOSBox: the same game and gameplay, rendered natively at 3840×2160, widescreen, true colour.
- The launcher downloads The Force Engine from its official GitHub releases the first time it is
  needed, into its own folder (portable: its settings and saves stay there), points it at the game
  folder and starts Dark Forces directly. 4K settings are written the first time; after that, changes
  you make in The Force Engine's menus are kept.
- **Install HD pack…** copies a pack made with [`tools/darkforces-hd`](tools/darkforces-hd/README.md)
  (AI-upscaled textures and sprites, built from your own copy of the game) into the game folder.
  The pack's mod, with per-level colour fixes, is loaded automatically.

**Other**
- One-click download and update of DOSBox Staging from its official GitHub releases.
- Dark, light or system theme.
- Portable mode: put an empty `portable.txt` next to `DOSBoxW11.exe` and all data is kept in a
  `Data` folder beside it. Otherwise data lives in `%LOCALAPPDATA%\DOSBoxW11`.

## Getting it

### Build on GitHub (optional)

Nothing is built on GitHub automatically. To build there, open the **Actions** tab, choose **Build**,
then **Run workflow**. When it finishes, download the `DOSBoxW11-win-x64` artifact from the run. It
contains `DOSBoxW11.exe` (self-contained, no .NET install needed) with DOSBox Staging bundled in
`engine\staging`. Running the workflow on a `v*` tag also publishes a release.

### Build it yourself (Windows)

1. Install the .NET 8 SDK (once). Newer SDKs (9, 10) work too:

   ```bat
   winget install Microsoft.DotNet.SDK.8
   ```

2. Get the source: `git clone`, or on GitHub choose **Code → Download ZIP** and extract it.
3. Double-click **`build.cmd`** in the source folder, or run it from a command prompt:

   ```bat
   build.cmd
   ```

The result is **`publish\DOSBoxW11\DOSBoxW11.exe`**, with DOSBox Staging in `publish\DOSBoxW11\engine`,
plus `publish\DOSBoxW11.zip`. Copy the `DOSBoxW11` folder anywhere you like and run the exe.

`build.cmd` runs the tests, publishes a self-contained single-file exe (no .NET needed to *run* it),
downloads DOSBox Staging next to it and zips the result. It is the same command the GitHub Actions
build runs when you start it. Options are passed through to `scripts\build.ps1`: `build.cmd -NoEngine` skips the engine
download, and `build.cmd -FrameworkDependent` makes a smaller exe that needs the .NET 8 desktop runtime.

For development:

```powershell
dotnet build DosBoxW11.sln
dotnet test tests\DosBoxW11.Core.Tests
dotnet run --project src\DosBoxW11.App
```

## Using it

1. On first start, if no DOSBox is found, click **Download DOSBox Staging** on the banner, or pick
   an existing `dosbox.exe` in **Settings**.
2. Click **Add folder** or **Add game**, or drop folders, ZIP or 7z archives, ISOs or floppy images onto the window.
3. Check the detected title, program and cover, and choose **Ready to play** or **Needs installing**.
   You can also copy the game into your games folder.
4. Press **PLAY** or **INSTALL**.

While a game is running (these are DOSBox Staging keys):

| Key | Action |
| --- | --- |
| `Alt+Enter` | Toggle fullscreen |
| `Ctrl+F10` | Release or capture the mouse |
| `Ctrl+F5` | Take a screenshot (shown on the game page) |
| `Ctrl+F1` | Key mapper |
| `Ctrl+F9` | Close DOSBox |
| `Alt+Pause` | Pause |

## Project layout

```
src/DosBoxW11.Core     Engine-independent logic (net8.0, cross-platform, unit tested)
  Detection/           Executable ranking, ISO9660/FAT12 readers, GOG/dosbox.conf import, game import
  Engine/              Config builder (Staging / DOSBox-X / classic), launch plans, engine detection,
                       The Force Engine (Dark Forces data, settings.ini, HD pack install)
  Library/             JSON library and settings storage, data paths, portable mode
  Models/, Util/       Game and settings models, option catalogue, DOS path and INI helpers
src/DosBoxW11.App      WPF app (WPF-UI Fluent controls): views, dialogs, launcher, monitor guard
tests/                 xUnit tests for the core
scripts/               build.ps1, fetch-engine.ps1
tools/darkforces-hd/   Python tools that build the Dark Forces HD pack from your own copy of the game
```

## How it works

For each launch, the app writes a dedicated config (`Data\configs\<game-id>.conf`). It then starts the
engine with that config only (`--noprimaryconf --nolocalconf --conf …` for Staging), so your other
DOSBox settings are never touched. The generated `[autoexec]` mounts the game folder as `C:`
and any CD (`D:`) or floppy (`A:`) images, runs the start-up commands, changes to the program's folder,
starts the program and exits DOSBox when it ends. If a folder name is not a valid 8.3 DOS name,
`C:` is mounted directly at the program's folder.

SDL lists the Windows primary monitor first, so the selected monitor is passed to DOSBox as its
`display`. A small window guard in the launcher then watches the game's windows and keeps them, and
optionally the cursor, on that monitor.

## Licence and credits

DOSBox W11 is a launcher. It contains no emulator code and starts the emulator as a separate program.

- [DOSBox Staging](https://github.com/dosbox-staging/dosbox-staging) is licensed under the GNU GPL v2.0
  or later. Build packages bundle it unmodified, in `engine\staging`, with its own licence files.
- [The Force Engine](https://github.com/luciusDXL/TheForceEngine) by Lucius DXL is licensed under the
  GNU GPL v2.0. It is not bundled: the launcher downloads it unmodified, on request, from its releases.
- [DOSBox](https://www.dosbox.com/) by the DOSBox Team, and [DOSBox-X](https://dosbox-x.com/).
- [WPF-UI](https://github.com/lepoco/wpfui) (MIT) for the Fluent controls.
- [SharpCompress](https://github.com/adamhathcock/sharpcompress) (MIT) to read 7z archives.
- Game artwork and details: [libretro-thumbnails](https://github.com/libretro-thumbnails/DOS),
  the [LaunchBox Games Database](https://gamesdb.launchbox-app.com/), Wikipedia and Wikidata, and the
  Steam and GOG store pages. Images are shown for your own library only.

You must own the games you add. The launcher does not download games.
