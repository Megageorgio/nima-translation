using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace NimaTranslation
{
    /// <summary>strings.json "ink_text" (Ink lines and choices without #id) and "formats" helpers.</summary>
    internal static class InkText
    {
        private static readonly Regex Curly = new Regex(@"\{[^}]*\}", RegexOptions.Compiled);
        private static readonly Regex Tag = new Regex(@"<[^>]*>", RegexOptions.Compiled);
        private static readonly Regex Ws = new Regex(@"\s+", RegexOptions.Compiled);
        private static readonly Regex Speaker = new Regex(@"^[A-Z?][A-Za-z?]{0,15}:\s*", RegexOptions.Compiled);

        /// <summary>Key normalisation for ink_text: drop {...} and <...>, collapse whitespace, trim.</summary>
        public static string Norm(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = Tag.Replace(Curly.Replace(s, ""), "");
            return Ws.Replace(s, " ").Trim();
        }

        /// <summary>choice.text -> the part after the first '}' (what the game puts on the button).</summary>
        public static string ChoiceBody(string raw)
        {
            if (raw == null) return "";
            var i = raw.IndexOf('}');
            return (i >= 0 ? raw.Substring(i + 1) : raw).Trim();
        }

        /// <summary>Looks the body text up in pack.InkText (false for English / no pack).</summary>
        public static bool TryTranslate(LanguagePack pack, string text, out string tr)
        {
            tr = null;
            if (pack == null || pack.InkText.Count == 0 || string.IsNullOrEmpty(text)) return false;
            var k = Norm(text);
            if (k.Length == 0) return false;
            if (pack.InkText.TryGetValue(k, out tr) && !string.IsNullOrEmpty(tr)) return true;
            // a speaker prefix that the game did not split off (e.g. "MOM: " further than 10 chars in)
            var m = Speaker.Match(k);
            if (m.Success && pack.InkText.TryGetValue(k.Substring(m.Length), out tr) && !string.IsNullOrEmpty(tr)) return true;
            // the line has an #id in the Ink table but reached us without the tag (lastText on Continue, log of a save)
            if (TextFixer.TryInk(k, pack, out tr) && !string.IsNullOrEmpty(tr)) return true;
            // a quoted reply ("Mom?" in quotes, as the choice log shows it) -> translate the inner text, the pack's own quote marks
            if (k.Length > 2 && (k[0] == '"' || k[0] == '\u201C') && (k[k.Length - 1] == '"' || k[k.Length - 1] == '\u201D'))
            {
                var inner = k.Substring(1, k.Length - 2).Trim();
                if (inner.Length > 0 && TryTranslate(pack, inner, out var innerTr) && !string.IsNullOrEmpty(innerTr))
                {
                    tr = pack.Quotes[0] + innerTr.Trim() + pack.Quotes[1];
                    return true;
                }
            }
            tr = null;
            return false;
        }

        /// <summary>Translated text (leading whitespace kept) or the original; misses go to the untranslated log as ink_text.</summary>
        public static string Apply(LanguagePack pack, string text, string where)
        {
            if (pack == null || string.IsNullOrEmpty(text)) return text;
            if (TryTranslate(pack, text, out var tr))
            {
                var lead = text.Substring(0, text.Length - text.TrimStart().Length);
                return lead + tr;
            }
            Untranslated.Ink(Norm(text), where);
            return text;
        }

        /// <summary>Text without {...} and &lt;...&gt; (for the dialogue log, which shows plain text).</summary>
        public static string Plain(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return Tag.Replace(Curly.Replace(s, ""), "").Trim();
        }

        /// <summary>Russian plural form index: 0 = 1 (11 excluded), 1 = 2-4 (12-14 excluded), 2 = the rest.</summary>
        public static int RuForm(long n)
        {
            n = Math.Abs(n);
            var m10 = n % 10;
            var m100 = n % 100;
            if (m10 == 1 && m100 != 11) return 0;
            if (m10 >= 2 && m10 <= 4 && (m100 < 10 || m100 >= 20)) return 1;
            return 2;
        }

        /// <summary>formats[key] with 3 forms (ru-like), 2 forms (1 / other) or 1 form; {0} = number.</summary>
        public static string Format(LanguagePack pack, string key, long n, string fallback)
        {
            if (pack == null || !pack.Formats.TryGetValue(key, out var f) || f == null || f.Length == 0) return fallback;
            var fr = pack.Code.StartsWith("fr", System.StringComparison.OrdinalIgnoreCase) || pack.Code.StartsWith("pt", System.StringComparison.OrdinalIgnoreCase);
            var i = f.Length >= 3 ? RuForm(n) : f.Length == 2 ? ((fr ? n < 2 : n == 1) ? 0 : 1) : 0;
            return f[i].Replace("{0}", n.ToString());
        }
    }
}
