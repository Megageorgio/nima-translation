using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace NimaTranslation
{
    /// <summary>
    /// Registers the extra locales in Unity Localization and serves their string/asset tables
    /// from the JSON language packs (missing key -> English).
    /// </summary>
    internal static class Loc
    {
        private static readonly PropertyInfo StringTableOpsProp =
            typeof(UnityEngine.Localization.Settings.LocalizedDatabase<StringTable, StringTableEntry>)
                .GetProperty("TableOperations", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly PropertyInfo AssetTableOpsProp =
            typeof(UnityEngine.Localization.Settings.LocalizedDatabase<AssetTable, AssetTableEntry>)
                .GetProperty("TableOperations", BindingFlags.Instance | BindingFlags.NonPublic);

        private static readonly MethodInfo StringFromGuidMethod =
            typeof(TableReference).GetMethod("StringFromGuid", BindingFlags.Static | BindingFlags.NonPublic);

        public static readonly Dictionary<string, Locale> OurLocales = new Dictionary<string, Locale>();
        private static bool _localesInjected;
        private static bool _busy;

        public static Locale English { get; private set; }

        public static LanguagePack PackFor(Locale locale)
        {
            if (locale == null) return null;
            return Plugin.Packs.TryGetValue(locale.Identifier.Code, out var p) ? p : null;
        }

        public static bool IsOurLocale(Locale locale) => PackFor(locale) != null && OurLocales.ContainsValue(locale);

        // ---------------------------------------------------------------- locales

        /// <summary>Adds our locales to AvailableLocales (and hides Japanese if configured).</summary>
        public static void EnsureLocales(bool force = false)
        {
            if (_busy) return;
            if (_localesInjected && !force) return;
            _busy = true;
            try
            {
                var provider = LocalizationSettings.AvailableLocales;
                if (provider == null) return;
                var locales = provider.Locales;
                if (locales == null || locales.Count == 0) return; // addressable locales not loaded yet

                English = locales.FirstOrDefault(l => l != null && l.Identifier.Code == "en") ?? locales[0];

                var i = 0;
                foreach (var pack in Plugin.Packs.Values.OrderBy(p => p.Order).ThenBy(p => p.Code, StringComparer.Ordinal))
                {
                    i++;
                    if (locales.Any(l => l != null && l.Identifier.Code == pack.Code))
                    {
                        if (!OurLocales.ContainsKey(pack.Code))
                            Plugin.Log.LogWarning("Locale " + pack.Code + " already exists in the game, not adding");
                        continue;
                    }
                    Locale locale;
                    try
                    {
                        locale = Locale.CreateLocale(new LocaleIdentifier(CultureInfo.GetCultureInfo(pack.Code)));
                    }
                    catch (Exception)
                    {
                        locale = Locale.CreateLocale(pack.Code);
                    }
                    locale.LocaleName = pack.Name;
                    locale.name = pack.Name + " (NimaTranslation)";
                    locale.SortOrder = (ushort)(100 + i); // after the built-in locales -> English stays first
                    UnityEngine.Object.DontDestroyOnLoad(locale);
                    provider.AddLocale(locale);
                    OurLocales[pack.Code] = locale;
                    Plugin.Log.LogInfo("Added locale " + pack.Code + " (" + pack.Name + "), " + pack.TotalStrings + " strings");
                }

                if (!Plugin.ShowJapanese.Value)
                {
                    var ja = locales.FirstOrDefault(l => l != null && l.Identifier.Code == "ja");
                    if (ja != null)
                    {
                        locales.Remove(ja);
                        Plugin.Log.LogInfo("Japanese hidden (ShowJapanese=false)");
                    }
                }

                _localesInjected = true;
                Plugin.Log.LogInfo("Available locales: " + string.Join(", ", locales.Where(l => l != null).Select(l => l.Identifier.Code).ToArray()));
                SearchTerms.Install();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("EnsureLocales failed: " + e);
            }
            finally { _busy = false; }
        }

        public static int IndexOf(Locale locale)
        {
            var locales = LocalizationSettings.AvailableLocales?.Locales;
            if (locales == null || locale == null) return -1;
            for (var i = 0; i < locales.Count; i++) if (locales[i] == locale) return i;
            return -1;
        }

        // ---------------------------------------------------------------- tables

        public static List<StringTable> EnStrings;
        public static List<AssetTable> EnAssets;

        /// <summary>English text behind a label localized by the game (LocalizeStringEvent), or null.</summary>
        public static string EnglishForLocalizedText(Component text)
        {
            try
            {
                if (text == null || EnStrings == null) return null;
                var lse = text.GetComponent<UnityEngine.Localization.Components.LocalizeStringEvent>();
                if (lse == null) return null;
                var reference = lse.StringReference;
                if (reference == null || reference.IsEmpty) return null;
                var entryRef = reference.TableEntryReference;
                foreach (var table in EnStrings)
                {
                    if (table == null || table.SharedData == null) continue;
                    StringTableEntry entry = null;
                    if (!string.IsNullOrEmpty(entryRef.Key)) entry = table.GetEntry(entryRef.Key);
                    else if (entryRef.KeyId != 0) entry = table.GetEntry(entryRef.KeyId);
                    if (entry != null && !string.IsNullOrEmpty(entry.Value)) return entry.Value;
                }
            }
            catch { /* not a localized label */ }
            return null;
        }
        private static bool _caching;

        /// <summary>Loads (and keeps loaded) all English tables; our tables are built from them.</summary>
        public static System.Collections.IEnumerator CacheEnglish()
        {
            while (_caching) yield return null;
            if (EnStrings != null && EnAssets != null) yield break;
            _caching = true;
            try { EnsureLocales(); } catch { }
            if (English == null) { _caching = false; yield break; }

            var sh = LocalizationSettings.StringDatabase.GetAllTables(English);
            Addressables.ResourceManager.Acquire(sh); // keep the English tables loaded for good
            yield return sh;
            var ah = LocalizationSettings.AssetDatabase.GetAllTables(English);
            Addressables.ResourceManager.Acquire(ah);
            yield return ah;
            try
            {
                EnStrings = sh.Status == AsyncOperationStatus.Succeeded && sh.Result != null
                    ? sh.Result.Where(t => t != null).ToList() : new List<StringTable>();
                EnAssets = ah.Status == AsyncOperationStatus.Succeeded && ah.Result != null
                    ? ah.Result.Where(t => t != null).ToList() : new List<AssetTable>();
                Plugin.Log.LogInfo("English tables cached: strings [" +
                    string.Join(", ", EnStrings.Select(t => t.TableCollectionName).ToArray()) + "], assets [" +
                    string.Join(", ", EnAssets.Select(t => t.TableCollectionName).ToArray()) + "]");
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("CacheEnglish: " + e);
                EnStrings = EnStrings ?? new List<StringTable>();
                EnAssets = EnAssets ?? new List<AssetTable>();
            }
            _caching = false;
        }

        private static string GuidKey(SharedTableData shared)
        {
            try { return (string)StringFromGuidMethod.Invoke(null, new object[] { shared.TableCollectionNameGuid }); }
            catch { return null; }
        }

        /// <summary>Builds and registers all string/asset tables for the given locale (must be one of ours).</summary>
        public static void EnsureTables(Locale locale)
        {
            var pack = PackFor(locale);
            if (pack == null || English == null) return;
            try
            {
                var stringOps = (Dictionary<(LocaleIdentifier, string), AsyncOperationHandle<StringTable>>)
                    StringTableOpsProp.GetValue(LocalizationSettings.StringDatabase);
                var assetOps = (Dictionary<(LocaleIdentifier, string), AsyncOperationHandle<AssetTable>>)
                    AssetTableOpsProp.GetValue(LocalizationSettings.AssetDatabase);

                if (EnStrings == null || EnAssets == null)
                {
                    Plugin.Log.LogWarning("English tables not cached yet - cannot build tables for " + pack.Code + " now");
                    Plugin.NeedRefresh = true;
                    return;
                }
                var enStringTables = EnStrings;
                var built = 0;
                foreach (var enTable in enStringTables)
                {
                    if (enTable == null || enTable.SharedData == null) continue;
                    var name = enTable.SharedData.TableCollectionName;
                    if (HasTable(stringOps, locale, name)) continue;

                    var table = ScriptableObject.CreateInstance<StringTable>();
                    table.name = name + "_" + pack.Code;
                    // Pack-only keys (e.g. Ink IDs missing from the shipped tables) must exist in
                    // this table's shared data, but must never be added to English or Japanese.
                    var extras = pack.Tables.TryGetValue(name, out var entries)
                        ? entries.Where(kv => !string.IsNullOrEmpty(kv.Value) && enTable.SharedData.GetEntry(kv.Key) == null).ToArray()
                        : Array.Empty<KeyValuePair<string, string>>();
                    table.SharedData = extras.Length == 0 ? enTable.SharedData : UnityEngine.Object.Instantiate(enTable.SharedData);
                    table.LocaleIdentifier = locale.Identifier;
                    var translated = 0;
                    foreach (var shared in enTable.SharedData.Entries)
                    {
                        if (shared == null || string.IsNullOrEmpty(shared.Key)) continue;
                        var enEntry = enTable.GetEntry(shared.Id);
                        var text = pack.Lookup(name, shared.Key);
                        if (text != null) translated++;
                        else text = enEntry != null ? enEntry.Value : null;
                        if (text == null) continue;
                        var entry = table.AddEntry(shared.Id, text);
                        if (entry != null && enEntry != null) entry.IsSmart = enEntry.IsSmart;
                    }
                    foreach (var kv in extras)
                    {
                        if (table.AddEntry(kv.Key, kv.Value) == null)
                            throw new InvalidOperationException("Cannot add " + name + "/" + kv.Key);
                        translated++;
                    }
                    UnityEngine.Object.DontDestroyOnLoad(table);
                    Register(stringOps, locale, name, GuidKey(enTable.SharedData), table);
                    built++;
                    Plugin.Log.LogInfo(string.Format("String table '{0}' for {1}: {2}/{3} translated", name, pack.Code, translated, table.Count));
                }

                var enAssetTables = EnAssets;
                foreach (var enTable in enAssetTables)
                {
                    if (enTable == null || enTable.SharedData == null) continue;
                    var name = enTable.SharedData.TableCollectionName;
                    if (HasTable(assetOps, locale, name)) continue;

                    var table = ScriptableObject.CreateInstance<AssetTable>();
                    table.name = name + "_" + pack.Code;
                    table.SharedData = enTable.SharedData;
                    table.LocaleIdentifier = locale.Identifier;
                    foreach (var kv in enTable)
                    {
                        if (kv.Value == null || kv.Value.IsEmpty) continue;
                        var entry = table.AddEntry(kv.Key, kv.Value.Guid); // same asset as English
                        if (entry != null) entry.Guid = kv.Value.Guid;
                    }
                    UnityEngine.Object.DontDestroyOnLoad(table);
                    Register(assetOps, locale, name, GuidKey(enTable.SharedData), table);
                    built++;
                    Plugin.Log.LogInfo(string.Format("Asset table '{0}' for {1}: {2} entries (English assets)", name, pack.Code, table.Count));
                }
                if (built > 0) Plugin.Log.LogInfo("Registered " + built + " tables for " + pack.Code);
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("EnsureTables(" + pack.Code + ") failed: " + e);
            }
        }

        /// <summary>True if a usable table is registered. A label asking for a table between the database
        /// clearing its cache and our rebuild leaves the database's own (empty) operation under this key.</summary>
        private static bool HasTable<T>(Dictionary<(LocaleIdentifier, string), AsyncOperationHandle<T>> ops,
                                        Locale locale, string name) where T : LocalizationTable
        {
            return ops.TryGetValue((locale.Identifier, name), out var h) && h.IsValid() && h.IsDone && h.Result != null;
        }

        private static void Register<T>(Dictionary<(LocaleIdentifier, string), AsyncOperationHandle<T>> ops,
                                        Locale locale, string name, string guidKey, T table) where T : LocalizationTable
        {
            var handle = Addressables.ResourceManager.CreateCompletedOperation(table, null);
            Addressables.ResourceManager.Acquire(handle); // survive the database releasing it once
            ops[(locale.Identifier, name)] = handle;
            if (!string.IsNullOrEmpty(guidKey)) ops[(locale.Identifier, guidKey)] = handle;
        }

        /// <summary>Called after the databases cleared their caches on a locale change.</summary>
        public static void OnLocaleChanged(Locale locale)
        {
            EnsureLocales();
            if (IsOurLocale(locale)) EnsureTables(locale);
        }

        public static void ResetTables()
        {
            try
            {
                var stringOps = (Dictionary<(LocaleIdentifier, string), AsyncOperationHandle<StringTable>>)
                    StringTableOpsProp.GetValue(LocalizationSettings.StringDatabase);
                var assetOps = (Dictionary<(LocaleIdentifier, string), AsyncOperationHandle<AssetTable>>)
                    AssetTableOpsProp.GetValue(LocalizationSettings.AssetDatabase);
                foreach (var locale in OurLocales.Values)
                {
                    foreach (var key in stringOps.Keys.Where(k => k.Item1 == locale.Identifier).ToList()) stringOps.Remove(key);
                    foreach (var key in assetOps.Keys.Where(k => k.Item1 == locale.Identifier).ToList()) assetOps.Remove(key);
                }
            }
            catch (Exception e) { Plugin.Log.LogError("ResetTables failed: " + e); }
        }
    }
}
