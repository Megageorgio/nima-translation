# How the plugin works

NimaTranslation is a BepInEx 5 plugin for "Am I Nima" (Unity 2022.3, Mono x64, Steam app 3224600). It adds new languages to the game and enables the game's hidden Language dropdown. Game files are not modified.

## Overview

- Packs. Every folder `BepInEx/plugins/NimaTranslation/languages/<code>/` with `language.json` and `strings.json` becomes a language. See [FORMAT.md](FORMAT.md).
- Locales. Each pack becomes a real Unity Localization `Locale` (`Locale.CreateLocale`), added to `LocalizationSettings.AvailableLocales` before `LanguageAutoLoad` and `LanguageLocaleSetting` read the list. Order: English, Japanese (only with `ShowJapanese = true`), then packs by `order` from language.json and then by code. The choice is stored by code in PlayerPrefs `NimaTranslation.locale`; the game's own `language` pref stays 0/1, so the game without the mod still starts in English.
- String tables (`Ink`, `Keywords`, `UI`). The plugin builds a `StringTable` from the English table plus `strings.json` (by Shared Data `m_Key`; missing keys keep English) and registers it in `LocalizedDatabase.TableOperations` from a Harmony prefix on `InitializationOperation.PreloadTables`, before `SelectedLocaleChanged` fires.
- Story. The game sets `BasicInkExample.DoIgnoreLocalizedText = true` and reads the story straight from English ink. For pack languages the plugin sets it to `false`, so lines come from the `Ink` table; for en/ja the original value is restored.
- Ink lines without `#id` (about 9,500 lines and 860 choices) are translated from `ink_text` in prefixes on `BasicInkExample.CreateContentView` / `CreateChoiceView`, before the typewriter. On a language change the current line and choices are redrawn (`InkPatches.Relocalize`).
- Fonts. The `Fonts` asset table keeps the English fonts; each TMP font gets a fallback created with `TMP_FontAsset.CreateFontAsset` from the pack's font files. Pack glyphs are preloaded into the atlas.
- Diary images. The day and night diary sprites are replaced from the pack's `images/` folder if the files exist; otherwise the originals are used (`DiaryAssets`).
- Static texts baked into scenes (save menu, endings, hints, settings tabs, tutorials) are replaced by exact match from `static`, also after trimming and removing tags (`<noparse></noparse>New Game`). English comes back when switching away.
- Word search. `search_terms` are added to `ConceptSearchTermsDataSO` under the pack code, English terms stay as a fallback, and the `ConceptSearchTermsManager` cache is refreshed. The locale gets a `Formatter`, so `DialogueManager.SetLanguage` works.
- Continue and dialogue log. Saves keep English: `lastText` and `ConversationLog` entries are translated when shown (`LogObject.UpdateView` / `OnEnable`). Choices are shown as `<b>[keyword]</b> text`, as in the game.
- Last save. A postfix on `LastSaveUIDisplay.OnEnable` builds the text from the `static` prefix and `formats` plural forms.
- Overflow. For pack languages, text that does not fit its RectTransform gets auto-size between the original size and original × `autoShrinkMinScale`; texts already using auto-size get their `fontSizeMin` lowered in two steps. `ContentSizeFitter`, input fields and Page/Linked/ScrollRect modes are left alone. Every shrink and remaining overflow is written to `BepInEx/NimaTranslation-overflow.log`.
- Untranslated text. Visible English texts are written to `BepInEx/NimaTranslation-untranslated.log`; Ink misses are marked `ink_text` with the key to add.
- Switching back to English. Localization releases the English `Fonts` table on leaving English and reloads it on return; that reload never finished while the same fonts were in use through the pack tables. A patch on `LocalizedAssetDatabase.ReleaseTableContents` keeps those tables loaded, so switching works both ways without a restart.
- Robustness. Errors are caught and logged to `BepInEx/LogOutput.log`. Unknown keys are ignored. Without pack files the game runs as without the mod.

## Config `BepInEx/config/aminima.nimatranslation.cfg`

| Section | Key | Default | Meaning |
|---|---|---|---|
| General | ShowJapanese | false | show the game's own Japanese locale |
| General | ReloadKey | F9 | reload the language files without restarting |
| Overflow | AutoShrink | true | shrink texts that do not fit |
| Overflow | MinScale | 0 | minimum scale; 0 = `autoShrinkMinScale` from language.json |
| Overflow | OverflowLog | true | write `NimaTranslation-overflow.log` |
| Overflow | UntranslatedLog | true | write `NimaTranslation-untranslated.log` |
| Overflow | PassInterval | 0.75 | seconds between passes over visible texts |
| Debug | CommandFile | false | testing only: run commands from `BepInEx/NimaTranslation-cmd.txt`, log to `NimaTranslation-dev.log` (see `src/NimaTranslation/DevCommands.cs`, `tools/cmd.ps1`) |

## Adding a language

1. Create `languages/<code>/` with a .NET culture code (`uk-UA`, `pl-PL`, `it-IT`…). `en` and `ja` are taken by the game.
2. Write `language.json` and `strings.json` ([FORMAT.md](FORMAT.md)). The easiest start is a copy of another pack: it has the full key set.
3. Fonts must be under the OFL or another free licence. Put them in `fonts/<family>/` with the licence file (`OFL*.txt`); the build copies the ones listed in `language.json`.
4. Optional: diary images in `images/`.
5. `python -X utf8 scripts/check-languages.py` and `python -X utf8 scripts/check-ink-vars.py` (thoughts and scrambled lines set through Ink variables, translated via `static`), then `build.cmd`. In the game press F9 after edits and check `NimaTranslation-overflow.log` and `NimaTranslation-untranslated.log`.

## Known limitations

- Texts the game builds at runtime are not translated unless they match a `static` entry: Text Speed options (Slow/Medium/…), "All" in the filter, screen resolutions and modes.
- The dialogue log shows text without tags, like the English original. Entries loaded from a save are matched by the cleaned text.
- `Keywords N/M translated` in the log can show N > M: Shared Data contains duplicate keys.
