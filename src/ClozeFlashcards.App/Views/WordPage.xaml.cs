using System.Text.RegularExpressions;
using ClozeFlashcards.App.Services;
using ClozeFlashcards.Core;
using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.System;
using Windows.UI.Core;

namespace ClozeFlashcards.App.Views;

public sealed record PictureItem(PictureResult Picture, BitmapImage Source);

/// <summary>Looks up a word and turns it into a card: word details on the left, pictures on the right.</summary>
public sealed partial class WordPage : Page
{
    private CancellationTokenSource _lookup = new();
    private CancellationTokenSource _pictureSearch = new();
    private readonly Pronouncer _pronouncer = new();
    private WordVisit? _visit; // The word being looked up or shown.
    private WordVisit? _shown; // Null while a word is still being looked up, or when the history shows.
    private string _clozeSource = "";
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
        Leave();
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

    /// <summary>Ctrl+L, as for a browser's address bar.</summary>
    private void FocusWord_Invoked(KeyboardAccelerator sender, KeyboardAcceleratorInvokedEventArgs args)
    {
        args.Handled = true;
        WordBox.Focus(FocusState.Keyboard);
        // The focus goes to the text box inside, which is the part that can select text.
        if (FocusManager.GetFocusedElement(XamlRoot) is TextBox box) box.SelectAll();
    }

    /// <param name="typed">What the learner typed, when <paramref name="word"/> is a correction or translation of it.</param>
    /// <param name="exact">Don't correct the spelling.</param>
    private async Task LookUpAsync(string word, string? typed = null, bool exact = false)
    {
        Leave();
        CancelSearches();
        _lookup = new CancellationTokenSource();
        var cancel = _lookup.Token;
        ShowCard(isLoading: true);
        WordBox.Text = word;

        if (ChineseInput.IsChinese(word))
        {
            Pictures.ItemsSource = null;
            PictureQuery.Text = "";
            PictureMessage.Visibility = Visibility.Collapsed;
            PictureProgress.IsActive = true;
            string? english = null;
            try { english = ChineseInput.CleanTranslation((await App.Window.Lookup.TranslateToEnglishAsync(word, cancel))?.Text); }
            catch (Exception) { } // Reported below, like an empty answer.
            if (cancel.IsCancellationRequested) return;
            if (english is not null)
            {
                await LookUpAsync(english, typed: word, exact: true);
                return;
            }
            StartOver();
            WordBox.Text = word;
            ShowInfo(InfoBarSeverity.Warning, $"Google Translate couldn't translate \"{word}\" to English. Try again, or type an English word.");
            return;
        }

        _visit = new WordVisit(word);
        await Task.WhenAll(LookUpWordAsync(_visit, typed, exact, cancel), FindPicturesAsync(_visit, word));
    }

    private async Task LookUpWordAsync(WordVisit visit, string? typed, bool exact, CancellationToken cancel)
    {
        var word = visit.Word;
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

        var isTranslated = typed is not null && ChineseInput.IsChinese(typed);
        // Google capitalizes some translations, such as "Experience"; the dictionary knows better.
        if (isTranslated && string.Equals(entry?.Headword, word, StringComparison.OrdinalIgnoreCase)) visit.Word = word = entry!.Headword;

        visit.Entry = entry;
        // Google repeats words it doesn't know.
        visit.Translation = translated?.Text is { } text && !string.Equals(text, word, StringComparison.OrdinalIgnoreCase) ? text : "";

        // Words with several meanings would fill the history, so it shows only the main ones.
        string[] meanings = entry is { Definitions.Length: > 0 } ? [.. entry.Definitions.Take(3).Select(d => d.Text)] : visit.Translation.Length > 0 ? [visit.Translation] : [];
        if (meanings.Length > 0) App.History.Record(word, meanings);
        if (string.Equals(App.Visits.Current?.Word, word, StringComparison.OrdinalIgnoreCase)) App.Visits.Replace(visit);
        else App.Visits.Visit(visit);

        await ShowAsync(visit, typed is null ? null : isTranslated ? $"\"{typed}\" is \"{word}\" in English." : $"No result for \"{typed}\". Showing \"{word}\" instead.",
            failure, cancel, correctedFrom: isTranslated ? null : typed);
    }

    /// <summary>Shows a word whose details are known, either just looked up or visited before.</summary>
    /// <param name="notice">Tells how the word differs from what was typed.</param>
    /// <param name="correctedFrom">Offered to be looked up after all.</param>
    private async Task ShowAsync(WordVisit visit, string? notice, string? failure, CancellationToken cancel, string? correctedFrom = null)
    {
        var (word, entry) = (visit.Word, visit.Entry);
        _phrases = [word, .. entry is null ? [] : entry.Forms.Append(entry.Headword).Where(p => p.Length > 0)];
        WordBox.Text = WordTitle.Text = word;
        TranslationBox.Text = visit.Translation;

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
        if (!LookUpOnly) ExamplesList.SelectedIndex = visit.Draft?.SentenceIndex ?? (sentences.Count > 0 ? 0 : -1);
        if (visit.Draft is { } draft) ContextBox.Text = draft.Context;
        UpdateCloze();
        if (visit.Draft is { } edited) ClozeBox.Text = edited.Cloze;

        _visit = _shown = visit;
        ShowCard(isLoading: false);
        WordPanel.ChangeView(null, 0, null, disableAnimation: true);

        var problems = new List<string>();
        if (notice is not null) problems.Add(notice);
        var isWarning = !(notice is not null && correctedFrom is null);
        try
        {
            if (App.DeckName is { } deck && await App.Anki.ContainsTextAsync(deck, word)) { problems.Add($"\"{word}\" is already in this deck."); isWarning = true; }
        }
        catch (AnkiException e)
        {
            if (!cancel.IsCancellationRequested) ShowAnkiProblem(e);
            return;
        }
        if (cancel.IsCancellationRequested) return;
        if (failure is not null) { problems.Add("The built-in browser failed: " + failure); isWarning = true; }
        else
        {
            if (visit.Translation.Length == 0) { problems.Add("Google Translate gave no answer" + (LookUpOnly ? "." : "; type the translation yourself.")); isWarning = true; }
            if (entry is null) { problems.Add("Cambridge Dictionary didn't load. Search again to retry."); isWarning = true; }
        }
        if (problems.Count == 0) return;
        ShowInfo(isWarning ? InfoBarSeverity.Warning : InfoBarSeverity.Informational, string.Join(" ", problems));
        if (correctedFrom is not null) OfferInfoAction($"Use \"{correctedFrom}\"", async () => await LookUpAsync(correctedFrom, exact: true));
    }

    private void ShowCard(bool isLoading)
    {
        Info.IsOpen = false;
        Grid.SetRow(Info, 1);
        EmptyPanel.Visibility = HistoryPanel.Visibility = Visibility.Collapsed;
        CardPanel.Visibility = Visibility.Visible;
        WordProgress.IsActive = isLoading;
        WordPanel.Visibility = isLoading ? Visibility.Collapsed : Visibility.Visible;
        ActionBar.Visibility = isLoading || LookUpOnly ? Visibility.Collapsed : Visibility.Visible;
        UpdateNavigation();
    }

    // --- Back and forward ---

    // While no word is shown (the history, or a lookup in progress), Back returns to the last one.
    private async void Back_Click(object sender, RoutedEventArgs e) => await RevisitAsync(_shown is null ? App.Visits.Current : App.Visits.GoBack());

    private async void Forward_Click(object sender, RoutedEventArgs e) => await RevisitAsync(App.Visits.GoForward());

    /// <summary>Text boxes use the arrow keys themselves, even with Alt, so the buttons' shortcuts don't work from there.</summary>
    protected override void OnPreviewKeyDown(KeyRoutedEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.OriginalSource is not TextBox || !IsDown(VirtualKey.Menu) || IsDown(VirtualKey.Control)) return;
        if (e.Key is not (VirtualKey.Left or VirtualKey.Right)) return;
        e.Handled = true;
        if (e.Key == VirtualKey.Left && BackButton.IsEnabled) Back_Click(this, e);
        if (e.Key == VirtualKey.Right && ForwardButton.IsEnabled) Forward_Click(this, e);

        static bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
    }

    private void UpdateNavigation()
    {
        BackButton.IsEnabled = _shown is null ? App.Visits.Current is not null : App.Visits.CanGoBack;
        ForwardButton.IsEnabled = _shown is not null && App.Visits.CanGoForward;
    }

    private async Task RevisitAsync(WordVisit? visit)
    {
        if (visit is null) return;
        Leave();
        CancelSearches();
        _lookup = new CancellationTokenSource();
        var showing = ShowAsync(visit, null, null, _lookup.Token);
        if (visit.Pictures is { } pictures)
        {
            PictureQuery.Text = visit.PictureQuery;
            PictureProgress.IsActive = false;
            PictureMessage.Visibility = Visibility.Collapsed;
            ShowPictures(pictures, visit.ChosenPictures);
        }
        else await FindPicturesAsync(visit, visit.PictureQuery);
        await showing;
    }

    /// <summary>Remembers the learner's changes to the word that is shown, before something else replaces it.</summary>
    private void Leave()
    {
        if (_shown is not { } visit) return;
        _shown = null;
        visit.Translation = TranslationBox.Text;
        visit.ChosenPictures = ChosenPictures;
        if (LookUpOnly) return;
        visit.Draft = new(ExamplesList.SelectedIndex, ContextBox.Text, ClozeBox.Text);
        App.History.SetSentence(visit.Word, ContextBox.Text);
    }

    private async void Pronounce_Click(object sender, RoutedEventArgs e)
    {
        if (_shown is not { } visit) return;
        try { await _pronouncer.SpeakAsync(visit.Word); }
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

    private void Context_TextChanged(object sender, TextChangedEventArgs e)
    {
        // This comes a moment after the text was set, when a revisited word's own cloze may already be in place.
        if (ContextBox.Text != _clozeSource) UpdateCloze();
    }

    private void UpdateCloze()
    {
        _clozeSource = ContextBox.Text;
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
        if (query.Length > 0 && _visit is { } visit) await FindPicturesAsync(visit, query);
    }

    private async Task FindPicturesAsync(WordVisit visit, string query)
    {
        _pictureSearch.Cancel();
        _pictureSearch = new CancellationTokenSource();
        var cancel = _pictureSearch.Token;
        PictureQuery.Text = visit.PictureQuery = query;
        (visit.Pictures, visit.ChosenPictures) = (null, []);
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
        if (results is { Length: > 0 }) visit.Pictures = results;
        ShowPictures(results ?? [], []);
        PictureMessage.Text = message;
        PictureMessage.Visibility = results is { Length: > 0 } ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowPictures(PictureResult[] pictures, IReadOnlyList<PictureResult> chosen)
    {
        var items = pictures.Select(p => new PictureItem(p, CreateImage(p.Thumbnail))).ToList();
        Pictures.ItemsSource = items;
        if (!LookUpOnly) foreach (var item in items.Where(i => chosen.Contains(i.Picture))) Pictures.SelectedItems.Add(item);
        UpdateSummary();
    }

    private List<PictureResult> ChosenPictures => [.. Pictures.SelectedItems.Cast<PictureItem>().Select(i => i.Picture)];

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
        if (App.DeckName is not { } deck || _shown is not { } visit) return;
        var note = new VocabularyNote(visit.Word, TranslationBox.Text, ContextBox.Text, ClozeBox.Text);
        var chosen = ChosenPictures;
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

            App.History.MarkAdded(visit.Word, note.Context, note.Translation);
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
        Leave();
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
        UpdateNavigation();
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
