using System;
using UnityEngine;

/// <summary>
/// The stones in the picture of one painted ground: where each of them is and how high it stands. <see cref="PaintedStones"/> puts real
/// ones exactly over them. The files in Ground/Stones were made together with the pictures.
/// </summary>
public sealed class StoneShapes : ScriptableObject
{
    [Serializable]
    public struct Stone
    {
        [Tooltip("How high it stands out of the ground, in metres.")]
        public float height;
        [Tooltip("Width of its slanted edge in the picture, in metres.")]
        public float edge;
        [Tooltip("Its corners in the picture (0 to 1, from the lower left), clockwise.")]
        public Vector2[] corners;
    }

    [Tooltip("The ground whose picture shows these stones.")]
    [SerializeField] private TerrainLayer ground;
    [Tooltip("How many metres the picture covers when the heights are right. With larger tiling the stones grow in all directions.")]
    [SerializeField, Min(0.1f)] private float size = 1f;
    [Tooltip("Up to how far these stones are 3D, as a part of the distance set on Painted Stones. Many small ones: less.")]
    [SerializeField, Range(0.1f, 1f)] private float reach = 1f;
    [SerializeField] private Stone[] stones = new Stone[0];

    public TerrainLayer Ground => ground;
    public float Size => size;
    public float Reach => Mathf.Clamp(reach, 0.1f, 1f);
    public Stone[] Stones => stones ?? new Stone[0];

    /// <summary>Makes shapes from a script, for a ground of your own.</summary>
    public static StoneShapes Create(TerrainLayer ground, float size, Stone[] stones, float reach = 1f)
    {
        var shapes = CreateInstance<StoneShapes>();
        shapes.ground = ground;
        shapes.size = Mathf.Max(0.1f, size);
        shapes.stones = stones;
        shapes.reach = Mathf.Clamp(reach, 0.1f, 1f);
        return shapes;
    }
}
