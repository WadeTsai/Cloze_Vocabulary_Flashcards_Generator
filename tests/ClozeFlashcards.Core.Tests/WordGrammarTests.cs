using Xunit;

namespace ClozeFlashcards.Core.Tests;

public class WordGrammarTests
{
    private static string Verb(string headword, string forms, string partOfSpeech = "verb", string meaning = "")
    {
        // "past tense=went|past participle=gone"
        var set = forms.Split('|', StringSplitOptions.RemoveEmptyEntries).Select(f => f.Split('=')).Select(f => f.Length > 1 ? new Inflection(f[0], f[1]) : new Inflection("", f[0])).ToArray();
        var section = new WordSection(partOfSpeech, headword, "/x/", set.Length > 0 ? [new(set, "")] : [], []);
        return WordGrammar.Describe([section], headword, meaning).SingleOrDefault()?.Details ?? "";
    }

    // The forms are written the way Cambridge Dictionary lists them.
    [Theory]
    [InlineData("receive", "", "received", "received")]
    [InlineData("try", "", "tried", "tried")]
    [InlineData("play", "", "played", "played")]
    [InlineData("go", "present participle=going|past tense=went|past participle=gone", "went", "gone")]
    [InlineData("put", "present participle=putting|past tense and past participle=put", "put", "put")]
    [InlineData("give", "gave|given", "gave", "given")]
    [InlineData("be", "being|was|were|been", "was, were", "been")]
    [InlineData("bring", "brought|brought", "brought", "brought")]
    [InlineData("stop", "-pp-", "stopped", "stopped")]
    [InlineData("focus", "-s-", "focused", "focused")]
    [InlineData("travel", "-ll- or US usually -l-", "travelled or US usually traveled", "travelled or US usually traveled")]
    [InlineData("hang", "past tense=hanged or hung|present participle=hanged or hung", "hanged or hung", "hanged or hung")]
    [InlineData("dye", "present participle=dyeing", "dyed", "dyed")]
    public void Shows_past_forms(string verb, string forms, string past, string participle) =>
        Assert.Equal($"[PT] {past}  [PP] {participle}", Verb(verb, forms));

    [Theory]
    [InlineData("give (something) up", "gave|given", "gave up", "given up")]
    [InlineData("log in", "-gg-", "logged in", "logged in")]
    [InlineData("look something up", "", "looked up", "looked up")]
    [InlineData("wake up", "past tense=woke or waked|past participle=woken or waked", "woke up or waked up", "woken up or waked up")]
    public void Shows_past_forms_of_phrasal_verbs(string verb, string forms, string past, string participle) =>
        Assert.Equal($"[PT] {past}  [PP] {participle}", Verb(verb, forms, "phrasal verb"));

    [Fact]
    public void Shows_no_made_up_forms()
    {
        Assert.Equal("", Verb("went", "", meaning: "past simple of go"));
        Assert.Equal("", Verb("can", "", "modal verb"));
        Assert.Equal("", Verb("quickly", "", "adverb"));
    }

    [Fact]
    public void Shows_the_meaning_when_the_forms_depend_on_it()
    {
        InflectionSet Set(string past, string participle, string meaning) => new([new("past tense", past), new("past participle", participle)], meaning);
        var lie = new WordSection("verb", "lie", "/laɪ/", [Set("lay", "lain", "to be flat"), Set("lay", "lain", "to exist"), Set("lied", "lied", "to say something untrue")], []);
        Assert.Equal("[PT] lay  [PP] lain (to be flat)\n[PT] lied  [PP] lied (to say something untrue)",
            Assert.Single(WordGrammar.Describe([lie], "lie")).Details);
    }

    [Theory]
    [InlineData("[ C ]", "[nc]")]
    [InlineData("[ U ]", "[nu]")]
    [InlineData("[ C or U ]", "[nc][nu]")]
    [InlineData("[ C usually singular, U ]", "[nc][nu]")]
    [InlineData("[ U ];[ C ]", "[nc][nu]")]
    [InlineData("[ plural ]", "plural only")]
    [InlineData("[ S ]", "singular only")]
    [InlineData("", "")]
    public void Shows_countability(string codes, string expected) =>
        Assert.Equal(expected, Assert.Single(WordGrammar.Describe([new("noun", "x", "/x/", [], codes.Split(';'))], "x")).Details);

    [Theory]
    [InlineData("verb", "[ I ]", "[Vi]")]
    [InlineData("verb", "[ T ]", "[Vt]")]
    [InlineData("verb", "[ I or T ]", "[Vi][Vt]")]
    [InlineData("verb", "[ T ];[ I usually + adv/prep ]", "[Vi][Vt]")]
    [InlineData("verb", "[ + two objects ]", "[Vt]")]
    [InlineData("phrasal verb", "[ T ]", "[Vt]")]
    [InlineData("verb", "[ L only + adj ]", "")]
    [InlineData("verb", "[ + to infinitive ]", "")]
    [InlineData("adverb", "[ T ]", "")]
    [InlineData("pronoun", "[ C ]", "")]
    [InlineData("verb", "[ C ]", "")]
    public void Shows_how_a_word_is_used(string partOfSpeech, string codes, string expected) =>
        Assert.Equal(expected, WordGrammar.Usage(partOfSpeech, codes.Split(';')));

    [Fact]
    public void Joins_the_usage_of_all_meanings_of_a_phrasal_verb()
    {
        InflectionSet[] logged = [new([new("", "-gg-")], "")];
        Assert.Equal("[Vi][Vt]  [PT] logged in  [PP] logged in", Assert.Single(WordGrammar.Describe(
            [new("phrasal verb", "log (someone) in", "", logged, ["[ T ]"]), new("phrasal verb", "log in", "", logged, ["[ I ]"])], "log in")).Details);
    }

    [Fact]
    public void Puts_pronunciation_and_forms_on_one_line() =>
        Assert.Equal("  /ɡoʊ/  [Vi]  [PT] went  [PP] gone", Assert.Single(WordGrammar.Describe(
            [new("verb", "go", "/ɡoʊ/", [new([new("past tense", "went"), new("past participle", "gone")], "")], ["[ I ]"])], "go")).Text);

    [Fact]
    public void Names_the_dictionary_word_when_another_form_was_looked_up() =>
        Assert.Equal("receive · verb", Assert.Single(WordGrammar.Describe([new("verb", "receive", "/rɪˈsiːv/", [], [])], "received")).PartOfSpeech);

    [Fact]
    public void Lists_a_phrasal_verb_once_and_skips_suffixes()
    {
        InflectionSet[] gave = [new([new("", "gave"), new("", "given")], "")];
        var lines = WordGrammar.Describe([new("phrasal verb", "give up", "/ɡɪv/", gave, []), new("phrasal verb", "give yourself up", "/ɡɪv/", gave, []), new("suffix", "-water", "/x/", [], [])], "give up");
        Assert.Equal("", Assert.Single(lines).Pronunciation); // It would only be that of "give".
    }
}
