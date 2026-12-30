#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Text;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

/// <summary>
/// Makes the tree material look like the material a tree has, whatever shader that is: by drawing both and comparing. The
/// names a shader has for its colours can only be guessed; what it draws cannot be wrong.
/// <list type="number">
/// <item>The colours without any light: the shader's own Meta pass (which light baking uses) draws every triangle into a
/// square of its own, and so does the tree shader's TreeLook pass. That finds the right texture, whether there are holes,
/// the tint, and colours that change over the tree (gradients, colours in the vertices).</item>
/// <item>The whole part in the light of a small preview scene, once in the sun and once in the light of the sky, for what the
/// first picture does not have: metal, shadows in the crevices, shaders without a Meta pass. Every material goes through
/// this, also URP's own: it is what the player sees.</item>
/// </list>
/// What cannot be measured stays as <see cref="TreeMaterials.Convert"/> guessed it.
/// </summary>
internal static class TreeMatcher
{
    /// <summary>Colours nearer than this (a share of their brightness) are the same to the eye.</summary>
    private const float Same = 0.04f, SameLit = 0.06f;
    private const int Side = 2048;

    /// <summary>One material of a tree: its mesh as the tree has it.</summary>
    private sealed class Part : IDisposable
    {
        public Material From, To;
        /// <summary>Was the tree material made just now, for this tree? Else others use it, and it stays as it is.</summary>
        public bool Created;
        public int[] Corners;
        /// <summary>Every triangle in a square of its own, with their data and with ours.</summary>
        public Mesh Theirs, Ours;
        public int[] Where;
        /// <summary>Pixels on a side of the picture.</summary>
        public int Side;

        public void Dispose()
        {
            Object.DestroyImmediate(Theirs);
            Object.DestroyImmediate(Ours);
        }
    }

    /// <summary>
    /// Matches the materials <paramref name="to"/> with those the tree has, and fills in what the model needs to know: colours
    /// of vertices, and which triangles have holes.
    /// </summary>
    public static void Match(TreeKindBuilder.Reading reading, Material[] to, bool[] created, StringBuilder log)
    {
        TreeSource source = reading.Source;
        var factors = new float[source.VertexCount * 3];
        for (int i = 0; i < factors.Length; i++) factors[i] = 1f;
        bool tinted = false;
        for (int p = 0; p < source.Parts.Length; p++)
        {
            Material from = reading.Materials[p];
            if (to[p] == null || source.Parts[p].Triangles.Length == 0) continue;
            try
            {
                tinted |= Match(reading, source.Parts[p], from, to[p], created[p], factors, log);
            }
            catch (Exception problem)
            {
                // A shader that cannot be drawn like this must not stop the conversion.
                log.AppendLine("  " + (from != null ? from.name : "A material") + ": its colours could not be measured (" + problem.Message + "). Compare them with the original.");
            }
        }
        TellWood(source);
        if (!tinted) return;
        source.Colours = new byte[factors.Length];
        for (int i = 0; i < factors.Length; i++) source.Colours[i] = TreeTint.Pack(factors[i]);
    }

    /// <summary>Where the leaves are cut out of a texture, what stands on the ground and has no holes is the wood.</summary>
    private static void TellWood(TreeSource source)
    {
        int all = 0, cut = 0;
        float low = float.PositiveInfinity, high = float.NegativeInfinity;
        for (int i = 1; i < source.Positions.Length; i += 3)
        {
            low = Mathf.Min(low, source.Positions[i]);
            high = Mathf.Max(high, source.Positions[i]);
        }
        foreach (TreeSource.Part part in source.Parts)
        {
            all += part.Triangles.Length;
            if (!part.Opaque && part.Role != TreeRole.Wood) cut += part.Triangles.Length;
        }
        if (cut < all * 0.2f) return;
        foreach (TreeSource.Part part in source.Parts)
        {
            if (part.Role != TreeRole.Auto || !part.Opaque || part.Wood != null) continue;
            foreach (int v in part.Triangles)
                if (source.Positions[v * 3 + 1] < low + 0.08f * (high - low))
                {
                    part.Role = TreeRole.Wood;
                    break;
                }
        }
    }

    private static bool Match(TreeKindBuilder.Reading reading, TreeSource.Part of, Material from, Material to, bool created, float[] factors, StringBuilder log)
    {
        int meta = from != null ? from.FindPass("Meta") : -1, look = to.FindPass("TreeLook");
        if (look < 0) return false;
        bool own = from == null || from == to, plain = !own && TreeMaterials.IsPlain(from), tinted = false, known = false;
        // Lit's Meta pass shows more than the colour, and so the tree shader has to.
        Show show = plain && TreeMaterials.IsLit(from) ? Show.Baked : Show.Colours;
        using (Part part = Cut(reading, of, from, to, created))
        {
            float[] theirs = !own && meta >= 0 ? Draw(from, meta, part.Theirs, part.Side, Show.Colours) : new float[part.Where.Length * 4];
            if (plain)
            {
                // Where these have holes is known, and not every Meta pass of theirs shows them.
                float[] ours = Draw(to, look, part.Ours, part.Side, Show.Colours);
                for (int i = 3; i < theirs.Length; i += 4)
                    if (!(ours[i] > 0.5f)) theirs[i] = 0f;
            }
            TreeLikeness Look() => new TreeLikeness(theirs, Draw(to, look, part.Ours, part.Side, show), part.Where, of.Triangles.Length / 3);
            TreeLikeness now = Look();
            known = now.Known;
            if (known)
            {
                if (created)
                {
                    now = Best(from, to, now, Look);
                    if (now.Score >= 0.08f) now = Bake(reading, of, from, meta, to, now, Look, log);
                    Tint(to, now.Gain);
                    now = Look();
                }
                if (now.Distance > Same)
                {
                    now.Tint(of.Triangles, factors);
                    tinted = true;
                }
                if (now.HoleError > 0.12f) log.AppendLine("  " + from.name + ": the holes in its leaves are made in a way the tree material does not know. Compare them with the original.");
            }
            if (created && !own)
                log.AppendLine("  " + from.name + " (" + from.shader.name + "): " + (!known ? "it can only be compared in light."
                    : "measured; " + (tinted ? "what is left of the difference is in the model's own colours now" : "colours match") + ", " + (100f * now.HoleError).ToString("0") + " % off in holes."));
            bool holes = TreeMaterials.HasHoles(to) || known;
            if (holes)
            {
                bool[] solid = now.Solid(known);
                int whole = 0;
                foreach (bool one in solid) whole += one ? 1 : 0;
                of.Opaque = whole >= solid.Length * 0.97f && !(known && now.HoleError > 0.03f);
                of.Solid = of.Opaque ? null : solid;
                if (of.Opaque && created && TreeMaterials.HasHoles(to)) TreeMaterials.SetHoles(to, false, 0.5f);
            }
        }
        if (own) return tinted;

        // ---------------------------------------------------------------- in the light
        using (var stage = new Stage(reading, of, from))
        {
            TreeLikeness Look() => stage.Look(to, factors);
            TreeLikeness now = Look();
            if (!now.Known)
            {
                log.AppendLine("  " + from.name + ": " + (known ? "it could not be compared in light" : "its colours could not be measured") + ". Compare them with the original.");
                return tinted;
            }
            float first = now.Brightness;
            if (created && !known && !plain) now = Best(from, to, now, Look);
            if (created) now = Shine(to, now, Look);
            for (int round = 0; round < 3 && now.Distance > SameLit; round++)
            {
                float before = now.Distance;
                Color colour = to.GetColor("_BaseColor");
                var kept = created ? null : (float[])factors.Clone();
                if (created) Tint(to, now.Gain);
                else Multiply(of, factors, now.Gain);
                now = Look();
                if (now.Distance < before)
                {
                    tinted |= !created;
                    continue;
                }
                // It did not help: something else is different.
                if (created) to.SetColor("_BaseColor", colour);
                else kept.CopyTo(factors, 0);
                break;
            }
            if (!TreeMaterials.HasHoles(to) && !of.Opaque && !known)
            {
                of.Opaque = true;
                of.Solid = null;
            }
            // (In numbers, for whoever has to find out why a tree looks different.)
            if (created)
                log.AppendLine("  " + from.name + ": in light, the original was " + Text(first) + " times as bright and is now " + Text(now.Brightness) + " times; " + (100f * now.Distance).ToString("0") +
                    " % apart" + (to.IsKeywordEnabled("_TREE_PBR") ? ", smoothness " + Text(to.GetFloat("_Smoothness")) : ", no reflections") + stage.Note + ".");
            if (now.Distance > 0.35f) log.AppendLine("  " + from.name + ": its shader does something the tree material cannot. Compare it with the original.");
        }
        return tinted;
    }

    private static string Text(float number) => number.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>
    /// Whether it reflects anything cannot be seen from a shader's settings, and how smooth it is may come from a texture
    /// that has other things on it, too: tries others, and keeps one that fits clearly better.
    /// </summary>
    private static TreeLikeness Shine(Material to, TreeLikeness now, Func<TreeLikeness> look)
    {
        if (now.ColourError < SameLit || !to.IsKeywordEnabled("_TREE_PBR")) return now;
        float smoothness = to.GetFloat("_Smoothness");
        bool shines = true;
        foreach (float other in new[] { -1f, 0f, 0.2f, 0.4f, 0.6f, 0.8f })
        {
            TreeMaterials.SetShine(to, other >= 0f, other >= 0f ? other : smoothness);
            TreeLikeness then = look();
            if (then.ColourError > now.ColourError * 0.8f) continue;
            now = then;
            shines = other >= 0f;
            if (shines) smoothness = other;
        }
        TreeMaterials.SetShine(to, shines, smoothness);
        return now;
    }

    private static void Multiply(TreeSource.Part of, float[] factors, float[] gain)
    {
        var done = new HashSet<int>();
        foreach (int v in of.Triangles)
            if (done.Add(v))
                for (int k = 0; k < 3; k++) factors[v * 3 + k] *= gain[k];
    }

    /// <summary>Changes a material's colour by factors on the colour the shader sees.</summary>
    private static void Tint(Material to, float[] gain)
    {
        bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
        Color was = to.GetColor("_BaseColor"), c = linear ? was.linear : was;
        c = new Color(c.r * gain[0], c.g * gain[1], c.b * gain[2], c.a);
        if (linear) c = c.gamma;
        c.a = was.a;
        to.SetColor("_BaseColor", c);
    }

    /// <summary>Tries the textures of the original and ways to cut holes, and leaves the material with what fits best.</summary>
    private static TreeLikeness Best(Material from, Material to, TreeLikeness now, Func<TreeLikeness> look)
    {
        if (now.Score < 0.08f) return now;
        // ---------------------------------------------------------------- the texture, with the holes it gives or none at all
        bool holes = TreeMaterials.HasHoles(to);
        float cutoff = to.GetFloat("_Cutoff");
        bool cut = holes;
        Texture texture = to.GetTexture("_BaseMap");
        Vector2 tiles = to.GetTextureScale("_BaseMap"), offset = to.GetTextureOffset("_BaseMap");
        if (cut)
        {
            // A shader made for leaves may be on the trunk, too, whose texture has something else where the holes would be.
            TreeMaterials.SetHoles(to, false, cutoff);
            Keep(look(), false);
            TreeMaterials.SetHoles(to, true, cutoff);
            if (now.Score < 0.08f)
            {
                TreeMaterials.SetHoles(to, holes, cutoff);
                return now;
            }
        }
        foreach (string name in from.GetTexturePropertyNames())
        {
            Texture other = from.GetTexture(name);
            if (!(other is Texture2D) || other == texture || TreeMaterials.IsNoColour(name)) continue;
            Put(to, other, from.GetTextureScale(name), from.GetTextureOffset(name));
            Try();
        }
        Put(to, null, Vector2.one, Vector2.zero);
        Try();
        Put(to, texture, tiles, offset);
        TreeMaterials.SetHoles(to, holes, cutoff);

        void Try()
        {
            Keep(look(), cut);
            if (!cut) return;
            TreeMaterials.SetHoles(to, false, cutoff);
            Keep(look(), false);
            TreeMaterials.SetHoles(to, true, cutoff);
        }

        void Keep(TreeLikeness then, bool with)
        {
            // Clearly better, or the first guess stays.
            if (then.Score > now.Score * 0.8f) return;
            now = then;
            holes = with;
            texture = to.GetTexture("_BaseMap");
            tiles = to.GetTextureScale("_BaseMap");
            offset = to.GetTextureOffset("_BaseMap");
        }

        // ---------------------------------------------------------------- the holes
        if (now.HoleError < 0.02f) return now;
        foreach (float at in new[] { 0f, 0.1f, 0.25f, 0.4f, 0.5f, 0.6f, 0.75f, 0.9f })
        {
            TreeMaterials.SetHoles(to, at > 0f, at > 0f ? at : 0.5f);
            TreeLikeness then = look();
            if (then.HoleError >= now.HoleError * 0.9f) continue;
            now = then;
            holes = at > 0f;
            cutoff = at > 0f ? at : 0.5f;
        }
        TreeMaterials.SetHoles(to, holes, cutoff);
        return look();
    }

    /// <summary>
    /// No texture of the original looks like it: draws what its shader makes of all of them into a new one, and keeps that
    /// when it fits better.
    /// </summary>
    private static TreeLikeness Bake(TreeKindBuilder.Reading reading, TreeSource.Part of, Material from, int meta, Material to, TreeLikeness now, Func<TreeLikeness> look, StringBuilder log)
    {
        // ---------------------------------------------------------------- one tile, or two where the leaves are on both
        float[] uvs = reading.Source.Uvs;
        Vector2 low = new Vector2(float.PositiveInfinity, float.PositiveInfinity), high = -low;
        Color colour = Color.clear;
        Vector3 middle = Vector3.zero;
        foreach (int v in of.Triangles)
        {
            var uv = new Vector2(uvs[v * 2], uvs[v * 2 + 1]);
            low = Vector2.Min(low, uv);
            high = Vector2.Max(high, uv);
            colour += reading.Colours[v];
            middle += new Vector3(reading.Source.Positions[v * 3], reading.Source.Positions[v * 3 + 1], reading.Source.Positions[v * 3 + 2]);
        }
        colour /= of.Triangles.Length;
        middle /= of.Triangles.Length;
        var first = new Vector2(Mathf.Floor(low.x + 0.001f), Mathf.Floor(low.y + 0.001f));
        var tiles = new Vector2(Mathf.Ceil(high.x - 0.001f) - first.x, Mathf.Ceil(high.y - 0.001f) - first.y);
        tiles = new Vector2(tiles.x == 2f ? 2f : 1f, tiles.y == 2f ? 2f : 1f);

        int size = TreeBaker.SizeFor(from);
        Mesh theirs = Sheet(first, tiles, colour, middle), ours = Sheet(first, tiles, new Color32(TreeTint.None, TreeTint.None, TreeTint.None, 255), middle);
        Texture2D picture = null;
        Texture texture = to.GetTexture("_BaseMap");
        Vector2 scale = to.GetTextureScale("_BaseMap"), offset = to.GetTextureOffset("_BaseMap");
        bool holes = TreeMaterials.HasHoles(to);
        float cutoff = to.GetFloat("_Cutoff");
        try
        {
            float[] drawn = Draw(from, meta, theirs, size, Show.Colours), where = Draw(to, to.FindPass("TreeLook"), ours, size, Show.Where);
            // ---------------------------------------------------------------- brighter than a texture can be: the tint makes up for it
            float most = 0f;
            for (int i = 0; i < drawn.Length; i++)
                if (i % 4 != 3 && drawn[i / 4 * 4 + 3] > 0.5f && drawn[i] < 1000f) most = Mathf.Max(most, drawn[i]);
            float gain = most > 1e-4f ? 1f / most : 1f;
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear, cut = false;
            var pixels = new Color32[size * size];
            for (int i = 0; i < pixels.Length; i++)
            {
                if (!(where[i * 4 + 3] > 0.5f)) continue;
                int at = Mathf.Min(size - 1, (int)(where[i * 4 + 1] * size)) * size + Mathf.Min(size - 1, (int)(where[i * 4] * size));
                bool there = drawn[i * 4 + 3] > 0.5f;
                var c = new Color(Mathf.Clamp01(drawn[i * 4] * gain), Mathf.Clamp01(drawn[i * 4 + 1] * gain), Mathf.Clamp01(drawn[i * 4 + 2] * gain), 1f);
                if (linear) c = c.gamma;
                c.a = there ? 1f : 0f;
                cut |= !there;
                pixels[at] = c;
            }
            picture = TreeBaker.Picture(pixels, size);
            Put(to, picture, new Vector2(1f / tiles.x, 1f / tiles.y), new Vector2(-first.x / tiles.x, -first.y / tiles.y));
            TreeMaterials.SetHoles(to, cut, 0.5f);
            TreeLikeness then = look();
            if (then.Score > now.Score * 0.8f)
            {
                Put(to, texture, scale, offset);
                TreeMaterials.SetHoles(to, holes, cutoff);
                return now;
            }
            to.SetTexture("_BaseMap", TreeBaker.Save(picture, to));
            if (cut) to.SetFloat("_Cull", 0f);
            log.AppendLine("  " + from.name + ": its colours and holes are now in one new texture.");
            return look();
        }
        catch (Exception)
        {
            Put(to, texture, scale, offset);
            TreeMaterials.SetHoles(to, holes, cutoff);
            throw;
        }
        finally
        {
            Object.DestroyImmediate(theirs);
            Object.DestroyImmediate(ours);
            Object.DestroyImmediate(picture);
        }
    }

    /// <summary>A square that shows a part of the texture, laid out over the whole picture.</summary>
    private static Mesh Sheet(Vector2 first, Vector2 tiles, Color colour, Vector3 middle)
    {
        var corners = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
        var mesh = new Mesh
        {
            name = "Tree Matcher", hideFlags = HideFlags.HideAndDontSave, vertices = Array.ConvertAll(corners, _ => middle),
            // Sideways: what lies on top of things only (moss, snow) is not part of the texture.
            normals = Array.ConvertAll(corners, _ => Vector3.back), tangents = Array.ConvertAll(corners, _ => new Vector4(1f, 0f, 0f, 1f)), colors = Array.ConvertAll(corners, _ => colour),
            uv = Array.ConvertAll(corners, c => first + Vector2.Scale(c, tiles))
        };
        mesh.SetUVs(1, Array.ConvertAll(corners, c => new Vector4(c.x, c.y, 0f, 0f)));
        mesh.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
        return mesh;
    }

    private static void Put(Material to, Texture texture, Vector2 tiles, Vector2 offset)
    {
        to.SetTexture("_BaseMap", texture);
        to.SetTextureScale("_BaseMap", tiles);
        to.SetTextureOffset("_BaseMap", offset);
    }

    // ================================================================== the colours without light

    /// <summary>Lays every triangle into a square of its own.</summary>
    private static Part Cut(TreeKindBuilder.Reading reading, TreeSource.Part of, Material from, Material to, bool created)
    {
        int triangles = of.Triangles.Length / 3, row = Mathf.CeilToInt(Mathf.Sqrt(triangles)), cell = Mathf.Clamp(Side / row, 2, 16);
        int side = Mathf.Min(Side, row * cell);
        row = side / cell;
        var at = new Vector2[triangles * 3];
        for (int t = 0; t < triangles; t++)
        {
            // (More than fit: the last ones lie outside and are not measured.)
            float x = t % row * cell, y = t / row * cell;
            at[t * 3] = new Vector2(x + 0.2f, y + 0.2f) / side;
            at[t * 3 + 1] = new Vector2(x + cell - 0.3f, y + 0.2f) / side;
            at[t * 3 + 2] = new Vector2(x + 0.2f, y + cell - 0.3f) / side;
        }
        var part = new Part { From = from, To = to, Created = created, Corners = of.Triangles, Theirs = MeshOf(reading, of, at, null, true), Ours = MeshOf(reading, of, at, null, false) };
        // Which triangle a pixel shows is drawn, too: which row of a picture comes first is not the same everywhere.
        float[] where = Draw(to, to.FindPass("TreeLook"), part.Ours, side, Show.Where);
        part.Side = side;
        part.Where = new int[side * side];
        for (int i = 0; i < part.Where.Length; i++)
        {
            part.Where[i] = -1;
            if (!(where[i * 4 + 3] > 0.5f)) continue;
            int t = (int)(where[i * 4 + 1] * side) / cell * row + (int)(where[i * 4] * side) / cell;
            if (t < triangles) part.Where[i] = t;
        }
        return part;
    }

    /// <summary>
    /// A mesh with three vertices per triangle. <paramref name="at"/>: where they go in the picture (the lightmap's
    /// coordinates), or null. <paramref name="theirs"/>: with everything the tree's own mesh has.
    /// </summary>
    private static Mesh MeshOf(TreeKindBuilder.Reading reading, TreeSource.Part of, Vector2[] at, float[] factors, bool theirs)
    {
        TreeSource s = reading.Source;
        int n = of.Triangles.Length;
        var points = new Vector3[n];
        var normals = new Vector3[n];
        var tangents = new Vector4[n];
        var uvs = new Vector2[n];
        var colours = new Color[n];
        var second = new Vector4[n];
        var third = new Vector4[n];
        var fourth = new Vector4[n];
        var order = new int[n];
        for (int i = 0; i < n; i++)
        {
            int v = of.Triangles[i];
            order[i] = i;
            points[i] = new Vector3(s.Positions[v * 3], s.Positions[v * 3 + 1], s.Positions[v * 3 + 2]);
            normals[i] = s.Normals != null ? new Vector3(s.Normals[v * 3], s.Normals[v * 3 + 1], s.Normals[v * 3 + 2]) : Vector3.up;
            tangents[i] = s.Tangents != null ? new Vector4(s.Tangents[v * 4], s.Tangents[v * 4 + 1], s.Tangents[v * 4 + 2], s.Tangents[v * 4 + 3]) : new Vector4(1f, 0f, 0f, 1f);
            uvs[i] = new Vector2(s.Uvs[v * 2], s.Uvs[v * 2 + 1]);
            if (theirs)
            {
                colours[i] = reading.Colours[v];
                second[i] = at != null ? new Vector4(at[i].x, at[i].y, 0f, 0f) : reading.Second[v];
                third[i] = reading.Third[v];
                fourth[i] = reading.Fourth[v];
            }
            else
            {
                Color32 tint = new Color32(TreeTint.None, TreeTint.None, TreeTint.None, 255);
                if (factors != null) tint = new Color32(TreeTint.Pack(factors[v * 3]), TreeTint.Pack(factors[v * 3 + 1]), TreeTint.Pack(factors[v * 3 + 2]), 255);
                colours[i] = tint;
                second[i] = at != null ? new Vector4(at[i].x, at[i].y, 0f, 0f) : Vector4.zero; // no wind
            }
        }
        var mesh = new Mesh { name = "Tree Matcher", hideFlags = HideFlags.HideAndDontSave, indexFormat = IndexFormat.UInt32, vertices = points, normals = normals, tangents = tangents, colors = colours, uv = uvs };
        mesh.SetUVs(1, second);
        if (theirs)
        {
            mesh.SetUVs(2, third);
            mesh.SetUVs(3, fourth);
        }
        mesh.SetTriangles(order, 0);
        return mesh;
    }

    /// <summary>What the tree shader's TreeLook pass draws: its colours, those as Lit's Meta pass has them, or where in the picture a pixel is.</summary>
    private enum Show { Colours, Baked, Where }

    /// <summary>One pass of a material, into the squares. Four numbers per pixel; the fourth: is anything there?</summary>
    private static float[] Draw(Material material, int pass, Mesh mesh, int side, Show show)
    {
        var descriptor = new RenderTextureDescriptor(side, side, RenderTextureFormat.ARGBFloat, 0) { sRGB = false, msaaSamples = 1, useMipMap = false };
        RenderTexture target = RenderTexture.GetTemporary(descriptor), before = RenderTexture.active;
        var copy = new Texture2D(side, side, TextureFormat.RGBAFloat, false, true);
        var cmd = new CommandBuffer { name = "Tree Matcher" };
        try
        {
            cmd.SetRenderTarget(target);
            cmd.ClearRenderTarget(true, true, Color.clear);
            cmd.SetViewProjectionMatrices(Matrix4x4.identity, Matrix4x4.Ortho(0f, 1f, 0f, 1f, -1f, 1f));
            // What Unity's light baking tells the Meta pass: lay it out by the lightmap's coordinates, show the colours.
            cmd.SetGlobalVector("unity_MetaVertexControl", new Vector4(1f, 0f, 0f, 0f));
            cmd.SetGlobalVector("unity_MetaFragmentControl", new Vector4(1f, 0f, 0f, 0f));
            cmd.SetGlobalFloat("unity_OneOverOutputBoost", 1f);
            cmd.SetGlobalFloat("unity_MaxOutputValue", 100f);
            cmd.SetGlobalFloat("unity_UseLinearSpace", 1f);
            cmd.SetGlobalVector("unity_LightmapST", new Vector4(1f, 1f, 0f, 0f));
            cmd.SetGlobalFloat("_TreeLookWhere", show == Show.Where ? 1f : 0f);
            cmd.SetGlobalFloat("_TreeLookBaked", show == Show.Baked ? 1f : 0f);
            var block = new MaterialPropertyBlock();
            block.SetVector("unity_LightmapST", new Vector4(1f, 1f, 0f, 0f));
            cmd.DrawMesh(mesh, Matrix4x4.identity, material, 0, pass, block);
            // (Not left behind for others.)
            cmd.SetGlobalVector("unity_MetaVertexControl", Vector4.zero);
            cmd.SetGlobalVector("unity_MetaFragmentControl", Vector4.zero);
            // A shader still being compiled in the background would be drawn in plain cyan.
            bool later = ShaderUtil.allowAsyncCompilation;
            ShaderUtil.allowAsyncCompilation = false;
            try
            {
                Graphics.ExecuteCommandBuffer(cmd);
            }
            finally
            {
                ShaderUtil.allowAsyncCompilation = later;
            }
            RenderTexture.active = target;
            copy.ReadPixels(new Rect(0f, 0f, side, side), 0, 0, false);
            return copy.GetRawTextureData<float>().ToArray();
        }
        finally
        {
            RenderTexture.active = before;
            RenderTexture.ReleaseTemporary(target);
            Object.DestroyImmediate(copy);
            cmd.Release();
        }
    }

    // ================================================================== in the light

    /// <summary>
    /// A small scene for one part of a tree. The sun and the light of the sky are drawn apart and added up here: of each,
    /// another share may arrive, depending on how something is drawn.
    /// </summary>
    private sealed class Stage : IDisposable
    {
        private const int Size = 256, Sun = 0, Sky = 1;
        private static readonly Color Nothing = new Color(1f, 0f, 1f, 1f);

        private readonly PreviewRenderUtility scene;
        private readonly TreeKindBuilder.Reading reading;
        private readonly TreeSource.Part of;
        /// <summary>
        /// URP's Lit with everything the tree material has. In the game the two look the same; here only Lit is sure to be
        /// drawn like the tree's own material, so it stands in for the tree material.
        /// </summary>
        private readonly Material twin;
        /// <summary>What the tree's own material looks like in both lights.</summary>
        private readonly float[][] theirs;
        /// <summary>For each light: factors on what the tree shader itself shows here (null: it does not get this light), and the settings they are for.</summary>
        private readonly float[][] fair = new float[2][];
        private string fairFor;

        public Stage(TreeKindBuilder.Reading reading, TreeSource.Part of, Material from)
        {
            this.reading = reading;
            this.of = of;
            scene = new PreviewRenderUtility();
            try
            {
                scene.camera.clearFlags = CameraClearFlags.SolidColor;
                scene.camera.backgroundColor = Nothing;
                scene.camera.fieldOfView = 20f;
                scene.lights[0].color = Color.white;
                scene.lights[0].transform.rotation = Quaternion.Euler(40f, 30f, 0f);
                for (int i = 1; i < scene.lights.Length; i++) scene.lights[i].intensity = 0f;
                Shader lit = Shader.Find("Universal Render Pipeline/Lit");
                if (lit != null) twin = new Material(lit) { hideFlags = HideFlags.HideAndDontSave };
                // A copy: what is changed to draw it must not get into the tree's own material.
                var original = new Material(from) { hideFlags = HideFlags.HideAndDontSave };
                try
                {
                    theirs = Draw(original, null);
                }
                finally
                {
                    Object.DestroyImmediate(original);
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            scene.Cleanup();
            Object.DestroyImmediate(twin);
        }

        /// <summary>For the report: what this scene had to make up for.</summary>
        public string Note => fairFor == null ? "" : ", sun " + Note1(fair[Sun]) + ", sky " + Note1(fair[Sky]);

        private static string Note1(float[] f) => f == null ? "not seen" : Text((f[0] + f[1] + f[2]) / 3f);

        /// <summary>How like the original is the tree material as it is now, with these colours in the vertices?</summary>
        public TreeLikeness Look(Material to, float[] factors)
        {
            if (twin != null) Copy(to);
            bool painted = false;
            foreach (int v in of.Triangles) painted |= factors[v * 3] != 1f || factors[v * 3 + 1] != 1f || factors[v * 3 + 2] != 1f;
            // Lit knows neither colours in the vertices nor back sides with light of their own.
            if (twin != null && !painted && to.GetFloat("_FlipBack") < 0.5f) return Compare(theirs, Draw(twin, null), true, true);
            float[][] ours = Draw(to, factors);
            if (twin == null) return Compare(theirs, ours, true, true);
            Fair(to);
            for (int light = 0; light < 2; light++)
                if (fair[light] != null)
                    for (int i = 0; i < ours[light].Length; i++)
                        if (i % 4 != 3) ours[light][i] *= fair[light][i % 4];
            return Compare(theirs, ours, fair[Sun] != null, fair[Sky] != null);
        }

        /// <summary>
        /// Is the tree shader as bright here as its twin? If not, that is how this scene draws it and no difference between
        /// two trees: it must not get into the colours of the material.
        /// </summary>
        private void Fair(Material to)
        {
            string now = to.IsKeywordEnabled("_TREE_PBR") + " " + to.IsKeywordEnabled("_ALPHATEST_ON") + " " + Text(to.GetFloat("_Smoothness"));
            if (now == fairFor) return;
            fairFor = now;
            var plain = new Material(to) { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                plain.SetFloat("_FlipBack", 0f);
                var none = new float[reading.Source.VertexCount * 3];
                for (int i = 0; i < none.Length; i++) none[i] = 1f;
                float[][] lit = Draw(twin, null), ours = Draw(plain, none);
                for (int light = 0; light < 2; light++)
                {
                    TreeLikeness both = Compare(lit, ours, light == Sun, light == Sky);
                    if (!both.Known && !Compare(ours, lit, light == Sun, light == Sky).Known)
                    {
                        // Its holes leave nothing to see: that says nothing about the light, and the next try may be better.
                        fair[light] = new[] { 1f, 1f, 1f };
                        fairFor = null;
                        continue;
                    }
                    // (Many times apart: it does not get this light at all.)
                    fair[light] = both.Brightness > 0.2f && both.Brightness < 5f ? (float[])both.Gain.Clone() : null;
                }
            }
            finally
            {
                Object.DestroyImmediate(plain);
            }
        }

        private void Copy(Material to)
        {
            foreach (string name in new[] { "_BaseMap", "_BumpMap", "_EmissionMap" }) twin.SetTexture(name, to.GetTexture(name));
            twin.SetTextureScale("_BaseMap", to.GetTextureScale("_BaseMap"));
            twin.SetTextureOffset("_BaseMap", to.GetTextureOffset("_BaseMap"));
            foreach (string name in new[] { "_BaseColor", "_EmissionColor" }) twin.SetColor(name, to.GetColor(name));
            foreach (string name in new[] { "_Cutoff", "_AlphaClip", "_Cull", "_Smoothness", "_Metallic", "_BumpScale" }) twin.SetFloat(name, to.GetFloat(name));
            foreach (string name in new[] { "_ALPHATEST_ON", "_NORMALMAP", "_EMISSION" }) TreeMaterials.Keyword(twin, name, to.IsKeywordEnabled(name));
            bool shines = to.IsKeywordEnabled("_TREE_PBR");
            twin.SetFloat("_SpecularHighlights", shines ? 1f : 0f);
            twin.SetFloat("_EnvironmentReflections", shines ? 1f : 0f);
            TreeMaterials.Keyword(twin, "_SPECULARHIGHLIGHTS_OFF", !shines);
            TreeMaterials.Keyword(twin, "_ENVIRONMENTREFLECTIONS_OFF", !shines);
            twin.renderQueue = to.renderQueue;
        }

        /// <summary>
        /// The part from the front and from behind, once per light. <paramref name="factors"/>: null for a material that is
        /// not the tree shader's.
        /// </summary>
        private float[][] Draw(Material material, float[] factors)
        {
            Mesh mesh = MeshOf(reading, of, null, factors, factors == null);
            var all = new[] { new float[Size * Size * 8], new float[Size * Size * 8] };
            bool later = ShaderUtil.allowAsyncCompilation, instances = material.enableInstancing;
            ShaderUtil.allowAsyncCompilation = false;
            // As an ordinary object: instances get their light in another way.
            material.enableInstancing = false;
            try
            {
                Bounds box = mesh.bounds;
                float far = Mathf.Max(0.01f, box.extents.magnitude) / Mathf.Sin(10f * Mathf.Deg2Rad);
                scene.camera.nearClipPlane = far * 0.5f;
                scene.camera.farClipPlane = far * 2f;
                for (int shot = 0; shot < 4; shot++)
                {
                    int side = shot / 2, light = shot % 2;
                    // About as strong as they are on a clear day.
                    scene.lights[0].intensity = light == Sun ? 0.8f : 0f;
                    scene.ambientColor = light == Sun ? Color.black : new Color(0.5f, 0.5f, 0.5f);
                    Quaternion turn = Quaternion.Euler(12f, 20f + side * 180f, 0f);
                    scene.camera.transform.SetPositionAndRotation(box.center - turn * Vector3.forward * far, turn);
                    scene.BeginStaticPreview(new Rect(0f, 0f, Size, Size));
                    scene.DrawMesh(mesh, Matrix4x4.identity, material, 0);
                    scene.Render(true);
                    Texture2D picture = scene.EndStaticPreview();
                    try
                    {
                        Read(picture, all[light], side * Size * Size * 4);
                    }
                    finally
                    {
                        Object.DestroyImmediate(picture);
                    }
                }
                return all;
            }
            finally
            {
                material.enableInstancing = instances;
                ShaderUtil.allowAsyncCompilation = later;
                Object.DestroyImmediate(mesh);
            }
        }

        private static void Read(Texture2D picture, float[] to, int at)
        {
            Color32[] pixels = picture.GetPixels32();
            int w = picture.width, h = picture.height;
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++, at += 4)
                {
                    Color32 p = pixels[y * h / Size * w + x * w / Size];
                    // The background is one no tree has; the borders to it are left out, too.
                    if (p.r > p.g + 90 && p.b > p.g + 90) continue;
                    Color c = ((Color)p).linear;
                    to[at] = c.r;
                    to[at + 1] = c.g;
                    to[at + 2] = c.b;
                    to[at + 3] = 1f;
                }
        }

        /// <summary>Two such drawings in the lights that count, wherever one of them shows anything.</summary>
        private static TreeLikeness Compare(float[][] theirs, float[][] ours, bool sun, bool sky)
        {
            float[] a = Sum(theirs), b = Sum(ours);
            var where = new int[a.Length / 4];
            for (int i = 0; i < where.Length; i++) where[i] = a[i * 4 + 3] > 0.5f || b[i * 4 + 3] > 0.5f ? 0 : -1;
            return new TreeLikeness(a, b, where, 1);

            float[] Sum(float[][] of)
            {
                var sum = new float[of[Sun].Length];
                for (int i = 0; i < sum.Length; i++) sum[i] = (sun ? of[Sun][i] : 0f) + (sky ? of[Sky][i] : 0f);
                return sum;
            }
        }
    }
}
#endif
