using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// An NPC option whose window asks questions while it is open (the Black Market's dealer: "what do you want, what do you pay for this?").
/// Question and answer are text only the option itself understands. It answers where the rules run: at once when the player plays there
/// (single player, the host), on the server for a player on another machine.
/// </summary>
public interface INPCService
{
    /// <summary>Answers <paramref name="player"/>, who has this option open and stands in front of the NPC. Never trust the question: a client wrote it.</summary>
    string Answer(CombatEntity player, string question);
}

/// <summary>Carries the questions of an NPC's window to where they are answered (see <see cref="INPCService"/>).</summary>
public static class NPCServices
{
    /// <summary>Installed by the network layer on a client: sends (option, number, question) to the server; false = it cannot.</summary>
    public static Func<NPCBehaviour, int, string, bool> Remote { get; set; }

    private static readonly Dictionary<int, Action<string>> waiting = new Dictionary<int, Action<string>>();
    private static int last;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStatics()
    {
        Remote = null;
        waiting.Clear();
        last = 0;
    }

    /// <summary>
    /// Asks <paramref name="option"/>. Where the rules run <paramref name="answered"/> is called before this returns; on a client when the
    /// server's answer arrives - or never, when it was lost: ask again after a while, and make sure that asking twice does nothing twice.
    /// Null as the answer = it could not be asked at all. Returns the question's number.
    /// </summary>
    public static int Ask(NPCBehaviour option, CombatEntity player, string question, Action<string> answered)
    {
        int number = ++last;
        if (GameNet.NetAuthority.IsServer)
        {
            answered?.Invoke(Answer(option, player, question));
            return number;
        }
        // (A window asks one thing at a time: whatever still waits was given up.)
        waiting.Clear();
        waiting[number] = answered;
        if (Remote == null || !Remote(option, number, question))
        {
            waiting.Remove(number);
            answered?.Invoke(null);
        }
        return number;
    }

    /// <summary>What an option answers where the rules run (null = nothing: it is no such option, or it failed).</summary>
    public static string Answer(NPCBehaviour option, CombatEntity player, string question)
    {
        try
        {
            return player != null && option is INPCService service ? service.Answer(player, question) : null;
        }
        catch (Exception e)
        {
            Debug.LogException(e, option);
            return null;
        }
    }

    /// <summary>Network, client: the server's answer to question <paramref name="number"/>.</summary>
    public static void Receive(int number, string answer)
    {
        if (!waiting.TryGetValue(number, out Action<string> answered))
            return;
        waiting.Remove(number);
        answered?.Invoke(answer);
    }
}
