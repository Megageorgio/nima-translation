using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.Localization.Components;
using UnityEngine.UI;

namespace NimaTranslation
{
    /// <summary>
    /// Menu rows whose label sits "inside" a fish (pause menu): sibling images Tail and Head, placed for the
    /// English word and moved by the row's Animator on hover (Button transition = Animation). A longer
    /// translation runs under them, so after the Animator has written its positions (LateUpdate) we scale
    /// the horizontal offsets so the fish ends at the edges of the translated word, keeping the original gap.
    /// </summary>
    internal static class MenuFish
    {
        private class Part
        {
            public RectTransform Rt;
            public float Last = float.NaN; // what we wrote last frame
            public float Applied = 1f;     // scale contained in Last
        }

        private class Row
        {
            public TMP_Text Text;
            public Part Tail, Head;
            public float HeadX;            // prefab offset of the head (tail is symmetric)
            public float Gap;              // prefab distance word edge -> fish part
            public string ForText;
            public float Scale = 1f;
        }

        private static readonly Dictionary<int, Row> Rows = new Dictionary<int, Row>();
        private static readonly HashSet<int> Skip = new HashSet<int>();
        private static bool _warned;
        private const float FallbackGap = 45f;

        internal static bool Any => Rows.Count > 0;

        /// <summary>Label text changed (or periodic pass): recompute the scale for its row.</summary>
        internal static void Adjust(TMP_Text t, LanguagePack pack)
        {
            if (t == null || pack == null) return;
            try
            {
                var id = t.GetInstanceID();
                if (Skip.Contains(id)) return;
                if (!Rows.TryGetValue(id, out var row))
                {
                    row = Build(t);
                    if (row == null) { Skip.Add(id); return; }
                    Rows[id] = row;
                }
                var s = t.text;
                if (string.IsNullOrEmpty(s) || s == row.ForText) return;
                row.ForText = s;
                var half = Width(t, s) * 0.5f;
                var en = English(t);
                var enHalf = en != null ? Width(t, en) * 0.5f : row.HeadX - row.Gap;
                if (half <= enHalf + 0.5f) { row.Scale = 1f; return; }
                var want = half + row.Gap;
                var limit = t.rectTransform.rect.width * 0.5f - 24f;
                if (limit > 24f && want > limit) want = limit;
                row.Scale = Mathf.Max(1f, want / row.HeadX);
            }
            catch (Exception e) { Warn(e); }
        }

        /// <summary>Every frame after the Animator: apply the scale to the animated offsets.</summary>
        internal static void LateTick()
        {
            if (Rows.Count == 0) return;
            List<int> dead = null;
            foreach (var kv in Rows)
            {
                var row = kv.Value;
                try
                {
                    if (row.Text == null || row.Tail.Rt == null || row.Head.Rt == null) { (dead ?? (dead = new List<int>())).Add(kv.Key); continue; }
                    if (!row.Text.isActiveAndEnabled) continue;
                    Apply(row.Tail, row.Scale);
                    Apply(row.Head, row.Scale);
                }
                catch (Exception e) { Warn(e); }
            }
            if (dead != null) foreach (var id in dead) Rows.Remove(id);
        }

        private static void Apply(Part p, float scale)
        {
            var pos = p.Rt.anchoredPosition;
            float baseX;
            if (!float.IsNaN(p.Last) && Mathf.Abs(pos.x - p.Last) < 0.001f)
            {
                // nobody moved it since our write: same base, maybe a new scale
                if (Mathf.Abs(p.Applied - scale) < 0.0001f) return;
                baseX = p.Last / p.Applied;
            }
            else baseX = pos.x; // the Animator (or the prefab) wrote a fresh value
            var x = baseX * scale;
            p.Rt.anchoredPosition = new Vector2(x, pos.y);
            p.Last = x;
            p.Applied = scale;
        }

        private static Row Build(TMP_Text t)
        {
            var parent = t.transform.parent;
            if (parent == null) return null;
            var tail = Find(parent, "Tail");
            var head = Find(parent, "Head");
            if (tail == null || head == null) return null;
            var hx = head.anchoredPosition.x;
            var tx = tail.anchoredPosition.x;
            if (hx <= 1f || tx >= -1f || Mathf.Abs(tx + hx) > 2f) return null; // not the symmetric fish pair
            var en = English(t);
            var gap = en != null ? hx - Width(t, en) * 0.5f : FallbackGap;
            if (gap < 4f || gap > hx) gap = Mathf.Min(FallbackGap, hx);
            return new Row { Text = t, Tail = new Part { Rt = tail }, Head = new Part { Rt = head }, HeadX = hx, Gap = gap };
        }

        private static RectTransform Find(Transform parent, string name)
        {
            for (var i = 0; i < parent.childCount; i++)
            {
                var c = parent.GetChild(i);
                if (string.Equals(c.name, name, StringComparison.OrdinalIgnoreCase) && c.GetComponent<Image>() != null)
                    return c as RectTransform;
            }
            return null;
        }

        private static float Width(TMP_Text t, string s)
        {
            if (string.IsNullOrEmpty(s)) return 0f;
            try
            {
                var w = t.GetPreferredValues(s, 0f, 0f).x;
                var rect = t.rectTransform.rect.width;
                return rect > 4f && w > rect ? rect : w;
            }
            catch { return 0f; }
        }

        /// <summary>English of the label: our own replacement, or the English entry of the row's LocalizeStringEvent.</summary>
        private static string English(TMP_Text t)
        {
            var own = TextFixer.EnglishOf(t);
            if (own != null) return own;
            var en = Loc.EnglishForLocalizedText(t);
            if (en != null) return en;
            var lse = t.GetComponentInParent<LocalizeStringEvent>();
            return lse != null ? Loc.EnglishForLocalizedText(lse) : null;
        }

        private static void Warn(Exception e)
        {
            if (_warned) return;
            _warned = true;
            Plugin.Log.LogWarning("MenuFish: " + e);
        }

        /// <summary>Language switch away from us: undo our scaling.</summary>
        internal static void Restore()
        {
            foreach (var row in Rows.Values)
            {
                try
                {
                    row.Scale = 1f;
                    if (row.Tail.Rt != null) Apply(row.Tail, 1f);
                    if (row.Head.Rt != null) Apply(row.Head, 1f);
                }
                catch { /* destroyed */ }
            }
            Rows.Clear();
            Skip.Clear();
        }
    }
}
