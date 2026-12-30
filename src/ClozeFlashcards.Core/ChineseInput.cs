using System.Text.RegularExpressions;

namespace ClozeFlashcards.Core;

/// <summary>Recognizes Chinese that has to be translated before it can be looked up in an English dictionary.</summary>
public static partial class ChineseInput
{
    public static bool IsChinese(string text) => Character().IsMatch(text);

    /// <returns>The words to look up, or null when the translator left the text in Chinese or gave nothing.</returns>
    public static string? CleanTranslation(string? english)
    {
        var text = english?.Trim().TrimEnd('.', '。').TrimEnd();
        return string.IsNullOrEmpty(text) || IsChinese(text) ? null : text;
    }

    [GeneratedRegex(@"[\u3400-\u4DBF\u4E00-\u9FFF\uF900-\uFAFF]")]
    private static partial Regex Character();
}
