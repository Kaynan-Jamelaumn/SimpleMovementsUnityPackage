using UnityEngine;

/// <summary>
/// The second leaf of a double door (Medieval Houses pack): it follows the first leaf's <see cref="DoorController"/> as in a
/// mirror, and using it uses that door - with its lock, when it has a <see cref="LockableDoor"/>.
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("Medieval Houses/Paired Door Leaf")]
public class PairedDoorLeaf : Interactable, IInteractable
{
    [Tooltip("The door of the first leaf.")]
    [SerializeField] private DoorController door;

    /// <summary>The door of the first leaf.</summary>
    public DoorController Door => door;

    private LockableDoor Lock => door != null ? door.GetComponent<LockableDoor>() : null;

    private void LateUpdate()
    {
        if (door == null) return;
        Quaternion mirrored = Quaternion.Inverse(door.transform.localRotation); // the first leaf only ever turns about its up axis
        if (transform.localRotation != mirrored)
            transform.localRotation = mirrored;
    }

    // ------------------------------------------------------------------ interaction: the first leaf's
    public string InteractionName
    {
        get
        {
            LockableDoor locked = Lock;
            return locked != null ? locked.InteractionName : door != null ? door.name : name;
        }
    }

    public string InteractionVerb
    {
        get
        {
            LockableDoor locked = Lock;
            return locked != null ? locked.InteractionVerb : "Interact";
        }
    }

    public Transform InteractionPoint => transform;
    public float InteractionRange
    {
        get
        {
            LockableDoor locked = Lock;
            return locked != null ? locked.InteractionRange : 3.2f; // as far as an ordinary door
        }
    }

    public int InteractionPriority
    {
        get
        {
            LockableDoor locked = Lock;
            return locked != null ? locked.InteractionPriority : -1;
        }
    }

    public float HoldDuration => door != null ? Mathf.Max(0f, door.InteractionTime) : 0f;
    public bool AllowsClick => true;

    public bool CanInteract(PlayerInteractor interactor, out string reason)
    {
        reason = "";
        if (!isActiveAndEnabled || door == null || !door.isActiveAndEnabled) return false;
        LockableDoor locked = Lock;
        return locked == null || locked.CanInteract(interactor, out reason);
    }

    public void Interact(PlayerInteractor interactor)
    {
        LockableDoor locked = Lock;
        if (locked != null) locked.Interact(interactor);
        else Interact();
    }

    /// <summary>The door decides by itself whether it may be used this way (it refuses when it has a lock).</summary>
    public override void Interact()
    {
        if (isActiveAndEnabled && door != null && door.isActiveAndEnabled)
            door.Interact();
    }

    public void OnFocusChanged(PlayerInteractor interactor, bool focused) { }
}
