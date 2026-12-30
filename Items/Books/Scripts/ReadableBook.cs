using UnityEngine;
using UnityEngine.Events;

/// <summary>
/// A book, a letter or a notice in the world that can be read: look at it and press the Interact key (or click it). Needs a collider on the same
/// object or below it. With an Item Pickable on the same object it can also be taken, from the open book ("Take").
/// </summary>
[DisallowMultipleComponent]
[AddComponentMenu("SimpleMovements/Readable Book")]
public class ReadableBook : MonoBehaviour, IInteractable, IBookSource
{
    [Tooltip("What is read here (Assets ▸ Create ▸ SimpleMovements ▸ Book). Empty = the book of the Item Pickable on this object.")]
    [SerializeField] private BookSO book;
    [Tooltip("How close the player must be (metres).")]
    [SerializeField, Min(0.5f)] private float range = 2.6f;
    [Tooltip("Where the prompt is shown and the range is measured from (empty = this object).")]
    [SerializeField] private Transform point;
    [Tooltip("When several things are near, the highest number is chosen first.")]
    [SerializeField] private int priority;
    [Tooltip("The word in the prompt.")]
    [SerializeField] private string verb = "Read";
    [Tooltip("Can the reader keep it? Needs an Item Pickable on this object.")]
    [SerializeField] private bool canBeTaken = true;

    [Space]
    [Tooltip("Somebody reads it (offline and on the server): open a hidden door, start a quest.")]
    [SerializeField] private UnityEvent onRead = new UnityEvent();

    private ItemPickable pickable;
    private bool looked;

    /// <summary>What is read here: the book set above, else the one of the item that lies here.</summary>
    public BookSO Book
    {
        get
        {
            if (book != null) return book;
            return Pickable != null && Pickable.itemScriptableObject is BookItemSO item ? item.Book : null;
        }
        set => book = value;
    }

    public UnityEvent OnRead => onRead;

    /// <summary>The item lying here, when it can be taken.</summary>
    public ItemPickable Pickable
    {
        get
        {
            if (!looked)
            {
                looked = true;
                pickable = GetComponent<ItemPickable>();
            }
            return pickable;
        }
    }

    public bool CanBeTaken => canBeTaken && isActiveAndEnabled && Pickable != null && !Pickable.Taken && Pickable.itemScriptableObject != null;

    // ------------------------------------------------------------------ IInteractable
    public string InteractionName => Book != null ? Book.Title : name;
    public string InteractionVerb => string.IsNullOrWhiteSpace(verb) ? "Read" : verb;
    public Transform InteractionPoint => point != null ? point : transform;
    public float InteractionRange => range;
    public int InteractionPriority => priority;
    public float HoldDuration => 0f;
    public bool AllowsClick => true;

    public bool CanInteract(PlayerInteractor interactor, out string reason)
    {
        reason = "";
        if (!isActiveAndEnabled) return false;
        if (Book != null) return true;
        reason = "Its pages are empty";
        return false;
    }

    /// <summary>Runs where the rules run; on a client the book is opened by <see cref="BookReader"/>, which hears of the same key press.</summary>
    public void Interact(PlayerInteractor interactor)
    {
        BookSO what = Book;
        if (interactor == null || what == null) return;
        onRead.Invoke();
        BookReading.Begin(interactor.PlayerObject, what, this);
    }

    public void OnFocusChanged(PlayerInteractor interactor, bool focused) { }

    /// <summary>The reader takes it along (this machine's player; on a client the server is asked).</summary>
    public bool Take(InventoryManager into)
    {
        if (into == null || !CanBeTaken) return false;
        bool here = into.ItemPicked(gameObject);
        return here || into.NetRole == InventoryNetRole.OwnerClient;
    }
}
