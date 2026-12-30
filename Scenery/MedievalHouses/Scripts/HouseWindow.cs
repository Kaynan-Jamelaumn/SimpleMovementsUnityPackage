using System;
using System.Collections;
using GameNet;
using UnityEngine;

/// <summary>
/// A window, or a pair of shutters, that players open and close like the doors (Medieval Houses pack). It stands on the
/// window's frame; its leaves are the parts that turn, each with its own collider: a closed window keeps arrows and
/// thieves out, an open one does not.
/// <para>Switch the component off for a window that does not work (it stays as it stands, open or closed).</para>
/// <para>When the house has a <see cref="LockableDoor"/> (it is let), only those who may open the door of the window's home or
/// room may open the window (<see cref="HouseRenting"/> says which, else its nearest door). Network sessions: the server opens it; with a NetworkObject and a <c>GameNet.NetInteractable</c> on
/// the house every client shows the server's window.</para>
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("Medieval Houses/House Window")]
public class HouseWindow : Interactable, IInteractable, IReplicatedInteractable
{
    [Serializable]
    public struct Leaf
    {
        [Tooltip("The part that turns about its own up axis.")]
        public Transform part;
        [Tooltip("Degrees it is turned when it stands open (closed = 0).")]
        public float openAngle;
    }

    [Tooltip("Its name in the prompt.")]
    [SerializeField] private string displayName = "Window";
    [Tooltip("The casements or shutters.")]
    [SerializeField] private Leaf[] leaves = new Leaf[0];
    [Tooltip("Does it stand open?")]
    [SerializeField] private bool isOpen;
    [Tooltip("Seconds it takes to open or close.")]
    [SerializeField, Min(0f)] private float seconds = 0.7f;
    [Tooltip("How close the player must be, metres.")]
    [SerializeField, Min(0.5f)] private float range = 2.4f;
    [Tooltip("Metres its sill may be above the player's feet: the windows upstairs are not opened from the street.")]
    [SerializeField, Min(0f)] private float reachUp = 2f;
    [Tooltip("Metres its sill may be below the player's feet.")]
    [SerializeField, Min(0f)] private float reachDown = 1f;
    [Tooltip("Heard when it opens / closes (empty = nothing).")]
    [SerializeField] private AudioCue openSound;
    [SerializeField] private AudioCue closeSound;

    private float shown; // how far it stands open now: 0 = closed, 1 = open
    private Coroutine swing;
    private LockableDoor guard;
    private bool guardSought;

    /// <summary>Is it open (or opening)?</summary>
    public bool IsOpen => isOpen;

    /// <summary>Its casements or shutters.</summary>
    public Leaf[] Leaves => leaves;

    /// <summary>Opens or closes it, for everybody when this machine runs the rules (offline, the server).</summary>
    public void SetOpen(bool open)
    {
        if (NetAuthority.RunsRules(gameObject))
            Show(open);
    }

    private void OnEnable()
    {
        StopAllCoroutines(); // it may have been switched off half way
        swing = null;
        Snap();
    }

    private void Show(bool open)
    {
        if (isOpen != open)
            AudioCue.Play(open ? openSound : closeSound, transform.position);
        isOpen = open;
        if (!isActiveAndEnabled || seconds <= 0f)
            Snap();
        else if (swing == null)
            swing = StartCoroutine(Swing());
    }

    private IEnumerator Swing()
    {
        while (!Mathf.Approximately(shown, isOpen ? 1f : 0f))
        {
            shown = Mathf.MoveTowards(shown, isOpen ? 1f : 0f, Time.deltaTime / Mathf.Max(0.01f, seconds));
            Turn(Mathf.SmoothStep(0f, 1f, shown));
            yield return null;
        }
        swing = null;
    }

    private void Snap()
    {
        shown = isOpen ? 1f : 0f;
        Turn(shown);
    }

    private void Turn(float open)
    {
        foreach (Leaf leaf in leaves)
            if (leaf.part != null)
                leaf.part.localRotation = Quaternion.Euler(0f, leaf.openAngle * open, 0f);
    }

#if UNITY_EDITOR
    private void OnValidate()
    {
        if (!Application.isPlaying) Snap(); // shows "Is Open" at once
    }
#endif

    // ------------------------------------------------------------------ interaction
    public string InteractionName => string.IsNullOrWhiteSpace(displayName) ? "Window" : displayName;
    public string InteractionVerb => isOpen ? "Close" : "Open";
    public Transform InteractionPoint => transform;
    public float InteractionRange => range;
    public int InteractionPriority => -3; // doors, people and things lying about come first: aim at a window to use it
    public float HoldDuration => Mathf.Max(0f, InteractionTime);
    public bool AllowsClick => true;

    public bool CanInteract(PlayerInteractor interactor, out string reason)
    {
        reason = "";
        if (!isActiveAndEnabled || interactor == null || interactor.PlayerObject == null) return false;
        float sill = transform.position.y - interactor.PlayerRoot.position.y;
        if (sill > reachUp || sill < -reachDown)
        {
            reason = "Out of reach";
            return false;
        }
        LockableDoor door = Guard;
        string denied = door != null ? door.Denied(CombatEntity.Resolve(interactor.PlayerObject)) : null;
        if (denied == null) return true;
        reason = denied;
        return false;
    }

    public void Interact(PlayerInteractor interactor)
    {
        if (NetAuthority.RunsRules(gameObject) && CanInteract(interactor, out _))
            Show(!isOpen);
    }

    /// <summary>The older interaction input (Player.OnInteract), which does not say who asks: not for a house that is locked.</summary>
    public override void Interact()
    {
        if (isActiveAndEnabled && NetAuthority.RunsRules(gameObject) && Guard == null)
            Show(!isOpen);
    }

    public void OnFocusChanged(PlayerInteractor interactor, bool focused) { }

    /// <summary>
    /// The lock that decides who may open it, or null: the one House Model's Renting gave it, else the nearest one of its house (a
    /// room's own door before the front door).
    /// </summary>
    private LockableDoor Guard
    {
        get
        {
            if (guardSought) return guard;
            guardSought = true;
            HouseModel house = GetComponentInParent<HouseModel>();
            if (house == null) return null;
            HouseRenting renting = house.GetComponentInChildren<HouseRenting>(true);
            if (renting != null && renting.Guards(this, out guard)) return guard;
            float best = float.PositiveInfinity;
            foreach (LockableDoor door in house.GetComponentsInChildren<LockableDoor>(true))
            {
                Vector3 to = door.transform.position - transform.position;
                to.y *= 4f; // one on the same floor
                if (to.sqrMagnitude >= best) continue;
                best = to.sqrMagnitude;
                guard = door;
            }
            return guard;
        }
    }

    // ------------------------------------------------------------------ replication (NetInteractable)
    /// <summary>1 = open, 0 = closed.</summary>
    public int ReplicatedState => isOpen ? 1 : 0;

    /// <summary>A client shows the server's window.</summary>
    public void ApplyReplicatedState(int state) => Show(state != 0);
}
