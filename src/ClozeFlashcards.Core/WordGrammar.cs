using System.Text.RegularExpressions;

namespace ClozeFlashcards.Core;

/// <param name="Label">For example "past tense and past participle"; often empty.</param>
/// <param name="Text">For example "burnt or burned", or "-pp-" for a doubled letter.</param>
public sealed record Inflection(string Label, string Text);

/// <param name="Meaning">The definition these forms belong to.</param>
public sealed record InflectionSet(Inflection[] Forms, string Meaning);

/// <summary>What the dictionary says about a word as one part of speech.</summary>
/// <param name="Pronunciation">American, such as "/rɪˈsiːv/", or empty.</param>
/// <param name="Inflections">Empty for regular words. Has several sets when the forms depend on the meaning.</param>
/// <param name="Codes">Grammar codes such as "[ C or U ]".</param>
public sealed record WordSection(string PartOfSpeech, string Headword, string Pronunciation, InflectionSet[] Inflections, string[] Codes);

public sealed record GrammarLine(string PartOfSpeech, string Pronunciation, string Details)
{
    /// <summary>What follows the part of speech, for example "/ɡoʊ/  [Vi]  [PT] went  [PP] gone".</summary>
    public string Text => string.Concat(new[] { Pronunciation, Details }.Where(s => s.Length > 0).Select(s => "  " + s));
}

/// <summary>Describes verb forms, transitivity and countability for the learner.</summary>
public static partial class WordGrammar
{
    /// <param name="word">What was looked up, which may be another form of the dictionary's word.</param>
    /// <param name="meaning">The word's first definition; entries like "past simple of go" have no forms of their own.</param>
    public static IReadOnlyList<GrammarLine> Describe(IEnumerable<WordSection> sections, string word, string meaning = "") => sections
        .Where(s => s.PartOfSpeech.Length > 0 && !s.Headword.StartsWith('-'))
        .Select(s => IsPhrasal(s) ? s with { Headword = Regex.Replace(Placeholder().Replace(s.Headword, " "), @"\s+", " ").Trim() } : s)
        // A phrasal verb has a section for each meaning; together they say how it is used.
        .GroupBy(s => IsPhrasal(s) ? s.Headword : null).SelectMany(g => g.Key is null ? g : g.Select(s => s with { Codes = [.. g.SelectMany(x => x.Codes)] }))
        .Select(s => new GrammarLine(string.Equals(s.Headword, word, StringComparison.OrdinalIgnoreCase) || s.Headword.Length == 0 ? s.PartOfSpeech : $"{s.Headword} · {s.PartOfSpeech}",
            // Phrasal verbs only have the pronunciation of their verb.
            IsPhrasal(s) ? "" : s.Pronunciation,
            string.Join("  ", new[] { Usage(s.PartOfSpeech, s.Codes), IsVerb(s.PartOfSpeech) && !IsFormOfAnother().IsMatch(meaning) ? PastForms(s) : "" }.Where(d => d.Length > 0))))
        .Where(l => l.Text.Length > 0)
        .Distinct().ToList();

    private static bool IsPhrasal(WordSection section) => section.PartOfSpeech.StartsWith("phrasal verb", StringComparison.Ordinal);

    private static bool IsNoun(string partOfSpeech) => Regex.IsMatch(partOfSpeech, @"\bnoun\b"); // Not "pronoun".

    private static bool IsVerb(string partOfSpeech) => Regex.IsMatch(partOfSpeech, @"\bverb\b"); // Not "adverb".

    /// <returns>"[nc][nu]" for a noun, "[Vi][Vt]" for a verb, or either one alone; empty when the dictionary doesn't say.</returns>
    public static string Usage(string partOfSpeech, string[] codes)
    {
        bool Has(string code) => codes.Any(c => Regex.IsMatch(c, $@"\b(?:{code})\b"));
        // A verb with two objects is transitive, though its code has no T.
        if (IsVerb(partOfSpeech)) return (Has("I") ? "[Vi]" : "") + (Has("T|two objects") ? "[Vt]" : "");
        if (!IsNoun(partOfSpeech)) return "";
        return (Has("C"), Has("U")) switch
        {
            (true, true) => "[nc][nu]",
            (true, false) => "[nc]",
            (false, true) => "[nu]",
            _ when Has("plural|pl") || partOfSpeech.Contains("plural") => "plural only",
            _ when Has("S") => "singular only",
            _ => "",
        };
    }

    private static string PastForms(WordSection section)
    {
        var (verb, rest) = (section.Headword, "");
        if (IsPhrasal(section) && verb.IndexOf(' ') is var space and > 0) (verb, rest) = (verb[..space], verb[space..]);

        // Modal and auxiliary verbs aren't regular, so without listed forms there is nothing to say.
        var isPlain = section.PartOfSpeech is "verb" || IsPhrasal(section);
        var sets = section.Inflections.Select(s => (Forms: Find(s.Forms, verb), s.Meaning)).Where(s => s.Forms is not null).ToList();
        if (sets.Count == 0) return isPlain && verb.Length > 0 ? Format((Regular(verb), Regular(verb)), rest) : "";

        var different = sets.DistinctBy(s => s.Forms).ToList();
        return string.Join('\n', different.Select(s => Format(s.Forms!.Value, rest) + (different.Count > 1 && s.Meaning.Length > 0 ? $" ({s.Meaning})" : "")));
    }

    private static (string Past, string Participle)? Find(Inflection[] forms, string verb)
    {
        var past = forms.Where(f => f.Label.Contains("past tense") || f.Label.Contains("past simple")).Select(f => f.Text).ToList();
        var participle = forms.FirstOrDefault(f => f.Label.Contains("past participle"))?.Text
            // The entry for "hang" calls "hanged" a present participle.
            ?? (past.Count > 0 ? forms.FirstOrDefault(f => f.Label == "present participle" && !f.Text.Contains("ing"))?.Text : null);
        if (past.Count == 0 && participle is null)
        {
            var plain = forms.Where(f => f.Label.Length == 0).Select(f => f.Text).ToList();
            if (plain.Count > 2 && plain[0].EndsWith("ing", StringComparison.Ordinal)) plain.RemoveAt(0);
            if (plain.Count == 0) return null;
            participle = plain[^1];
            past = plain.Count > 1 ? plain[..^1] : plain;
        }
        var pastText = past.Count > 0 ? string.Join(", ", past) : Regular(verb);
        return (Expand(pastText, verb), Expand(participle ?? pastText, verb));
    }

    /// <summary>Turns the dictionary's "-pp-" for "stop" into "stopped".</summary>
    private static string Expand(string text, string verb) =>
        Hint().Replace(text, m => verb.TrimEnd(m.Groups[1].Value[0]) + m.Groups[1].Value + "ed");

    private static string Regular(string verb) =>
        verb.EndsWith('e') ? verb + "d"
        : verb.Length > 1 && verb[^1] == 'y' && !"aeiou".Contains(verb[^2]) ? verb[..^1] + "ied"
        : verb + "ed";

    private static string Format((string Past, string Participle) forms, string rest)
    {
        string Add(string text) => rest.Length == 0 ? text : text.Replace(" or ", rest + " or ").Replace(", ", rest + ", ") + rest;
        return $"[PT] {Add(forms.Past)}  [PP] {Add(forms.Participle)}";
    }

    /// <summary>The object in "give (something) up".</summary>
    [GeneratedRegex(@"\(?\b(?:something|someone|somebody|yourself|somewhere|sth|sb)\b\)?|/")]
    private static partial Regex Placeholder();

    [GeneratedRegex(@"-(\w+)-")]
    private static partial Regex Hint();

    [GeneratedRegex(@"\b(?:past|present) (?:simple|tense|participle)\b.* of\b")]
    private static partial Regex IsFormOfAnother();
}
