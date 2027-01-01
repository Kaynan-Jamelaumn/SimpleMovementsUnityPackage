using System;
using System.Collections.Generic;
using GameNet;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// What a player's hands do at a fruit tree. The <see cref="FruitTreeDirector"/> puts it on the trees within the local
/// player's reach and switches it off again behind them: "[E] Pick Red Apple" for the fruit that is looked at - with the mouse,
/// the crosshair, or the nearest - with a line drawn round it; holding the key goes on picking. When the ripe ones hang too
/// high, "Shake Apple Tree". A tree without ripe fruit says when there will be some.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public class FruitTreeHands : MonoBehaviour, IInteractable, ISelfRelayedInteractable, IInteractionAnchor
{
    private FruitTree tree;
    private int aimed = -1, aimFrame = -1;
    private bool shake;
    private Transform point;
    private Vector3 prompt, sight;
    private PlayerInteractor reader;
    private bool picking;
    private float nextPick;
    private string waiting = "";
    private float waitingUntil;

    public FruitTree Tree => tree != null ? tree : tree = GetComponent<FruitTree>();

    /// <summary>The spot whose fruit would be picked now (-1 = none).</summary>
    public int Aimed
    {
        get
        {
            Aim();
            return aimed;
        }
    }

    // ------------------------------------------------------------------ which fruit

    private void Aim()
    {
        if (aimFrame == Time.frameCount)
            return;
        aimFrame = Time.frameCount;
        FruitTree t = Tree;
        PlayerInteractor by = reader != null ? reader : FruitTreeDirector.Local();
        aimed = -1;
        shake = false;
        if (point == null)
        {
            var go = new GameObject("Point") { hideFlags = HideFlags.DontSave };
            go.transform.SetParent(transform, false);
            point = go.transform;
        }
        if (t != null && by != null && t.CanBePicked && t.Crop != null)
        {
            Vector3 feet = by.PlayerRoot.position;
            Camera cam = by.Camera;
            if (cam != null)
            {
                if (Mouse.current != null)
                    aimed = Along(t, cam.ScreenPointToRay(Mouse.current.position.ReadValue()), 0.14f, feet);
                if (aimed < 0)
                    aimed = Along(t, cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f)), 0.5f, feet);
            }
            if (aimed < 0)
                aimed = Nearest(t, feet);
            shake = aimed < 0 && t.IsAtStem(feet) && t.CanBeShaken;
        }
        if (aimed >= 0)
        {
            Vector3 at = t.WorldOf(aimed);
            LowPolyFruitBuilder.Body(t.Kind, out _, out float radius);
            radius *= t.Fruit.Points[aimed].Size * Mathf.Abs(transform.lossyScale.y);
            point.position = at;
            prompt = at + Vector3.up * radius;
            // The side of it that faces the player's eyes: the leaves behind it are not in the way.
            Vector3 eyes = by.PlayerRoot.position + Vector3.up * 1.6f;
            sight = Vector3.MoveTowards(at, eyes, radius + 0.05f);
        }
        else
        {
            point.position = transform.position;
            sight = transform.position + Vector3.up * 1.1f;
            prompt = transform.position + Vector3.up * 1.7f;
        }
        if (reader != null)
            Outline(aimed);
    }

    /// <summary>The fruit within reach a ray points at, or passes nearest to, within <paramref name="off"/> metres.</summary>
    private static int Along(FruitTree t, Ray ray, float off, Vector3 feet)
    {
        int best = -1;
        float closest = off;
        for (int i = 0; i < t.Count; i++)
        {
            if (!t.Seen(i).CanBePicked)
                continue;
            Vector3 at = t.WorldOf(i), to = at - ray.origin;
            float along = Vector3.Dot(to, ray.direction);
            if (along <= 0f)
                continue;
            // (Of two behind each other the nearer one.)
            float away = (to - ray.direction * along).magnitude + along * 0.004f;
            if (away >= closest || !t.IsNear(i, feet))
                continue;
            closest = away;
            best = i;
        }
        return best;
    }

    private static int Nearest(FruitTree t, Vector3 feet)
    {
        int best = -1;
        float closest = float.MaxValue;
        // From about where a hand is.
        Vector3 hand = feet + Vector3.up * 1.3f;
        for (int i = 0; i < t.Count; i++)
        {
            if (!t.Seen(i).CanBePicked || !t.IsNear(i, feet))
                continue;
            Vector3 to = t.WorldOf(i) - hand;
            to.y *= 0.6f;
            if (to.sqrMagnitude >= closest)
                continue;
            closest = to.sqrMagnitude;
            best = i;
        }
        return best;
    }

    // ------------------------------------------------------------------ IInteractable

    public string InteractionName
    {
        get
        {
            Aim();
            if (aimed < 0)
                return Tree.TreeName;
            SpotState s = Tree.Seen(aimed);
            string called = FruitItems.NameOf(Tree.Kind, Tree.Variety);
            return s.Ripeness < FruitGrowth.RipeFrom ? called + " (not quite ripe)" : s.Ripeness > FruitGrowth.RipeTo ? called + " (overripe)" : called;
        }
    }

    public string InteractionVerb
    {
        get
        {
            Aim();
            return aimed < 0 ? shake ? "Shake" : "" : Tree.Seen(aimed).Stage == FruitStage.Fallen ? "Pick up" : "Pick";
        }
    }

    public Transform InteractionPoint
    {
        get
        {
            Aim();
            return point != null ? point : transform;
        }
    }

    public float InteractionRange => FruitTreeSettings.Instance.reach + 0.05f;
    // (A person, a chest or a door next to it comes first.)
    public int InteractionPriority => -1;

    public float HoldDuration
    {
        get
        {
            Aim();
            return shake ? FruitTreeSettings.Instance.shakeHold : 0f;
        }
    }

    // (With a crosshair, a click is a blow: nobody wants to pick an apple in the middle of a fight.)
    public bool AllowsClick => Cursor.lockState != CursorLockMode.Locked;

    public Vector3 PromptPoint
    {
        get
        {
            Aim();
            return prompt;
        }
    }

    public Vector3 SightPoint
    {
        get
        {
            Aim();
            return sight;
        }
    }

    public bool CanInteract(PlayerInteractor interactor, out string reason)
    {
        reason = "";
        if (!isActiveAndEnabled || Tree == null || !Tree.CanBePicked)
            return false;
        Aim();
        if (aimed < 0 && !shake)
        {
            reason = Waiting();
            return false;
        }
        if (interactor != null && interactor.Inventory == null)
        {
            reason = "No inventory";
            return false;
        }
        return true;
    }

    /// <summary>"Ripe in 14 hours", when there is nothing to pick yet (worked out now and then only).</summary>
    private string Waiting()
    {
        if (Time.time < waitingUntil)
            return waiting;
        waitingUntil = Time.time + 2f;
        return waiting = FruitWords.Waiting(Tree.RipeIn());
    }

    public void Interact(PlayerInteractor interactor)
    {
        if (interactor == null || Tree == null || !NetAuthority.IsLocallyControlled(interactor.PlayerObject))
            return;
        Aim();
        if (aimed >= 0)
        {
            Tree.Pick(interactor, aimed);
            float every = FruitTreeSettings.Instance.pickEvery;
            picking = every > 0f;
            nextPick = Time.time + every;
        }
        else if (shake)
            Tree.Shake(interactor);
        aimFrame = -1;
    }

    public void OnFocusChanged(PlayerInteractor interactor, bool focused)
    {
        if (interactor == null || !NetAuthority.IsLocallyControlled(interactor.PlayerObject))
            return;
        reader = focused ? interactor : null;
        aimFrame = -1;
        waitingUntil = 0f;
        if (!focused)
        {
            picking = false;
            Outline(-1);
        }
    }

    private void Update()
    {
        if (!picking)
            return;
        // As long as the key is held: the next one, and the next.
        if (reader == null || !reader.InteractHeld)
        {
            picking = false;
            return;
        }
        if (Time.time < nextPick)
            return;
        nextPick = Time.time + Mathf.Max(0.1f, FruitTreeSettings.Instance.pickEvery);
        aimFrame = -1;
        Aim();
        if (aimed < 0 || !Tree.Pick(reader, aimed))
            picking = false;
        aimFrame = -1;
    }

    private void OnDisable()
    {
        reader = null;
        picking = false;
        aimed = -1;
        aimFrame = -1;
        Outline(-1);
    }

    private void OnDestroy()
    {
        if (line != null && line.sharedMesh != null)
            Destroy(line.sharedMesh);
    }

    // ------------------------------------------------------------------ a line round the fruit

    private static readonly Color LineColor = new Color(1f, 0.86f, 0.52f);
    // (Outside the ink line of the fruit.)
    private const float LineWidth = LowPolyTreeLooks.FruitInkWidth + 0.007f;

    private MeshFilter line;
    private int lined = -1;
    private float linedRipeness;
    private static readonly LowPolyFruitMesh Shape = new LowPolyFruitMesh();
    private static readonly List<Vector3> Shell = new List<Vector3>(), ShellNormals = new List<Vector3>();
    private static readonly List<Vector2> ShellUVs = new List<Vector2>();
    private static readonly List<int> ShellCorners = new List<int>();

    private void Outline(int spot)
    {
        LowPolyTreeFruit drawing = Tree != null ? Tree.Fruit : null;
        FruitLook look = spot >= 0 && drawing != null && spot < drawing.Looks.Count ? drawing.Looks[spot] : FruitLook.Nothing;
        if (look.Show == FruitShow.None || look.Show == FruitShow.Flower || drawing.IsFalling(spot))
            spot = -1;
        if (spot == lined && (spot < 0 || Mathf.Approximately(look.Ripeness, linedRipeness)))
            return;
        lined = spot;
        linedRipeness = look.Ripeness;
        if (spot < 0 || NetAuthority.IsHeadless)
        {
            if (line != null)
                line.gameObject.SetActive(false);
            return;
        }
        Shape.Clear();
        LowPolyFruitBuilder.Add(Shape, drawing.Kind, drawing.Variety, drawing.DrawnDetail, drawing.Points[spot], look, drawing.Seed, spot);
        if (line == null)
        {
            var go = new GameObject("Outline") { hideFlags = HideFlags.DontSave, layer = gameObject.layer };
            go.transform.SetParent(transform, false);
            line = go.AddComponent<MeshFilter>();
            line.sharedMesh = new Mesh { name = "Outline", hideFlags = HideFlags.DontSave };
            MeshRenderer r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = PropPaint.Of(PaintFinish.Glow);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }
        FillLine(line.sharedMesh, Shape, 1f / Mathf.Max(0.01f, Mathf.Abs(transform.lossyScale.y)));
        line.gameObject.SetActive(Shape.TriangleCount > 0);
    }

    /// <summary>A thin shell round a fruit, turned inside out: only its rim is seen, behind the fruit.</summary>
    private static void FillLine(Mesh mesh, LowPolyFruitMesh shape, float scale)
    {
        Shell.Clear();
        ShellNormals.Clear();
        ShellUVs.Clear();
        ShellCorners.Clear();
        Vector2 paint = PropPaint.GlowUV(LineColor, 2.2f);
        for (int i = 0; i < shape.Vertices.Count; i++)
        {
            Shell.Add(shape.Vertices[i] + shape.Normals[i] * (LineWidth * scale));
            ShellNormals.Add(-shape.Normals[i]);
            ShellUVs.Add(paint);
        }
        for (int i = 0; i + 2 < shape.Triangles.Count; i += 3)
        {
            ShellCorners.Add(shape.Triangles[i]);
            ShellCorners.Add(shape.Triangles[i + 2]);
            ShellCorners.Add(shape.Triangles[i + 1]);
        }
        mesh.Clear();
        if (Shell.Count > 65000)
            mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
        mesh.SetVertices(Shell);
        mesh.SetNormals(ShellNormals);
        mesh.SetUVs(0, ShellUVs);
        mesh.SetTriangles(ShellCorners, 0, true);
    }
}

/// <summary>How the game speaks about fruit that is not ripe yet.</summary>
public static class FruitWords
{
    /// <summary>"Ripe in 14 hours", "Ripe in 3 days", "No fruit in this season".</summary>
    public static string Waiting(double hours)
    {
        if (double.IsInfinity(hours) || double.IsNaN(hours))
            return "No fruit";
        if (hours < 1.0)
            return "Ripe in a moment";
        if (hours < 1.5)
            return "Ripe in an hour";
        if (hours < 36.0)
            return $"Ripe in {Mathf.RoundToInt((float)hours)} hours";
        return $"Ripe in {Mathf.RoundToInt((float)(hours / 24.0))} days";
    }
}
