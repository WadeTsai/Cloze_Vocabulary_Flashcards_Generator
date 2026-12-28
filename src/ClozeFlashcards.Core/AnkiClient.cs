using System.Globalization;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ClozeFlashcards.Core;

public sealed record DeckInfo(string Name, int CardCount);

public sealed record VocabularyNote(string Text, string Translation, string Context, string ContextCloze);

public sealed record Picture(string Extension, byte[] Data);

public class AnkiException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Nothing answered: Anki isn't running, or it doesn't have the AnkiConnect add-on.</summary>
public sealed class AnkiUnreachableException(Exception inner) : AnkiException("Anki can't be reached.", inner);

/// <summary>Works on the collection that is open in the Anki app, through its AnkiConnect add-on.</summary>
public sealed partial class AnkiClient(HttpClient http, Uri? address = null)
{
    public const string AddOnCode = "2055492159";
    private const string NoteTypeName = "SalaV2 Word";
    private static readonly Uri DefaultAddress = new("http://127.0.0.1:8765");
    private static readonly string[] Fields =
        ["Date", "Text", "Translation", "Context", "ContextCloze", "Note", "Title", "Url", "Favicon", "Audio"];
    private static readonly string[] RequiredFields = Fields[..6];

    public async Task<IReadOnlyList<DeckInfo>> GetDecksAsync()
    {
        var ids = await InvokeAsync<Dictionary<string, long>>("deckNamesAndIds");
        var stats = await InvokeAsync<Dictionary<string, JsonElement>>("getDeckStats", new { decks = ids.Keys });
        return [.. ids.OrderBy(d => d.Key, StringComparer.CurrentCultureIgnoreCase).Select(d => new DeckInfo(d.Key,
            stats.TryGetValue(d.Value.ToString(CultureInfo.InvariantCulture), out var s) ? s.GetProperty("total_in_deck").GetInt32() : 0))];
    }

    /// <summary>Creates an empty deck. Anki treats an existing name as success, so check the deck list first.</summary>
    public Task CreateDeckAsync(string name) => InvokeAsync<long>("createDeck", new { deck = name });

    /// <summary>Whether the deck already has a note for this word (ignoring case).</summary>
    public async Task<bool> ContainsTextAsync(string deck, string text) =>
        (await FindNotesAsync($"\"deck:{EscapeQuery(deck)}\" \"Text:{EscapeQuery(EscapeHtml(text))}\"")).Length > 0;

    /// <summary>Adds the note to the deck, with any pictures in its "Note" field.</summary>
    /// <returns>The new note's id.</returns>
    public async Task<long> AddNoteAsync(string deck, VocabularyNote note, IReadOnlyList<Picture>? pictures = null)
    {
        var noteType = await FindOrCreateNoteTypeAsync(deck);

        // Pictures first: if one fails, no incomplete note is left. Names depend on the content, so retrying is safe.
        var pictureHtml = "";
        foreach (var picture in pictures ?? [])
        {
            var name = await InvokeAsync<string>("storeMediaFile", new
            {
                filename = GetFileName(note.Text, picture),
                data = Convert.ToBase64String(picture.Data),
            });
            pictureHtml += $"<img src=\"{name}\" style=\"max-width: 320px; max-height: 320px;\">";
        }

        // Anki refuses a cloze note without a cloze, so a note without a usable sentence asks for the word itself.
        var cloze = ClozePattern().IsMatch(note.ContextCloze) ? note.ContextCloze : $"{{{{c1::{note.Text.Trim()}}}}}";
        var fields = new Dictionary<string, string>
        {
            ["Date"] = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(CultureInfo.InvariantCulture),
            ["Text"] = EscapeHtml(note.Text),
            ["Translation"] = EscapeHtml(note.Translation),
            ["Context"] = EscapeHtml(note.Context),
            ["ContextCloze"] = EscapeHtml(cloze),
            ["Note"] = pictureHtml,
        };
        return await InvokeAsync<long>("addNote", new
        {
            note = new { deckName = deck, modelName = noteType, fields, tags = Array.Empty<string>(), options = new { allowDuplicate = true } },
        });
    }

    /// <summary>Prefers the note type the deck already uses, then SalaV2's, then any other that fits.</summary>
    private async Task<string> FindOrCreateNoteTypeAsync(string deck)
    {
        var names = await InvokeAsync<string[]>("modelNames");
        var types = await InvokeAsync<JsonElement[]>("findModelsByName", new { modelNames = names });
        var usable = types
            .Where(t => t.GetProperty("type").GetInt32() == 1) // 1 = cloze; other types can have the same fields.
            .Where(t => RequiredFields.All(t.GetProperty("flds").EnumerateArray().Select(f => f.GetProperty("name").GetString()).Contains))
            .Select(t => t.GetProperty("name").GetString()!)
            .OrderByDescending(n => n == NoteTypeName).ToList();
        if (usable.Count == 1) return usable[0];
        foreach (var name in usable)
            if ((await FindNotesAsync($"\"deck:{EscapeQuery(deck)}\" \"note:{EscapeQuery(name)}\"")).Length > 0) return name;
        if (usable.Count > 0) return usable[0];

        var newName = NoteTypeName;
        while (names.Contains(newName, StringComparer.OrdinalIgnoreCase)) newName += "+";
        await InvokeAsync<JsonElement>("createModel", new
        {
            modelName = newName,
            inOrderFields = Fields,
            css = ReadResource("style.css"),
            isCloze = true,
            cardTemplates = new[] { new { Name = "Saladict Cloze", Front = ReadResource("front.html"), Back = ReadResource("back.html") } },
        });
        return newName;
    }

    private Task<long[]> FindNotesAsync(string query) => InvokeAsync<long[]>("findNotes", new { query });

    private async Task<T> InvokeAsync<T>(string action, object? parameters = null)
    {
        JsonElement reply;
        try
        {
            // PostAsJsonAsync would send the body in chunks, which AnkiConnect rejects.
            using var body = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(
                new { action, version = 6, @params = parameters ?? new { } }));
            body.Headers.ContentType = new("application/json");
            using var response = await http.PostAsync(address ?? DefaultAddress, body);
            response.EnsureSuccessStatusCode();
            reply = await response.Content.ReadFromJsonAsync<JsonElement>();
        }
        catch (HttpRequestException e) when (e.StatusCode is null) { throw new AnkiUnreachableException(e); }
        catch (TaskCanceledException e)
        {
            throw new AnkiException("Anki didn't answer in time. If it shows a dialog, close it and try again.", e);
        }
        catch (Exception e) when (e is HttpRequestException or JsonException)
        {
            throw new AnkiException("Another program answered instead of Anki.", e);
        }

        if (reply.ValueKind != JsonValueKind.Object || !reply.TryGetProperty("result", out var result))
            throw new AnkiException("Another program answered instead of Anki.");
        if (reply.TryGetProperty("error", out var error) && error.ValueKind == JsonValueKind.String)
        {
            var message = error.GetString()!;
            throw new AnkiException(message.Contains("collection is not available")
                ? "No profile is open in Anki. Open your profile there first."
                : "Anki said: " + message);
        }
        return result.Deserialize<T>()!;
    }

    internal static string GetFileName(string word, Picture picture)
    {
        var stem = UnsafeNamePattern().Replace(word.Trim(), "_").Trim('_');
        if (stem.Length == 0) stem = "picture";
        if (stem.Length > 60) stem = stem[..60];
        return $"{stem}-{Convert.ToHexStringLower(SHA1.HashData(picture.Data))[..10]}.{picture.Extension}";
    }

    private static string EscapeQuery(string text) => QuerySpecialPattern().Replace(text.Trim(), @"\$0");

    private static string EscapeHtml(string text) => text.Trim()
        .Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;")
        .Replace("\r\n", "<br>").Replace("\r", "<br>").Replace("\n", "<br>");

    private static string ReadResource(string name)
    {
        using var reader = new StreamReader(typeof(AnkiClient).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd();
    }

    [GeneratedRegex(@"\{\{c[1-9]\d{0,2}::.+?\}\}")] private static partial Regex ClozePattern();
    [GeneratedRegex(@"[^\p{L}\p{N}_-]+")] private static partial Regex UnsafeNamePattern();
    [GeneratedRegex("""[\\"*_:]""")] private static partial Regex QuerySpecialPattern();
}
