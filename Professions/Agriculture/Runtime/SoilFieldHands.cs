using UnityEngine;

/// <summary>
/// The hands of a field worked in the world (Soil Field > Controls: World or Both): what the Player Interactor finds over
/// the field in place of the field window. Its prompt follows the spot aimed at ("[E] Pick  Tomato") and Interact does
/// what the hands do there (pick, cover, pull up, look...). Made and removed by the <see cref="SoilField"/> as its
/// controls change; the work itself is the <see cref="FieldHands"/>'s, on the machine of the player who aims.
/// <para>Every machine makes its own (it is not named to the server): the requests it leads to are the field's own,
/// checked by the server like the window's.</para>
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("")]
public class SoilFieldHands : MonoBehaviour, IInteractable, ISelfRelayedInteractable, IInteractionAnchor
{
    // Not named "field": from C# 14 that word inside a property means the property's own backing field.
    private SoilField soil;
    private Transform point;
    private Vector3 prompt, sight;
    private bool placed;

    /// <summary>The field these are the hands of.</summary>
    public SoilField Field => soil;

    /// <summary>Makes the hands of <paramref name="f"/>: a trigger over its box (Ignore Raycast: only the interactor sees it).</summary>
    public static SoilFieldHands Create(SoilField f, Rect bounds)
    {
        var go = new GameObject("Soil Field Hands") { layer = 2 };
        go.transform.SetParent(f.transform, false);
        var box = go.AddComponent<BoxCollider>();
        box.isTrigger = true;
        box.center = new Vector3(bounds.center.x, 0.5f, bounds.center.y);
        box.size = new Vector3(Mathf.Max(0.5f, bounds.width), 1.4f, Mathf.Max(0.5f, bounds.height));
        var h = go.AddComponent<SoilFieldHands>();
        h.soil = f;
        var p = new GameObject("Hands Point");
        p.transform.SetParent(go.transform, false);
        p.transform.localPosition = new Vector3(bounds.center.x, 0f, bounds.center.y);
        h.point = p.transform;
        h.prompt = h.sight = f.World(bounds.center, 0.3f);
        return h;
    }

    /// <summary>
    /// Where the hands are aimed (world): <paramref name="spot"/> on the soil (range is measured from it), the prompt above
    /// <paramref name="top"/> (the top of the plant or piece aimed at).
    /// </summary>
    public void Place(Vector3 spot, Vector3 top)
    {
        if (point == null) return;
        point.position = spot;
        prompt = top;
        sight = spot + Vector3.up * 0.3f;
        placed = true;
    }

    // ------------------------------------------------------------------ IInteractable
    public string InteractionName => FieldHands.NameFor(this);
    public string InteractionVerb => FieldHands.VerbFor(this);
    public Transform InteractionPoint => point != null ? point : transform;
    public float InteractionRange => soil != null ? soil.Settings.workRange + 0.75f : 2f;
    public int InteractionPriority => soil != null ? soil.interactionPriority : 3;
    public float HoldDuration => 0f;
    public bool AllowsClick => false;

    public bool CanInteract(PlayerInteractor interactor, out string reason)
    {
        if (soil == null || !placed)
        {
            reason = "";
            return false;
        }
        return FieldHands.CanUse(this, interactor, out reason);
    }

    public void Interact(PlayerInteractor interactor) => FieldHands.Pressed(this, interactor);

    public void OnFocusChanged(PlayerInteractor interactor, bool focused) => FieldHands.Focused(this, interactor, focused);

    // ------------------------------------------------------------------ IInteractionAnchor
    public Vector3 PromptPoint => prompt;
    public Vector3 SightPoint => sight;
}
