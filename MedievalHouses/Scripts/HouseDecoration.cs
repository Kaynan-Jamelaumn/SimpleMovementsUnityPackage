using UnityEngine;

/// <summary>
/// One thing that stands or hangs at a house: a barrel, a lantern, a sign, a flower box. Each is an object of its own below
/// the house's "Decor", with its own meshes and collider: click it in the Scene view, then move it, copy it or delete it.
/// The inspector of <see cref="HouseModel"/> lists those of a house.
/// </summary>
[SelectionBase]
[DisallowMultipleComponent]
[AddComponentMenu("Medieval Houses/House Decoration")]
public class HouseDecoration : MonoBehaviour
{
}
