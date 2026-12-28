using Xunit;

namespace ClozeFlashcards.Core.Tests;

public class SpellingCorrectorTests
{
    // The suggestions are what the two websites really return for these words.
    [Theory]
    [InlineData("recieve", null, "receive,relieve,reprieve,retrieve", "receive")]
    [InlineData("snezee", null, "sneezed,sneezes,sneer,sneeze", "sneeze")]
    [InlineData("resillient", "resilient", "", "resilient")]
    [InlineData("chopping blok", "chopping block", "chopping logs,shopping bot", "chopping block")]
    [InlineData("chopping blok", null, "chopping logs,shopping bot", null)]
    [InlineData("get chills", null, "anthills,chills,pep pills", null)]
    [InlineData("zxqvblorp", null, "", null)]
    [InlineData("cat", "something else entirely", "dog", null)]
    [InlineData("Receive", "receive", "Receive", null)]
    public void Finds_the_nearest_word(string typed, string? google, string cambridge, string? expected) =>
        Assert.Equal(expected, SpellingCorrector.FindNearest(typed, google, cambridge.Split(',')));
}
