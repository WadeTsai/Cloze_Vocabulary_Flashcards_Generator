using ClozeFlashcards.App.Services;

namespace ClozeFlashcards.App.Views;

/// <summary>A looked-up word with everything needed to show it again, including the learner's changes.</summary>
public sealed class WordVisit(string word)
{
    public string Word { get; set; } = word;

    /// <summary>Null when the dictionary didn't load.</summary>
    public CambridgeEntry? Entry { get; set; }

    public string Translation { get; set; } = "";

    /// <summary>Null until the word has been shown with a deck to add it to.</summary>
    public CardDraft? Draft { get; set; }

    public string PictureQuery { get; set; } = word;

    /// <summary>Null until pictures were found; they are then searched again.</summary>
    public PictureResult[]? Pictures { get; set; }

    public IReadOnlyList<PictureResult> ChosenPictures { get; set; } = [];
}

/// <param name="SentenceIndex">The selected example, or -1.</param>
public sealed record CardDraft(int SentenceIndex, string Context, string Cloze);
