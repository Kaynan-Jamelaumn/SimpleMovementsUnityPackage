using System;
using GameNet;
using UnityEngine;

/// <summary>
/// One system's part of the world (<see cref="WorldStore"/>), with the care each of them needs. It is read when it is asked for the first time and
/// written with the world. It is CLOSED, with the reason in words, while it could not be kept. What cannot be read is never written over. Another
/// world means that everything is forgotten and read anew. And it has a clock: the hours somebody played.
/// <para>A system makes one, asks <see cref="Closed"/> before it does anything, and calls <see cref="Reset"/> from its own
/// SubsystemRegistration method. Main thread only. (The market is the first that uses it, so it lies here.)</para>
/// </summary>
internal sealed class WorldSection
{
    /// <summary>On a server somebody who plays asks far more often than this (seconds): a longer silence was an empty server.</summary>
    private const double LongestSilence = 1800d;

    private readonly string name, title, wayOut;
    private readonly Func<string, string> read;
    private readonly Func<bool, string> write;
    private readonly Action forget;
    private bool hooked, cannotWrite;
    private string unreadable;
    private double clock;

    /// <param name="name">The name of the part in the world's file.</param>
    /// <param name="title">What it is called when something is wrong with it: "The market".</param>
    /// <param name="wayOut">What helps when it cannot be read: where <see cref="StartOver"/> is.</param>
    /// <param name="read">Takes the saved text (null = there is none yet). Returns null, or why it cannot be used ("is from a newer version of the game").</param>
    /// <param name="write">Gives the text to save, or null when nothing changed since the last time (true: the world closes, so it is asked for the last time).</param>
    /// <param name="forget">Another world opens: what was read is forgotten. It was written before.</param>
    public WorldSection(string name, string title, string wayOut, Func<string, string> read, Func<bool, string> write, Action forget)
    {
        this.name = name;
        this.title = title;
        this.wayOut = wayOut;
        this.read = read;
        this.write = write;
        this.forget = forget;
    }

    /// <summary>
    /// The world it was read from (null = it is not open). Who acts on it later - when a database has answered - compares: another world may be open by
    /// then. (<see cref="WorldStore.WorldId"/> does not tell: when a server stops it is the next world's before this one is written.)
    /// </summary>
    public string World { get; private set; }

    /// <summary>Play begins (without a reload of the scripts too): nothing is known any more.</summary>
    public void Reset()
    {
        Forget();
        hooked = false;
    }

    private void Forget()
    {
        World = null;
        cannotWrite = false;
        unreadable = null;
        forget();
    }

    /// <summary>Why it is closed, in words (empty while it is open). Asking opens it when it can be opened.</summary>
    public string Closed
    {
        get
        {
            if (!NetAuthority.IsServer)
                return "Only the server knows.";
            if (!hooked)
            {
                hooked = true;
                WorldStore.Committing += Write;
                WorldStore.WorldChanged += Forget;
            }
            if (!WorldStore.IsOpen)
                return string.IsNullOrEmpty(WorldStore.Problem) ? "The world is not open." : WorldStore.Problem;
            if (World == null && unreadable == null)
                Read();
            if (unreadable != null)
                return unreadable;
            // (What is taken in while nothing can be written would be gone when the game ends.)
            return cannotWrite ? $"{title} cannot be saved at the moment." : WorldStore.Failing;
        }
    }

    /// <summary>Is there something that cannot be read (see <see cref="StartOver"/>)?</summary>
    public bool IsUnreadable => unreadable != null;

    private void Read()
    {
        string json = WorldStore.Get(name), problem;
        try
        {
            problem = read(string.IsNullOrEmpty(json) ? null : json);
        }
        catch (Exception e)
        {
            Debug.LogException(e);
            problem = "cannot be read";
        }
        if (problem != null)
        {
            unreadable = $"{title}: what is saved {problem}. {wayOut}";
            Debug.LogWarning($"[World] {unreadable} Until then it is closed, and stays in the file as it is.");
            return;
        }
        World = WorldStore.WorldId;
        clock = Time.timeAsDouble;
    }

    /// <summary>
    /// Puts the part into the world that is being written. It never throws: then nobody's world could be saved. But it is closed until that works again,
    /// for what is not written must not be handed out.
    /// </summary>
    private void Write()
    {
        if (World == null)
            return;
        try
        {
            string text = write(WorldStore.Closing);
            if (text != null)
                WorldStore.Put(name, text);
            cannotWrite = false;
        }
        catch (Exception e)
        {
            if (!cannotWrite)
                Debug.LogException(e);
            cannotWrite = true;
        }
    }

    /// <summary>Is everything as it is now on disk when this returns?</summary>
    public bool WriteNow() => World != null && WorldStore.CommitNow() && !cannotWrite;

    /// <summary>So many states are put aside at most. (The file is written whole at every save.)</summary>
    private const int MostAside = 9;

    /// <summary>Begins anew. What there was is put aside in the world's file, under the name with ".old" (".old2", ".old3"...), not thrown away.</summary>
    public void StartOver()
    {
        if (!WorldStore.IsOpen)
            return;
        // (As it is now: the last deals may not have been written yet.)
        string json = (World != null ? write(true) : null) ?? WorldStore.Get(name);
        if (!string.IsNullOrEmpty(json))
        {
            // (What was put aside before stays: it may be other people's. When all are used, the last one is written over.)
            string aside = name + ".old";
            for (int n = 2; n <= MostAside && !string.IsNullOrEmpty(WorldStore.Get(aside)); n++)
                aside = $"{name}.old{n}";
            WorldStore.Put(aside, json);
        }
        unreadable = null;
        cannotWrite = false;
        read(null);
        World = WorldStore.WorldId;
        clock = Time.timeAsDouble;
        WorldStore.MarkDirty();
    }

    /// <summary>The hours that were played since this was asked the last time. (A server runs on when everybody has left: that does not count.)</summary>
    public double Played()
    {
        double now = Time.timeAsDouble, played = now - clock;
        clock = now;
        if (!NetAuthority.HasLocalPlayer)
            played = CombatEntity.Players.Count > 0 ? Math.Min(played, LongestSilence) : 0d;
        return Math.Max(0d, played) / 3600d;
    }
}
