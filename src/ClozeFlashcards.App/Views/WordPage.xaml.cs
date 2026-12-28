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
    private string _word = "";
    private string[] _phrases = [];

    public WordPage()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            App.Window.PictureCheckChanged += OnPictureCheckChanged;
            WordBox.Focus(FocusState.Programmatic);
            await ShowDecksAsync();
        };
        Unloaded += (_, _) => App.Window.PictureCheckChanged -= OnPictureCheckChanged;
    }

    // --- Deck ---

    private async Task ShowDecksAsync()
    {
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
        CancelSearches();
        App.Window.Navigate(typeof(StartPage));
    }

    private void StartAnki_Click(object sender, RoutedEventArgs e)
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
        if (word.Length == 0) return;
        CancelSearches();
        _lookup = new CancellationTokenSource();
        _word = word;
        Info.IsOpen = false;
        EmptyPanel.Visibility = WordPanel.Visibility = ActionBar.Visibility = Visibility.Collapsed;
        CardPanel.Visibility = Visibility.Visible;
        WordProgress.IsActive = true;
        PictureQuery.Text = word;
        await Task.WhenAll(LookUpWordAsync(word, _lookup.Token), FindPicturesAsync(word));
    }

    private async Task LookUpWordAsync(string word, CancellationToken cancel)
    {
        CambridgeEntry? entry = null;
        string? translation = null, failure = null;
        try
        {
            var examples = App.Window.Lookup.GetExamplesAsync(word, cancel);
            var translating = App.Window.Lookup.TranslateAsync(word, cancel);
            entry = await examples;
            translation = await translating;
        }
        catch (Exception ex) { failure = ex.Message; } // The learner can still fill in the card by hand.
        if (cancel.IsCancellationRequested) return;
        // Google repeats words it doesn't know.
        if (string.Equals(translation, word, StringComparison.OrdinalIgnoreCase)) translation = null;

        _phrases = [word, .. entry is null ? [] : entry.Forms.Append(entry.Headword).Where(p => p.Length > 0)];
        WordTitle.Text = word;
        TranslationBox.Text = translation ?? "";

        // For reading only: definitions aren't saved in the note.
        var definitions = entry?.Definitions ?? [];
        DefinitionPanel.Visibility = definitions.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        DefinitionHeader.Text = $"Definition of \"{entry?.Headword}\" · Cambridge Dictionary · not saved on the card";
        DefinitionList.ItemsSource = definitions;
        DefinitionScroller.ChangeView(null, 0, null, disableAnimation: true);

        var sentences = ClozeBuilder.Rank(entry?.Examples ?? [], _phrases);
        ExamplesList.ItemsSource = sentences;
        ExamplesList.Visibility = sentences.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ExamplesHint.Text = sentences.Count > 0
            ? "Pick one from Cambridge Dictionary, or edit it below"
            : entry is null ? "Type your own sentence."
            : "Cambridge Dictionary has no example for this. Type your own sentence.";
        ContextBox.Text = "";
        ExamplesList.SelectedIndex = sentences.Count > 0 ? 0 : -1;
        UpdateCloze();

        WordProgress.IsActive = false;
        WordPanel.Visibility = ActionBar.Visibility = Visibility.Visible;
        WordPanel.ChangeView(null, 0, null, disableAnimation: true);

        var problems = new List<string>();
        try
        {
            if (await App.Anki.ContainsTextAsync(App.DeckName, word)) problems.Add($"\"{word}\" is already in this deck.");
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
            if (translation is null) problems.Add("Google Translate gave no answer; type the translation yourself.");
            if (entry is null) problems.Add("Cambridge Dictionary didn't load. Search again to retry.");
        }
        if (problems.Count > 0) ShowInfo(InfoBarSeverity.Warning, string.Join(" ", problems));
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
            await App.Anki.AddNoteAsync(App.DeckName, note, pictures);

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
            if (EmptyPanel.Visibility == Visibility.Visible) WordBox.Focus(FocusState.Programmatic);
        }
    }

    private void StartOver()
    {
        CancelSearches();
        WordBox.Text = "";
        Pictures.ItemsSource = null;
        CardPanel.Visibility = ActionBar.Visibility = Visibility.Collapsed;
        EmptyPanel.Visibility = Visibility.Visible;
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
            StartAnkiButton.Visibility = AnkiApp.IsInstalled ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private void ShowInfo(InfoBarSeverity severity, string message)
    {
        StartAnkiButton.Visibility = Visibility.Collapsed;
        Info.Severity = severity;
        Info.Message = message;
        Info.IsOpen = true;
    }
}
