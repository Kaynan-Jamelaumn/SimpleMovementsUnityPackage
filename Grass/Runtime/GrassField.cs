using System;
using UnityEngine;

/// <summary>
/// A painted field of grass. It draws itself: every camera looks at the tufts on the graphics card, leaves out the ones it
/// cannot see (outside the picture, behind a house or a hill) and draws the rest as simply as their size on the screen
/// allows (see <see cref="GrassRenderer"/>). Paint it with the Grass Painter window (Tools ▸ SimpleMovements ▸ Scene).
/// <para>The field can be moved, turned and scaled (evenly); its tufts always stand upright.</para>
/// </summary>
[ExecuteAlways]
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Grass Field")]
public sealed class GrassField : MonoBehaviour
{
    [Tooltip("What is painted: an asset the Grass Painter window makes.")]
    [SerializeField] private GrassFieldData data;

    [Header("Drawing")]
    [Tooltip("Factor on the Max Distance of every grass type in this field.")]
    [Range(0.1f, 3f)] [SerializeField] private float distance = 1f;
    [Tooltip("How far away detail is kept: 1 = simpler shapes take over where nobody can tell. Lower saves work on weak graphics cards.")]
    [Range(0.25f, 3f)] [SerializeField] private float detail = 1f;
    [Tooltip("Tufts near the camera cast shadows (up to the Shadow Distance of their type).")]
    [SerializeField] private bool shadows = true;
    [Tooltip("Leave out grass hidden behind houses, hills, trees and other grass. Needs nothing baked. Works in Play Mode and in builds.")]
    [SerializeField] private bool occlusion = true;

    [Header("Wind")]
    [Tooltip("The Weather System's wind blows over the grass: its direction, and stronger or weaker than the material's own wind. Looks best with the material's Stretch at 0. Off: the wind of the materials.")]
    [SerializeField] private bool followWeather;

    public GrassFieldData Data { get => data; set => data = value; }

    public float Distance { get => distance; set => distance = Mathf.Clamp(value, 0.1f, 3f); }
    public float Detail { get => detail; set => detail = Mathf.Clamp(value, 0.25f, 3f); }
    public bool Shadows { get => shadows; set => shadows = value; }
    public bool Occlusion { get => occlusion; set => occlusion = value; }
    public bool FollowWeather { get => followWeather; set => followWeather = value; }

    /// <summary>What the graphics card knows of it.</summary>
    [NonSerialized] internal GrassFieldBuffers Buffers;

    private void OnEnable() => GrassRenderer.Add(this);

    private void OnDisable()
    {
        GrassRenderer.Remove(this);
        Buffers?.Dispose();
        Buffers = null;
    }

    /// <summary>The size of one of the field's metres in the world.</summary>
    internal float Scale
    {
        get
        {
            Vector3 s = transform.lossyScale;
            float size = (Mathf.Abs(s.x) + Mathf.Abs(s.y) + Mathf.Abs(s.z)) / 3f;
            return size > 1e-4f ? size : 1f;
        }
    }

#if UNITY_EDITOR
    private void OnDrawGizmosSelected()
    {
        if (Buffers == null || Buffers.Count == 0) return;
        Gizmos.matrix = transform.localToWorldMatrix;
        Gizmos.color = new Color(0.45f, 0.85f, 0.35f, 0.6f);
        Gizmos.DrawWireCube(Buffers.Bounds.center, Buffers.Bounds.size);
    }
#endif
}
