using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;

namespace NimaTranslation
{
    /// <summary>Translate display labels when they are assigned, not in the polling pass.</summary>
    internal static class DisplayPatches
    {
        private static readonly ConditionalWeakTable<Concept, LocalizeStringEvent> OwnConcepts = new ConditionalWeakTable<Concept, LocalizeStringEvent>();
        private static readonly HashSet<string> Reported = new HashSet<string>();

        internal static void Apply(Harmony h)
        {
            h.Patch(AccessTools.PropertySetter(typeof(TMP_Text), nameof(TMP_Text.text)),
                prefix: new HarmonyMethod(typeof(DisplayPatches), nameof(TextAssignmentPrefix)),
                postfix: new HarmonyMethod(typeof(DisplayPatches), nameof(TextAssignedPostfix)));
            h.Patch(AccessTools.Method(typeof(TMP_Text), nameof(TMP_Text.SetText), new[] { typeof(string), typeof(bool) }),
                prefix: new HarmonyMethod(typeof(DisplayPatches), nameof(TextAssignmentPrefix)),
                postfix: new HarmonyMethod(typeof(DisplayPatches), nameof(TextAssignedPostfix)));
            h.Patch(AccessTools.Method(typeof(TextMeshProUGUI), "OnEnable"),
                postfix: new HarmonyMethod(typeof(DisplayPatches), nameof(TextEnabledPostfix)));
            h.Patch(AccessTools.Method(typeof(TextMeshPro), "OnEnable"),
                postfix: new HarmonyMethod(typeof(DisplayPatches), nameof(TextEnabledPostfix)));
            h.Patch(AccessTools.DeclaredMethod(typeof(Concept), nameof(Concept.SetText)),
                prefix: new HarmonyMethod(typeof(DisplayPatches), nameof(ConceptPrefix)));
        }

        private static void Report(string where, Exception e)
        {
            if (Reported.Add(where)) Plugin.Log.LogWarning(where + ": " + e);
        }

        private static void TextAssignmentPrefix(TMP_Text __instance, ref string __0)
        {
            if (TextFixer.Restoring || string.IsNullOrEmpty(__0)) return;
            try
            {
                var pack = InkPatches.Pack;
                if (pack == null || __instance == null || !__instance.gameObject.scene.IsValid() || InkPatches.IsTracked(__instance)) return;
                var translated = TextFixer.TranslateDisplayText(__instance, pack, __0);
                if (translated == __0) return;
                TextFixer.MarkOwn(__instance, __0, translated);
                __0 = translated;
            }
            catch (Exception e) { Report("TMP text assignment", e); }
        }

        // Menu rows with a fish around the label: move head/tail as soon as the label changes.
        private static void TextAssignedPostfix(TMP_Text __instance)
        {
            if (TextFixer.Restoring) return;
            try
            {
                var pack = InkPatches.Pack;
                if (pack != null && __instance != null) MenuFish.Adjust(__instance, pack);
            }
            catch (Exception e) { Report("TMP text assigned", e); }
        }

        private static void TextEnabledPostfix(TMP_Text __instance)
        {
            try
            {
                var pack = InkPatches.Pack;
                if (!TextFixer.Restoring && pack != null) TextFixer.ApplyDisplayText(__instance, pack);
            }
            catch (Exception e) { Report("TMP text OnEnable", e); }
        }

        private static bool ConceptPrefix(Concept __instance)
        {
            try
            {
                var pack = InkPatches.Pack;
                var key = __instance.conceptText;
                var translated = key == null ? null : pack?.Lookup("Keywords", key);
                var label = translated == null ? null : __instance.GetComponentInChildren<TextMeshProUGUI>(true);
                if (label == null)
                {
                    if (OwnConcepts.TryGetValue(__instance, out var original))
                    {
                        OwnConcepts.Remove(__instance);
                        if (original != null) original.enabled = true;
                    }
                    return true;
                }
                // The localized display label is available now, including keys absent from the
                // stock table. Do not change conceptText (fusion, word bank and save key).
                if (__instance.TryGetComponent<LocalizeStringEvent>(out var lse) && lse.enabled)
                {
                    OwnConcepts.GetValue(__instance, _ => lse);
                    lse.enabled = false;
                }
                label.text = translated;
                return false;
            }
            catch (Exception e) { Report("Concept.SetText", e); return true; }
        }

        internal static void RelocalizeConcepts()
        {
            Concept.keywordsLocalization = null;
            foreach (var concept in Resources.FindObjectsOfTypeAll<Concept>())
            {
                if (concept == null || !concept.gameObject.scene.IsValid()) continue;
                if (!concept.isActiveAndEnabled && !OwnConcepts.TryGetValue(concept, out _)) continue;
                try { concept.SetText(); }
                catch (Exception e) { Report("Concept switch", e); }
            }
        }
    }
}
