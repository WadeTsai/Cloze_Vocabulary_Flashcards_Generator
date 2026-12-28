using Xunit;

namespace ClozeFlashcards.Core.Tests;

public class ClozeBuilderTests
{
    [Theory]
    [InlineData("stiff", "Their bones get stiff and sore.", "Their bones get {{c1::stiff}} and sore.")]
    [InlineData("get chills", "With the flu, you get chills.", "With the flu, you {{c1::get chills}}.")]
    [InlineData("pass on", "Colds can be passed on easily.", "Colds can be {{c1::passed on}} easily.")]
    [InlineData("pick up", "Can you pick it up for me?", "Can you {{c1::pick it up}} for me?")]
    [InlineData("make up one's mind", "She made up her mind.", "She {{c1::made up her mind}}.")]
    [InlineData("passed on", "Could you pass it on to Laura?", "Could you {{c1::pass it on}} to Laura?")]
    [InlineData("stopped", "Stop it.", "{{c1::Stop}} it.")]
    [InlineData("went", "I go home.", "I {{c1::go}} home.")]
    [InlineData("stop", "He stopped.", "He {{c1::stopped}}.")]
    [InlineData("carry", "She carries it.", "She {{c1::carries}} it.")]
    [InlineData("bake", "We are baking.", "We are {{c1::baking}}.")]
    [InlineData("Resilient", "Resilient people cope.", "{{c1::Resilient}} people cope.")]
    public void Wraps_the_word_in_any_form(string word, string sentence, string expected) =>
        Assert.Equal(expected, ClozeBuilder.Create(sentence, word));

    [Theory]
    [InlineData("art", "Start the party.")]
    [InlineData("cat", "This is a category.")]
    [InlineData("", "Anything.")]
    public void Ignores_partial_matches(string word, string sentence) => Assert.Null(ClozeBuilder.Create(sentence, word));

    [Fact]
    public void Falls_back_to_the_dictionary_headword() =>
        Assert.Equal("They {{c1::pass on}} news.", ClozeBuilder.Create("They pass on news.", "passed on", "pass on"));

    [Fact]
    public void Ranks_unsplit_phrases_first() =>
        Assert.Equal(["They pass on their skills to others.", "Please pass this message on to Tom."],
            ClozeBuilder.Rank(["Please pass this message on to Tom.", "They pass on their skills to others."], "passed on"));

    [Fact]
    public void Ranks_full_sentences_first_and_drops_the_rest() =>
        Assert.Equal(["This rubber ball is very resilient.", "resilient materials"],
            ClozeBuilder.Rank(["resilient materials", "No match here.", "This rubber  ball is very resilient."], "resilient"));
}
