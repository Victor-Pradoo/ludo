using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ludo;

public static class AppPaths
{
    /// <summary>LUDO_DATA permite rodar uma cópia de teste sem mexer na biblioteca de verdade.</summary>
    private static readonly string? Override = Environment.GetEnvironmentVariable("LUDO_DATA");

    public static readonly string Data = Override ?? System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ludo");

    public static string Art => System.IO.Path.Combine(Data, "art");
    public static string LibraryFile => System.IO.Path.Combine(Data, "library.json");
    public static string SettingsFile => System.IO.Path.Combine(Data, "settings.json");
    public static string CustomCss => System.IO.Path.Combine(Data, "custom.css");
    public static string LogFile => System.IO.Path.Combine(Data, "ludo.log");
    public static string Web => System.IO.Path.Combine(AppContext.BaseDirectory, "web");
    public static string WebViewData => Override != null
        ? System.IO.Path.Combine(Override, "WebView2")
        : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Ludo", "WebView2");
    public static string DefaultLibraryFolder => Override != null
        ? System.IO.Path.Combine(Override, "Biblioteca")
        : System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Ludo", "Biblioteca");

    public static void Ensure()
    {
        Directory.CreateDirectory(Data);
        Directory.CreateDirectory(Art);
        if (!File.Exists(CustomCss))
        {
            File.WriteAllText(CustomCss, """
                /* CSS personalizado do Ludo
                   Este arquivo é carregado depois do tema, então as regras daqui têm a palavra final.
                   Salve e use "Recarregar interface" em Configurações (ou F5) para ver o resultado.
                   Abra as ferramentas de desenvolvedor com F12 para inspecionar os elementos.

                   Exemplos (tire os comentários para usar):

                :root {
                  --accent: #ff4fa3;
                  --bg: #10142a;
                  --bg-2: #1b2142;
                  --ink: #f6f2ff;
                  --font-display: "Impact", sans-serif;
                  --cover-radius: 0;
                }

                #hero-title { text-transform: uppercase; }
                */

                """);
        }
    }
}

public static class Json
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    public static T Load<T>(string path) where T : new()
    {
        try
        {
            if (File.Exists(path))
                return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) ?? new T();
        }
        catch (Exception ex)
        {
            Log.Error("Falha ao ler " + path, ex);
            try { File.Copy(path, path + ".corrompido", true); } catch { }
        }
        return new T();
    }

    public static void Save<T>(string path, T value)
    {
        var tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(value, Options));
        File.Move(tmp, path, true);
    }
}

public static class Log
{
    private static readonly object Sync = new();

    public static void Info(string msg) => Write("INFO", msg);
    public static void Error(string msg, Exception? ex) => Write("ERRO", msg + (ex == null ? "" : ": " + ex));

    private static void Write(string level, string msg)
    {
        try
        {
            lock (Sync)
            {
                var fi = new FileInfo(AppPaths.LogFile);
                if (fi.Exists && fi.Length > 1_000_000) fi.Delete();
                File.AppendAllText(AppPaths.LogFile, $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} [{level}] {msg}{Environment.NewLine}");
            }
        }
        catch { }
    }
}

public sealed class Game
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    /// <summary>O que o usuário colocou na biblioteca (arquivo, atalho ou pasta).</summary>
    public string? Origin { get; set; }
    /// <summary>O que é aberto ao jogar.</summary>
    public string Path { get; set; } = "";
    public string Source { get; set; } = "manual"; // manual | pasta
    public string Title { get; set; } = "";
    public string? SearchTerm { get; set; }
    public string? DetectedBy { get; set; }
    public string? RomTitle { get; set; }
    public int? SteamAppId { get; set; }
    public int? SgdbId { get; set; }

    public string? Cover { get; set; }
    public string? Hero { get; set; }
    public string? Logo { get; set; }
    public string? Icon { get; set; }
    public string? Color { get; set; }

    public string? Program { get; set; }
    public string? Arguments { get; set; }
    public string? WorkingDir { get; set; }

    public bool Favorite { get; set; }
    public bool Hidden { get; set; }
    public DateTime Added { get; set; } = DateTime.Now;
    public DateTime? LastPlayed { get; set; }
    public long PlaySeconds { get; set; }

    /// <summary>Estado temporário mostrado na interface (ex.: "identificando").</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public string? Status { get; set; }

    public Game Clone() => (Game)MemberwiseClone();
}

public sealed class Association
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "";
    public string Extensions { get; set; } = "";
    public string Program { get; set; } = "";
    public string Arguments { get; set; } = "\"{file}\"";

    public IEnumerable<string> ExtensionList() =>
        Extensions.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(e => "." + e.Trim().TrimStart('*').TrimStart('.').ToLowerInvariant());

    public bool Matches(string ext) => ExtensionList().Contains(ext.ToLowerInvariant());
}

public sealed class Settings
{
    public string? SteamGridDbKey { get; set; }
    public bool GuideOpens { get; set; } = true;
    /// <summary>Combinação segurada para fechar o jogo: back-start, lb-rb-back-start, guide ou off.</summary>
    public string CloseCombo { get; set; } = "back-start";
    public bool Fullscreen { get; set; } = true;
    public bool HideOnLaunch { get; set; } = true;
    public string Theme { get; set; } = "noite";
    public bool AdaptiveColor { get; set; } = true;
    public string Accent { get; set; } = "#f2a93b";
    public bool ShowLogos { get; set; } = true;
    public bool Sounds { get; set; } = true;
    public List<string> LibraryFolders { get; set; } = new();
    public List<Association> Associations { get; set; } = new();
    /// <summary>Lugares escolhidos na procura de jogos (pastas ou discos).</summary>
    public List<string> ScanLocations { get; set; } = new();
    /// <summary>Procurar jogos novos nesses lugares sozinho, de tempos em tempos.</summary>
    public bool AutoScan { get; set; }
    /// <summary>Executáveis que o usuário não quis adicionar: a procura não sugere de novo.</summary>
    public List<string> ScanIgnored { get; set; } = new();
    public DateTime? LastAutoScan { get; set; }
    public bool FirstRunDone { get; set; }
}
