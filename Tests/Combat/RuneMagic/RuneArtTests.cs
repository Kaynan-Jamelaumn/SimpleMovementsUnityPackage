#if UNITY_INCLUDE_TESTS && UNITY_EDITOR
using System;
using System.Collections.Generic;
using NUnit.Framework;

namespace RuneMagic.Tests
{
    /// <summary>
    /// Edit Mode tests of the Runebound windows' palette and procedural art (<see cref="RuneArtPixels"/>): every text colour is
    /// readable on its surface, each rune keeps its own sigil and the default runes' sigils look different, and the pieces that are
    /// 9-sliced, tiled or stretched are drawn so that they can be. Pure: no texture, no scene.
    /// </summary>
    public class RuneArtTests
    {
        private static readonly string[] DefaultRunes =
        {
            "wind", "fire", "ash", "vibration", "heat", "shadow", "shift", "water", "ice", "earth", "gale", "lightning", "light", "space",
            "matter", "mind", "blood", "poison", "plant", "armor", "absorption", "mist", "powder", "energy", "gravity", "sound", "metal",
            "crystal", "magnetism", "decay", "growth", "reflection", "friction", "momentum", "scent", "soul", "time", "dream", "null",
            "binding", "restoration",
        };

        // ------------------------------------------------------------------ palette
        [Test]
        public void ContrastFollowsTheWcagFormula()
        {
            Assert.AreEqual(21.0, RuneArtPixels.Contrast(0xFFFFFF, 0x000000), 1e-9);
            Assert.AreEqual(1.0, RuneArtPixels.Contrast(0x777777, 0x777777), 1e-9);
            Assert.AreEqual(RuneArtPixels.Contrast(0x123456, 0xABCDEF), RuneArtPixels.Contrast(0xABCDEF, 0x123456), 1e-12);
            Assert.AreEqual("#1E1712", RuneArtPixels.Hex(RuneArtPixels.Tokens.Base));
            Assert.AreEqual(0x808080u, RuneArtPixels.Over(0xFFFFFF, 0.5, 0x010101) & 0xFEFEFE);
        }

        [Test]
        public void EveryTextColourIsReadableOnItsSurface()
        {
            uint[] dark = { RuneArtPixels.Tokens.Base, RuneArtPixels.Tokens.Panel, RuneArtPixels.Tokens.PanelHi, RuneArtPixels.Tokens.GrimoireCover, RuneArtPixels.Tokens.SpellbookCover };
            uint[] darkText =
            {
                RuneArtPixels.Tokens.Text, RuneArtPixels.Tokens.Muted, RuneArtPixels.Tokens.Accent, RuneArtPixels.Tokens.Energy, RuneArtPixels.Tokens.Good,
                RuneArtPixels.Tokens.Warn, RuneArtPixels.Tokens.Bad, RuneArtPixels.Tokens.Arcane, RuneArtPixels.Tokens.Ember, RuneArtPixels.Tokens.Faint,
            };
            foreach (uint surface in dark)
                foreach (uint text in darkText)
                    Assert.GreaterOrEqual(RuneArtPixels.Contrast(text, surface), 4.5, $"{RuneArtPixels.Hex(text)} on {RuneArtPixels.Hex(surface)}");

            uint[] paper = { RuneArtPixels.Tokens.Paper, RuneArtPixels.Tokens.PaperDeep };
            uint[] ink =
            {
                RuneArtPixels.Tokens.Ink, RuneArtPixels.Tokens.InkMuted, RuneArtPixels.Tokens.Heading, RuneArtPixels.Tokens.Gilded, RuneArtPixels.Tokens.InkGood,
                RuneArtPixels.Tokens.InkWarn, RuneArtPixels.Tokens.InkBad, RuneArtPixels.Tokens.InkEnergy, RuneArtPixels.Tokens.InkArcane,
            };
            foreach (uint surface in paper)
            {
                foreach (uint text in ink)
                    Assert.GreaterOrEqual(RuneArtPixels.Contrast(text, surface), 4.5, $"{RuneArtPixels.Hex(text)} on {RuneArtPixels.Hex(surface)}");
                // The faint ink is only for decoration and large text (WCAG: 3:1).
                Assert.GreaterOrEqual(RuneArtPixels.Contrast(RuneArtPixels.Tokens.InkFaint, surface), 3.0);
            }

            Assert.GreaterOrEqual(RuneArtPixels.Contrast(RuneArtPixels.Tokens.PrimaryLabel, RuneArtPixels.Tokens.PrimaryFill), 4.5);
            Assert.GreaterOrEqual(RuneArtPixels.Contrast(RuneArtPixels.Tokens.DangerLabel, RuneArtPixels.Tokens.DangerFill), 4.5);
            // The open tab: a honey-gold label on the warmed panel, which is still clearly a dark surface.
            Assert.GreaterOrEqual(RuneArtPixels.Contrast(RuneArtPixels.Tokens.Accent, RuneArtPixels.Tokens.TabChosen), 4.5);
            Assert.GreaterOrEqual(RuneArtPixels.Contrast(RuneArtPixels.Tokens.Text, RuneArtPixels.Tokens.TabChosen), 4.5);
            // A card under the pointer is a lighter brown, still clearly darker than its text.
            Assert.Greater(RuneArtPixels.RelativeLuminance(RuneArtPixels.Tokens.PanelHi), RuneArtPixels.RelativeLuminance(RuneArtPixels.Tokens.Panel));
        }

        [Test]
        public void RuneColoursAreMadeReadableOnEverySurface()
        {
            // Near black (Null), dark purple (Shadow), deep red (Blood), bright yellow (Lightning), near white (Light), orange (Fire).
            uint[] runes = { 0x262626, 0x40265A, 0xB30D1A, 0xFFF266, 0xFFFFCC, 0xFF731A };
            uint[] surfaces =
            {
                RuneArtPixels.Tokens.Base, RuneArtPixels.Tokens.Panel, RuneArtPixels.Tokens.PanelHi, RuneArtPixels.Tokens.Paper, RuneArtPixels.Tokens.PaperDeep,
            };
            foreach (uint surface in surfaces)
                foreach (uint rune in runes)
                {
                    uint c = RuneArtPixels.Readable(rune, surface, 4.5);
                    Assert.GreaterOrEqual(RuneArtPixels.Contrast(c, surface), 4.5, $"{RuneArtPixels.Hex(rune)} on {RuneArtPixels.Hex(surface)} gave {RuneArtPixels.Hex(c)}");
                }
            // A colour that already reads well is left as it is, and the answer never depends on the alpha byte.
            Assert.AreEqual(RuneArtPixels.Tokens.Text, RuneArtPixels.Readable(RuneArtPixels.Tokens.Text, RuneArtPixels.Tokens.Base, 4.5));
            Assert.AreEqual(RuneArtPixels.Readable(0x262626, RuneArtPixels.Tokens.Base, 4.5), RuneArtPixels.Readable(0xFF262626, RuneArtPixels.Tokens.Base, 4.5));
            // Fire stays warm on the dark window (red above blue).
            uint fire = RuneArtPixels.Readable(0xFF731A, RuneArtPixels.Tokens.Base, 4.5);
            Assert.Greater((fire >> 16) & 0xFF, fire & 0xFF);
        }

        // ------------------------------------------------------------------ sigils
        [Test]
        public void TheSameRuneAlwaysGetsTheSameSigil()
        {
            Assert.AreEqual(2166136261u, RuneArtPixels.Hash(""), "FNV-1a's offset basis");
            Assert.AreNotEqual(RuneArtPixels.Hash("fire"), RuneArtPixels.Hash("fira"));
            foreach (string id in new[] { "fire", "water", "soul", "composite.7f3a" })
            {
                CollectionAssert.AreEqual(RuneArtPixels.SigilPicture(id).Rgba, RuneArtPixels.SigilPicture(id).Rgba, id);
                CollectionAssert.AreEqual(RuneArtPixels.SigilGlow(id).Rgba, RuneArtPixels.SigilGlow(id).Rgba, id);
                CollectionAssert.AreEqual(RuneArtPixels.SigilPicture(id, 96, 3).Rgba, RuneArtPixels.SigilPicture(id, 96, 3).Rgba, id);
            }
            CollectionAssert.AreEqual(RuneArtPixels.DistinctSalts(DefaultRunes), RuneArtPixels.DistinctSalts(DefaultRunes));
        }

        [Test]
        public void SigilsStayInsideTheirPictureWithAClearEdge()
        {
            var ids = new List<string>(DefaultRunes);
            for (int i = 0; i < 160; i++) ids.Add("rune." + i);
            foreach (string id in ids)
                for (int salt = 0; salt < 3; salt++)
                {
                    RuneArtPixels.SigilShape s = RuneArtPixels.Sigil(id, salt);
                    Assert.Greater(s.strokes.Count, 0, id);
                    foreach (float[] st in s.strokes)
                        foreach (float v in st)
                            Assert.That(v, Is.InRange(0.06f, 0.94f), id);
                    foreach (float[] d in s.dots)
                    {
                        Assert.That(d[0] - d[2], Is.GreaterThan(0.03f), id);
                        Assert.That(d[0] + d[2], Is.LessThan(0.97f), id);
                        Assert.That(d[1] - d[2], Is.GreaterThan(0.03f), id);
                        Assert.That(d[1] + d[2], Is.LessThan(0.97f), id);
                    }
                    if (salt > 0) continue;
                    RunePixels p = RuneArtPixels.SigilPicture(id, 96, salt);
                    int inked = 0;
                    for (int y = 0; y < p.Height; y++)
                        for (int x = 0; x < p.Width; x++)
                        {
                            byte a = p.Alpha(x, y);
                            if (x < 2 || y < 2 || x >= p.Width - 2 || y >= p.Height - 2) Assert.AreEqual(0, a, $"{id} touches its edge at {x},{y}");
                            if (a > 128) inked++;
                        }
                    float share = inked / (float)(p.Width * p.Height);
                    Assert.That(share, Is.InRange(0.03f, 0.35f), id);
                }
        }

        [Test]
        public void TheDefaultRunesGetSigilsThatLookDifferent()
        {
            int[] salts = RuneArtPixels.DistinctSalts(DefaultRunes);
            Assert.AreEqual(DefaultRunes.Length, salts.Length);
            var shapes = new List<RuneArtPixels.SigilShape>();
            for (int i = 0; i < DefaultRunes.Length; i++) shapes.Add(RuneArtPixels.Sigil(DefaultRunes[i], salts[i]));
            for (int i = 0; i < shapes.Count; i++)
                for (int j = i + 1; j < shapes.Count; j++)
                    Assert.Less(RuneArtPixels.LookAlike(shapes[i], shapes[j]), 0.6f, $"{DefaultRunes[i]} and {DefaultRunes[j]} look alike");
            // The first rune keeps its own sigil (the salts only move the ones that would look like an earlier one).
            Assert.AreEqual(0, salts[0]);
        }

        [Test]
        public void LookAlikeIsOneForTheSameSigilAndSymmetric()
        {
            RuneArtPixels.SigilShape a = RuneArtPixels.Sigil("fire"), b = RuneArtPixels.Sigil("water");
            Assert.AreEqual(1f, RuneArtPixels.LookAlike(a, a), 1e-6f);
            Assert.AreEqual(RuneArtPixels.LookAlike(a, b), RuneArtPixels.LookAlike(b, a), 1e-6f);
            Assert.That(RuneArtPixels.LookAlike(a, b), Is.InRange(0f, 1f));
        }

        [Test]
        public void TheSigilGlowFadesBeforeTheEdgeOfItsPicture()
        {
            foreach (string id in DefaultRunes)
            {
                RunePixels g = RuneArtPixels.SigilGlow(id);
                int lit = 0;
                for (int y = 0; y < g.Height; y++)
                    for (int x = 0; x < g.Width; x++)
                    {
                        if (x == 0 || y == 0 || x == g.Width - 1 || y == g.Height - 1) Assert.AreEqual(0, g.Alpha(x, y), id);
                        if (g.Alpha(x, y) > 100) lit++;
                    }
                Assert.Greater(lit, 20, id);
            }
        }

        // ------------------------------------------------------------------ panels and icons
        [Test]
        public void NineSlicedPiecesDoNotChangeAcrossTheirStretchedMiddle()
        {
            AssertStretchable(RuneArtPixels.Frame(), RuneArtPixels.FrameBorder, "frame");
            AssertStretchable(RuneArtPixels.SoftShadow(), RuneArtPixels.ShadowBorder, "shadow");
            AssertStretchable(RuneArtPixels.Outline(10, 2f), 13, "outline");
            // The frame's corners hold the lozenges, its middle only the two rules.
            RunePixels f = RuneArtPixels.Frame();
            Assert.Greater(f.Alpha(10, 10), 200);
            Assert.AreEqual(0, f.Alpha(f.Width / 2, f.Height / 2));
        }

        private static void AssertStretchable(RunePixels p, int border, string what)
        {
            for (int y = 0; y < p.Height; y++)
                for (int x = border; x < p.Width - border; x++)
                    Assert.AreEqual(p.Alpha(border, y), p.Alpha(x, y), $"{what}: row {y} changes across the stretched middle at {x}");
            for (int x = 0; x < p.Width; x++)
                for (int y = border; y < p.Height - border; y++)
                    Assert.AreEqual(p.Alpha(x, border), p.Alpha(x, y), $"{what}: column {x} changes across the stretched middle at {y}");
        }

        [Test]
        public void GrainTilesWithoutASeam()
        {
            RunePixels g = RuneArtPixels.Grain();
            double inside = 0, seam = 0;
            int n = g.Width;
            for (int y = 0; y < g.Height; y++)
            {
                for (int x = 0; x + 1 < n; x++) inside += Math.Abs(g.Alpha(x, y) - g.Alpha(x + 1, y));
                seam += Math.Abs(g.Alpha(n - 1, y) - g.Alpha(0, y));
            }
            inside /= (n - 1) * g.Height;
            seam /= g.Height;
            Assert.Less(seam, inside * 1.35, "the right edge continues into the left one like any two neighbours");
        }

        [Test]
        public void EveryIconIsDrawnAndKeepsAClearEdge()
        {
            foreach (RuneIcon icon in (RuneIcon[])Enum.GetValues(typeof(RuneIcon)))
            {
                RunePixels p = RuneArtPixels.Icon(icon);
                int inked = 0;
                for (int y = 0; y < p.Height; y++)
                    for (int x = 0; x < p.Width; x++)
                    {
                        if (x < 2 || y < 2 || x >= p.Width - 2 || y >= p.Height - 2) Assert.AreEqual(0, p.Alpha(x, y), $"{icon} at {x},{y}");
                        if (p.Alpha(x, y) > 128) inked++;
                    }
                Assert.Greater(inked, p.Width * p.Height / 40, icon.ToString());
            }
        }

        [Test]
        public void ParchmentIsLightInTheMiddleAndDarkerAtItsEdges()
        {
            RunePixels p = RuneArtPixels.Parchment();
            int c = p.Width / 2;
            Assert.AreEqual(0, p.Alpha(0, 0), "rounded corner");
            Assert.AreEqual(255, p.Alpha(c, c));
            double Lum(int x, int y)
            {
                int i = (y * p.Width + x) * 4;
                return RuneArtPixels.RelativeLuminance(((uint)p.Rgba[i] << 16) | ((uint)p.Rgba[i + 1] << 8) | p.Rgba[i + 2]);
            }
            double middle = 0, edge = 0;
            for (int k = 40; k < p.Width - 40; k += 8)
            {
                middle += Lum(k, c);
                edge += Lum(k, 3) + Lum(3, k);
            }
            Assert.Greater(middle, edge / 2 * 1.15, "the edges are burnt darker");
            // The middle stays close to the paper colour (the ink tokens are checked against it).
            Assert.Less(Math.Abs(Lum(c, c) - RuneArtPixels.RelativeLuminance(RuneArtPixels.Tokens.Paper)), 0.12);
        }

        [Test]
        public void TheBookFoldDarkensTowardTheSpine()
        {
            RunePixels g = RuneArtPixels.Gutter();
            Assert.Less(g.Alpha(0, 1), 3, "clear away from the spine");
            Assert.Greater(g.Alpha(g.Width - 1, 1), 240, "deepest at the spine");
            for (int x = 1; x < g.Width; x++)
                Assert.GreaterOrEqual(g.Alpha(x, 1), g.Alpha(x - 1, 1), "it never lightens toward the spine");
            for (int y = 1; y < g.Height; y++)
                Assert.AreEqual(g.Alpha(20, 0), g.Alpha(20, y), "the same down its height, so it stretches cleanly");
        }

        [Test]
        public void TheRibbonEndsInANotch()
        {
            RunePixels r = RuneArtPixels.Ribbon();
            Assert.AreEqual(0, r.Alpha(20, 2), "the notch");
            Assert.Greater(r.Alpha(5, 2), 200, "a tail");
            Assert.Greater(r.Alpha(20, r.Height - 1), 200, "the body");
            Assert.AreEqual(0, r.Alpha(1, 60), "the sides are clear");
        }

        [Test]
        public void TheVignetteAndTheRuneRingAreShapedRight()
        {
            RunePixels v = RuneArtPixels.Vignette();
            Assert.Less(v.Alpha(v.Width / 2, v.Height / 2), v.Alpha(0, 0));
            Assert.Less(v.Alpha(v.Width / 2, v.Height / 2), v.Alpha(0, v.Height / 2));

            RunePixels ring = RuneArtPixels.RuneRing(256);
            int c = 128, rr = (int)(0.4f * 256);
            Assert.AreEqual(0, ring.Alpha(c, c), "clear in the middle");
            foreach (var at in new[] { (c + rr, c), (c - rr - 1, c), (c, c + rr), (c, c - rr - 1) })
                Assert.Greater(ring.Alpha(at.Item1, at.Item2), 150, $"the ring at {at}");
        }
    }
}
#endif
