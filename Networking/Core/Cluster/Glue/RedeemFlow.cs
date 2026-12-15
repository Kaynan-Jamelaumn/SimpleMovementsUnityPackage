#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Accounts;
using GameNet.Persistence;
using GameNet.Security;

namespace GameNet.Cluster
{
    /// <summary>
    /// A client that arrived with a redirect secret the HUB verified: who (the destination node's pseudonym), which character, which transfer and, for a dungeon, which run (spec O4: the dungeon node never searches runs by membership).
    /// <para>Threading: a plain value; copy freely.</para>
    /// </summary>
    public struct RedeemArrival
    {
        public long ConnKey;
        public string Pseudonym;
        public string CharacterId;
        public string TransferId;
        /// <summary>Empty for a city destination.</summary>
        public string RunId;

        public static RedeemArrival FromLink(LinkGatewayEvent e)
        {
            if (e == null)
                throw new ArgumentNullException(nameof(e));
            return new RedeemArrival { ConnKey = e.ConnKey, Pseudonym = e.Pseudonym, CharacterId = e.CharacterId, TransferId = e.TransferId, RunId = e.RunId };
        }
    }

    /// <summary>
    /// The DESTINATION side of a redirect. For a <c>Redeemed</c> event the order is fixed and every step has one failure path:
    /// <list type="number">
    /// <item>refuse at once (<c>ReportEnter(false)</c>, nothing else) when the node cannot take the player: draining, wrong role, a run that does not list this pseudonym or is over;</item>
    /// <item><c>Accept</c> the transfer (the lease and the record come with the grant); on failure <c>ReportEnter(false)</c> and NOTHING else: only the source can abort, the hub resolves the ticket;</item>
    /// <item>spawn (bind) the player, and only after that succeeded admit it to its run;</item>
    /// <item><c>ReportEnter(true)</c>.</item>
    /// </list>
    /// A spawn (or admit) that fails AFTER the accept releases what was taken (<c>Close(s, null)</c>: the lease ends with the state the hand-off stored) and reports <c>ReportEnter(false)</c>; a connection that vanishes mid-flow does the same without reporting, AT ONCE and also while the spawn is pending; a spawn that never
    /// answers is given up by <see cref="Tick"/> after <see cref="DefaultSpawnTimeoutMs"/>. An event for a connection the host no longer knows is refused before anything is taken from the hub. A repeated event for one connection, for a ticket (transfer id) that already has a flow,
    /// or for a character whose other flow is still running is ignored; a refused event leaves no entry. The hand-off hint of the record is given to the host exactly once.
    /// <para>Threading: main thread only; driven by events and by the callbacks of the interfaces it uses.</para>
    /// </summary>
    public sealed class RedeemFlow
    {
        private sealed class Entry
        {
            public RedeemArrival A;
            public string Realm = "";
            public bool Gone, Finished, SessionHeld, TimedOut;
            public LiveCharacter Session;
            /// <summary>When the spawn was requested (the flow's monotonic clock); -1 = no spawn pending.</summary>
            public long SpawnAskedMs = -1;
        }

        private readonly IClusterSessions sessions;
        private readonly IClusterHost host;
        private readonly IAccountGateway gateway;
        private readonly IRunHost runs;
        private readonly Func<CharacterRecord, string> hintReader;
        private readonly Dictionary<long, Entry> entries = new Dictionary<long, Entry>();
        private readonly Func<long> monoMs;
        private readonly long spawnTimeoutMs;

        /// <summary>How long a spawn may stay unanswered before the flow gives it up (the session is released, the client is told). PLACEHOLDER (a client that has not loaded its scene).</summary>
        public const long DefaultSpawnTimeoutMs = 60_000;

        /// <summary>Test seam (see <see cref="GlueMutations"/>).</summary>
        internal GlueMutations Mutations { get; set; }

        public Action<string> Log;

        /// <param name="runs">The run host (dungeon role); null on a city node.</param>
        /// <param name="hintReader">Reads the hand-off hint text out of the arriving record (the game knows which section holds it); null = no hint.</param>
        /// <param name="monoMs">The monotonic clock (ms) of the spawn deadline checked by <see cref="Tick"/>; null = no spawn deadline.</param>
        /// <param name="spawnTimeoutMs">How long a spawn may stay unanswered (see <see cref="DefaultSpawnTimeoutMs"/>).</param>
        public RedeemFlow(IClusterSessions s, IClusterHost h, IAccountGateway gw, IRunHost runs, Func<CharacterRecord, string> hintReader = null, Func<long> monoMs = null, long spawnTimeoutMs = DefaultSpawnTimeoutMs)
        {
            this.monoMs = monoMs;
            this.spawnTimeoutMs = Math.Max(1, spawnTimeoutMs);
            sessions = s ?? throw new ArgumentNullException(nameof(s));
            host = h ?? throw new ArgumentNullException(nameof(h));
            gateway = gw ?? throw new ArgumentNullException(nameof(gw));
            this.runs = runs;
            this.hintReader = hintReader;
        }

        public int Count => entries.Count;
        public int Duplicates { get; private set; }

        /// <summary>The gateway's <c>Redeemed</c> event (the pseudonym is <c>AccountId</c>; the in-process event has no run id: use <see cref="OnRedeemed"/> with <see cref="RedeemArrival.FromLink"/> in a cluster). Other kinds are ignored.</summary>
        public void OnGatewayEvent(GatewayEvent e)
        {
            if (e == null || e.Kind != GatewayEventKind.Redeemed)
                return;
            OnRedeemed(new RedeemArrival { ConnKey = e.ConnKey, Pseudonym = e.AccountId, CharacterId = e.CharacterId, TransferId = e.TransferId, RunId = "" });
        }

        public void OnRedeemed(RedeemArrival a)
        {
            if ((Mutations & GlueMutations.RedeemNoDedupe) == 0 && IsDuplicate(a))
            {
                Duplicates++;
                return;
            }
            var e = new Entry { A = a };   // registered only once the event passed every check that does not need the session layer: a refused event leaves nothing behind
            if (!GameNet.Security.Validate.Id(a.Pseudonym, ClusterLimits.MaxIdChars) || !Ids.IsWellFormed(a.CharacterId) || !Ids.IsWellFormed(a.TransferId)
                || (!string.IsNullOrEmpty(a.RunId) && !RealmRoute.IsRunId(a.RunId)))
            {
                Refuse(e, EnterTexts.NoSuchCharacter);
                return;
            }
            if (!SafeConnected(a.ConnKey))
            {
                // the client left while the hub's event was in flight: nobody can play on it, so the character is not taken from the hub
                Note("a redeem for a connection that is gone was refused");
                Refuse(e, EnterTexts.NotNow);
                return;
            }
            if (host.Role != NodeRole.City && host.Role != NodeRole.Dungeon)
            {
                Refuse(e, EnterTexts.NotNow);
                return;
            }
            if (!host.AcceptsNewPlayers(out LinkEnterReason why))
            {
                Refuse(e, EnterTexts.TextFor(why == LinkEnterReason.Ok ? LinkEnterReason.Maintenance : why));
                return;
            }
            string runId = a.RunId ?? "";
            if (host.Role == NodeRole.City)
            {
                if (runId.Length != 0)
                {
                    Refuse(e, LinkEnterReasons.Text(LinkEnterReason.DestinationRefused)); // a run id sent to a city: the hub is confused; nothing was touched
                    return;
                }
                e.Realm = RealmRoute.City;
            }
            else
            {
                if (runs == null)
                {
                    Refuse(e, LinkEnterReasons.Text(LinkEnterReason.DestinationRefused));
                    return;
                }
                if (runId.Length == 0 && !runs.TryFindRunByMember(a.Pseudonym, out runId))
                {
                    Refuse(e, LinkEnterReasons.Text(LinkEnterReason.DestinationRefused));
                    return;
                }
                if (!runs.CanAdmit(runId, a.Pseudonym, out string whyNot))
                {
                    Note("a redeem was refused by the run table: " + Clip(whyNot));
                    Refuse(e, LinkEnterReasons.Text(LinkEnterReason.DestinationRefused));
                    return;
                }
                e.A.RunId = runId;
                e.Realm = RealmRoute.DungeonRealm(runId);
                if (e.Realm == null)
                {
                    Refuse(e, LinkEnterReasons.Text(LinkEnterReason.DestinationRefused));
                    return;
                }
            }
            entries[a.ConnKey] = e;
            if ((Mutations & GlueMutations.RedeemSpawnsBeforeAccept) != 0)
            {
                // the defect: the player is bound before the accept answered (and with no session)
                sessions.Accept(a.Pseudonym, a.CharacterId, a.TransferId, e.Realm, r => OnAccepted(e, r));
                host.SpawnPlayer(new SpawnRequest { ConnKey = a.ConnKey, Target = new SpawnTarget { RealmId = e.Realm, RunId = e.A.RunId } }, new Sink(this, e));
                return;
            }
            sessions.Accept(a.Pseudonym, a.CharacterId, a.TransferId, e.Realm, r => OnAccepted(e, r));
        }

        private bool SafeConnected(long connKey)
        {
            try { return host.IsConnected(connKey); }
            catch (Exception) { return false; }
        }

        /// <summary>The same connection, the same ticket, or the same character while another flow for it is still running (a replayed or doubled event must not bind a second player to one session).</summary>
        private bool IsDuplicate(RedeemArrival a)
        {
            if (entries.ContainsKey(a.ConnKey))
                return true;
            foreach (Entry x in entries.Values)
            {
                if (string.Equals(x.A.TransferId, a.TransferId, StringComparison.Ordinal))
                    return true;
                if (!x.Finished && string.Equals(x.A.CharacterId, a.CharacterId, StringComparison.Ordinal))
                    return true;
            }
            return false;
        }

        private void OnAccepted(Entry e, OpenResult r)
        {
            if (e.Finished)
                return;
            if (r == null)
                r = new OpenResult { Status = DbStatus.Unavailable };
            if (!r.IsOk || r.Session == null)
            {
                if (e.Gone)
                {
                    e.Finished = true;
                    return;
                }
                Refuse(e, EnterTexts.TextFor(r.IsOk ? DbStatus.Invalid : r.Status, r.HeldHere)); // and nothing else: the hub resolves the ticket
                return;
            }
            e.Session = r.Session;
            e.SessionHeld = true;
            if (e.Gone)
            {
                Release(e);
                e.Finished = true;
                return;
            }
            if ((Mutations & GlueMutations.RedeemSpawnsBeforeAccept) != 0)
                return; // the mutant already spawned
            string hint = "";
            if (hintReader != null)
            {
                try { hint = hintReader(r.Record) ?? ""; }
                catch (Exception) { hint = ""; }
            }
            var request = new SpawnRequest
            {
                ConnKey = e.A.ConnKey,
                Session = r.Session,
                Record = r.Record,
                Target = new SpawnTarget { RealmId = e.Realm, RunId = e.A.RunId ?? "", Entrance = 0, HintText = hint },
            };
            if ((Mutations & GlueMutations.RedeemReportsBeforeSpawn) != 0)
                Report(e, true, ""); // the defect: the client is told it is in before the player exists
            e.SpawnAskedMs = monoMs != null ? monoMs() : 0;
            host.SpawnPlayer(request, new Sink(this, e));
        }

        private sealed class Sink : ISpawnSink
        {
            private readonly RedeemFlow flow;
            private readonly Entry e;
            private bool answered;

            public Sink(RedeemFlow flow, Entry e)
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
                // answered after it was given up (the session was released then): the late player must not stay
                try { host.Despawn(e.A.CharacterId, DespawnReason.Kicked); }
                catch (Exception) { }
                return;
            }
            if (e.Finished)
                return;
            e.SpawnAskedMs = -1;
            if (e.Gone)
            {
                e.Finished = true;
                try { host.Despawn(e.A.CharacterId, DespawnReason.Left); }
                catch (Exception) { }
                Release(e);
                return;
            }
            if (e.A.RunId != null && e.A.RunId.Length > 0)
            {
                // admitted only now that the player exists (the run table checks again: the run may have ended while the character was loaded)
                string whyNot;
                bool admitted;
                try { admitted = runs.Admit(e.A.RunId, e.A.Pseudonym, e.A.CharacterId, e.A.ConnKey, 0, out whyNot); }
                catch (Exception) { admitted = false; whyNot = "the run host failed"; }
                if (!admitted)
                {
                    Note("a spawned arrival was not admitted: " + Clip(whyNot));
                    e.Finished = true;
                    try { host.Despawn(e.A.CharacterId, DespawnReason.Kicked); }
                    catch (Exception) { }
                    Release(e);
                    Report(e, false, LinkEnterReasons.Text(LinkEnterReason.DestinationRefused));
                    return;
                }
            }
            e.Finished = true;
            if ((Mutations & GlueMutations.RedeemReportsBeforeSpawn) != 0)
                return; // already reported
            Report(e, true, "");
        }

        private void OnSpawnFailed(Entry e, string reason)
        {
            if (e.Finished || e.TimedOut)
                return;
            Note("spawn failed for " + e.A.CharacterId + ": " + Clip(reason));
            e.SpawnAskedMs = -1;
            Release(e);
            Refuse(e, EnterTexts.CouldNotLoad);
        }

        /// <summary>Ends the lease this destination took (the hand-off state stays as stored): a spawn that failed must not leave a session that is renewed for nobody.</summary>
        private void Release(Entry e)
        {
            if (!e.SessionHeld || e.Session == null)
                return;
            e.SessionHeld = false;
            try { sessions.Close(e.Session, null, x => { }); }
            catch (Exception ex) { Note("close threw " + ex.GetType().Name); }
        }

        /// <summary>
        /// The connection ended. What the flow already took (the accepted session) is released AT ONCE, also while a spawn is pending (the host's sink is not guaranteed to answer for a client that vanished); an accept still in flight is
        /// released when it completes, and a player that is bound later is despawned. The entry is forgotten.
        /// </summary>
        public void OnConnectionGone(long connKey)
        {
            if (!entries.TryGetValue(connKey, out Entry e))
                return;
            e.Gone = true;
            if (!e.Finished && e.SessionHeld)
                Release(e);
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
                Note("spawn timed out for " + e.A.CharacterId);
                e.TimedOut = true;
                e.SpawnAskedMs = -1;
                Release(e);
                Refuse(e, EnterTexts.CouldNotLoad);
            }
        }

        private void Refuse(Entry e, string text)
        {
            if (e.Finished)
                return;
            e.Finished = true;
            Report(e, false, text);
        }

        private void Report(Entry e, bool ok, string text)
        {
            if (e.Gone)
                return;
            try { gateway.ReportEnter(e.A.ConnKey, ok, text); }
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
