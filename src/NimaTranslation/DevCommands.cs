using System;
using System.Collections;
using System.Collections.Generic;
using HarmonyLib;
using System.IO;
using System.Linq;
using System.Text;
using BepInEx;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace NimaTranslation
{
    /// <summary>
    /// Optional test driver (config [Debug] CommandFile=true, off by default): executes commands from
    /// BepInEx/NimaTranslation-cmd.txt so the mod can be tested without touching the user's mouse/keyboard.
    /// Output goes to BepInEx/NimaTranslation-dev.log.
    /// </summary>
    internal static class DevCommands
    {
        private static float _next;
        private static string CmdPath => Path.Combine(Paths.BepInExRootPath, "NimaTranslation-cmd.txt");
        private static string OutPath => Path.Combine(Paths.BepInExRootPath, "NimaTranslation-dev.log");

        private static readonly Queue<string> Pending = new Queue<string>();
        private static float _resumeAt;

        private static string _saveSandbox;
        private static string _watchText = "Title Screen Options";
        private static bool _watchDiaries;
        private static string _previousFrame;
        private static int _watchUntil = int.MaxValue;

        internal static void InstallDiagnostics(Harmony h)
        {
            var marker = Path.Combine(Paths.BepInExRootPath, "NimaTranslation-qa-saves.txt");
            if (!File.Exists(marker)) return;
            var type = AccessTools.TypeByName("ES3Settings");
            var getter = type != null ? AccessTools.PropertyGetter(type, "FullPath") : null;
            if (getter == null) { Out("QA sandbox NOT installed (no FullPath getter)"); return; }
            _saveSandbox = File.ReadAllText(marker).Trim();
            if (!Directory.Exists(_saveSandbox)) throw new DirectoryNotFoundException(_saveSandbox);
            h.Patch(getter, postfix: new HarmonyMethod(typeof(DevCommands), nameof(SandboxPathPostfix)));
            Out("QA save sandbox: " + _saveSandbox);
        }

        private static void SandboxPathPostfix(ref string __result)
        {
            var from = Application.persistentDataPath.Replace('\\', '/') + "/";
            var normalized = __result?.Replace('\\', '/');
            if (normalized != null && normalized.StartsWith(from, StringComparison.OrdinalIgnoreCase))
                __result = Path.Combine(_saveSandbox, normalized.Substring(from.Length));
        }

        internal static IEnumerator WatchFrames()
        {
            var end = new WaitForEndOfFrame();
            while (true)
            {
                yield return end;
                if (Time.frameCount > _watchUntil || (_watchText == null && !_watchDiaries)) continue;
                var list = new List<string>();
                if (_watchText != null)
                {
                    foreach (var t in Active<TMP_Text>())
                    {
                        var path = PathOf(t.transform);
                        if (path.IndexOf(_watchText, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        if (t.canvasRenderer.GetAlpha() <= 0.001f || t.canvasRenderer.cull || string.IsNullOrWhiteSpace(t.text)) continue;
                        list.Add(t.name + "='" + Untranslated.Escape(t.text) + "'");
                    }
                }
                if (_watchDiaries)
                    foreach (var d in Active<DiaryController>())
                        if (d.diary != null && d.diary.enabled && d.diary.color.a > 0.001f)
                            list.Add(d.name + "='" + d.diary.sprite?.name + "'");
                if (list.Count == 0) { _previousFrame = null; continue; }
                list.Sort(StringComparer.Ordinal);
                var payload = (Plugin.StartupCovered ? " covered " : " visible ") + string.Join(" | ", list);
                if (payload == _previousFrame) continue;
                _previousFrame = payload;
                Out("FRAME " + Time.frameCount + payload);
            }
        }

        internal static void Tick()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 0.25f;
            Application.runInBackground = true;
            if (File.Exists(CmdPath))
            {
                try
                {
                    foreach (var l in File.ReadAllLines(CmdPath, Encoding.UTF8)) Pending.Enqueue(l);
                    File.Delete(CmdPath);
                }
                catch { }
            }
            while (Pending.Count > 0 && Time.unscaledTime >= _resumeAt)
            {
                var line = Pending.Dequeue().Trim();
                if (line.Length == 0 || line.StartsWith("#")) continue;
                if (line.StartsWith("sleep "))
                {
                    _resumeAt = Time.unscaledTime + float.Parse(line.Substring(6), System.Globalization.CultureInfo.InvariantCulture);
                    continue;
                }
                if (line.StartsWith("repeat "))
                {
                    // repeat <n> <cmd> [| <cmd> ...]
                    var p = line.Split(new[] { ' ' }, 3);
                    var n = int.Parse(p[1]);
                    var rest = new List<string>(Pending);
                    Pending.Clear();
                    for (var i = 0; i < n; i++) foreach (var c in p[2].Split('|')) Pending.Enqueue(c.Trim());
                    foreach (var r in rest) Pending.Enqueue(r);
                    continue;
                }
                try { Out("> " + line); Exec(line); }
                catch (Exception e) { Out("ERROR " + e); }
            }
        }

        private static void Out(string s)
        {
            try { File.AppendAllText(OutPath, DateTime.Now.ToString("HH:mm:ss ") + s + "\n", Encoding.UTF8); } catch { }
        }

        private static string PathOf(Transform t)
        {
            var sb = new StringBuilder(t.name);
            for (var p = t.parent; p != null; p = p.parent) sb.Insert(0, p.name + "/");
            return sb.ToString();
        }

        private static IEnumerable<T> Active<T>() where T : Component
        {
            return UnityEngine.Object.FindObjectsOfType<T>().Where(c => c != null && c.gameObject.activeInHierarchy);
        }

        private static T Find<T>(string sub) where T : Component
        {
            var all = Active<T>().ToList();
            return all.FirstOrDefault(c => PathOf(c.transform).EndsWith(sub, StringComparison.OrdinalIgnoreCase))
                ?? all.FirstOrDefault(c => PathOf(c.transform).IndexOf(sub, StringComparison.OrdinalIgnoreCase) >= 0)
                ?? all.FirstOrDefault(c => { var t = c.GetComponentInChildren<TMP_Text>(); return t != null && t.text.Trim().Equals(sub, StringComparison.OrdinalIgnoreCase); });
        }

        private static void Exec(string line)
        {
            var sp = line.IndexOf(' ');
            var cmd = sp < 0 ? line : line.Substring(0, sp);
            var arg = sp < 0 ? "" : line.Substring(sp + 1).Trim();
            switch (cmd.ToLowerInvariant())
            {
                case "watch":
                    _watchText = arg == "diaries" || arg == "off" ? null : arg;
                    _watchDiaries = arg == "diaries";
                    _previousFrame = null;
                    _watchUntil = Time.frameCount + 1800;
                    break;
                case "diaries":
                    foreach (var diary in Resources.FindObjectsOfTypeAll<DiaryController>().Where(d => d && d.gameObject.scene.IsValid()))
                    {
                        Out("  " + PathOf(diary.transform) + " active=" + diary.gameObject.activeInHierarchy + " sprite=" + diary.diary?.sprite?.name + " alpha=" + diary.diary?.color.a);
                        if (arg == "hide" && diary.isActiveAndEnabled) diary.FadeOut();
                        if (arg.Length != 0 && (diary.diary?.sprite?.name == arg || diary.diary?.sprite?.name == arg + " (ru)"))
                        {
                            for (var t = diary.transform; t != null; t = t.parent) t.gameObject.SetActive(true);
                            diary.FadeIn();
                        }
                    }
                    break;
                case "list":
                    foreach (var s in Active<Selectable>())
                    {
                        var t = s.GetComponentInChildren<TMP_Text>();
                        Out(string.Format("  [{0}] {1} '{2}' interactable={3}", s.GetType().Name, PathOf(s.transform),
                            t != null ? t.text.Replace("\n", " ") : "", s.IsInteractable()));
                    }
                    break;
                case "texts":
                    foreach (var t in Active<TMP_Text>())
                    {
                        if (arg.Length > 0 && PathOf(t.transform).IndexOf(arg, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var txt = t.text ?? "";
                        Out(string.Format("  {0} font={1} size={2} auto={3} '{4}'", PathOf(t.transform), t.font != null ? t.font.name : "null",
                            t.fontSize, t.enableAutoSizing, txt.Length > 80 ? txt.Substring(0, 80).Replace("\n", " ") : txt.Replace("\n", " ")));
                    }
                    break;
                case "click":
                    {
                        var s = Find<Selectable>(arg);
                        if (s == null) { Out("  not found"); break; }
                        Out("  clicking " + PathOf(s.transform));
                        var ev = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
                        if (!ExecuteEvents.Execute(s.gameObject, ev, ExecuteEvents.pointerClickHandler))
                            ExecuteEvents.Execute(s.gameObject, new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
                        break;
                    }
                case "hover":
                    {
                        var s = Find<Selectable>(arg);
                        if (s == null) { Out("  not found"); break; }
                        var ev = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
                        ExecuteEvents.Execute(s.gameObject, ev, ExecuteEvents.pointerEnterHandler);
                        if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(s.gameObject);
                        Out("  hover " + PathOf(s.transform));
                        break;
                    }
                case "showdropdown":
                    {
                        var d = Find<TMP_Dropdown>(arg);
                        if (d == null) { Out("  not found"); break; }
                        d.Show();
                        Out("  options: " + string.Join(" | ", d.options.Select(o => o.text).ToArray()) + "; value=" + d.value);
                        break;
                    }
                case "dropdown":
                    {
                        // dropdown <index> <path-substring>
                        var p = arg.Split(new[] { ' ' }, 2);
                        var d = Find<TMP_Dropdown>(p.Length > 1 ? p[1] : "Dropdown - Language");
                        if (d == null) { Out("  not found"); break; }
                        d.Hide();
                        d.value = int.Parse(p[0]);
                        Out("  set " + PathOf(d.transform) + " = " + d.value + " (" + d.options[d.value].text + ")");
                        break;
                    }
                case "hidedropdown":
                    foreach (var d in Active<TMP_Dropdown>()) d.Hide();
                    break;
                case "shot":
                    {
                        var f = arg.Length > 0 ? arg : Path.Combine(Paths.BepInExRootPath, "nimatranslation-shot.png");
                        ScreenCapture.CaptureScreenshot(f);
                        Out("  screenshot -> " + f);
                        break;
                    }
                case "reload":
                    Plugin.Instance.Reload();
                    break;
                case "locale":
                    {
                        var l = UnityEngine.Localization.Settings.LocalizationSettings.AvailableLocales.Locales.FirstOrDefault(x => x.Identifier.Code == arg);
                        if (l != null) UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale = l;
                        Out("  locale " + (l != null ? "set" : "not found"));
                        break;
                    }
                case "lookup":
                    {
                        // lookup <table> <key>
                        var p = arg.Split(new[] { ' ' }, 2);
                        var db = UnityEngine.Localization.Settings.LocalizationSettings.StringDatabase;
                        var loc = UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale;
                        var byName = db.GetTable(p[0], loc);
                        Out("  by name: table=" + (byName != null ? byName.name + "/" + byName.LocaleIdentifier.Code : "null")
                            + " entry=" + (byName?.GetEntry(p[1])?.Value ?? "null"));
                        if (byName != null)
                        {
                            var guid = byName.SharedData.TableCollectionNameGuid;
                            var byGuid = db.GetTable(guid, loc);
                            Out("  by guid " + guid + ": table=" + (byGuid != null ? byGuid.name + "/" + byGuid.LocaleIdentifier.Code : "null")
                                + " entry=" + (byGuid?.GetEntry(p[1])?.Value ?? "null"));
                            Out("  GetLocalizedString(guid): " + db.GetLocalizedString(guid, p[1], loc));
                        }
                        break;
                    }
                case "lse":
                    foreach (var e in Active<UnityEngine.Localization.Components.LocalizeStringEvent>())
                    {
                        if (arg.Length > 0 && PathOf(e.transform).IndexOf(arg, StringComparison.OrdinalIgnoreCase) < 0) continue;
                        var sr = e.StringReference;
                        Out(string.Format("  {0} table={1} entry={2} empty={3} text='{4}'", PathOf(e.transform), sr.TableReference, sr.TableEntryReference,
                            sr.IsEmpty, e.GetComponent<TMP_Text>()?.text));
                    }
                    break;
                case "locstate":
                    {
                        var ls = UnityEngine.Localization.Settings.LocalizationSettings.Instance;
                        var bf = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
                        var sel = (UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<UnityEngine.Localization.Locale>)typeof(UnityEngine.Localization.Settings.LocalizationSettings).GetField("m_SelectedLocaleAsync", bf).GetValue(ls);
                        var init = (UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<UnityEngine.Localization.Settings.LocalizationSettings>)typeof(UnityEngine.Localization.Settings.LocalizationSettings).GetField("m_InitializingOperationHandle", bf).GetValue(ls);
                        Out("  selected: valid=" + sel.IsValid() + (sel.IsValid() ? " done=" + sel.IsDone + " code=" + (sel.Result != null ? sel.Result.Identifier.Code + " #" + sel.Result.GetInstanceID() : "null") : ""));
                        Out("  init: valid=" + init.IsValid() + (init.IsValid() ? " status=" + init.Status + " done=" + init.IsDone + " pct=" + init.PercentComplete : ""));
                        foreach (var db in new object[] { UnityEngine.Localization.Settings.LocalizationSettings.StringDatabase, UnityEngine.Localization.Settings.LocalizationSettings.AssetDatabase })
                        {
                            var pre = (UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle)db.GetType().GetProperty("PreloadOperation").GetValue(db);
                            var ops = db.GetType().GetProperty("TableOperations", bf).GetValue(db) as System.Collections.IDictionary;
                            var sb = new StringBuilder();
                            foreach (System.Collections.DictionaryEntry kv in ops)
                            {
                                var h = kv.Value;
                                var valid = (bool)h.GetType().GetMethod("IsValid").Invoke(h, null);
                                sb.Append(kv.Key).Append(valid ? "=" + h.GetType().GetProperty("Status").GetValue(h) : "=INVALID").Append("; ");
                            }
                            Out("  " + db.GetType().Name + ": preload " + pre.Status + "/" + pre.IsDone + " " + pre.DebugName + " ops[" + ops.Count + "] " + sb);
                            if (!pre.IsDone)
                            {
                                var deps = new List<UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle>();
                                try { pre.GetDependencies(deps); } catch { }
                                foreach (var d in deps) Out("    dep " + (d.IsValid() ? d.Status + "/" + d.IsDone + " " + d.PercentComplete + " " + d.DebugName : "INVALID"));
                                var cur = pre.GetType().GetProperty("CurrentOperation", bf);
                                var inner = typeof(UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle).GetProperty("InternalOp", bf);
                                var op = inner != null ? inner.GetValue(pre) : null;
                                if (op != null)
                                {
                                    var cp = op.GetType().GetProperty("CurrentOperation", bf);
                                    var cv = cp != null ? cp.GetValue(op) : null;
                                    if (cv is UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle ch)
                                        Out("    current " + (ch.IsValid() ? ch.Status + "/" + ch.IsDone + " " + ch.PercentComplete + " " + ch.DebugName : "INVALID"));
                                    var deps2 = new List<UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle>();
                                    if (cv is UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle ch2 && ch2.IsValid())
                                    {
                                        try { ch2.GetDependencies(deps2); } catch { }
                                        foreach (var d in deps2) Out("      cdep " + (d.IsValid() ? d.Status + "/" + d.IsDone + " " + d.DebugName : "INVALID"));
                                    }
                                }
                            }
                        }
                        foreach (var l in UnityEngine.Localization.Settings.LocalizationSettings.AvailableLocales.Locales)
                            Out("  locale " + l.Identifier.Code + " #" + l.GetInstanceID() + " " + l.name);
                        {
                            var aops = (System.Collections.Generic.Dictionary<(UnityEngine.Localization.LocaleIdentifier, string), UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle<UnityEngine.Localization.Tables.AssetTable>>)
                                typeof(UnityEngine.Localization.Settings.LocalizedAssetDatabase).GetProperty("TableOperations", bf).GetValue(UnityEngine.Localization.Settings.LocalizationSettings.AssetDatabase);
                            var seen = new HashSet<UnityEngine.Localization.Tables.AssetTable>();
                            foreach (var h in aops.Values)
                            {
                                if (!h.IsValid() || h.Result == null || !seen.Add(h.Result)) continue;
                                var tb = h.Result;
                                var pf = typeof(UnityEngine.Localization.Tables.AssetTable).GetField("m_PreloadOperationHandle", bf);
                                var pv = (UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle?)pf.GetValue(tb);
                                Out("   table " + tb.name + " #" + tb.GetInstanceID() + " cachedEn=" + (Loc.EnAssets != null && Loc.EnAssets.Contains(tb))
                                    + " preload=" + (pv.HasValue ? (pv.Value.IsValid() ? pv.Value.Status + "/" + pv.Value.IsDone : "INVALID") : "none"));
                                var apf = typeof(UnityEngine.Localization.Tables.AssetTableEntry).GetProperty("AsyncOperation", bf);
                                foreach (UnityEngine.Localization.Tables.AssetTableEntry en in tb.Values)
                                {
                                    var ov = (UnityEngine.ResourceManagement.AsyncOperations.AsyncOperationHandle?)apf.GetValue(en);
                                    if (!ov.HasValue) continue;
                                    var eh = ov.Value;
                                    Out("     entry " + en.KeyId + " guid=" + en.Guid + " " + (eh.IsValid() ? eh.Status + "/" + eh.IsDone + " " + eh.DebugName : "INVALID"));
                                }
                            }
                        }
                        break;
                    }
                case "refresh":
                    foreach (var e in Active<UnityEngine.Localization.Components.LocalizeStringEvent>()) e.RefreshString();
                    break;
                case "dumpstatic":
                    {
                        // every TMP text (also inactive) in loaded scenes that is not driven by a LocalizeStringEvent
                        var f = arg.Length > 0 ? arg : Path.Combine(Paths.BepInExRootPath, "NimaTranslation-static-dump.txt");
                        var n = 0;
                        using (var w = new StreamWriter(f, true, new UTF8Encoding(false)))
                            foreach (var t in Resources.FindObjectsOfTypeAll<TMP_Text>())
                            {
                                if (t == null || !t.gameObject.scene.IsValid()) continue;
                                var lse = t.GetComponent<UnityEngine.Localization.Components.LocalizeStringEvent>();
                                if (lse != null && !lse.StringReference.IsEmpty) continue;
                                if (string.IsNullOrEmpty(t.text)) continue;
                                w.WriteLine(t.gameObject.scene.name + ":" + PathOf(t.transform) + "\t" + t.text.Replace("\n", "\\n"));
                                n++;
                            }
                        Out("  " + n + " texts -> " + f);
                        break;
                    }
                case "type":
                    {
                        // type <text>  -> first active TMP_InputField
                        var inp = Active<TMP_InputField>().FirstOrDefault();
                        if (inp == null) { Out("  no input field"); break; }
                        inp.text = arg;
                        inp.onValueChanged.Invoke(arg);
                        Out("  typed into " + PathOf(inp.transform));
                        break;
                    }
                case "addwords":
                    {
                        // addwords <English key>, <English key>  -> library (+ brain), like the game's DebugAddWords
                        if (WordBank.Instance == null) { Out("  no WordBank (not in MainScene)"); break; }
                        foreach (var w in arg.Split(',').Select(x => x.Trim()).Where(x => x.Length > 0))
                        {
                            var lib = WordBank.Instance.tryAdd(w);
                            var brain = false;
                            try { if (BrainTracker.instance != null) { BrainTracker.instance.tryAdd(w); brain = true; } }
                            catch (Exception e) { Out("  brain " + w + ": " + e.GetType().Name); }
                            Out("  " + w + " library=" + lib + " brain=" + brain);
                        }
                        break;
                    }
                case "fonttest":
                    {
                        // overlay with one line per loaded game font asset, Cyrillic sample (tests fallbacks)
                        var old = GameObject.Find("NimaTranslation FontTest");
                        if (old != null) { UnityEngine.Object.Destroy(old); if (arg == "off") break; }
                        var go = new GameObject("NimaTranslation FontTest");
                        var canvas = go.AddComponent<Canvas>();
                        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
                        canvas.sortingOrder = 32000;
                        var bg = new GameObject("bg").AddComponent<Image>();
                        bg.transform.SetParent(go.transform, false);
                        bg.color = new Color(0, 0, 0, 0.92f);
                        var bgr = bg.rectTransform; bgr.anchorMin = Vector2.zero; bgr.anchorMax = Vector2.one; bgr.offsetMin = bgr.offsetMax = Vector2.zero;
                        var fonts = Resources.FindObjectsOfTypeAll<TMP_FontAsset>()
                            .Where(f => f != null && f.name.IndexOf("NimaTranslation", StringComparison.Ordinal) < 0)
                            .GroupBy(f => f.name).Select(g => g.First()).OrderBy(f => f.name).ToList();
                        var y = -20f;
                        var sample = arg.Length > 0 ? arg : "Съешь же ещё этих мягких французских булок, да выпей чаю! ЁЖ ЩИ Ю Я";
                        foreach (var f in fonts)
                        {
                            var t = new GameObject(f.name).AddComponent<TextMeshProUGUI>();
                            t.transform.SetParent(go.transform, false);
                            t.font = f;
                            t.fontSize = 34;
                            t.enableWordWrapping = false;
                            t.color = Color.white;
                            t.text = "<size=60%><color=#7fd>" + f.name + ":</color></size>  " + sample;
                            var r = t.rectTransform;
                            r.anchorMin = new Vector2(0, 1); r.anchorMax = new Vector2(1, 1); r.pivot = new Vector2(0, 1);
                            r.sizeDelta = new Vector2(-40, 50); r.anchoredPosition = new Vector2(20, y);
                            y -= 52f;
                        }
                        Out("  fonts: " + string.Join(", ", fonts.Select(f => f.name).ToArray()));
                        break;
                    }
                case "searchstate":
                    {
                        var mgr = ConceptSearchTermsManager.Instance;
                        if (mgr == null) { Out("  no manager"); break; }
                        var tr = HarmonyLib.Traverse.Create(mgr);
                        var cur = tr.Field("_currentLanguage").GetValue<UnityEngine.Localization.Locale>();
                        var cache = tr.Field("_currentLocaleSearchTerms").GetValue() as System.Collections.IDictionary;
                        Out("  manager locale=" + (cur != null ? cur.Identifier.Code : "null") + " cached=" + (cache != null ? cache.Count.ToString() : "null")
                            + " keys in data=" + string.Join(",", mgr.ConceptSearchTermsData?.ConceptSearchTermsByLocale?.Keys.ToArray() ?? new string[0]));
                        var p = arg.Split(new[] { ' ' }, 2);
                        if (p.Length == 2) Out("  IsMatch(" + p[0] + ", " + p[1] + ") = " + ConceptSearchTermsManager.IsMatch(p[0], p[1].ToUpperInvariant()));
                        break;
                    }
                case "timescale":
                    Time.timeScale = float.Parse(arg, System.Globalization.CultureInfo.InvariantCulture);
                    break;
                case "knot":
                    {
                        // knot <ink path>  -> jump the story (e.g. DrawEmotion1, Day4Start) and show its first line
                        var ink = BasicInkExample.instance;
                        var story = BasicInkExample._story;
                        if (ink == null || story == null) { Out("  no story (not in MainScene)"); break; }
                        story.ChoosePathString(arg);
                        ink.setOn(true);
                        ink.RefreshView();
                        Out("  at " + story.state.currentPathString + " canContinue=" + story.canContinue + " choices=" + story.currentChoices.Count);
                        break;
                    }
                case "inkvar":
                    {
                        // inkvar <name> <value>  -> story.variablesState[name] = value (true/false and integers are parsed, else string)
                        var story = BasicInkExample._story;
                        if (story == null) { Out("  no story"); break; }
                        var p = arg.Split(new[] { ' ' }, 2);
                        if (p.Length < 2) { Out("  value of " + p[0] + " = " + story.variablesState[p[0]]); break; }
                        object val = p[1];
                        if (p[1] == "true") val = true;
                        else if (p[1] == "false") val = false;
                        else if (int.TryParse(p[1], out var iv)) val = iv;
                        story.variablesState[p[0]] = val;
                        Out("  " + p[0] + " = " + story.variablesState[p[0]]);
                        break;
                    }
                case "continue":
                    {
                        var ink = BasicInkExample.instance;
                        if (ink == null || BasicInkExample._story == null) { Out("  no story"); break; }
                        ink.RefreshView(arg != "noadvance");
                        break;
                    }
                case "inkstate":
                    {
                        var ink = BasicInkExample.instance;
                        var story = BasicInkExample._story;
                        if (ink == null || story == null) { Out("  no story"); break; }
                        Out("  path=" + story.state.currentPathString + " canContinue=" + story.canContinue + " ignoreLocalized=" + ink.DoIgnoreLocalizedText
                            + " tags=[" + string.Join(",", story.currentTags.ToArray()) + "]");
                        Out("  lastText='" + ink.lastText + "'");
                        var st = HarmonyLib.Traverse.Create(ink).Field("storyText").GetValue<TextMeshProUGUI>();
                        Out("  storyText='" + (st != null ? st.text : "null") + "'");
                        foreach (var c in story.currentChoices)
                            Out("  choice " + c.index + " '" + c.text + "' tags=[" + (c.tags != null ? string.Join(",", c.tags.ToArray()) : "") + "]");
                        break;
                    }
                case "logdump":
                    {
                        // logdump [n]  -> data behind the dialogue log entries (localized keys, raw text, shown text)
                        var n = arg.Length > 0 ? int.Parse(arg) : 15;
                        var f = HarmonyLib.AccessTools.Field(typeof(LogObject), "_logData");
                        foreach (var lo in Resources.FindObjectsOfTypeAll<LogObject>().Where(x => x != null && x.gameObject.scene.IsValid()).Take(n))
                        {
                            var d = f.GetValue(lo) as LogData;
                            if (d == null) { Out("  " + lo.name + " (no data)"); continue; }
                            Out(string.Format("  active={0} loc={1} speaker='{2}'/'{3}' choice='{4}'/'{5}' text='{6}'/'{7}' shown='{8}'",
                                lo.isActiveAndEnabled, d.IsLocalized, d.Speaker, d.SpeakerLocalizedKey, d.Choice, d.ChoiceLocalizedKey,
                                d.Text, d.TextLocalizedKey, lo.text != null ? lo.text.text : "null"));
                        }
                        break;
                    }
                case "fusion":
                    {
                        // fusion <substring>  -> fusion table entries (key = a+b, value = result words) containing it (exact, quoted)
                        var dict = HarmonyLib.Traverse.Create(typeof(FusionManager)).Field("fusionResults").GetValue() as Dictionary<string, string>;
                        if (dict == null) { Out("  no fusion table"); break; }
                        foreach (var kv in dict.Where(kv => kv.Key.Contains(arg) || kv.Value.Contains(arg)).Take(30))
                            Out("  '" + kv.Key + "' -> '" + kv.Value + "'");
                        break;
                    }
                case "words":
                    {
                        // words <substring>  -> word bank entries (exact, quoted)
                        var wb = WordBank.Instance;
                        if (wb == null) { Out("  no word bank"); break; }
                        foreach (var w in wb.bank.Where(w => w.word.IndexOf(arg, StringComparison.OrdinalIgnoreCase) >= 0).Take(30))
                            Out("  '" + w.word + "' [" + string.Join(",", w.category.ToArray()) + "]");
                        break;
                    }
                case "raycast":
                    {
                        // raycast <path-substring>  -> what a real mouse click at the centre of that object would hit (top first)
                        var s = Find<RectTransform>(arg);
                        if (s == null || EventSystem.current == null) { Out("  not found"); break; }
                        var canvas = s.GetComponentInParent<Canvas>();
                        var cam = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
                        var pos = RectTransformUtility.WorldToScreenPoint(cam, s.TransformPoint(s.rect.center));
                        var hits = new List<RaycastResult>();
                        EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = pos }, hits);
                        Out("  " + PathOf(s) + " at " + pos + ": " + hits.Count + " hits");
                        foreach (var h in hits.Take(6)) Out("    " + PathOf(h.gameObject.transform));
                        break;
                    }
                case "lastsave":
                    foreach (var ls in Resources.FindObjectsOfTypeAll<LastSaveUIDisplay>())
                    {
                        if (ls == null || !ls.gameObject.scene.IsValid()) continue;
                        if (ls.isActiveAndEnabled) { ls.enabled = false; ls.enabled = true; }
                        Out("  " + PathOf(ls.transform) + " active=" + ls.isActiveAndEnabled + " prefix='" + ls.TextPrefix + "' text='" + ls.GetComponent<TMP_Text>()?.text + "'");
                    }
                    break;
                default:
                    Out("  unknown command");
                    break;
            }
        }
    }
}
