using System.Text.RegularExpressions;

namespace ClozeFlashcards.Core;

/// <summary>Finds a word or phrase, in any inflected form, inside a sentence and turns it into an Anki cloze.</summary>
public static class ClozeBuilder
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    private static readonly HashSet<string> Particles = new(
        "about across after along apart around aside away back by down forward in into off on out over through to together up".Split(' '));

    private static readonly HashSet<string> Placeholders = new(
        "sb sth somebody someone something sb's somebody's someone's one's oneself your yourself".Split(' '));

    // Each group lists the forms of one verb or noun.
    private static readonly string[][] Irregular =
    [
        .. """
        be am is are was were been being|bear bore borne born|beat beaten|become became|begin began begun|bend bent|bet
        bind bound|bite bit bitten|bleed bled|blow blew blown|break broke broken|breed bred|bring brought|build built
        burn burnt|buy bought|catch caught|choose chose chosen|cling clung|come came|creep crept|deal dealt|dig dug
        do does did done|draw drew drawn|dream dreamt|drink drank drunk|drive drove driven|eat ate eaten|fall fell fallen
        feed fed|feel felt|fight fought|find found|flee fled|fly flew flown|forbid forbade forbidden|forget forgot forgotten
        forgive forgave forgiven|freeze froze frozen|get got gotten|give gave given|go goes went gone|grind ground
        grow grew grown|hang hung|have has had|hear heard|hide hid hidden|hold held|keep kept|kneel knelt|know knew known
        lay laid|lead led|lean leant|leap leapt|learn learnt|leave left|lend lent|lie lay lain lying|light lit|lose lost
        make made|mean meant|meet met|mistake mistook mistaken|pay paid|ride rode ridden|ring rang rung|rise rose risen
        run ran|say said|see saw seen|seek sought|sell sold|send sent|sew sewn|shake shook shaken|shine shone|shoot shot
        show shown|shrink shrank shrunk|sing sang sung|sink sank sunk|sit sat|sleep slept|slide slid|speak spoke spoken
        speed sped|spend spent|spill spilt|spin spun|spit spat|spoil spoilt|spring sprang sprung|stand stood|steal stole stolen
        stick stuck|sting stung|stink stank stunk|strike struck stricken|strive strove striven|swear swore sworn|sweep swept
        swell swollen|swim swam swum|swing swung|take took taken|teach taught|tear tore torn|tell told|think thought
        throw threw thrown|understand understood|wake woke woken|wear wore worn|weave wove woven|weep wept|win won|wind wound
        withdraw withdrew withdrawn|write wrote written|child children|foot feet|goose geese|man men|mouse mice|tooth teeth
        woman women|person people|good better best|bad worse worst|far further furthest farther farthest
        """.Split(['|', '\n'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Select(g => g.Split(' ')),
    ];

    /// <param name="phrases">The learner's word first, then alternatives such as the dictionary's headword or listed inflections.</param>
    /// <returns>The sentence with every occurrence wrapped in {{c1::…}}, or null when it isn't there.</returns>
    public static string? Create(string sentence, params IEnumerable<string> phrases)
    {
        foreach (var phrase in phrases)
            if (BuildPattern(phrase) is { } pattern && pattern.IsMatch(sentence))
                return pattern.Replace(sentence, m => $"{{{{c1::{m.Value}}}}}");
        return null;
    }

    /// <summary>Puts the sentences most useful for a cloze card first; ones without the word are dropped.</summary>
    public static IReadOnlyList<string> Rank(IEnumerable<string> sentences, params string[] phrases)
    {
        var exact = new Regex($@"\b{Regex.Escape(phrases[0].Trim())}\b", Options);
        var length = WordCount(phrases[0]);
        return [.. sentences.Select(s => Regex.Replace(s, @"\s+", " ").Trim())
            .Where(s => Create(s, phrases) is not null)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(IsFullSentence)
            .ThenByDescending(s => exact.IsMatch(s))
            .ThenBy(s => WordCount(Regex.Match(Create(s, phrases)!, @"\{\{c1::(.*?)\}\}").Groups[1].Value) > length) // "pass on" before "pass it on"
            .ThenBy(s => s.Split(' ').Length is >= 5 and <= 22 ? 0 : 1)]; // OrderBy is stable: keeps dictionary order.
    }

    private static int WordCount(string s) => s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length;

    private static bool IsFullSentence(string s) =>
        s.Length > 0 && char.IsUpper(s.TrimStart('"', '\'', '“', '‘', '[')[..1].FirstOrDefault()) && ".?!\"'”’".Contains(s[^1]);

    private static Regex? BuildPattern(string phrase)
    {
        var words = Regex.Split(phrase.Trim().ToLowerInvariant().Replace('’', '\''), @"[\s-]+").Where(w => w.Length > 0).ToArray();
        if (words.Length == 0) return null;
        var parts = words.Select((w, i) => words.Length > 1 && Placeholders.Contains(w)
            ? @"[\w'’]+"
            : "(?:" + string.Join('|', Forms(w).OrderByDescending(f => f.Length).Select(f => Regex.Escape(f).Replace("'", "['’]"))) + ")").ToArray();
        // "pick up" should also match "pick it up".
        var separator = words.Length == 2 && Particles.Contains(words[1]) ? @"[\s-]+(?:[\w'’]+\s+){0,3}?" : @"[\s-]+";
        return new Regex($@"(?<![\w]){string.Join(separator, parts)}(?![\w])", Options);
    }

    internal static IReadOnlySet<string> Forms(string word)
    {
        var forms = new HashSet<string> { word };
        forms.UnionWith(BaseForms(word));
        foreach (var form in forms.ToArray())
            foreach (var group in Irregular.Where(g => g.Contains(form))) forms.UnionWith(group);
        foreach (var stem in forms.ToArray())
        {
            if (stem.Length < 3 || !stem.All(char.IsLetter)) continue;
            forms.Add(stem + "s");
            if (Regex.IsMatch(stem, "(s|x|z|ch|sh|o)$")) forms.Add(stem + "es");
            string[] suffixes = ["ed", "ing", "er", "est"];
            if (stem.EndsWith("ie")) { forms.Add(stem + "d"); forms.Add(stem[..^2] + "ying"); }
            else if (stem.EndsWith('e')) forms.UnionWith([stem + "d", stem + "r", stem + "st", stem[..^1] + "ing"]);
            else if (Regex.IsMatch(stem, "[^aeiou]y$")) forms.UnionWith([stem[..^1] + "ies", stem[..^1] + "ied", stem[..^1] + "ier", stem[..^1] + "iest", stem + "ing"]);
            else
            {
                forms.UnionWith(suffixes.Select(s => stem + s));
                if (Regex.IsMatch(stem, "[^aeiou][aeiou][^aeiouwxy]$")) forms.UnionWith(suffixes.Select(s => stem + stem[^1] + s));
            }
        }
        return forms;
    }

    /// <summary>Possible dictionary forms, so that "passed on" also finds "pass it on". Wrong guesses are rarely real words.</summary>
    private static IEnumerable<string> BaseForms(string word)
    {
        foreach (var suffix in new[] { "ing", "ed", "es", "s" })
        {
            if (!word.EndsWith(suffix) || word.EndsWith("ss") || word.Length - suffix.Length < 3) continue;
            var stem = word[..^suffix.Length];
            yield return stem;
            if (suffix == "s") continue;
            if (stem.EndsWith('i')) yield return stem[..^1] + "y";
            else if (stem[^1] == stem[^2] && stem.Length > 3) yield return stem[..^1];
            else yield return stem + "e";
        }
    }
}
