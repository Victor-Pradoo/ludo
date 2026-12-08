# Ludo

A couch game launcher for Windows, built to be used with a controller, in the spirit of Steam Big Picture but styled your own way. Ludo waits quietly in the background: press the **Xbox** button or the **PS** button (DualSense, DualSense Edge, DualShock 4) and it pops up on top of everything, even over a running game.

Put any file in it and play: executables, shortcuts, Steam/Epic links, ROMs, batch files or a whole game folder. Ludo identifies the game from its own files and fetches cover art, a background and a logo automatically.

> The user interface is in Brazilian Portuguese. A Portuguese version of this guide is in [LEIA-ME.md](LEIA-ME.md).

## Features

- **Any file is a game**: `.exe`, `.lnk`, `.url`, ROMs, `.bat`/`.cmd` or a game folder. Drag and drop onto the window, use the menu, or drop files in a watched library folder.
- **Automatic identification** from the game's own files (store manifests, shortcut names, ROM headers, executable metadata).
- **Automatic artwork** from Steam and SteamGridDB, plus the executable's icon and a dominant color. Games without art get a generated cover.
- **Association screen** to review how a game was identified, pick the right match, choose each image, and set which program opens it.
- **Opens with the Xbox / PS button**, even when Ludo is hidden or a game is in the foreground. Press it again to go back to the game.
- **Close games from the controller**: hold a button combo to close games that have no "Quit to desktop" option (many ports, for example).
- **Starts with Windows**, hidden in the notification area.
- **Play time tracking**, recent games, favorites.
- **Your own look**: four themes, an accent color that follows the selected game's cover, and a `custom.css` file that overrides everything.

## Requirements

- Windows 10 or 11 (x64)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build
- [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (already included in Windows 11)

## Installation

Clone the repository and run the install script from the project folder:

```powershell
git clone https://github.com/Victor-Pradoo/ludo.git
cd ludo
powershell -ExecutionPolicy Bypass -File .\instalar.ps1 -IniciarComWindows
```

The script:

1. Closes Ludo if it is running.
2. Builds a Release version and copies it to `%LOCALAPPDATA%\Programs\Ludo`.
3. Creates a **Ludo** shortcut in the Start menu.
4. With `-IniciarComWindows` ("start with Windows"), registers Ludo to start hidden when you sign in. You can also turn this on or off later in **Settings**.
5. Starts Ludo.

To update, pull the latest changes and run the same command again. Your library and settings are kept.

To uninstall, quit Ludo from its tray icon, then delete `%LOCALAPPDATA%\Programs\Ludo`, the Start menu shortcut, the `Ludo` value under `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, and, if you want to remove your data too, `%APPDATA%\Ludo`.

### Recommended: stop the Xbox button from opening the Game Bar

By default Windows opens the Xbox Game Bar when you press the Xbox button, so it would appear together with Ludo. In Ludo, go to **Configurações > Controle e sistema** (Settings > Controller and system) and turn on **"Botão Xbox não abre a Game Bar"** (Xbox button does not open the Game Bar).

## Building from source

```powershell
dotnet build -c Release
dotnet run
```

Set the `LUDO_DATA` environment variable to a folder to keep a separate library, settings and WebView2 profile while testing.

## Adding games

Any file works: `.exe`, `.lnk` shortcuts, Steam/Epic `.url` shortcuts, ROMs, `.bat`, or a whole game folder.

- **Drag** files onto the Ludo window, or
- use **Menu > Adicionar arquivos / Adicionar pasta de jogo** (Add files / Add game folder), or
- **put them in a library folder**. The default is `Documents\Ludo\Biblioteca`, and you can add more. Ludo watches these folders: anything added shows up, anything removed disappears.

A shortcut to an `.exe` is enough; the game does not need to be in the library folder. Give the shortcut a clear name (for example `Ocarina of Time.lnk`), because the name is used to find the artwork when the game has no store files.

## Identification and artwork

When a file is added, Ludo works out which game it is by looking at the game's own files, in this order:

1. Steam library manifests (`steamapps\appmanifest_*.acf`), `steam_appid.txt`, GOG data (`goggame-*.info`) and Epic Games manifests
2. The shortcut name
3. The folder name, if you added the game folder
4. ROMs: the file name or, when it is something like `rom1.z64`, the title stored in the ROM header (N64, SNES, GB/GBC/GBA, DS, Mega Drive/Genesis, GameCube/Wii)
5. Executables: the file name, then the product name stored in the `.exe`, then the folder name

It then fetches artwork (vertical cover, background and logo) from Steam and SteamGridDB, and extracts the executable's icon. If no artwork is found, Ludo builds a cover from the icon and the game's color.

**Games outside Steam** (emulators, ports, indies): create a free API key at [steamgriddb.com](https://www.steamgriddb.com/profile/preferences/api) (Preferences > API) and paste it in **Configurações > Capas** (Settings > Covers). With it, `The Zelda ocarina of time.exe` becomes "The Legend of Zelda: Ocarina of Time" with a cover, background and logo.

**Your own cover**: put an image with the same name next to the file (`Zelda.exe` + `Zelda.png`). For a game folder, a `cover.jpg` or `capa.png` inside it also works.

### Association screen

With a game selected, press **Y** (Xbox), **Triangle** (PlayStation) or **I** (keyboard). There you can:

- see how the game was identified;
- search for another name and pick the right game from the list (cover, background and logo are downloaded right away);
- choose each image from the options, or use an image from your PC;
- set which program opens the game, with extra arguments.

### File associations (emulators)

In **Configurações > Associações de arquivos** (Settings > File associations), tell Ludo which program opens each file extension. For example, `.z64 .n64 .v64` open with `Project64.exe` and the arguments `"{file}"`. For RetroArch: `-L "C:\RetroArch\cores\mupen64plus_next_libretro.dll" "{file}"`.

Available placeholders: `{file}` (full path), `{dir}` (its folder) and `{name}` (file name without extension).

## Controls

| Action | Xbox | PlayStation | Keyboard |
|---|---|---|---|
| Open Ludo / back to the game | Xbox button | PS button | |
| Play / select | A | Cross | Enter |
| Back | B | Circle | Esc |
| Association screen | Y | Triangle | I |
| Favorite | X | Square | F |
| Menu | Menu (☰) | Options | M |
| Switch tab | LB / RB | L1 / R1 | Q / E |
| Settings | View (⧉) | Create | |
| Fullscreen | | | F11 |

Xbox controllers are read through XInput. Sony controllers are read directly over HID, by USB or Bluetooth, so they work without DS4Windows or Steam Input.

### Closing a game from the controller

For games without a quit option: **hold View + Menu** (Create + Options on PlayStation) for 1.5 seconds. Ludo first asks the game to close, which gives it a chance to save. If the game has not closed after 4 seconds, Ludo ends it and returns to the shelf.

You can change the combo in **Configurações > Fechar o jogo pelo controle** (Settings > Close the game with the controller):

- **View + Menu** (default)
- **LB + RB + View + Menu**: harder to press by accident, for games that already use View + Menu
- **Hold the Xbox / PS button**: Ludo appears when you press it and, if you keep holding, the game closes
- **Off**

The combo only closes games that Ludo launched. It never closes any other program on screen. Games started through a `steam://` link are managed by Steam, so play time and the close combo do not apply to them.

## Customization

- **Configurações > Aparência** (Settings > Appearance): four themes (Noite, Fliperama, a true-black theme for OLED TVs, and Giz, a light theme), adaptive color (the interface takes the color of the selected cover), accent color, logos and sounds.
- **Editar CSS personalizado** (Edit custom CSS) opens `%APPDATA%\Ludo\custom.css`. Anything in it overrides the theme. Press F5 to reload and F12 to inspect elements. Main variables: `--bg`, `--bg-2`, `--ink`, `--ink-2`, `--accent`, `--font-display`, `--cover-radius`, `--cover-w`.
- The whole interface lives in `web\` (HTML, CSS and JavaScript) if you want to go further.

## Where data is stored

- Library, settings, downloaded images and log: `%APPDATA%\Ludo`
- Default library folder: `Documents\Ludo\Biblioteca`
- WebView2 profile: `%LOCALAPPDATA%\Ludo\WebView2`

## How it works

Ludo is a .NET 10 Windows Forms app hosting a WebView2 interface written in plain HTML, CSS and JavaScript.

| File | What it does |
|---|---|
| `Program.cs` | Single instance; a second launch brings the running window forward |
| `MainForm.cs` | Window, tray icon, and the message bridge between the host and the web interface |
| `Input/ControllerService.cs` | Reads Xbox controllers through XInput (including the Guide button, via the undocumented `XInputGetStateEx`) and Sony controllers directly over HID, even while Ludo is in the background |
| `Library/Identifier.cs` | Game identification |
| `Library/ArtService.cs` | Steam and SteamGridDB lookups, icon extraction and dominant color |
| `Library/LibraryService.cs` | Library storage, folder scanning and watching |
| `Library/GameRunner.cs` | Launches games, follows their processes (including games started through a launcher), closes them and counts play time |
| `SystemIntegration.cs` | Start with Windows, Game Bar setting, power options |
| `web/` | The interface |
