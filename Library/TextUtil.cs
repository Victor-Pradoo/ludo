using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Ludo.Library;

public static class TextUtil
{
    private static readonly HashSet<string> SmallWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "of", "the", "and", "a", "an", "in", "on", "to", "at", "for", "vs",
        "de", "da", "do", "das", "dos", "e", "o", "os", "as", "no", "na",
    };

    private static readonly HashSet<string> StopTokens = new()
    {
        "the", "a", "an", "of", "and", "de", "da", "do", "o", "e", "edition", "game", "goty",
    };

    /// <summary>Transforma nomes de arquivo em um título legível.</summary>
    public static string CleanTitle(string raw)
    {
        var s = raw;
        s = s.Replace('™', ' ').Replace('®', ' ').Replace('©', ' ');
        s = Regex.Replace(s, @"[\(\[\{][^\)\]\}]*[\)\]\}]", " ");                 // (USA) [!] {v1}
        // sites de onde o jogo foi baixado: "Jogo-SteamRIP.com", "Jogo.RexaGames.com"
        s = Regex.Replace(s, @"[\s._-]*(www\.)?[A-Za-z0-9-]+\.(com|net|org|ru|xyz)\b", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"-?(Win64|Win32|WinGDK)?-Shipping$", "", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\bv?\d+(\.\d+){1,3}[a-z]?\b", " ", RegexOptions.IgnoreCase); // versões
        s = s.Replace('_', ' ').Replace('.', ' ').Replace('+', ' ');
        if (!s.Contains(' ') && Regex.IsMatch(s, "[a-z][A-Z]"))
            s = Regex.Replace(s, @"(?<=[a-z])(?=[A-Z])|(?<=[A-Za-z])(?=\d)", " "); // OcarinaOfTime
        s = Regex.Replace(s, @"\b(x64|x86|win64|win32|dx11|dx12|final|repack|multi\d*|portable|retail|fitgirl|dodi|elamigos|steamrip|codex|skidrow|empress|tenoke)\b", " ",
            RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', '-', ',');
        // "Legend of Zelda, The - Ocarina of Time" -> "The Legend of Zelda - Ocarina of Time"
        s = Regex.Replace(s, @"^(.+?), (The|A|An|O|A|Os|As)\b", "$2 $1");
        if (s.Length > 0 && (s == s.ToLowerInvariant() || s == s.ToUpperInvariant()))
            s = TitleCase(s);
        return s;
    }

    public static string TitleCase(string s)
    {
        var words = s.ToLowerInvariant().Split(' ');
        for (int i = 0; i < words.Length; i++)
        {
            var w = words[i];
            if (w.Length == 0) continue;
            if (i > 0 && SmallWords.Contains(w)) continue;
            if (Regex.IsMatch(w, @"^(i{1,3}|iv|v|vi{1,3}|ix|x)$")) { words[i] = w.ToUpperInvariant(); continue; }
            words[i] = char.ToUpper(w[0], CultureInfo.InvariantCulture) + w[1..];
        }
        return string.Join(' ', words);
    }

    public static string Normalize(string s)
    {
        var d = s.Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(d.Length);
        foreach (var c in d)
        {
            var cat = CharUnicodeInfo.GetUnicodeCategory(c);
            if (cat == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : ' ');
        }
        return Regex.Replace(sb.ToString(), @"\s+", " ").Trim();
    }

    private static List<string> Tokens(string s) =>
        Normalize(s).Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(RomanToArabic)
            .Where(t => !StopTokens.Contains(t)).ToList();

    private static string RomanToArabic(string t) => t switch
    {
        "ii" => "2", "iii" => "3", "iv" => "4", "v" => "5", "vi" => "6", "vii" => "7", "viii" => "8", "ix" => "9",
        _ => t,
    };

    /// <summary>Semelhança entre 0 e 1 entre dois títulos de jogo.</summary>
    public static double Similarity(string a, string b)
    {
        var ta = Tokens(a);
        var tb = Tokens(b);
        if (ta.Count == 0 || tb.Count == 0) return 0;
        var ja = string.Concat(ta);
        var jb = string.Concat(tb);
        if (ja == jb) return 1;

        double dice = Dice(ja, jb);
        // Todas as palavras do mais curto aparecem no mais longo: "zelda ocarina time" ⊂ "legend zelda ocarina time"
        var (shortT, longT) = ta.Count <= tb.Count ? (ta, tb) : (tb, ta);
        if (shortT.All(longT.Contains))
        {
            double coverage = (double)shortT.Count / longT.Count;
            dice = Math.Max(dice, 0.62 + 0.36 * coverage);
        }
        // Números diferentes (sequências) pesam contra: "Dark Souls 2" ≠ "Dark Souls 3"
        var na = ta.Where(t => t.All(char.IsDigit)).ToHashSet();
        var nb = tb.Where(t => t.All(char.IsDigit)).ToHashSet();
        if (!na.SetEquals(nb)) dice -= 0.25;
        return Math.Clamp(dice, 0, 1);
    }

    private static double Dice(string a, string b)
    {
        if (a.Length < 2 || b.Length < 2) return a == b ? 1 : 0;
        var bigrams = new Dictionary<string, int>();
        for (int i = 0; i < a.Length - 1; i++)
        {
            var k = a.Substring(i, 2);
            bigrams[k] = bigrams.GetValueOrDefault(k) + 1;
        }
        int hits = 0;
        for (int i = 0; i < b.Length - 1; i++)
        {
            var k = b.Substring(i, 2);
            if (bigrams.TryGetValue(k, out var c) && c > 0) { hits++; bigrams[k] = c - 1; }
        }
        return 2.0 * hits / (a.Length - 1 + b.Length - 1);
    }
}
