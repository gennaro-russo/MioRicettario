using System.Globalization;
using System.Text.RegularExpressions;

namespace MioRicettario.Core.Text;

/// <summary>Ricalcola le quantità di una riga di ingrediente quando cambiano le porzioni.</summary>
public static partial class IngredientScaler
{
    private static readonly CultureInfo It = CultureInfo.GetCultureInfo("it-IT");

    public static string Scale(string line, double factor)
    {
        if (Math.Abs(factor - 1) < 0.0001 || string.IsNullOrWhiteSpace(line)) return line;

        var target = FindQuantity(line);
        if (target is null) return line;

        var (index, length, value) = target.Value;
        var result = line[..index] + Format(value * factor) + line[(index + length)..];

        // Intervallo "3-4 patate", "100-150 g": scalo anche il primo numero.
        var lower = RangeLowerRegex().Match(line[..index]);
        if (lower.Success && TryParse(lower.Groups["lo"].Value, out var lo))
            result = result[..lower.Groups["lo"].Index] + Format(lo * factor) + result[(lower.Groups["lo"].Index + lower.Groups["lo"].Length)..];
        return result;
    }

    [GeneratedRegex(@"(?<lo>\d+(?:[.,]\d+)?)\s*[-–]\s*$")]
    private static partial Regex RangeLowerRegex();

    /// <summary>Legge una quantità: "2", "1,5", "1/2", "1 1/2", "1½", "½", "1.000" (mille).</summary>
    public static bool TryParseQuantity(string token, out double value) => TryParse(token, out value);

    /// <summary>
    /// Sceglie il numero da scalare: prima quello seguito da un'unità di misura ("200 g"),
    /// altrimenti l'ultimo numero isolato ("Tuorli (di uova medie) 6", "2 uova").
    /// Ignora "farina 00", "tipo 0" e le temperature.
    /// </summary>
    internal static (int Index, int Length, double Value)? FindQuantity(string line)
    {
        var withUnit = QuantityWithUnitRegex().Match(line);
        if (withUnit.Success && TryParse(withUnit.Groups["n"].Value, out var v1))
            return (withUnit.Groups["n"].Index, withUnit.Groups["n"].Length, v1);

        (int, int, double)? last = null;
        foreach (Match m in NumberRegex().Matches(line))
        {
            var token = m.Value;
            if (token is "0" or "00") continue;
            var before = line[..m.Index].TrimEnd();
            if (before.EndsWith("tipo", StringComparison.OrdinalIgnoreCase)) continue;
            var after = line[(m.Index + m.Length)..].TrimStart();
            if (after.StartsWith('°') || after.StartsWith('%')) continue;
            if (after.StartsWith("cm", StringComparison.OrdinalIgnoreCase)) continue;
            if (TryParse(token, out var v)) last = (m.Index, m.Length, v);
        }
        return last;
    }

    private static bool TryParse(string token, out double value)
    {
        value = 0;
        token = token.Trim();
        // Numero misto: "1 1/2", "1½", "1 ½".
        var mixed = Regex.Match(token, @"^(\d+)\s*([½¼¾⅓⅔]|\d+/\d+)$");
        if (mixed.Success && token.Length > mixed.Groups[1].Length &&
            (mixed.Groups[2].Value.Length == 1 || token.Contains(' ')) &&
            TryParse(mixed.Groups[2].Value, out var frac))
        {
            value = int.Parse(mixed.Groups[1].Value, CultureInfo.InvariantCulture) + frac;
            return true;
        }
        // Migliaia all'italiana: "1.000 g", "1.500 ml".
        if (Regex.IsMatch(token, @"^\d{1,3}(\.\d{3})+$"))
            return double.TryParse(token.Replace(".", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        switch (token)
        {
            case "½": value = 0.5; return true;
            case "¼": value = 0.25; return true;
            case "¾": value = 0.75; return true;
            case "⅓": value = 1.0 / 3; return true;
            case "⅔": value = 2.0 / 3; return true;
        }

        var slash = token.IndexOf('/');
        if (slash > 0)
        {
            if (double.TryParse(token[..slash], NumberStyles.Float, CultureInfo.InvariantCulture, out var a) &&
                double.TryParse(token[(slash + 1)..], NumberStyles.Float, CultureInfo.InvariantCulture, out var b) && b != 0)
            {
                value = a / b;
                return true;
            }
            return false;
        }

        return double.TryParse(token.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value);
    }

    public static string Format(double value)
    {
        if (value >= 20) return Math.Round(value).ToString("0", It);
        if (value >= 5) return (Math.Round(value * 2) / 2).ToString("0.#", It);

        // Valori piccoli: frazioni comuni per cucchiai, uova, ecc.
        var rounded = Math.Round(value * 4) / 4;
        if (rounded == 0) rounded = Math.Round(value, 2);
        var whole = Math.Floor(rounded);
        var frac = rounded - whole;
        var fracText = frac switch
        {
            0.25 => "¼",
            0.5 => "½",
            0.75 => "¾",
            _ => null,
        };
        if (fracText is null) return rounded.ToString("0.##", It);
        return whole == 0 ? fracText : whole.ToString("0", It) + fracText;
    }

    private const string Num = @"(?<n>\d+\s+\d+/\d+|\d+\s*[½¼¾⅓⅔]|\d+\s*/\s*\d+|\d{1,3}(?:\.\d{3})+(?![\d,])|\d+(?:[.,]\d+)?|½|¼|¾|⅓|⅔)";

    [GeneratedRegex(Num + @"\s*(?:g|gr|grammi|kg|mg|ml|cl|dl|l|lt|litri?|cucchia\w*|tazz\w*|bicchier\w*|pz|pezzi|spicch\w*|fett\w*|foglie|bustin\w*|vasett\w*|cup|cups|tbsp|tsp|oz)\b", RegexOptions.IgnoreCase)]
    private static partial Regex QuantityWithUnitRegex();

    [GeneratedRegex(@"(?<![\p{L}\d])(\d+\s+\d+/\d+|\d+[½¼¾⅓⅔]|\d+/\d+|\d{1,3}(?:\.\d{3})+(?![\d,])|\d+(?:[.,]\d+)?|½|¼|¾|⅓|⅔)(?![\p{L}\d])")]
    private static partial Regex NumberRegex();
}
