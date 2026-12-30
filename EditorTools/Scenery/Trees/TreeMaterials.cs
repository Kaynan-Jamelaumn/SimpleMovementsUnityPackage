#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>
/// Makes a material with the SimpleMovements/Tree shader that looks like the one a tree already has: its textures, colours,
/// holes, normal map, shine and glow, whichever names its shader has for them.
/// </summary>
public static class TreeMaterials
{
    public const string ShaderName = "SimpleMovements/Tree";
    /// <summary>A tag on a material made here: which one it was made from.</summary>
    private const string SourceTag = "TreeSource";
    /// <summary>Another tag: by which version of these rules (<see cref="Rules"/>).</summary>
    private const string RulesTag = "TreeRules";

    /// <summary>Counts up whenever trees are converted better than before: what was made earlier is then made again.</summary>
    public const int Rules = 4;

    /// <summary>Was it converted by an earlier version?</summary>
    public static bool IsOld(Material made) =>
        IsTree(made) && made.GetTag(SourceTag, false, "").Length > 0 && !(int.TryParse(made.GetTag(RulesTag, false, "0"), out int rules) && rules >= Rules);

    public static Shader Shader => UnityEngine.Shader.Find(ShaderName);

    public static bool IsTree(Material material) => material != null && material.shader != null && material.shader.name == ShaderName;

    /// <summary>
    /// The tree material for a part of a tree that has <paramref name="from"/> now: that material itself when it is one
    /// already, one converted earlier, else a new one in the project's tree folder.
    /// </summary>
    /// <param name="again">
    /// Null, or: a material converted earlier is filled in anew, once for all kinds that share it, and put on this list.
    /// </param>
    public static Material For(Material from, string name, out bool created, HashSet<Material> again = null)
    {
        created = false;
        if (IsTree(from)) return from;
        string source = Identity(from), folder = SMAssetsEditor.Folder(SMAssets.Trees);
        string file = SMAssetsEditor.CleanFileName((from != null ? from.name : name) + " Tree");
        // Two packs may both have a "Leaves": each gets a file of its own.
        for (int i = 0; i < 1000; i++)
        {
            var there = AssetDatabase.LoadAssetAtPath<Material>(folder + "/" + file + (i > 0 ? " " + i : "") + ".mat");
            if (there == null) break;
            if (!IsTree(there) || there.GetTag(SourceTag, false, "") != source) continue;
            bool old = IsOld(there);
            if (!(again != null && again.Add(there)) && !old) return there;
            Undo.RegisterCompleteObjectUndo(there, "Match Tree Colours");
            var empty = new Material(Shader);
            there.CopyPropertiesFromMaterial(empty);
            UnityEngine.Object.DestroyImmediate(empty);
            Convert(from, there);
            Sign(there, source);
            TreeBaker.Combine(from, there);
            EditorUtility.SetDirty(there);
            created = true;
            return there;
        }
        var made = new Material(Shader) { name = file };
        Convert(from, made);
        Sign(made, source);
        AssetDatabase.CreateAsset(made, AssetDatabase.GenerateUniqueAssetPath(folder + "/" + file + ".mat"));
        TreeBaker.Combine(from, made);
        EditorUtility.SetDirty(made);
        created = true;
        return made;
    }

    private static void Sign(Material made, string source)
    {
        made.SetOverrideTag(SourceTag, source);
        made.SetOverrideTag(RulesTag, Rules.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    /// <summary>The name of an asset that never changes; empty for what is no asset.</summary>
    internal static string Identity(UnityEngine.Object o) =>
        o != null && AssetDatabase.TryGetGUIDAndLocalFileIdentifier(o, out string guid, out long id) ? guid + "/" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";

    /// <summary>The material this one was made from, or null when that is gone or it was not made here.</summary>
    public static Material SourceOf(Material made)
    {
        if (!IsTree(made)) return null;
        string source = made.GetTag(SourceTag, false, "");
        if (source.Length == 0) return null;
        foreach (UnityEngine.Object o in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GUIDToAssetPath(source.Split('/')[0])))
            if (o is Material m && Identity(m) == source) return m;
        return null;
    }

    /// <summary>One of URP's or Unity's own simple shaders: every name it has is known.</summary>
    public static bool IsPlain(Material material)
    {
        string shader = material != null && material.shader != null ? material.shader.name : "";
        return IsLit(shader) || IsSimple(shader);
    }

    /// <summary>URP's Lit, or Unity's old Standard: with reflections, and perhaps metal.</summary>
    internal static bool IsLit(Material material) => material != null && material.shader != null && IsLit(material.shader.name);

    private static bool IsLit(string shader) =>
        shader == "Universal Render Pipeline/Lit" || shader == "Universal Render Pipeline/Complex Lit" || shader == "Standard" || shader == "Standard (Specular setup)";

    private static bool IsSimple(string shader) =>
        shader == "Universal Render Pipeline/Simple Lit" || shader == "Universal Render Pipeline/Baked Lit" || shader == "Universal Render Pipeline/Unlit" || shader.StartsWith("Legacy Shaders/", StringComparison.Ordinal);

    // ------------------------------------------------------------------ what it is

    private static readonly string[] LeafWords = { "leaf", "leaves", "foliage", "needle", "frond", "crown", "canopy", "blossom", "folha", "copa", "blatt" };
    private static readonly string[] WoodWords = { "bark", "trunk", "wood", "branch", "stem", "log", "tronco", "casca", "galho", "rinde", "ast" };

    /// <summary>What a material is on a tree, as far as its name tells. (Its holes are looked at triangle by triangle.)</summary>
    public static TreeRole RoleOf(Material material)
    {
        if (material == null) return TreeRole.Auto;
        bool leaves = Has(material.name, LeafWords), wood = Has(material.name, WoodWords);
        if (leaves != wood) return leaves ? TreeRole.Leaves : TreeRole.Wood;
        // A shader for bark is on bark; one for foliage is often on the trunk, too.
        return !leaves && material.shader != null && Has(Path.GetFileName(material.shader.name), WoodWords) ? TreeRole.Wood : TreeRole.Auto;
    }

    private static bool Has(string name, string[] words)
    {
        foreach (string word in TreeWords.In(name))
            foreach (string w in words)
                if (w.Length <= 3 ? word == w : word.StartsWith(w, StringComparison.Ordinal)) return true;
        return false;
    }

    /// <summary>Is a shape cut out of its texture?</summary>
    public static bool HasHoles(Material material)
    {
        if (material == null) return false;
        if (IsTree(material)) return material.IsKeywordEnabled("_ALPHATEST_ON");
        // From 2450 on: cut out, or drawn over what is behind it.
        return material.IsKeywordEnabled("_ALPHATEST_ON") || material.renderQueue >= 2450;
    }

    // ------------------------------------------------------------------ converting

    /// <summary>Fills a tree material in from another one.</summary>
    public static void Convert(Material from, Material to)
    {
        to.enableInstancing = true; // for falling leaves and devices without compute shaders
        if (from == null) return;
        string shader = from.shader != null ? from.shader.name : "";
        bool lit = IsLit(shader), simple = IsSimple(shader) || shader.Contains("Unlit");

        // ---------------------------------------------------------------- colours and holes
        if (Picture(from, to, "_BaseMap", "_BaseMap", "_MainTex", "_Base_Map", "_BaseColorMap", "_BaseColor_Map", "_Albedo", "_AlbedoMap", "_Albedo_Map", "_BaseTexture", "_Base_Texture",
            "_Diffuse", "_DiffuseMap", "_Texture", "_MainTexture", "_Main_Texture", "_Leaf_Texture", "_LeafTexture", "_LeavesTexture", "_Bark_Texture", "_BarkTexture", "_TrunkBaseColorMap", "_LeafBaseColorMap",
            // (Shader graphs may call a texture what others call a colour.)
            "_Base_Color", "_BaseColor", "_Color", "_ColorMap", "_Color_Map", "_ColorTexture", "_Color_Texture", "_Leaf_Color", "_Bark_Color", "_ZL_Base_Color") == null
            && !lit && !simple) to.SetTexture("_BaseMap", FirstPicture(from));
        if (Colour(from, out Color colour, "_BaseColor", "_Color", "_Base_Color", "_MainColor", "_Main_Color", "_Tint", "_TintColor", "_Tint_Color", "_AlbedoColor", "_Albedo_Color", "_Leaf_Color", "_LeafColor", "_Leaves_Color",
            "_Bark_Color", "_BarkColor", "_ColorTint", "_Color_Tint", "_DiffuseColor")) to.SetColor("_BaseColor", colour);
        bool holes = HasHoles(from);
        if (Number(from, out float cutoff, "_Cutoff", "_AlphaCutoff", "_Alpha_Cutoff", "_AlphaClipThreshold", "_Alpha_Clip_Threshold", "_AlphaClip_Threshold", "_Alpha_Clip", "_Cutout", "_MaskClipValue") && cutoff > 0.01f && cutoff < 1f)
            SetHoles(to, holes, cutoff);
        else SetHoles(to, holes, 0.5f);
        // Seen from both sides? Shader graphs do not say so in the material: their leaf cards nearly always are.
        bool known = Number(from, out float cull, "_Cull", "_CullMode", "_Cull_Mode", "_RenderFace", "_TwoSided");
        if (known && from.HasFloat("_TwoSided") && !from.HasFloat("_Cull")) cull = cull > 0.5f ? 0f : 2f;
        to.SetFloat("_Cull", known && (cull == 0f || cull == 1f || cull == 2f) ? cull : holes ? 0f : 2f);
        // URP's Lit shader gives back sides the light of the front; most others turn it around.
        to.SetFloat("_FlipBack", lit || simple ? 0f : 1f);

        // ---------------------------------------------------------------- light
        bool shines = !simple && !(from.IsKeywordEnabled("_SPECULARHIGHLIGHTS_OFF") && from.IsKeywordEnabled("_ENVIRONMENTREFLECTIONS_OFF"));
        float smoothness = Number(from, out float smooth, "_Smoothness", "_Glossiness", "_Smoothness_Strength", "_SmoothnessStrength", "_Gloss") ? smooth : lit ? 0.5f : 0.1f;
        // The tree shader has one number for all of it: that of the texture as a whole.
        if (!from.IsKeywordEnabled("_SMOOTHNESS_TEXTURE_ALBEDO_CHANNEL_A") && TreePixels.Read(ShineOf(from, lit), false) is TreePixels shine) smoothness *= shine.Average.a;
        SetShine(to, shines, smoothness);
        // No tree is made of metal. Where a material says so, the number is often one its shader does not use, or stands for
        // other things on the same sheet of colours; and metal takes nearly all light from the leaves. What it really does to
        // the colours, TreeMatcher sees.
        to.SetFloat("_Metallic", 0f);

        Texture bumps = Picture(from, to, "_BumpMap", "_BumpMap", "_NormalMap", "_Normal_Map", "_Normal", "_NormalTexture", "_Normal_Texture", "_Base_Normal", "_BaseNormal", "_ZL_Normal", "_Bump_Map", "_BumpTex", "_LeafNormalMap", "_TrunkNormalMap");
        to.SetFloat("_UseBumpMap", bumps != null ? 1f : 0f);
        Keyword(to, "_NORMALMAP", bumps != null);
        if (Number(from, out float bumpScale, "_BumpScale", "_NormalScale", "_Normal_Scale", "_NormalStrength", "_Normal_Strength", "_Normal_Intensity")) to.SetFloat("_BumpScale", bumpScale);

        // ---------------------------------------------------------------- glow
        bool glows = Colour(from, out Color glow, "_EmissionColor", "_Emission_Color", "_EmissiveColor") && glow.maxColorComponent > 0.001f && (!(lit || simple) || from.IsKeywordEnabled("_EMISSION"));
        if (glows)
        {
            Texture map = Picture(from, to, "_EmissionMap", "_EmissionMap", "_Emission_Map", "_EmissiveColorMap", "_Emission");
            // A shader graph's glow colour without a texture may be there for nothing.
            glows = map != null || lit || simple;
            // (Colours come as a picture shows them; this one of ours is a strength of light.)
            to.SetColor("_EmissionColor", IsLinear ? glow.linear : glow);
        }
        to.SetFloat("_UseEmission", glows ? 1f : 0f);
        Keyword(to, "_EMISSION", glows);
    }

    /// <summary>The texture that says how smooth it is, if its shader looks at it.</summary>
    private static Texture ShineOf(Material from, bool lit)
    {
        bool own = lit && from.IsKeywordEnabled("_SPECULAR_SETUP");
        string name = own ? "_SpecGlossMap" : "_MetallicGlossMap";
        if (lit && !from.IsKeywordEnabled("_METALLICSPECGLOSSMAP") && !from.IsKeywordEnabled(own ? "_SPECGLOSSMAP" : "_METALLICGLOSSMAP")) return null;
        return from.HasTexture(name) ? from.GetTexture(name) : null;
    }

    /// <summary>Cuts a shape out of the texture, or does not.</summary>
    internal static void SetHoles(Material to, bool holes, float cutoff)
    {
        to.SetFloat("_AlphaClip", holes ? 1f : 0f);
        to.SetFloat("_Cutoff", cutoff);
        Keyword(to, "_ALPHATEST_ON", holes);
        to.SetOverrideTag("RenderType", holes ? "TransparentCutout" : "Opaque");
        to.renderQueue = holes ? 2450 : -1;
    }

    /// <summary>Does it reflect the sun and the sky, and how smooth is it?</summary>
    internal static void SetShine(Material to, bool shines, float smoothness)
    {
        to.SetFloat("_Lit", shines ? 1f : 0f);
        to.SetFloat("_Smoothness", Mathf.Clamp01(smoothness));
        Keyword(to, "_TREE_PBR", shines);
    }

    // ------------------------------------------------------------------ reading a material, whichever names it uses
    internal static void Keyword(Material material, string keyword, bool on)
    {
        if (on) material.EnableKeyword(keyword);
        else material.DisableKeyword(keyword);
    }

    private static bool IsLinear => QualitySettings.activeColorSpace == ColorSpace.Linear;

    /// <summary>The first of these colours that is there, as a picture would show it (sRGB).</summary>
    private static bool Colour(Material from, out Color value, params string[] names)
    {
        foreach (string name in names)
            if (from.HasColor(name))
            {
                value = from.GetColor(name);
                // Colours marked HDR are strengths of light. Taken for the others they would come out far too dark.
                int at = from.shader.FindPropertyIndex(name);
                if (IsLinear && at >= 0 && (from.shader.GetPropertyFlags(at) & ShaderPropertyFlags.HDR) != 0) value = value.gamma;
                return true;
            }
        value = default;
        return false;
    }

    private static bool Number(Material from, out float value, params string[] names)
    {
        foreach (string name in names)
            if (from.HasFloat(name))
            {
                value = from.GetFloat(name);
                return true;
            }
        value = 0f;
        return false;
    }

    /// <summary>Takes the first of these textures that is there, with its tiling.</summary>
    private static Texture Picture(Material from, Material to, string property, params string[] names)
    {
        foreach (string name in names)
        {
            Texture texture = from.HasTexture(name) ? from.GetTexture(name) : null;
            if (texture == null) continue;
            to.SetTexture(property, texture);
            if (property == "_BaseMap")
            {
                to.SetTextureScale(property, from.GetTextureScale(name));
                to.SetTextureOffset(property, from.GetTextureOffset(name));
            }
            return texture;
        }
        return null;
    }

    /// <summary>A shader nobody has heard of: its first texture that is no normal map is most likely its colour.</summary>
    private static Texture FirstPicture(Material from)
    {
        foreach (string name in from.GetTexturePropertyNames())
        {
            Texture texture = from.GetTexture(name);
            if (!(texture is Texture2D) || IsNoColour(name)) continue;
            var importer = AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(texture)) as TextureImporter;
            if (importer == null || importer.textureType == TextureImporterType.Default && importer.sRGBTexture) return texture;
        }
        return null;
    }

    /// <summary>Does a texture property's name say that it holds no colours?</summary>
    internal static bool IsNoColour(string name) => Array.Exists(NoColours, word => name.IndexOf(word, StringComparison.OrdinalIgnoreCase) >= 0);

    private static readonly string[] NoColours = { "normal", "bump", "noise", "wind", "mask", "rough", "metal", "smooth", "occlusion", "height", "emis", "unity_", "alpha", "opacity", "variation", "gradient", "gather" };
}

/// <summary>The words in the names of assets and objects: "SM_StandardTree.01_HP" has sm, standard, tree and hp.</summary>
internal static class TreeWords
{
    public static System.Collections.Generic.IEnumerable<string> In(string name)
    {
        int start = -1;
        for (int i = 0; i <= name.Length; i++)
        {
            bool letter = i < name.Length && char.IsLetter(name[i]);
            // A capital begins a word, unless it stands among capitals.
            bool begins = letter && start >= 0 && char.IsUpper(name[i]) && (!char.IsUpper(name[i - 1]) || i + 1 < name.Length && char.IsLower(name[i + 1]));
            if (start >= 0 && (!letter || begins))
            {
                yield return name.Substring(start, i - start).ToLowerInvariant();
                start = -1;
            }
            if (letter && start < 0) start = i;
        }
    }
}
#endif
