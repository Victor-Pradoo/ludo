namespace Ludo;

internal static class Program
{
    public const string ShowEventName = "Ludo.Launcher.Show";

    [STAThread]
    private static void Main(string[] args)
    {
        // Uma instância só: se o Ludo já estiver rodando, pede para ele aparecer e sai.
        using var mutex = new Mutex(true, "Ludo.Launcher.SingleInstance", out bool first);
        if (!first)
        {
            try
            {
                using var ev = EventWaitHandle.OpenExisting(ShowEventName);
                ev.Set();
            }
            catch { }
            return;
        }

        using var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, ShowEventName);
        AppPaths.Ensure();
        Log.Info("Ludo iniciado " + string.Join(' ', args));

        Application.ThreadException += (_, e) => Log.Error("UI", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log.Error("Fatal", e.ExceptionObject as Exception);

        ApplicationConfiguration.Initialize();
        var startHidden = args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        Application.Run(new MainForm(startHidden, showEvent));
        GC.KeepAlive(mutex);
    }
}
