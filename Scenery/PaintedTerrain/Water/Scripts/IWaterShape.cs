using UnityEngine;

/// <summary>
/// Knows exactly where the water of a <see cref="SwimmableWater"/> is, when it does not fill its box (a lake in a hollow, see
/// <see cref="WaterBasin"/>). A component with this on the same object is asked instead of the box.
/// </summary>
public interface IWaterShape
{
    /// <summary>The water at a position (a character's feet): height of its surface and of the ground under it. False = no water there.</summary>
    bool TryGetWater(Vector3 position, out float surface, out float bottom);
}
