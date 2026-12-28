namespace ClozeFlashcards.Core;

/// <summary>Decides which word the learner probably meant when the dictionary has no entry for what they typed.</summary>
public static class SpellingCorrector
{
    /// <param name="translatorSuggestion">Google Translate's "did you mean", if any.</param>
    /// <param name="dictionarySuggestions">The dictionary's similar entries, best first.</param>
    /// <returns>The nearest word, or null when nothing is close enough to be a typing mistake.</returns>
    public static string? FindNearest(string typed, string? translatorSuggestion, IEnumerable<string> dictionarySuggestions)
    {
        if (!string.IsNullOrWhiteSpace(translatorSuggestion)
            && Distance(typed, translatorSuggestion) is var d && d > 0 && d <= Math.Max(2, typed.Length / 3))
            return translatorSuggestion.Trim();

        // The dictionary doesn't list every correct phrase, and what it suggests for those is unrelated.
        if (typed.Contains(' ')) return null;
        var limit = typed.Length <= 4 ? 1 : 2;
        return dictionarySuggestions.Select(s => (Word: s, Distance: Distance(typed, s)))
            .Where(s => s.Distance > 0 && s.Distance <= limit)
            .OrderBy(s => s.Distance).Select(s => s.Word).FirstOrDefault();
    }

    /// <summary>Number of letters added, removed, changed or swapped with their neighbour, ignoring case.</summary>
    internal static int Distance(string a, string b)
    {
        (a, b) = (a.Trim().ToLowerInvariant(), b.Trim().ToLowerInvariant());
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }
}
