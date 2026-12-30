/// <summary>
/// Where an open book came from, so that its reader can keep it ("Take" in the open book): a book that lies in the world
/// (<see cref="ReadableBook"/>) or one that stands on a shelf (<see cref="BookShelf"/>).
/// </summary>
public interface IBookSource
{
    /// <summary>Is it still there, and may it be taken?</summary>
    bool CanBeTaken { get; }

    /// <summary>
    /// The reader takes it along (this machine's player; on a client the server is asked). False when it stays where it is: no room.
    /// </summary>
    bool Take(InventoryManager into);
}
