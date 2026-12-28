using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace ClozeFlashcards.Core.Tests;

public sealed class AnkiClientTests
{
    private static readonly VocabularyNote Stiff = new("stiff", "僵硬的", "Bones get stiff & sore.", "Bones get {{c1::stiff}} & sore.");
    private const string AllFields = "Date Text Translation Context ContextCloze Note";

    /// <summary>Stands in for AnkiConnect and records the requests.</summary>
    private sealed class FakeAnki(params (string Name, int Type, string Fields)[] noteTypes) : HttpMessageHandler
    {
        public List<(string Action, JsonElement Params)> Calls { get; } = [];
        public Func<string, string> FindNotes { get; set; } = _ => "[]";
        public string? Failure { get; set; }

        public AnkiClient Client => new(new HttpClient(this));
        public JsonElement Params(string action) => Calls.Single(c => c.Action == action).Params;
        public JsonElement NoteFields => Params("addNote").GetProperty("note").GetProperty("fields");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            // AnkiConnect rejects chunked requests. A JsonContent body has no length, so it would be sent that way.
            Assert.IsNotType<System.Net.Http.Json.JsonContent>(request.Content);
            var body = JsonSerializer.Deserialize<JsonElement>(await request.Content!.ReadAsStringAsync(cancel));
            var (action, parameters) = (body.GetProperty("action").GetString()!, body.GetProperty("params"));
            Calls.Add((action, parameters));
            var result = action switch
            {
                "deckNamesAndIds" => """{"Words": 5, "Default": 1}""",
                "getDeckStats" => """{"5": {"deck_id": 5, "name": "Words", "total_in_deck": 12}}""",
                "modelNames" => JsonSerializer.Serialize(noteTypes.Select(t => t.Name)),
                "findModelsByName" => JsonSerializer.Serialize(noteTypes.Select(t =>
                    new { name = t.Name, type = t.Type, flds = t.Fields.Split(' ').Select(f => new { name = f }) })),
                "findNotes" => FindNotes(parameters.GetProperty("query").GetString()!),
                "storeMediaFile" => JsonSerializer.Serialize(parameters.GetProperty("filename").GetString()),
                "addNote" => "42",
                _ => "{}",
            };
            var error = Failure is null ? "null" : JsonSerializer.Serialize(Failure);
            return new(HttpStatusCode.OK) { Content = new StringContent($$"""{"result": {{(Failure is null ? result : "null")}}, "error": {{error}}}""", Encoding.UTF8, "text/json") };
        }
    }

    private sealed class NoAnki(Exception e) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage r, CancellationToken c) => throw e;
    }

    [Fact]
    public async Task Lists_decks_with_card_counts() =>
        Assert.Equal([new("Default", 0), new("Words", 12)], await new FakeAnki().Client.GetDecksAsync());

    [Fact]
    public async Task Adds_an_escaped_note_with_its_pictures()
    {
        var anki = new FakeAnki(("SalaV2 Word", 1, AllFields));
        Assert.Equal(42, await anki.Client.AddNoteAsync("Words", Stiff, [new("jpg", [1, 2, 3])]));
        Assert.Equal("Bones get {{c1::stiff}} &amp; sore.", anki.NoteFields.GetProperty("ContextCloze").GetString());
        Assert.Equal("僵硬的", anki.NoteFields.GetProperty("Translation").GetString());
        var file = anki.Params("storeMediaFile").GetProperty("filename").GetString();
        Assert.Equal("AQID", anki.Params("storeMediaFile").GetProperty("data").GetString());
        Assert.StartsWith($"<img src=\"{file}\"", anki.NoteFields.GetProperty("Note").GetString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("No blank here.")]
    [InlineData("{{c0::bad}}")]
    public async Task A_note_without_a_cloze_asks_for_the_word(string cloze)
    {
        var anki = new FakeAnki(("SalaV2 Word", 1, AllFields));
        await anki.Client.AddNoteAsync("Words", Stiff with { ContextCloze = cloze });
        Assert.Equal("{{c1::stiff}}", anki.NoteFields.GetProperty("ContextCloze").GetString());
    }

    [Theory]
    [InlineData("nothing", "SalaV2 Word")]
    [InlineData("Other Cloze", "Other Cloze")]
    public async Task Uses_the_note_type_the_deck_already_uses(string usedInDeck, string expected)
    {
        var anki = new FakeAnki(("Lookalike", 0, AllFields), ("Other Cloze", 1, AllFields), ("SalaV2 Word", 1, AllFields))
        {
            FindNotes = q => q.Contains($"note:{usedInDeck}") ? "[7]" : "[]",
        };
        await anki.Client.AddNoteAsync("Words", Stiff);
        Assert.Equal(expected, anki.Params("addNote").GetProperty("note").GetProperty("modelName").GetString());
    }

    [Fact]
    public async Task Creates_the_note_type_when_missing_without_replacing_a_namesake()
    {
        var anki = new FakeAnki(("SalaV2 Word", 0, AllFields));
        await anki.Client.AddNoteAsync("Words", Stiff);
        var created = anki.Params("createModel");
        Assert.Equal("SalaV2 Word+", created.GetProperty("modelName").GetString());
        Assert.Contains("{{cloze:ContextCloze}}", created.GetProperty("cardTemplates")[0].GetProperty("Front").GetString());
    }

    [Fact]
    public async Task Escapes_searches()
    {
        var anki = new FakeAnki { FindNotes = q => q == """ "deck:My\_Deck\:\:A" "Text:a\*b" """.Trim() ? "[1]" : "[]" };
        Assert.True(await anki.Client.ContainsTextAsync("My_Deck::A", "a*b"));
    }

    [Fact]
    public async Task Tells_apart_the_ways_Anki_can_fail()
    {
        await Assert.ThrowsAsync<AnkiUnreachableException>(new AnkiClient(new(new NoAnki(new HttpRequestException("refused")))).GetDecksAsync);
        Assert.Contains("in time", (await Assert.ThrowsAsync<AnkiException>(new AnkiClient(new(new NoAnki(new TaskCanceledException()))).GetDecksAsync)).Message);
        Assert.Contains("profile", (await Assert.ThrowsAsync<AnkiException>(new FakeAnki { Failure = "collection is not available" }.Client.GetDecksAsync)).Message);
    }
}
