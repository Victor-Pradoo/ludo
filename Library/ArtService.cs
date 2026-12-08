using System.Drawing.Imaging;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;

namespace Ludo.Library;

public sealed record Candidate(string Source, int Id, string Name, string? Year);
public sealed record ArtOption(string Url, string Thumb, string Source);

public sealed class ArtOptions
{
    public List<ArtOption> Covers { get; } = new();
    public List<ArtOption> Heroes { get; } = new();
    public List<ArtOption> Logos { get; } = new();
    public string? Name { get; set; }
}

/// <summary>Busca e guarda as imagens dos jogos (Steam sem chave; SteamGridDB com chave).</summary>
public sealed class ArtService
{
    private const string Sgdb = "https://www.steamgriddb.com/api/v2";
    private const string SteamAssets = "https://shared.steamstatic.com/store_item_assets/";
    private static readonly HttpClient Http = CreateClient();
    private readonly Func<string?> _key;

    public ArtService(Func<string?> key) => _key = key;

    private static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("Ludo/1.0");
        return h;
    }

    public bool HasKey => !string.IsNullOrWhiteSpace(_key());

    // ---------------- busca ----------------

    public async Task<List<Candidate>> SearchAsync(string term)
    {
        var list = new List<Candidate>();
        term = term.Trim();
        if (term.Length == 0) return list;

        var sgdb = SearchSgdbAsync(term);
        var steam = SearchSteamAsync(term);
        list.AddRange(await sgdb);
        foreach (var c in await steam)
            if (!list.Any(x => x.Source == "steam" && x.Id == c.Id)) list.Add(c);
        return list;
    }

    private async Task<List<Candidate>> SearchSgdbAsync(string term)
    {
        var list = new List<Candidate>();
        var data = await SgdbGetAsync("/search/autocomplete/" + Uri.EscapeDataString(term));
        if (data is not { ValueKind: JsonValueKind.Array } arr) return list;
        foreach (var g in arr.EnumerateArray().Take(12))
        {
            string? year = null;
            if (g.TryGetProperty("release_date", out var rd) && rd.ValueKind == JsonValueKind.Number)
                year = DateTimeOffset.FromUnixTimeSeconds(rd.GetInt64()).Year.ToString();
            list.Add(new Candidate("sgdb", g.GetProperty("id").GetInt32(), g.GetProperty("name").GetString() ?? "", year));
        }
        return list;
    }

    private static async Task<List<Candidate>> SearchSteamAsync(string term)
    {
        var list = new List<Candidate>();
        try
        {
            var json = await Http.GetStringAsync(
                "https://store.steampowered.com/api/storesearch/?l=english&cc=US&term=" + Uri.EscapeDataString(term));
            using var doc = JsonDocument.Parse(json);
            if (!doc.RootElement.TryGetProperty("items", out var items)) return list;
            foreach (var it in items.EnumerateArray().Take(8))
            {
                if (it.TryGetProperty("type", out var t) && t.GetString() != "app") continue;
                list.Add(new Candidate("steam", it.GetProperty("id").GetInt32(), it.GetProperty("name").GetString() ?? "", null));
            }
        }
        catch (Exception ex) { Log.Error("Busca na Steam", ex); }
        return list;
    }

    public static (Candidate Candidate, double Score)? PickBest(string term, IEnumerable<Candidate> candidates)
    {
        (Candidate, double)? best = null;
        foreach (var c in candidates)
        {
            var s = TextUtil.Similarity(term, c.Name);
            if (c.Source == "sgdb") s += 0.01; // em empate, o SteamGridDB tem mais variedade de arte
            if (best == null || s > best.Value.Item2) best = (c, s);
        }
        return best is { } b && b.Item2 >= 0.6 ? b : null;
    }

    // ---------------- opções de arte ----------------

    public async Task<ArtOptions> OptionsAsync(string source, int id)
    {
        var o = new ArtOptions();
        int? sgdbId = null;

        if (source == "steam")
        {
            await AddSteamAssetsAsync(o, id);
            try
            {
                if (await SgdbGetAsync($"/games/steam/{id}") is { ValueKind: JsonValueKind.Object } g)
                    sgdbId = g.GetProperty("id").GetInt32();
            }
            catch { }
        }
        else
        {
            sgdbId = id;
        }

        if (sgdbId is int sid)
        {
            await Task.WhenAll(
                AddSgdbAsync(o.Covers, $"/grids/game/{sid}?dimensions=600x900,342x482,660x930&types=static&nsfw=false&humor=false"),
                AddSgdbAsync(o.Heroes, $"/heroes/game/{sid}?types=static&nsfw=false&humor=false"),
                AddSgdbAsync(o.Logos, $"/logos/game/{sid}?types=static&nsfw=false&humor=false"));
        }
        return o;
    }

    private static async Task AddSteamAssetsAsync(ArtOptions o, int appId)
    {
        string? fmt = null, cover = null, hero = null;
        try
        {
            var input = $"{{\"ids\":[{{\"appid\":{appId}}}],\"context\":{{\"language\":\"brazilian\",\"country_code\":\"BR\"}},\"data_request\":{{\"include_assets\":true}}}}";
            var json = await Http.GetStringAsync(
                "https://api.steampowered.com/IStoreBrowseService/GetItems/v1?input_json=" + Uri.EscapeDataString(input));
            using var doc = JsonDocument.Parse(json);
            var item = doc.RootElement.GetProperty("response").GetProperty("store_items")[0];
            if (item.TryGetProperty("name", out var n)) o.Name = n.GetString();
            if (item.TryGetProperty("assets", out var a))
            {
                fmt = a.TryGetProperty("asset_url_format", out var f) ? f.GetString() : null;
                cover = Prop(a, "library_capsule_2x") ?? Prop(a, "library_capsule");
                hero = Prop(a, "library_hero_2x") ?? Prop(a, "library_hero");
            }
        }
        catch (Exception ex) { Log.Error("Arte da Steam " + appId, ex); }

        string Url(string file) => fmt != null
            ? SteamAssets + fmt.Replace("${FILENAME}", file)
            : $"{SteamAssets}steam/apps/{appId}/{file}";

        var legacy = $"{SteamAssets}steam/apps/{appId}/";
        o.Covers.Add(new ArtOption(cover != null ? Url(cover) : legacy + "library_600x900_2x.jpg",
            cover != null ? Url(cover) : legacy + "library_600x900.jpg", "Steam"));
        o.Heroes.Add(new ArtOption(hero != null ? Url(hero) : legacy + "library_hero.jpg",
            hero != null ? Url(hero) : legacy + "library_hero.jpg", "Steam"));
        o.Logos.Add(new ArtOption(legacy + "logo.png", legacy + "logo.png", "Steam"));

        static string? Prop(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() : null;
    }

    private async Task AddSgdbAsync(List<ArtOption> target, string path)
    {
        try
        {
            if (await SgdbGetAsync(path) is not { ValueKind: JsonValueKind.Array } arr) return;
            var found = new List<ArtOption>();
            foreach (var g in arr.EnumerateArray().Take(30))
            {
                var url = g.GetProperty("url").GetString();
                var thumb = g.TryGetProperty("thumb", out var t) ? t.GetString() : url;
                if (url != null) found.Add(new ArtOption(url, thumb ?? url, "SteamGridDB"));
            }
            lock (target) target.AddRange(found);
        }
        catch (Exception ex) { Log.Error("SteamGridDB " + path, ex); }
    }

    private async Task<JsonElement?> SgdbGetAsync(string path)
    {
        var key = _key();
        if (string.IsNullOrWhiteSpace(key)) return null;
        using var req = new HttpRequestMessage(HttpMethod.Get, Sgdb + path);
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key.Trim());
        try
        {
            using var res = await Http.SendAsync(req);
            if (res.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                throw new InvalidOperationException("O SteamGridDB recusou a chave da API. Confira a chave em Configurações.");
            if (!res.IsSuccessStatusCode) return null;
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync());
            var root = doc.RootElement;
            if (!root.TryGetProperty("success", out var ok) || !ok.GetBoolean()) return null;
            return root.GetProperty("data").Clone();
        }
        catch (InvalidOperationException) { throw; }
        catch (Exception ex)
        {
            Log.Error("SteamGridDB " + path, ex);
            return null;
        }
    }

    public async Task<string?> SteamNameAsync(int appId)
    {
        var o = new ArtOptions();
        await AddSteamAssetsAsync(o, appId);
        return o.Name;
    }

    // ---------------- arquivos ----------------

    public static string NewFileName(string gameId, string kind, string ext) =>
        $"{gameId}-{kind}-{DateTime.UtcNow.Ticks:x}{ext}";

    public async Task<string?> DownloadAsync(string url, string gameId, string kind)
    {
        try
        {
            using var res = await Http.GetAsync(url);
            if (!res.IsSuccessStatusCode) return null;
            var type = res.Content.Headers.ContentType?.MediaType ?? "";
            if (!type.StartsWith("image/")) return null;
            var bytes = await res.Content.ReadAsByteArrayAsync();
            if (bytes.Length < 1024) return null;
            var ext = type switch
            {
                "image/png" => ".png",
                "image/webp" => ".webp",
                "image/gif" => ".gif",
                _ => ".jpg",
            };
            var name = NewFileName(gameId, kind, ext);
            await File.WriteAllBytesAsync(Path.Combine(AppPaths.Art, name), bytes);
            return name;
        }
        catch (Exception ex)
        {
            Log.Error("Download " + url, ex);
            return null;
        }
    }

    public static string? ImportLocal(string file, string gameId, string kind)
    {
        try
        {
            var ext = Path.GetExtension(file).ToLowerInvariant();
            if (ext == ".jpeg") ext = ".jpg";
            var name = NewFileName(gameId, kind, ext);
            File.Copy(file, Path.Combine(AppPaths.Art, name), true);
            return name;
        }
        catch (Exception ex)
        {
            Log.Error("Importar imagem " + file, ex);
            return null;
        }
    }

    /// <summary>Extrai o ícone do arquivo em alta resolução (até 256 px), com transparência.</summary>
    private static readonly object IconLock = new();

    public static string? ExtractIcon(string? path, string gameId)
    {
        if (string.IsNullOrEmpty(path) || (!File.Exists(path) && !Directory.Exists(path))) return null;
        // As APIs de ícone do Shell são COM e só são confiáveis numa thread STA, uma chamada por vez.
        string? result = null;
        lock (IconLock)
        {
            var t = new Thread(() => result = ExtractIconSta(path, gameId)) { IsBackground = true };
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            t.Join(TimeSpan.FromSeconds(15));
        }
        return result;
    }

    private static string? ExtractIconSta(string path, string gameId)
    {
        IntPtr hbm = IntPtr.Zero;
        try
        {
            Native.SHCreateItemFromParsingName(path, IntPtr.Zero,
                new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), out var factory);
            int hr = factory.GetImage(new Native.Size { cx = 256, cy = 256 }, 0x4 | 0x1 /* ICONONLY | BIGGERSIZEOK */, out hbm);
            System.Runtime.InteropServices.Marshal.ReleaseComObject(factory);
            if (hr != 0 || hbm == IntPtr.Zero)
            {
                Log.Info($"Sem ícone para {path} (0x{hr:x8})");
                return null;
            }

            using var bmp = HBitmapToBitmap(hbm);
            if (bmp == null) return null;
            var name = NewFileName(gameId, "icon", ".png");
            bmp.Save(Path.Combine(AppPaths.Art, name), ImageFormat.Png);
            return name;
        }
        catch (Exception ex)
        {
            Log.Error("Ícone " + path, ex);
            return null;
        }
        finally
        {
            if (hbm != IntPtr.Zero) Native.DeleteObject(hbm);
        }
    }

    private static Bitmap? HBitmapToBitmap(IntPtr hbm)
    {
        var bm = new Native.Bitmap();
        Native.GetObject(hbm, System.Runtime.InteropServices.Marshal.SizeOf<Native.Bitmap>(), ref bm);
        if (bm.bmBits == IntPtr.Zero || bm.bmBitsPixel != 32) return Image.FromHbitmap(hbm);

        int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
        using var src = new Bitmap(w, h, bm.bmWidthBytes, PixelFormat.Format32bppPArgb, bm.bmBits);
        var result = new Bitmap(w, h, PixelFormat.Format32bppArgb);
        using (var g = Graphics.FromImage(result)) g.DrawImage(src, 0, 0, w, h);
        // A imagem vem de baixo para cima (DIB). Se o topo estiver vazio e a base não, ela já está certa.
        result.RotateFlip(RotateFlipType.RotateNoneFlipY);
        return result;
    }

    /// <summary>Uma cor marcante da imagem, usada para tingir a interface.</summary>
    public static string? DominantColor(string? file)
    {
        if (file == null) return null;
        try
        {
            using var src = Image.FromFile(file);
            using var small = new Bitmap(src, new Size(32, 32));
            double r = 0, g = 0, b = 0, wsum = 0;
            for (int y = 0; y < 32; y++)
            for (int x = 0; x < 32; x++)
            {
                var c = small.GetPixel(x, y);
                if (c.A < 128) continue;
                float sat = c.GetSaturation(), bri = c.GetBrightness();
                if (bri < 0.12 || bri > 0.92) continue;
                double w = 0.05 + sat * sat;
                r += c.R * w; g += c.G * w; b += c.B * w; wsum += w;
            }
            if (wsum == 0) return null;
            var avg = Color.FromArgb((int)(r / wsum), (int)(g / wsum), (int)(b / wsum));
            // Ajusta para servir de cor de destaque: saturada e com luminosidade média.
            double hue = avg.GetHue();
            double s = Math.Max(avg.GetSaturation(), 0.55);
            double l = Math.Clamp(avg.GetBrightness(), 0.55, 0.66);
            var c2 = FromHsl(hue, s, l);
            return $"#{c2.R:x2}{c2.G:x2}{c2.B:x2}";
        }
        catch { return null; }
    }

    private static Color FromHsl(double h, double s, double l)
    {
        double c = (1 - Math.Abs(2 * l - 1)) * s;
        double hp = h / 60.0;
        double x = c * (1 - Math.Abs(hp % 2 - 1));
        (double r, double g, double b) = hp switch
        {
            < 1 => (c, x, 0d),
            < 2 => (x, c, 0d),
            < 3 => (0d, c, x),
            < 4 => (0d, x, c),
            < 5 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        double m = l - c / 2;
        return Color.FromArgb((int)Math.Round((r + m) * 255), (int)Math.Round((g + m) * 255), (int)Math.Round((b + m) * 255));
    }
}
