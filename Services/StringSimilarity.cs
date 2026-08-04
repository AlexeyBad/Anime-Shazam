using System.Text;

namespace AnimeShazam.Services;

public static class StringSimilarity
{
    public static string Normalize(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            if (char.IsLetterOrDigit(c))
                sb.Append(char.ToLowerInvariant(c));
        }
        return sb.ToString();
    }

    /// Normalized Levenshtein similarity in [0.0, 1.0]; 1.0 means identical after normalization.
    public static double Similarity(string a, string b)
    {
        var x = Normalize(a);
        var y = Normalize(b);

        if (x.Length == 0 && y.Length == 0) return 1.0;
        if (x.Length == 0 || y.Length == 0) return 0.0;

        var distance = LevenshteinDistance(x, y);
        var maxLen = Math.Max(x.Length, y.Length);
        return 1.0 - (double)distance / maxLen;
    }

    private static int LevenshteinDistance(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];

        for (var j = 0; j <= b.Length; j++)
            prev[j] = j;

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }
            (prev, curr) = (curr, prev);
        }

        return prev[b.Length];
    }
}
