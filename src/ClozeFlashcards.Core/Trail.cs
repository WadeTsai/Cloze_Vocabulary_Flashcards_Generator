namespace ClozeFlashcards.Core;

/// <summary>Remembers what was visited so the learner can go back and forward, the way a web browser does.</summary>
public sealed class Trail<T> where T : class
{
    private readonly List<T> _items = [];
    private int _position = -1;

    public T? Current => _position >= 0 ? _items[_position] : null;

    public bool CanGoBack => _position > 0;

    public bool CanGoForward => _position < _items.Count - 1;

    /// <summary>Adds an item after the current one. As in a browser, items further forward are dropped.</summary>
    public void Visit(T item)
    {
        _items.RemoveRange(_position + 1, _items.Count - _position - 1);
        _items.Add(item);
        _position++;
    }

    /// <summary>Puts a newer version in place of the current item.</summary>
    public void Replace(T item) => _items[_position] = item;

    public T? GoBack() => CanGoBack ? _items[--_position] : null;

    public T? GoForward() => CanGoForward ? _items[++_position] : null;
}
