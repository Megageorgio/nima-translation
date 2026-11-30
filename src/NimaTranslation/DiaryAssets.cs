using System;
using System.Collections.Generic;
using System.IO;
using HarmonyLib;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Settings;

namespace NimaTranslation
{
    /// <summary>Replaces only the two diary sprites used by the day/night DiaryControllers.</summary>
    internal static class DiaryAssets
    {
        private static readonly HashSet<SpriteRenderer> Diaries = new HashSet<SpriteRenderer>();
        private static readonly Dictionary<string, Sprite> Translated = new Dictionary<string, Sprite>();
        private static readonly Dictionary<Sprite, Sprite> Originals = new Dictionary<Sprite, Sprite>();
        private static readonly HashSet<string> Failed = new HashSet<string>();

        internal static void Initialize(Harmony h)
        {
            var prefix = new HarmonyMethod(typeof(DiaryAssets), nameof(BeforeDisplay));
            prefix.priority = Priority.First;
            h.Patch(AccessTools.DeclaredMethod(typeof(DiaryController), nameof(DiaryController.OnEnable)), prefix: prefix);
            h.Patch(AccessTools.DeclaredMethod(typeof(DiaryController), nameof(DiaryController.FadeIn)), prefix: prefix);
        }

        // Call from the plugin's locale callback, including when the selected locale is not a mod pack.
        internal static void OnLocaleChanged(Locale locale)
        {
            Diaries.RemoveWhere(renderer => renderer == null);
            Failed.Clear(); // permit retry after a missing/corrupt file has been fixed
            foreach (var renderer in Diaries)
                Apply(renderer, Loc.PackFor(locale));
        }

        private static void BeforeDisplay(DiaryController __instance)
        {
            if (__instance.diary == null) return;
            try
            {
                if (Diaries.Add(__instance.diary)) Diaries.RemoveWhere(renderer => renderer == null);
                // Use the saved pack during the cold-start transition as well as on FadeIn.
                Apply(__instance.diary, InkPatches.Pack);
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Diary locale check: " + e.Message);
            }
        }

        private static void Apply(SpriteRenderer renderer, LanguagePack pack)
        {
            try
            {
                var current = renderer.sprite;
                if (current == null) return;
                var original = Originals.TryGetValue(current, out var saved) ? saved : current;
                // Any pack may ship images/<sprite>.png; packs without the file keep the English art.
                var path = ImagePath(pack, original.name);
                var sprite = path == null ? original : GetTranslation(original, path);
                if (current != sprite) renderer.sprite = sprite;
            }
            catch (Exception e)
            {
                Plugin.Log.LogWarning("Diary sprite refresh: " + e.Message);
            }
        }

        private static string ImagePath(LanguagePack pack, string spriteName)
        {
            if (pack == null) return null;
            switch (spriteName)
            {
                case "DiaryPages":
                case "DiaryPages_Night":
                    var path = Path.Combine(pack.Folder, "images", spriteName + ".png");
                    return File.Exists(path) ? path : null;
                default:
                    return null;
            }
        }

        private static Sprite GetTranslation(Sprite original, string path)
        {
            if (Translated.TryGetValue(path, out var cached) && cached != null) return cached;
            if (Failed.Contains(path)) return original;

            Texture2D texture = null;
            Sprite sprite = null;
            try
            {
                var source = original.texture;
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, source.mipmapCount > 1)
                {
                    name = original.name + " (localized texture)",
                    hideFlags = HideFlags.HideAndDontSave,
                    filterMode = source.filterMode,
                    wrapModeU = source.wrapModeU,
                    wrapModeV = source.wrapModeV,
                    anisoLevel = source.anisoLevel,
                    mipMapBias = source.mipMapBias
                };
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(path), true))
                    throw new InvalidDataException("not a readable PNG");
                if (texture.width != source.width || texture.height != source.height)
                    throw new InvalidDataException($"expected {source.width}x{source.height}, got {texture.width}x{texture.height}");

                // PNGs use the original full-sized texture, not a tight preview crop.
                // Keep original rect/PPU/border/pivot and give Unity the original mesh in rect pixels.
                var rect = original.rect;
                var pivot = original.pivot;
                var ppu = original.pixelsPerUnit;
                sprite = Sprite.Create(texture, rect, new Vector2(pivot.x / rect.width, pivot.y / rect.height),
                    ppu, 0, SpriteMeshType.FullRect, original.border, false);
                if (sprite == null) throw new InvalidDataException("could not create sprite");
                var vertices = original.vertices;
                for (var i = 0; i < vertices.Length; ++i) vertices[i] = vertices[i] * ppu + pivot;
                sprite.OverrideGeometry(vertices, original.triangles);
                sprite.name = original.name + " (localized)";
                sprite.hideFlags = HideFlags.HideAndDontSave;
                if (Plugin.DevCommandFile.Value)
                    Plugin.Log.LogInfo("Diary replacement ready: " + original.name + " (frame " + Time.frameCount + ")");
                Translated[path] = sprite;
                Originals[sprite] = original;
                return sprite;
            }
            catch (Exception e)
            {
                if (sprite != null) UnityEngine.Object.Destroy(sprite);
                if (texture != null) UnityEngine.Object.Destroy(texture);
                Failed.Add(path);
                Plugin.Log.LogWarning("Localized diary, using original " + original.name + ": " + e.Message);
                return original;
            }
        }
    }
}
