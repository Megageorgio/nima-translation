using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace NimaTranslation
{
    /// <summary>One language folder: languages/&lt;code&gt;/language.json + strings.json.</summary>
    public class LanguagePack
    {
        public string Code = "xx";
        public string Name = "Unknown";
        public string Fallback = "en";
        public float AutoShrinkMinScale = 0.8f;
        public float AutoShrinkMinScaleAuto = 0.75f;
        /// <summary>Position in the Language dropdown (language.json "order"); lower comes first, ties go by code.</summary>
        public int Order = 100;
        public string Folder;

        /// <summary>Characters every font must render for this language (language.json "fontProbe"); game fonts lacking any get our fallback.</summary>
        public string FontProbe = "АБВЁЖЯабвёжя";

        /// <summary>Regex of the language's own script (language.json "script"); null = Latin-script language (no script check).</summary>
        public string Script = "[\u0400-\u04FF]";

        /// <summary>Opening and closing marks around a quoted reply in the choice log (language.json "quotes").</summary>
        public string Quotes = "\u00AB\u00BB";

        /// <summary>original game font name (or "*") -> absolute ttf path</summary>
        public readonly Dictionary<string, string> Fonts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>table collection name -> (shared data key -> text)</summary>
        public readonly Dictionary<string, Dictionary<string, string>> Tables =
            new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>exact english TMP text in scene -> translation</summary>
        public readonly Dictionary<string, string> Static = new Dictionary<string, string>();

        /// <summary>concept key -> UPPERCASE search terms</summary>
        public readonly Dictionary<string, string[]> SearchTerms = new Dictionary<string, string[]>();

        /// <summary>normalized english Ink text (no speaker, no tags) -> translation with tags (Ink lines/choices without #id)</summary>
        public readonly Dictionary<string, string> InkText = new Dictionary<string, string>();

        /// <summary>format key (mins_ago, hours_ago, days_ago) -> plural forms, {0} = number</summary>
        public readonly Dictionary<string, string[]> Formats = new Dictionary<string, string[]>();

        /// <summary>Every character this pack can show; preloaded into the pack font so the atlas never grows mid-frame.</summary>
        public string Characters
        {
            get
            {
                if (_characters != null) return _characters;
                var set = new HashSet<char>();
                foreach (var v in Static.Values) AddChars(set, v);
                foreach (var v in InkText.Values) AddChars(set, v);
                foreach (var a in Formats.Values) if (a != null) foreach (var v in a) AddChars(set, v);
                foreach (var t in Tables.Values) foreach (var v in t.Values) AddChars(set, v);
                foreach (var a in SearchTerms.Values) if (a != null) foreach (var v in a) AddChars(set, v);
                set.Remove('<'); set.Remove('>'); set.Remove('{'); set.Remove('}');
                var sb = new System.Text.StringBuilder(set.Count);
                foreach (var c in set) sb.Append(c);
                _characters = sb.ToString();
                return _characters;
            }
        }

        private string _characters;

        private static void AddChars(HashSet<char> set, string v)
        {
            if (string.IsNullOrEmpty(v)) return;
            foreach (var c in v) if (c >= ' ' && c != '\u007f') set.Add(c);
        }

        public static LanguagePack Load(string folder, Action<string> warn)
        {
            var pack = new LanguagePack { Folder = folder, Code = Path.GetFileName(folder) };

            var metaPath = Path.Combine(folder, "language.json");
            if (File.Exists(metaPath))
            {
                var meta = JObject.Parse(File.ReadAllText(metaPath));
                pack.Code = (string)meta["code"] ?? pack.Code;
                pack.Name = (string)meta["name"] ?? pack.Code;
                pack.Fallback = (string)meta["fallback"] ?? "en";
                if (meta["autoShrinkMinScale"] != null)
                    pack.AutoShrinkMinScale = (float)meta["autoShrinkMinScale"];
                if (meta["fontProbe"] != null && !string.IsNullOrEmpty((string)meta["fontProbe"]))
                    pack.FontProbe = (string)meta["fontProbe"];
                if (meta["script"] != null)
                    pack.Script = meta["script"].Type == JTokenType.Null || string.IsNullOrEmpty((string)meta["script"]) ? null : (string)meta["script"];
                if (meta["autoShrinkMinScaleAuto"] != null)
                    pack.AutoShrinkMinScaleAuto = (float)meta["autoShrinkMinScaleAuto"];
                var quotes = (string)meta["quotes"];
                if (quotes != null && quotes.Length == 2)
                    pack.Quotes = quotes;
                else if (quotes != null)
                    warn(pack.Code + ": language.json \"quotes\" must be 2 characters, keeping " + pack.Quotes);
                if (meta["order"] != null && meta["order"].Type == JTokenType.Integer)
                    pack.Order = (int)meta["order"];
                if (meta["fonts"] is JObject fonts)
                {
                    foreach (var kv in fonts)
                    {
                        var rel = (string)kv.Value;
                        if (string.IsNullOrEmpty(rel)) continue;
                        var full = Path.Combine(folder, rel.Replace('/', Path.DirectorySeparatorChar));
                        if (File.Exists(full)) pack.Fonts[kv.Key] = full;
                        else warn("font file not found: " + full);
                    }
                }
            }
            else
            {
                warn("no language.json in " + folder + " (using defaults)");
                pack.Name = pack.Code;
            }

            var stringsPath = Path.Combine(folder, "strings.json");
            if (File.Exists(stringsPath))
            {
                using (var sr = new StreamReader(stringsPath))
                using (var jr = new JsonTextReader(sr))
                {
                    var root = JObject.Load(jr);
                    if (root["tables"] is JObject tables)
                    {
                        foreach (var t in tables)
                        {
                            var dict = new Dictionary<string, string>();
                            if (t.Value is JObject entries)
                                foreach (var e in entries)
                                {
                                    if (e.Value != null && e.Value.Type != JTokenType.Null)
                                        dict[e.Key] = (string)e.Value;
                                }
                            pack.Tables[t.Key] = dict;
                        }
                    }
                    if (root["static"] is JObject statics)
                        foreach (var s in statics)
                            if (s.Value != null && s.Value.Type != JTokenType.Null)
                                pack.Static[s.Key] = (string)s.Value;
                    if (root["ink_text"] is JObject inkText)
                        foreach (var s in inkText)
                            if (s.Value != null && s.Value.Type == JTokenType.String && !string.IsNullOrEmpty((string)s.Value))
                                pack.InkText[s.Key] = (string)s.Value;
                    if (root["formats"] is JObject fmts)
                        foreach (var s in fmts)
                        {
                            var forms = new List<string>();
                            if (s.Value is JArray fa)
                            {
                                foreach (var v in fa)
                                {
                                    var str = (string)v;
                                    if (!string.IsNullOrEmpty(str)) forms.Add(str);
                                }
                            }
                            else if (s.Value != null && s.Value.Type == JTokenType.String)
                                forms.Add((string)s.Value);
                            if (forms.Count > 0) pack.Formats[s.Key] = forms.ToArray();
                        }
                    if (root["search_terms"] is JObject terms)
                        foreach (var s in terms)
                        {
                            var list = new List<string>();
                            if (s.Value is JArray arr)
                                foreach (var v in arr)
                                {
                                    var str = (string)v;
                                    if (!string.IsNullOrEmpty(str)) list.Add(str.ToUpperInvariant());
                                }
                            else if (s.Value != null && s.Value.Type == JTokenType.String)
                                list.Add(((string)s.Value).ToUpperInvariant());
                            pack.SearchTerms[s.Key] = list.ToArray();
                        }
                }
            }
            else
            {
                warn("no strings.json in " + folder);
            }
            return pack;
        }

        public string Lookup(string table, string key)
        {
            if (Tables.TryGetValue(table, out var d) && d.TryGetValue(key, out var v) && !string.IsNullOrEmpty(v))
                return v;
            return null;
        }

        public int TotalStrings
        {
            get
            {
                var n = 0;
                foreach (var t in Tables.Values) n += t.Count;
                return n;
            }
        }
    }
}
