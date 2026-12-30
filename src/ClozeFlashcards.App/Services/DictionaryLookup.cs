using ClozeFlashcards.Core;

namespace ClozeFlashcards.App.Services;

/// <param name="Codes">Grammar codes of this meaning, such as "[ C ]".</param>
public sealed record Definition(string PartOfSpeech, string Level, string Text, string[] Codes)
{
    /// <summary>For example "noun · B1 · [nu]"; the CEFR level is often missing.</summary>
    public string Label => string.Join(" · ", new[] { PartOfSpeech, Level, WordGrammar.Usage(PartOfSpeech, Codes) }.Where(s => s.Length > 0));
}

/// <param name="Headword">Empty when the dictionary has no entry; <paramref name="Suggestions"/> then lists similar ones.</param>
public sealed record CambridgeEntry(string Headword, string[] Forms, string[] Examples, Definition[] Definitions, WordSection[] Sections, string[] Suggestions);

/// <param name="Suggestion">What Google thinks was meant, or empty.</param>
public sealed record TranslationResult(string Text, string Suggestion);

public sealed record PictureResult(string Thumbnail, string? Original, string Title);

/// <summary>Knows the addresses and page structure of the three websites. If a site changes its layout, fix it here.</summary>
public sealed class DictionaryLookup(SiteBrowser cambridge, SiteBrowser translate, SiteBrowser images)
{
    // The search address redirects to the entry, or to a "did you mean" page, which has no examples.
    private const string CambridgeScript = """
        (() => {
          const text = e => e.textContent.replace(/\s+/g, ' ').trim();
          const all = s => [...new Set([...document.querySelectorAll(s)].map(text).filter(t => t))];
          const entry = document.querySelector('.entry-body, .di-body, .pr.dictionary');
          // Anything else without an entry is still loading, or is the site's browser check.
          if (!entry && !location.pathname.startsWith('/spellcheck/')) return null;
          const suggestions = entry ? [] : all('a[href*="/direct/?q="]');
          if (!entry && !suggestions.length && document.readyState !== 'complete') return null;
          // The page repeats the word in several dictionaries (British, American, Business); the first is enough.
          const dictionary = document.querySelector('.pr.dictionary') ?? document;
          const definitions = [...dictionary.querySelectorAll('.def-block')].map(block => {
            const find = (root, s) => { const e = root?.querySelector(s); return e ? text(e) : ''; };
            // A code beside the word itself applies to all its meanings, but not to phrases listed under it.
            const own = [...block.querySelectorAll('.gram')].filter(e => !e.closest('.examp'));
            const shared = block.closest('.phrase-block') ? [] : [...block.closest('.entry-body__el')?.querySelectorAll('.pos-header .gram') ?? []];
            return {
              codes: (own.length ? own : shared).map(text),
              partOfSpeech: find(block.closest('.entry-body__el') ?? dictionary, '.pos'),
              level: find(block, '.epp-xref'),
              text: find(block, '.def').replace(/\s*:$/, ''),
            };
          }).filter(d => d.text);
          const sections = [...dictionary.querySelectorAll('.entry-body__el')].map(section => {
            const find = s => section.querySelector(s);
            const outside = (e, s) => !e.closest(s);
            // Irregular forms can have a pronunciation of their own.
            const us = [...section.querySelectorAll('.us.dpron-i .pron')].find(e => outside(e, '.irreg-infls, .runon'));
            const sets = [...section.querySelectorAll('.irreg-infls')].filter(e => outside(e, '.phrase-block, .runon')).map(set => ({
              forms: [...set.querySelectorAll('.inf-group')].map(group => {
                const copy = group.cloneNode(true);
                // The past tense of "read" is only different in sound.
                copy.querySelectorAll('.dpron-i').forEach(e => {
                  const sound = e.matches('.us') && e.querySelector('.pron');
                  sound ? e.replaceWith(' ' + text(sound)) : e.remove();
                });
                const label = [...copy.querySelectorAll('.lab')].find(e => /past|present|plural/.test(e.textContent));
                label?.remove();
                return { label: label ? text(label) : '', text: text(copy) };
              }),
              meaning: text(set.closest('.def-block, .dsense')?.querySelector('.def') ?? document.createElement('i')).replace(/\s*:$/, ''),
            }));
            return {
              partOfSpeech: find('.pos') ? text(find('.pos')) : '',
              headword: find('.headword, .dhw') ? text(find('.headword, .dhw')) : '',
              pronunciation: (us && text(us).match(/\/.+\//)?.[0]) ?? '',
              inflections: sets,
              codes: [...section.querySelectorAll('.gram')].filter(e => outside(e, '.examp, .phrase-block, .runon')).map(text),
            };
          });
          return {
            definitions,
            sections,
            suggestions,
            headword: all('.di-title, .dhw')[0] ?? '',
            forms: all('.irreg-infls .inf, .inf-group .inf'),
            examples: all('.examp .eg, .eg.dexamp'),
          };
        })()
        """;

    private const string TranslateScript = """
        (() => {
          const box = document.querySelector('.HwtZe');
          const text = box && [...box.querySelectorAll('.ryNqvb')].map(e => e.textContent).join('').trim();
          if (!text || text.endsWith('...')) return null;
          // "Did you mean" can appear just after the translation.
          window.clozeFirstSeen ??= Date.now();
          const suggestion = document.querySelector('.VhOj3e .mvqA2c')?.textContent.trim() ?? '';
          return suggestion || Date.now() - window.clozeFirstSeen > 400 ? { text, suggestion } : null;
        })()
        """;

    // Full-size addresses are only in the page's inline data: "docid",["thumbnail",h,w],["original",h,w]
    private const string ImagesScript = """
        (() => {
          const tiles = [...document.querySelectorAll('[data-lpage][data-docid]')];
          if (tiles.length < 8 && document.readyState !== 'complete') return null;
          const data = {};
          const pattern = /"([\w-]{10,20})",\["(https:[^"]+)",\d+,\d+\],\["(https?:[^"]+)",\d+,\d+\]/g;
          const decode = s => JSON.parse('"' + s + '"');
          for (const script of document.scripts)
            for (const m of script.textContent.matchAll(pattern)) data[m[1]] ??= [decode(m[2]), decode(m[3])];
          const seen = new Set();
          const results = [];
          for (const tile of tiles) {
            const id = tile.dataset.docid;
            if (seen.has(id)) continue;
            seen.add(id);
            const img = tile.querySelector('img');
            const src = img && /^(https:|data:image\/(jpeg|png|webp))/.test(img.src) ? img.src : null;
            const thumbnail = data[id]?.[0] ?? src;
            if (thumbnail) results.push({ thumbnail, original: data[id]?.[1] ?? null, title: img?.alt ?? '' });
            if (results.length === 24) break;
          }
          return results;
        })()
        """;

    public Task<CambridgeEntry?> GetExamplesAsync(string word, CancellationToken cancel) => cambridge.ReadAsync<CambridgeEntry>(
        "https://dictionary.cambridge.org/search/direct/?datasetsearch=english&q=" + Uri.EscapeDataString(word), CambridgeScript, cancel);

    public Task<TranslationResult?> TranslateAsync(string word, CancellationToken cancel) => translate.ReadAsync<TranslationResult>(
        "https://translate.google.com/?sl=en&tl=zh-TW&op=translate&text=" + Uri.EscapeDataString(word), TranslateScript, cancel);

    public Task<TranslationResult?> TranslateToEnglishAsync(string chinese, CancellationToken cancel) => translate.ReadAsync<TranslationResult>(
        "https://translate.google.com/?sl=zh-CN&tl=en&op=translate&text=" + Uri.EscapeDataString(chinese), TranslateScript, cancel);

    public Task<PictureResult[]?> FindPicturesAsync(string query, CancellationToken cancel) => images.ReadAsync<PictureResult[]>(
        "https://www.google.com/search?udm=2&hl=en&safe=active&q=" + Uri.EscapeDataString(query), ImagesScript, cancel);
}
