namespace Ludo.Library;

/// <summary>Biblioteca de jogos, configurações e pastas observadas.</summary>
public sealed class LibraryService
{
    private readonly object _sync = new();
    private readonly List<Game> _games;
    private readonly List<FileSystemWatcher> _watchers = new();
    private System.Threading.Timer? _rescan;

    public Settings Settings { get; }
    public ArtService Art { get; }
    public event Action? Changed;
    public event Action<string>? Message;

    private static readonly HashSet<string> IgnoredExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".ini", ".log", ".json", ".xml", ".cfg", ".dll", ".png", ".jpg", ".jpeg", ".webp",
        ".gif", ".bmp", ".ico", ".tmp", ".part", ".crdownload", ".sav", ".srm", ".state", ".pdf", ".nfo",
    };

    public LibraryService()
    {
        _games = Json.Load<List<Game>>(AppPaths.LibraryFile);
        Settings = Json.Load<Settings>(AppPaths.SettingsFile);
        if (!Settings.FirstRunDone)
        {
            Settings.LibraryFolders.Add(AppPaths.DefaultLibraryFolder);
            Settings.FirstRunDone = true;
            SaveSettings();
        }
        foreach (var g in _games) g.Status = null;
        Art = new ArtService(() => Settings.SteamGridDbKey);
    }

    public List<Game> Snapshot()
    {
        lock (_sync) return _games.Select(g => g.Clone()).ToList();
    }

    public Game? Find(string? id)
    {
        if (id == null) return null;
        lock (_sync) return _games.FirstOrDefault(g => g.Id == id);
    }

    public void Save()
    {
        lock (_sync)
        {
            try { Json.Save(AppPaths.LibraryFile, _games); }
            catch (Exception ex) { Log.Error("Salvar biblioteca", ex); }
        }
    }

    public void SaveSettings()
    {
        lock (_sync)
        {
            try { Json.Save(AppPaths.SettingsFile, Settings); }
            catch (Exception ex) { Log.Error("Salvar configurações", ex); }
        }
    }

    public void Notify() => Changed?.Invoke();

    private static bool Same(string? a, string? b) =>
        a != null && b != null && string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    // ---------------- adicionar ----------------

    public int AddPaths(IEnumerable<string> paths, string source)
    {
        var added = new List<Game>();
        lock (_sync)
        {
            foreach (var raw in paths)
            {
                string p;
                try { p = Path.GetFullPath(raw.Trim().Trim('"')); } catch { continue; }
                if (!File.Exists(p) && !Directory.Exists(p)) continue;
                var existing = _games.FirstOrDefault(g => Same(g.Origin, p) || Same(g.Path, p));
                if (existing != null)
                {
                    // Adicionado de novo à mão: volta a aparecer.
                    if (existing.Hidden && source == "manual") { existing.Hidden = false; added.Add(existing); }
                    continue;
                }
                var g = new Game
                {
                    Origin = p,
                    Path = p,
                    Source = source,
                    Title = Identifier.QuickTitle(p),
                    Status = "identificando",
                    Added = DateTime.Now,
                };
                _games.Add(g);
                added.Add(g);
            }
        }
        if (added.Count == 0) return 0;
        Save();
        Notify();
        foreach (var g in added.Where(g => g.Status != null))
            _ = IdentifyAsync(g.Id, fetchArt: true, overwrite: false);
        return added.Count;
    }

    // ---------------- identificar ----------------

    public async Task IdentifyAsync(string id, bool fetchArt, bool overwrite)
    {
        var g = Find(id);
        if (g == null) return;
        lock (_sync) g.Status = "identificando";
        Notify();
        try
        {
            var origin = g.Origin ?? g.Path;
            var ident = await Task.Run(() => Identifier.Identify(origin));
            lock (_sync)
            {
                g.Path = ident.LaunchPath;
                g.Title = ident.Title;
                g.SearchTerm = ident.SearchTerm;
                g.DetectedBy = ident.Detail;
                g.SteamAppId = ident.SteamAppId;
                g.RomTitle = ident.RomTitle;
                if (overwrite) g.SgdbId = null;
            }
            Notify();

            if (overwrite || g.Icon == null)
            {
                var icon = await Task.Run(() => ArtService.ExtractIcon(ident.IconSource, g.Id));
                if (icon != null) SetArtFile(g, "icon", icon);
            }

            if (ident.LocalCover != null && (overwrite || g.Cover == null))
            {
                var f = ArtService.ImportLocal(ident.LocalCover, g.Id, "cover");
                if (f != null) SetArtFile(g, "cover", f);
            }

            if (fetchArt) await AutoArtAsync(g, ident, overwrite);
        }
        catch (Exception ex)
        {
            Log.Error("Identificar " + g.Path, ex);
        }
        finally
        {
            lock (_sync) g.Status = null;
            UpdateColor(g);
            Save();
            Notify();
        }
    }

    private async Task AutoArtAsync(Game g, Identity ident, bool overwrite)
    {
        try
        {
            if (ident.SteamAppId is int appId)
            {
                await ApplyCandidateAsync(g.Id, "steam", appId, null, overwrite, renameFromSource: ident.NeedsName);
                return;
            }

            var term = g.SearchTerm ?? g.Title;
            var candidates = await Art.SearchAsync(term);
            if (candidates.Count == 0 && ident.RomTitle != null && !TextUtil.CleanTitle(ident.RomTitle).Equals(term, StringComparison.OrdinalIgnoreCase))
                candidates = await Art.SearchAsync(TextUtil.CleanTitle(ident.RomTitle));
            var best = ArtService.PickBest(term, candidates);
            if (best is not { } b) return;

            // Nome oficial quando a correspondência é boa ("The Zelda ocarina of time" -> "The Legend of Zelda: Ocarina of Time").
            var newName = b.Score >= 0.7 ? b.Candidate.Name : null;
            await ApplyCandidateAsync(g.Id, b.Candidate.Source, b.Candidate.Id, newName, overwrite, renameFromSource: false);
            lock (_sync) g.DetectedBy = $"{g.DetectedBy}; associado a \"{b.Candidate.Name}\" ({(b.Candidate.Source == "steam" ? "Steam" : "SteamGridDB")})";
        }
        catch (InvalidOperationException ex)
        {
            Message?.Invoke(ex.Message);
        }
        catch (Exception ex)
        {
            Log.Error("Arte automática " + g.Title, ex);
        }
    }

    /// <summary>Associa o jogo a um resultado (Steam ou SteamGridDB) e baixa capa, fundo e logotipo.</summary>
    public async Task ApplyCandidateAsync(string gameId, string source, int id, string? name, bool overwrite, bool renameFromSource)
    {
        var g = Find(gameId) ?? throw new InvalidOperationException("Jogo não encontrado.");
        var opts = await Art.OptionsAsync(source, id);
        lock (_sync)
        {
            if (source == "steam") g.SteamAppId = id; else g.SgdbId = id;
            if (!string.IsNullOrWhiteSpace(name)) g.Title = name;
            else if (renameFromSource && !string.IsNullOrWhiteSpace(opts.Name)) g.Title = opts.Name!;
        }

        await FillAsync(g, "cover", opts.Covers, overwrite || g.Cover == null);
        await FillAsync(g, "hero", opts.Heroes, overwrite || g.Hero == null);
        await FillAsync(g, "logo", opts.Logos, overwrite || g.Logo == null);
        UpdateColor(g);
        Save();
        Notify();
    }

    private async Task FillAsync(Game g, string kind, List<ArtOption> options, bool allowed)
    {
        if (!allowed) return;
        foreach (var o in options.Take(3))
        {
            var f = await Art.DownloadAsync(o.Url, g.Id, kind);
            if (f != null) { SetArtFile(g, kind, f); return; }
        }
    }

    public async Task SetArtFromUrlAsync(string gameId, string kind, string url)
    {
        var g = Find(gameId) ?? throw new InvalidOperationException("Jogo não encontrado.");
        var f = await Art.DownloadAsync(url, g.Id, kind) ?? throw new InvalidOperationException("Não deu para baixar essa imagem.");
        SetArtFile(g, kind, f);
        UpdateColor(g);
        Save();
        Notify();
    }

    public void SetArtFromFile(string gameId, string kind, string file)
    {
        var g = Find(gameId) ?? throw new InvalidOperationException("Jogo não encontrado.");
        var f = ArtService.ImportLocal(file, g.Id, kind) ?? throw new InvalidOperationException("Não deu para copiar essa imagem.");
        SetArtFile(g, kind, f);
        UpdateColor(g);
        Save();
        Notify();
    }

    public void ClearArt(string gameId, string kind)
    {
        var g = Find(gameId);
        if (g == null) return;
        SetArtFile(g, kind, null);
        UpdateColor(g);
        Save();
        Notify();
    }

    private void SetArtFile(Game g, string kind, string? file)
    {
        string? old;
        lock (_sync)
        {
            old = kind switch { "cover" => g.Cover, "hero" => g.Hero, "logo" => g.Logo, "icon" => g.Icon, _ => null };
            switch (kind)
            {
                case "cover": g.Cover = file; break;
                case "hero": g.Hero = file; break;
                case "logo": g.Logo = file; break;
                case "icon": g.Icon = file; break;
            }
        }
        if (old != null && old != file)
            try { File.Delete(Path.Combine(AppPaths.Art, old)); } catch { }
        Notify();
    }

    private void UpdateColor(Game g)
    {
        var file = g.Cover ?? g.Hero ?? g.Icon;
        var color = file == null ? null : ArtService.DominantColor(Path.Combine(AppPaths.Art, file));
        lock (_sync) g.Color = color;
    }

    public async Task FetchMissingArtAsync()
    {
        var missing = Snapshot().Where(g => !g.Hidden && g.Cover == null).Select(g => g.Id).ToList();
        foreach (var id in missing) await IdentifyAsync(id, fetchArt: true, overwrite: false);
    }

    // ---------------- editar / remover ----------------

    public void Update(string id, Action<Game> change)
    {
        var g = Find(id) ?? throw new InvalidOperationException("Jogo não encontrado.");
        lock (_sync) change(g);
        Save();
        Notify();
    }

    public void Remove(string id)
    {
        var g = Find(id);
        if (g == null) return;
        lock (_sync)
        {
            if (g.Source == "pasta")
            {
                g.Hidden = true; // senão volta na próxima leitura da pasta
            }
            else
            {
                _games.Remove(g);
                foreach (var f in new[] { g.Cover, g.Hero, g.Logo, g.Icon })
                    if (f != null) try { File.Delete(Path.Combine(AppPaths.Art, f)); } catch { }
            }
        }
        Save();
        Notify();
    }

    // ---------------- procura de jogos ----------------

    /// <summary>Tira da lista o que já está na biblioteca (inclusive jogos escondidos) ou foi recusado antes.</summary>
    public (List<ScanCandidate> New, int Known) FilterNew(List<ScanCandidate> found)
    {
        var exes = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var g in Snapshot())
        {
            foreach (var p in new[] { g.Origin, g.Path })
            {
                if (string.IsNullOrEmpty(p) || p.Contains("://")) continue;
                if (Directory.Exists(p)) { dirs.Add(p.TrimEnd('\\')); continue; }
                var target = p.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Identifier.ResolveShortcut(p) : p;
                if (target != null) exes.Add(target);
            }
        }
        foreach (var e in Settings.ScanIgnored) exes.Add(e);

        var fresh = new List<ScanCandidate>();
        foreach (var c in found)
        {
            var prefix = c.Folder + "\\";
            bool known = exes.Contains(c.Exe) || dirs.Contains(c.Folder)
                         || exes.Any(e => e.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                         || dirs.Any(d => d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || c.Folder.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase));
            if (!known) fresh.Add(c);
        }
        return (fresh, found.Count - fresh.Count);
    }

    /// <summary>Pasta da biblioteca onde a procura cria os atalhos (a padrão, se estiver na lista).</summary>
    public string ShortcutFolder()
    {
        var folder = Settings.LibraryFolders.FirstOrDefault(f => Same(f, AppPaths.DefaultLibraryFolder))
                     ?? Settings.LibraryFolders.FirstOrDefault(Directory.Exists);
        if (folder == null)
        {
            folder = AppPaths.DefaultLibraryFolder;
            Settings.LibraryFolders.Add(folder);
            SaveSettings();
            Directory.CreateDirectory(folder);
            StartWatching();
        }
        return folder;
    }

    /// <summary>Cria os atalhos dos jogos escolhidos na pasta da biblioteca e já os coloca na estante.</summary>
    public List<string> AddScanned(IEnumerable<ScanCandidate> games)
    {
        var created = GameScanner.CreateShortcuts(games, ShortcutFolder());
        if (created.Count > 0) ScanFolders();
        return created;
    }

    // ---------------- pastas da biblioteca ----------------

    public void ScanFolders()
    {
        var entries = new List<string>();
        foreach (var folder in Settings.LibraryFolders.ToList())
        {
            try
            {
                if (!Directory.Exists(folder))
                {
                    if (Same(folder, AppPaths.DefaultLibraryFolder)) Directory.CreateDirectory(folder);
                    else continue;
                }
                foreach (var e in Directory.EnumerateFileSystemEntries(folder))
                {
                    var name = Path.GetFileName(e);
                    if (name.StartsWith('.') || name.StartsWith('~')) continue;
                    if (name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase)) continue;
                    if (IgnoredExtensions.Contains(Path.GetExtension(e)) && !Directory.Exists(e)) continue;
                    try
                    {
                        if ((File.GetAttributes(e) & (FileAttributes.Hidden | FileAttributes.System)) != 0) continue;
                    }
                    catch { continue; }
                    entries.Add(e);
                }
            }
            catch (Exception ex) { Log.Error("Ler pasta " + folder, ex); }
        }

        int removed;
        lock (_sync)
        {
            removed = _games.RemoveAll(g => g.Source == "pasta" && g.Origin != null
                                            && !File.Exists(g.Origin) && !Directory.Exists(g.Origin)
                                            // pasta existe (um HD externo desconectado não apaga nada)
                                            && Directory.Exists(Path.GetDirectoryName(g.Origin)));
            // Jogos de pastas que saíram da lista também saem da biblioteca.
            removed += _games.RemoveAll(g => g.Source == "pasta" && g.Origin != null
                                             && !Settings.LibraryFolders.Any(f => Same(Path.GetDirectoryName(g.Origin), f)));
        }
        if (removed > 0) { Save(); Notify(); }
        AddPaths(entries, "pasta");
    }

    public void StartWatching()
    {
        foreach (var w in _watchers) w.Dispose();
        _watchers.Clear();
        _rescan ??= new System.Threading.Timer(_ => ScanFolders());
        foreach (var folder in Settings.LibraryFolders)
        {
            try
            {
                if (!Directory.Exists(folder)) continue;
                var w = new FileSystemWatcher(folder)
                {
                    IncludeSubdirectories = false,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName,
                };
                FileSystemEventHandler h = (_, _) => _rescan.Change(1500, Timeout.Infinite);
                w.Created += h;
                w.Deleted += h;
                w.Renamed += (_, _) => _rescan.Change(1500, Timeout.Infinite);
                w.EnableRaisingEvents = true;
                _watchers.Add(w);
            }
            catch (Exception ex) { Log.Error("Observar pasta " + folder, ex); }
        }
    }
}
