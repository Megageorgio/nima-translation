AM I NIMA - FAN TRANSLATIONS (NimaTranslation mod)
==================================================

Unofficial translations of "Am I Nima" (Steam). The mod adds these languages:

  Русский               (ru-RU)
  Français              (fr-FR)
  Deutsch               (de-DE)
  Español               (es-ES)
  Português (Brasil)    (pt-BR)
  日本語                 (ja-JP)
  简体中文               (zh-CN)
  한국어                 (ko-KR)

Story, choices, dialogue log, menus, settings, saves, hints and word search are
translated, including the diary pages. The game files are not changed and
English stays available. The mod runs on BepInEx 5.

Spotted a bad line? Let us know (see PROBLEMS at the end of this file).


INSTALL - SETUP PROGRAM
-----------------------
Download NimaTranslation-Setup-<version>.exe from the releases page, run it and click
Next: it finds the game in Steam; on the Components page you can untick the
languages you do not need. Uninstall via Windows "Apps & features"
(Am I Nima — NimaTranslation).


INSTALL - SCRIPT FROM THE ARCHIVE
---------------------------------
1. Close the game.
2. Extract NimaTranslation-<version>.zip anywhere (for example to the desktop).
3. Run install.cmd (double-click). It finds the game in your Steam libraries
   or asks for the game folder (the one with "Am I Nima.exe").
   An existing BepInEx (other mods) is kept; only the plugin is added.
4. Start the game from Steam. The first start with BepInEx takes a bit longer.

If Windows warns about a file from the Internet, click "More info" -> "Run anyway".
The installer is a plain text script (install.cmd + install.ps1).


INSTALL (manual)
----------------
1. Close the game.
2. Open the game folder: Steam -> Library -> Am I Nima -> right-click ->
   Manage -> Browse local files.
3. Copy from the archive: winhttp.dll, doorstop_config.ini, .doorstop_version,
   changelog.txt and the BepInEx folder. If you already have BepInEx 5, copying
   BepInEx\plugins\NimaTranslation is enough.


CHOOSING THE LANGUAGE
---------------------
Settings -> Display -> "Language" drop-down (on the title screen and in the
pause menu). The language switches at once and is remembered. Choose English
to go back.

You only need some of the languages? Delete the other folders in
BepInEx\plugins\NimaTranslation\languages\ - the rest keep working. A single
language can be added later by copying its folder there.

After a game update, new or changed lines that the translation does not have
yet are shown in English; everything else stays translated.


UNINSTALL
---------
Run uninstall.cmd from the extracted archive. It removes the plugin, and
BepInEx only if this installer put it there and there are no other mods.
Manually: delete BepInEx\plugins\NimaTranslation in the game folder. Saves are not
affected; without the mod the game is simply in English.


PROBLEMS
--------
Send a description (what you did, a screenshot) and these files from the game
folder:
  BepInEx\LogOutput.log
  BepInEx\NimaTranslation-untranslated.log  (English texts that were not translated)
  BepInEx\NimaTranslation-overflow.log      (texts that did not fit)


Fonts: Montserrat, Pangolin, Playfair Display, Neucha, Noto Sans JP/SC/KR -
SIL Open Font License 1.1 (license files are next to the fonts).
