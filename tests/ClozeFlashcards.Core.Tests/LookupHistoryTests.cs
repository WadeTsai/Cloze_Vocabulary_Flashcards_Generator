using Xunit;

namespace ClozeFlashcards.Core.Tests;

public class LookupHistoryTests
{
    private readonly LookupHistory _history = new();

    [Fact]
    public void Lists_newest_first_and_each_word_once()
    {
        _history.Record("receive", ["to get"]);
        _history.Record("sneeze", ["to blow"]);
        _history.Record("Receive", ["to get"]);
        Assert.Equal(["Receive", "sneeze"], _history.Entries.Select(e => e.Word));
    }

    [Fact]
    public void Keeps_the_chosen_sentence_of_a_word_that_was_not_added()
    {
        _history.Record("receive", ["to get"]);
        _history.SetSentence("receive", " Did you receive it? ");
        Assert.Equal("Did you receive it?", _history.Entries[0].Sentence);
        Assert.False(_history.Entries[0].IsAdded);
    }

    [Fact]
    public void An_added_word_keeps_its_card_sentence_until_added_again()
    {
        _history.Record("receive", ["to get"]);
        _history.MarkAdded("receive", "First.", "接收");
        _history.Record("receive", ["to get"]);
        _history.SetSentence("receive", "Second.");
        Assert.Equal("First.", _history.Entries[0].Sentence);
        Assert.True(_history.Entries[0].IsAdded);
        _history.MarkAdded("receive", "Third.", "接收");
        Assert.Equal("Third.", Assert.Single(_history.Entries).Sentence);
        Assert.Equal(["to get"], _history.Entries[0].Definitions);
    }

    [Fact]
    public void Shows_the_translation_when_there_is_no_definition()
    {
        _history.MarkAdded("get chills", "", "起雞皮疙瘩");
        Assert.Equal(["起雞皮疙瘩"], _history.Entries[0].Definitions);
        Assert.False(_history.Entries[0].HasSentence);
    }
}
