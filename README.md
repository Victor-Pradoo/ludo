# Ludo

A couch game launcher for Windows, built to be used with a controller, in the spirit of Steam Big Picture but styled your own way. Ludo waits quietly in the background: press the **Xbox** button or the **PS** button (DualSense, DualSense Edge, DualShock 4) and it pops up on top of everything, even over a running game.

Put any file in it and play: executables, shortcuts, Steam/Epic links, ROMs, batch files or a whole game folder. Ludo identifies the game from its own files and fetches cover art, a background and a logo automatically.

> The user interface is in Brazilian Portuguese. A Portuguese version of this guide is in [LEIA-ME.md](LEIA-ME.md).

## Features

- **Any file is a game**: `.exe`, `.lnk`, `.url`, ROMs, `.bat`/`.cmd` or a game folder. Drag and drop onto the window, use the menu, or drop files in a watched library folder.
- **Find games on your PC**: scan folders or whole drives for installed games (Steam, GOG, Epic, Xbox app, Unity, Unreal and more), add them in one go, and optionally keep watching for new ones.
- **Automatic identification** from the game's own files (store manifests, shortcut names, ROM headers, executable metadata).
- **Automatic artwork** from Steam and SteamGridDB, plus the executable's icon and a dominant color. Games without art get a generated cover.
- **Association screen** to review how a game was identified, pick the right match, choose each image, and set which program opens it.
- **Opens with the Xbox / PS button**, even when Ludo is hidden or a game is in the foreground. Press it again to go back to the game.
- **Close games from the controller**: hold a button combo to close games that have no "Quit to desktop" option (many ports, for example).
- **Starts with Windows**, hidden in the notification area.
- **Play time tracking**, recent games, favorites.
- **Your own look**: four themes, an accent color that follows the selected game's cover, and a `custom.css` file that overrides everything.

## Installation

1. Download **`Ludo-Setup-<version>.exe`** from the [latest release](https://github.com/Victor-Pradoo/ludo/releases/latest).
2. Run it. It installs for your user only, so no administrator rights are needed, and .NET is included, so there is nothing else to download.
3. Keep **"Iniciar o Ludo com o Windows"** (start Ludo with Windows) checked if you want Ludo to wait in the background and open with the Xbox or PS button.

Windows may show **"Windows protected your PC"**, because the installer is not code-signed. Click **More info**, then **Run anyway**.

**Update**: run the newer installer over the old one. Your games and settings are kept.

**Uninstall**: Windows **Settings > Apps > Installed apps > Ludo > Uninstall**. The uninstaller removes the program, its shortcuts and the start-with-Windows entry, then asks whether to also delete your Ludo library (game list, downloaded artwork and settings in `%APPDATA%\Ludo`). Your games and the `Documents\Ludo\Biblioteca` folder are never deleted.

### Requirements

- Windows 10 (version 1809 or later) or Windows 11, x64
- [Microsoft Edge WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/), already included in Windows 11 and in up-to-date Windows 10. The installer warns you if it is missing.

### Recommended: stop the Xbox button from opening the Game Bar

By default Windows opens the Xbox Game Bar when you press the Xbox button, so it would appear together with Ludo. In Ludo, go to **Configurações > Controle e sistema** (Settings > Controller and system) and turn on **"Botão Xbox não abre a Game Bar"** (Xbox button does not open the Game Bar).

## Building from source

You need the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0).

```powershell
git clone https://github.com/Victor-Pradoo/ludo.git
cd ludo
dotnet build -c Release
dotnet run
```

To install your own build without the installer (framework-dependent, so it needs the .NET 10 Desktop Runtime), run:

```powershell
powershell -ExecutionPolicy Bypass -File .\instalar.ps1 -IniciarComWindows
```

It builds Ludo, copies it to `%LOCALAPPDATA%\Programs\Ludo`, creates a Start menu shortcut and, with `-IniciarComWindows`, registers Ludo to start with Windows.

### Building the installer

The installer is made with [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`winget install JRSoftware.InnoSetup`):

```powershell
powershell -ExecutionPolicy Bypass -File .\installer\build.ps1
```

This publishes a self-contained build and writes `installer\out\Ludo-Setup-<version>.exe`. The version comes from `<Version>` in `Ludo.csproj`.

### Publishing a release

Pushing a version tag makes the [Release workflow](.github/workflows/release.yml) build the installer on GitHub Actions and attach it to a new GitHub release:

```powershell
git tag v1.1.0
git push origin v1.1.0
```

Set the `LUDO_DATA` environment variable to a folder to keep a separate library, settings and WebView2 profile while testing.

## Adding games

Any file works: `.exe`, `.lnk` shortcuts, Steam/Epic `.url` shortcuts, ROMs, `.bat`, or a whole game folder.

- **Drag** files onto the Ludo window, or
- use **Menu > Adicionar arquivos / Adicionar pasta de jogo** (Add files / Add game folder), or
- **put them in a library folder**. The default is `Documents\Ludo\Biblioteca`, and you can add more. Ludo watches these folders: anything added shows up, anything removed disappears.

A shortcut to an `.exe` is enough; the game does not need to be in the library folder. Give the shortcut a clear name (for example `Ocarina of Time.lnk`), because the name is used to find the artwork when the game has no store files.

### Finding games on your PC

The quickest way to fill the shelf: **Menu > Procurar jogos no PC** (Find games on this PC). It is also the main button when the shelf is empty, and it is available in Settings.

1. Choose where to look. Ludo suggests the Steam libraries and common game folders it finds, and lists each drive. **Scanning a whole drive can take several minutes**, so pick only the places where your games are concentrated when you can.
2. Ludo goes through the folders and recognizes games by the files they carry: Steam, GOG, Epic and Xbox app installs, games made with Unity, Unreal Engine, Godot, GameMaker, Ren'Py or RPG Maker, console ports with `.otr`/`.o2r` data, and games that use the Steam, GOG Galaxy or Epic online services. It does not look inside a folder it already recognized as a game, and it skips system folders.
3. Review the list. Recognized games come checked. Programs that only *might* be games (they ship libraries games use, such as SDL; often emulators) are listed separately and unchecked.
4. **Adicionar** (Add) creates a shortcut for each checked game in the library folder, and Ludo identifies it and fetches its artwork like any other game.

Games you uncheck are not suggested again (Settings > **Voltar a sugerir jogos recusados** undoes this). Games already on the shelf, including ones you removed, are never added twice.

**Automatic scanning**: keep **"Procurar jogos novos nesses lugares sozinho"** (Look for new games in these places on my own) turned on, and Ludo checks the same places every few hours in the background, never while a game is running. New games show up on the shelf by themselves, with a notification. Only recognized games are added automatically, never the "might be a game" ones. You can turn this off in **Settings > Procurar jogos**.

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
| `Library/GameScanner.cs` | Finds installed games in folders and drives, and creates their shortcuts |
| `Library/GameRunner.cs` | Launches games, follows their processes (including games started through a launcher), closes them and counts play time |
| `SystemIntegration.cs` | Start with Windows, Game Bar setting, power options |
| `web/` | The interface |
