using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Web.WebView2.Core;

namespace ClozeFlashcards.App.Services;

/// <summary>
/// Loads pages of one website in a real browser view and reads data out of them with a script.
/// If the site shows a CAPTCHA or consent page, the view is shown to the learner to complete it.
/// </summary>
public sealed class SiteBrowser
{
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(12);
    private static readonly TimeSpan AttentionTimeout = TimeSpan.FromMinutes(5);
    // Cambridge's check normally passes by itself within a few seconds.
    private static readonly TimeSpan CheckGrace = TimeSpan.FromSeconds(6);

    private CancellationTokenSource? _current;
    private Task _last = Task.CompletedTask;
    private bool _pageLoaded;
    private int _status;
    private bool _needsAttention;

    private WebView2 _web = new();
    private bool _isShown;

    public SiteBrowser(string name)
    {
        Name = name;
        View.Children.Add(_web);
        IsShown = false;
    }

    public string Name { get; }

    /// <summary>Holds the browser view, which is replaced if its process fails.</summary>
    public Grid View { get; } = new();

    /// <summary>Whether the learner can see the page. A hidden one must not be reachable by keyboard or screen reader.</summary>
    public bool IsShown
    {
        get => _isShown;
        set
        {
            _isShown = value;
            Canvas.SetZIndex(View, value ? 1 : 0);
            _web.IsTabStop = value;
            AutomationProperties.SetAccessibilityView(_web, value ? AccessibilityView.Content : AccessibilityView.Raw);
        }
    }

    public event EventHandler<bool>? AttentionChanged;

    public void Skip() => _current?.Cancel();

    /// <param name="script">Returns a JSON-serializable result, or null while the page isn't ready.</param>
    /// <returns>The result, or default when the site was skipped, timed out or was unreachable.</returns>
    public async Task<T?> ReadAsync<T>(string url, string script, CancellationToken cancel) where T : class
    {
        // A newer request replaces the one in progress.
        _current?.Cancel();
        var current = _current = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        var previous = _last;
        var done = new TaskCompletionSource();
        _last = done.Task;
        try
        {
            await previous;
            try { return await ReadCoreAsync<T>(url, script, current.Token); }
            catch (Exception e) when (e is COMException or InvalidOperationException && !current.IsCancellationRequested)
            {
                // The browser process has ended, for example after a crash or an update. Start a new one.
                ReplaceBrowser();
                return await ReadCoreAsync<T>(url, script, current.Token);
            }
        }
        catch (OperationCanceledException) { return null; }
        finally
        {
            SetAttention(false);
            // Unload the page: it would otherwise use memory and be read out by screen readers while hidden.
            try { _web.CoreWebView2?.Navigate("about:blank"); }
            catch (Exception e) when (e is COMException or InvalidOperationException) { } // Replaced on the next read.
            done.SetResult();
        }
    }

    private async Task<T?> ReadCoreAsync<T>(string url, string script, CancellationToken cancel) where T : class
    {
        cancel.ThrowIfCancellationRequested();
        await EnsureReadyAsync();
        _pageLoaded = false;
        _status = 0;
        Core.Navigate(url);

        var started = DateTime.UtcNow;
        DateTime? blockedSince = null;
        var retried = false;
        while (true)
        {
            await Task.Delay(250, cancel);
            var now = DateTime.UtcNow;
            if (IsBlocked)
            {
                blockedSince ??= now;
                if (now - blockedSince > CheckGrace) SetAttention(true);
                if (now - blockedSince > AttentionTimeout) return null;
                continue;
            }
            if (blockedSince is not null) { blockedSince = null; started = now; SetAttention(false); }

            if (_pageLoaded && Core.Source.StartsWith("https:", StringComparison.Ordinal))
            {
                var json = await Core.ExecuteScriptAsync(script);
                if (json is not ("null" or "" or "undefined")) return JsonSerializer.Deserialize<T>(json, JsonSerializerOptions.Web);
            }
            if (now - started > LoadTimeout)
            {
                // A page occasionally stalls; loading it again nearly always helps.
                if (retried) return null;
                retried = true;
                started = now;
                Core.Navigate(url);
            }
        }
    }

    /// <summary>WebView2 returns null here once its process has ended.</summary>
    private CoreWebView2 Core => _web.CoreWebView2 ?? throw new InvalidOperationException("The browser has closed.");

    private void ReplaceBrowser()
    {
        View.Children.Clear();
        try { _web.Close(); }
        catch (Exception e) when (e is COMException or InvalidOperationException) { }
        _web = new WebView2();
        View.Children.Add(_web);
        IsShown = IsShown;
    }

    private bool IsBlocked =>
        _status is 403 or 429 or 503
        || Uri.TryCreate(Core.Source, UriKind.Absolute, out var uri)
            && (uri.Host.StartsWith("consent.") || uri.AbsolutePath.StartsWith("/sorry/"));

    private async Task EnsureReadyAsync()
    {
        if (_web.CoreWebView2 is not null) return;
        await _web.EnsureCoreWebView2Async();
        var core = _web.CoreWebView2!;
        core.IsMuted = true;
        core.Settings.AreDevToolsEnabled = false;
        core.NavigationStarting += (_, _) => { _pageLoaded = false; _status = 0; };
        core.DOMContentLoaded += (_, _) => _pageLoaded = true;
        core.NavigationCompleted += (_, e) => _status = e.HttpStatusCode;
        core.NewWindowRequested += (_, e) => e.Handled = true;
        core.DownloadStarting += (_, e) => e.Cancel = true;
    }

    private void SetAttention(bool needed)
    {
        if (_needsAttention == needed) return;
        _needsAttention = needed;
        AttentionChanged?.Invoke(this, needed);
    }
}
