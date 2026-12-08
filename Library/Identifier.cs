using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ludo.Library;

public sealed record Identity(
    string Title,
    string SearchTerm,
    string Detail,
    string LaunchPath,
    string? IconSource,
    int? SteamAppId,
    bool NeedsName,
    string? LocalCover,
    string? RomTitle);

/// <summary>
/// Descobre qual jogo é um arquivo olhando para os próprios arquivos do jogo:
/// manifestos da Steam/GOG/Epic, steam_appid.txt, cabeçalho de ROMs, informações do executável,
/// nome da pasta e, por último, o nome do arquivo.
/// </summary>
public static class Identifier
{
    private static readonly HashSet<string> Generic = new(StringComparer.OrdinalIgnoreCase)
    {
        "game", "games", "jogo", "jogos", "launcher", "launch", "start", "play", "run", "main", "app",
        "application", "setup", "client", "unityplayer", "unity", "unreal", "ue4", "ue5", "ue4game",
        "win64", "win32", "wingdk", "x64", "x86", "bin", "bin64", "bin32", "binaries", "release", "debug",
        "default", "shipping", "program", "programs", "program files", "program files (x86)", "common",
        "steamapps", "steam", "steamlibrary", "epic games", "gog games", "gog galaxy", "xboxgames",
        "content", "desktop", "downloads", "documents", "nw", "electron", "java", "javaw", "python",
        "godot", "windows", "microsoft", "biblioteca", "ludo", "retail", "exe", "data", "roms", "rom",
        "emulators", "emuladores", "portable", "build", "builds", "windowsnoeditor", "standalone",
    };

    private static readonly string[] GenericProductParts =
    {
        "unity", "unreal", "bootstrap", "microsoft", "windows", "launcher", "electron", "nw.js",
        "java", "python", "godot", "chromium", "directx", "setup", "installer", "steam",
    };

    private static readonly string[] BadExeParts =
    {
        "unins", "setup", "install", "crash", "redist", "vcredist", "vc_redist", "dxsetup", "dxweb",
        "dotnet", "directx", "update", "patch", "helper", "report", "cefsharp", "subprocess",
        "easyanticheat", "battleye", "be_service", "prereq", "config", "settings", "7z", "notification",
        "overlay", "uploader", "benchmark", "editor", "server", "dedicated", "touchup", "quicksfv",
    };

    public static readonly HashSet<string> RomExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".z64", ".n64", ".v64", ".gba", ".nds", ".gb", ".gbc", ".sfc", ".smc", ".nes", ".md", ".gen",
        ".smd", ".iso", ".cue", ".chd", ".cso", ".rvz", ".wbfs", ".gcm", ".xci", ".nsp", ".3ds", ".cia",
        ".pbp", ".gcz", ".wua", ".wux", ".rpx", ".32x", ".pce", ".sms", ".gg", ".a26", ".lnx", ".ws", ".wsc",
    };

    private static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".webp" };

    public static string QuickTitle(string path)
    {
        var name = Directory.Exists(path) ? Path.GetFileName(path.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(path);
        var t = TextUtil.CleanTitle(name);
        return t.Length > 0 ? t : name;
    }

    public static Identity Identify(string origin)
    {
        string launch = origin;
        string? exe = null;
        string? shortcutName = null;
        int? appId = null;
        string? title = null, detail = null, storeDetail = null;
        bool needsName = false;
        string ext = Path.GetExtension(origin).ToLowerInvariant();
        bool isDir = Directory.Exists(origin);

        if (isDir)
        {
            exe = FindMainExe(origin);
            if (exe != null) launch = exe;
        }
        else if (ext == ".lnk")
        {
            shortcutName = TextUtil.CleanTitle(Path.GetFileNameWithoutExtension(origin));
            var target = ResolveShortcut(origin);
            if (target != null && target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(target))
                exe = target;
        }
        else if (ext == ".url")
        {
            shortcutName = TextUtil.CleanTitle(Path.GetFileNameWithoutExtension(origin));
            var url = ReadInternetShortcut(origin);
            var m = url == null ? Match.Empty : Regex.Match(url, @"^steam://(?:rungameid|run|launch)/(\d+)", RegexOptions.IgnoreCase);
            if (m.Success)
            {
                appId = int.Parse(m.Groups[1].Value);
                detail = "Pelo atalho da Steam (app " + appId + ")";
                needsName = true;
            }
        }
        else if (ext == ".exe")
        {
            exe = origin;
        }

        // 1. Metadados de lojas, que dizem exatamente qual jogo é.
        if (exe != null)
        {
            var meta = StoreMetadata(exe);
            if (meta != null)
            {
                storeDetail = meta.Detail;
                title = meta.Name;
                appId ??= meta.AppId;
                detail = meta.Detail;
                needsName = meta.Name == null && appId != null;
            }
        }

        // 2. Nome do atalho (instaladores costumam nomear o atalho com o nome do jogo).
        if (title == null && shortcutName != null && IsDescriptive(shortcutName))
        {
            title = shortcutName;
            detail ??= "Pelo nome do atalho";
        }

        // 3. Pasta arrastada para a biblioteca: o nome dela costuma ser o do jogo.
        if (title == null && isDir)
        {
            var dirName = TextUtil.CleanTitle(Path.GetFileName(origin.TrimEnd('\\')));
            if (IsDescriptive(dirName)) { title = dirName; detail = "Pelo nome da pasta do jogo"; }
        }

        // 4. ROMs: nome do arquivo se for descritivo; senão o título gravado no cabeçalho.
        string? romTitle = null;
        if (!isDir && RomExtensions.Contains(ext))
        {
            romTitle = ReadRomHeader(origin);
            if (title == null)
            {
                var fileTitle = TextUtil.CleanTitle(Path.GetFileNameWithoutExtension(origin));
                if (IsDescriptive(fileTitle)) { title = fileTitle; detail = "Pelo nome da ROM"; }
                else if (romTitle != null)
                {
                    title = TextUtil.CleanTitle(romTitle);
                    detail = $"Pelo cabeçalho da ROM (\"{romTitle}\")";
                }
            }
        }

        // 5. Executável: nome do arquivo, informações de versão, pasta.
        if (title == null && exe != null)
        {
            var fileTitle = TextUtil.CleanTitle(Path.GetFileNameWithoutExtension(exe));
            string? product = null, description = null;
            try
            {
                var vi = FileVersionInfo.GetVersionInfo(exe);
                product = Usable(vi.ProductName);
                description = Usable(vi.FileDescription);
            }
            catch { }
            var folder = GameFolderName(exe);

            if (IsDescriptive(fileTitle) && fileTitle.Contains(' ')) { title = fileTitle; detail = "Pelo nome do executável"; }
            else if (product != null) { title = product; detail = $"Pelas informações do executável (produto \"{product}\")"; }
            else if (description != null) { title = description; detail = $"Pelas informações do executável (descrição \"{description}\")"; }
            else if (folder != null) { title = folder; detail = $"Pelo nome da pasta do jogo (\"{folder}\")"; }
            else if (fileTitle.Length > 0) { title = fileTitle; detail = "Pelo nome do executável"; }
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            title = QuickTitle(origin);
            detail ??= "Pelo nome do arquivo";
        }

        // O app da Steam encontrado nos arquivos do jogo é a informação mais forte: é ela que aparece.
        if (appId != null && storeDetail != null) detail = storeDetail;

        return new Identity(
            Title: title!,
            SearchTerm: title!,
            Detail: detail ?? "Pelo nome do arquivo",
            LaunchPath: launch,
            // ROMs e outros arquivos sem ícone próprio ficam com a capa gerada, sem o ícone genérico do Windows.
            IconSource: exe ?? (ext is ".lnk" or ".url" or ".bat" or ".cmd" ? origin : null),
            SteamAppId: appId,
            NeedsName: needsName,
            LocalCover: FindLocalCover(origin, isDir),
            RomTitle: romTitle);
    }

    // ---------------- metadados de lojas ----------------

    private sealed record Meta(string? Name, int? AppId, string Detail);

    private static Meta? StoreMetadata(string exe)
    {
        // Biblioteca Steam: ...\steamapps\common\<installdir>\...
        try
        {
            var m = Regex.Match(exe, @"^(.*\\steamapps)\\common\\([^\\]+)", RegexOptions.IgnoreCase);
            if (m.Success && Directory.Exists(m.Groups[1].Value))
            {
                foreach (var acf in Directory.EnumerateFiles(m.Groups[1].Value, "appmanifest_*.acf"))
                {
                    var text = File.ReadAllText(acf);
                    var dir = Regex.Match(text, "\"installdir\"\\s+\"([^\"]+)\"").Groups[1].Value;
                    if (!dir.Equals(m.Groups[2].Value, StringComparison.OrdinalIgnoreCase)) continue;
                    var id = Regex.Match(text, "\"appid\"\\s+\"(\\d+)\"").Groups[1].Value;
                    var name = Regex.Match(text, "\"name\"\\s+\"([^\"]+)\"").Groups[1].Value;
                    return new Meta(name.Length > 0 ? name : null, int.TryParse(id, out var n) ? n : null,
                        "Pelo manifesto da biblioteca Steam");
                }
            }
        }
        catch { }

        // steam_appid.txt / goggame-*.info na pasta do jogo (subindo até 3 níveis)
        try
        {
            var dir = Path.GetDirectoryName(exe);
            for (int i = 0; i < 4 && dir != null; i++, dir = Path.GetDirectoryName(dir))
            {
                if (Path.GetPathRoot(dir)?.TrimEnd('\\') == dir.TrimEnd('\\')) break;
                if (Generic.Contains(Path.GetFileName(dir)) && i > 0 && !LooksLikeGameInternals(dir)) break;

                var sid = Path.Combine(dir, "steam_appid.txt");
                if (File.Exists(sid) && int.TryParse(File.ReadAllText(sid).Trim(), out var appId) && appId > 0)
                    return new Meta(null, appId, "Pelo arquivo steam_appid.txt do jogo");

                foreach (var gog in Directory.EnumerateFiles(dir, "goggame-*.info"))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(gog));
                    if (doc.RootElement.TryGetProperty("name", out var n) && n.GetString() is { Length: > 0 } name)
                        return new Meta(name, null, "Pelos dados de instalação do GOG");
                }
            }
        }
        catch { }

        // Epic Games
        try
        {
            var manifests = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Epic\EpicGamesLauncher\Data\Manifests");
            if (Directory.Exists(manifests))
            {
                foreach (var item in Directory.EnumerateFiles(manifests, "*.item"))
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(item));
                    var root = doc.RootElement;
                    var loc = root.TryGetProperty("InstallLocation", out var l) ? l.GetString() : null;
                    var name = root.TryGetProperty("DisplayName", out var d) ? d.GetString() : null;
                    if (string.IsNullOrEmpty(loc) || string.IsNullOrEmpty(name)) continue;
                    if (exe.StartsWith(loc.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                        return new Meta(name, null, "Pelo manifesto da Epic Games");
                }
            }
        }
        catch { }

        return null;
    }

    private static bool LooksLikeGameInternals(string dir)
    {
        var n = Path.GetFileName(dir).ToLowerInvariant();
        return n is "bin" or "bin64" or "binaries" or "win64" or "x64" or "game" or "content";
    }

    // ---------------- nomes ----------------

    public static bool IsDescriptive(string s)
    {
        if (string.IsNullOrWhiteSpace(s) || Generic.Contains(s)) return false;
        int letters = s.Count(char.IsLetter);
        if (letters < 4) return false;
        return s.Contains(' ') || s.Length >= 7;
    }

    private static string? Usable(string? product)
    {
        if (string.IsNullOrWhiteSpace(product)) return null;
        var clean = TextUtil.CleanTitle(product);
        if (clean.Length < 2 || Generic.Contains(clean)) return null;
        var lower = clean.ToLowerInvariant();
        if (GenericProductParts.Any(lower.Contains)) return null;
        return clean;
    }

    /// <summary>Sobe pelas pastas do executável até achar uma com cara de nome de jogo.</summary>
    public static string? GameFolderName(string exe)
    {
        var dir = new DirectoryInfo(Path.GetDirectoryName(exe)!);
        while (dir != null && dir.Parent != null)
        {
            bool unrealProject = dir.Parent != null && Directory.Exists(Path.Combine(dir.Parent.FullName, "Engine"))
                                 && !dir.Name.Equals("Engine", StringComparison.OrdinalIgnoreCase);
            if (!Generic.Contains(dir.Name) && !unrealProject)
            {
                var t = TextUtil.CleanTitle(dir.Name);
                return t.Length > 1 && !Generic.Contains(t) ? t : null;
            }
            if (dir.Name.Equals("common", StringComparison.OrdinalIgnoreCase)) return null;
            dir = dir.Parent;
        }
        return null;
    }

    /// <summary>Escolhe o executável principal dentro de uma pasta de jogo.</summary>
    public static string? FindMainExe(string folder)
    {
        var opts = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
        var folderTitle = TextUtil.CleanTitle(Path.GetFileName(folder.TrimEnd('\\')));
        string? best = null;
        double bestScore = double.MinValue;
        try
        {
            foreach (var f in Directory.EnumerateFiles(folder, "*.exe", opts))
            {
                var name = Path.GetFileNameWithoutExtension(f).ToLowerInvariant();
                if (BadExeParts.Any(name.Contains)) continue;
                int depth = Path.GetRelativePath(folder, f).Count(c => c == '\\');
                long size = 0;
                try { size = new FileInfo(f).Length; } catch { }
                double score = -depth * 2.5 + Math.Log10(size + 1);
                score += 4 * TextUtil.Similarity(TextUtil.CleanTitle(name), folderTitle);
                if (name.EndsWith("-shipping")) score += 1;
                if (score > bestScore) { bestScore = score; best = f; }
            }
        }
        catch { }
        return best;
    }

    // ---------------- capas locais ----------------

    /// <summary>Uma imagem com o mesmo nome do arquivo (Zelda.exe + Zelda.png) vira a capa.</summary>
    private static string? FindLocalCover(string origin, bool isDir)
    {
        try
        {
            var dir = Path.GetDirectoryName(origin.TrimEnd('\\'));
            var baseName = isDir ? Path.GetFileName(origin.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(origin);
            if (dir != null)
                foreach (var e in ImageExtensions)
                {
                    var p = Path.Combine(dir, baseName + e);
                    if (File.Exists(p)) return p;
                }
            var inside = isDir ? origin : null;
            if (inside != null)
                foreach (var n in new[] { "cover", "capa", "poster", "folder" })
                    foreach (var e in ImageExtensions)
                    {
                        var p = Path.Combine(inside, n + e);
                        if (File.Exists(p)) return p;
                    }
        }
        catch { }
        return null;
    }

    // ---------------- atalhos ----------------

    public static string? ResolveShortcut(string lnk)
    {
        object? shell = null, sc = null;
        try
        {
            var t = Type.GetTypeFromProgID("WScript.Shell");
            if (t == null) return null;
            shell = Activator.CreateInstance(t);
            dynamic sh = shell!;
            sc = sh.CreateShortcut(lnk);
            dynamic s = sc!;
            string target = s.TargetPath;
            return string.IsNullOrWhiteSpace(target) ? null : target;
        }
        catch { return null; }
        finally
        {
            if (sc != null) Marshal.FinalReleaseComObject(sc);
            if (shell != null) Marshal.FinalReleaseComObject(shell);
        }
    }

    public static string? ReadInternetShortcut(string path)
    {
        try
        {
            foreach (var line in File.ReadLines(path))
                if (line.StartsWith("URL=", StringComparison.OrdinalIgnoreCase)) return line[4..].Trim();
        }
        catch { }
        return null;
    }

    // ---------------- cabeçalhos de ROM ----------------

    public static string? ReadRomHeader(string path)
    {
        try
        {
            var ext = Path.GetExtension(path).ToLowerInvariant();
            using var fs = File.OpenRead(path);
            switch (ext)
            {
                case ".z64":
                case ".n64":
                case ".v64":
                {
                    var h = Read(fs, 0, 0x40);
                    if (h == null) return null;
                    if (h[0] == 0x37 && h[1] == 0x80) // v64: bytes trocados aos pares
                        for (int i = 0; i + 1 < h.Length; i += 2) (h[i], h[i + 1]) = (h[i + 1], h[i]);
                    else if (h[0] == 0x40 && h[1] == 0x12) // n64: palavras invertidas
                        for (int i = 0; i + 3 < h.Length; i += 4) { Array.Reverse(h, i, 4); }
                    return Ascii(h, 0x20, 20);
                }
                case ".gba": return Ascii(Read(fs, 0xA0, 12), 0, 12);
                case ".nds": return Ascii(Read(fs, 0x00, 12), 0, 12);
                case ".gb":
                case ".gbc": return Ascii(Read(fs, 0x134, 15), 0, 15);
                case ".md":
                case ".gen":
                case ".smd": return Ascii(Read(fs, 0x150, 48), 0, 48) ?? Ascii(Read(fs, 0x120, 48), 0, 48);
                case ".sfc":
                case ".smc":
                {
                    long off = fs.Length % 1024 == 512 ? 512 : 0;
                    return Ascii(Read(fs, off + 0x7FC0, 21), 0, 21) ?? Ascii(Read(fs, off + 0xFFC0, 21), 0, 21);
                }
                case ".iso":
                case ".gcm":
                {
                    // GameCube / Wii: nome do jogo a partir de 0x20
                    var h = Read(fs, 0, 0x60);
                    if (h == null) return null;
                    bool gc = h[0x1C] == 0xC2 && h[0x1D] == 0x33 && h[0x1E] == 0x9F && h[0x1F] == 0x3D;
                    bool wii = h[0x18] == 0x5D && h[0x19] == 0x1C && h[0x1A] == 0x9E && h[0x1B] == 0xA3;
                    return gc || wii ? Ascii(h, 0x20, 0x40) : null;
                }
            }
        }
        catch { }
        return null;
    }

    private static byte[]? Read(FileStream fs, long offset, int count)
    {
        if (fs.Length < offset + count) return null;
        fs.Seek(offset, SeekOrigin.Begin);
        var buf = new byte[count];
        int read = 0;
        while (read < count)
        {
            int n = fs.Read(buf, read, count - read);
            if (n <= 0) return null;
            read += n;
        }
        return buf;
    }

    private static string? Ascii(byte[]? b, int offset, int count)
    {
        if (b == null || b.Length < offset + count) return null;
        var sb = new StringBuilder(count);
        for (int i = offset; i < offset + count; i++)
        {
            byte c = b[i];
            if (c == 0) break;
            sb.Append(c is >= 0x20 and < 0x7F ? (char)c : ' ');
        }
        var s = Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
        return s.Count(char.IsLetter) >= 3 ? s : null;
    }
}
