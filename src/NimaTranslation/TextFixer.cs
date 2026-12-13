using System;
using System.Linq;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace NimaTranslation
{
    /// <summary>
    /// Display-time translations and a separate periodic diagnostic/overflow pass.
    /// The periodic pass never changes text content.
    /// </summary>
    internal static class TextFixer
    {
        private class Replaced { public TMP_Text Text; public string English; public string Translated; }
        private class Shrunk { public TMP_Text Text; public bool Auto, Wrap; public float Size, Min, Max; }

        private static readonly Dictionary<int, Replaced> ReplacedTexts = new Dictionary<int, Replaced>();
        private static readonly Dictionary<int, Shrunk> ShrunkTexts = new Dictionary<int, Shrunk>();
        private static readonly Dictionary<int, int> Checked = new Dictionary<int, int>(); // id -> signature
        private static readonly HashSet<string> Logged = new HashSet<string>();
        private static readonly HashSet<int> ActivatedDropdowns = new HashSet<int>();
        private static readonly Regex Tags = new Regex("<[^>]*>", RegexOptions.Compiled);
        private static StreamWriter _log;

        public static void Pass(LanguagePack pack)
        {
            try { ActivateLanguageDropdowns(); }
            catch (Exception e) { Plugin.Log.LogError("Dropdown activation: " + e); }

            TMP_Text[] all;
            try { all = Resources.FindObjectsOfTypeAll<TMP_Text>(); }
            catch (Exception e) { Plugin.Log.LogError("FindObjectsOfTypeAll<TMP_Text>: " + e); return; }

            foreach (var t in all)
            {
                try
                {
                    if (t == null || !t.gameObject.scene.IsValid()) continue;
                    if (pack != null && Plugin.UntranslatedLog.Value && t.isActiveAndEnabled) Untranslated.Check(t);
                    if (pack != null && Plugin.AutoShrink.Value && t.isActiveAndEnabled) CheckOverflow(t, pack);
                    if (pack != null) MenuFish.Adjust(t, pack);
                }
                catch (Exception e)
                {
                    var key = "err|" + e.GetType().Name;
                    if (Logged.Add(key)) Plugin.Log.LogWarning("TextFixer: " + e);
                }
            }
        }

        // ------------------------------------------------------------ static texts

        /// <summary>Rebuild every visible text's mesh: after a font fallback change the old atlas UVs are invalid.</summary>
        public static void RepaintAll()
        {
            TMP_Text[] all;
            try { all = Resources.FindObjectsOfTypeAll<TMP_Text>(); }
            catch (Exception e) { Plugin.Log.LogDebug("RepaintAll: " + e.Message); return; }
            foreach (var t in all)
            {
                try { if (t != null && t.isActiveAndEnabled) { t.SetAllDirty(); t.ForceMeshUpdate(); } }
                catch { /* destroyed */ }
            }
        }

        public static void ApplySceneTexts(LanguagePack pack)
        {
            foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
                ApplyDisplayText(t, pack);
        }

        public static void ApplyDisplayText(TMP_Text t, LanguagePack pack)
        {
            if (t == null || !t.gameObject.scene.IsValid() || InkPatches.IsTracked(t)) return;
            var s = t.text;
            var tr = TranslateDisplayText(t, pack, s);
            if (s != tr)
            {
                t.text = tr;
                MarkOwn(t, s, tr);
            }
            MenuFish.Adjust(t, pack);
        }

        public static string TranslateDisplayText(TMP_Text t, LanguagePack pack, string s)
        {
            if (pack == null || string.IsNullOrEmpty(s)) return s;
            if (!StaticLookup(pack, s, out var tr) && !ReverseLookup(pack, s, out tr))
            {
                var trimmed = s.Trim();
                if (trimmed.Length != s.Length && (StaticLookup(pack, trimmed, out tr) || ReverseLookup(pack, trimmed, out tr)))
                    tr = s.Replace(trimmed, tr);
                else
                {
                    // e.g. "<noparse></noparse>New Game" set by the game's button code
                    var plain = Tags.Replace(s, "").Trim();
                    if (plain.Length == 0 || s.IndexOf(plain, StringComparison.Ordinal) < 0) return s;
                    if (!StaticLookup(pack, plain, out tr) && !ReverseLookup(pack, plain, out tr) &&
                        (t.GetComponentInParent<TMP_Dropdown>() == null || !TryKey(plain, pack, out tr))) return s;
                    tr = s.Replace(plain, tr);
                }
            }
            // typed text stays as is; the placeholder ("Search...") is a label and gets translated
            var inp = t.GetComponentInParent<TMP_InputField>();
            if (inp != null && (inp.placeholder == null || inp.placeholder.gameObject != t.gameObject)) return s;
            // the game's button code prepends an empty noparse pair on every refresh
            return tr.IndexOf("<noparse></noparse><noparse></noparse>", StringComparison.Ordinal) >= 0
                ? Regex.Replace(tr, "(<noparse></noparse>)+", "<noparse></noparse>") : tr;
        }

        /// <summary>strings.json static key; scene texts with CRLF line breaks (credits) also match keys with LF only.</summary>
        private static bool StaticLookup(LanguagePack pack, string key, out string tr)
        {
            if (pack.Static.TryGetValue(key, out tr)) return true;
            return key.IndexOf('\r') >= 0 && pack.Static.TryGetValue(key.Replace("\r", ""), out tr);
        }

        private static Dictionary<string, string> _reverse;
        private static LanguagePack _reversePack;

        /// <summary>A label translated earlier still holds the previous language after a switch:
        /// map it back to the English key through the other packs, then translate into the current one.</summary>
        private static bool ReverseLookup(LanguagePack pack, string value, out string tr)
        {
            tr = null;
            if (_reverse == null || _reversePack != pack)
            {
                var d = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var p in Plugin.Packs.Values)
                {
                    if (p == null || p == pack) continue;
                    foreach (var kv in p.Static)
                        if (!string.IsNullOrEmpty(kv.Value) && !d.ContainsKey(kv.Value)) d[kv.Value] = kv.Key;
                }
                _reverse = d;
                _reversePack = pack;
            }
            return _reverse.TryGetValue(value, out var english) && StaticLookup(pack, english, out tr);
        }

        // Reverse lookup English Ink text -> translated Ink entry. Needed when the game puts a line
        // from a save (BasicInkExample.lastText) on screen via SetText without a #id tag.
        private static readonly Regex Braces = new Regex("[{][^}]*[}]", RegexOptions.Compiled);
        private static readonly Regex SpeakerPrefix = new Regex(@"^[A-Z?][A-Za-z?]{0,15}:\s*", RegexOptions.Compiled);
        private static Dictionary<string, string> _inkRev;
        private static LanguagePack _inkRevPack;

        private static bool TryKey(string plain, LanguagePack pack, out string tr)
        {
            // Runtime-built labels (filter dropdown etc.) whose English text equals a UI/Keywords table key.
            tr = pack.Lookup("UI", plain) ?? pack.Lookup("Keywords", plain);
            return tr != null;
        }

        internal static bool TryInk(string plain, LanguagePack pack, out string tr)
        {
            tr = null;
            if (string.IsNullOrEmpty(plain) || Loc.EnStrings == null) return false;
            if (_inkRev == null || _inkRevPack != pack)
            {
                var d = new Dictionary<string, string>();
                foreach (var tbl in Loc.EnStrings)
                {
                    if (tbl == null || tbl.SharedData == null || tbl.SharedData.TableCollectionName != "Ink") continue;
                    foreach (var shared in tbl.SharedData.Entries)
                    {
                        if (shared == null || string.IsNullOrEmpty(shared.Key)) continue;
                        var e = tbl.GetEntry(shared.Id);
                        if (e == null || string.IsNullOrEmpty(e.Value)) continue;
                        var ru = pack.Lookup("Ink", shared.Key);
                        if (ru == null) continue;
                        // same normalization as the query (InkText.Norm); short replies ("Yeah.", "Cry.") included
                        var k = InkText.Norm(e.Value);
                        if (k.Length > 0 && !d.ContainsKey(k)) d[k] = ru;
                    }
                }
                _inkRev = d;
                _inkRevPack = pack;
            }
            var q = InkText.Norm(plain);
            if (_inkRev.TryGetValue(q, out tr)) return true;
            var m = SpeakerPrefix.Match(q);
            return m.Success && _inkRev.TryGetValue(q.Substring(m.Length), out tr);
        }

        /// <summary>A text translated by a patch: restore its English on a switch away from our language.</summary>
        public static void MarkOwn(TMP_Text t, string english, string translated)
        {
            if (t == null || english == translated) return;
            ReplacedTexts[t.GetInstanceID()] = new Replaced { Text = t, English = english, Translated = translated };
        }

        /// <summary>English source of a label we translated ourselves (null if we did not touch it).</summary>
        internal static string EnglishOf(TMP_Text t)
        {
            if (t == null) return null;
            return ReplacedTexts.TryGetValue(t.GetInstanceID(), out var r) && r.Text == t ? r.English : null;
        }

        /// <summary>Back to English (or another language): undo our replacements and shrinking.</summary>
        internal static bool Restoring { get; private set; }

        private static readonly Regex NoParse = new Regex("<noparse></noparse>", RegexOptions.Compiled);

        public static void RestoreAll()
        {
            Restoring = true;
            try { RestoreCore(); }
            finally { Restoring = false; }
        }

        private static void RestoreCore()
        {
            foreach (var r in ReplacedTexts.Values)
            {
                try
                {
                    if (r.Text == null) continue;
                    var cur = r.Text.text;
                    if (cur == r.Translated) r.Text.text = r.English;
                    // runtime texts (Ink thoughts, scrambled lines) get an empty noparse pair prepended after our
                    // translation was applied: compare without it
                    else if (cur != null && r.Translated != null && NoParse.Replace(cur, "") == NoParse.Replace(r.Translated, ""))
                        r.Text.text = r.English;
                }
                catch { /* destroyed */ }
            }
            ReplacedTexts.Clear();
            foreach (var s in ShrunkTexts.Values)
            {
                try
                {
                    if (s.Text == null) continue;
                    s.Text.enableAutoSizing = s.Auto;
                    s.Text.enableWordWrapping = s.Wrap;
                    s.Text.fontSizeMin = s.Min;
                    s.Text.fontSizeMax = s.Max;
                    s.Text.fontSize = s.Size;
                    s.Text.SetAllDirty();
                }
                catch { /* destroyed */ }
            }
            ShrunkTexts.Clear();
            Checked.Clear();
            MenuFish.Restore();
        }

        // ------------------------------------------------------------ overflow

        private static bool Overflow(TMP_Text t, Rect r, out float dx, out float dy)
        {
            var m = t.margin; // left, top, right, bottom
            var w = r.width - m.x - m.z;
            var h = r.height - m.y - m.w;
            var pref = t.GetPreferredValues(r.width, r.height);
            dx = t.enableWordWrapping ? 0f : pref.x - (w + m.x + m.z);
            dy = pref.y - (h + m.y + m.w);
            var tol = 1f + 0.02f * Mathf.Max(1f, t.fontSize);
            return dx > tol || dy > tol;
        }

        private static void CheckOverflow(TMP_Text t, LanguagePack pack)
        {
            if (t == null || t.font == null || !t.isActiveAndEnabled) return;
            try { CheckOverflowCore(t, pack); }
            catch (System.Exception e)
            {
                // measuring can fail for texts whose font/mesh is not ready yet; skip them silently
                try { Checked[t.GetInstanceID()] = 0; } catch { }
                Plugin.Log.LogDebug("Overflow check skipped for " + t.name + ": " + e.GetType().Name);
            }
        }

        private static void CheckOverflowCore(TMP_Text t, LanguagePack pack)
        {
            var s = t.text;
            if (string.IsNullOrEmpty(s) || s.Length < 2) return;
            var r = t.rectTransform.rect;
            if (r.width < 4f || r.height < 4f) return;

            var id = t.GetInstanceID();
            var sig = s.GetHashCode() ^ (Mathf.RoundToInt(r.width * 10f) * 397) ^ (Mathf.RoundToInt(r.height * 10f) * 7919);
            if (Checked.TryGetValue(id, out var old) && old == sig) return;
            Checked[id] = sig;

            // layout-driven texts adapt their rect themselves
            if (t.GetComponent<ContentSizeFitter>() != null) return;
            if (t.GetComponentInParent<TMP_InputField>() != null) return;
            if (t.overflowMode == TextOverflowModes.Page || t.overflowMode == TextOverflowModes.Linked
                || t.overflowMode == TextOverflowModes.ScrollRect) return;

            var ours = ShrunkTexts.TryGetValue(id, out var state);
            if (!ours && t.enableAutoSizing)
            {
                // game's own auto-size: measure at its minimum (the current size may not be recomputed yet after a text change)
                var atGameMin = MeasureAt(t, r, t.fontSizeMin);
                if ((atGameMin.x > 1f || atGameMin.y > 1f) && !ShrinkGameAuto(t, r, pack))
                    LogLine("OVERFLOW(auto)", t, r, t.fontSizeMax, t.fontSizeMin, MeasureAt(t, r, t.fontSizeMin));
                return;
            }

            float baseSize = ours ? state.Size : t.fontSize;
            if (!ours)
            {
                if (!Overflow(t, r, out _, out _)) return;
                var minScale = Plugin.MinScale.Value > 0f ? Plugin.MinScale.Value : pack.AutoShrinkMinScale;
                minScale = Mathf.Clamp(minScale, 0.3f, 1f);
                state = new Shrunk { Text = t, Auto = t.enableAutoSizing, Wrap = t.enableWordWrapping, Size = t.fontSize, Min = t.fontSizeMin, Max = t.fontSizeMax };
                ShrunkTexts[id] = state;
                // a single word (no spaces) must not be broken across lines: keep it on one line and let it shrink
                if (SingleWord(t)) t.enableWordWrapping = false;
                t.fontSizeMax = baseSize;
                t.fontSizeMin = baseSize * minScale;
                t.enableAutoSizing = true;
                LogLine("SHRINK", t, r, baseSize, t.fontSizeMin, null);
            }
            var atMin = MeasureAt(t, r, t.fontSizeMin);
            if (atMin.x > 1f || atMin.y > 1f)
                LogLine("OVERFLOW", t, r, baseSize, t.fontSizeMin, atMin);
        }

        /// <summary>Game's own auto-size text that still overflows at its min: lowers fontSizeMin (autoShrinkMinScale, then autoShrinkMinScaleAuto). Returns true if the text fits now.</summary>
        private static bool ShrinkGameAuto(TMP_Text t, Rect r, LanguagePack pack)
        {
            var id = t.GetInstanceID();
            var origMin = t.fontSizeMin;
            var wrap = t.enableWordWrapping;
            var single = SingleWord(t);
            if (single) t.enableWordWrapping = false;
            var s1 = Mathf.Clamp(Plugin.MinScale.Value > 0f ? Plugin.MinScale.Value : pack.AutoShrinkMinScale, 0.3f, 1f);
            var s2 = pack.AutoShrinkMinScaleAuto;
            var sizes = (s2 > 0f && s2 < s1) ? new[] { origMin * s1, origMin * Mathf.Clamp(s2, 0.3f, 1f) } : new[] { origMin * s1 };
            if (single) sizes = sizes.Concat(new[] { origMin * 0.6f }).ToArray();
            var chosen = sizes[0];
            var fits = false;
            foreach (var sz in sizes)
            {
                chosen = sz;
                var m = MeasureAt(t, r, sz);
                if (m.x <= 1f && m.y <= 1f) { fits = true; break; }
            }
            if (chosen >= origMin - 0.01f) { t.enableWordWrapping = wrap; return false; }
            ShrunkTexts[id] = new Shrunk { Text = t, Auto = t.enableAutoSizing, Wrap = wrap, Size = t.fontSize, Min = origMin, Max = t.fontSizeMax };
            t.fontSizeMin = chosen;
            t.SetAllDirty(); // the fontSizeMin setter does not re-run auto-size by itself
            LogLine("SHRINK(auto)", t, r, t.fontSizeMax, chosen, null);
            return fits;
        }

        /// <summary>One word without spaces (a button label like "건너뛰기" or "PASSER"): it must not be broken across lines.</summary>
        /// .NET \s does not match U+200B, the zero-width space that Thai text has between words in place of spaces.
        private static bool SingleWord(TMP_Text t) =>
            t.enableWordWrapping && !Regex.IsMatch(Tags.Replace(t.text ?? "", "").Trim(), "[\\s\\u200B]");

        /// <summary>How much the text does not fit at the given size (dx, dy).</summary>
        private static Vector2 MeasureAt(TMP_Text t, Rect r, float size)
        {
            var auto = t.enableAutoSizing;
            var max = t.fontSizeMax;
            var cur = t.fontSize;
            try
            {
                t.enableAutoSizing = false;
                t.fontSize = size;
                Overflow(t, r, out var dx, out var dy);
                return new Vector2(Mathf.Max(0f, dx), Mathf.Max(0f, dy));
            }
            finally
            {
                t.fontSize = cur;
                t.fontSizeMax = max;
                t.enableAutoSizing = auto;
            }
        }

        private static string PathOf(Transform tr)
        {
            var sb = new StringBuilder(tr.name);
            var p = tr.parent;
            var depth = 0;
            while (p != null && depth++ < 12) { sb.Insert(0, p.name + "/"); p = p.parent; }
            return tr.gameObject.scene.name + ":" + sb;
        }

        private static void LogLine(string kind, TMP_Text t, Rect r, float size, float min, Vector2? over)
        {
            if (!Plugin.OverflowLog.Value) return;
            var plain = Tags.Replace(t.text ?? "", "").Replace("\n", "\\n");
            var snippet = plain.Length > 80 ? plain.Substring(0, 80) + "…" : plain;
            var path = PathOf(t.transform);
            var key = kind + "|" + path + "|" + snippet;
            if (!Logged.Add(key)) return;
            try
            {
                if (_log == null)
                {
                    var file = Path.Combine(BepInEx.Paths.BepInExRootPath, "NimaTranslation-overflow.log");
                    _log = new StreamWriter(file, true, new UTF8Encoding(false)) { AutoFlush = true };
                    _log.WriteLine("# ---- session " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + " ----");
                    _log.WriteLine("# kind\tpath\trect WxH\tfont size (orig -> min)\tnot fitting at min (dx,dy)\tlocale\ttext");
                }
                var overStr = over.HasValue ? string.Format("+{0:0.#},+{1:0.#}", over.Value.x, over.Value.y) : "-";
                _log.WriteLine(string.Format("{0}\t{1}\t{2:0.#}x{3:0.#}\t{4:0.##}->{5:0.##}\t{6}\t{7}\t\"{8}\"",
                    kind, path, r.width, r.height, size, min, overStr, Plugin.CurrentPack?.Code ?? "?", snippet));
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Cannot write overflow log: " + e.Message);
            }
        }

        // ------------------------------------------------------------ language dropdown

        private static void ActivateLanguageDropdowns()
        {
            foreach (var setting in Resources.FindObjectsOfTypeAll<LanguageLocaleSetting>())
            {
                if (setting == null || !setting.gameObject.scene.IsValid()) continue;
                Activate(setting.gameObject);
            }
            foreach (var ui in Resources.FindObjectsOfTypeAll<SettingsMenuUI>())
            {
                if (ui == null || !ui.gameObject.scene.IsValid() || ui.Language == null) continue;
                Activate(ui.Language.gameObject);
            }
        }

        private static void Activate(GameObject go)
        {
            var id = go.GetInstanceID();
            if (ActivatedDropdowns.Contains(id)) return;
            ActivatedDropdowns.Add(id);
            // the row itself, or a parent row named "... Language"
            var target = go.transform;
            for (var p = go.transform; p != null; p = p.parent)
            {
                if (p.name.IndexOf("Language", StringComparison.OrdinalIgnoreCase) >= 0 && !p.gameObject.activeSelf)
                {
                    p.gameObject.SetActive(true);
                    Plugin.Log.LogInfo("Enabled hidden language selector: " + PathOf(p));
                }
                if (p.GetComponent<SettingsMenuUI>() != null) break;
            }
            if (!go.activeSelf)
            {
                go.SetActive(true);
                Plugin.Log.LogInfo("Enabled hidden language selector: " + PathOf(target));
            }
            var lg = go.transform.parent != null ? go.transform.parent.GetComponent<LayoutGroup>() : null;
            if (lg != null) LayoutRebuilder.MarkLayoutForRebuild((RectTransform)go.transform.parent);
        }
    }
}
