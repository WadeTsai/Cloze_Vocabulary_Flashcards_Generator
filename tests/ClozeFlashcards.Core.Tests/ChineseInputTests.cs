using Xunit;

namespace ClozeFlashcards.Core.Tests;

public class ChineseInputTests
{
    [Theory]
    [InlineData("蘋果", true)]
    [InlineData("图书馆", true)]
    [InlineData("apple 蘋果", true)]
    [InlineData("apple", false)]
    [InlineData("naïve café", false)]
    [InlineData("it’s", false)]
    public void Recognizes_chinese(string text, bool expected) => Assert.Equal(expected, ChineseInput.IsChinese(text));

    [Theory]
    [InlineData("give up", "give up")]
    [InlineData(" I am very happy. ", "I am very happy")]
    [InlineData("蘋果", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Cleans_the_translation(string? english, string? expected) => Assert.Equal(expected, ChineseInput.CleanTranslation(english));
}
