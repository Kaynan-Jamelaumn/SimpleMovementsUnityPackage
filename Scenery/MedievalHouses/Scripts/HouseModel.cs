using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A house of the Medieval Houses pack. Gives its roof and its walls another material, texture or colour (at every distance,
/// in the editor and while playing) and switches its doors and windows between working and fixed.
/// <para>In the editor its inspector has all of it: the roof, the walls, a tick per door and window ("works", "open"), the
/// parts that turn by themselves and the decorations. From a script: <see cref="RoofMaterial"/>, <see cref="RoofTexture"/>,
/// <see cref="RoofTint"/>, <see cref="WallMaterial"/>, <see cref="WallTexture"/>, <see cref="WallTint"/>, <see cref="Wall"/>,
/// <see cref="SetDoorsWork"/>, <see cref="SetWindowsWork"/>, <see cref="SetMoving"/>.</para>
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[AddComponentMenu("Medieval Houses/House Model")]
public class HouseModel : MonoBehaviour
{
    /// <summary>Metres of roof or wall one repeat of a texture covers in the models' own texture coordinates.</summary>
    public const float MetresPerRepeat = 2f;

    [Tooltip("Another material for the roof. Empty = the one it was made with.")]
    [SerializeField] private Material roofMaterial;
    [Tooltip("Another texture on the roof's material, for this house only. Empty = the material's own.")]
    [SerializeField] private Texture2D roofTexture;
    [Tooltip("Metres of roof one repeat of the Roof Texture covers. The tiles of the model are 1/3 m deep: at 2 m, a texture with 6 rows of tiles lies exactly on them.")]
    [SerializeField, Min(0.1f)] private float roofTextureMetres = MetresPerRepeat;
    [Tooltip("Colour the roof with the Roof Tint instead of the material's own colour.")]
    [SerializeField] private bool tintRoof;
    [SerializeField] private Color roofTint = Color.white;

    [Tooltip("The roof covering, one renderer for each distance (set in the prefab).")]
    [SerializeField] private Renderer[] roofs = new Renderer[0];
    [Tooltip("The material the roof was made with (set in the prefab).")]
    [SerializeField] private Material originalRoof;
    [Tooltip("The walls that can be changed, and which renderers they are part of (set in the prefab).")]
    [SerializeField] private HouseWall[] walls = new HouseWall[0];
    [Tooltip("Holds the barrels, plants, signs and the like, each an object of its own: may be switched off or deleted one by one (set in the prefab).")]
    [SerializeField] private GameObject decorations;

    // ------------------------------------------------------------------ the roof
    /// <summary>The roof's material. Set it to null to go back to the one the house was made with.</summary>
    public Material RoofMaterial
    {
        get => roofMaterial != null ? roofMaterial : originalRoof;
        set
        {
            roofMaterial = value == originalRoof ? null : value;
            ApplyRoofMaterial();
        }
    }

    /// <summary>A texture used instead of the material's own on this house only (null = the material's own).</summary>
    public Texture2D RoofTexture
    {
        get => roofTexture;
        set
        {
            roofTexture = value;
            ApplyRoofLook();
        }
    }

    /// <summary>Metres of roof one repeat of <see cref="RoofTexture"/> covers.</summary>
    public float RoofTextureMetres
    {
        get => roofTextureMetres;
        set
        {
            roofTextureMetres = Mathf.Max(0.1f, value);
            ApplyRoofLook();
        }
    }

    /// <summary>A colour used instead of the material's own on this house only (null = the material's own).</summary>
    public Color? RoofTint
    {
        get => tintRoof ? roofTint : (Color?)null;
        set
        {
            tintRoof = value.HasValue;
            if (value.HasValue) roofTint = value.Value;
            ApplyRoofLook();
        }
    }

    /// <summary>The roof as the house was made.</summary>
    public void ResetRoof()
    {
        roofMaterial = null;
        roofTexture = null;
        roofTextureMetres = MetresPerRepeat;
        tintRoof = false;
        roofTint = Color.white;
        ApplyRoofMaterial();
        ApplyRoofLook();
    }

    /// <summary>The roof's renderers, from close up to far away.</summary>
    public IReadOnlyList<Renderer> Roofs => roofs;

    private void ApplyRoofMaterial()
    {
        foreach (Renderer r in roofs)
            HouseLook.SetMaterial(r, 0, RoofMaterial);
    }

    private void ApplyRoofLook()
    {
        foreach (Renderer r in roofs)
            HouseLook.Set(r, 0, roofTexture, roofTextureMetres, RoofTint);
    }

    // ------------------------------------------------------------------ the walls
    /// <summary>The walls that can be changed: those outside, a ground floor made of something else, and those in the rooms.</summary>
    public IReadOnlyList<HouseWall> Walls => walls;

    /// <summary>The walls the inspector shows under this name ("Walls", "Ground Floor", "Inside"), or null when the house has none.</summary>
    public HouseWall Wall(string wallName) => System.Array.Find(walls, w => w.Name == wallName);

    /// <summary>
    /// The material of the walls outside. Set it to null to go back to the one the house was made with. A ground floor made of
    /// something else and the walls in the rooms stay as they are: change those with <see cref="Wall"/>.
    /// </summary>
    public Material WallMaterial
    {
        get => MainWall?.Material;
        set
        {
            foreach (HouseWall w in MainWalls) w.Material = value;
        }
    }

    /// <summary>A texture used on the walls outside instead of their material's own, on this house only (null = the material's own).</summary>
    public Texture2D WallTexture
    {
        get => MainWall?.Texture;
        set
        {
            foreach (HouseWall w in MainWalls) w.Texture = value;
        }
    }

    /// <summary>Metres of wall one repeat of <see cref="WallTexture"/> covers.</summary>
    public float WallTextureMetres
    {
        get => MainWall?.TextureMetres ?? MetresPerRepeat;
        set
        {
            foreach (HouseWall w in MainWalls) w.TextureMetres = value;
        }
    }

    /// <summary>A colour used on the walls outside instead of their material's own, on this house only (null = the material's own).</summary>
    public Color? WallTint
    {
        get => MainWall?.Tint;
        set
        {
            foreach (HouseWall w in MainWalls) w.Tint = value;
        }
    }

    /// <summary>All the walls as the house was made: outside, the ground floor and the rooms.</summary>
    public void ResetWalls()
    {
        foreach (HouseWall w in walls) w.Reset();
    }

    private HouseWall MainWall => System.Array.Find(walls, w => w.Where == HouseWall.Place.Outside);
    private HouseWall[] MainWalls => System.Array.FindAll(walls, w => w.Where == HouseWall.Place.Outside);

    // ------------------------------------------------------------------ both
    /// <summary>The object with the barrels, plants and signs (null when the house has none).</summary>
    public GameObject Decorations => decorations;

    /// <summary>The materials chosen in the inspector are put on again, should a renderer have come without them.</summary>
    private void Awake()
    {
        if (roofMaterial != null) ApplyRoofMaterial();
        foreach (HouseWall w in walls)
            if (w.HasOtherMaterial)
                w.ApplyMaterial();
    }

    private void OnEnable() => ApplyLook();

    /// <summary>The textures and colours of this house only are not kept by the renderers: they are set anew each time.</summary>
    private void ApplyLook()
    {
        ApplyRoofLook();
        foreach (HouseWall w in walls) w.ApplyLook();
    }

    // ------------------------------------------------------------------ doors and windows
    /// <summary>
    /// Should the house's doors work? A door that does not work stays as it stands (open or closed), blocks the way like
    /// the wall when closed, and shows no prompt.
    /// </summary>
    public void SetDoorsWork(bool work)
    {
        foreach (DoorController door in GetComponentsInChildren<DoorController>(true))
            foreach (Behaviour part in PartsOf(door))
                part.enabled = work;
    }

    /// <summary>Should the house's windows and shutters work?</summary>
    public void SetWindowsWork(bool work)
    {
        foreach (HouseWindow window in GetComponentsInChildren<HouseWindow>(true))
            window.enabled = work;
    }

    /// <summary>Should a mill's sails or its water wheel turn? A house without such parts stays as it is.</summary>
    public void SetMoving(bool moving)
    {
        foreach (TurningPart part in GetComponentsInChildren<TurningPart>(true))
            part.enabled = moving;
    }

    /// <summary>What has to be switched on or off for a door to work or not: its controller, its lock and its second leaf.</summary>
    public static List<Behaviour> PartsOf(DoorController door)
    {
        var parts = new List<Behaviour>();
        if (door == null) return parts;
        parts.Add(door);
        LockableDoor locked = door.GetComponent<LockableDoor>();
        if (locked != null) parts.Add(locked);
        PairedDoorLeaf pair = PairOf(door);
        if (pair != null) parts.Add(pair);
        return parts;
    }

    /// <summary>The second leaf of a double door, or null.</summary>
    public static PairedDoorLeaf PairOf(DoorController door)
    {
        if (door == null || door.transform.parent == null) return null;
        foreach (PairedDoorLeaf leaf in door.transform.parent.GetComponentsInChildren<PairedDoorLeaf>(true))
            if (leaf.Door == door)
                return leaf;
        return null;
    }

#if UNITY_EDITOR
    [System.NonSerialized] private bool looked;

    private void OnValidate()
    {
        if (!looked) // just loaded: walls that were given a material by hand before keep it
            foreach (HouseWall w in walls)
                if (!w.HasOtherMaterial)
                    w.TakeOver();
        looked = true;
        ApplyRoofMaterial();
        foreach (HouseWall w in walls) w.ApplyMaterial();
        ApplyLook();
    }

    /// <summary>In the editor, a material dragged straight onto the roof or a wall is taken over for all of it, the far ones too.</summary>
    private void Update()
    {
        if (Application.isPlaying) return;
        foreach (Renderer r in roofs)
        {
            Material dropped = HouseLook.MaterialOf(r, 0);
            if (dropped == null || dropped == RoofMaterial) continue;
            RoofMaterial = dropped;
            Keep(roofs);
            break;
        }
        foreach (HouseWall w in walls)
            if (w.TakeOver())
                Keep(w.Renderers);
    }

    /// <summary>The scene remembers what was changed on the house and on these renderers.</summary>
    private void Keep(IEnumerable<Renderer> renderers)
    {
        foreach (Renderer r in renderers)
            if (r != null)
                UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(r);
        UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(this);
        UnityEditor.EditorUtility.SetDirty(this);
    }
#endif
}
