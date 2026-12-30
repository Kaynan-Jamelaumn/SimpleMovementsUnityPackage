using System;
using System.Collections.Generic;
using ProceduralDungeon;
using UnityEngine;

/// <summary>
/// What everyday things and herbs look like as items: the model that lies in the world and is held in the hand, and its picture in the
/// bag, both drawn by code from the same shapes the tables and shelves of a dungeon are laid with (<see cref="PropModels.DrawThing"/>).
/// </summary>
public static class GoodsLook
{
    private static readonly Dictionary<string, PropMesh> shapes = new Dictionary<string, PropMesh>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, Sprite> icons = new Dictionary<string, Sprite>(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, GameObject> models = new Dictionary<string, GameObject>(StringComparer.OrdinalIgnoreCase);
    private static GameObject root;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        icons.Clear();
        models.Clear();
        root = null;
    }

    /// <summary>Destroys the pictures and models made so far (the editor, before scripts are loaded anew). Never while the game runs: bags show them.</summary>
    internal static void Forget()
    {
        if (Application.isPlaying)
            return;
        foreach (Sprite s in icons.Values)
            if (s != null)
            {
                Texture picture = s.texture;
                UnityEngine.Object.DestroyImmediate(s);
                UnityEngine.Object.DestroyImmediate(picture);
            }
        foreach (GameObject g in models.Values)
            if (g != null && g.TryGetComponent(out MeshFilter f) && f.sharedMesh != null)
                UnityEngine.Object.DestroyImmediate(f.sharedMesh);
        if (root != null)
            UnityEngine.Object.DestroyImmediate(root);
        ResetStatics();
    }

    /// <summary>The shape of a thing: an everyday thing's id ("bread") or an item's ("ingredient:nightcap"). Null = none is known.</summary>
    public static PropMesh Shape(string id)
    {
        if (string.IsNullOrEmpty(id))
            return null;
        if (shapes.TryGetValue(id, out PropMesh known))
            return known;
        var d = new PropDesign(new PropPalette(), BookDice.SeedOf(id), 0);
        return shapes[id] = PropModels.DrawThing(d, id) && !d.Mesh.IsEmpty ? d.Mesh : null;
    }

    /// <summary>From where a shape is looked at for its picture: what lies flat from higher up.</summary>
    public static Vector2 Turn(PropMesh shape)
    {
        Vector3 size = shape.Bounds.size;
        float flat = size.y / Mathf.Max(0.001f, Mathf.Max(size.x, size.z));
        return new Vector2(Mathf.Lerp(66f, 22f, Mathf.InverseLerp(0.12f, 0.6f, flat)), -28f);
    }

    /// <summary>The picture of a thing (null: no shape is known, or a machine without a screen).</summary>
    public static Sprite Icon(string id)
    {
        if (id != null && icons.TryGetValue(id, out Sprite known) && known != null)
            return known;
        PropMesh shape = Shape(id);
        if (shape == null)
            return null;
        Sprite icon = PropIcon.Of(shape, "Icon " + id, PropIcon.Side, Turn(shape));
        if (icon != null)
            icons[id] = icon;
        return icon;
    }

    /// <summary>
    /// The model of a thing: a template that is switched off (the item system makes copies of it), with a collider and an Item Pickable. Null
    /// when no shape is known.
    /// </summary>
    public static GameObject Model(string id)
    {
        if (id != null && models.TryGetValue(id, out GameObject known) && known != null)
            return known;
        PropMesh shape = Shape(id);
        if (shape == null)
            return null;
        if (root == null)
        {
            root = new GameObject("[Everyday Things]") { hideFlags = Application.isPlaying ? HideFlags.DontSave : HideFlags.HideAndDontSave };
            root.SetActive(false);
            if (Application.isPlaying)
                UnityEngine.Object.DontDestroyOnLoad(root);
        }
        GameObject go = shape.ToObject(id, root.transform);
        go.GetComponent<MeshFilter>().sharedMesh.hideFlags = HideFlags.DontSave;
        var box = go.AddComponent<BoxCollider>();
        box.center = shape.Bounds.center;
        box.size = Vector3.Max(shape.Bounds.size, Vector3.one * 0.05f);
        var pick = go.AddComponent<ItemPickable>();
        pick.quantity = 1;
        pick.spinInWorld = false;
        models[id] = go;
        return go;
    }
}
