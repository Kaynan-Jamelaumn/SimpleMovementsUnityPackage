#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// The words a player reads when an enter is refused, and the mapping between those words and the wire's closed set (<see cref="LinkEnterReason"/>): the hub owns every text a client sees, so the remote gateway turns the node's
    /// <c>ReportEnter(false, text)</c> into a reason code with <see cref="ReasonFor"/>. The status table is the one that was inline in <c>NetLogin.HandleEnter</c> (a golden test pins it).
    /// <para>Threading: constants and pure functions; any thread.</para>
    /// </summary>
    public static class EnterTexts
    {
        public const string NotNow = "That cannot be done right now.";
        public const string NoSuchCharacter = "That character does not exist.";
        public const string Full = "The server is full right now. Try again in a moment.";
        public const string Held = "That character is already in the world (in another window?). Try again in a moment.";
        public const string Moving = "That character is moving between realms. Try again in a moment.";
        public const string Banned = "This account is banned.";
        public const string Busy = "The server is busy right now. Try again in a moment.";
        public const string CouldNotLoad = "The character could not be loaded.";

        /// <summary>The text for the status a failed open or accept ended in (the table of <c>NetLogin.HandleEnter</c>). <paramref name="heldHere"/> says the holder is a session of this very process (a second login): the player is told the same thing.</summary>
        public static string TextFor(DbStatus status, bool heldHere)
        {
            switch (status)
            {
                case DbStatus.Held: return Held;
                case DbStatus.InTransit: return Moving;
                case DbStatus.NotFound: return NoSuchCharacter;
                case DbStatus.Banned: return Banned;
                case DbStatus.Throttled:
                case DbStatus.Unavailable: return Busy;
                default: return CouldNotLoad;
            }
        }

        /// <summary>The text for a reason code the host gave (<see cref="IClusterHost.AcceptsNewPlayers"/>).</summary>
        public static string TextFor(LinkEnterReason reason)
        {
            switch (reason)
            {
                case LinkEnterReason.Ok: return "";
                case LinkEnterReason.WorldFull: return Full;
                case LinkEnterReason.CharacterUnavailable: return Held;
                default: return LinkEnterReasons.Text(reason);
            }
        }

        /// <summary>The reason code that stands for a text this module produced (the remote gateway sends the code, the hub says the words). Any other text is <see cref="LinkEnterReason.Failed"/>.</summary>
        public static LinkEnterReason ReasonFor(string text)
        {
            if (string.IsNullOrEmpty(text))
                return LinkEnterReason.Ok;
            switch (text)
            {
                case Full: return LinkEnterReason.WorldFull;
                case Held:
                case Moving:
                case NoSuchCharacter:
                case Banned:
                case Busy:
                case CouldNotLoad: return LinkEnterReason.CharacterUnavailable;
                case NotNow: return LinkEnterReason.Failed;
                default:
                    if (text == LinkEnterReasons.Text(LinkEnterReason.Maintenance))
                        return LinkEnterReason.Maintenance;
                    if (text == LinkEnterReasons.Text(LinkEnterReason.DestinationRefused))
                        return LinkEnterReason.DestinationRefused;
                    if (text == LinkEnterReasons.Text(LinkEnterReason.WorldFull))
                        return LinkEnterReason.WorldFull;
                    return LinkEnterReason.Failed;
            }
        }
    }

    /// <summary>
    /// The CITY side of "a player chose a character" (the pure twin of <c>NetLogin.HandleEnter</c>): the hub's grant is already made, so the flow opens the character under the PSEUDONYM (never an account name), binds the player and answers the
    /// account service. Every refused or failed enter ends in <c>ReportEnter(false, text)</c>; a connection that vanishes mid-flow (or a <c>LeaveWorld</c> of an unfinished flow) releases whatever was opened AT ONCE, also while the spawn is pending, and a spawn that never answers is given up by
    /// <see cref="Tick"/> after <see cref="DefaultSpawnTimeoutMs"/>. A second <c>EnterWorld</c> for a connection whose flow is unfinished, or finished and in the world, is ignored; after a refusal, or after the client's <c>LeaveWorld</c> (back to the character list), the next enter on the same
    /// connection is served. The capacity check counts the enters that are in flight (they have no player yet).
    /// <para>Threading: main thread only; driven by events and by the callbacks of the interfaces it uses (a synchronous fake completes inside the call).</para>
    /// </summary>
    public sealed class EnterFlow
    {
        private sealed class Entry
        {
            public long ConnKey;
            public string Pseudonym, CharacterId;
            public bool Gone, Retried, Finished, TimedOut, Released;
            public LiveCharacter Session;
            /// <summary>When the spawn was requested (the monotonic clock of the flow); -1 = no spawn pending.</summary>
            public long SpawnAskedMs = -1;
        }

        private readonly IClusterSessions sessions;
        private readonly IClusterHost host;
        private readonly IAccountGateway gateway;
        private readonly Dictionary<long, Entry> entries = new Dictionary<long, Entry>();
        private readonly Func<long> monoMs;
        private readonly long spawnTimeoutMs;

        /// <summary>How long a spawn may stay unanswered before the flow gives it up (the session is released, the client is told). PLACEHOLDER (a client that has not loaded its scene).</summary>
        public const long DefaultSpawnTimeoutMs = 60_000;

        /// <summary>Test seam (see <see cref="GlueMutations"/>).</summary>
        internal GlueMutations Mutations { get; set; }

        public Action<string> Log;

        /// <param name="monoMs">The monotonic clock (ms) of the spawn deadline checked by <see cref="Tick"/>; null = no spawn deadline (a fake without a clock).</param>
        /// <param name="spawnTimeoutMs">How long a spawn may stay unanswered (see <see cref="DefaultSpawnTimeoutMs"/>).</param>
        public EnterFlow(IClusterSessions s, IClusterHost h, IAccountGateway gw, Func<long> monoMs = null, long spawnTimeoutMs = DefaultSpawnTimeoutMs)
        {
            sessions = s ?? throw new ArgumentNullException(nameof(s));
            host = h ?? throw new ArgumentNullException(nameof(h));
            gateway = gw ?? throw new ArgumentNullException(nameof(gw));
            this.monoMs = monoMs;
            this.spawnTimeoutMs = Math.Max(1, spawnTimeoutMs);
        }

        /// <summary>Flows in progress or finished and not yet forgotten (one per connection).</summary>
        public int Count => entries.Count;

        /// <summary>Events ignored because the connection already had a flow.</summary>
        public int Duplicates { get; private set; }

        /// <summary>The golden table (see <see cref="EnterTexts.TextFor(DbStatus,bool)"/>).</summary>
        public static string TextFor(DbStatus s, bool heldHere) => EnterTexts.TextFor(s, heldHere);

        /// <summary>The convenience for the account gateway's event: an EnterWorld event of the REMOTE gateway carries the pseudonym in <c>AccountId</c> (it blanks the name). Other kinds are ignored.</summary>
        public void OnGatewayEvent(GatewayEvent e)
        {
            if (e == null)
                return;
            if (e.Kind == GatewayEventKind.LeaveWorld)
            {
                OnLeftWorld(e.ConnKey);
                return;
            }
            if (e.Kind != GatewayEventKind.EnterWorld)
                return;
            string who = (Mutations & GlueMutations.EnterUsesAccountName) != 0 ? e.AccountName : e.AccountId;
            OnEnterWorld(e.ConnKey, who, e.CharacterId);
        }

        /// <summary>
        /// The client went back to the character list on a connection that stays (the gateway's <c>LeaveWorld</c>): the finished flow of that connection is forgotten so that the NEXT enter on it is served. A flow still in progress is
        /// cancelled like a vanished connection (what it opened is released, nothing is reported).
        /// </summary>
        public void OnLeftWorld(long connKey)
        {
            if (!entries.TryGetValue(connKey, out Entry e))
                return;
            if (e.Finished)
            {
                entries.Remove(connKey);
                return;
            }
            OnConnectionGone(connKey);
        }

        public void OnEnterWorld(long connKey, string pseudonym, string characterId)
        {
            if (entries.ContainsKey(connKey))
            {
                Duplicates++;
                return;
            }
            var e = new Entry { ConnKey = connKey, Pseudonym = pseudonym ?? "", CharacterId = characterId ?? "" };
            entries[connKey] = e;
            if (!GameNet.Security.Validate.Id(e.Pseudonym, ClusterLimits.MaxIdChars) || !Ids.IsWellFormed(e.CharacterId))
            {
                Refuse(e, EnterTexts.NoSuchCharacter);
                return;
            }
            if (host.Role != NodeRole.City)
            {
                Refuse(e, EnterTexts.NotNow);
                return;
            }
            if (!host.AcceptsNewPlayers(out LinkEnterReason why))
            {
                Refuse(e, EnterTexts.TextFor(why == LinkEnterReason.Ok ? LinkEnterReason.Maintenance : why));
                return;
            }
            if (host.PlayerCount + InFlightExcept(e) >= Math.Max(1, host.MaxPlayers))
            {
                Refuse(e, EnterTexts.Full);
                return;
            }
            Open(e);
        }

        /// <summary>The enters that passed the capacity check and have no player yet (the host's player count does not see them until their spawn).</summary>
        private int InFlightExcept(Entry self)
        {
            int n = 0;
            foreach (Entry x in entries.Values)
                if (!ReferenceEquals(x, self) && !x.Finished && !x.Gone)
                    n++;
            return n;
        }

        private void Open(Entry e)
        {
            sessions.Open(e.Pseudonym, e.CharacterId, RealmRoute.City, r => OnOpened(e, r));
        }

        private void OnOpened(Entry e, OpenResult r)
        {
            if (e.Finished)
                return;
            if (r == null)
                r = new OpenResult { Status = DbStatus.Unavailable };
            if (e.Gone)
            {
                if (r.IsOk && r.Session != null)
                    sessions.Close(r.Session, null, x => { });
                e.Finished = true;
                return;
            }
            if (!r.IsOk)
            {
                if (r.Status == DbStatus.Held && r.HeldHere && !e.Retried && SafeEvict(e.CharacterId))
                {
                    e.Retried = true;
                    Open(e);
                    return;
                }
                Refuse(e, EnterTexts.TextFor(r.Status, r.HeldHere));
                return;
            }
            e.Session = r.Session;
            e.SpawnAskedMs = monoMs != null ? monoMs() : 0;
            var request = new SpawnRequest
            {
                ConnKey = e.ConnKey,
                Session = r.Session,
                Record = r.Record,
                Target = new SpawnTarget { RealmId = RealmRoute.City },
            };
            host.SpawnPlayer(request, new Sink(this, e));
        }

        private bool SafeEvict(string characterId)
        {
            try { return host.EvictStaleHolder(characterId); }
            catch (Exception) { return false; }
        }

        private sealed class Sink : ISpawnSink
        {
            private readonly EnterFlow flow;
            private readonly Entry e;
            private bool answered;

            public Sink(EnterFlow flow, Entry e)
            {
                this.flow = flow;
                this.e = e;
            }

            public void Spawned(long connKey)
            {
                if (answered)
                    return;
                answered = true;
                flow.OnSpawned(e);
            }

            public void Failed(long connKey, string reason)
            {
                if (answered)
                    return;
                answered = true;
                flow.OnSpawnFailed(e, reason);
            }
        }

        private void OnSpawned(Entry e)
        {
            if (e.TimedOut)
            {
                // the spawn answered after it was given up (the session was released then): the late player must not stay
                try { host.Despawn(e.CharacterId, DespawnReason.Kicked); }
                catch (Exception) { }
                return;
            }
            if (e.Finished)
                return;
            e.Finished = true;
            e.SpawnAskedMs = -1;
            if (e.Gone)
            {
                try { host.Despawn(e.CharacterId, DespawnReason.Left); }
                catch (Exception) { }
                Release(e);
                return;
            }
            Report(e, true, "");
        }

        private void OnSpawnFailed(Entry e, string reason)
        {
            if (e.Finished || e.TimedOut)
                return;
            Note("spawn failed for " + e.CharacterId + ": " + Clip(reason));
            e.SpawnAskedMs = -1;
            Release(e); // release what was opened: nothing was played
            Refuse(e, EnterTexts.CouldNotLoad);
        }

        /// <summary>Ends the lease this flow opened, once (a session that was bound and reported belongs to the normal logout path and is never released here).</summary>
        private void Release(Entry e)
        {
            if (e.Session == null || e.Released)
                return;
            e.Released = true;
            try { sessions.Close(e.Session, null, x => { }); }
            catch (Exception ex) { Note("close threw " + ex.GetType().Name); }
        }

        /// <summary>
        /// The connection ended (the network library's event). What the flow opened is released AT ONCE, also while a spawn is pending (the host's sink is not guaranteed to answer for a client that vanished); a player that is bound
        /// later is despawned. The flow is forgotten.
        /// </summary>
        public void OnConnectionGone(long connKey)
        {
            if (!entries.TryGetValue(connKey, out Entry e))
                return;
            e.Gone = true;
            if (!e.Finished && e.Session != null)
                Release(e);   // a spawn is pending: the late Spawned despawns, the lease ends now
            // a finished flow: the player was bound and the enter reported: the normal logout path owns the session now
            entries.Remove(connKey);
        }

        /// <summary>Drives the spawn deadline (about once a second): a spawn that was not answered in time is given up like a failed one (the session is released, the client is told).</summary>
        public void Tick()
        {
            if (monoMs == null || entries.Count == 0)
                return;
            long now = monoMs();
            List<Entry> late = null;
            foreach (Entry e in entries.Values)
                if (!e.Finished && !e.Gone && e.SpawnAskedMs >= 0 && now - e.SpawnAskedMs >= spawnTimeoutMs)
                    (late ?? (late = new List<Entry>())).Add(e);
            if (late == null)
                return;
            foreach (Entry e in late)
            {
                Note("spawn timed out for " + e.CharacterId);
                e.TimedOut = true;
                e.SpawnAskedMs = -1;
                Release(e);
                Refuse(e, EnterTexts.CouldNotLoad);
            }
        }

        private void Refuse(Entry e, string text)
        {
            if (e.Finished && e.Gone)
                return;
            bool wasFinished = e.Finished;
            e.Finished = true;
            Report(e, false, text);
            // a refused enter leaves nothing to protect: the client is back at its character list and may try again on the same connection
            if (!wasFinished && entries.TryGetValue(e.ConnKey, out Entry cur) && ReferenceEquals(cur, e))
                entries.Remove(e.ConnKey);
        }

        private void Report(Entry e, bool ok, string text)
        {
            if (e.Gone)
                return;
            try { gateway.ReportEnter(e.ConnKey, ok, text); }
            catch (Exception ex) { Note("report enter threw " + ex.GetType().Name); }
        }

        private void Note(string text)
        {
            try { Log?.Invoke(text); }
            catch (Exception) { }
        }

        private static string Clip(string s)
        {
            if (string.IsNullOrEmpty(s))
                return "";
            return s.Length > 80 ? s.Substring(0, 80) : s;
        }
    }
}
#endif
