using ClozeFlashcards.App.Services;
using ClozeFlashcards.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace ClozeFlashcards.App.Views;

/// <summary>Waits until Anki can be reached, then asks which deck to use.</summary>
public sealed partial class StartPage : Page
{
    private static string LastDeckFile => Path.Combine(App.DataFolder, "last-deck.txt");
    private bool _closed;
    private IReadOnlyList<DeckInfo> _decks = [];

    public StartPage()
    {
        InitializeComponent();
        Loaded += async (_, _) => await WaitForAnkiAsync();
        Unloaded += (_, _) => _closed = true;
    }

    private async Task WaitForAnkiAsync()
    {
        while (!_closed)
        {
            try
            {
                _decks = await App.Anki.GetDecksAsync();
                ShowDecks();
                return;
            }
            catch (AnkiUnreachableException) when (!AnkiApp.IsRunning)
            {
                ShowProblem("Anki isn't running", "Start Anki so that this app can add words to your decks.", AnkiApp.IsInstalled);
            }
            catch (AnkiUnreachableException)
            {
                ShowProblem("Anki needs the AnkiConnect add-on",
                    "Anki is running but can't be reached. If it has just started, wait a moment. Otherwise, in Anki choose Tools > Add-ons > " +
                    $"Get Add-ons, enter the code {AnkiClient.AddOnCode}, then restart Anki.", false);
            }
            catch (AnkiException e) { ShowProblem("Anki isn't ready", e.Message, false); }
            await Task.Delay(1500);
        }
    }

    private void ShowProblem(string title, string message, bool canStart)
    {
        // Only assign changes, so that screen readers don't repeat the message.
        if (AnkiTitle.Text != title) AnkiTitle.Text = title;
        if (AnkiMessage.Text != message) AnkiMessage.Text = message;
        StartAnkiButton.Visibility = canStart ? Visibility.Visible : Visibility.Collapsed;
        AnkiPanel.Visibility = Visibility.Visible;
        DeckPanel.Visibility = Visibility.Collapsed;
    }

    private void ShowDecks()
    {
        string? last = null;
        try { if (File.Exists(LastDeckFile)) last = File.ReadAllText(LastDeckFile); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        DeckList.ItemsSource = _decks.OrderByDescending(d => d.Name == last).ToList(); // The last used deck comes first.
        AnkiPanel.Visibility = Visibility.Collapsed;
        DeckPanel.Visibility = Visibility.Visible;
    }

    private void StartAnki_Click(object sender, RoutedEventArgs e)
    {
        try { AnkiApp.Start(); }
        catch (System.ComponentModel.Win32Exception ex) { AnkiMessage.Text = "Windows couldn't start Anki: " + ex.Message; }
    }

    private void Deck_ItemClick(object sender, ItemClickEventArgs e) => Open(((DeckInfo)e.ClickedItem).Name);

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        App.DeckName = null;
        App.Window.Navigate(typeof(WordPage));
    }

    private void NewDeck_TextChanged(object sender, TextChangedEventArgs e) => CreateButton.IsEnabled = NewDeckBox.Text.Trim().Length > 0;

    private async void NewDeck_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        e.Handled = true;
        await CreateAsync();
    }

    private async void Create_Click(object sender, RoutedEventArgs e) => await CreateAsync();

    private async Task CreateAsync()
    {
        var name = NewDeckBox.Text.Trim();
        if (name.Length == 0) return;
        if (_decks.Any(d => string.Equals(d.Name, name, StringComparison.OrdinalIgnoreCase)))
        {
            ShowError($"There is already a deck named \"{name}\". Choose it from the list, or use another name.");
            return;
        }
        IsEnabled = false;
        try
        {
            await App.Anki.CreateDeckAsync(name);
            Open(name);
        }
        catch (AnkiUnreachableException) { await WaitForAnkiAsync(); }
        catch (AnkiException e) { ShowError(e.Message); }
        finally { IsEnabled = true; }
    }

    private void Open(string deck)
    {
        App.DeckName = deck;
        try
        {
            Directory.CreateDirectory(App.DataFolder);
            File.WriteAllText(LastDeckFile, deck);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { } // Only a convenience.
        App.Window.Navigate(typeof(WordPage));
    }

    private void ShowError(string message)
    {
        ErrorBar.Message = message;
        ErrorBar.IsOpen = true;
    }
}
