using System;
using System.Collections.Generic;
using System.Reflection;
using HarmonyLib;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;
using UnityEngine.Localization.Tables;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace NimaTranslation
{
    internal static class Patches
    {
        private static readonly FieldInfo LoadOperationField = AccessTools.Field(typeof(LocalesProvider), "m_LoadOperation");
        private static FieldInfo _initSettingsField;

        /// <summary>Inject our locales as soon as the addressable locales have been loaded.</summary>
        [HarmonyPostfix, HarmonyPatch(typeof(LocalesProvider), nameof(LocalesProvider.Locales), MethodType.Getter)]
        private static void LocalesPostfix(LocalesProvider __instance, List<Locale> __result)
        {
            try
            {
                if (__result == null || __result.Count == 0) return;
                var op = LoadOperationField?.GetValue(__instance);
                if (op is AsyncOperationHandle h && h.IsValid() && h.IsDone) Loc.EnsureLocales();
            }
            catch (Exception e) { Plugin.Log.LogError("LocalesPostfix: " + e); }
        }

        /// <summary>The game's startup locale loader -> ours (by locale code, stable across mods/configs).
        /// Patching Start, not the tiny AutoLoadLocale iterator factory: Mono inlines that one into Start.</summary>
        [HarmonyPrefix, HarmonyPatch(typeof(LanguageAutoLoad), "Start")]
        private static bool AutoLoadStartPrefix(LanguageAutoLoad __instance)
        {
            // The persistent mod runner owns startup. Do not start competing locale coroutines.
            return false;
        }

        // The title is still behind the startup curtain. Ignore early mouse/keyboard submits;
        // loading twice while the vanilla loader is waiting on initialization stalls Unity's scene queue.
        private static bool LoadGameScenePrefix() => !Plugin.StartupCovered;

        [HarmonyPostfix, HarmonyPatch(typeof(LanguageLocaleSetting), "GetLocaleDisplayName")]
        private static void DisplayNamePostfix(Locale locale, ref string __result)
        {
            var pack = Loc.PackFor(locale);
            if (pack != null && Loc.IsOurLocale(locale)) __result = pack.Name;
        }

        [HarmonyPostfix, HarmonyPatch(typeof(LanguageLocaleSetting), "OnDropdownChanged")]
        private static void DropdownChangedPostfix(LanguageLocaleSetting __instance, int index)
        {
            try
            {
                var list = Traverse.Create(__instance).Field("_locales").GetValue<List<Locale>>();
                if (list != null && index >= 0 && index < list.Count)
                {
                    Plugin.SaveLocale(list[index]);
                    Plugin.Log.LogInfo("Language chosen in settings: " + list[index].Identifier.Code);
                }
            }
            catch (Exception e) { Plugin.Log.LogError("DropdownChangedPostfix: " + e); }
        }

        /// <summary>
        /// InitializationOperation.PreloadTables runs after the databases dropped their caches on a
        /// locale change and BEFORE SelectedLocaleChanged is raised -> register our tables here.
        /// Must not touch LocalizationSettings.InitializationOperation (we are inside its creation).
        /// </summary>
        internal static void PatchInternal(Harmony h)
        {
            var loader = AccessTools.Method("GameSceneManager:LoadGameScene");
            if (loader != null) h.Patch(loader, prefix: new HarmonyMethod(typeof(Patches), nameof(LoadGameScenePrefix)));
            else Plugin.Log.LogWarning("GameSceneManager.LoadGameScene not found");
            var type = AccessTools.TypeByName("UnityEngine.Localization.InitializationOperation");
            var method = type != null ? AccessTools.Method(type, "PreloadTables") : null;
            _initSettingsField = type != null ? AccessTools.Field(type, "m_Settings") : null;
            if (method == null || _initSettingsField == null)
            {
                Plugin.Log.LogWarning("InitializationOperation.PreloadTables not found - tables will be registered on SelectedLocaleChanged only");
                return;
            }
            h.Patch(method, prefix: new HarmonyMethod(typeof(Patches), nameof(PreloadTablesPrefix)));

            // Leaving one of our locales: drop our synthetic table handles first, so the package does not
            // try to release them together with the Addressables tables (that left the switch pending).
            var set = AccessTools.Method(typeof(LocalizationSettings), "SetSelectedLocale");
            if (set != null) h.Patch(set, prefix: new HarmonyMethod(typeof(Patches), nameof(SetSelectedLocalePrefix)));
            else Plugin.Log.LogWarning("LocalizationSettings.SetSelectedLocale not found");
            // Leaving English: the package releases the asset handles of the English asset tables (fonts) and
            // reloads them on return. Those reloads never complete while the same fonts are still in use
            // through our tables, so the English initialization (and SelectedLocaleChanged) hangs forever.
            // Keep the English (and our) asset tables' contents loaded instead.
            var rel = AccessTools.Method(typeof(LocalizedAssetDatabase), "ReleaseTableContents");
            if (rel != null) h.Patch(rel, prefix: new HarmonyMethod(typeof(Patches), nameof(ReleaseTableContentsPrefix)));
            else Plugin.Log.LogWarning("LocalizedAssetDatabase.ReleaseTableContents not found");

            var send = AccessTools.Method(typeof(LocalizationSettings), "SendLocaleChangedEvents");
            if (send != null) h.Patch(send, prefix: new HarmonyMethod(typeof(Patches), nameof(TracePrefix)));
            var inv = AccessTools.Method(typeof(LocalizationSettings), "InvokeSelectedLocaleChanged");
            if (inv != null) h.Patch(inv, prefix: new HarmonyMethod(typeof(Patches), nameof(TracePrefix)));
        }

        private static bool ReleaseTableContentsPrefix(AssetTable table)
        {
            try
            {
                if (table == null) return true;
                if (Loc.EnAssets != null && Loc.EnAssets.Contains(table)) return false;
                foreach (var l in Loc.OurLocales.Values)
                    if (l != null && table.LocaleIdentifier == l.Identifier) return false;
            }
            catch (Exception e) { Plugin.Log.LogError("ReleaseTableContentsPrefix: " + e); }
            return true;
        }

        private static void TracePrefix(MethodBase __originalMethod, Locale locale)
        {
            if (Plugin.DevCommandFile.Value)
                Plugin.Log.LogInfo("[trace] " + __originalMethod.Name + "(" + (locale != null ? locale.Identifier.Code : "null") + ")");
        }

        private static void SetSelectedLocalePrefix(Locale locale)
        {
            if (Plugin.DevCommandFile.Value)
                Plugin.Log.LogInfo("[trace] SetSelectedLocale(" + (locale != null ? locale.Identifier.Code + " #" + locale.GetInstanceID() : "null") + ")");
            try
            {
                var cur = LocalizationSettings.Instance != null ? LocalizationSettings.Instance.GetSelectedLocaleAsync() : default;
                var from = cur.IsValid() && cur.IsDone ? cur.Result : null;
                if (from != null && from != locale && Loc.IsOurLocale(from)) Loc.ResetTables();
            }
            catch (Exception e) { Plugin.Log.LogError("SetSelectedLocalePrefix: " + e); }
        }

        private static void PreloadTablesPrefix(object __instance)
        {
            try
            {
                var settings = _initSettingsField.GetValue(__instance) as LocalizationSettings;
                if (settings == null) return;
                Loc.EnsureLocales();
                var sel = settings.GetSelectedLocaleAsync();
                if (sel.IsValid() && sel.IsDone && sel.Result != null && Loc.IsOurLocale(sel.Result))
                    Loc.EnsureTables(sel.Result);
            }
            catch (Exception e) { Plugin.Log.LogError("PreloadTablesPrefix: " + e); }
        }
    }
}
