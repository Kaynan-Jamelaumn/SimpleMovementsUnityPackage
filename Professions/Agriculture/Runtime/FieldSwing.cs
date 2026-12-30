using UnityEngine;

/// <summary>
/// The item in hand moves as it works a field in the world (<see cref="FieldHands"/>): a hoe or a sickle chops, a shovel
/// or a trowel digs (over and over while held), shears and tweezers snip, a brush brushes, stakes and instruments are
/// pushed in, seeds and materials are flicked out (shaken while held), a can tips and pours while held. It moves the
/// model the hotbar put in the hand (<see cref="HeldItemModel"/>), on this machine only, and puts it back as it was.
/// </summary>
[AddComponentMenu("")]
public class FieldSwing : MonoBehaviour
{
    private enum Move { None, Chop, Dig, Snip, Brush, Poke, Flick, Shake, Tip }

    private static FieldSwing instance;

    private Transform model;
    private Quaternion baseRot;
    private Vector3 basePos;
    private Move move;
    private bool looping, ending;
    private float time, length, endTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics() => instance = null;

    /// <summary>One swing for <paramref name="c"/> done with <paramref name="held"/>.</summary>
    public static void Play(CombatEntity player, HeldThing held, FieldChoice c) => Start(player, MoveFor(held, c, false), false);

    /// <summary>Starts the held motion of <paramref name="c"/> (digging, pouring, shaking) until <see cref="End"/>.</summary>
    public static void Begin(CombatEntity player, HeldThing held, FieldChoice c, bool hold) => Start(player, MoveFor(held, c, hold), hold);

    /// <summary>Ends a held motion: the item goes back to rest.</summary>
    public static void End(CombatEntity player)
    {
        if (instance == null || instance.move == Move.None || !instance.looping) return;
        instance.ending = true;
        instance.endTime = 0f;
    }

    private static void Start(CombatEntity player, Move m, bool hold)
    {
        if (m == Move.None || player == null) return;
        Transform t = HeldModel(player);
        if (t == null) return;
        if (instance == null)
        {
            var go = new GameObject("Field Swing");
            DontDestroyOnLoad(go);
            instance = go.AddComponent<FieldSwing>();
        }
        instance.Begin(t, m, hold);
    }

    private void Begin(Transform t, Move m, bool hold)
    {
        if (model != t)
        {
            Restore();
            model = t;
            baseRot = t.localRotation;
            basePos = t.localPosition;
        }
        move = m;
        looping = hold && (m == Move.Dig || m == Move.Shake || m == Move.Tip);
        ending = false;
        time = 0f;
        length = Length(m);
    }

    private static Move MoveFor(HeldThing held, FieldChoice c, bool hold)
    {
        switch (held.kind)
        {
            case HeldKind.Tool:
                switch (held.tool)
                {
                    case FarmToolKind.Hoe:
                    case FarmToolKind.Sickle:
                        return Move.Chop;
                    case FarmToolKind.Shovel:
                        return c.kind == FarmActionKind.Till || c.kind == FarmActionKind.ClearStones ? Move.Chop : Move.Dig;
                    case FarmToolKind.Trowel:
                    case FarmToolKind.Dibber:
                        return c.kind == FarmActionKind.Dig ? Move.Dig : Move.Poke;
                    case FarmToolKind.PruningShears:
                    case FarmToolKind.Tweezers:
                        return Move.Snip;
                    case FarmToolKind.PollinationBrush:
                        return Move.Brush;
                    default:
                        return Move.Poke;
                }
            case HeldKind.Seeds:
                return Move.Flick;
            case HeldKind.Material:
                return hold ? Move.Shake : Move.Flick;
            case HeldKind.Water:
                return Move.Tip;
            case HeldKind.Instrument:
                return Move.Poke;
            default:
                return Move.None;
        }
    }

    private static float Length(Move m)
    {
        switch (m)
        {
            case Move.Chop: return 0.5f;
            case Move.Dig: return 0.65f;
            case Move.Snip: return 0.32f;
            case Move.Brush: return 0.6f;
            case Move.Poke: return 0.4f;
            case Move.Flick: return 0.36f;
            case Move.Shake: return 0.2f;
            case Move.Tip: return 0.3f;
            default: return 0.3f;
        }
    }

    private static Transform HeldModel(CombatEntity player)
    {
        InventoryManager inv = InventoryManager.For(player);
        Transform hand = inv != null ? inv.HandParent : null;
        if (hand == null) return null;
        for (int i = hand.childCount - 1; i >= 0; i--)
        {
            Transform c = hand.GetChild(i);
            if (c != null && c.gameObject.activeInHierarchy && c.GetComponent<HeldItemModel>() != null) return c;
        }
        return null;
    }

    private void LateUpdate()
    {
        if (move == Move.None) return;
        if (model == null)
        {
            move = Move.None;
            return;
        }
        float dt = Time.deltaTime;
        time += dt;
        Vector3 euler, offset;
        if (ending)
        {
            // Back to rest from wherever the held motion was.
            endTime += dt;
            float k = Mathf.Clamp01(endTime / 0.25f);
            Pose(move, looping ? Phase() : 1f, out euler, out offset);
            euler = Vector3.Lerp(euler, Vector3.zero, Smooth(k));
            offset = Vector3.Lerp(offset, Vector3.zero, Smooth(k));
            Apply(euler, offset);
            if (k >= 1f) Finish();
            return;
        }
        if (!looping && time >= length)
        {
            Finish();
            return;
        }
        Pose(move, looping ? Phase() : time / length, out euler, out offset);
        Apply(euler, offset);
    }

    /// <summary>Where a held motion is: a loop for digging and shaking, a pose reached and kept for tipping.</summary>
    private float Phase()
    {
        if (move == Move.Tip) return Mathf.Clamp01(time / length);
        return Mathf.Repeat(time / length, 1f);
    }

    private void Apply(Vector3 euler, Vector3 offset)
    {
        model.localRotation = baseRot * Quaternion.Euler(euler);
        model.localPosition = basePos + baseRot * offset;
    }

    private void Finish()
    {
        Restore();
        move = Move.None;
        looping = ending = false;
    }

    private void Restore()
    {
        if (model == null) return;
        model.localRotation = baseRot;
        model.localPosition = basePos;
    }

    private void OnDisable()
    {
        Restore();
        model = null;
        move = Move.None;
    }

    /// <summary>The item's turn (degrees, about its own axes) and shift (metres, along them) at <paramref name="p"/> (0-1) of a motion.</summary>
    private void Pose(Move m, float p, out Vector3 euler, out Vector3 offset)
    {
        euler = Vector3.zero;
        offset = Vector3.zero;
        switch (m)
        {
            case Move.Chop:
                // Raised, struck down, brought back.
                if (p < 0.35f) euler.x = -40f * Smooth(p / 0.35f);
                else if (p < 0.55f) euler.x = Mathf.Lerp(-40f, 55f, (p - 0.35f) / 0.2f);
                else euler.x = Mathf.Lerp(55f, 0f, Smooth((p - 0.55f) / 0.45f));
                offset.z = 0.06f * Mathf.Sin(Mathf.Clamp01((p - 0.35f) / 0.4f) * Mathf.PI);
                break;
            case Move.Dig:
                // Pushed in, levered back, lifted.
                if (p < 0.4f)
                {
                    float k = Smooth(p / 0.4f);
                    euler.x = 30f * k;
                    offset = new Vector3(0f, 0.1f * k, -0.04f * k);
                }
                else if (p < 0.7f)
                {
                    float k = Smooth((p - 0.4f) / 0.3f);
                    euler.x = Mathf.Lerp(30f, -25f, k);
                    offset = Vector3.Lerp(new Vector3(0f, 0.1f, -0.04f), new Vector3(0f, 0.02f, 0.03f), k);
                }
                else
                {
                    float k = Smooth((p - 0.7f) / 0.3f);
                    euler.x = Mathf.Lerp(-25f, 0f, k);
                    offset = Vector3.Lerp(new Vector3(0f, 0.02f, 0.03f), Vector3.zero, k);
                }
                break;
            case Move.Snip:
                euler.z = 12f * Mathf.Sin(p * Mathf.PI * 4f) * (1f - p);
                offset.y = 0.03f * Mathf.Sin(p * Mathf.PI);
                break;
            case Move.Brush:
                euler.z = 18f * Mathf.Sin(p * Mathf.PI * 4f) * Mathf.Sin(p * Mathf.PI);
                break;
            case Move.Poke:
                offset.y = 0.09f * Mathf.Sin(p * Mathf.PI);
                euler.x = 10f * Mathf.Sin(p * Mathf.PI);
                break;
            case Move.Flick:
                if (p < 0.4f) euler.x = -25f * Smooth(p / 0.4f);
                else if (p < 0.6f) euler.x = Mathf.Lerp(-25f, 30f, (p - 0.4f) / 0.2f);
                else euler.x = Mathf.Lerp(30f, 0f, Smooth((p - 0.6f) / 0.4f));
                break;
            case Move.Shake:
                euler.x = 9f * Mathf.Sin(p * Mathf.PI * 2f);
                offset.y = 0.015f * Mathf.Sin(p * Mathf.PI * 2f);
                break;
            case Move.Tip:
                // Tipped forward and held there, with a little wobble.
                euler.x = 55f * Smooth(p) + (p >= 1f ? 2f * Mathf.Sin(time * 9f) : 0f);
                break;
        }
    }

    private static float Smooth(float t)
    {
        t = Mathf.Clamp01(t);
        return t * t * (3f - 2f * t);
    }
}
