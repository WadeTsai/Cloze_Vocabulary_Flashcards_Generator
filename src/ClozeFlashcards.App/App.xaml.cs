using ClozeFlashcards.Core;
using Microsoft.UI.Xaml;

namespace ClozeFlashcards.App;

public partial class App : Application
{
    public static MainWindow Window { get; private set; } = null!;

    public static AnkiClient Anki { get; } = new(
        new HttpClient { Timeout = TimeSpan.FromSeconds(20) },
        // For people who changed AnkiConnect's port.
        Uri.TryCreate(Environment.GetEnvironmentVariable("ANKICONNECT_URL"), UriKind.Absolute, out var address) ? address : null);

    /// <summary>The deck words are added to, or null to only look words up. Set by the start page.</summary>
    public static string? DeckName { get; set; }

    /// <summary>Kept only until the app closes.</summary>
    public static LookupHistory History { get; } = new();

    /// <summary>The words Back and Forward go through; also kept only until the app closes.</summary>
    public static Trail<Views.WordVisit> Visits { get; } = new();

    public static string DataFolder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ClozeFlashcards");

    public App()
    {
        // The default WebView2 data folder is next to the exe, which may not be writable.
        Environment.SetEnvironmentVariable("WEBVIEW2_USER_DATA_FOLDER", Path.Combine(DataFolder, "WebView2"));
        InitializeComponent();
    }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        Window = new MainWindow();
        // Lookups may still be waiting for an answer, and would crash when they update a page that no longer exists.
        Window.Closed += (_, _) => Environment.Exit(0);
        Window.Activate();
    }
}
