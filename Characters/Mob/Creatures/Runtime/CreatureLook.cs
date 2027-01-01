using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The meshes of a creature, the finest first, and how they are drawn: in the project's draw style
/// (<see cref="CreatureStyles"/>), or in one of its own; with a tint, to make a black bear out of a brown one.
/// On the model of every creature prefab, next to its Animator and LOD Group.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Mobs/Creature Look")]
public class CreatureLook : MonoBehaviour
{
    [Tooltip("Its meshes, the finest first (one per level of detail).")]
    [SerializeField] private Renderer[] levels = new Renderer[0];
    [Tooltip("Draw it in a style of its own instead of the project's (Characters ▸ Mobs ▸ Creatures ▸ Draw Style).")]
    [SerializeField] private bool ownStyle = false;
    [SerializeField] private CreatureDrawStyle style = CreatureDrawStyle.Faceted;
    [Tooltip("A colour over its paint: white = as painted, grey = a darker animal.")]
    [SerializeField] private Color tint = Color.white;

    private static readonly List<CreatureLook> all = new List<CreatureLook>();
    private static readonly int TintId = Shader.PropertyToID("_BaseColor");
    private static MaterialPropertyBlock block;

    /// <summary>Every creature in the scene.</summary>
    public static IReadOnlyList<CreatureLook> All => all;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        all.Clear();
        block = null;
    }

    /// <summary>Its meshes, the finest first.</summary>
    public IReadOnlyList<Renderer> Levels => levels;

    /// <summary>It is drawn in <see cref="Style"/>, whatever the others are drawn in.</summary>
    public bool OwnStyle
    {
        get => ownStyle;
        set
        {
            ownStyle = value;
            Apply();
        }
    }

    /// <summary>The style it is drawn in. Setting it gives it a style of its own.</summary>
    public CreatureDrawStyle Style
    {
        get => ownStyle ? style : CreatureStyles.Current;
        set
        {
            style = value;
            ownStyle = true;
            Apply();
        }
    }

    /// <summary>A colour over its paint (white = as painted).</summary>
    public Color Tint
    {
        get => tint;
        set
        {
            tint = value;
            ApplyTint();
        }
    }

    private void OnEnable()
    {
        all.Add(this);
        Apply();
    }

    private void OnDisable() => all.Remove(this);

    /// <summary>Puts the right material on its meshes. A material the project put there itself stays.</summary>
    public void Apply()
    {
        Material material = ownStyle ? CreatureStyles.MaterialOf(style) : CreatureStyles.CurrentMaterial;
        if (material != null)
            for (int i = 0; i < levels.Length; i++)
            {
                Renderer r = levels[i];
                if (r != null && r.sharedMaterial != material && CreatureStyles.IsOurs(r.sharedMaterial))
                    r.sharedMaterial = material;
            }
        ApplyTint();
    }

    private void ApplyTint()
    {
        bool plain = tint == Color.white;
        for (int i = 0; i < levels.Length; i++)
        {
            Renderer r = levels[i];
            if (r == null || (plain && !r.HasPropertyBlock()))
                continue;
            block ??= new MaterialPropertyBlock();
            r.GetPropertyBlock(block);
            block.SetColor(TintId, tint);
            r.SetPropertyBlock(block);
        }
    }

#if UNITY_EDITOR
    /// <summary>For the editor's tools: which meshes it has.</summary>
    public void SetLevels(Renderer[] meshes) => levels = meshes ?? new Renderer[0];

    private void OnValidate()
    {
        // Changed in the Inspector: shown at once (renderers may not be touched from here, so a moment later).
        UnityEditor.EditorApplication.delayCall += () =>
        {
            if (this != null)
                Apply();
        };
    }
#endif
}
