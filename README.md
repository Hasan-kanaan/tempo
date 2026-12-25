# Tempo

A Windows app for gamers: macros, an auto clicker, game notes and timers, with an in-game overlay.

**[Download the latest version](https://github.com/Hasan-kanaan/tempo/releases/latest)** · Windows 10 or 11, 64-bit

Made by Hasan Kanaan, software engineer. **[See my portfolio](https://hasan-kanaan.vercel.app)**

![Macro editor in the dark theme: a chain of clicks, a key press and a drag](docs/macros-dark.png)

![Macro editor in the light theme](docs/macros-light.png)

| | Dark | Light |
| --- | --- | --- |
| **Boards** | ![A boss plan on a board, dark theme](docs/board-dark.png) | ![A boss plan on a board, light theme](docs/board-light.png) |
| **Notes** | ![The text editor with a table, a list and checkboxes, dark theme](docs/notes-dark.png) | ![The text editor with a table, a list and checkboxes, light theme](docs/notes-light.png) |
| **Timers** | ![A repeating timer counting down, dark theme](docs/timers-dark.png) | ![A repeating timer counting down, light theme](docs/timers-light.png) |

## Install

1. Download the `Tempo-Setup` file from the [latest release](https://github.com/Hasan-kanaan/tempo/releases/latest) and run it. It installs just for you, with no admin rights needed.
2. Tempo isn't code-signed, so Windows may warn about an unknown publisher. Click **More info**, then **Run anyway**.

Tempo tells you when a new version is out, and you update from its Settings. To remove Tempo, uninstall it from Windows settings like any other app. Your macros and notes stay in `%AppData%\Tempo` unless you delete that folder.

## Quick start

1. In **Macros**, press **+** to make a macro or an auto clicker.
2. Add steps by hand, or press **Record** and do them once. `F12` stops the recording.
3. Click the box under **Trigger**, then press the key or mouse button that should run it.
4. Choose how it works: press to toggle, hold to run, or double-press.
5. Switch to your game and use the key.

| Key | What it does |
| --- | --- |
| `Ctrl` + `Esc` | Panic: stops every macro |
| `Pause` | Turns all triggers on or off |
| `Ctrl` + `` ` `` | Makes the overlay clickable, so you can move it |

You can change these keys in Settings.

## Features

**Macros and auto clicker**
- Chains of clicks, key presses, drags, scrolls, typed text and waits (for example `LMB → 10 ms → RMB → 2 s → W`).
- Build steps by hand or record them live.
- Click at a fixed screen point, picked visually.
- Auto clicker from max speed down to 1 click per 60 s, set as clicks per second or as a delay.
- Each macro has its own trigger key: press to toggle, hold to run, or double-press.
- Repeat forever, once, or N times. Optional time limit and random timing jitter.
- Panic key stops everything. A master switch turns all triggers on or off.
- Import and export with a picker, and warnings for duplicate trigger keys.

**Notes**
- One folder per game, holding named files.
- Each file holds formatted text, screenshots and boards.
- Boards are an endless canvas: zoom with the wheel, drag blocks from anywhere, connect them with lines, group them in sections that move together, colour them, and undo. Alignment guides and a mini map help on big ones.
- The text editor has line styles, fonts, sizes, colours, highlighting, lists, checkboxes, tables, pictures, links, alignment, find, and undo. Pasted Markdown (from ChatGPT, Discord or GitHub) turns into formatted text, and typing `# `, `- `, `1. `, `> ` or `[] ` works as a shortcut.
- Link a folder to a game's process, and it lights up while you play.
- Search, plus export/import of folders with their pictures.

**Timers**
- Timers that count down once, or repeat by themselves (for example every 3 hours), stopwatches that count up with laps, and counters with a goal.
- Set the length by typing straight onto the big clock, or with presets.
- A key per timer starts or pauses it (stopwatches too), or adds to a counter, from inside a game.
- Alerts play a chime and show a Windows notification and an overlay banner.

**Overlay**
- A small bar over borderless or windowed games, with tabs for macros, timers and notes, and an optional clock.
- Panels stay open until closed. A hotkey makes the overlay clickable so you can drag pieces anywhere.
- Opacity and size sliders.

**App**
- Dark, light and match-Windows themes. Tray icon with a themed menu.
- Optional start with Windows and run as administrator. With both on, Tempo starts through a Task Scheduler logon task, so Windows doesn't ask at every sign-in. First-run tour.
- In-app updates from GitHub releases, checked against a SHA-256 published with each release.

## How it works

- Global keyboard and mouse hooks (`SetWindowsHookEx`, low level) catch trigger keys. They run on their own thread, so a busy window can't delay or lose a key press. Injected input is ignored, so macros never trigger themselves.
- Input is sent with `SendInput`. Typed text uses virtual keys, with a Unicode fallback.
- The overlay is a set of topmost layered windows marked `WS_EX_TRANSPARENT`, so clicks pass through to the game until you make it clickable.
- The text editor is built on WPF's own `RichTextBox`, so there is no browser engine running next to a game. Notes are saved as a small XML format that only allows known formatting and web links.
- Data lives in `%AppData%\Tempo` as JSON: macros and settings, notes with images, and timers. Saves are atomic, and notes keep a backup.

## Build

```
dotnet publish Tempo -c Release
```

The project publishes a single-file, self-contained win-x64 exe. The installer script is `installer/tempo.nsi` (NSIS), and `installer/release.sh 1.3.0` builds a release and prints its notes with the checksum the updater needs.

## Privacy

Tempo collects nothing. Its only network request is a once-a-day update check to the GitHub API, which can be turned off in Settings. See `installer/PRIVACY.txt`.

## Note on games

Tempo is meant for single-player and casual games. Many online games forbid macros and auto clickers, so check the rules of the game you play.
