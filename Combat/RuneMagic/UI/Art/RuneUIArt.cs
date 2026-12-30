using System;
using System.Collections.Generic;
using UnityEngine;

namespace RuneMagic
{
    /// <summary>
    /// The Runebound windows' sprites, made once from <see cref="RuneArtPixels"/> the first time a window asks for them
    /// and kept for the session (they are never saved into a scene or an asset). No image file is needed.
    /// <para>Rune sigils use the rune catalog: each rune of the catalog gets a sigil unlike the ones before it
    /// (<see cref="RuneArtPixels.DistinctSalts"/>, worked out once per catalog), and any other id, such as a composite
    /// made by synthesis, gets its plain sigil.</para>
    /// </summary>
    public static class RuneUIArt
    {
        private static readonly Dictionary<string, Sprite> sprites = new Dictionary<string, Sprite>();
        private static readonly Dictionary<string, int> salts = new Dictionary<string, int>();
        private static RuneCatalog saltsFor;

        /// <summary>The size of a sigil picture: sharp at 96 canvas units, mipmapped for smaller ones.</summary>
        public const int SigilSize = 96;

        // ------------------------------------------------------------------ panels
        /// <summary>A soft shadow; show it <see cref="RuneArtPixels.ShadowInset"/> units larger than the panel on every side.</summary>
        public static Sprite Shadow => Get("shadow", RuneArtPixels.SoftShadow, Border(RuneArtPixels.ShadowBorder));

        /// <summary>The window's double gold rule with a lozenge in each corner (9-sliced).</summary>
        public static Sprite Frame => Get("frame", RuneArtPixels.Frame, Border(RuneArtPixels.FrameBorder));

        /// <summary>A rounded outline (9-sliced: any size keeps the radius and the line width).</summary>
        public static Sprite Outline(int radius, float thickness = 1.5f)
        {
            radius = Mathf.Clamp(radius, 2, 48);
            thickness = Mathf.Clamp(thickness, 1f, 6f);
            string key = "outline " + radius + " " + Mathf.RoundToInt(thickness * 10f);
            return Get(key, () => RuneArtPixels.Outline(radius, thickness), Border(radius + 3));
        }

        /// <summary>Parchment for book pages, in its own colour (9-sliced: darker, warmer edges at any size).</summary>
        public static Sprite Parchment => Get("parchment", () => RuneArtPixels.Parchment(), Border(RuneArtPixels.ParchmentBorder));

        /// <summary>A fine grain that tiles (show it with <c>Image.Type.Tiled</c>, faint).</summary>
        public static Sprite Grain => Get("grain", () => RuneArtPixels.Grain(), Vector4.zero, wrap: TextureWrapMode.Repeat);

        /// <summary>A vertical fade, opaque at the top.</summary>
        public static Sprite Sheen => Get("sheen", RuneArtPixels.Sheen, Vector4.zero);

        /// <summary>A soft line fading in from the left.</summary>
        public static Sprite FadeLine => Get("fadeline", RuneArtPixels.FadeLine, Vector4.zero);

        /// <summary>The shadow in the fold of an open book (darkest at the right edge).</summary>
        public static Sprite Gutter => Get("gutter", RuneArtPixels.Gutter, Vector4.zero);

        /// <summary>The lozenges in the middle of a divider.</summary>
        public static Sprite Ornament => Get("ornament", RuneArtPixels.Ornament, Vector4.zero);

        /// <summary>A ribbon bookmark with a notched tail (9-sliced so it can be any length).</summary>
        public static Sprite Ribbon => Get("ribbon", RuneArtPixels.Ribbon, new Vector4(6f, RuneArtPixels.RibbonBorderBottom, 6f, 4f));

        /// <summary>Dark corners fading to a clear middle.</summary>
        public static Sprite Vignette => Get("vignette", RuneArtPixels.Vignette, Vector4.zero);

        /// <summary>A rune circle (ring, ticks and lozenges).</summary>
        public static Sprite RuneRing => Get("runering", () => RuneArtPixels.RuneRing(), Vector4.zero, mipmaps: true);

        /// <summary>A small white icon.</summary>
        public static Sprite Icon(RuneIcon icon) => Get("icon " + (int)icon, () => RuneArtPixels.Icon(icon), Vector4.zero, mipmaps: true);

        // ------------------------------------------------------------------ rune sigils
        /// <summary>The sigil of a rune (white strokes: tint it with <see cref="RuneUI.SigilColor"/>).</summary>
        public static Sprite Sigil(string runeId)
        {
            runeId = string.IsNullOrEmpty(runeId) ? "?" : runeId;
            int salt = SaltOf(runeId);
            return Get("sigil " + runeId + " " + salt, () => RuneArtPixels.SigilPicture(runeId, SigilSize, salt), Vector4.zero, mipmaps: true);
        }

        /// <summary>The soft glow behind a rune's sigil; show it <see cref="RuneArtPixels.SigilGlowScale"/> times the sigil's size.</summary>
        public static Sprite SigilGlow(string runeId)
        {
            runeId = string.IsNullOrEmpty(runeId) ? "?" : runeId;
            int salt = SaltOf(runeId);
            return Get("glow " + runeId + " " + salt, () => RuneArtPixels.SigilGlow(runeId, 64, salt), Vector4.zero, mipmaps: true);
        }

        /// <summary>The salt that keeps this rune's sigil unlike the other catalog runes' (0 for an id the catalog lacks).</summary>
        public static int SaltOf(string runeId)
        {
            RuneCatalog catalog = CurrentCatalog();
            if (!ReferenceEquals(catalog, saltsFor))
            {
                salts.Clear();
                saltsFor = catalog;
                if (catalog != null && catalog.Runes != null)
                {
                    var ids = new List<string>(catalog.Runes.Count);
                    for (int i = 0; i < catalog.Runes.Count; i++)
                    {
                        RuneDef r = catalog.Runes[i];
                        if (r != null && !string.IsNullOrEmpty(r.id) && !salts.ContainsKey(r.id))
                        {
                            ids.Add(r.id);
                            salts[r.id] = 0;
                        }
                    }
                    int[] found = RuneArtPixels.DistinctSalts(ids);
                    for (int i = 0; i < ids.Count; i++)
                        salts[ids[i]] = found[i];
                }
            }
            return runeId != null && salts.TryGetValue(runeId, out int salt) ? salt : 0;
        }

        private static RuneCatalog CurrentCatalog()
        {
            try
            {
                RuneMagicDatabase db = RuneMagicDatabase.Instance;
                return db != null ? db.Catalog : null;
            }
            catch (Exception)
            {
                // A catalog that cannot be built must not stop a window from drawing: sigils fall back to their plain shape.
                return null;
            }
        }

        // ------------------------------------------------------------------ cache
        private static Vector4 Border(float b) => new Vector4(b, b, b, b);

        private static Sprite Get(string key, Func<RunePixels> make, Vector4 border, bool mipmaps = false,
            TextureWrapMode wrap = TextureWrapMode.Clamp)
        {
            if (sprites.TryGetValue(key, out Sprite cached) && cached != null)
                return cached;
            RunePixels p = make();
            var tex = new Texture2D(p.Width, p.Height, TextureFormat.RGBA32, mipmaps)
            {
                name = "Runebound " + key,
                wrapMode = wrap,
                filterMode = mipmaps ? FilterMode.Trilinear : FilterMode.Bilinear,
                hideFlags = HideFlags.DontSave,
            };
            var px = new Color32[p.Width * p.Height];
            byte[] b = p.Rgba;
            for (int i = 0, j = 0; i < px.Length; i++, j += 4)
                px[i] = new Color32(b[j], b[j + 1], b[j + 2], b[j + 3]);
            tex.SetPixels32(px);
            tex.Apply(mipmaps, false);
            Sprite s = Sprite.Create(tex, new Rect(0f, 0f, p.Width, p.Height), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect, border);
            s.name = tex.name;
            s.hideFlags = HideFlags.DontSave;
            sprites[key] = s;
            return s;
        }
    }
}
