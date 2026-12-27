using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// A book, a letter or a note in the inventory: using it (from the hand or a quick slot) opens it. It is never used up. Its prefab is the model
/// that lies in the world, with an Item Pickable and a <see cref="ReadableBook"/>.
/// </summary>
[CreateAssetMenu(fileName = "New Book Item", menuName = "SimpleMovements/Items/Book", order = 42)]
public class BookItemSO : ItemSO
{
    [Header("Book")]
    [Tooltip("What is read when the item is used.")]
    [SerializeField] private BookSO book;

    public BookSO Book => book;

    public BookItemSO()
    {
        itemType = ItemType.Miscellaneous;
        stackMax = 1;
        weight = 0.5f;
        price = 5f;
        // Reading does not wear it out.
        maxDurability = 1;
        durability = 1;
        durabilityReductionPerUse = 0;
        shouldBeDestroyedOn0UsesLeft = false;
    }

    public override bool CanUseFromQuickSlot => true;

    public override bool ShowsDurability => false;

    public override void UseItem(GameObject player, PlayerStatusController statusController)
    {
        base.UseItem(player, statusController);
        if (player == null && statusController != null) player = statusController.gameObject;
        BookReading.Begin(player, book);
    }

    public override void AppendTooltip(List<string> lines)
    {
        base.AppendTooltip(lines);
        if (lines == null || book == null) return;
        if (book.Author.Length > 0) lines.Add(book.IsLetter ? $"From {book.Author}" : $"By {book.Author}");
        lines.Add("Use it to read it.");
    }

    public override void ValidateItem(List<string> errors, List<string> warnings)
    {
        base.ValidateItem(errors, warnings);
        if (book == null) errors?.Add("No Book is assigned: there is nothing to read.");
    }

#if UNITY_EDITOR
    /// <summary>Fills a new item (editor tools).</summary>
    public void Setup(BookSO what, GameObject model, Sprite picture)
    {
        book = what;
        name = what != null ? what.Title : "Book";
        if (model != null) prefab = model;
        if (picture != null) icon = picture;
        if (what != null && string.IsNullOrEmpty(description)) description = what.IsLetter ? "A sheet of paper with something written on it." : "A book. It can be read.";
        if (what != null && what.IsLetter)
        {
            weight = 0.1f;
            price = 1f;
        }
    }
#endif
}
