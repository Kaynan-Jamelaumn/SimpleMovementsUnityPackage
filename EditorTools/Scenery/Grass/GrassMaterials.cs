#if UNITY_EDITOR
using UnityEditor;
using UnityEngine;

/// <summary>
/// Makes a material with the SimpleMovements/Grass shader that looks like the one a tuft already has: colours, colour
/// patches and wind of the usual stylised grass shader graphs (top and bottom colour, a noise texture that travels as
/// wind), or simply the colour and texture of a Lit material.
/// </summary>
public static class GrassMaterials
{
    public const string ShaderName = "SimpleMovements/Grass";
    private const string NoiseName = "Grass Noise";
    private const int NoiseSize = 256;

    public static Shader Shader => UnityEngine.Shader.Find(ShaderName);

    public static bool IsGrass(Material material) => material != null && material.shader != null && material.shader.name == ShaderName;

    /// <summary>
    /// The grass material for a tuft that has <paramref name="from"/> now (null: the shader's own look): that material
    /// itself when it is one already, one converted earlier, else a new one in the project's grass folder.
    /// </summary>
    public static Material For(Material from, string name, out bool created)
    {
        created = false;
        if (IsGrass(from)) return from;
        string file = SMAssetsEditor.CleanFileName((from != null ? from.name : name) + " Grass.mat");
        string path = SMAssetsEditor.Folder(SMAssets.Grass) + "/" + file;
        Material made = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (IsGrass(made)) return made;
        made = new Material(Shader) { name = System.IO.Path.GetFileNameWithoutExtension(file), enableInstancing = true };
        Convert(from, made);
        AssetDatabase.CreateAsset(made, AssetDatabase.GenerateUniqueAssetPath(path));
        created = true;
        return made;
    }

    /// <summary>Fills a grass material in from another one.</summary>
    public static void Convert(Material from, Material to)
    {
        if (from == null)
        {
            to.SetTexture("_WindMap", Noise());
            to.SetTexture("_VariationMap", Noise());
            return;
        }

        // ---------------------------------------------------------------- colours
        bool plain = !Colour(from, out Color top, "_Top_Color", "_TopColor", "_Tip_Color", "_TipColor", "_Color_Top", "_ColorTop");
        if (plain) top = Colour(from, out Color own, "_BaseColor", "_Base_Color", "_Color") ? own : to.GetColor("_TopColor");
        to.SetColor("_TopColor", Opaque(top));
        if (!Colour(from, out Color bottom, "_Bottom_Color", "_BottomColor", "_Root_Color", "_RootColor", "_Color_Bottom", "_ColorBottom"))
            bottom = new Color(top.r * 0.75f, top.g * 0.75f, top.b * 0.75f);
        to.SetColor("_BottomColor", Opaque(bottom));
        if (Number(from, out float gradient, "_Gradient_Strenght", "_Gradient_Strength", "_GradientStrength")) to.SetFloat("_Gradient", Mathf.Clamp(gradient, 0.1f, 5f));

        // ---------------------------------------------------------------- patches of another colour
        bool patches = Picture(from, out Texture variation, "_Variation_Texture", "_VariationTexture", "_Color_Variation", "_Variation_Map", "_VariationMap");
        if (Colour(from, out Color patch, "_Color_Variation", "_ColorVariation", "_Variation_Color", "_VariationColor")) to.SetColor("_VariationColor", patch);
        else if (plain) to.SetColor("_VariationColor", new Color(top.r * 0.85f, top.g * 0.9f, top.b * 0.7f, 0.5f));
        to.SetTexture("_VariationMap", patches ? variation : Noise());
        if (Number(from, out float patchScale, "_Color_Variation_Scale", "_ColorVariationScale", "_Variation_Scale", "_VariationScale")) to.SetFloat("_VariationScale", patchScale);
        if (Direction(from, out Vector4 offset, "_Variation_Offset", "_VariationOffset")) to.SetVector("_VariationOffset", offset);

        // ---------------------------------------------------------------- wind
        if (Picture(from, out Texture wind, "_Wind_Line", "_WindLine", "_Wind_Noise", "_WindNoise", "_Wind_Texture", "_WindTexture", "_Wind_Map", "_WindMap"))
        {
            // The graph reads the noise at (place + direction * speed * time): its pattern travels against the direction. It
            // pushes blades by the same amount along x, y and z.
            to.SetTexture("_WindMap", wind);
            if (Number(from, out float scale, "_Wind_Line_Scale", "_WindLineScale", "_Wind_Scale", "_WindScale")) to.SetFloat("_WindScale", scale);
            if (Direction(from, out Vector4 against, "_Wind_Direction", "_WindDirection") && new Vector2(against.x, against.y).sqrMagnitude > 1e-8f)
            {
                Vector2 travels = -new Vector2(against.x, against.y).normalized;
                to.SetVector("_WindDirection", new Vector4(travels.x, travels.y, 0f, 0f));
            }
            to.SetVector("_WindLean", new Vector4(1f, 1f, 0f, 0f));
            to.SetFloat("_WindStretch", 1f);
            to.SetFloat("_WindUneven", 0.25f);
            to.SetFloat("_WindFlutter", 0f);
            if (Number(from, out float speed, "_Wind_Speed", "_WindSpeed")) to.SetFloat("_WindSpeed", speed);
            if (Number(from, out float strength, "_Wind_Strength", "_WindStrength")) to.SetFloat("_WindStrength", strength);
            if (Number(from, out float reach, "_Wind_Gradient", "_WindGradient")) to.SetFloat("_WindGradient", Mathf.Clamp(reach, 0f, 2f));
            if (Number(from, out float calm, "_Offset", "_Wind_Offset", "_WindOffset")) to.SetFloat("_WindCalm", Mathf.Clamp01(calm));
        }
        else to.SetTexture("_WindMap", Noise());
        if (Colour(from, out Color gust, "_Wind_Color", "_WindColor")) to.SetColor("_WindColor", gust);
        else if (plain) to.SetColor("_WindColor", new Color(Mathf.Lerp(top.r, 1f, 0.25f), Mathf.Lerp(top.g, 1f, 0.25f), Mathf.Lerp(top.b, 1f, 0.25f), 0.5f));

        // ---------------------------------------------------------------- cards and flowers: a texture with holes
        bool cut = from.IsKeywordEnabled("_ALPHATEST_ON") || from.renderQueue >= 2450;
        if (plain && Picture(from, out Texture map, "_BaseMap", "_MainTex", "_Base_Map", "_BaseColorMap", "_Albedo"))
        {
            to.SetTexture("_BaseMap", map);
            to.SetFloat("_Textured", 1f);
            to.EnableKeyword("_GRASS_TEXTURE");
            to.SetFloat("_Cutoff", !cut ? 0f : Number(from, out float cutoff, "_Cutoff", "_AlphaCutoff", "_Alpha_Clip_Threshold") ? Mathf.Clamp01(cutoff) : 0.5f);
        }
    }

    // ------------------------------------------------------------------ reading a material, whichever names it uses
    private static bool Colour(Material from, out Color value, params string[] names)
    {
        foreach (string name in names)
            if (from.HasColor(name))
            {
                value = from.GetColor(name);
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

    private static bool Direction(Material from, out Vector4 value, params string[] names)
    {
        foreach (string name in names)
            if (from.HasVector(name))
            {
                value = from.GetVector(name);
                return true;
            }
        value = default;
        return false;
    }

    private static bool Picture(Material from, out Texture value, params string[] names)
    {
        foreach (string name in names)
            if (from.HasTexture(name) && from.GetTexture(name) != null)
            {
                value = from.GetTexture(name);
                return true;
            }
        value = null;
        return false;
    }

    private static Color Opaque(Color c) => new Color(c.r, c.g, c.b, 1f);

    // ------------------------------------------------------------------ a noise of the package's own
    /// <summary>Soft clouds that repeat without a seam, for the wind and the patches of materials that have no texture for them.</summary>
    public static Texture2D Noise()
    {
        string path = SMAssetsEditor.Folder(SMAssets.Grass) + "/" + NoiseName + ".asset";
        Texture2D texture = AssetDatabase.LoadAssetAtPath<Texture2D>(path);
        if (texture != null) return texture;
        texture = new Texture2D(NoiseSize, NoiseSize, TextureFormat.R8, true, true) { name = NoiseName, wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Trilinear };
        var pixels = new byte[NoiseSize * NoiseSize];
        float[] clouds = GrassScatter.Clouds(NoiseSize, 5);
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)Mathf.RoundToInt(255f * clouds[i]);
        texture.SetPixelData(pixels, 0);
        texture.Apply(true, false);
        AssetDatabase.CreateAsset(texture, path);
        return texture;
    }
}
#endif
