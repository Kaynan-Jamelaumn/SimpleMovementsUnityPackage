using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// How an NPC's window asks its questions (<see cref="NPCServices"/>) without losing any and without asking too much: one question is on its way at a time,
/// with a pause between two. What the player DOES goes first and is asked again when no answer comes (with the same text, so who answers can tell that it is
/// the same deed). Of what they only want to SEE just the newest question counts.
/// </summary>
public sealed class NPCAsking
{
    /// <summary>Seconds between two questions, and until one without an answer is asked again. (A server lets five a second through, and may need more than a second to store a deed.)</summary>
    private const float Apart = 0.25f, Again = 4f;
    /// <summary>While somebody types, the newest question waits for a pause, but no longer than this.</summary>
    private const float Longest = 1f;
    private const int MostTries = 4, MostDeeds = 4;

    private readonly Action<string, string> answered;
    private readonly Queue<string> deeds = new Queue<string>();
    private string look, asked;
    private float lookAt, wishedAt, askedAt = float.NegativeInfinity;
    private int tries;

    /// <param name="answered">Gets the question and its answer (null = none came, after all tries).</param>
    public NPCAsking(Action<string, string> answered) => this.answered = answered;

    /// <summary>Seconds since the last question was asked.</summary>
    public float Quiet => Time.unscaledTime - askedAt;

    /// <summary>Is a question waiting or on its way?</summary>
    public bool IsBusy => asked != null || look != null || deeds.Count > 0;

    /// <summary>The window opens or closes: nothing is asked any more. (A deed that is on its way is done all the same.)</summary>
    public void Forget()
    {
        deeds.Clear();
        look = asked = null;
    }

    /// <summary>The player does something. False = too much at once.</summary>
    public bool Do(string question)
    {
        if (deeds.Count >= MostDeeds)
            return false;
        deeds.Enqueue(question);
        return true;
    }

    /// <summary>The player wants to see something: at once, or when they have not typed for so many seconds.</summary>
    public void Look(string question, float rest = 0f)
    {
        float now = Time.unscaledTime;
        if (look == null)
            wishedAt = now;
        look = question;
        lookAt = Mathf.Min(now + rest, wishedAt + Longest);
    }

    /// <summary>Every frame while the window is open.</summary>
    public void Update(NPCBehaviour option, CombatEntity player)
    {
        if (asked != null)
        {
            if (Quiet < Again)
                return;
            string given = asked;
            if (tries < MostTries)
            {
                Send(option, player, given, tries + 1);
                return;
            }
            asked = null;
            answered(given, null);
            return;
        }
        if (Quiet < Apart)
            return;
        string next = deeds.Count > 0 ? deeds.Dequeue() : look != null && Time.unscaledTime >= lookAt ? look : null;
        if (next == null)
            return;
        if (ReferenceEquals(next, look))
            look = null;
        Send(option, player, next, 1);
    }

    private void Send(NPCBehaviour option, CombatEntity player, string question, int time)
    {
        asked = question;
        tries = time;
        askedAt = Time.unscaledTime;
        // (Where the rules run the answer is there before this returns.)
        NPCServices.Ask(option, player, question, text =>
        {
            if (!ReferenceEquals(asked, question))
                return;
            asked = null;
            answered(question, text);
        });
    }
}
