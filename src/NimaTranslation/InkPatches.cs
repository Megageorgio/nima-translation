using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using HarmonyLib;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Settings;
using UnityEngine.UI;

namespace NimaTranslation
{
    /// <summary>
    /// Harmony patches for Ink display (stock IDs, pack-only IDs and ID-less text), the dialogue log and "Last save: N ... ago". The text is replaced before it reaches TMP /
    /// Text Animator, so the typewriter never shows English. Saves (lastText, ConversationLog) keep English.
    /// </summary>
    internal static class InkPatches
    {
        private static readonly Regex LogClean = new Regex("{.*}|<[^/]*>|</.*>", RegexOptions.Compiled);
        private static readonly Regex Ago = new Regex(@"^(\d+) (mins|hours|days) ago\s*$", RegexOptions.Compiled);
        private static readonly Dictionary<string, string> LogRaw = new Dictionary<string, string>();
        private static readonly HashSet<string> Failed = new HashSet<string>();

        private static AccessTools.FieldRef<BasicInkExample, TextMeshProUGUI> _storyTextRef;
        private static AccessTools.FieldRef<LogObject, LogData> _logDataRef;

        /// <summary>A text we put on screen (story line or choice button): English source, voice prefix, what we set.</summary>
        private class Live { public TMP_Text T; public string Voice; public string En; public string Applied; public bool Story; }
        private static readonly List<Live> Lives = new List<Live>();
        private static readonly HashSet<int> LiveIds = new HashSet<int>();
        private static readonly ConditionalWeakTable<BasicInkExample, InkMode> Modes = new ConditionalWeakTable<BasicInkExample, InkMode>();
        private class InkMode { public bool Original, Replay; }
        private class Line { public string En, Voice; public bool RestoreIgnore; }

        internal static void Apply(Harmony h)
        {
            try { _storyTextRef = AccessTools.FieldRefAccess<BasicInkExample, TextMeshProUGUI>("storyText"); }
            catch (Exception e) { Plugin.Log.LogWarning("BasicInkExample.storyText: " + e.Message); }
            try { _logDataRef = AccessTools.FieldRefAccess<LogObject, LogData>("_logData"); }
            catch (Exception e) { Plugin.Log.LogWarning("LogObject._logData: " + e.Message); }
            Patch(h, typeof(BasicInkExample), "Awake", Type.EmptyTypes, nameof(AwakePrefix), null);
            Patch(h, typeof(BasicInkExample), "RefreshView", new[] { typeof(bool) }, nameof(RefreshPrefix), null, nameof(RefreshFinalizer));
            Patch(h, typeof(BasicInkExample), "CreateContentView", new[] { typeof(string), typeof(string) }, nameof(ContentPrefix), nameof(ContentPostfix), nameof(ContentFinalizer));
            Patch(h, typeof(BasicInkExample), "CreateChoiceView", new[] { typeof(string), typeof(bool) }, nameof(ChoicePrefix), nameof(ChoicePostfix));
            Patch(h, typeof(ConversationLog), "AddToLog", new[] { typeof(string), typeof(string) }, nameof(AddToLogPrefix), null);
            Patch(h, typeof(ConversationLog), "AddToLogTranslated", new[] { typeof(string), typeof(string) }, nameof(AddTaggedLogPrefix), null);
            Patch(h, typeof(ConversationLog), "AddChoiceToLog", new[] { typeof(string), typeof(string) }, nameof(AddChoiceToLogPrefix), null);
            // not getCleanUpText / ResolveTextCoroutine: both are tiny and Mono may inline them
            Patch(h, typeof(LogObject), "UpdateView", Type.EmptyTypes, null, nameof(LogViewPostfix));
            Patch(h, typeof(LogObject), "OnEnable", Type.EmptyTypes, null, nameof(LogViewPostfix));
            Patch(h, typeof(LogObject), "OnLocaleChanged", new[] { typeof(UnityEngine.Localization.Locale) }, null, nameof(LogViewPostfix));
            Patch(h, typeof(LastSaveUIDisplay), "OnEnable", Type.EmptyTypes, null, nameof(LastSavePostfix));
        }

        private static void Patch(Harmony h, Type type, string name, Type[] args, string prefix, string postfix, string finalizer = null)
        {
            try
            {
                var m = AccessTools.Method(type, name, args);
                if (m == null) { Plugin.Log.LogWarning("InkPatches: " + type.Name + "." + name + " not found"); return; }
                h.Patch(m,
                    prefix: prefix != null ? new HarmonyMethod(typeof(InkPatches), prefix) : null,
                    postfix: postfix != null ? new HarmonyMethod(typeof(InkPatches), postfix) : null,
                    finalizer: finalizer != null ? new HarmonyMethod(typeof(InkPatches), finalizer) : null);
            }
            catch (Exception e) { Plugin.Log.LogError("InkPatches " + type.Name + "." + name + ": " + e); }
        }

        private static void Fail(string where, Exception e)
        {
            if (Failed.Add(where)) Plugin.Log.LogError("InkPatches." + where + ": " + e);
        }

        /// <summary>Pack of the locale selected right now (also valid inside SelectedLocaleChanged handlers).</summary>
        internal static LanguagePack Pack
        {
            get
            {
                try
                {
                    if (Plugin.StartupPack != null) return Plugin.StartupPack;
                    var selected = LocalizationSettings.SelectedLocaleAsync;
                    return selected.IsValid() && selected.IsDone ? Loc.PackFor(selected.Result) : Plugin.CurrentPack;
                }
                catch { return Plugin.CurrentPack; }
            }
        }

        private static InkMode Mode(BasicInkExample ink) => Modes.GetValue(ink, k => new InkMode { Original = k.DoIgnoreLocalizedText });

        private static void AwakePrefix(BasicInkExample __instance) => SetMode(__instance, Pack);

        private static void SetMode(BasicInkExample ink, LanguagePack pack)
        {
            var mode = Mode(ink);
            ink.DoIgnoreLocalizedText = pack == null && mode.Original;
        }

        internal static void SyncScene(LanguagePack pack)
        {
            foreach (var ink in Resources.FindObjectsOfTypeAll<BasicInkExample>())
                if (ink != null && ink.gameObject.scene.IsValid()) SetMode(ink, pack);
        }

        private static void RefreshPrefix(BasicInkExample __instance, bool advance, out bool __state)
        {
            var mode = Mode(__instance);
            __state = mode.Replay;
            mode.Replay = !advance || BasicInkExample._story?.canContinue == false;
        }

        private static void RefreshFinalizer(BasicInkExample __instance, bool __state) => Mode(__instance).Replay = __state;

        private static string FirstId(List<string> tags) =>
            tags != null && tags.Count > 0 && tags[0].StartsWith("id:", StringComparison.Ordinal) ? tags[0].Substring(3) : null;

        private static bool Skip(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return true;
            var t = text.Trim();
            return t == "repeat" || t == "KEEP_PREVIOUS" || t == ".";
        }

        // Same voice prefix the game adds in CreateContentView(name, text).
        private static string VoiceFor(string name)
        {
            if (string.IsNullOrEmpty(name) || name.Equals("You")) return "";
            return name != "MOM" && name != "???" ? "{voice a=2}" : "{voice a=1}";
        }

        // ------------------------------------------------------------ story line

        // text = line body (speaker already split off by the game, leading space kept); the voice prefix is added
        // later inside the method and the result goes to storyText.SetText -> Text Animator.
        private static void ContentPrefix(BasicInkExample __instance, string name, ref string text, out Line __state)
        {
            __state = null;
            try
            {
                var pack = Pack;
                var tags = BasicInkExample._story?.currentTags;
                var gameUsesEntry = !__instance.DoIgnoreLocalizedText && tags != null && tags.Count > 0 && tags[0] != "next";
                var id = gameUsesEntry && !Mode(__instance).Replay ? FirstId(tags) : null;
                var byId = id != null ? pack?.Lookup("Ink", id) : null;
                if (gameUsesEntry && (pack == null || (byId != null && HasStockInk(id)))) return;
                if (Skip(text)) return;
                var en = text;
                // Pack-only keys must not leave a live LocalizeStringEvent pointing at a
                // nonexistent English entry. Track the original body and feed the typewriter now.
                text = byId != null ? text.Substring(0, text.Length - text.TrimStart().Length) + byId : InkText.Apply(pack, text, "line");
                __state = new Line { En = en, Voice = VoiceFor(name), RestoreIgnore = gameUsesEntry };
                // A replay can carry a tag from a different Ink line. Unknown IDs and replays use
                // the translated body before SetText, not the game's missing/stale entry callback.
                if (gameUsesEntry) __instance.DoIgnoreLocalizedText = true;
            }
            catch (Exception e) { Fail("ContentPrefix", e); }
        }

        private static void ContentPostfix(BasicInkExample __instance, string text, Line __state)
        {
            try
            {
                if (__state == null || _storyTextRef == null) return;
                var t = _storyTextRef(__instance);
                if (t != null) Track(t, __state.Voice, __state.En, __state.Voice + text, true);
            }
            catch (Exception e) { Fail("ContentPostfix", e); }
        }

        private static void ContentFinalizer(BasicInkExample __instance, Line __state)
        {
            if (__state?.RestoreIgnore == true) __instance.DoIgnoreLocalizedText = false;
        }

        // ------------------------------------------------------------ choices

        private static string ChoiceId(string text)
        {
            var ink = BasicInkExample.instance;
            var story = BasicInkExample._story;
            if (ink == null || ink.DoIgnoreLocalizedText || story == null) return null;
            foreach (var c in story.currentChoices)
                if (InkText.ChoiceBody(c.text) == text && FirstId(c.tags) is string id) return id;
            return null;
        }

        // text = choice.text after the first '}' (trimmed); a choice with #id gets SetEntry right after this returns
        private static void ChoicePrefix(ref string text, out string __state)
        {
            __state = null;
            try
            {
                if (Skip(text)) return;
                var pack = Pack;
                var id = ChoiceId(text);
                if (id != null && pack?.Lookup("Ink", id) is string localized)
                {
                    // SetEntry in the caller attaches the persistent localizer. Seed the same
                    // translated label at construction, even if Unity defers its callback.
                    text = localized;
                    return;
                }
                __state = text;
                text = InkText.Apply(pack, text, "choice");
            }
            catch (Exception e) { Fail("ChoicePrefix", e); }
        }

        private static void ChoicePostfix(Button __result, string text, string __state)
        {
            try
            {
                if (__state == null || __result == null) return;
                var t = __result.GetComponentInChildren<TextMeshProUGUI>();
                if (t != null) Track(t, "", __state, text, false);
            }
            catch (Exception e) { Fail("ChoicePostfix", e); }
        }

        // ------------------------------------------------------------ language switch in a scene

        private static void Track(TMP_Text t, string voice, string en, string applied, bool story)
        {
            Lives.RemoveAll(l => l.T == null || l.T == t);
            if (Lives.Count > 64) Lives.RemoveAt(0);
            Lives.Add(new Live { T = t, Voice = voice ?? "", En = en, Applied = applied, Story = story });
            LiveIds.Clear();
            foreach (var l in Lives) LiveIds.Add(l.T.GetInstanceID());
        }

        /// <summary>Ours: the dialogue line / choice texts handled here (so Untranslated/TextFixer skip them).</summary>
        internal static bool IsTracked(TMP_Text t) => t != null && LiveIds.Contains(t.GetInstanceID());

        /// <summary>Locale changed: re-render the visible no-#id line and choices in the new language (English = original).</summary>
        internal static void Relocalize(LanguagePack pack)
        {
            try
            {
                Lives.RemoveAll(l => l.T == null);
                foreach (var l in Lives)
                {
                    if (l.T == null) continue;
                    // a choice with an id was taken over by its LocalizeStringEvent: not ours any more
                    if (!l.Story && l.T.text != l.Applied) continue;
                    string body;
                    if (pack == null) body = l.En;
                    else if (!InkText.TryTranslate(pack, l.En, out var tr)) body = l.En;
                    else body = l.En.Substring(0, l.En.Length - l.En.TrimStart().Length) + tr;
                    var want = l.Voice + body;
                    if (want == l.Applied) continue;
                    l.Applied = want;
                    if (l.T is TextMeshProUGUI ugui) ugui.SetText(want);
                    else l.T.text = want;
                }
                LiveIds.Clear();
                foreach (var l in Lives) LiveIds.Add(l.T.GetInstanceID());
            }
            catch (Exception e) { Fail("Relocalize", e); }
        }

        // ------------------------------------------------------------ dialogue log

        // The log keeps English (it is saved with ES3); remember the raw text (tags intact) for the view.
        private static bool HasStockInk(string id)
        {
            if (Loc.EnStrings == null) return false;
            foreach (var table in Loc.EnStrings)
                if (table.TableCollectionName == "Ink" && !string.IsNullOrEmpty(table.GetEntry(id)?.Value)) return true;
            return false;
        }

        private static bool AddTaggedLogPrefix(ConversationLog __instance, string name, string text)
        {
            try
            {
                // A pack-only ID works for dialogue, but writing that ID alone to a save would
                // make the journal entry unreadable in the unmodded game. Store the original body.
                if (string.IsNullOrEmpty(text) || Loc.EnStrings == null || Pack?.Lookup("Ink", text) == null) return true;
                if (HasStockInk(text)) return true;
                var raw = BasicInkExample._story?.currentText?.Trim();
                if (string.IsNullOrEmpty(raw)) return true;
                var colon = raw.IndexOf(": ", StringComparison.Ordinal);
                if (!string.IsNullOrEmpty(name) && colon > 0 && colon < 10) raw = raw.Substring(colon + 1);
                __instance.AddToLog(name, raw);
                return false;
            }
            catch (Exception e) { Fail("AddTaggedLogPrefix", e); return true; }
        }

        private static void AddToLogPrefix(string text) => Remember(text);
        private static void AddChoiceToLogPrefix(string text) => Remember(text);

        private static void Remember(string text)
        {
            try
            {
                if (string.IsNullOrEmpty(text)) return;
                var c = LogClean.Replace(text, "").Trim();
                if (c.Length > 0 && LogRaw.Count < 4000) LogRaw[c] = text;
            }
            catch (Exception e) { Fail("Remember", e); }
        }

        // After the game's own (synchronous for non-localized entries) ResolveTextCoroutine: replace the text of
        // entries without #id; for English nothing is touched.
        private static void LogViewPostfix(LogObject __instance)
        {
            try
            {
                var pack = Pack;
                if (pack == null || _logDataRef == null || __instance == null || !__instance.isActiveAndEnabled) return;
                var d = _logDataRef(__instance);
                if (d == null || !string.IsNullOrEmpty(d.TextLocalizedKey) || !string.IsNullOrEmpty(d.ChoiceLocalizedKey)) return;
                var isChoice = !string.IsNullOrEmpty(d.Choice);
                var src = d.Text ?? "";
                if (LogRaw.TryGetValue(src.Trim(), out var raw)) src = raw;
                if (isChoice) src = InkText.ChoiceBody(src);
                string body;
                if (InkText.TryTranslate(pack, src, out var tr)) body = InkText.Plain(tr);
                else
                {
                    body = LogClean.Replace(d.Text ?? "", "");
                    Untranslated.Ink(InkText.Norm(src), "log");
                }
                string text;
                if (isChoice)
                {
                    var kw = pack.Lookup("Keywords", d.Choice) ?? d.Choice;
                    text = "<b>[" + kw + "]</b> " + body;
                }
                else text = body;
                if (__instance.text != null && __instance.text.text != text)
                {
                    __instance.text.text = text;
                    LayoutRebuilder.ForceRebuildLayoutImmediate((RectTransform)__instance.transform);
                }
                if (!d.IsLocalized && !string.IsNullOrEmpty(d.Speaker) && __instance.nameLSE != null)
                {
                    // like the game's localized entries / dialogue name plate: speaker name through the table
                    __instance.nameLSE.enabled = true;
                    __instance.nameLSE.SetEntry(d.Speaker);
                }
            }
            catch (Exception e) { Fail("LogViewPostfix", e); }
        }

        // ------------------------------------------------------------ Last save

        // "Last save: N mins/hours/days ago" -> strings.json static prefix + "formats" plural forms. English: untouched.
        private static void LastSavePostfix(LastSaveUIDisplay __instance)
        {
            try
            {
                var pack = Pack;
                if (pack == null || __instance == null) return;
                var t = __instance.GetComponent<TMP_Text>();
                var pre = __instance.TextPrefix ?? "";
                if (t == null || string.IsNullOrEmpty(t.text) || !t.text.StartsWith(pre, StringComparison.Ordinal)) return;
                var rest = t.text.Substring(pre.Length);
                if (!pack.Static.TryGetValue(pre, out var prefix) && !pack.Static.TryGetValue("Last save: ", out prefix))
                {
                    if (!pack.Static.TryGetValue("Last Save", out var lbl)) return;
                    prefix = lbl + ": ";
                }
                string tail;
                var m = Ago.Match(rest);
                if (m.Success)
                {
                    var key = m.Groups[2].Value + "_ago";
                    if (!pack.Formats.ContainsKey(key)) return;
                    tail = InkText.Format(pack, key, long.Parse(m.Groups[1].Value), rest);
                }
                else if (!pack.Static.TryGetValue(rest, out tail)) return;
                var res = prefix + tail;
                t.text = res;
                TextFixer.MarkOwn(t, pre + rest, res);
            }
            catch (Exception e) { Fail("LastSavePostfix", e); }
        }
    }
}
