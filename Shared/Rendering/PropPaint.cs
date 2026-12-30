using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The materials and colours of models made by <see cref="PropMesh"/>. One small texture holds every colour (32 steps of red,
/// green and blue), so any number of colours is one material per <see cref="PaintFinish"/>.
/// <para>The materials are assets in a Resources folder ("PropPaint": Paint Matte, Paint Glossy, Paint Metal, Paint Glow) - change
/// them to change every model. In a project without URP they are made from the pipeline's own default material.</para>
/// </summary>
public static class PropPaint
{
    /// <summary>Size of the colour texture: 32 red steps by 8 blocks of blue across, 32 green steps by 4 blocks of blue up.</summary>
    public const int Width = 256, Height = 128;
    /// <summary>The glow a full colour stands for (the emission strength of the glow material).</summary>
    public const float BrightestGlow = 4f;
    /// <summary>The folder inside Resources.</summary>
    public const string Folder = "PropPaint";

    private const int Steps = 32, Last = Steps - 1;
    private static readonly string[] Names = { "Paint Matte", "Paint Glossy", "Paint Metal", "Paint Glow" };
    private static readonly Material[] materials = new Material[Names.Length];
    private static Texture2D colors;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        for (int i = 0; i < materials.Length; i++)
            materials[i] = null;
        colors = null;
    }

    // ------------------------------------------------------------------ colours (any thread)

    /// <summary>Where a colour is in the texture.</summary>
    public static Vector2 UV(Color color)
    {
        int r = Step(color.r), g = Step(color.g), b = Step(color.b);
        return new Vector2((r + Steps * (b & 7) + 0.5f) / Width, (g + Steps * (b >> 3) + 0.5f) / Height);
    }

    /// <summary>Where the colour of something that glows is: brightness and colour in one (the glow material multiplies it).</summary>
    public static Vector2 GlowUV(Color color, float strength)
    {
        // Emission is added in linear light, the texture is stored for the eye (sRGB).
        float k = Mathf.Clamp(strength, 0f, BrightestGlow) / BrightestGlow;
        return UV(new Color(ToEye(color.r * k), ToEye(color.g * k), ToEye(color.b * k)));
    }

    /// <summary>The colour at a place of the texture (tests, icons).</summary>
    public static Color At(Vector2 uv)
    {
        int x = Mathf.Clamp((int)(uv.x * Width), 0, Width - 1), y = Mathf.Clamp((int)(uv.y * Height), 0, Height - 1);
        return Texel(x, y);
    }

    private static int Step(float v) => Mathf.Clamp(Mathf.RoundToInt(v * Last), 0, Last);
    private static float ToEye(float v) => v <= 0.0031308f ? v * 12.92f : 1.055f * Mathf.Pow(v, 1f / 2.4f) - 0.055f;

    private static Color Texel(int x, int y)
    {
        int r = x % Steps, g = y % Steps, b = x / Steps + (y / Steps << 3);
        return new Color(r / (float)Last, g / (float)Last, b / (float)Last, 1f);
    }

    // ------------------------------------------------------------------ materials (main thread)

    /// <summary>The material of a finish (a building's wall and trim are matte paint away from the building).</summary>
    public static Material Of(PaintFinish finish)
    {
        if ((int)finish >= Names.Length)
            finish = PaintFinish.Matte;
        int i = (int)finish;
        if (materials[i] != null)
            return materials[i];
        var asset = Load<Material>(Names[i]);
        bool works = asset != null && asset.shader != null && asset.shader.isSupported && asset.shader.name != "Hidden/InternalErrorShader";
        return materials[i] = works ? asset : Make(finish);
    }

    // (Also from a Resources folder that was put into another one.)
    private static T Load<T>(string name) where T : Object
    {
        T asset = Resources.Load<T>(Folder + "/" + name);
        return asset != null ? asset : Resources.Load<T>("Resources/" + Folder + "/" + name);
    }

    /// <summary>The materials of a model, one per sub-mesh.</summary>
    public static Material[] For(PropMesh model) => For(model.UsedFinishes());

    /// <summary>The materials of these finishes, in their order.</summary>
    public static Material[] For(IReadOnlyList<PaintFinish> finishes)
    {
        if (finishes == null || finishes.Count == 0)
            return new[] { Of(PaintFinish.Matte) };
        var result = new Material[finishes.Count];
        for (int i = 0; i < result.Length; i++)
            result[i] = Of(finishes[i]);
        return result;
    }

    /// <summary>
    /// A few of the colours a painted model has, by chance (the pieces it breaks into). Null when <paramref name="renderer"/> does not
    /// show such a model, or its mesh cannot be read.
    /// </summary>
    public static Color[] ColorsOf(Renderer renderer, int count)
    {
        Material shown = renderer != null ? renderer.sharedMaterial : null;
        bool painted = false;
        for (int i = 0; i < materials.Length && shown != null; i++)
            painted |= materials[i] == shown;
        if (!painted || !renderer.TryGetComponent(out MeshFilter filter) || filter.sharedMesh == null || !filter.sharedMesh.isReadable)
            return null;
        Vector2[] uv = filter.sharedMesh.uv;
        if (uv.Length == 0)
            return null;
        var some = new Color[Mathf.Max(1, count)];
        for (int i = 0; i < some.Length; i++)
            some[i] = At(uv[Random.Range(0, uv.Length)]);
        return some;
    }

    /// <summary>The texture with every colour.</summary>
    public static Texture2D Colors
    {
        get
        {
            if (colors != null)
                return colors;
            colors = Load<Texture2D>("Paint Colors");
            return colors != null ? colors : colors = MakeColors();
        }
    }

    private static Texture2D MakeColors()
    {
        var pixels = new Color32[Width * Height];
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                pixels[y * Width + x] = Texel(x, y);
        var made = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
        {
            name = "Paint Colors", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave,
        };
        made.SetPixels32(pixels);
        made.Apply(false, true);
        return made;
    }

    /// <summary>A copy of the pipeline's default material (taken from a primitive, so it fits any pipeline) with the colours on it.</summary>
    private static Material Make(PaintFinish finish)
    {
        GameObject probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
        var renderer = probe.GetComponent<Renderer>();
        Material template = renderer != null ? renderer.sharedMaterial : null;
        if (Application.isPlaying) Object.Destroy(probe);
        else Object.DestroyImmediate(probe);

        Material m = template != null ? new Material(template) : new Material(UnityVersionCompat.DefaultLitShader);
        m.name = Names[(int)finish];
        m.hideFlags = HideFlags.DontSave;
        m.color = Color.white;
        m.mainTexture = Colors;
        if (m.HasProperty("_BaseColorMap")) m.SetTexture("_BaseColorMap", Colors); // HDRP
        float smooth = finish == PaintFinish.Glossy ? 0.82f : finish == PaintFinish.Metal ? 0.5f : 0.08f;
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", smooth);
        if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smooth);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", finish == PaintFinish.Metal ? 0.75f : 0f);
        if (finish == PaintFinish.Glow)
        {
            m.EnableKeyword("_EMISSION");
            m.globalIlluminationFlags = UnityVersionCompat.RealtimeEmissionGI;
            if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", Colors);
            m.SetColor("_EmissionColor", Color.white * BrightestGlow);
        }
        return m;
    }
}
