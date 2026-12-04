using System.Data;
using System.Globalization;
using System.Text.RegularExpressions;
using WinFind.Models;

namespace WinFind.Services;

public static partial class CalculatorService
{
    [GeneratedRegex(@"^[\d\s\+\-\*\/\%\(\)\.,]+$")]
    private static partial Regex MathExprRegex();

    [GeneratedRegex(@"[\+\-\*\/\%]")]
    private static partial Regex HasOperatorRegex();

    public static SearchItem? TryEvaluate(string query)
    {
        string trimmed = query.Trim();
        if (trimmed.Length < 3 || !MathExprRegex().IsMatch(trimmed) || !HasOperatorRegex().IsMatch(trimmed))
            return null;

        try
        {
            // Support comma as decimal separator in Turkish input
            string normalizedExpr = trimmed.Replace(',', '.');
            using var table = new DataTable { Locale = CultureInfo.InvariantCulture };
            object? raw = table.Compute(normalizedExpr, null);
            if (raw == null || raw == DBNull.Value) return null;

            double val = Convert.ToDouble(raw, CultureInfo.InvariantCulture);
            if (double.IsNaN(val) || double.IsInfinity(val)) return null;

            string formatted = Math.Abs(val % 1) < 1e-9
                ? val.ToString("N0", new CultureInfo("tr-TR"))
                : val.ToString("N4", new CultureInfo("tr-TR")).TrimEnd('0').TrimEnd(',');

            return new SearchItem
            {
                Title = $"= {formatted}",
                NormalizedTitle = formatted,
                Subtitle = $"{trimmed} — Sonucu panoya kopyalamak için Enter'a basın",
                NormalizedSubtitle = trimmed,
                FullPath = formatted,
                Category = SearchCategory.Calculation,
                Score = 1200
            };
        }
        catch
        {
            return null;
        }
    }
}
