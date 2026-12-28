using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Storage.Streams;

namespace ClozeFlashcards.App.Services;

/// <summary>Speaks English words with Google Translate's voice.</summary>
public sealed class Pronouncer : IDisposable
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(10) };
    private readonly MediaPlayer _player = new();
    private (string Text, byte[] Audio)? _last;
    private TaskCompletionSource? _playing;

    public Pronouncer()
    {
        _player.CommandManager.IsEnabled = false; // Keep single words out of Windows' media controls.
        _player.MediaEnded += (_, _) => _playing?.TrySetResult();
        _player.MediaFailed += (_, e) => _playing?.TrySetException(new InvalidOperationException("Windows couldn't play the sound. " + e.ErrorMessage));
    }

    /// <summary>Finishes when the sound ends or a newer one replaces it.</summary>
    /// <exception cref="HttpRequestException">Google can't be reached or refused.</exception>
    /// <exception cref="TaskCanceledException">Google didn't answer in time.</exception>
    /// <exception cref="InvalidOperationException">The sound can't be played.</exception>
    public async Task SpeakAsync(string text)
    {
        if (_last?.Text != text)
            _last = (text, await Http.GetByteArrayAsync(
                "https://translate.google.com/translate_tts?ie=UTF-8&client=tw-ob&tl=en&q=" + Uri.EscapeDataString(text)));

        using var stream = new InMemoryRandomAccessStream();
        await stream.WriteAsync(_last.Value.Audio.AsBuffer());
        stream.Seek(0);
        _playing?.TrySetResult();
        var playing = _playing = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var source = MediaSource.CreateFromStream(stream, "audio/mpeg");
        _player.Source = source;
        _player.Play();
        await playing.Task;
    }

    public void Dispose()
    {
        _playing?.TrySetResult();
        _player.Dispose();
    }
}
