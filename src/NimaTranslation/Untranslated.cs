using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;

namespace NimaTranslation
{
    /// <summary>
    /// While an added language is active: writes visible texts that are still English to
    /// BepInEx/NimaTranslation-untranslated.log (once per text). Texts without LocalizeStringEvent are
    /// hardcoded in the scene/code — add them to strings.json "static" (exact English text).
    /// </summary>
    internal static class Untranslated
    {
        private static readonly Regex Tags = new Regex("<[^>]*>", RegexOptions.Compiled);
        private static readonly Regex Latin = new Regex("[A-Za-z]{2,}", RegexOptions.Compiled);
        private static readonly Regex Cyr = new Regex("[\u0400-\u04FF]", RegexOptions.Compiled);
        private static readonly HashSet<string> Seen = new HashSet<string>();
        private static readonly Dictionary<string, Regex> ScriptRx = new Dictionary<string, Regex>();

        /// <summary>True if the text already contains the active pack's own script (language.json "script"). For a
        /// Latin-script pack (script = null) the text counts as translated when it is one of the pack's own values,
        /// so only English leftovers are logged.</summary>
        private static bool IsTranslated(string s)
        {
            var p = Plugin.CurrentPack;
            if (p == null) return Cyr.IsMatch(s);
            if (!string.IsNullOrEmpty(p.Script))
            {
                if (!ScriptRx.TryGetValue(p.Script, out var rx)) ScriptRx[p.Script] = rx = new Regex(p.Script, RegexOptions.Compiled);
                return rx.IsMatch(s);
            }
            return OwnValues(p).Contains(Key(s));
        }

        /// <summary>Value from strings.json normalised the same way as the text on screen (tags off).</summary>
        private static string Key(string s)
        {
            var t = Tags.Replace(s ?? "", " ").Replace("\r", "").Replace("\n", " ");
            return Space.Replace(t, " ").Trim().ToLowerInvariant();
        }

        /// <summary>All translated texts of the pack (tables, statics, Ink lines) as normalised keys.</summary>
        private static HashSet<string> OwnValues(LanguagePack p)
        {
            if (_own != null && ReferenceEquals(_ownPack, p)) return _own;
            var set = new HashSet<string>(StringComparer.Ordinal);
            foreach (var kv in p.Static) AddValue(set, kv.Value);
            foreach (var tbl in p.Tables.Values)
                foreach (var kv in tbl) AddValue(set, kv.Value);
            foreach (var kv in p.InkText) AddValue(set, kv.Value);
            _own = set;
            _ownPack = p;
            return set;
        }

        private static void AddValue(HashSet<string> set, string v)
        {
            if (string.IsNullOrEmpty(v)) return;
            var k = Key(v);
            if (k.Length >= 2) set.Add(k);
        }

        private static HashSet<string> _own;
        private static LanguagePack _ownPack;
        private static readonly Regex Space = new Regex(@"\s+", RegexOptions.Compiled);
        private static StreamWriter _log;

        private static readonly HashSet<string> SeenInk = new HashSet<string>();

        /// <summary>One log line per text: escapes like a JSON string body (\r, \n, \t, \\) so multi-line credits stay on
        /// one line and the key can be pasted into strings.json as is. TextFixer ignores \r when matching static keys.</summary>
        internal static string Escape(string s) =>
            (s ?? "").Replace("\\", "\\\\").Replace("\r", "\\r").Replace("\n", "\\n").Replace("\t", "\\t");

        /// <summary>Ink line/choice without a translation in strings.json "ink_text" (key = normalized english).</summary>
        public static void Ink(string norm, string where)
        {
            if (!Plugin.UntranslatedLog.Value || string.IsNullOrEmpty(norm)) return;
            if (!Latin.IsMatch(norm) || IsTranslated(norm)) return;
            if (!SeenInk.Add(norm)) return;
            try
            {
                if (_log == null)
                {
                    var file = Path.Combine(BepInEx.Paths.BepInExRootPath, "NimaTranslation-untranslated.log");
                    _log = new StreamWriter(file, true, new UTF8Encoding(false)) { AutoFlush = true };
                    _log.WriteLine("# ---- session " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ---- kind\tpath\ttext (exact, use as strings.json static key)");
                }
                _log.WriteLine("ink_text\t" + where + "\t" + Escape(norm));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Cannot write untranslated log: " + e.Message);
            }
        }

        public static void Check(TMP_Text t)
        {
            var s = t.text;
            if (string.IsNullOrEmpty(s) || s.Length > 4000) return;
            var plain = Tags.Replace(s, "").Trim();
            if (plain.Length < 2 || !Latin.IsMatch(plain) || IsTranslated(plain)) return;
            if (t.GetComponentInParent<TMP_InputField>() != null) return;
            if (InkPatches.IsTracked(t)) return; // Ink line / choice: reported as ink_text by InkPatches
            if (!Seen.Add(plain)) return;
            var lse = t.GetComponent<LocalizeStringEvent>();
            var kind = lse != null && !lse.StringReference.IsEmpty ? "localized-but-english" : "static";
            if (t.GetComponentInParent<TMP_Dropdown>() != null) kind += "(dropdown)";
            try
            {
                if (_log == null)
                {
                    var file = Path.Combine(BepInEx.Paths.BepInExRootPath, "NimaTranslation-untranslated.log");
                    _log = new StreamWriter(file, true, new UTF8Encoding(false)) { AutoFlush = true };
                    _log.WriteLine("# ---- session " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ---- kind\tpath\ttext (exact, use as strings.json static key)");
                }
                var tr = t.transform;
                var sb = new StringBuilder(tr.name);
                for (var p = tr.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
                _log.WriteLine(kind + "\t" + tr.gameObject.scene.name + ":" + sb + "\t" + Escape(s));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Cannot write untranslated log: " + e.Message);
            }
        }
    }
}
