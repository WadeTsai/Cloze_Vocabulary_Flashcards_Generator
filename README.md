<img src="src/ClozeFlashcards.App/Assets/logo.svg" width="96" alt="Cloze Flashcards logo">

# Cloze Flashcards

A Windows 11 app (WinUI 3, .NET 10) for English learners. Type a word or phrase and it becomes an Anki cloze card.

1. With Anki running, choose one of your decks or create an empty one. If Anki isn't running, the app says so and can start it.
   To look words up without Anki, choose **Skip, just look up words**.
2. Type a word. If you type Chinese, it is translated to English first (Google Translate) and the English word is looked up. The app fills in **Date**, **Text**, **Translation** (Google Translate, Traditional Chinese),
   **Context** (example sentences from dictionary.cambridge.org) and **ContextCloze**. Everything can be edited.
   The English definition is shown too, for reading only; it isn't saved in the note.
   The speaker button pronounces the word with Google Translate's voice.
   It also shows the US phonetic symbols, a verb's past tense [PT] and past participle [PP], whether a verb is intransitive [Vi], transitive [Vt] or both, and whether a noun is countable [nc], uncountable [nu] or both,
   for the word and for each meaning.
   The arrows beside the search box (Alt+Left, Alt+Right) go back and forward through the words you have looked up, like in a browser.
   Ctrl+L jumps to the search box and selects its text, ready for the next word.
   If a word isn't found because of a typing mistake, the nearest word is shown instead.
3. Pick pictures from the Google Images results beside the word (optional). They go into the **Note** field.
   **Add to deck** adds the card to Anki straight away, then lists the words you have looked up since opening the app.

## Download

Get `ClozeFlashcards.exe` from the [latest release](https://github.com/WadeTsai/Cloze_Vocabulary_Flashcards_Generator/releases/latest)
and run it; there is nothing to install. It needs 64-bit (x64) Windows 11. The exe isn't code-signed, so Windows SmartScreen may warn
the first time: choose **More info > Run anyway**.

## Requirements

- [Anki](https://apps.ankiweb.net), running, with the **AnkiConnect** add-on: Tools > Add-ons > Get Add-ons, code `2055492159`.
- If you changed AnkiConnect's port, set the `ANKICONNECT_URL` environment variable, for example `http://127.0.0.1:8766`.

## Build and run

Needs the .NET 10 SDK; Visual Studio is not required.

```powershell
dotnet run --project src/ClozeFlashcards.App
dotnet test tests/ClozeFlashcards.Core.Tests
dotnet publish src/ClozeFlashcards.App -o publish   # one exe
```

To release, set `<Version>` in `ClozeFlashcards.App.csproj` and push a matching tag such as `v1.0.0`; GitHub Actions builds the exe
and publishes it. `python tools/make_logo.py` redraws the logo and icon.

## Good to know

- Cards use the note type the deck already uses, if it is a cloze type with the needed fields; otherwise "SalaV2 Word", which is
  created if it is missing.
- The three websites are read through built-in browser views. If one shows a CAPTCHA or consent page, the app
  shows it to you to complete. Their page structure can change; the selectors are all in `Services/DictionaryLookup.cs`.
- Pictures from Google Images may be copyrighted. Check before sharing a deck.
