using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace MioRicettario.Core.Text;

public static partial class TextUtils
{
    /// <summary>Toglie emoji, simboli e punti elenco all'inizio di una riga ("🥚• 2 uova" → "2 uova").</summary>
    public static string StripLeadingDecorations(string line)
    {
        var i = 0;
        while (i < line.Length)
        {
            var c = line[i];
            if (char.IsLetterOrDigit(c) || c == '(' || c == '½' || c == '¼' || c == '¾') break;
            i++;
        }
        return line[i..].Trim();
    }

    /// <summary>Toglie emoji e simboli ovunque, lasciando lettere, numeri e punteggiatura comune.</summary>
    public static string RemoveEmoji(string text)
    {
        var sb = new StringBuilder(text.Length);
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            var el = e.GetTextElement();
            var rune = Rune.GetRuneAt(el, 0);
            var cat = Rune.GetUnicodeCategory(rune);
            var isSymbol = cat is UnicodeCategory.OtherSymbol or UnicodeCategory.ModifierSymbol or UnicodeCategory.Surrogate
                           || rune.Value is >= 0x1F000 and <= 0x1FAFF
                           || rune.Value is >= 0x2600 and <= 0x27BF
                           || rune.Value is 0xFE0F or 0x200D;
            if (!isSymbol) sb.Append(el);
        }
        return MultiSpaceRegex().Replace(sb.ToString(), " ").Trim();
    }

    /// <summary>Spezza un blocco di testo in gruppi di 1-2 frasi, per i procedimenti scritti tutti di seguito.</summary>
    public static List<string> SplitIntoSentenceGroups(string text, int maxChars = 280)
    {
        var sentences = SentenceRegex().Split(text.Trim())
            .Select(s => s.Trim())
            .Where(s => s.Length > 0)
            .ToList();

        var groups = new List<string>();
        var current = new StringBuilder();
        foreach (var s in sentences)
        {
            if (current.Length > 0 && current.Length + s.Length + 1 > maxChars)
            {
                groups.Add(current.ToString());
                current.Clear();
            }
            if (current.Length > 0) current.Append(' ');
            current.Append(s);
        }
        if (current.Length > 0) groups.Add(current.ToString());
        return groups;
    }

    // Fine frase: . ! ? seguiti da spazio e maiuscola (evita "1.5" e "q.b.").
    [GeneratedRegex(@"(?<=[.!?])\s+(?=[A-ZÀ-Ý])")]
    private static partial Regex SentenceRegex();

    [GeneratedRegex(@"[ \t]{2,}")]
    private static partial Regex MultiSpaceRegex();

    public static string NormalizeForSearch(string text)
    {
        var formD = text.ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(formD.Length);
        foreach (var c in formD)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
                sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }
}
