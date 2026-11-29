# xvoid Launcher

A small Windows launcher for this fork of VIctory. It sets the engine up, checks that the PC can hold it, prepares the
game's shaders ahead of time, starts the game with settings that suit the PC, and shows what the engine is doing while it
runs. It replaces the PowerShell scripts in `scripts\` for people who do not want a terminal.

**It contains no game files and does not download any.** You need your own copy of the game.

## What it does

| Page | |
|---|---|
| **Setup** (first run) | What this is, the game's folder, a check of the PC, the engine, a preset. |
| **Play** | The **Auto / NVIDIA / AMD** engine toggle, and Play. While it runs: frames per second (and, with frame generation, the rate it shows), ms per frame, draws per frame (read from the engine's title bar and log), the engine's memory, and how much Windows commit is left. When a run ends it says why, if it can tell. A new NVIDIA engine build is played once for about 20 seconds and started again by itself (its first start stays slow whatever you do; the second is normal). |
| **Prepare** | For the engine in use: downloads NVIDIA's DLSS and frame generation files (`victory get-dlss`, about 70 MB; NVIDIA engine only), translates every shader ahead of time (`victory shaders`), then builds the pipelines earlier runs drew with (`victory warm --used`), with progress. Either can be stopped and carries on later. |
| **Engine** | The engine toggle again. Checks the project's GitHub releases for the engine you picked, downloads its build and verifies its SHA-256 before unpacking. Both engines can be installed. Or point it at a build of your own. |
| **Settings** | The engine, preset (Auto, Safe, Low memory), console model, list-thread count, texture budget, ray tracing, the ambient stand-in, for the NVIDIA engine resolution, DLSS mode, frame generation and the warm-up, and the PC check with its repairs. The exact command and environment Play runs are shown, so nothing is hidden. |
| **Logs** | The live log with a filter, the folder of past logs, and a report file (paths shortened) for bug reports. |

### The checks and their repairs

Both repairs are offered, never applied on their own.

- **Paging file.** A run on a 32 GB PC with no paging file ended at about 24 GB used (`memory allocation of 1048576 bytes
  failed`); the engine used 40-46 GB on the PC it was tuned on. The fix sets one fixed 64 GB paging file on the drive with
  the most room, keeping 15 GB free. Windows asks for administrator rights for that one step, and a restart is needed.
- **GPU choice.** On a laptop with an integrated and a dedicated GPU, Windows decides per program which one the engine
  gets. The fix sets "high performance" for the engine's executable (per user, no administrator rights).

### The two engines

| | NVIDIA | AMD |
|---|---|---|
| Release file | `victory-engine-nvidia-win-x64.zip` | `victory-engine-amd-win-x64.zip` |
| Switches Play sets | the table in the engine's own `victory play` (`apps/victory/src/play.rs`), plus the launcher's choices | the 7900 XTX fork's set (`scripts/play.ps1`) |
| Texture levels made on demand | never, except in the Low memory preset | on cards under 12 GB |
| Ambient light stand-in | on (the engine's default), can be turned off | off, can be turned on |
| DLSS, frame generation | yes: needs the files from Prepare; DLSS from DLAA to ultra performance; frame generation is RTX 40 series and newer, off by default, with 2x, 3x, 4x and 6x to pick (a number starts the game with it on, and F1 in the game then changes it, or turns it off, without a restart; "ready" costs frame rate). More than 2x is an RTX 50 card's, or the **MFG Unlocker** switch's: dashdogy's mod, which the engine fetches (about 5 MB, checked against its author's hashes) and loads at every start with frame generation on; NVIDIA does not support it, it loads before the game's graphics exist so switching it needs a restart, and the game's log says if the card gave fewer frames than asked. It adds shown frames, not render speed: a low frame rate before it stays choppy | no |
| Mouse and keyboard | yes (Settings, Keys; the file is `bindings.ini` in the launcher's folder, F1 in the game edits it too) | no |
| Cache | `cache\nvidia` | `cache\amd` |

The "Threads that translate draw calls" choice in Settings is Auto (a third of the logical processors, 2 to 8), 2 to 10, or 12. 12 also
sets `VICTORY_UNDER_THREADS=8` and `VICTORY_LAND_THREADS=6`, the engine's own script's choice for 16 or more logical processors (measured
upstream on an RTX 4070 SUPER: heavy scenes 22 to 29 % faster). Which is best on a laptop is not known; compare the median in the log's
`frame times:` lines between runs.

Engine builds live in `engines\nvidia\<tag>` and `engines\amd\<tag>`; the saves are shared. Translated shaders and built pipelines are remembered against the engine program itself (a hash of `victory.exe`), not its tag, so a rebuild of the same code under a new tag does not ask for them again; a program that changed does. An older launcher's one cache
is moved to `cache\nvidia`, the engine it was made for, and its engine builds are downloaded again.

### Keys (mouse and keyboard)

Settings, Keys lists every button the engine turns a key into, each with two key boxes: click a box, press the key or mouse button
you want (Esc cancels, a second click on the waiting box is the left mouse button, a right-click on a box clears it). Changes are
written to `bindings.ini` at once and apply at the next start; the page reads the file again whenever it is shown, because the
game's own F1 menu (KEY BINDINGS) edits the same file. Two buttons on one key are flagged. Esc and F1 can't be picked there (Esc
cancels the box, F1 is the engine's menu); Esc is already the pause button, and any other key can be typed into the file.

The engine presses a controller's buttons, so what a key does is the game's: GTA VI has two control schemes (the game's Settings,
Control Scheme), and the Keys card has a preset for each so the labels and the keys agree.

| | Default | Classic |
|---|---|---|
| Run | Shift (a click of the left stick, tap again to sprint) | Shift (A) |
| Jump / climb | Space (A) | Space (X) |
| Crouch | C (B) | C (a click of the left stick; Ctrl too) |
| Melee | E (X) | R (B) |

**Shooting on foot, driving in a car.** The game puts shooting and accelerating on the same trigger (RT, the left mouse button) and
aiming and braking on the other (LT, the right one), and the engine only sees a controller, so it cannot tell which you mean. The
file has a second layer for it: `Drive.RT = W` and `Drive.LT = S` (the Keys card's "In a vehicle" group) take the place of the keys of
RT and LT while you are in a vehicle, so the mouse shoots and aims only on foot and W and S accelerate and brake. A button with no
`Drive.` line keeps its on-foot keys. The engine knows you are in a vehicle from the mod menu: the ScriptHook VI trainer already works
that out every frame (the "[vehicle]" on its status line), and the installer adds `xvoid_drive.hpp`, which sets `XVOID_DRIVING` to 1
or 0 in the game's process when that changes. Build and install ScriptHook VI again to get it; the Mods card says so for an older
install. Without it, or if it is wrong, `DriveToggle = <key>` in the file (the Keys card's last row; no key until you give it one)
flips the state by hand until the mod menu's own answer changes. The log says `Driving keys on` or `off` and why.

Up to v0.1.14 the file was the Classic layout while the game starts on Default, which is why Shift jumped. A file that still has the
old layout, untouched, is moved to the Default one when the page or Play first sees it (the old one is kept as `bindings.ini.old`);
a file with any key changed is never touched, and "Reset keys" puts a preset back (the mouse sensitivity is kept). The keys have not
been tried in the game from this machine.

### Full screen

Settings, Full screen (on by default, NVIDIA engine) sets the engine's `VICTORY_FULLSCREEN=1`: a borderless window the size of the
primary screen with the picture kept in proportion (16:9 fills a 1080p or 1440p monitor, other shapes get black bars; "stretch" in
the extra environment fills regardless). The picture itself is still drawn at the Series X size (2560x1440) and scaled by Windows;
the Low memory preset's Series S profile draws at 1920x1080, which a 1080p monitor shows one to one.

### Mods: ScriptHook VI

Settings, Mods turns on [ScriptHook VI](https://github.com/modpapi/scripthook-vi), a script hook and trainer for story mode
that runs on this build of the game under a VIctory-based engine (its own trainer spawns story characters, pedestrians,
weapons, god mode, teleport, time and weather; it marks what is confirmed in the game and what is experimental). Its code has
no licence, so nothing of it ships here. "Build and install" writes `Install-ScriptHookVI.ps1` (embedded in the launcher) and runs
it in a console: it fetches the author's repository at one pinned commit, changes the menu key to F8 and the colours to Vice
City's in that local copy only (both optional), builds it with CMake and Visual Studio's C++ tools, and installs it into the
game folder's `shvi` folder with the full native table. The switch then makes Play set `VICTORY_LOAD_DLLS` for the engine
(the NVIDIA engine only; the AMD one is a pinned upstream commit without the loader). Off by default.

The installer also adds Xvoid's own rows to that local copy of the trainer, on the Weapons page under "Fun": **explosive
bullets**, **fire bullets**, **explosive punches** and **fire punches**, with the explosion type for each, a blast strength and
an aim distance (`Mods/xvoid_fun.inc`, written beside the script and pulled in by one `#include` line and one menu group).
GTA VI's native table has none of the three natives GTA V trainers use for this (`SET_EXPLOSIVE_AMMO_THIS_FRAME`,
`SET_FIRE_AMMO_THIS_FRAME`, `SET_EXPLOSIVE_MELEE_THIS_FRAME`) and none that says where a bullet landed, so the rows do it by
hand: an explosion (`ADD_EXPLOSION`) at the ped or vehicle on the camera's line, else at a bullet impact found by stepping along
that line, else `Aim distance` metres out; for punches, at the melee target or the nearest ped when a melee move starts. "Fire" is
the same with another explosion type (3, a molotov in GTA V; the numbers are GTA V's and unchecked for GTA VI, so they can be
changed in the menu). Every shot or punch is logged to `shvi.log` as `trainer: fun ...` with how the spot was found. Untested in
the game as of this writing; blasts hurt the player too, so Invincible or a lower strength helps.

It also adds the **LEONIDA-X menu** (`Mods/xvoid_leonida.inc`), the first entry of the in-game menu (F8, or F4 if that is the
menu key chosen in Settings). It is the trainer's own menu with a curated front page and new rows, not a different mod:
Player (heal, god mode, bulletproof / fireproof / explosion-proof, no fall damage, no ragdoll, infinite ammo and stamina, fast
run, a no-clip that flies where the camera looks: W/S/A/D, Space up, C or Ctrl down, Shift faster), Character (Play as Jason or
Lucia, or anyone you saved with "Save the person nearest me", and "Back to yourself"; real outfits are the natives
`_GET_PERSCHAR_OUTFIT` / `_SET_PERSCHAR_OUTFIT`, which the menu learns while you play), Vehicle (spawn from a list that fills with
every vehicle you pass and that you can search by typing, repair & clean, flip, boost, invincible, engine, power, launch
yourself), Weapons, World (waypoint, time presets, freeze time, weather, slow motion, clear area, No NPCs) and Hotkeys: F5 spawn
vehicle, F6 give every weapon, F7 clear wanted, F4 never wanted (F8 when the menu is on F4), F9 god mode, F10 spawn a companion,
F11 place a prop, F12 entity inspector (written to `shvi.log`). Rows whose natives or arguments are guesses (the proofs, no-clip,
Play as, outfits, companion, No NPCs) need "Allow experimental rows" on the LEONIDA-X page.

What it does **not** have, because this build's native table has no name for it: locking the relationship level or the criminal
profile, skipping missions / checkpoints / cutscenes, and anything for clothes (take off, a list of pieces, "Remember as
clothing"). Vehicle names are not available either (the game gives a model key, not a name), so the list shows the key unless you
write `Name  0xKEY` lines in `shvi\trainer_models.txt`. Saved people, learned characters and outfits are kept in
`shvi\xvoid_leonida.txt`. The installer adds all of it or none of it (every line it changes must still be in the author's file).
The logic was checked against the trainer's own fake host on a build machine (141 checks, the include compiled with g++); none of
it has been run in the game yet.

### What it assumes about the GPU

The shader cache is keyed by the host GPU's wave size and view limit. The launcher learns both from the engine's own log
on the first run (`host wave lanes min=.. max=..`, `host view heaps hold .. views`) and uses them for Prepare. Before the
first run it falls back to the numbers an NVIDIA card reported, and says so; for any other GPU it asks you to run the game
once first.

## Build

Needs the .NET 8 SDK. From the repository root:

```powershell
launcher\build.ps1                     # launcher\dist\xvoid-launcher.exe, self-contained (about 60 MB)
launcher\build.ps1 -FrameworkDependent # about 1 MB, needs the .NET 8 Desktop Runtime
dotnet test launcher\XvoidLauncher.sln # the logic tests; they run on any OS
```

The launcher never runs as administrator. Its data lives in `%LOCALAPPDATA%\xvoid-launcher` (settings, engine builds,
the shader and pipeline cache, logs, reports).

## Releasing

Pushing a tag (`v0.1.0`), or publishing a release for a new tag on the Releases page, runs `.github/workflows/release.yml`:
it builds both engines (release builds: this tree for NVIDIA, the commit `belobug-base` holds for AMD) and the launcher,
runs the tests, and attaches these to the release (creating a pre-release if there is none yet; nothing is published unless all
six are there):

- `victory-engine-nvidia-win-x64.zip` and `.sha256`, `victory-engine-amd-win-x64.zip` and `.sha256` (the launcher refuses an
  engine with no checksum),
- `xvoid-launcher.exe` and `xvoid-launcher.exe.sha256`.

## Layout

```
launcher/
  src/Xvoid.Launcher.Core/   settings, system checks, launch plans, log parser, engine download, process handling (no UI)
  src/Xvoid.Launcher/        the WPF app: theme, pages, view models
  tests/                     xUnit tests for the Core library
```

The Core library has no UI dependency, so what decides behaviour (the environment each preset builds, how the log is
read, how an archive is unpacked, what the checks say) is tested without a window.

## Status

The Core library is covered by tests, including log lines copied from a real run. **The windows have been compiled but not
yet looked at on a Windows desktop by the author of this change**, and the release workflow has not run: the first tag
will show whether it does. Expect rough edges in layout.
