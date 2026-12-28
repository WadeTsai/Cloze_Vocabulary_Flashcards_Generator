using System.Diagnostics;

namespace ClozeFlashcards.App.Services;

/// <summary>The Anki desktop program itself.</summary>
public static class AnkiApp
{
    private static readonly string? ExePath = new[]
    {
        Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolder.ProgramFiles, Environment.SpecialFolder.ProgramFilesX86,
    }
    .Select(f => Environment.GetFolderPath(f))
    .SelectMany(f => new[] { Path.Combine(f, "Programs", "Anki", "anki.exe"), Path.Combine(f, "Anki", "anki.exe") })
    .FirstOrDefault(File.Exists);

    public static bool IsInstalled => ExePath is not null;

    public static bool IsRunning
    {
        get
        {
            var processes = Process.GetProcessesByName("anki");
            foreach (var process in processes) process.Dispose();
            return processes.Length > 0;
        }
    }

    public static void Start()
    {
        if (ExePath is not null) Process.Start(new ProcessStartInfo(ExePath) { UseShellExecute = true })?.Dispose();
    }
}
