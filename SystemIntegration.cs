using System.Diagnostics;
using Microsoft.Win32;

namespace Ludo;

internal static class SystemIntegration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunName = "Ludo";
    private const string GameBarKey = @"Software\Microsoft\GameBar";

    public static bool IsStartupEnabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(RunKey);
        return k?.GetValue(RunName) is string v
               && v.Contains(Environment.ProcessPath ?? "?", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Inicia com o Windows em segundo plano (--tray): o botão do controle traz o Ludo para a frente.</summary>
    public static void SetStartup(bool on)
    {
        using var k = Registry.CurrentUser.CreateSubKey(RunKey);
        if (on) k.SetValue(RunName, $"\"{Environment.ProcessPath}\" --tray");
        else k.DeleteValue(RunName, false);
    }

    /// <summary>Se o botão Xbox está configurado para NÃO abrir a Xbox Game Bar.</summary>
    public static bool IsGameBarGuideDisabled()
    {
        using var k = Registry.CurrentUser.OpenSubKey(GameBarKey);
        return k?.GetValue("UseNexusForGameBarEnabled") is int v && v == 0;
    }

    public static void SetGameBarGuideDisabled(bool disabled)
    {
        using var k = Registry.CurrentUser.CreateSubKey(GameBarKey);
        k.SetValue("UseNexusForGameBarEnabled", disabled ? 0 : 1, RegistryValueKind.DWord);
    }

    public static void Power(string action)
    {
        switch (action)
        {
            case "sleep":
                Application.SetSuspendState(PowerState.Suspend, false, false);
                break;
            case "shutdown":
                Process.Start(new ProcessStartInfo("shutdown", "/s /t 0") { CreateNoWindow = true, UseShellExecute = false });
                break;
            case "restart":
                Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
                break;
        }
    }

    public static void OpenUrl(string url)
    {
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps)
            Process.Start(new ProcessStartInfo(u.ToString()) { UseShellExecute = true });
    }

    public static void Reveal(string path)
    {
        if (File.Exists(path)) Process.Start("explorer.exe", $"/select,\"{path}\"");
        else if (Directory.Exists(path)) Process.Start("explorer.exe", $"\"{path}\"");
    }

    public static void OpenInEditor(string path) =>
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
}
