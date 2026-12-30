using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The trees of a <see cref="TreeField"/>: the kinds it uses, and where each tree stands. An asset of its own, so the scene
/// file stays small. The Tree Painter window fills it in.
/// </summary>
[PreferBinarySerialization]
public sealed class TreeFieldData : ScriptableObject
{
    [SerializeField] private List<TreeKind> kinds = new List<TreeKind>();
    [SerializeField, HideInInspector] private List<PlacedTree> trees = new List<PlacedTree>();
    [SerializeField, HideInInspector] private int version; // stands for what is above: the old number again after an undo

    public IReadOnlyList<TreeKind> Kinds => kinds;
    public IReadOnlyList<PlacedTree> Trees => trees;
    /// <summary>Another number after every change.</summary>
    public int Version => version;

    /// <summary>The number of a kind in this field, or -1.</summary>
    public int IndexOf(TreeKind kind) => kind != null ? kinds.IndexOf(kind) : -1;

    /// <summary>The number of a kind, adding it when it is new. Numbers of other kinds never change.</summary>
    public int Add(TreeKind kind)
    {
        int at = IndexOf(kind);
        if (at >= 0 || kind == null) return at;
        kinds.Add(kind);
        Changed();
        return kinds.Count - 1;
    }

    /// <summary>Puts another kind in a kind's place: its trees change their shape and stay where they are.</summary>
    public void Replace(int index, TreeKind with)
    {
        kinds[index] = with;
        Changed();
    }

    public void SetTrees(IEnumerable<PlacedTree> all)
    {
        trees = new List<PlacedTree>(all);
        Changed();
    }

    private void Changed()
    {
        int before = version;
        while (version == before) version = System.Guid.NewGuid().GetHashCode();
    }
}
