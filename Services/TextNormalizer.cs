using System.Text;

namespace WinFind.Services;

public static class TextNormalizer
{
    public static string Normalize(string? input)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;

        var sb = new StringBuilder(input.Length);
        foreach (char c in input)
        {
            sb.Append(c switch
            {
                'İ' or 'I' or 'ı' or 'i' => 'i',
                'Ğ' or 'ğ' => 'g',
                'Ü' or 'ü' => 'u',
                'Ş' or 'ş' => 's',
                'Ö' or 'ö' => 'o',
                'Ç' or 'ç' => 'c',
                'Â' or 'â' => 'a',
                'Î' or 'î' => 'i',
                'Û' or 'û' => 'u',
                _ => char.ToLowerInvariant(c)
            });
        }
        return sb.ToString();
    }

    public static bool ContainsWildcard(ReadOnlySpan<char> input)
        => input.IndexOfAny('*', '?') >= 0;

    /// <summary>
    /// Fast zero-allocation wildcard matcher supporting '*' (0 or more chars) and '?' (exactly 1 char).
    /// </summary>
    public static bool MatchesWildcard(ReadOnlySpan<char> text, ReadOnlySpan<char> pattern)
    {
        int t = 0;
        int p = 0;
        int starIdx = -1;
        int matchIdx = 0;

        while (t < text.Length)
        {
            if (p < pattern.Length && (pattern[p] == '?' || pattern[p] == text[t]))
            {
                t++;
                p++;
            }
            else if (p < pattern.Length && pattern[p] == '*')
            {
                starIdx = p;
                matchIdx = t;
                p++;
            }
            else if (starIdx != -1)
            {
                p = starIdx + 1;
                matchIdx++;
                t = matchIdx;
            }
            else
            {
                return false;
            }
        }

        while (p < pattern.Length && pattern[p] == '*')
        {
            p++;
        }

        return p == pattern.Length;
    }

    public static double ScoreMatch(string rawQuery, string normQuery, string[] queryTokens, string rawTitle, string normTitle, string normSubtitle)
    {
        if (string.IsNullOrEmpty(normQuery) || string.IsNullOrEmpty(normTitle))
            return 0;

        // Wildcard (* and ?) glob matching mode
        if (ContainsWildcard(normQuery))
        {
            return ScoreWildcardMatch(normQuery, queryTokens, normTitle, normSubtitle);
        }

        double score = 0;

        // 1. Exact match
        if (normTitle.Equals(normQuery, StringComparison.Ordinal))
        {
            score = 1000;
        }
        // Exact match without extension (for files)
        else if (StripExtension(normTitle).Equals(normQuery, StringComparison.Ordinal))
        {
            score = 970;
        }
        // 2. Starts with query
        else if (normTitle.StartsWith(normQuery, StringComparison.Ordinal))
        {
            score = 900 - Math.Min(normTitle.Length - normQuery.Length, 40) * 0.5;
        }
        // 3. Word boundary prefix match (e.g. "code" in "Visual Studio Code")
        else if (ContainsWordPrefix(normTitle, normQuery))
        {
            score = 830 - Math.Min(normTitle.Length, 50) * 0.3;
        }
        // 4. Acronym match (e.g. "vsc" -> "Visual Studio Code", "gy" -> "Görev Yöneticisi")
        else if (normQuery.Length >= 2 && MatchesAcronym(normTitle, normQuery))
        {
            score = 780;
        }
        // 5. Direct substring in title
        else if (normTitle.Contains(normQuery, StringComparison.Ordinal))
        {
            int idx = normTitle.IndexOf(normQuery, StringComparison.Ordinal);
            score = 680 - Math.Min(idx * 3, 80);
        }
        // 6. Multi-token match across title & path
        else if (queryTokens.Length > 1 && AllTokensMatch(queryTokens, normTitle, normSubtitle))
        {
            bool allInTitle = true;
            foreach (var t in queryTokens)
            {
                if (!normTitle.Contains(t, StringComparison.Ordinal))
                {
                    allInTitle = false;
                    break;
                }
            }
            score = allInTitle ? 640 : 520;
        }
        // 7. Subsequence fuzzy match on title (only for queries >= 3 chars)
        else if (normQuery.Length >= 3)
        {
            double fuzzy = ScoreFuzzySubsequence(normTitle, normQuery);
            if (fuzzy > 0)
            {
                score = fuzzy;
            }
        }

        // Exact Turkish casing/diacritic bonus
        if (score > 0 && rawTitle.Contains(rawQuery, StringComparison.CurrentCultureIgnoreCase))
        {
            score += 12;
        }

        return score;
    }

    private static double ScoreWildcardMatch(string normQuery, string[] queryTokens, string normTitle, string normSubtitle)
    {
        bool hasPathSep = normQuery.Contains('\\') || normQuery.Contains('/');
        if (hasPathSep)
        {
            string normPattern = normQuery.Replace('/', '\\');
            string fullDisplay = string.IsNullOrEmpty(normSubtitle)
                ? normTitle
                : $"{normSubtitle}\\{normTitle}";

            if (MatchesWildcard(fullDisplay, normPattern) ||
                (!normPattern.StartsWith('*') && MatchesWildcard(fullDisplay, $"*{normPattern}")))
            {
                return 940;
            }
            return 0;
        }

        // 1. Whole query as a single wildcard pattern against item title (e.g. "*.sln", "rapor_202?.xlsx", "win*nd*")
        if (MatchesWildcard(normTitle, normQuery))
        {
            // Bonus if non-wildcard prefix matches start of title
            int firstWild = normQuery.AsSpan().IndexOfAny('*', '?');
            double prefixBonus = firstWild > 0 ? Math.Min(firstWild * 4, 30) : 0;
            return 950 + prefixBonus;
        }

        // Also check title without extension if pattern doesn't specify a dot (e.g. "hesap_?" matching "hesap_1.xlsx")
        if (!normQuery.Contains('.') && MatchesWildcard(StripExtension(normTitle), normQuery))
        {
            return 910;
        }

        // 2. Multi-token hybrid query (e.g. "*.sln api" or "masaustu *.pdf")
        if (queryTokens.Length > 1)
        {
            double tokenScore = 880;
            foreach (string token in queryTokens)
            {
                if (ContainsWildcard(token))
                {
                    bool matchedTitle = MatchesWildcard(normTitle, token) ||
                                        (!token.Contains('.') && MatchesWildcard(StripExtension(normTitle), token));
                    if (!matchedTitle)
                        return 0;
                }
                else
                {
                    if (normTitle.Contains(token, StringComparison.Ordinal))
                    {
                        tokenScore += 15;
                    }
                    else if (normSubtitle.Contains(token, StringComparison.Ordinal))
                    {
                        tokenScore += 5;
                    }
                    else
                    {
                        return 0;
                    }
                }
            }
            return tokenScore;
        }

        return 0;
    }

    private static string StripExtension(string name)
    {
        int dot = name.LastIndexOf('.');
        return dot > 0 ? name[..dot] : name;
    }

    private static bool ContainsWordPrefix(string text, string prefix)
    {
        for (int i = 1; i <= text.Length - prefix.Length; i++)
        {
            char prev = text[i - 1];
            if (prev is ' ' or '-' or '_' or '.' or '(' or '\\' or '/')
            {
                if (text.AsSpan(i).StartsWith(prefix, StringComparison.Ordinal))
                    return true;
            }
        }
        return false;
    }

    private static bool MatchesAcronym(string text, string query)
    {
        Span<char> initials = stackalloc char[16];
        int count = 0;
        bool newWord = true;

        foreach (char c in text)
        {
            if (char.IsLetterOrDigit(c))
            {
                if (newWord && count < initials.Length)
                {
                    initials[count++] = c;
                    newWord = false;
                }
            }
            else
            {
                newWord = true;
            }
        }

        ReadOnlySpan<char> slice = initials[..count];
        return count >= query.Length && slice.StartsWith(query.AsSpan(), StringComparison.Ordinal);
    }

    private static bool AllTokensMatch(string[] tokens, string normTitle, string normSubtitle)
    {
        foreach (string token in tokens)
        {
            if (!normTitle.Contains(token, StringComparison.Ordinal) &&
                !normSubtitle.Contains(token, StringComparison.Ordinal))
            {
                return false;
            }
        }
        return true;
    }

    private static double ScoreFuzzySubsequence(string text, string query)
    {
        string baseName = StripExtension(text);
        if (baseName.Length < query.Length) return 0;

        int qIdx = 0;
        int firstMatch = -1;
        int lastMatch = -1;
        int consecutive = 0;
        int boundaryHits = 0;

        for (int tIdx = 0; tIdx < baseName.Length && qIdx < query.Length; tIdx++)
        {
            if (baseName[tIdx] == query[qIdx])
            {
                if (firstMatch == -1) firstMatch = tIdx;
                if (lastMatch == tIdx - 1) consecutive++;
                if (tIdx == 0 || baseName[tIdx - 1] is ' ' or '-' or '_' or '.') boundaryHits++;
                lastMatch = tIdx;
                qIdx++;
            }
        }

        if (qIdx < query.Length) return 0;

        int span = lastMatch - firstMatch + 1;
        // Require tight cluster or word-boundary alignment so unrelated filenames don't match by coincidence
        if (firstMatch > 0 && boundaryHits == 0) return 0;
        if (span > query.Length + 3 && boundaryHits < 2) return 0;
        if (span > query.Length * 2 + 2) return 0;

        return 390 + consecutive * 18 + boundaryHits * 15 - (span - query.Length) * 10;
    }
}
