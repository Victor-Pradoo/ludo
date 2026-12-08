using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Ludo.Library;

/// <summary>Um lugar onde procurar jogos (sugestão conhecida ou disco inteiro).</summary>
public sealed record ScanLocation(string Path, string Label, string Detail, bool Suggested, bool Drive);

/// <summary>Um jogo encontrado na varredura. Kind: "jogo" (certeza) ou "talvez".</summary>
public sealed record ScanCandidate(string Exe, string Folder, string Title, string Kind, string Reason);

public sealed record ScanProgress(int Dirs, int Found, string Current);

/// <summary>
/// Procura jogos instalados percorrendo pastas: reconhece pastas de jogo pelos arquivos que os jogos
/// costumam ter (dados de lojas, motores como Unity e Unreal, bibliotecas de jogos) e não entra
/// nas pastas de dentro de um jogo já reconhecido.
/// </summary>
public static class GameScanner
{
    // Pastas que nunca têm jogos (ou têm milhares de arquivos inúteis): não entra nelas.
    private static readonly HashSet<string> SkipDirs = new(StringComparer.OrdinalIgnoreCase)
    {
        "$recycle.bin", "system volume information", "recovery", "perflogs", "msocache", "config.msi",
        "$windows.~bt", "$windows.~ws", "$winreagent", "windowsapps", "winsxs", "appdata", "programdata",
        "node_modules", ".git", ".svn", ".vs", ".vscode", "__pycache__", ".nuget", ".gradle", ".cache",
        "common files", "windows defender", "windows defender advanced threat protection", "windows kits",
        "windows nt", "windows mail", "windows media player", "windows photo viewer", "windows portable devices",
        "windows security", "windows sidebar", "windowspowershell", "microsoft sdks", "microsoft visual studio",
        "microsoft office", "microsoft onedrive", "microsoft.net", "reference assemblies", "dotnet", "msbuild",
        "nvidia corporation", "nvidia", "intel", "amd", "realtek", "internet explorer", "modifiablewindowsapps",
        "_commonredist", "commonredist", "redist", "redistributable", "redistributables", "directx",
        "vcredist", "directxredist", "__installer", "_installer", "installers", "prerequisites",
        "shadercache", "workshop", "downloading", "temp", "tmp", "steamworks shared", "steamvr",
        "steam controller configs", "compatdata", "depotcache", "dumps", "logs", "crashdumps",
        "steamlinuxruntime", "proton", "anaconda3", "miniconda3", "python", "jdk", "jre", "go",
    };

    // Pastas de programas de lojas e afins: não são jogos (mas a busca continua dentro delas).
    private static readonly HashSet<string> LauncherExes = new(StringComparer.OrdinalIgnoreCase)
    {
        "steam.exe", "epicgameslauncher.exe", "galaxyclient.exe", "eadesktop.exe", "origin.exe", "upc.exe",
        "ubisoftconnect.exe", "battle.net.exe", "battle.net launcher.exe", "riotclientservices.exe",
        "playnite.desktopapp.exe", "playnite.fullscreenapp.exe", "ludo.exe", "launcherpatcher.exe",
        "heroiclauncher.exe", "itch.exe", "amazon games.exe", "rockstarlauncher.exe", "xboxpcapp.exe",
    };

    private static readonly string[] StrongDlls =
    {
        "steam_api.dll", "steam_api64.dll", "galaxy.dll", "galaxy64.dll", "eossdk-win64-shipping.dll",
        "eossdk-win32-shipping.dll", "unityplayer.dll", "gameassembly.dll",
    };

    private static readonly string[] MaybeDlls =
    {
        "sdl2.dll", "sdl3.dll", "sdl.dll", "fmod.dll", "fmod64.dll", "fmodex.dll", "fmodex64.dll",
        "fmodstudio.dll", "fmodstudio64.dll", "bink2w64.dll", "binkw32.dll", "binkw64.dll", "openal32.dll",
        "physx3_x64.dll", "physx_64.dll", "physxloader.dll", "d3dx9_43.dll", "d3dx9_42.dll",
        "discord_game_sdk.dll", "wwise.dll", "aksoundengine.dll", "allegro.dll",
        "glfw3.dll", "raylib.dll", "lwjgl.dll", "lwjgl64.dll", "love.dll", "nw.dll",
    };

    // ---------------- sugestões ----------------

    public static List<ScanLocation> Locations()
    {
        var list = new List<ScanLocation>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        void Add(string? path, string label, string detail)
        {
            if (string.IsNullOrWhiteSpace(path)) return;
            try { path = System.IO.Path.GetFullPath(path).TrimEnd('\\'); } catch { return; }
            if (!Directory.Exists(path) || !seen.Add(path)) return;
            list.Add(new ScanLocation(path, label, detail, true, false));
        }

        foreach (var lib in SteamLibraries()) Add(lib, "Biblioteca da Steam", lib);
        foreach (var dir in EpicFolders()) Add(dir, "Epic Games", dir);

        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        Add(Path.Combine(pf86, @"GOG Galaxy\Games"), "GOG Galaxy", Path.Combine(pf86, @"GOG Galaxy\Games"));
        Add(Path.Combine(pf, "Epic Games"), "Epic Games", Path.Combine(pf, "Epic Games"));
        Add(Path.Combine(pf86, "Ubisoft", "Ubisoft Game Launcher", "games"), "Ubisoft Connect", Path.Combine(pf86, @"Ubisoft\Ubisoft Game Launcher\games"));
        Add(Path.Combine(pf, "EA Games"), "EA app", Path.Combine(pf, "EA Games"));

        foreach (var d in Drives())
        {
            var root = d.Name;
            foreach (var n in new[] { "Games", "Jogos", "GOG Games", "Epic Games", "SteamLibrary\\steamapps\\common", "Emuladores", "Emulators", "Ports" })
                Add(Path.Combine(root, n), Path.GetFileName(n) is "common" ? "Biblioteca da Steam" : n, Path.Combine(root, n));
        }

        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        if (Directory.Exists(downloads))
            list.Add(new ScanLocation(downloads, "Downloads", downloads, false, false));

        foreach (var d in Drives())
        {
            string label = string.IsNullOrWhiteSpace(d.VolumeLabel) ? "Disco " + d.Name.TrimEnd('\\') : $"{d.VolumeLabel} ({d.Name.TrimEnd('\\')})";
            string detail = $"Disco inteiro, {Size(d.TotalSize - d.TotalFreeSpace)} usados";
            list.Add(new ScanLocation(d.Name, label, detail, false, true));
        }
        return list;
    }

    private static IEnumerable<DriveInfo> Drives() =>
        DriveInfo.GetDrives().Where(d =>
        {
            try { return d.IsReady && d.DriveType is DriveType.Fixed or DriveType.Removable; }
            catch { return false; }
        });

    private static string Size(long bytes) =>
        bytes >= 1L << 40 ? $"{bytes / (double)(1L << 40):0.0} TB" : $"{bytes / (double)(1L << 30):0} GB";

    /// <summary>Pastas steamapps\common de todas as bibliotecas da Steam.</summary>
    public static List<string> SteamLibraries()
    {
        var result = new List<string>();
        try
        {
            var steam = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string;
            if (steam == null) return result;
            steam = steam.Replace('/', '\\');
            var roots = new List<string> { steam };
            var vdf = Path.Combine(steam, @"steamapps\libraryfolders.vdf");
            if (File.Exists(vdf))
                foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s+\"([^\"]+)\""))
                    roots.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
            foreach (var r in roots.Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var common = Path.Combine(r, @"steamapps\common");
                if (Directory.Exists(common)) result.Add(common);
            }
        }
        catch (Exception ex) { Log.Error("Bibliotecas da Steam", ex); }
        return result;
    }

    private static List<string> EpicFolders()
    {
        var result = new List<string>();
        try
        {
            var manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Epic\EpicGamesLauncher\Data\Manifests");
            if (!Directory.Exists(manifests)) return result;
            foreach (var item in Directory.EnumerateFiles(manifests, "*.item"))
            {
                var m = Regex.Match(File.ReadAllText(item), "\"InstallLocation\"\\s*:\\s*\"([^\"]+)\"");
                if (!m.Success) continue;
                var parent = Path.GetDirectoryName(m.Groups[1].Value.Replace(@"\\", @"\").TrimEnd('\\'));
                if (parent != null && !result.Contains(parent, StringComparer.OrdinalIgnoreCase)) result.Add(parent);
            }
        }
        catch (Exception ex) { Log.Error("Pastas da Epic", ex); }
        return result;
    }

    // ---------------- varredura ----------------

    public static List<ScanCandidate> Scan(IEnumerable<string> roots, Action<ScanProgress>? progress, CancellationToken ct)
    {
        var found = new List<ScanCandidate>();
        var foundDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var visited = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows).TrimEnd('\\');
        var opts = new EnumerationOptions { IgnoreInaccessible = true, RecurseSubdirectories = false, AttributesToSkip = 0 };
        int dirs = 0;
        var sw = Stopwatch.StartNew();
        long lastReport = -1000;

        // Raízes mais específicas primeiro, para uma pasta escolhida dentro de um disco escolhido não contar duas vezes.
        var stack = new Stack<(string Dir, int Depth)>();
        foreach (var r in roots.Select(r => r.TrimEnd('\\')).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(r => r.Length))
            stack.Push((r.Length == 2 && r[1] == ':' ? r + "\\" : r, 0));

        while (stack.Count > 0)
        {
            if (ct.IsCancellationRequested) break; // parou: devolve o que já achou
            var (dir, depth) = stack.Pop();
            var key = dir.TrimEnd('\\');
            if (!visited.Add(key)) continue;
            if (key.Equals(windows, StringComparison.OrdinalIgnoreCase)) continue;
            dirs++;

            if (progress != null && sw.ElapsedMilliseconds - lastReport > 150)
            {
                lastReport = sw.ElapsedMilliseconds;
                progress(new ScanProgress(dirs, found.Count, dir));
            }

            var files = new List<string>();
            var subdirs = new List<DirectoryInfo>();
            try
            {
                foreach (var info in new DirectoryInfo(dir).EnumerateFileSystemInfos("*", opts))
                {
                    if (info is DirectoryInfo di) subdirs.Add(di);
                    else files.Add(info.Name.ToLowerInvariant());
                }
            }
            catch { continue; }

            var hit = Detect(dir, files, subdirs);
            if (hit != null)
            {
                string? xboxName = hit.Value.Reason.Contains("Xbox") ? XboxName(dir) : null;
                // Jogos do app Xbox abrem pelo gamelaunchhelper.exe (o executável do jogo sozinho não abre).
                var exe = xboxName != null ? Path.Combine(dir, "gamelaunchhelper.exe") : Identifier.FindMainExe(dir);
                if (exe != null && foundDirs.Add(dir))
                {
                    string title;
                    try { title = xboxName ?? Identifier.Identify(exe).Title; } catch { title = Identifier.QuickTitle(dir); }
                    found.Add(new ScanCandidate(exe, dir.TrimEnd('\\'), title, hit.Value.Kind, hit.Value.Reason));
                    if (progress != null) progress(new ScanProgress(dirs, found.Count, dir));
                    continue; // não entra nas pastas de dentro de um jogo
                }
            }

            if (depth >= 12) continue;
            for (int i = subdirs.Count - 1; i >= 0; i--)
            {
                var s = subdirs[i];
                if ((s.Attributes & FileAttributes.ReparsePoint) != 0) continue; // atalhos de pasta: evita voltas
                if ((s.Attributes & FileAttributes.System) != 0 && (s.Attributes & FileAttributes.Hidden) != 0) continue;
                if (s.Name.StartsWith('.') || s.Name.StartsWith('$')) continue;
                if (SkipDirs.Contains(s.Name)) continue;
                stack.Push((s.FullName, depth + 1));
            }
        }
        found = MergeNested(found);
        progress?.Invoke(new ScanProgress(dirs, found.Count, ""));
        return found;
    }

    /// <summary>Nome do jogo no MicrosoftGame.config (jogos do app Xbox).</summary>
    private static string? XboxName(string dir)
    {
        try
        {
            var text = File.ReadAllText(Path.Combine(dir, "MicrosoftGame.config"));
            var m = Regex.Match(text, "DefaultDisplayName=\"([^\"]+)\"");
            if (m.Success && !m.Groups[1].Value.StartsWith("ms-resource", StringComparison.OrdinalIgnoreCase))
                return System.Net.WebUtility.HtmlDecode(m.Groups[1].Value).Trim();
            // ...\XboxGames\<Nome do jogo>\Content
            var folder = Path.GetFileName(Path.GetDirectoryName(dir.TrimEnd(Sep)) ?? "");
            return folder.Length > 0 ? TextUtil.CleanTitle(folder) : null;
        }
        catch { return null; }
    }

    /// <summary>
    /// O mesmo jogo achado em várias subpastas (ex.: Jogo\steam\jogo.exe e Jogo\platform\steam\jogo.exe):
    /// fica só o de caminho mais curto. Cópias separadas do mesmo jogo, cada uma na sua pasta, continuam.
    /// </summary>
    private static List<ScanCandidate> MergeNested(List<ScanCandidate> list)
    {
        var drop = new HashSet<ScanCandidate>();
        var bestTitle = new Dictionary<ScanCandidate, string>();
        foreach (var group in list.GroupBy(c => Path.GetFileName(c.Exe), StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
        {
            var items = group.ToList();
            for (int i = 0; i < items.Count; i++)
                for (int j = i + 1; j < items.Count; j++)
                {
                    var ancestor = CommonAncestor(items[i].Folder, items[j].Folder);
                    if (ancestor == null || Path.GetPathRoot(ancestor)?.TrimEnd(Sep) == ancestor.TrimEnd(Sep)) continue;
                    // Só junta se nessa pasta em comum não houver outros jogos (senão é uma pasta de vários jogos).
                    var prefix = ancestor.TrimEnd(Sep) + Sep;
                    bool others = list.Any(c => c.Folder.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                                                && !Path.GetFileName(c.Exe).Equals(group.Key, StringComparison.OrdinalIgnoreCase));
                    if (others) continue;
                    var longer = items[i].Folder.Length >= items[j].Folder.Length ? items[i] : items[j];
                    var kept = longer == items[i] ? items[j] : items[i];
                    drop.Add(longer);
                    // Fica o nome mais completo entre as cópias (ex.: "Phantom Blade Zero" em vez de "Pbz").
                    var t = bestTitle.GetValueOrDefault(kept, kept.Title);
                    if (longer.Title.Length > t.Length) bestTitle[kept] = longer.Title;
                }
        }
        return list.Where(c => !drop.Contains(c))
                   .Select(c => bestTitle.TryGetValue(c, out var t) ? c with { Title = t } : c)
                   .ToList();
    }

    private static string? CommonAncestor(string a, string b)
    {
        var pa = a.TrimEnd(Sep).Split(Sep);
        var pb = b.TrimEnd(Sep).Split(Sep);
        int n = 0;
        while (n < pa.Length && n < pb.Length && pa[n].Equals(pb[n], StringComparison.OrdinalIgnoreCase)) n++;
        return n == 0 ? null : string.Join(Sep, pa.Take(n)) + (n == 1 ? Sep.ToString() : "");
    }

    private const char Sep = '\\';

    /// <summary>Diz se a pasta é a raiz de um jogo, e por quê.</summary>
    private static (string Kind, string Reason)? Detect(string dir, List<string> files, List<DirectoryInfo> subdirs)
    {
        bool hasExe = false;
        foreach (var f in files)
        {
            if (!f.EndsWith(".exe")) continue;
            if (LauncherExes.Contains(f)) return null; // pasta de um launcher (a Steam etc.)
            hasExe = true;
        }
        var fileSet = new HashSet<string>(files);
        var dirSet = new HashSet<string>(subdirs.Select(s => s.Name.ToLowerInvariant()));
        bool Has(string f) => fileSet.Contains(f);
        bool HasDir(string d) => dirSet.Contains(d);

        // Pasta dentro de steamapps\common: cada uma é um jogo.
        var parent = Path.GetFileName(Path.GetDirectoryName(dir.TrimEnd('\\')) ?? "");
        var grand = Path.GetFileName(Path.GetDirectoryName(Path.GetDirectoryName(dir.TrimEnd('\\')) ?? "") ?? "");
        if (parent.Equals("common", StringComparison.OrdinalIgnoreCase) && grand.Equals("steamapps", StringComparison.OrdinalIgnoreCase))
            return ("jogo", "Biblioteca da Steam");

        // Lojas
        if (Has("microsoftgame.config") && Has("gamelaunchhelper.exe")) return ("jogo", "Instalado pelo app Xbox");
        if (Has("steam_appid.txt")) return ("jogo", "Arquivo da Steam no jogo");
        if (files.Any(f => f.StartsWith("goggame-") && f.EndsWith(".info"))) return ("jogo", "Instalado pelo GOG");
        if (HasDir(".egstore")) return ("jogo", "Instalado pela Epic Games");

        // Motores e ferramentas de jogos
        if (HasDir("engine") && (hasExe || HasDir("binaries"))) return ("jogo", "Feito na Unreal Engine");
        if (!hasExe) return null; // daqui para baixo o jogo tem que estar nesta pasta

        if (Has("unityplayer.dll") || Has("gameassembly.dll")) return ("jogo", "Feito na Unity");
        foreach (var f in files.Where(f => f.EndsWith(".exe")))
        {
            var stem = f[..^4];
            if (HasDir(stem + "_data")) return ("jogo", "Feito na Unity");
            if (Has(stem + ".pck")) return ("jogo", "Feito na Godot");
        }
        if (Has("data.win")) return ("jogo", "Feito no GameMaker");
        if (HasDir("renpy") && HasDir("game")) return ("jogo", "Feito no Ren'Py");
        if ((HasDir("www") && (Has("nw.dll") || Has("package.json"))) || (Has("game.ini") && files.Any(f => f.StartsWith("rgss"))))
            return ("jogo", "Feito no RPG Maker");
        if (files.Any(f => f.EndsWith(".otr") || f.EndsWith(".o2r"))) return ("jogo", "Port de console (dados .otr/.o2r)");
        foreach (var d in StrongDlls)
            if (Has(d)) return ("jogo", d.StartsWith("steam") ? "Usa a Steam" : d.StartsWith("galaxy") ? "Usa o GOG Galaxy" : "Usa os serviços da Epic");
        foreach (var d in MaybeDlls)
            if (Has(d)) return ("talvez", "Tem bibliotecas usadas por jogos (" + d + ")");
        if (files.Any(f => f.EndsWith(".vpk") || f.EndsWith(".wad")))
            return ("talvez", "Tem arquivos de dados de jogo");
        return null;
    }

    // ---------------- atalhos ----------------

    /// <summary>Cria um atalho .lnk para cada jogo na pasta indicada. Devolve os atalhos criados.</summary>
    public static List<string> CreateShortcuts(IEnumerable<ScanCandidate> games, string folder)
    {
        Directory.CreateDirectory(folder);
        var created = new List<string>();
        var shellType = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell indisponível.");
        dynamic shell = Activator.CreateInstance(shellType)!;
        try
        {
            foreach (var g in games)
            {
                var name = SafeName(g.Title);
                var path = Path.Combine(folder, name + ".lnk");
                for (int i = 2; File.Exists(path); i++) path = Path.Combine(folder, $"{name} ({i}).lnk");
                try
                {
                    dynamic lnk = shell.CreateShortcut(path);
                    lnk.TargetPath = g.Exe;
                    lnk.WorkingDirectory = Path.GetDirectoryName(g.Exe);
                    lnk.IconLocation = g.Exe + ",0";
                    lnk.Description = "Criado pelo Ludo";
                    lnk.Save();
                    System.Runtime.InteropServices.Marshal.FinalReleaseComObject(lnk);
                    created.Add(path);
                }
                catch (Exception ex) { Log.Error("Criar atalho " + path, ex); }
            }
        }
        finally { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell); }
        return created;
    }

    private static string SafeName(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var s = new string(title.Select(c => c == ':' ? '-' : invalid.Contains(c) ? ' ' : c).ToArray());
        s = Regex.Replace(s, @"\s+", " ").Trim().TrimEnd('.');
        if (s.Length > 80) s = s[..80].Trim();
        return s.Length == 0 ? "Jogo" : s;
    }
}
