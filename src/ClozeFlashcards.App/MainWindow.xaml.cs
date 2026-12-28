using ClozeFlashcards.App.Services;
using ClozeFlashcards.App.Views;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Windows.Graphics;

namespace ClozeFlashcards.App;

public sealed partial class MainWindow : Window
{
    private readonly List<SiteBrowser> _waiting = [];
    private readonly SiteBrowser _pictures;

    /// <summary>Raised with true when Google Images shows a CAPTCHA or consent page, and with false when that is over.</summary>
    public event EventHandler<bool>? PictureCheckChanged;

    public void ShowPictureCheck() => SetWaiting(_pictures, true);

    public DictionaryLookup Lookup { get; }

    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.SetIcon(Path.Combine(AppContext.BaseDirectory, "Assets", "app.ico"));
        var scale = GetDpi() / 96.0;
        var screen = DisplayArea.GetFromWindowId(AppWindow.Id, DisplayAreaFallback.Nearest).WorkArea;
        AppWindow.Resize(new SizeInt32(Math.Min((int)(1240 * scale), screen.Width), Math.Min((int)(860 * scale), screen.Height)));
        if (AppWindow.Presenter is OverlappedPresenter presenter)
        {
            // Below this the two columns no longer fit side by side.
            presenter.PreferredMinimumWidth = Math.Min((int)(900 * scale), screen.Width);
            presenter.PreferredMinimumHeight = Math.Min((int)(600 * scale), screen.Height);
        }

        _pictures = new SiteBrowser("Google Images");
        _pictures.AttentionChanged += (_, needed) =>
        {
            // Pictures are optional, so the word page offers the check instead of being covered by it.
            if (!needed) SetWaiting(_pictures, false);
            PictureCheckChanged?.Invoke(this, needed);
        };
        BrowserHost.Children.Add(_pictures.View);
        Lookup = new DictionaryLookup(AddBrowser("Cambridge Dictionary"), AddBrowser("Google Translate"), _pictures);
        ShowWaitingSite();
        Navigate(typeof(StartPage));
    }

    public void Navigate(Type page)
    {
        RootFrame.Navigate(page);
        RootFrame.BackStack.Clear();
    }

    private SiteBrowser AddBrowser(string name)
    {
        var browser = new SiteBrowser(name);
        browser.AttentionChanged += (_, needed) => SetWaiting(browser, needed);
        BrowserHost.Children.Add(browser.View);
        return browser;
    }

    private void SetWaiting(SiteBrowser browser, bool waiting)
    {
        _waiting.Remove(browser);
        if (waiting) _waiting.Add(browser);
        ShowWaitingSite();
    }

    private void ShowWaitingSite()
    {
        var site = _waiting.FirstOrDefault();
        FramePanel.Visibility = site is null ? Visibility.Visible : Visibility.Collapsed;
        BrowserInfo.Visibility = site is null ? Visibility.Collapsed : Visibility.Visible;
        // Browsers hidden behind the frame must not be reachable by keyboard or screen reader.
        foreach (var child in BrowserHost.Children)
        {
            var active = child == site?.View;
            Canvas.SetZIndex(child, active ? 1 : 0);
            child.IsTabStop = active;
            AutomationProperties.SetAccessibilityView(child, active ? AccessibilityView.Content : AccessibilityView.Raw);
        }
        if (site is null) return;
        BrowserInfo.Title = $"{site.Name} needs you";
        BrowserInfo.Message = "Complete the check or consent on the page below. The app continues by itself afterwards.";
    }

    private void SkipSite_Click(object sender, RoutedEventArgs e) => _waiting.FirstOrDefault()?.Skip();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetDpiForWindow(nint hwnd);

    private uint GetDpi() => GetDpiForWindow(WinRT.Interop.WindowNative.GetWindowHandle(this));
}
