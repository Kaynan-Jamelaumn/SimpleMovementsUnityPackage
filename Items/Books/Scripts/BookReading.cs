using System;
using System.Collections.Generic;
using System.IO;
using GameNet;
using HubWorld;
using UnityEngine;

/// <summary>
/// Who has read which book, and what the first reading gives. Runs where the rules run (offline and on the server); what a character has read is
/// kept in a file per character (<c>persistentDataPath/BooksRead</c>), so a skill book teaches once.
/// </summary>
public static class BookReading
{
    /// <summary>A character read this book for the first time (offline and on the server): quests, achievements.</summary>
    public static event Action<CombatEntity, BookSO> FirstRead;
    /// <summary>A character read this book, the first time or again (offline and on the server).</summary>
    public static event Action<CombatEntity, BookSO> Read;

    private static readonly Dictionary<string, HashSet<string>> read = new Dictionary<string, HashSet<string>>();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        FirstRead = null;
        Read = null;
        read.Clear();
    }

    /// <summary>
    /// <paramref name="player"/> reads <paramref name="book"/>: gives what the first reading gives (where the rules run) and opens it on the screen
    /// when it is this machine's player.
    /// </summary>
    public static void Begin(GameObject player, BookSO book, IBookSource source = null)
    {
        if (player == null || book == null) return;
        if (NetAuthority.RunsRules(player)) Remember(player, book);
        if (NetAuthority.IsLocallyControlled(player)) BookReader.Open(book, source);
    }

    /// <summary>
    /// Puts a book into a player's bag (offline or on the server): <c>BookReading.Give(player, book)</c>. False when there is no room. Like every
    /// item it can also be a quest's reward, lie in a chest, be sold by a merchant or belong to the starting items.
    /// </summary>
    public static bool Give(GameObject player, BookItemSO item)
    {
        CombatEntity who = player != null ? CombatEntity.Resolve(player) : null;
        InventoryManager bag = who != null ? InventoryManager.For(who) : null;
        if (bag == null && player != null) bag = player.GetComponentInChildren<InventoryManager>(true);
        return item != null && bag != null && bag.AddItem(item) == 0;
    }

    /// <summary>Has this character read the book before? (offline and on the server)</summary>
    public static bool HasRead(GameObject player, BookSO book)
    {
        CombatEntity who = player != null ? CombatEntity.Resolve(player) : null;
        string key = who != null ? PlayerKeys.Of(who) : null;
        return book != null && key != null && Of(key).Contains(book.Id);
    }

    private static void Remember(GameObject player, BookSO book)
    {
        CombatEntity who = CombatEntity.Resolve(player);
        if (who == null) return;
        Raise(Read, who, book);
        string key = PlayerKeys.Of(who);
        if (key == null) return; // nobody the server could remember: nothing is given, or it could be had again and again
        if (!Of(key).Add(book.Id)) return;
        // There are millions of books the game writes itself, and none of them teaches anything: known until the game is closed.
        if (!WrittenBooks.IsId(book.Id)) Save(key, book.Id);
        Teach(who, player, book);
        Raise(FirstRead, who, book);
    }

    private static void Teach(CombatEntity who, GameObject player, BookSO book)
    {
        if (book.GivesSomething)
        {
            var xp = player.GetComponentInChildren<ExperienceManager>(true);
            if (xp == null) xp = player.GetComponentInParent<ExperienceManager>();
            if (xp != null)
            {
                if (book.SkillPoints > 0) xp.SkillPoints += book.SkillPoints;
                if (book.AttributePoints > 0) xp.AttributePoints += book.AttributePoints;
                if (book.Experience > 0) xp.AddExperience(book.Experience);
            }
            else
                Debug.LogWarning($"[Books] '{book.Title}' gives something, but {who.name} has no Experience Manager.", book);
        }
        string line = book.FirstReadMessage;
        if (line.Length > 0) HubWorldMessages.Send(who, line);
    }

    private static void Raise(Action<CombatEntity, BookSO> what, CombatEntity who, BookSO book)
    {
        if (what == null) return;
        foreach (Delegate d in what.GetInvocationList())
        {
            try { ((Action<CombatEntity, BookSO>)d)(who, book); }
            catch (Exception e) { Debug.LogException(e); }
        }
    }

    // ------------------------------------------------------------------ remembering
    private static string FileOf(string key)
    {
        foreach (char c in Path.GetInvalidFileNameChars()) key = key.Replace(c, '_');
        return Path.Combine(Application.persistentDataPath, "BooksRead", key.Replace(':', '_') + ".txt");
    }

    private static HashSet<string> Of(string key)
    {
        if (read.TryGetValue(key, out HashSet<string> ids)) return ids;
        ids = new HashSet<string>();
        try
        {
            string file = FileOf(key);
            if (File.Exists(file))
                foreach (string line in File.ReadAllLines(file))
                    if (line.Trim().Length > 0) ids.Add(line.Trim());
        }
        catch (Exception e) { Debug.LogWarning($"[Books] What was read before could not be loaded: {e.Message}"); }
        read[key] = ids;
        return ids;
    }

    private static void Save(string key, string id)
    {
        try
        {
            string file = FileOf(key);
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.AppendAllText(file, id.Replace('\n', ' ') + "\n");
        }
        catch (Exception e) { Debug.LogWarning($"[Books] What was read could not be saved: {e.Message}"); }
    }

    /// <summary>Forgets what a character has read (tests, a new beginning).</summary>
    public static void Forget(GameObject player)
    {
        CombatEntity who = player != null ? CombatEntity.Resolve(player) : null;
        string key = who != null ? PlayerKeys.Of(who) : null;
        if (key == null) return;
        read.Remove(key);
        try { File.Delete(FileOf(key)); }
        catch (Exception e) { Debug.LogWarning($"[Books] {e.Message}"); }
    }
}
