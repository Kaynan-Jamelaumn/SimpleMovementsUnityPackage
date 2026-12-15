#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Persistence;

namespace GameNet.Cluster
{
    /// <summary>Where a spawned player goes.
    /// <para>Threading: a plain value; copy freely.</para></summary>
    public struct SpawnTarget
    {
        /// <summary>The lease realm (<c>city</c> or <c>dungeon:</c> + run id).</summary>
        public string RealmId;
        /// <summary>For a dungeon arrival: the hub's run id.</summary>
        public string RunId;
        /// <summary>For a dungeon arrival: which entrance (0 = the first).</summary>
        public int Entrance;
        /// <summary>The hand-off hint text the source stored with the character (<see cref="TravelHint"/>), empty when there is none. Handed over exactly once per arrival.</summary>
        public string HintText;
    }

    /// <summary>
    /// What a spawn needs. The record belongs to the session (the host reads it, never keeps it).
    /// <para>Threading: plain data handed to the main thread.</para>
    /// </summary>
    public sealed class SpawnRequest
    {
        public long ConnKey;
        public LiveCharacter Session;
        public CharacterRecord Record;
        public SpawnTarget Target;
    }

    /// <summary>
    /// The outcome of <see cref="IClusterHost.SpawnPlayer"/>. Exactly one of the two is called, once, on the main thread (possibly from inside <c>SpawnPlayer</c>).
    /// <c>Spawned</c> means the player is BOUND to the session and the enter may be reported (for a city arrival the host may finish placing the object when the client has loaded its scene, after the report); <c>Failed</c> means nothing was bound.
    /// <para>Threading: main thread.</para>
    /// </summary>
    public interface ISpawnSink
    {
        void Spawned(long connKey);
        void Failed(long connKey, string reason);
    }

    /// <summary>
    /// What the node logic needs from the game (Unity: <c>ClusterGameHost</c> over NetLogin, the spawner, PlayerPersistence and Fish-Net). Plain C# callers use a fake. Every method is called on the main thread and returns at once; anything that takes time
    /// (a restore) answers through a sink.
    /// <para>Threading: main thread only. The flows never call it from a thread they own (they own none).</para>
    /// </summary>
    public interface IClusterHost
    {
        NodeRole Role { get; }
        int PlayerCount { get; }
        int MaxPlayers { get; }

        /// <summary>May this node take a new player now? False with the reason when it is draining, in maintenance, fenced or has no hub link (the flows then answer the client at once).</summary>
        bool AcceptsNewPlayers(out LinkEnterReason reason);

        /// <summary>May a character LEAVE from here now (a hand-off needs the hub link and a node that is neither fenced nor draining into silence)? <paramref name="why"/> is a fixed phrase for the player.</summary>
        bool CanBeginTravel(out string why);

        bool IsConnected(long connKey);
        void KickConnection(long connKey, string reason);

        /// <summary>
        /// A second login of a character this process holds (a stale session of the same account): kick its connection and close it. True when the holder is gone now and the open can be tried again.
        /// </summary>
        bool EvictStaleHolder(string characterId);

        /// <summary>Spawn (bind) the player for this connection and session. See <see cref="ISpawnSink"/>.</summary>
        void SpawnPlayer(SpawnRequest request, ISpawnSink sink);

        /// <summary>Cancel what the character has open that a capture must not see half done: a trade, a duel (forfeit), a vendor or storage window, a party invitation.</summary>
        void CancelInteractions(string characterId);

        /// <summary>The player can neither act, be hurt, hurt anybody nor be targeted (idempotent). Entered BEFORE the capture and kept until the hand-off ends.</summary>
        void MakeInert(string characterId);

        /// <summary>Undo <see cref="MakeInert"/> (idempotent, also for a character that is gone).</summary>
        void ResumeFromInert(string characterId);

        /// <summary>
        /// The state of the character as the hand-off should store it: every section of the game plus <paramref name="hintText"/> inside the location. False when the player object is gone or not in a state to be captured. Pure with respect to the
        /// session: it saves nothing.
        /// </summary>
        bool TryCaptureFinalState(string characterId, string hintText, out IDictionary<string, string> sections);

        /// <summary>Remove the player object. It NEVER saves (what the database holds is the truth) and it forgets the inert state of the character.</summary>
        void Despawn(string characterId, DespawnReason reason);

        /// <summary>Say something to a player (a fixed text; never an id, a secret or an account name).</summary>
        void Tell(string characterId, string text);
    }

    /// <summary>The summary of a run the dungeon node reports in its NodeReport.
    /// <para>Threading: plain data built and read on the main thread.</para></summary>
    public sealed class RunSummary
    {
        public string RunId = "";
        public RunState State;
        public int Players;
        public IReadOnlyList<string> Members = new string[0];
    }

    /// <summary>
    /// The dungeon role's run host (Unity: <c>ClusterRunHost</c> over <c>DungeonSession</c>).
    /// <para>Threading: main thread only.</para>
    /// </summary>
    public interface IRunHost
    {
        int MaxRuns { get; }

        /// <summary>Register a run lazily (the dungeon is generated at the first admit). False with a fixed reason when the preset cannot be built.</summary>
        bool BuildRun(RunSpec spec, out string whyNot);

        /// <summary>Is this run live and does it list this pseudonym (and have room)? A pure question; it changes nothing.</summary>
        bool CanAdmit(string runId, string pseudonym, out string whyNot);

        /// <summary>Put an arrived player into its run. Called only after the player was spawned.</summary>
        bool Admit(string runId, string pseudonym, string characterId, long connKey, int entrance, out string whyNot);

        /// <summary>Fallback for a Redeemed event that carries no run id: the ONE live run that lists the pseudonym.</summary>
        bool TryFindRunByMember(string pseudonym, out string runId);

        void CloseRun(string runId, RunCloseReason why);

        IReadOnlyList<RunSummary> Snapshot();

        event Action<string, RunEndKind> RunEnded;
    }
}
#endif
