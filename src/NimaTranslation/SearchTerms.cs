using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.Localization;

namespace NimaTranslation
{
    /// <summary>Feeds ConceptSearchTermsDataSO with search terms for the added locales.</summary>
    internal static class SearchTerms
    {
        private static bool _installed;

        public static void Install(bool force = false)
        {
            if (_installed && !force) return;
            try
            {
                var targets = new List<ConceptSearchTermsDataSO>();
                var res = Resources.Load<ConceptSearchTermsDataSO>("ConceptSearchTermsData");
                if (res != null) targets.Add(res);
                var mgr = ConceptSearchTermsManager.Instance;
                if (mgr != null && mgr.ConceptSearchTermsData != null && !targets.Contains(mgr.ConceptSearchTermsData))
                    targets.Add(mgr.ConceptSearchTermsData);
                if (targets.Count == 0)
                {
                    Plugin.Log.LogWarning("ConceptSearchTermsData not found - keyword search will fall back to English keys");
                    return;
                }
                foreach (var data in targets) InstallInto(data, !_installed);
                _installed = true;
                RefreshManagerCache();
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("SearchTerms.Install failed: " + e);
            }
        }

        private static void InstallInto(ConceptSearchTermsDataSO data, bool verbose)
        {
            {
                if (data.ConceptSearchTermsByLocale == null)
                    data.ConceptSearchTermsByLocale = new Dictionary<string, Dictionary<string, string[]>>();
                Dictionary<string, string[]> en = null;
                data.ConceptSearchTermsByLocale.TryGetValue("en", out en);

                foreach (var pack in Plugin.Packs.Values)
                {
                    var dict = new Dictionary<string, string[]>();
                    if (en != null)
                        foreach (var kv in en) dict[kv.Key] = kv.Value; // English terms as a fallback
                    foreach (var kv in pack.SearchTerms)
                    {
                        var terms = new List<string>(kv.Value);
                        terms.Add(kv.Key.ToUpperInvariant());
                        if (en != null && en.TryGetValue(kv.Key, out var enTerms)) terms.AddRange(enTerms);
                        dict[kv.Key] = terms.Distinct().ToArray();
                    }
                    data.ConceptSearchTermsByLocale[pack.Code] = dict;
                    if (verbose)
                        Plugin.Log.LogInfo("Search terms for " + pack.Code + ": " + dict.Count + " concepts (" + pack.SearchTerms.Count + " from the language file)");
                }
            }
        }

        /// <summary>Periodic check: the ScriptableObject can be unloaded/reloaded (UnloadUnusedAssets), losing our entries.</summary>
        public static void EnsureInstalled()
        {
            try
            {
                if (Plugin.Packs.Count == 0) return;
                var mgr = ConceptSearchTermsManager.Instance;
                var data = mgr != null ? mgr.ConceptSearchTermsData : null;
                if (data == null) return;
                var d = data.ConceptSearchTermsByLocale;
                if (d != null && Plugin.Packs.Keys.All(d.ContainsKey)) return;
                InstallInto(data, false);
                Plugin.Log.LogInfo("Search terms (re)installed into the game's ConceptSearchTermsData");
                RefreshManagerCache();
            }
            catch (Exception e) { Plugin.Log.LogError("SearchTerms.EnsureInstalled: " + e); }
        }

        /// <summary> the terms of the current locale once per locale change
        /// (UpdateCache); if it ran before we filled the data (or after a F9 reload) the cache is stale,
        /// so clear _currentLanguage and run the coroutine again.
        /// </summary>
        private static void RefreshManagerCache()
        {
            try
            {
                var mgr = ConceptSearchTermsManager.Instance;
                if (mgr == null) return;
                var t = HarmonyLib.Traverse.Create(mgr);
                t.Field("_currentLanguage").SetValue(null);
                var m = typeof(ConceptSearchTermsManager).GetMethod("UpdateCache",
                    System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public);
                if (m == null) { Plugin.Log.LogWarning("ConceptSearchTermsManager.UpdateCache not found"); return; }
                mgr.StartCoroutine((System.Collections.IEnumerator)m.Invoke(mgr, null));
            }
            catch (Exception e) { Plugin.Log.LogError("RefreshManagerCache: " + e); }
        }

        /// <summary>Makes sure DialogueManager.SetLanguage(locale.Formatter.ToString()) cannot throw.</summary>
        public static void CheckFormatter(Locale locale)
        {
            try
            {
                var f = locale?.Formatter;
                if (f == null && locale != null)
                {
                    locale.Formatter = System.Globalization.CultureInfo.InvariantCulture;
                    Plugin.Log.LogWarning("Locale " + locale.Identifier.Code + " had no formatter - set to InvariantCulture");
                }
            }
            catch (Exception e) { Plugin.Log.LogError("CheckFormatter: " + e); }
        }
    }
}
