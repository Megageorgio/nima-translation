# Language pack format

A language pack is a folder `BepInEx/plugins/NimaTranslation/languages/<code>/` (in this repository: `languages/<code>/`):

```
<code>/
  language.json     metadata, fonts
  strings.json      texts
  fonts/            font files referenced by language.json (+ their licences)
  images/           optional: DiaryPages.png, DiaryPages_Night.png
```

In the repository `fonts/` is not stored per language: `scripts/build.ps1` copies the files listed in `language.json` from the shared `fonts/<family>/` folder.

## language.json

```json
{
  "code": "ru-RU",
  "name": "Русский",
  "order": 10,
  "fallback": "en",
  "fonts": {
    "Nima": "fonts/Pangolin-Regular.ttf",
    "Ldfcomicsanshairline-5PmL": "fonts/Neucha.ttf",
    "DMSerifDisplay": "fonts/PlayfairDisplay-VF.ttf",
    "*": "fonts/Montserrat-Medium.ttf"
  },
  "fontProbe": "АБВабвЁёЪъЫыЭэЮюЯя",
  "script": "[\\u0400-\\u04FF]",
  "autoShrinkMinScale": 0.8,
  "autoShrinkMinScaleAuto": 0.75
}
```

| Field | Meaning |
|---|---|
| `code` | Unity Localization locale code, same as the folder name (`ru-RU`, `fr-FR`, `de-DE`, `es-ES`, `pt-BR`, `ja-JP`, `zh-CN`, `ko-KR`). `en` and `ja` are the game's own locales and are skipped, which is why the Japanese pack is `ja-JP`. |
| `name` | Language name in that language, shown in the Language dropdown. |
| `order` | Optional. Position in the Language dropdown after English: lower comes first, packs with the same value go by code. Default 100. |
| `fallback` | Always `en`. |
| `fonts` | Game font name → font file used as a fallback for glyphs the game font lacks. Matching is a case-insensitive substring match ignoring punctuation (`DMSerifDisplay-Italic` → `DMSerifDisplay`); the longest key wins. `*` is used for every other font and is also added to the global TMP fallback list. The game fonts stay primary, so Latin text looks as before. For CJK a single `*` entry is enough. |
| `fontProbe` | Characters a font must contain. Only game fonts that do not cover this string get the pack font attached. |
| `script` | Regex for the language's script. Used to detect untranslated text: on-screen text without any of these characters counts as English. `null` for Latin-script languages (then only exact English matches count). |
| `quotes` | Optional. Two characters, the opening and closing marks put around a quoted reply in the choice log. Default `«»`; `th-TH` uses `“”`. |
| `autoShrinkMinScale` | How much text that does not fit its RectTransform may be shrunk (0.8 = down to 80 %). |
| `autoShrinkMinScaleAuto` | Optional second step for texts where the game already uses auto-size: `fontSizeMin` goes to min × `autoShrinkMinScale`, then min × this value. Default 0.75. Original sizes come back when the language changes. |

## strings.json

```json
{
  "tables": {
    "Ink":      { "<Shared Data key>": "text" },
    "Keywords": { "<key>": "text" },
    "UI":       { "<key>": "text" }
  },
  "static":       { "<exact English TMP text in a scene>": "translation" },
  "ink_text":     { "<normalised English text>": "translation with markup" },
  "formats":      { "mins_ago": ["...", "...", "..."], "hours_ago": [], "days_ago": [] },
  "search_terms": { "<concept key, as in Keywords>": ["TERM1", "TERM2"] }
}
```

- `tables` keys are `m_Key` values from the game's Shared Data tables. A missing key shows the English text.
- TMP/Febucci markup must be kept as in the English text.
- `search_terms` are UPPERCASE (the game compares `searchTerm.Contains(input.ToUpperInvariant())`). English terms keep working as well.

### ink_text

Ink lines and choices without an `#id` tag. The `Ink` table does not cover them, so the game would show the English text. Optional; a missing entry shows English and is written to `NimaTranslation-untranslated.log`.

**Key** — the normalised English text (`InkText.Norm` in `src/NimaTranslation/InkText.cs`):

1. line: strip the speaker prefix `^[A-Z?][A-Za-z?]{0,15}:\s*` (`MOM: `, `YOU: `, `???: `); choice: strip everything up to and including the first `}` (`{brainspace Happy}`);
2. remove every `{...}`;
3. remove every `<...>` (TMP/Febucci tags);
4. collapse whitespace to single spaces and trim.

**Value** — the translated line body (without the speaker) with the same markup as the English original.

Behaviour:

- Text is replaced before the typewriter starts, so English never flashes. The speaker plate, voice prefix and leading space come from the game.
- Lookup order: `ink_text[key]` → the same without a speaker prefix → reverse lookup in the `Ink` table (lines with `#id` that arrive without the tag: `lastText` on Continue, the dialogue log of a save).
- Applies to lines, choice buttons, the dialogue log and `lastText`.
- Saves keep English text; it is translated when shown. Switching to English shows the original again.
- Misses are logged as `ink_text<TAB>line|choice|log<TAB><key>`, once per text.

### formats

Templates for "Last save: N mins/hours/days ago" (`LastSaveUIDisplay`). Keys `mins_ago`, `hours_ago`, `days_ago`; the value is an array of plural forms (or one string), `{0}` is the number.

- 3 forms — Slavic rules: `n % 10 == 1 && n % 100 != 11` → form 1; `n % 10` in 2–4 and `n % 100` not in 12–14 → form 2; otherwise form 3.
- 2 forms — singular/plural (`fr-*` and `pt-*` treat 0 and 1 as singular).
- 1 form — always used.

```json
"formats": {
  "mins_ago":  ["{0} минуту назад", "{0} минуты назад", "{0} минут назад"],
  "hours_ago": ["{0} час назад",    "{0} часа назад",   "{0} часов назад"],
  "days_ago":  ["{0} день назад",   "{0} дня назад",    "{0} дней назад"]
}
```

The prefix comes from `static`: the scene text key first (usually `"Last save: "`), then `"Last save: "`, then `"Last Save"` + `": "`. A tail that is not `N mins|hours|days ago` is looked up in `static` as a whole (for example `"No save file found."`). Without `formats` or the prefix the English text stays.

## images

Optional full-size replacements for the diary textures, used when the pack is selected:

| File | Size | Replaces |
|---|---|---|
| `images/DiaryPages.png` | 2048×1152 | day diary spread |
| `images/DiaryPages_Night.png` | 2048×1152 | night diary spread |

The PNG must have the same size and layout as the original texture (the visible page is the rectangle x 457–1496, y 155–902, top-down). Missing files keep the English art.
