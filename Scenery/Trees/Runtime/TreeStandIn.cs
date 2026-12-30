using UnityEngine;

/// <summary>
/// On an object that has nothing but the colliders of one tree, which its <see cref="TreeField"/> draws: says which one it is.
/// The painted trees of a generated world come and go with their chunks, so their colliders are objects of the chunk, not of
/// the field.
/// </summary>
[AddComponentMenu("")]
[DisallowMultipleComponent]
public sealed class TreeStandIn : MonoBehaviour
{
    private TreeBatch group;
    private int number;

    /// <summary>What it was copied from: it can stand for another tree of the same kind later.</summary>
    internal GameObject Template;

    internal void Set(TreeBatch group, int number)
    {
        this.group = group;
        this.number = number;
    }

    /// <summary>The tree it stands for, as <see cref="TreeField.TryFind"/> says. False on a machine that draws nothing.</summary>
    public bool TryFind(out TreeField field, out int tree)
    {
        field = group != null ? group.Field : null;
        tree = field != null ? group.First + number : -1;
        return field != null;
    }
}
