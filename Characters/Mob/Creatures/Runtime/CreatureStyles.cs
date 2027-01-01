using System;
using UnityEngine;

/// <summary>How creatures are drawn.</summary>
public enum CreatureDrawStyle
{
    /// <summary>One flat colour for every polygon (the default).</summary>
    Faceted = 0,
    /// <summary>Flat cel tones with ink lines.</summary>
    Inked = 1,
    /// <summary>Black shadows and hatching that follows the coat.</summary>
    DarkInk = 2,
}

/// <summary>
/// The draw styles of the creature collection (Characters/Mob/Creatures) and the materials that draw them.
/// <list type="bullet">
/// <item><b>In the project</b> every creature uses one shared material, "Creature". Characters ▸ Mobs ▸ Creatures ▸ Draw
/// Style changes what it looks like - Faceted, Inked or Dark Ink - in the scene view and in builds at once.</item>
/// <item><b>While playing</b>, <see cref="Current"/> switches every creature at once (a graphics option, a dream, a
/// comic-book level). Nothing in the project changes.</item>
/// <item><b>One creature</b> keeps a style of its own with <see cref="CreatureLook.OwnStyle"/>.</item>
/// </list>
/// </summary>
public static class CreatureStyles
{
    /// <summary>The Resources folder with the shader and the materials.</summary>
    public const string Folder = "SimpleMovementsCreatures/";
    public const string ShaderName = "SimpleMovements/Creature";

    private static readonly int StyleId = Shader.PropertyToID("_Style");
    private static readonly string[] MaterialNames = { "Creature Faceted", "Creature Inked", "Creature Dark Ink" };

    private static Material shared;
    private static readonly Material[] styles = new Material[3];
    private static CreatureDrawStyle? chosen;

    /// <summary>The style of the creatures changed while playing.</summary>
    public static event Action Changed;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        shared = null;
        Array.Clear(styles, 0, styles.Length);
        chosen = null;
        Changed = null;
    }

    /// <summary>The material every creature uses unless told otherwise.</summary>
    public static Material Shared => shared != null ? shared : (shared = Resources.Load<Material>(Folder + "Creature"));

    /// <summary>The material that always draws in <paramref name="style"/>.</summary>
    public static Material MaterialOf(CreatureDrawStyle style)
    {
        int i = Mathf.Clamp((int)style, 0, styles.Length - 1);
        return styles[i] != null ? styles[i] : (styles[i] = Resources.Load<Material>(Folder + MaterialNames[i]));
    }

    /// <summary>The style a creature material draws in.</summary>
    public static CreatureDrawStyle StyleOf(Material material) =>
        material != null && material.HasProperty(StyleId)
            ? (CreatureDrawStyle)Mathf.Clamp(Mathf.RoundToInt(material.GetFloat(StyleId)), 0, 2)
            : CreatureDrawStyle.Faceted;

    /// <summary>The style chosen for the project (the shared material's).</summary>
    public static CreatureDrawStyle ProjectStyle => StyleOf(Shared);

    /// <summary>
    /// The style of every creature without one of its own. Setting it while playing switches them all at once; the project
    /// keeps its style (it is what the next session starts with).
    /// </summary>
    public static CreatureDrawStyle Current
    {
        get => chosen ?? ProjectStyle;
        set
        {
            if (chosen == value)
                return;
            chosen = value;
            for (int i = 0; i < CreatureLook.All.Count; i++)
                CreatureLook.All[i].Apply();
            Changed?.Invoke();
        }
    }

    /// <summary>The material of a creature without a style of its own, now.</summary>
    public static Material CurrentMaterial => chosen.HasValue && chosen.Value != ProjectStyle ? MaterialOf(chosen.Value) : Shared;

    /// <summary>Is it one of the materials here (not one a project put on a creature itself)?</summary>
    public static bool IsOurs(Material material) =>
        material == null || material == Shared || material == MaterialOf(CreatureDrawStyle.Faceted) ||
        material == MaterialOf(CreatureDrawStyle.Inked) || material == MaterialOf(CreatureDrawStyle.DarkInk);
}
