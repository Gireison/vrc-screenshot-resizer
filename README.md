# VRC Screenshot Resizer

A small Windows tray app that automatically makes a smaller copy of every VRChat screenshot.
Take your photos in 4K or 8K, and get a 1080p version that's ready to share a few seconds later.
Your originals are never changed.

> **This app is vibecoded.** The idea and direction come from a human, the code was written by an AI. [More about that](#how-this-was-made)

![Picking a picture to copy, sorted by newest](docs/images/clipboard.png)

## Features

- **Automatic:** watches your VRChat photo folder, including the monthly subfolders
- **Resolutions:** 480p, 720p, 1080p, 1440p, 2160p (4K) or a custom size
- **Portrait and landscape** are both handled correctly, and the resolution in the filename is updated
- **PNG or JPG** output; PNG keeps embedded text such as the world name
- **Copy to clipboard:** pick a picture from a thumbnail view and paste it anywhere
- **Catches up:** resizes pictures taken while the app was closed, and redoes originals you rotated or edited later
- **Recreate:** resized copies you delete stay deleted, but the app can make them again from the originals
- **Gentle:** runs at low priority so VRChat comes first
- **Private:** works entirely on your PC and doesn't connect to the internet
- **Five languages:** English, German, Spanish, Italian and Japanese. The app follows your Windows language, uses English for all others, and lets you switch in the settings

## Getting started

1. Put `VRCScreenshotResizer.exe` in a folder you can write to, for example in your Documents.
2. Start it. The setup wizard finds your VRChat folder and asks where the resized pictures should go.
3. That's it. Look for the green camera icon in the taskbar, possibly behind the **^** arrow.

There is nothing to install. The app needs Windows 10 or 11 and uses the .NET Framework that comes with Windows.

The exe isn't signed, so Windows may show a warning the first time you start it.
If you'd rather not trust a download, you can [build it yourself](#building).

| 1. Screenshot folder | 2. Target folder and size | 3. Which pictures |
|---|---|---|
| ![Setup wizard: screenshot folder](docs/images/setup-1.png) | ![Setup wizard: target folder, resolution and format](docs/images/setup-2.png) | ![Setup wizard: which pictures to resize](docs/images/setup-3.png) |

## Using it

Right-click the camera icon to reach everything. Double-click it to pick a picture and copy it to the clipboard.

![Tray menu](docs/images/tray-menu.png)

The icon is **green** when active, **gray** when paused and **red** when something is wrong.

### Settings

![Settings window](docs/images/settings.png)

Pictures that are already smaller than the chosen resolution are copied at their original size, never enlarged.

Deleting an original does **not** delete its resized copy. If you want both gone, delete the copy yourself.

### Recreating deleted copies

Deleted a resized copy and want it back? The app lists every original whose copy is missing and resizes the ones you pick again.

This is **not a backup**: the app stores no extra copies of your pictures, so it only works while the original still exists.

![Recreating deleted copies](docs/images/recreate.png)

## Files

| File | Purpose |
|---|---|
| `VRCScreenshotResizer.ini` | Your settings, next to the exe |
| `VRCScreenshotResizer.log` | Log file, next to the exe; can be turned off |
| `%LOCALAPPDATA%\VRCScreenshotResizer\history.txt` | Remembers which pictures were already resized |

To remove the app, turn off **Start with Windows** in the settings, exit it, and delete these files and the exe.

## Building

Run `build.cmd`. It uses the C# compiler that comes with Windows, so you don't need Visual Studio.

## Adding a language

The English texts are in the code. Each translation has its own file, such as `src/Lang.de.cs`. To add a language:

1. Copy `src/Lang.de.cs`, for example to `src/Lang.fr.cs`, translate the right-hand texts and rename the table.
2. Add the language's code, name and table to the lists in `src/Lang.cs`.

The translations were written by an AI and have not been checked by native speakers. Corrections are welcome.

## How this was made

This project is openly vibecoded:

- **Idea, direction and feedback:** gireison
- **Development:** Claude, the AI model by Anthropic, using Claude Code. It wrote the code and this README.

The features were tested with automated runs on generated pictures while they were being built. There is no permanent test suite,
and the code has not had a full review by a human developer. If something doesn't work, please open an issue.

## License

[MIT](LICENSE)

---

This is an unofficial fan project and is not affiliated with or endorsed by VRChat Inc.
The VRChat pictures in the screenshots were taken by gireison.
