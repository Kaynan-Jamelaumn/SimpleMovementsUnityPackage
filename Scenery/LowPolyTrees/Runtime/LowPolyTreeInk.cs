using UnityEngine;

/// <summary>
/// The ink lines of a tree in the comic or anime look: a mesh of their own on the child "Ink", round the wood and round the
/// leaves (<see cref="LowPolyTreeLooks.FillInk"/>). They follow what the tree wears - a bare tree has lines round its branches
/// only - and are not drawn where they would be finer than a pixel. The tools set it up (Low Poly Trees: Make Comic or Anime
/// Copies).
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("Low Poly Trees/Low Poly Tree Ink")]
public class LowPolyTreeInk : MonoBehaviour
{
    /// <summary>The name of the child that draws the lines.</summary>
    public const string ChildName = "Ink";

    [Tooltip("The look the tree is drawn in.")]
    [SerializeField] private TreeLook look = TreeLook.Comic;
    [Tooltip("What draws the lines: the wood's in the mesh's first part, the leaves' in the second.")]
    [SerializeField] private MeshRenderer lines;
    [Tooltip("The material of the lines.")]
    [SerializeField] private Material ink;
    [Tooltip("Further away than this (metres, for a tree of about 5 metres; larger ones further) no lines are drawn. 0 = always.")]
    [SerializeField, Min(0f)] private float seenUpTo = 60f;

    private bool leafy = true;
    private float reach;

    public TreeLook Look => look;
    public MeshRenderer Lines => lines;
    public Material Ink => ink;

    /// <summary>Sets it up (the tools, or code growing a tree at runtime).</summary>
    public void Configure(TreeLook newLook, MeshRenderer renderer, Material material)
    {
        look = newLook;
        lines = renderer;
        ink = material;
        ShowLeaves(true);
    }

    /// <summary>Lines round the leaves, too, or round the wood only (a bare tree).</summary>
    public void ShowLeaves(bool leaves)
    {
        leafy = leaves;
        if (lines == null)
            return;
        // (A mesh with two parts and one material: the second part is not drawn.)
        lines.sharedMaterials = leaves ? new[] { ink, ink } : new[] { ink };
    }

    /// <summary>Are there lines round the leaves?</summary>
    public bool HasLeaves => leafy;

    private void OnEnable()
    {
        if (!Application.isPlaying || seenUpTo <= 0f || lines == null)
            return;
        MeshFilter shape = lines.GetComponent<MeshFilter>();
        float size = shape != null && shape.sharedMesh != null ? shape.sharedMesh.bounds.size.y * Mathf.Abs(transform.lossyScale.y) : 5f;
        reach = seenUpTo * Mathf.Clamp(size / 5f, 0.5f, 4f);
        // (Each at a moment of its own: a wood of them is not looked at in one frame.)
        InvokeRepeating(nameof(LookAround), UnityEngine.Random.Range(0.05f, 0.6f), 0.6f);
    }

    private void OnDisable()
    {
        CancelInvoke();
        // Switched off because it is far away, and still seen: without lines.
        if (Application.isPlaying && seenUpTo > 0f && lines != null && gameObject.activeInHierarchy)
            lines.enabled = false;
    }

    private void LookAround()
    {
        if (seenFrame != Time.frameCount)
        {
            seenFrame = Time.frameCount;
            Camera eye = Camera.main;
            hasEye = eye != null;
            if (hasEye)
                eyeAt = eye.transform.position;
        }
        if (lines == null || !hasEye)
            return;
        float far = reach * (lines.enabled ? 1.06f : 1f);
        bool seen = (transform.position - eyeAt).sqrMagnitude <= far * far;
        if (lines.enabled != seen)
            lines.enabled = seen;
    }

    // The camera is looked up once a frame for all trees.
    private static int seenFrame = -1;
    private static bool hasEye;
    private static Vector3 eyeAt;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => seenFrame = -1;
}
