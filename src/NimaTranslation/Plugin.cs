using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.SceneManagement;

namespace NimaTranslation
{
    [BepInPlugin(Guid, "NimaTranslation", Version)]
    public class Plugin : BaseUnityPlugin
    {
        public const string Guid = "aminima.nimatranslation";
        public const string Version = BuildInfo.Version;
        public const string PrefKey = "NimaTranslation.locale";

        internal static ManualLogSource Log;
        internal static Plugin Instance;
        internal static readonly Dictionary<string, LanguagePack> Packs = new Dictionary<string, LanguagePack>(StringComparer.OrdinalIgnoreCase);
        internal static ConfigEntry<bool> ShowJapanese, AutoShrink, OverflowLog;
        internal static ConfigEntry<float> MinScale, PassInterval;
        internal static ConfigEntry<KeyboardShortcut> ReloadKey;
        internal static ConfigEntry<bool> DevCommandFile, UntranslatedLog;
        internal static LanguagePack CurrentPack;
        internal static string LanguagesDir;
        internal static bool NeedRefresh;
        internal static LanguagePack StartupPack { get; private set; }
        internal static bool StartupCovered => StartupPack != null;

        private Runner _runner;

        private void Awake()
        {
            Instance = this;
            Log = Logger;
            ShowJapanese = Config.Bind("General", "ShowJapanese", false, "Show the game's (unannounced) Japanese locale in the language list.");
            AutoShrink = Config.Bind("Overflow", "AutoShrink", true, "Added languages only: shrink TMP texts that do not fit their rect (auto-size, max = original size).");
            MinScale = Config.Bind("Overflow", "MinScale", 0f, "Minimum font scale for AutoShrink (0 = use autoShrinkMinScale from language.json, default 0.8).");
            OverflowLog = Config.Bind("Overflow", "OverflowLog", true, "Write shrunk / still overflowing texts to BepInEx/NimaTranslation-overflow.log.");
            PassInterval = Config.Bind("Overflow", "PassInterval", 0.75f, "Seconds between diagnostic/overflow passes.");
            ReloadKey = Config.Bind("General", "ReloadKey", new KeyboardShortcut(KeyCode.F9), "Reload language files without restarting the game.");

            UntranslatedLog = Config.Bind("Overflow", "UntranslatedLog", true, "Added languages only: list visible English texts that are not localized by the game (candidates for strings.json static) in BepInEx/NimaTranslation-untranslated.log.");
            DevCommandFile = Config.Bind("Debug", "CommandFile", false, "Testing only: execute commands from BepInEx/NimaTranslation-cmd.txt (see README).");
            LanguagesDir = Path.Combine(Path.GetDirectoryName(Info.Location) ?? Paths.PluginPath, "languages");
            LoadPacks();
            if (Packs.TryGetValue(SavedCode(), out var saved)) StartupPack = saved;

            try
            {
                var h = new Harmony(Guid);
                h.PatchAll(typeof(Patches));
                Patches.PatchInternal(h);
                InkPatches.Apply(h);
                DisplayPatches.Apply(h);
                DiaryAssets.Initialize(h);
                if (DevCommandFile.Value) DevCommands.InstallDiagnostics(h);
                if (StartupPack != null) Fonts.Apply(StartupPack);
                else Fonts.AddNameFonts(null);
                Log.LogInfo("Harmony patches applied: " + h.GetPatchedMethods().Count());
            }
            catch (Exception e)
            {
                Log.LogError("Harmony patching failed: " + e);
            }

            var go = new GameObject("NimaTranslation");
            go.hideFlags = HideFlags.HideAndDontSave;
            DontDestroyOnLoad(go);
            _runner = go.AddComponent<Runner>();
        }

        internal static void LoadPacks()
        {
            Packs.Clear();
            try
            {
                if (!Directory.Exists(LanguagesDir))
                {
                    Log.LogWarning("No languages folder: " + LanguagesDir);
                    return;
                }
                foreach (var dir in Directory.GetDirectories(LanguagesDir))
                {
                    try
                    {
                        var pack = LanguagePack.Load(dir, w => Log.LogWarning("[" + Path.GetFileName(dir) + "] " + w));
                        if (pack.Code == "en" || pack.Code == "ja")
                        {
                            Log.LogWarning("Skipping " + dir + ": built-in locale code " + pack.Code);
                            continue;
                        }
                        Packs[pack.Code] = pack;
                        Log.LogInfo(string.Format("Language pack {0} '{1}': {2} strings, {3} static, {4} search terms, {5} fonts, {6} ink_text, {7} formats",
                            pack.Code, pack.Name, pack.TotalStrings, pack.Static.Count, pack.SearchTerms.Count, pack.Fonts.Count, pack.InkText.Count, pack.Formats.Count));
                    }
                    catch (Exception e)
                    {
                        Log.LogError("Cannot load language " + dir + ": " + e.Message);
                    }
                }
            }
            catch (Exception e)
            {
                Log.LogError("LoadPacks: " + e);
            }
        }

        /// <summary>Replacement for LanguageAutoLoad.AutoLoadLocale (stable by locale code, not list index).</summary>
        internal static IEnumerator AutoLoadLocale()
        {
            yield return LocalizationSettings.InitializationOperation;
            Loc.EnsureLocales();
            yield return Loc.CacheEnglish();
            var locales = LocalizationSettings.AvailableLocales.Locales;
            if (locales.Count == 0)
            {
                Debug.LogError("No available locales found.");
                yield break;
            }
            Locale target = null;
            var code = SavedCode();
            if (!string.IsNullOrEmpty(code))
                target = locales.FirstOrDefault(l => l != null && l.Identifier.Code == code);
            if (target == null)
            {
                // the game's own setting: index into the original (unmodded) list en, ja
                var idx = PlayerPrefs.GetInt("language", -1);
                var original = new[] { "en", "ja" };
                if (idx >= 0 && idx < original.Length)
                    target = locales.FirstOrDefault(l => l != null && l.Identifier.Code == original[idx]);
            }
            if (target == null) target = locales[0];
            Log.LogInfo("Startup locale: " + target.Identifier.Code + " (saved '" + code + "')");
            if (LocalizationSettings.SelectedLocale != target)
                LocalizationSettings.SelectedLocale = target;
            yield return LocalizationSettings.InitializationOperation;
            Instance._runner.OnSelectedLocaleChanged(target);
            RefreshOurLocale(target);
        }

        /// <summary>Saved locale code; an old short code ("ru") is mapped to the pack that replaced it ("ru-RU").</summary>
        internal static string SavedCode()
        {
            var code = PlayerPrefs.GetString(PrefKey, "");
            if (string.IsNullOrEmpty(code) || Packs.ContainsKey(code)) return code;
            var match = Packs.Keys.FirstOrDefault(k => k.StartsWith(code + "-", StringComparison.OrdinalIgnoreCase));
            if (match == null) return code;
            PlayerPrefs.SetString(PrefKey, match);
            PlayerPrefs.Save();
            return match;
        }

        /// <summary>Keeps PlayerPrefs "language" valid for the unmodded game (en=0, ja=1).</summary>
        internal static void SaveLocale(Locale locale)
        {
            if (locale == null) return;
            PlayerPrefs.SetString(PrefKey, locale.Identifier.Code);
            var code = locale.Identifier.Code;
            PlayerPrefs.SetInt("language", code.StartsWith("ja", StringComparison.OrdinalIgnoreCase) ? 1 : 0);
            PlayerPrefs.Save();
        }

        internal void Reload()
        {
            Log.LogInfo("Reloading language files...");
            LoadPacks();
            SearchTerms.Install(true);
            Fonts.Detach();
            TextFixer.RestoreAll();
            var cur = LocalizationSettings.SelectedLocale;
            Loc.ResetTables();
            RefreshOurLocale(cur);
            InkPatches.Relocalize(CurrentPack);
            DisplayPatches.RelocalizeConcepts();
            DiaryAssets.OnLocaleChanged(cur);
            Log.LogInfo("Reload done");
        }

        /// <summary>Rebuilds our tables for the current locale and makes every LocalizeStringEvent re-fetch.
        /// Does NOT toggle SelectedLocale: two switches in one frame leave the package's
        /// InitializationOperation pending and SelectedLocaleChanged stops firing.</summary>
        internal static void RefreshOurLocale(Locale cur)
        {
            var pack = Loc.IsOurLocale(cur) ? Loc.PackFor(cur) : null;
            if (pack == null) return;
            CurrentPack = pack;
            Loc.EnsureTables(cur);
            Fonts.Apply(pack);
            var n = 0;
            foreach (var e in Resources.FindObjectsOfTypeAll<UnityEngine.Localization.Components.LocalizeStringEvent>())
            {
                try { if (e != null) { e.RefreshString(); n++; } }
                catch (Exception ex) { Log.LogDebug("RefreshString: " + ex.Message); }
            }
            TextFixer.ApplySceneTexts(pack);
            Log.LogInfo("Refreshed " + n + " localized texts for " + cur.Identifier.Code);
        }

        internal class Runner : MonoBehaviour
        {
            private bool _subscribed;
            private float _next, _startupDeadline;
            private int _repaintFrames;

            private void OnGUI()
            {
                if (!StartupCovered || Event.current.type != EventType.Repaint) return;
                GUI.depth = -32768;
                GUI.DrawTexture(new Rect(0, 0, Screen.width, Screen.height), Texture2D.blackTexture);
            }

            private IEnumerator Start()
            {
                SceneManager.sceneLoaded += (s, m) => { _next = 0f; };
                if (!_subscribed)
                {
                    LocalizationSettings.SelectedLocaleChanged += OnSelectedLocaleChanged;
                    _subscribed = true;
                }
                _startupDeadline = Time.realtimeSinceStartup + 15f;
                if (DevCommandFile.Value) StartCoroutine(DevCommands.WatchFrames());
                yield return AutoLoadLocale();
                // Flush the initial localized callbacks and rebuild the title behind the curtain.
                if (StartupCovered)
                {
                    Canvas.ForceUpdateCanvases();
                    yield return new WaitForEndOfFrame();
                    yield return null;
                    StartupPack = null;
                    Log.LogInfo("First uncovered frame: " + Time.frameCount + " locale=" + LocalizationSettings.SelectedLocale?.Identifier.Code);
                }
            }

            internal void OnSelectedLocaleChanged(Locale locale)
            {
                try
                {
                    if (StartupCovered && Loc.PackFor(locale) != StartupPack) return;
                    Loc.OnLocaleChanged(locale);
                    SearchTerms.Install(true);
                    SearchTerms.CheckFormatter(locale);
                    var pack = Loc.IsOurLocale(locale) ? Loc.PackFor(locale) : null;
                    if (pack != CurrentPack)
                    {
                        // same clean slate as F9 (Reload): old fallbacks off, texts restored, tables rebuilt
                        Fonts.Detach();
                        if (CurrentPack != null) TextFixer.RestoreAll();
                        Loc.ResetTables();
                    }
                    CurrentPack = pack;
                    if (pack != null) Fonts.Apply(pack);
                    else Fonts.AddNameFonts(null); // English / Japanese: language names of the packs still need their fonts
                    InkPatches.SyncScene(pack);
                    InkPatches.Relocalize(pack);
                    DisplayPatches.RelocalizeConcepts();
                    DiaryAssets.OnLocaleChanged(locale);
                    if (pack != null) RefreshOurLocale(locale);
                    _repaintFrames = 4; // atlas may re-layout: rebuild meshes on the next frames
                    _next = 0f;
                    Log.LogInfo("Locale changed: " + (locale != null ? locale.Identifier.Code : "null") + (pack != null ? " (NimaTranslation)" : ""));
                }
                catch (Exception e)
                {
                    Log.LogError("OnSelectedLocaleChanged: " + e);
                }
            }

            // after the Animators: menu fish (head/tail) follow the translated label width
            private void LateUpdate()
            {
                try { MenuFish.LateTick(); }
                catch (Exception e) { Log.LogError("MenuFish: " + e); }
            }

            private void Update()
            {
                try
                {
                    if (ReloadKey.Value.IsDown()) Instance.Reload();
                }
                catch (Exception e) { Log.LogError("Reload: " + e); }
                if (_repaintFrames > 0)
                {
                    _repaintFrames--;
                    TextFixer.RepaintAll();
                }
                if (DevCommandFile.Value && !StartupCovered) { try { DevCommands.Tick(); } catch (Exception e) { Log.LogError("Dev: " + e); } }
                if (StartupCovered)
                {
                    if (Time.realtimeSinceStartup < _startupDeadline) return;
                    StartupPack = null;
                    Log.LogWarning("Localization startup timed out; releasing startup curtain");
                }

                if (NeedRefresh && Loc.EnStrings != null)
                {
                    NeedRefresh = false;
                    var cur = LocalizationSettings.SelectedLocale;
                    if (Loc.IsOurLocale(cur) && Loc.English != null)
                    {
                        Log.LogInfo("Refreshing " + cur.Identifier.Code + " now that English tables are cached");
                        Loc.ResetTables();
                        RefreshOurLocale(cur);
                    }
                }
                if (Time.unscaledTime < _next) return;
                _next = Time.unscaledTime + Mathf.Max(0.1f, PassInterval.Value);
                try
                {
                    if (CurrentPack != null ? Fonts.Apply(CurrentPack) : Fonts.AddNameFonts(null))
                    {
                        foreach (var t in Resources.FindObjectsOfTypeAll<TMPro.TMP_Text>())
                            if (t != null && t.isActiveAndEnabled) t.SetAllDirty();
                    }
                    SearchTerms.EnsureInstalled();
                    TextFixer.Pass(CurrentPack);
                }
                catch (Exception e) { Log.LogError("Pass: " + e); }
            }
        }
    }
}
