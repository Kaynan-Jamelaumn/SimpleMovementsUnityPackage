using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Some of a house's walls: "Walls", "Ground Floor", "Inside". They can be given another material, texture or colour, and
/// show it at every distance. They belong to a <see cref="HouseModel"/>, see <see cref="HouseModel.Walls"/>.
/// </summary>
[Serializable]
public class HouseWall
{
    /// <summary>Where walls are.</summary>
    public enum Place
    {
        /// <summary>Outside: what most of the house is made of.</summary>
        Outside,
        /// <summary>Outside, below: a ground floor made of something else than the walls above it.</summary>
        GroundFloor,
        /// <summary>In the rooms.</summary>
        Inside
    }

    /// <summary>One of the materials of a renderer.</summary>
    [Serializable]
    private struct Part
    {
        public Renderer renderer;
        public int slot;
        public Material original;
    }

    [SerializeField] private string name;
    [SerializeField] private Place place;
    [Tooltip("Another material for these walls. Empty = the one they were made with.")]
    [SerializeField] private Material material;
    [Tooltip("Another texture on the walls' material, for this house only. Empty = the material's own.")]
    [SerializeField] private Texture2D texture;
    [Tooltip("Metres of wall one repeat of the texture covers.")]
    [SerializeField, Min(0.1f)] private float textureMetres = HouseModel.MetresPerRepeat;
    [Tooltip("Colour these walls with the colour beside it instead of the material's own.")]
    [SerializeField] private bool tinted;
    [SerializeField] private Color tint = Color.white;
    [SerializeField] private Part[] parts = new Part[0];

    /// <summary>What the inspector calls them.</summary>
    public string Name => name;

    public Place Where => place;

    /// <summary>The material they were made with.</summary>
    public Material OriginalMaterial => parts.Length > 0 ? parts[0].original : null;

    /// <summary>Their material. Set it to null to go back to the one they were made with.</summary>
    public Material Material
    {
        get => material != null ? material : OriginalMaterial;
        set
        {
            material = value == OriginalMaterial ? null : value;
            ApplyMaterial();
        }
    }

    /// <summary>A texture used instead of the material's own on this house only (null = the material's own).</summary>
    public Texture2D Texture
    {
        get => texture;
        set
        {
            texture = value;
            ApplyLook();
        }
    }

    /// <summary>Metres of wall one repeat of <see cref="Texture"/> covers.</summary>
    public float TextureMetres
    {
        get => textureMetres;
        set
        {
            textureMetres = Mathf.Max(0.1f, value);
            ApplyLook();
        }
    }

    /// <summary>A colour used instead of the material's own on this house only (null = the material's own).</summary>
    public Color? Tint
    {
        get => tinted ? tint : (Color?)null;
        set
        {
            tinted = value.HasValue;
            if (value.HasValue) tint = value.Value;
            ApplyLook();
        }
    }

    /// <summary>These walls as the house was made.</summary>
    public void Reset()
    {
        material = null;
        texture = null;
        textureMetres = HouseModel.MetresPerRepeat;
        tinted = false;
        tint = Color.white;
        ApplyMaterial();
        ApplyLook();
    }

    /// <summary>The renderers these walls are part of, from close up to far away.</summary>
    public IEnumerable<Renderer> Renderers
    {
        get
        {
            foreach (Part part in parts)
                if (part.renderer != null)
                    yield return part.renderer;
        }
    }

    internal bool HasOtherMaterial => material != null;

    internal void ApplyMaterial()
    {
        foreach (Part part in parts)
            HouseLook.SetMaterial(part.renderer, part.slot, material != null ? material : part.original);
    }

    internal void ApplyLook()
    {
        foreach (Part part in parts)
            HouseLook.Set(part.renderer, part.slot, texture, textureMetres, Tint);
    }

    /// <summary>Takes over a material that was put on one of the renderers by hand, for these walls at every distance. False when there is none.</summary>
    internal bool TakeOver()
    {
        foreach (Part part in parts)
        {
            Material should = material != null ? material : part.original;
            Material has = HouseLook.MaterialOf(part.renderer, part.slot);
            if (should == null || has == null || has == should) continue;
            Material = has;
            return true;
        }
        return false;
    }
}

/// <summary>Gives one material of a renderer another look, for this renderer only.</summary>
internal static class HouseLook
{
    private static readonly int[] Textures = { Shader.PropertyToID("_BaseMap"), Shader.PropertyToID("_MainTex"), Shader.PropertyToID("_BaseColorMap") };
    private static readonly int[] Scales = { Shader.PropertyToID("_BaseMap_ST"), Shader.PropertyToID("_MainTex_ST"), Shader.PropertyToID("_BaseColorMap_ST") };
    private static readonly int[] Colours = { Shader.PropertyToID("_BaseColor"), Shader.PropertyToID("_Color") };
    private static readonly List<Material> Materials = new List<Material>();
    private static MaterialPropertyBlock block;

    public static Material MaterialOf(Renderer renderer, int slot)
    {
        if (renderer == null) return null;
        renderer.GetSharedMaterials(Materials);
        return slot >= 0 && slot < Materials.Count ? Materials[slot] : null;
    }

    public static void SetMaterial(Renderer renderer, int slot, Material material)
    {
        if (renderer == null || material == null) return;
        Material[] all = renderer.sharedMaterials;
        if (slot < 0 || slot >= all.Length || all[slot] == material) return;
        all[slot] = material;
        renderer.sharedMaterials = all;
    }

    /// <summary>The texture, its size and the colour belong to one house, not to the material: they go in a property block.</summary>
    public static void Set(Renderer renderer, int slot, Texture2D texture, float metres, Color? tint)
    {
        if (renderer == null) return;
        if (texture == null && tint == null)
        {
            if (renderer.HasPropertyBlock()) Give(renderer, slot, null);
            return;
        }
        if (block == null) block = new MaterialPropertyBlock();
        block.Clear();
        if (texture != null)
        {
            float scale = HouseModel.MetresPerRepeat / Mathf.Max(0.1f, metres);
            foreach (int id in Textures) block.SetTexture(id, texture);
            foreach (int id in Scales) block.SetVector(id, new Vector4(scale, scale, 0f, 0f));
        }
        // A texture brings its own colours: without a tint it is shown as it is, not through the material's colour.
        foreach (int id in Colours) block.SetColor(id, tint ?? Color.white);
        Give(renderer, slot, block);
    }

    private static void Give(Renderer renderer, int slot, MaterialPropertyBlock look)
    {
        renderer.GetSharedMaterials(Materials);
        if (Materials.Count == 1) renderer.SetPropertyBlock(look);
        else if (slot >= 0 && slot < Materials.Count) renderer.SetPropertyBlock(look, slot);
    }
}
