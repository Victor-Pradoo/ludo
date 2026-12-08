using System.Drawing.Drawing2D;
using System.Text.Json;
using Ludo.Input;
using Ludo.Library;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace Ludo;

public sealed class MainForm : Form
{
    private readonly WebView2 _web = new();
    private readonly NotifyIcon _tray = new();
    private readonly LibraryService _lib;
    private readonly GameRunner _runner;
    private readonly ControllerService _pads = new();
    private readonly EventWaitHandle _showEvent;
    private readonly System.Windows.Forms.Timer _stateTimer = new() { Interval = 120 };
    private readonly System.Windows.Forms.Timer _autoScanTimer = new() { Interval = 90_000 };
    private CancellationTokenSource? _scanCts;
    private bool _scanIsAuto;
    private List<ScanCandidate> _scanResults = new();
    private bool _allowShow;
    private bool _ready;
    private volatile bool _dirty = true;
    private bool _quitting;

    public MainForm(bool startHidden, EventWaitHandle showEvent)
    {
        _allowShow = !startHidden;
        _showEvent = showEvent;

        Text = "Ludo";
        Icon = AppIcon.Create();
        BackColor = Color.FromArgb(0x13, 0x1A, 0x33);
        StartPosition = FormStartPosition.Manual;

        _lib = new LibraryService();
        _runner = new GameRunner(_lib);
        ApplyWindowMode();

        _web.Dock = DockStyle.Fill;
        _web.DefaultBackgroundColor = BackColor;
        Controls.Add(_web);

        var menu = new ContextMenuStrip();
        menu.Items.Add("Abrir o Ludo", null, (_, _) => ShowLauncher());
        menu.Items.Add("Sair do Ludo", null, (_, _) => Quit());
        _tray.Icon = Icon;
        _tray.Text = "Ludo";
        _tray.ContextMenuStrip = menu;
        _tray.Visible = true;
        _tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowLauncher(); };

        _lib.Changed += MarkDirty;
        _lib.Message += text => Ui(() => Toast(text));
        _runner.StateChanged += MarkDirty;
        _pads.Pressed += (b, k, repeat) => Ui(() => OnPad(b, k, repeat));
        _pads.GuidePressed += k => Ui(() => OnGuide(k));
        _pads.DevicesChanged += MarkDirty;
        _pads.CloseComboHeld += k => Ui(() => _ = CloseGameFromPadAsync());
        ApplyCloseCombo();

        _stateTimer.Tick += (_, _) =>
        {
            if (_dirty && _ready) { _dirty = false; PushState(); }
        };
        _stateTimer.Start();

        // Procura automática de jogos novos: confere 90 s depois de abrir e depois a cada 30 min.
        _autoScanTimer.Tick += (_, _) =>
        {
            _autoScanTimer.Interval = 30 * 60_000;
            _ = AutoScanAsync();
        };
        _autoScanTimer.Start();

        new Thread(() =>
        {
            while (true)
            {
                _showEvent.WaitOne();
                Ui(ShowLauncher);
            }
        }) { IsBackground = true, Name = "Ludo.Mostrar" }.Start();
    }

    // ---------------- janela ----------------

    protected override void SetVisibleCore(bool value)
    {
        // Iniciado com --tray: cria a janela (e a interface) mas não mostra.
        if (!_allowShow)
        {
            value = false;
            if (!IsHandleCreated) CreateHandle();
        }
        base.SetVisibleCore(value);
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        BeginInvoke(new Action(async () => await InitWebAsync()));
        _pads.Start();
        Task.Run(() =>
        {
            _lib.ScanFolders();
            _lib.StartWatching();
        });
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_quitting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true; // Alt+F4 só esconde; o Ludo continua esperando o botão do controle.
            HideLauncher();
            return;
        }
        _tray.Visible = false;
        _pads.Dispose();
        base.OnFormClosing(e);
    }

    private void ApplyWindowMode()
    {
        var screen = Screen.PrimaryScreen!;
        if (_lib.Settings.Fullscreen)
        {
            FormBorderStyle = FormBorderStyle.None;
            WindowState = FormWindowState.Normal;
            Bounds = screen.Bounds;
        }
        else
        {
            FormBorderStyle = FormBorderStyle.Sizable;
            if (Bounds == screen.Bounds || Width < 640)
            {
                var wa = screen.WorkingArea;
                var size = new Size(Math.Min(1440, wa.Width - 80), Math.Min(860, wa.Height - 80));
                Bounds = new Rectangle(wa.X + (wa.Width - size.Width) / 2, wa.Y + (wa.Height - size.Height) / 2, size.Width, size.Height);
            }
        }
    }

    private bool IsForeground => Visible && Native.GetForegroundWindow() == Handle;

    private void ShowLauncher()
    {
        _allowShow = true;
        if (!Visible) Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        ApplyWindowMode();
        Native.ForceForeground(Handle);
        _web.Focus();
        Post(new { @event = "shown" });
    }

    private void HideLauncher() => Hide();

    private void ResumeGame()
    {
        var hwnd = _runner.FindGameWindow();
        HideLauncher();
        if (hwnd != IntPtr.Zero) Native.ForceForeground(hwnd);
    }

    private void Quit()
    {
        _quitting = true;
        _tray.Visible = false;
        _pads.Dispose();
        Application.Exit();
    }

    private void Ui(Action a)
    {
        if (IsDisposed || !IsHandleCreated) return;
        try { BeginInvoke(a); } catch (InvalidOperationException) { }
    }

    // ---------------- controles ----------------

    private static string ButtonName(Btn b) => b switch
    {
        Btn.Up => "up", Btn.Down => "down", Btn.Left => "left", Btn.Right => "right",
        Btn.A => "a", Btn.B => "b", Btn.X => "x", Btn.Y => "y",
        Btn.LB => "lb", Btn.RB => "rb", Btn.LT => "lt", Btn.RT => "rt",
        Btn.Start => "start", Btn.Back => "back", _ => "guide",
    };

    private static string KindName(PadKind k) => k == PadKind.PlayStation ? "playstation" : "xbox";

    private void OnPad(Btn b, PadKind kind, bool repeat)
    {
        if (!IsForeground) return; // com um jogo em primeiro plano, o Ludo não interfere
        Post(new { @event = "input", button = ButtonName(b), kind = KindName(kind), repeat });
    }

    private void OnGuide(PadKind kind)
    {
        if (IsForeground)
        {
            if (_runner.Current != null && _lib.Settings.GuideOpens) ResumeGame();
            else Post(new { @event = "input", button = "guide", kind = KindName(kind), repeat = false });
            return;
        }
        if (_lib.Settings.GuideOpens) ShowLauncher();
    }

    public static Btn ComboButtons(string? combo) => combo switch
    {
        "off" => Btn.None,
        "guide" => Btn.Guide,
        "lb-rb-back-start" => Btn.LB | Btn.RB | Btn.Back | Btn.Start,
        _ => Btn.Back | Btn.Start,
    };

    private void ApplyCloseCombo()
    {
        _pads.CloseCombo = ComboButtons(_lib.Settings.CloseCombo);
        _pads.CloseHoldMs = _lib.Settings.CloseCombo == "guide" ? 1200 : 1500;
    }

    private bool _closing;

    /// <summary>Combinação do controle segurada: fecha o jogo aberto pelo Ludo e volta para a prateleira.</summary>
    private async Task CloseGameFromPadAsync()
    {
        if (_closing) return;
        var g = _runner.Current;
        if (g == null) return; // só fecha o que o Ludo abriu: nunca derruba outro programa por engano
        _closing = true;
        try
        {
            Log.Info($"Fechando {g.Title} pelo controle");
            var task = _runner.CloseAsync();
            ShowLauncher();
            Post(new { @event = "closing", id = g.Id, title = g.Title });
            await task;
            Toast($"{g.Title} foi fechado.");
            MarkDirty();
        }
        catch (Exception ex)
        {
            Log.Error("Fechar jogo", ex);
            Toast("Não consegui fechar o jogo: " + ex.Message);
        }
        finally { _closing = false; }
    }

    // ---------------- procura de jogos ----------------

    private void StartManualScan(List<string> paths)
    {
        _scanCts?.Cancel(); // uma procura automática em andamento dá lugar a esta
        var cts = new CancellationTokenSource();
        _scanCts = cts;
        _scanIsAuto = false;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        Log.Info("Procurando jogos em: " + string.Join("; ", paths));
        Task.Run(() =>
        {
            int dirs = 0;
            List<ScanCandidate> found;
            try
            {
                found = GameScanner.Scan(paths, p =>
                {
                    dirs = p.Dirs;
                    Ui(() => Post(new { @event = "scanProgress", dirs = p.Dirs, found = p.Found, current = p.Current }));
                }, cts.Token);
            }
            catch (Exception ex)
            {
                Log.Error("Procura de jogos", ex);
                found = new();
            }
            var (fresh, known) = _lib.FilterNew(found);
            Log.Info($"Procura terminou: {dirs} pastas, {found.Count} jogos ({fresh.Count} novos) em {sw.Elapsed.TotalSeconds:0}s");
            Ui(() =>
            {
                if (_scanCts != cts) return; // foi substituída por outra procura
                _scanCts = null;
                _scanResults = fresh;
                Post(new
                {
                    @event = "scanDone",
                    cancelled = cts.IsCancellationRequested,
                    dirs,
                    known,
                    seconds = (int)sw.Elapsed.TotalSeconds,
                    candidates = fresh.Select(c => new { exe = c.Exe, folder = c.Folder, title = c.Title, kind = c.Kind, reason = c.Reason }),
                });
            });
        });
    }

    /// <summary>Procura jogos novos nos lugares escolhidos, em segundo plano, e já os adiciona.</summary>
    private async Task AutoScanAsync()
    {
        var st = _lib.Settings;
        if (!st.AutoScan || st.ScanLocations.Count == 0 || _scanCts != null) return;
        if (_runner.Current != null) return; // não disputa o disco com um jogo aberto
        if (st.LastAutoScan is DateTime last && DateTime.Now - last < TimeSpan.FromHours(3)) return;

        var cts = new CancellationTokenSource();
        _scanCts = cts;
        _scanIsAuto = true;
        try
        {
            var paths = st.ScanLocations.Where(Directory.Exists).ToList();
            var found = await Task.Run(() =>
            {
                var t = Thread.CurrentThread;
                var prio = t.Priority;
                t.Priority = ThreadPriority.BelowNormal;
                try { return GameScanner.Scan(paths, null, cts.Token); }
                finally { t.Priority = prio; }
            });
            if (cts.IsCancellationRequested) return;
            st.LastAutoScan = DateTime.Now;
            _lib.SaveSettings();

            var (fresh, _) = _lib.FilterNew(found);
            var sure = fresh.Where(c => c.Kind == "jogo").ToList();
            Log.Info($"Procura automática: {found.Count} jogos, {sure.Count} novos");
            if (sure.Count == 0) return;
            var created = await Task.Run(() => _lib.AddScanned(sure));
            if (created.Count == 0) return;
            var names = string.Join(", ", sure.Take(3).Select(c => c.Title)) + (sure.Count > 3 ? $" e mais {sure.Count - 3}" : "");
            var text = (created.Count == 1 ? "Jogo novo na estante: " : $"{created.Count} jogos novos na estante: ") + names;
            if (IsForeground) Toast(text);
            else _tray.ShowBalloonTip(6000, "Ludo", text, ToolTipIcon.Info);
        }
        catch (Exception ex) { Log.Error("Procura automática", ex); }
        finally
        {
            if (_scanCts == cts) { _scanCts = null; _scanIsAuto = false; }
        }
    }

    // ---------------- WebView2 ----------------

    private async Task InitWebAsync()
    {
        try
        {
            var options = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required");
            var env = await CoreWebView2Environment.CreateAsync(null, AppPaths.WebViewData, options);
            _ = _web.Handle;
            await _web.EnsureCoreWebView2Async(env);
            var cw = _web.CoreWebView2;
            cw.Settings.IsZoomControlEnabled = false;
            cw.Settings.IsStatusBarEnabled = false;
            cw.Settings.AreDefaultContextMenusEnabled = false;
            cw.Settings.IsPasswordAutosaveEnabled = false;
            cw.Settings.IsGeneralAutofillEnabled = false;
            cw.Settings.AreDevToolsEnabled = true;
            cw.SetVirtualHostNameToFolderMapping("app.ludo", AppPaths.Web, CoreWebView2HostResourceAccessKind.Allow);
            // Capas e custom.css são entregues pelo próprio Ludo, e não por um mapeamento de pasta:
            // o WebView2 às vezes recebia "acesso negado" ao ler %APPDATA%\Ludo, e as capas sumiam.
            cw.AddWebResourceRequestedFilter("https://dados.ludo/*", CoreWebView2WebResourceContext.All);
            cw.WebResourceRequested += OnDataRequested;
            cw.WebMessageReceived += OnWebMessage;
            cw.NewWindowRequested += (_, e) => { e.Handled = true; SystemIntegration.OpenUrl(e.Uri); };
            cw.NavigationStarting += (_, e) =>
            {
                if (!e.Uri.StartsWith("https://app.ludo/", StringComparison.OrdinalIgnoreCase))
                {
                    e.Cancel = true;
                    SystemIntegration.OpenUrl(e.Uri);
                }
            };
            cw.Navigate("https://app.ludo/index.html");
        }
        catch (Exception ex)
        {
            Log.Error("WebView2", ex);
            MessageBox.Show("Não foi possível iniciar a interface (WebView2).\n\n" + ex.Message, "Ludo",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static readonly Dictionary<string, string> Mime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".png"] = "image/png", [".jpg"] = "image/jpeg", [".jpeg"] = "image/jpeg", [".webp"] = "image/webp",
        [".gif"] = "image/gif", [".ico"] = "image/x-icon", [".bmp"] = "image/bmp", [".css"] = "text/css; charset=utf-8",
    };
    private int _dataErrors;

    /// <summary>Serve https://dados.ludo/art/* e /custom.css (só isso: settings.json tem a chave da API).</summary>
    private async void OnDataRequested(object? sender, CoreWebView2WebResourceRequestedEventArgs e)
    {
        var env = _web.CoreWebView2.Environment;
        string rel;
        try { rel = Uri.UnescapeDataString(new Uri(e.Request.Uri).AbsolutePath).TrimStart('/').Replace('/', '\\'); }
        catch { e.Response = env.CreateWebResourceResponse(null, 400, "Bad Request", ""); return; }

        var root = Path.GetFullPath(AppPaths.Data).TrimEnd('\\') + "\\";
        var full = Path.GetFullPath(Path.Combine(root, rel));
        var allowed = full.StartsWith(root + "art\\", StringComparison.OrdinalIgnoreCase)
                      || full.Equals(AppPaths.CustomCss, StringComparison.OrdinalIgnoreCase);
        var type = Mime.GetValueOrDefault(Path.GetExtension(full));
        if (!allowed || type == null)
        {
            e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "");
            return;
        }

        var deferral = e.GetDeferral();
        try
        {
            var bytes = await Task.Run(() =>
            {
                if (!File.Exists(full)) return null;
                using var fs = new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                var ms = new MemoryStream();
                fs.CopyTo(ms);
                return ms.ToArray();
            });
            if (bytes == null)
            {
                e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "");
                return;
            }
            // Os nomes das imagens mudam a cada download, então podem ficar em cache; o CSS não.
            var cache = type.StartsWith("image/") ? "max-age=31536000, immutable" : "no-cache";
            e.Response = env.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK",
                $"Content-Type: {type}\r\nCache-Control: {cache}\r\nAccess-Control-Allow-Origin: https://app.ludo");
        }
        catch (Exception ex)
        {
            if (_dataErrors++ < 5) Log.Error($"Não consegui ler {full}", ex);
            e.Response = env.CreateWebResourceResponse(null, 500, "Error", "");
        }
        finally { deferral.Complete(); }
    }

    private void Post(object payload)
    {
        if (_web.CoreWebView2 == null) return;
        try { _web.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload, Json.Options)); }
        catch (Exception ex) { Log.Error("Post", ex); }
    }

    private void Toast(string text) => Post(new { @event = "toast", text });

    private void MarkDirty() => _dirty = true;

    private void PushState()
    {
        var running = _runner.Current;
        Post(new
        {
            @event = "state",
            games = _lib.Snapshot().Where(g => !g.Hidden),
            settings = _lib.Settings,
            running = running == null ? null : new { id = running.Id, title = running.Title, since = _runner.Started },
            pad = _pads.LastKind is PadKind k ? KindName(k) : null,
            pads = _pads.ConnectedCount,
            startup = SystemIntegration.IsStartupEnabled(),
            gameBarGuideDisabled = SystemIntegration.IsGameBarGuideDisabled(),
            defaultFolder = AppPaths.DefaultLibraryFolder,
        });
    }

    private async void OnWebMessage(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        JsonElement msg;
        try
        {
            using var doc = JsonDocument.Parse(e.WebMessageAsJson);
            msg = doc.RootElement.Clone();
        }
        catch { return; }

        var type = Str(msg, "type") ?? "";
        int id = msg.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number ? idEl.GetInt32() : 0;

        List<string>? dropped = null;
        if (type == "dropFiles" && e.AdditionalObjects != null)
            dropped = e.AdditionalObjects.OfType<CoreWebView2File>().Select(f => f.Path).ToList();

        try
        {
            var result = await HandleAsync(type, msg, dropped);
            if (id > 0) Post(new { replyTo = id, ok = true, data = result });
        }
        catch (Exception ex)
        {
            Log.Error("Comando " + type, ex);
            if (id > 0) Post(new { replyTo = id, ok = false, error = ex.Message });
            else Toast(ex.Message);
        }
    }

    private static List<string> Strings(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Array
            ? v.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString()!).ToList()
            : new();

    private static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static bool Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;

    private static int Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt32() : 0;

    private Game RequireGame(JsonElement msg) =>
        _lib.Find(Str(msg, "gameId")) ?? throw new InvalidOperationException("Esse jogo não está mais na biblioteca.");

    private async Task<object?> HandleAsync(string type, JsonElement msg, List<string>? dropped)
    {
        switch (type)
        {
            case "ready":
                _ready = true;
                _dirty = false;
                PushState();
                return null;

            case "launch":
            {
                var g = RequireGame(msg);
                _runner.Launch(g);
                if (_lib.Settings.HideOnLaunch) HideLauncher();
                return null;
            }
            case "resume": ResumeGame(); return null;
            case "stopGame": await _runner.CloseAsync(); return null;

            case "dropFiles":
            {
                int n = _lib.AddPaths(dropped ?? new(), "manual");
                Toast(n switch { 0 => "Nada novo para adicionar.", 1 => "1 jogo adicionado.", _ => $"{n} jogos adicionados." });
                return n;
            }
            case "pickFiles":
            {
                using var dlg = new OpenFileDialog
                {
                    Title = "Adicionar jogos ao Ludo",
                    Multiselect = true,
                    Filter = "Jogos, atalhos e ROMs|*.*",
                };
                if (dlg.ShowDialog(this) != DialogResult.OK) return 0;
                int n = _lib.AddPaths(dlg.FileNames, "manual");
                Toast(n == 1 ? "1 jogo adicionado." : $"{n} jogos adicionados.");
                return n;
            }
            case "pickGameFolder":
            {
                using var dlg = new FolderBrowserDialog { Description = "Escolha a pasta do jogo", UseDescriptionForTitle = true };
                if (dlg.ShowDialog(this) != DialogResult.OK) return 0;
                return _lib.AddPaths(new[] { dlg.SelectedPath }, "manual");
            }

            case "toggleFavorite":
            {
                var g = RequireGame(msg);
                _lib.Update(g.Id, x => x.Favorite = !x.Favorite);
                return null;
            }
            case "updateGame":
            {
                var g = RequireGame(msg);
                var data = msg.GetProperty("data");
                _lib.Update(g.Id, x =>
                {
                    foreach (var p in data.EnumerateObject())
                    {
                        var s = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString() : null;
                        if (s != null && s.Trim().Length == 0) s = null;
                        switch (p.Name)
                        {
                            case "title": if (s != null) x.Title = s.Trim(); break;
                            case "searchTerm": x.SearchTerm = s?.Trim(); break;
                            case "program": x.Program = s; break;
                            case "arguments": x.Arguments = s; break;
                            case "workingDir": x.WorkingDir = s; break;
                        }
                    }
                });
                return null;
            }
            case "removeGame": _lib.Remove(RequireGame(msg).Id); return null;
            case "identify":
            {
                var g = RequireGame(msg);
                await _lib.IdentifyAsync(g.Id, fetchArt: true, overwrite: true);
                return null;
            }
            case "openGameFolder": SystemIntegration.Reveal(RequireGame(msg).Origin ?? RequireGame(msg).Path); return null;

            case "searchArt":
                return await _lib.Art.SearchAsync(Str(msg, "term") ?? "");
            case "artOptions":
                return await _lib.Art.OptionsAsync(Str(msg, "source") ?? "sgdb", Int(msg, "sourceId"));
            case "applyCandidate":
            {
                var g = RequireGame(msg);
                await _lib.ApplyCandidateAsync(g.Id, Str(msg, "source") ?? "sgdb", Int(msg, "sourceId"),
                    Str(msg, "name"), overwrite: true, renameFromSource: false);
                return null;
            }
            case "setArtUrl":
                await _lib.SetArtFromUrlAsync(RequireGame(msg).Id, Str(msg, "kind") ?? "cover", Str(msg, "url") ?? "");
                return null;
            case "setArtFile":
            {
                var g = RequireGame(msg);
                using var dlg = new OpenFileDialog
                {
                    Title = "Escolha uma imagem",
                    Filter = "Imagens|*.png;*.jpg;*.jpeg;*.webp;*.gif|Todos os arquivos|*.*",
                };
                if (dlg.ShowDialog(this) != DialogResult.OK) return false;
                _lib.SetArtFromFile(g.Id, Str(msg, "kind") ?? "cover", dlg.FileName);
                return true;
            }
            case "clearArt": _lib.ClearArt(RequireGame(msg).Id, Str(msg, "kind") ?? ""); return null;
            case "fetchMissingArt":
                _ = _lib.FetchMissingArtAsync();
                return null;

            case "pickProgram":
            {
                using var dlg = new OpenFileDialog
                {
                    Title = Str(msg, "title") ?? "Escolha o programa",
                    Filter = "Programas|*.exe;*.bat;*.cmd;*.lnk|Todos os arquivos|*.*",
                };
                return dlg.ShowDialog(this) == DialogResult.OK ? dlg.FileName : null;
            }

            case "saveSettings": ApplySettings(msg.GetProperty("settings")); return null;
            case "setStartup":
                SystemIntegration.SetStartup(Bool(msg, "on"));
                MarkDirty();
                return null;
            case "setGameBarGuide":
                SystemIntegration.SetGameBarGuideDisabled(Bool(msg, "disabled"));
                MarkDirty();
                return null;

            case "addLibraryFolder":
            {
                using var dlg = new FolderBrowserDialog
                {
                    Description = "Pasta onde você vai colocar jogos, atalhos e ROMs",
                    UseDescriptionForTitle = true,
                };
                if (dlg.ShowDialog(this) != DialogResult.OK) return null;
                if (!_lib.Settings.LibraryFolders.Contains(dlg.SelectedPath, StringComparer.OrdinalIgnoreCase))
                    _lib.Settings.LibraryFolders.Add(dlg.SelectedPath);
                _lib.SaveSettings();
                await Task.Run(() => { _lib.ScanFolders(); });
                _lib.StartWatching();
                MarkDirty();
                return null;
            }
            // ---------- procura de jogos ----------
            case "scanLocations":
            {
                var locs = await Task.Run(GameScanner.Locations);
                var saved = _lib.Settings.ScanLocations;
                return new
                {
                    locations = locs.Select(l => new { path = l.Path, label = l.Label, detail = l.Detail, suggested = l.Suggested, drive = l.Drive }),
                    saved,
                    autoScan = _lib.Settings.AutoScan,
                    ignored = _lib.Settings.ScanIgnored.Count,
                };
            }
            case "pickScanFolder":
            {
                using var dlg = new FolderBrowserDialog { Description = "Onde procurar jogos", UseDescriptionForTitle = true };
                return dlg.ShowDialog(this) == DialogResult.OK ? dlg.SelectedPath : null;
            }
            case "startScan":
            {
                var paths = Strings(msg, "paths").Where(Directory.Exists).ToList();
                if (paths.Count == 0) throw new InvalidOperationException("Escolha pelo menos um lugar para procurar.");
                _lib.Settings.ScanLocations = paths;
                _lib.Settings.AutoScan = Bool(msg, "autoScan");
                _lib.SaveSettings();
                StartManualScan(paths);
                return null;
            }
            case "cancelScan":
                if (!_scanIsAuto) _scanCts?.Cancel();
                return null;
            case "addScanned":
            {
                var chosen = new HashSet<string>(Strings(msg, "exes"), StringComparer.OrdinalIgnoreCase);
                var refused = Strings(msg, "ignored");
                foreach (var r in refused)
                    if (!_lib.Settings.ScanIgnored.Contains(r, StringComparer.OrdinalIgnoreCase)) _lib.Settings.ScanIgnored.Add(r);
                if (refused.Count > 0) _lib.SaveSettings();
                var games = _scanResults.Where(c => chosen.Contains(c.Exe)).ToList();
                var created = await Task.Run(() => _lib.AddScanned(games));
                _scanResults = new();
                MarkDirty();
                return created.Count;
            }
            case "forgetIgnored":
                _lib.Settings.ScanIgnored.Clear();
                _lib.SaveSettings();
                MarkDirty();
                return null;

            case "removeLibraryFolder":
            {
                var path = Str(msg, "path");
                _lib.Settings.LibraryFolders.RemoveAll(f => string.Equals(f, path, StringComparison.OrdinalIgnoreCase));
                _lib.SaveSettings();
                await Task.Run(() => { _lib.ScanFolders(); });
                _lib.StartWatching();
                MarkDirty();
                return null;
            }
            case "openPath":
            {
                var path = Str(msg, "path");
                if (path != null)
                {
                    Directory.CreateDirectory(path);
                    SystemIntegration.Reveal(path);
                }
                return null;
            }

            case "saveAssociation":
            {
                var a = msg.GetProperty("association");
                var assocId = Str(a, "id");
                var existing = _lib.Settings.Associations.FirstOrDefault(x => x.Id == assocId);
                var target = existing ?? new Association();
                target.Name = Str(a, "name")?.Trim() ?? "";
                target.Extensions = Str(a, "extensions")?.Trim() ?? "";
                target.Program = Str(a, "program")?.Trim() ?? "";
                target.Arguments = string.IsNullOrWhiteSpace(Str(a, "arguments")) ? "\"{file}\"" : Str(a, "arguments")!;
                if (target.Program.Length == 0) throw new InvalidOperationException("Escolha o programa que abre esses arquivos.");
                if (!target.ExtensionList().Any()) throw new InvalidOperationException("Informe pelo menos uma extensão, como .z64");
                if (target.Name.Length == 0) target.Name = Path.GetFileNameWithoutExtension(target.Program);
                if (existing == null) _lib.Settings.Associations.Add(target);
                _lib.SaveSettings();
                MarkDirty();
                return null;
            }
            case "removeAssociation":
                _lib.Settings.Associations.RemoveAll(x => x.Id == Str(msg, "associationId"));
                _lib.SaveSettings();
                MarkDirty();
                return null;

            case "openCustomCss": SystemIntegration.OpenInEditor(AppPaths.CustomCss); return null;
            case "openUrl": SystemIntegration.OpenUrl(Str(msg, "url") ?? ""); return null;
            case "reload": _web.CoreWebView2?.Reload(); return null;
            case "toggleFullscreen":
                _lib.Settings.Fullscreen = !_lib.Settings.Fullscreen;
                _lib.SaveSettings();
                ApplyWindowMode();
                MarkDirty();
                return null;
            case "hide": HideLauncher(); return null;
            case "quit": Quit(); return null;
            case "power":
                SystemIntegration.Power(Str(msg, "action") ?? "");
                return null;
        }
        throw new InvalidOperationException("Comando desconhecido: " + type);
    }

    private void ApplySettings(JsonElement s)
    {
        var st = _lib.Settings;
        foreach (var p in s.EnumerateObject())
        {
            switch (p.Name)
            {
                case "theme": st.Theme = p.Value.GetString() ?? st.Theme; break;
                case "accent": st.Accent = p.Value.GetString() ?? st.Accent; break;
                case "adaptiveColor": st.AdaptiveColor = p.Value.GetBoolean(); break;
                case "showLogos": st.ShowLogos = p.Value.GetBoolean(); break;
                case "sounds": st.Sounds = p.Value.GetBoolean(); break;
                case "hideOnLaunch": st.HideOnLaunch = p.Value.GetBoolean(); break;
                case "guideOpens": st.GuideOpens = p.Value.GetBoolean(); break;
                case "autoScan": st.AutoScan = p.Value.GetBoolean(); break;
                case "closeCombo":
                    var c = p.Value.GetString();
                    st.CloseCombo = c is "back-start" or "lb-rb-back-start" or "guide" or "off" ? c : "back-start";
                    ApplyCloseCombo();
                    break;
                case "fullscreen": st.Fullscreen = p.Value.GetBoolean(); ApplyWindowMode(); break;
                case "steamGridDbKey":
                    var k = p.Value.ValueKind == JsonValueKind.String ? p.Value.GetString()?.Trim() : null;
                    st.SteamGridDbKey = string.IsNullOrEmpty(k) ? null : k;
                    break;
            }
        }
        _lib.SaveSettings();
        MarkDirty();
    }
}

internal static class AppIcon
{
    /// <summary>Ícone desenhado em código: um disco âmbar com o "play" recortado.</summary>
    public static Icon Create()
    {
        using var bmp = new Bitmap(64, 64);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(0x1C, 0x25, 0x48));
            using var path = RoundRect(new RectangleF(2, 2, 60, 60), 16);
            g.FillPath(bg, path);
            using var amber = new SolidBrush(Color.FromArgb(0xF2, 0xA9, 0x3B));
            g.FillEllipse(amber, 13, 13, 38, 38);
            using var dark = new SolidBrush(Color.FromArgb(0x1C, 0x25, 0x48));
            g.FillPolygon(dark, new[] { new PointF(27, 22), new PointF(27, 42), new PointF(43, 32) });
        }
        return Icon.FromHandle(bmp.GetHicon());
    }

    private static GraphicsPath RoundRect(RectangleF r, float radius)
    {
        var p = new GraphicsPath();
        float d = radius * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }
}
