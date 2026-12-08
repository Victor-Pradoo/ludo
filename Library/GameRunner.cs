using System.Diagnostics;

namespace Ludo.Library;

/// <summary>Abre jogos, acompanha se ainda estão rodando e conta o tempo de jogo.</summary>
public sealed class GameRunner
{
    private readonly LibraryService _lib;
    private readonly System.Threading.Timer _timer;
    private Process? _process;
    private string? _folder;

    public Game? Current { get; private set; }
    public DateTime Started { get; private set; }
    public event Action? StateChanged;

    public GameRunner(LibraryService lib)
    {
        _lib = lib;
        _timer = new System.Threading.Timer(_ => Tick(), null, 3000, 3000);
    }

    public void Launch(Game g)
    {
        if (Current != null) End();

        var file = g.Path;
        var ext = Path.GetExtension(file).ToLowerInvariant();
        bool isUrl = file.Contains("://");
        if (!isUrl && !File.Exists(file) && !Directory.Exists(file))
            throw new InvalidOperationException("O arquivo não existe mais: " + file);

        ProcessStartInfo psi;
        string? trackFolder = null;
        var assoc = ext == ".exe" ? null : _lib.Settings.Associations.FirstOrDefault(a => a.Matches(ext));

        if (!string.IsNullOrWhiteSpace(g.Program))
        {
            psi = new ProcessStartInfo(g.Program, Expand(string.IsNullOrWhiteSpace(g.Arguments) ? "\"{file}\"" : g.Arguments, file))
            {
                UseShellExecute = true,
                WorkingDirectory = g.WorkingDir ?? Path.GetDirectoryName(g.Program) ?? "",
            };
        }
        else if (assoc != null)
        {
            psi = new ProcessStartInfo(assoc.Program, Expand(string.IsNullOrWhiteSpace(g.Arguments) ? assoc.Arguments : g.Arguments, file))
            {
                UseShellExecute = true,
                WorkingDirectory = g.WorkingDir ?? Path.GetDirectoryName(assoc.Program) ?? "",
            };
        }
        else
        {
            psi = new ProcessStartInfo(file)
            {
                UseShellExecute = true,
                Arguments = Expand(g.Arguments ?? "", file),
                WorkingDirectory = g.WorkingDir ?? (File.Exists(file) ? Path.GetDirectoryName(file) ?? "" : ""),
            };
            string? exe = ext switch
            {
                ".exe" => file,
                ".lnk" => Identifier.ResolveShortcut(file),
                _ => null,
            };
            if (exe != null && exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            {
                var dir = Path.GetDirectoryName(exe);
                // Não acompanha pela pasta se ela for a raiz de um disco ou uma pasta genérica cheia de jogos.
                if (dir != null && Path.GetPathRoot(dir)?.TrimEnd('\\') != dir.TrimEnd('\\'))
                    trackFolder = dir.TrimEnd('\\') + "\\";
            }
        }

        Log.Info($"Abrindo {g.Title}: {psi.FileName} {psi.Arguments}");
        var p = Process.Start(psi);

        _lib.Update(g.Id, x => x.LastPlayed = DateTime.Now);

        if (p == null && trackFolder == null)
        {
            // Ex.: steam://… — o próprio cliente da loja cuida do jogo; não temos como acompanhar.
            StateChanged?.Invoke();
            return;
        }

        Current = g;
        Started = DateTime.Now;
        _process = p;
        _folder = trackFolder;
        StateChanged?.Invoke();
    }

    private static string Expand(string template, string file) =>
        template.Replace("{file}", file)
            .Replace("{dir}", Path.GetDirectoryName(file) ?? "")
            .Replace("{name}", Path.GetFileNameWithoutExtension(file));

    private void Tick()
    {
        var g = Current;
        if (g == null) return;
        // Os primeiros segundos não contam: muitos jogos abrem por um "launcher" que fecha logo em seguida.
        if ((DateTime.Now - Started).TotalSeconds < 15) return;
        if (!IsAlive()) End();
    }

    private bool IsAlive()
    {
        try
        {
            if (_process != null && !_process.HasExited) return true;
        }
        catch { return true; }
        return _folder != null && ProcessesInFolder(_folder).Count > 0;
    }

    private static List<Process> ProcessesInFolder(string folder)
    {
        var list = new List<Process>();
        int me = Environment.ProcessId;
        foreach (var p in Process.GetProcesses())
        {
            if (p.Id == me || p.Id <= 4) { p.Dispose(); continue; }
            var path = Native.ProcessPath(p.Id);
            if (path != null && path.StartsWith(folder, StringComparison.OrdinalIgnoreCase)) list.Add(p);
            else p.Dispose();
        }
        return list;
    }

    private void End()
    {
        var g = Current;
        if (g == null) return;
        var seconds = (long)(DateTime.Now - Started).TotalSeconds;
        Current = null;
        _process = null;
        _folder = null;
        _lib.Update(g.Id, x => x.PlaySeconds += Math.Max(0, seconds));
        Log.Info($"{g.Title} fechado após {seconds}s");
        StateChanged?.Invoke();
    }

    /// <summary>
    /// Fecha o jogo com educação: pede para as janelas dele fecharem (emuladores e jogos gravam o
    /// progresso nessa hora) e, se em alguns segundos ele não fechar, encerra à força.
    /// Devolve o jogo que foi fechado, ou null se não havia nenhum.
    /// </summary>
    public async Task<Game?> CloseAsync(int graceMs = 4000)
    {
        var g = Current;
        if (g == null) return null;

        var procs = new List<Process>();
        try { if (_process != null && !_process.HasExited) procs.Add(_process); } catch { }
        if (_folder != null) procs.AddRange(ProcessesInFolder(_folder));

        var asked = new HashSet<int>();
        foreach (var p in procs)
        {
            try { if (!p.HasExited && asked.Add(p.Id)) p.CloseMainWindow(); } catch { }
        }

        var sw = Stopwatch.StartNew();
        while (sw.ElapsedMilliseconds < graceMs)
        {
            await Task.Delay(250);
            if (Current != g) return g; // o Tick já percebeu que fechou
            if (!IsAlive()) break;
        }

        if (Current == g)
        {
            if (IsAlive())
            {
                Log.Info($"{g.Title} não fechou sozinho; encerrando à força");
                Stop();
            }
            else End();
        }
        foreach (var p in procs) if (p != _process) p.Dispose();
        return g;
    }

    /// <summary>Fecha o jogo atual à força (e tudo o que ele abriu na pasta dele).</summary>
    public void Stop()
    {
        try { _process?.Kill(true); } catch { }
        if (_folder != null)
            foreach (var p in ProcessesInFolder(_folder))
            {
                try { p.Kill(true); } catch { }
                p.Dispose();
            }
        End();
    }

    /// <summary>Janela principal do jogo atual, para devolvê-la ao primeiro plano.</summary>
    public IntPtr FindGameWindow()
    {
        try
        {
            if (_process != null && !_process.HasExited)
            {
                _process.Refresh();
                if (_process.MainWindowHandle != IntPtr.Zero) return _process.MainWindowHandle;
            }
        }
        catch { }
        if (_folder != null)
            foreach (var p in ProcessesInFolder(_folder))
            {
                using (p)
                {
                    try { if (p.MainWindowHandle != IntPtr.Zero) return p.MainWindowHandle; } catch { }
                }
            }
        return IntPtr.Zero;
    }
}
