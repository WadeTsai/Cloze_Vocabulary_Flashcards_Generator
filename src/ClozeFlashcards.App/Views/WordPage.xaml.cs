using System.Text.RegularExpressions;
using ClozeFlashcards.App.Services;
using ClozeFlashcards.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;

namespace ClozeFlashcards.App.Views;

public sealed record PictureItem(PictureResult Picture, BitmapImage Source);

/// <summary>Looks up a word and turns it into a card: word details on the left, pictures on the right.</summary>
public sealed partial class WordPage : Page
{
    private CancellationTokenSource _lookup = new();
    private CancellationTokenSource _pictureSearch = new();
    private readonly Pronouncer _pronouncer = new();
    private string _word = "";
    private string? _shownWord; // Null while a word is still being looked up.
    private Action? _infoAction;
    private string[] _phrases = [];

    public WordPage()
    {
        InitializeComponent();
        if (LookUpOnly)
        {
            // Hide everything that only matters for making a card.
            DeckBox.Visibility = NewDeckButton.Visibility = SentencePanel.Visibility = Visibility.Collapsed;
            ChooseDeckButton.Visibility = Visibility.Visible;
            ExamplesList.SelectionMode = ListViewSelectionMode.None;
            ExamplesList.MaxHeight = double.PositiveInfinity;
            DefinitionScroller.MaxHeight = 300;
            Pictures.SelectionMode = ListViewSelectionMode.None;
            PicturesHeader.Text = "Pictures";
        }
        ShowHistory();
        Loaded += async (_, _) =>
        {
            App.Window.PictureCheckChanged += OnPictureCheckChanged;
            WordBox.Focus(FocusState.Programmatic);
            await ShowDecksAsync();
        };
        Unloaded += (_, _) =>
        {
            App.Window.PictureCheckChanged -= OnPictureCheckChanged;
            _pronouncer.Dispose();
        };
    }

    private static bool LookUpOnly => App.DeckName is null;

    // --- Deck ---

    private async Task ShowDecksAsync()
    {
        if (LookUpOnly) return;
        IReadOnlyList<DeckInfo> decks;
        try { decks = await App.Anki.GetDecksAsync(); }
        catch (AnkiException e) { ShowAnkiProblem(e); return; }
        var current = App.DeckName; // Replacing the items clears the selection.
        DeckBox.ItemsSource = decks;
        DeckBox.SelectedItem = decks.FirstOrDefault(d => d.Name == current);
    }

    private void Deck_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DeckBox.SelectedItem is DeckInfo deck) App.DeckName = deck.Name;
    }

    private void NewDeck_Click(object sender, RoutedEventArgs e)
    {
        KeepSentence();
        CancelSearches();
        App.Window.Navigate(typeof(StartPage));
    }

    private void StartAnki()
    {
        try
        {
            AnkiApp.Start();
            Info.IsOpen = false;
        }
        catch (System.ComponentModel.Win32Exception ex) { ShowInfo(InfoBarSeverity.Error, "Windows couldn't start Anki: " + ex.Message); }
    }

    // --- Word ---

    private async void Word_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var word = Regex.Replace(args.QueryText, @"\s+", " ").Trim();
        if (word.Length > 0) await LookUpAsync(word);
    }

    /// <param name="typed">What the learner typed, when <paramref name="word"/> is a correction of it.</param>
    /// <param name="exact">Don't correct the spelling.</param>
    private async Task LookUpAsync(string word, string? typed = null, bool exact = false)
    {
        KeepSentence();
        CancelSearches();
        _lookup = new CancellationTokenSource();
        _word = word;
        Info.IsOpen = false;
        Grid.SetRow(Info, 1);
        EmptyPanel.Visibility = HistoryPanel.Visibility = WordPanel.Visibility = ActionBar.Visibility = Visibility.Collapsed;
        CardPanel.Visibility = Visibility.Visible;
        WordProgress.IsActive = true;
        WordBox.Text = PictureQuery.Text = word;
        await Task.WhenAll(LookUpWordAsync(word, typed, exact, _lookup.Token), FindPicturesAsync(word));
    }

    private async Task LookUpWordAsync(string word, string? typed, bool exact, CancellationToken cancel)
    {
        CambridgeEntry? entry = null;
        TranslationResult? translated = null;
        string? failure = null;
        try
        {
            var examples = App.Window.Lookup.GetExamplesAsync(word, cancel);
            var translating = App.Window.Lookup.TranslateAsync(word, cancel);
            entry = await examples;
            translated = await translating;
        }
        catch (Exception ex) { failure = ex.Message; } // The learner can still fill in the card by hand.
        if (cancel.IsCancellationRequested) return;
        if (entry is { Headword: "" } && typed is null && !exact
            && SpellingCorrector.FindNearest(word, translated?.Suggestion, entry.Suggestions) is { } nearest)
        {
            await LookUpAsync(nearest, typed: word);
            return;
        }

        var translation = translated?.Text;
        // Google repeats words it doesn't know.
        if (string.Equals(translation, word, StringComparison.OrdinalIgnoreCase)) translation = null;

        _phrases = [word, .. entry is null ? [] : entry.Forms.Append(entry.Headword).Where(p => p.Length > 0)];
        WordTitle.Text = word;
        TranslationBox.Text = translation ?? "";

        // For reading only: definitions aren't saved in the note.
        var definitions = entry?.Definitions ?? [];
        GrammarList.ItemsSource = WordGrammar.Describe(entry?.Sections ?? [], word, definitions.FirstOrDefault()?.Text ?? "");
        DefinitionPanel.Visibility = definitions.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DefinitionHeader.Text = $"Definition of \"{entry?.Headword}\" · Cambridge Dictionary" + (LookUpOnly ? "" : " · not saved on the card");
        DefinitionList.ItemsSource = definitions;
        DefinitionScroller.ChangeView(null, 0, null, disableAnimation: true);

        var sentences = ClozeBuilder.Rank(entry?.Examples ?? [], _phrases);
        ExamplesList.ItemsSource = sentences;
        ExamplesList.Visibility = sentences.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ExamplesHint.Text = sentences.Count > 0
            ? LookUpOnly ? "From Cambridge Dictionary" : "Pick one from Cambridge Dictionary, or edit it below"
            : (entry is null ? "" : "Cambridge Dictionary has no example for this. ") + (LookUpOnly ? "" : "Type your own sentence.");
        ContextBox.Text = "";
        if (!LookUpOnly) ExamplesList.SelectedIndex = sentences.Count > 0 ? 0 : -1;
        UpdateCloze();

        // Words with several meanings would fill the history, so it shows only the main ones.
        string[] meanings = definitions.Length > 0 ? [.. definitions.Take(3).Select(d => d.Text)] : translation is null ? [] : [translation];
        if (meanings.Length > 0) App.History.Record(word, meanings);
        _shownWord = word;

        WordProgress.IsActive = false;
        WordPanel.Visibility = Visibility.Visible;
        ActionBar.Visibility = LookUpOnly ? Visibility.Collapsed : Visibility.Visible;
        WordPanel.ChangeView(null, 0, null, disableAnimation: true);

        var problems = new List<string>();
        if (typed is not null) problems.Add($"No result for \"{typed}\". Showing \"{word}\" instead.");
        try
        {
            if (App.DeckName is { } deck && await App.Anki.ContainsTextAsync(deck, word)) problems.Add($"\"{word}\" is already in this deck.");
        }
        catch (AnkiException e)
        {
            if (!cancel.IsCancellationRequested) ShowAnkiProblem(e);
            return;
        }
        if (cancel.IsCancellationRequested) return;
        if (failure is not null) problems.Add("The built-in browser failed: " + failure);
        else
        {
            if (translation is null) problems.Add("Google Translate gave no answer" + (LookUpOnly ? "." : "; type the translation yourself."));
            if (entry is null) problems.Add("Cambridge Dictionary didn't load. Search again to retry.");
        }
        if (problems.Count == 0) return;
        ShowInfo(InfoBarSeverity.Warning, string.Join(" ", problems));
        if (typed is not null) OfferInfoAction($"Use \"{typed}\"", async () => await LookUpAsync(typed, exact: true));
    }

    private async void Pronounce_Click(object sender, RoutedEventArgs e)
    {
        try { await _pronouncer.SpeakAsync(_word); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            ShowInfo(InfoBarSeverity.Warning, "Google Translate couldn't pronounce this now. Try again later.");
        }
        catch (InvalidOperationException ex) { ShowInfo(InfoBarSeverity.Warning, ex.Message); }
    }

    private void Examples_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (ExamplesList.SelectedItem is string sentence) ContextBox.Text = sentence;
    }

    private void Context_TextChanged(object sender, TextChangedEventArgs e) => UpdateCloze();

    private void UpdateCloze()
    {
        // Without a match the sentence is copied as it is, ready for the learner to select the word to hide.
        ClozeBox.Text = ClozeBuilder.Create(ContextBox.Text, _phrases) ?? ContextBox.Text;
        UpdateClozeHint(); // TextChanged isn't raised when the text stays the same.
    }

    private void Cloze_TextChanged(object sender, TextChangedEventArgs e) => UpdateClozeHint();

    private void UpdateClozeHint() => ClozeHint.Visibility = HasCloze ? Visibility.Collapsed : Visibility.Visible;

    private bool HasCloze => Regex.IsMatch(ClozeBox.Text, @"\{\{c[1-9]\d*::.+?\}\}");

    private void HideWord_Click(object sender, RoutedEventArgs e)
    {
        var selected = ClozeBox.SelectedText;
        var word = selected.Trim();
        if (word.Length == 0) { ClozeBox.Focus(FocusState.Programmatic); return; }
        ClozeBox.SelectedText = selected.Replace(word, $"{{{{c1::{word}}}}}");
    }

    // --- Pictures ---

    private async void Picture_QuerySubmitted(AutoSuggestBox sender, AutoSuggestBoxQuerySubmittedEventArgs args)
    {
        var query = args.QueryText.Trim();
        if (query.Length > 0) await FindPicturesAsync(query);
    }

    private async Task FindPicturesAsync(string query)
    {
        _pictureSearch.Cancel();
        _pictureSearch = new CancellationTokenSource();
        var cancel = _pictureSearch.Token;
        Pictures.ItemsSource = null;
        UpdateSummary();
        PictureMessage.Visibility = Visibility.Collapsed;
        PictureProgress.IsActive = true;

        PictureResult[]? results = null;
        var message = "Google Images returned no pictures. Try other search words.";
        try { results = await App.Window.Lookup.FindPicturesAsync(query, cancel); }
        catch (Exception ex) { message = ex.Message; }
        if (cancel.IsCancellationRequested) return;

        PictureProgress.IsActive = false;
        Pictures.ItemsSource = (results ?? []).Select(p => new PictureItem(p, CreateImage(p.Thumbnail))).ToList();
        PictureMessage.Text = message;
        PictureMessage.Visibility = results is { Length: > 0 } ? Visibility.Collapsed : Visibility.Visible;
    }

    private void OnPictureCheckChanged(object? sender, bool needed)
    {
        PictureCheck.Visibility = needed ? Visibility.Visible : Visibility.Collapsed;
        PictureProgress.IsActive = !needed && !_pictureSearch.IsCancellationRequested;
    }

    private void PictureCheck_Click(object sender, RoutedEventArgs e) => App.Window.ShowPictureCheck();

    private static BitmapImage CreateImage(string address)
    {
        if (!address.StartsWith("data:", StringComparison.Ordinal)) return new BitmapImage(new Uri(address));
        var image = new BitmapImage();
        _ = LoadAsync();
        return image;

        async Task LoadAsync()
        {
            try
            {
                using var stream = new MemoryStream(await PictureDownloader.LoadAsync(address));
                await image.SetSourceAsync(stream.AsRandomAccessStream());
            }
            catch (Exception) { } // An unreadable thumbnail just stays blank.
        }
    }

    private void Pictures_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        // Fill the width with as many equal columns of about 180 px as fit.
        if (Pictures.ItemsPanelRoot is not ItemsWrapGrid panel) return;
        var width = e.NewSize.Width - 8;
        var columns = Math.Max(2, Math.Floor(width / 180));
        panel.ItemWidth = Math.Floor(width / columns);
        panel.ItemHeight = Math.Floor(panel.ItemWidth * 0.75);
    }

    private void Pictures_SelectionChanged(object sender, SelectionChangedEventArgs e) => UpdateSummary();

    private void UpdateSummary() => Summary.Text = Pictures.SelectedItems.Count switch
    {
        0 => "No picture selected",
        1 => "1 picture selected",
        var n => $"{n} pictures selected",
    };

    // --- Saving ---

    private async void Add_Click(object sender, RoutedEventArgs e)
    {
        if (App.DeckName is not { } deck) return;
        var note = new VocabularyNote(_word, TranslationBox.Text, ContextBox.Text, ClozeBox.Text);
        var chosen = Pictures.SelectedItems.Cast<PictureItem>().Select(i => i.Picture).ToList();
        IsEnabled = false;
        Summary.Text = "Saving…";
        try
        {
            var pictures = (await Task.WhenAll(chosen.Select(PictureDownloader.GetAsync))).OfType<Picture>().ToList();
            if (chosen.Count > 0 && pictures.Count == 0)
            {
                ShowInfo(InfoBarSeverity.Error, "Nothing was added: the pictures couldn't be downloaded. Choose others, or deselect them.");
                return;
            }
            await App.Anki.AddNoteAsync(deck, note, pictures);

            App.History.MarkAdded(_word, note.Context, note.Translation);
            var missing = chosen.Count - pictures.Count;
            StartOver();
            await ShowDecksAsync();
            ShowInfo(missing > 0 ? InfoBarSeverity.Warning : InfoBarSeverity.Success, $"Added \"{note.Text}\""
                + pictures.Count switch { 0 => ".", 1 => " with 1 picture.", var n => $" with {n} pictures." }
                + (missing > 0 ? $" {missing} couldn't be downloaded." : ""));
        }
        catch (AnkiException ex) { ShowAnkiProblem(ex); }
        finally
        {
            IsEnabled = true;
            UpdateSummary();
            if (CardPanel.Visibility == Visibility.Collapsed) WordBox.Focus(FocusState.Programmatic);
        }
    }

    private void StartOver()
    {
        KeepSentence();
        CancelSearches();
        WordBox.Text = "";
        Pictures.ItemsSource = null;
        CardPanel.Visibility = ActionBar.Visibility = Visibility.Collapsed;
        ShowHistory();
    }

    // --- History ---

    private void ShowHistory()
    {
        var entries = App.History.Entries;
        EmptyPanel.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        HistoryPanel.Visibility = entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Grid.SetRow(Info, entries.Count > 0 ? 3 : 1); // Messages go below the history, which belongs right under the search box.
        HistoryHeader.Text = $"Looked up this time ({entries.Count})";
        HistoryList.ItemsSource = entries.ToList();
    }

    private void KeepSentence()
    {
        if (_shownWord is not null) App.History.SetSentence(_shownWord, ContextBox.Text);
        _shownWord = null;
    }

    private void CancelSearches()
    {
        _lookup.Cancel();
        _pictureSearch.Cancel();
    }

    private void ShowAnkiProblem(AnkiException e)
    {
        if (e is not AnkiUnreachableException) ShowInfo(InfoBarSeverity.Error, e.Message);
        else if (AnkiApp.IsRunning) ShowInfo(InfoBarSeverity.Error, "Anki can't be reached. Wait until it has started, then try again.");
        else
        {
            ShowInfo(InfoBarSeverity.Error, "Anki isn't running. Start it to add this word; your work here is kept.");
            if (AnkiApp.IsInstalled) OfferInfoAction("Start Anki", StartAnki);
        }
    }

    private void OfferInfoAction(string label, Action action)
    {
        _infoAction = action;
        InfoButton.Content = label;
        InfoButton.Visibility = Visibility.Visible;
    }

    private void InfoButton_Click(object sender, RoutedEventArgs e) => _infoAction?.Invoke();

    private void ShowInfo(InfoBarSeverity severity, string message)
    {
        InfoButton.Visibility = Visibility.Collapsed;
        Info.Severity = severity;
        Info.Message = message;
        Info.IsOpen = true;
    }
}
