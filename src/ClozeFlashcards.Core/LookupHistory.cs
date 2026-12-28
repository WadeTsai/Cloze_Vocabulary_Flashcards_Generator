namespace ClozeFlashcards.Core;

/// <param name="Sentence">The example sentence the learner chose, or empty.</param>
/// <param name="IsAdded">Whether the word was added to a deck.</param>
public sealed record HistoryEntry(string Word, IReadOnlyList<string> Definitions, string Sentence, bool IsAdded)
{
    public bool HasSentence => Sentence.Length > 0;

    /// <summary>What a screen reader says for the entry.</summary>
    public override string ToString() => string.Join(". ", [Word, .. Definitions, .. HasSentence ? [Sentence] : Array.Empty<string>()]);
}

/// <summary>The words looked up since the app started, newest first. Each word is listed once.</summary>
public sealed class LookupHistory
{
    private readonly List<HistoryEntry> _entries = [];

    public IReadOnlyList<HistoryEntry> Entries => _entries;

    public void Record(string word, IReadOnlyList<string> definitions)
    {
        var old = Remove(word);
        // Looking up an added word again doesn't change what is on its card.
        _entries.Insert(0, new(word, definitions, old is { IsAdded: true } ? old.Sentence : "", old?.IsAdded ?? false));
    }

    /// <summary>Remembers the sentence chosen for a word that wasn't added.</summary>
    public void SetSentence(string word, string sentence)
    {
        var i = IndexOf(word);
        if (i >= 0 && !_entries[i].IsAdded) _entries[i] = _entries[i] with { Sentence = sentence.Trim() };
    }

    /// <param name="translation">Shown when the dictionary gave no definition.</param>
    public void MarkAdded(string word, string sentence, string translation)
    {
        var definitions = Remove(word)?.Definitions ?? [];
        if (definitions.Count == 0 && translation.Trim() is { Length: > 0 } text) definitions = [text];
        _entries.Insert(0, new(word, definitions, sentence.Trim(), true));
    }

    private int IndexOf(string word) => _entries.FindIndex(e => string.Equals(e.Word, word, StringComparison.OrdinalIgnoreCase));

    private HistoryEntry? Remove(string word)
    {
        var i = IndexOf(word);
        if (i < 0) return null;
        var entry = _entries[i];
        _entries.RemoveAt(i);
        return entry;
    }
}
