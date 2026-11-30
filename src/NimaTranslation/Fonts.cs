using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.TextCore.LowLevel;

namespace NimaTranslation
{
    /// <summary>
    /// Creates dynamic TMP font assets from the TTFs listed in language.json and adds them as
    /// fallbacks to the game's font assets (font name match, "*" = everything else).
    /// The game's own fonts stay primary, so Latin text looks exactly as before.
    /// The probe string comes from the pack (language.json "fontProbe"), so CJK packs get a CJK probe.
    /// </summary>
    internal static class Fonts
    {
        private static readonly Dictionary<string, TMP_FontAsset> ByPath = new Dictionary<string, TMP_FontAsset>(StringComparer.OrdinalIgnoreCase);
        private static readonly HashSet<TMP_FontAsset> Ours = new HashSet<TMP_FontAsset>();
        private static readonly HashSet<TMP_FontAsset> Preloaded = new HashSet<TMP_FontAsset>();
        /// <summary>font asset instance id + "|" + pack code: this font was already matched against this pack</summary>
        private static readonly HashSet<string> Patched = new HashSet<string>();
        private const string Probe = "АБВЁЖЯабвёжя";

        /// <summary>OS fonts tried when a pack font is missing (per language, best first).</summary>
        private static readonly Dictionary<string, string[]> OsFonts = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            { "ru", new[] { "Segoe UI", "Arial", "Tahoma" } },
            { "fr", new[] { "Segoe UI", "Arial", "Tahoma" } },
            { "de", new[] { "Segoe UI", "Arial", "Tahoma" } },
            { "es", new[] { "Segoe UI", "Arial", "Tahoma" } },
            { "pt", new[] { "Segoe UI", "Arial", "Tahoma" } },
            { "ja", new[] { "Yu Gothic UI", "Meiryo UI", "MS Gothic", "Segoe UI" } },
            { "zh", new[] { "Microsoft YaHei UI", "Microsoft YaHei", "SimHei", "Segoe UI" } },
            { "ko", new[] { "Malgun Gothic", "Gulim", "Segoe UI" } },
        };

        private static string Norm(string s) =>
            new string((s ?? "").ToLowerInvariant().Where(char.IsLetterOrDigit).ToArray());

        private static string[] OsFor(string code)
        {
            foreach (var kv in OsFonts)
                if (code != null && code.StartsWith(kv.Key, StringComparison.OrdinalIgnoreCase)) return kv.Value;
            return OsFonts["ru"];
        }

        private static TMP_FontAsset Get(string path, string code = "ru", string probe = Probe, string preload = null)
        {
            if (ByPath.TryGetValue(path, out var cached))
            {
                if (cached != null && !string.IsNullOrEmpty(preload) && Preloaded.Add(cached))
                {
                    cached.TryAddCharacters(preload, out var _);
                    Plugin.Log.LogInfo("Preloaded pack chars into " + cached.name + ", atlases=" + cached.atlasTextures.Length);
                }
                return cached;
            }
            TMP_FontAsset fa = null;
            try
            {
                probe = string.IsNullOrEmpty(probe) ? Probe : probe;
                var font = new Font(path); // Internal_CreateFontFromPath
                font.name = Path.GetFileNameWithoutExtension(path);
                // dynamic atlas, multi-atlas: CJK needs many textures
                fa = TMP_FontAsset.CreateFontAsset(font, 48, 5, GlyphRenderMode.SDFAA, 4096, 4096,
                    AtlasPopulationMode.Dynamic, false);
                if (fa != null)
                {
                    fa.name = Path.GetFileNameWithoutExtension(path) + " SDF (NimaTranslation)";
                    UnityEngine.Object.DontDestroyOnLoad(fa);
                    UnityEngine.Object.DontDestroyOnLoad(font);
                    if (!fa.TryAddCharacters(probe, out var missing) && missing.Length > 0)
                        Plugin.Log.LogWarning("Font " + fa.name + " is missing: " + missing);
                    else
                        Plugin.Log.LogInfo("Loaded fallback font " + fa.name + " (probe OK)");
                    if (!string.IsNullOrEmpty(preload))
                    {
                        Preloaded.Add(fa);
                        fa.TryAddCharacters(preload, out var notInFont);
                        Plugin.Log.LogInfo("Preloaded " + (preload.Length - (notInFont ?? "").Length) + " chars into " + fa.name + ", atlases=" + fa.atlasTextures.Length);
                    }
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Cannot load font " + path + ": " + e.Message);
                fa = null;
            }
            if (fa == null)
            {
                // last resort: an OS font for this language so text is never blank
                try
                {
                    var os = Font.CreateDynamicFontFromOSFont(OsFor(code), 90);
                    fa = TMP_FontAsset.CreateFontAsset(os);
                    if (fa != null)
                    {
                        fa.name = "OS fallback SDF (NimaTranslation)";
                        UnityEngine.Object.DontDestroyOnLoad(fa);
                        if (!fa.TryAddCharacters(probe, out var miss2) && miss2.Length > 0)
                            Plugin.Log.LogWarning("OS fallback font " + fa.name + " is missing: " + miss2);
                        Plugin.Log.LogWarning("Using OS font fallback instead of " + path);
                    }
                }
                catch (Exception e) { Plugin.Log.LogError("OS font fallback failed: " + e.Message); }
            }
            ByPath[path] = fa;
            if (fa != null) Ours.Add(fa);
            return fa;
        }

        private static TMP_FontAsset FallbackFor(LanguagePack pack, string fontName)
        {
            var n = Norm(fontName);
            string best = null;
            var bestLen = -1;
            foreach (var key in pack.Fonts.Keys)
            {
                if (key == "*") continue;
                var k = Norm(key);
                if (k.Length > 0 && n.Contains(k) && k.Length > bestLen) { best = key; bestLen = k.Length; }
            }
            if (best == null && pack.Fonts.ContainsKey("*")) best = "*";
            return best == null ? null : Get(pack.Fonts[best], pack.Code, pack.FontProbe, pack.Characters);
        }

        /// <summary>Adds fallbacks to all loaded font assets. Returns true if something changed.</summary>
        public static bool Apply(LanguagePack pack)
        {
            if (pack == null || pack.Fonts.Count == 0) return false;
            var changed = false;
            try
            {
                if (pack.Fonts.ContainsKey("*"))
                {
                    var star = Get(pack.Fonts["*"], pack.Code, pack.FontProbe, pack.Characters);
                    if (star != null && TMP_Settings.instance != null)
                    {
                        var global = TMP_Settings.fallbackFontAssets;
                        if (global != null && (global.Count == 0 || global[0] != star)) { global.Remove(star); global.Insert(0, star); changed = true; }
                    }
                }
                AddNameFonts(pack);
                foreach (var fa in Resources.FindObjectsOfTypeAll<TMP_FontAsset>())
                {
                    if (fa == null || Ours.Contains(fa)) continue;
                    var key = fa.GetInstanceID() + "|" + pack.Code;
                    if (Patched.Contains(key)) continue;
                    Patched.Add(key);
                    bool has;
                    try { has = fa.HasCharacters(pack.FontProbe, out uint[] _, false, false); }
                    catch (Exception) { has = false; } // e.g. dynamic asset whose source font is not available
                    if (has) continue; // already has every glyph of the probe
                    var fb = FallbackFor(pack, fa.name);
                    if (fb == null) continue;
                    if (fa.fallbackFontAssetTable == null) fa.fallbackFontAssetTable = new List<TMP_FontAsset>();
                    var table = fa.fallbackFontAssetTable;
                    if (table.Count > 0 && table[0] == fb) continue;
                    table.Remove(fb); // fonts of other packs stay (language names in the dropdown), current pack goes first
                    table.Insert(0, fb);
                    changed = true;
                    Plugin.Log.LogInfo("Font fallback: " + fa.name + " -> " + fb.name);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Fonts.Apply failed: " + e);
            }
            return changed;
        }

        /// <summary>Puts the "*" font of every pack except <paramref name="current"/> at the end of the global TMP fallback list,
        /// so the language names in the dropdown render in any locale, English included. Returns true if something was added.</summary>
        public static bool AddNameFonts(LanguagePack current)
        {
            var changed = false;
            try
            {
                if (TMP_Settings.instance == null) return false;
                var global = TMP_Settings.fallbackFontAssets;
                if (global == null) return false;
                foreach (var p in Plugin.Packs.Values)
                {
                    if (p == current || !p.Fonts.ContainsKey("*")) continue;
                    var f = Get(p.Fonts["*"], p.Code, p.Name, null);
                    if (f == null || global.Contains(f)) continue;
                    global.Add(f);
                    changed = true;
                    Plugin.Log.LogInfo("Name font for " + p.Code + ": " + f.name);
                }
            }
            catch (Exception e)
            {
                Plugin.Log.LogError("Fonts.AddNameFonts failed: " + e);
            }
            return changed;
        }

        public static void Reset()
        {
            Patched.Clear();
        }

        /// <summary>Called on a pack switch: the next Apply puts the new fonts first again (ja, zh and ko share code points,
        /// the first fallback with a glyph wins). Fonts of other packs stay in the tables so the language names still render.</summary>
        public static void Detach()
        {
            Patched.Clear();
        }
    }
}
