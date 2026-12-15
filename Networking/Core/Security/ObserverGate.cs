namespace GameNet.Security
{
    /// <summary>
    /// The login gate of interest management, as a pure decision so that it can be tested outside Unity: what a connection may observe BEFORE the scene and distance rules are asked. A connection that has not
    /// logged in is a stranger holding a socket open: it observes the login relay and NOTHING else - no player, no NPC, no name, no position, and none of the global relays (parties, duels, door locks...). The
    /// realm observer condition (<c>RealmObserverCondition</c>) calls it first; it is the only place that decides.
    /// <para>Which object is which: the <b>login relay</b> is the one NetworkObject a stranger needs (it lives on its own object, "Network Login", never shared with a game relay); a <b>global object</b> is a scene
    /// object of a scene that is no realm (the Bootstrap scene's "Network World": the global relays), seen by every connection that HAS logged in wherever it is, and by nobody else.</para>
    /// </summary>
    public static class ObserverGate
    {
        public enum Verdict
        {
            /// <summary>The connection does not observe it.</summary>
            Hide = 0,
            /// <summary>The connection observes it.</summary>
            Show = 1,
            /// <summary>No opinion of the gate: the realm rule (same scene, distance) decides.</summary>
            AskTheRealmRule = 2,
        }

        public static Verdict Decide(bool loggedIn, bool isOwner, bool isLoginRelay, bool isGlobalObject)
        {
            if (isLoginRelay)
                return Verdict.Show; // before and after logging in: the account conversation, the character list and leaving the world go through it
            if (!loggedIn)
                return Verdict.Hide;
            if (isOwner || isGlobalObject)
                return Verdict.Show;
            return Verdict.AskTheRealmRule;
        }
    }
}
