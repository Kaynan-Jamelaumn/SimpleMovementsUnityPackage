#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Persistence;

namespace GameNet.Cluster
{
    public enum RunPrepareRefusal
    {
        None = 0,
        /// <summary>The spec breaks a cap or a charset.</summary>
        Invalid,
        /// <summary>The preset key is not in the catalog.</summary>
        UnknownPreset,
        /// <summary>The node hosts as many runs as it may.</summary>
        NoCapacity,
        /// <summary>The run id is known with another spec (a confused hub): refused, never merged.</summary>
        Conflict,
        /// <summary>The run was closed already; a run id is never used twice.</summary>
        Closed,
    }

    /// <summary>The answer of <see cref="RunBook.Prepare"/>.
    /// <para>Threading: plain data returned to the main thread.</para></summary>
    public sealed class RunPrepare
    {
        public bool Ok;
        /// <summary>A fixed phrase (never an echo of the spec).</summary>
        public string Reason = "";
        public RunPrepareRefusal Refusal;
        /// <summary>The same run was prepared before and is still live: nothing changed (the hub may have repeated its message after a restart).</summary>
        public bool AlreadyPrepared;
    }

    /// <summary>
    /// The dungeon node's table of runs: what the hub prepared, who may enter, how many are inside. Pure: the monotonic clock is injected and every duration comes from the hub (never wall time).
    /// <list type="bullet">
    /// <item><see cref="Prepare"/> is idempotent per run id, bounded by <c>maxRuns</c>, and refuses an unknown preset key.</item>
    /// <item><see cref="Admit"/> accepts only pseudonyms the spec lists, only while the run is live and has room; the first admit marks the run Active and stops its expiry.</item>
    /// <item>A run nobody entered expires after the spec's duration (<see cref="Sweep"/>); <see cref="Close"/> frees the capacity and remembers the id as closed (it is never reused).</item>
    /// <item><see cref="Snapshot"/> is what the NodeReport carries.</item>
    /// </list>
    /// <para>Threading: main thread only (no locks; the caller serialises). Nothing here calls back into application code.</para>
    /// </summary>
    public sealed class RunBook
    {
        /// <summary>How many closed run ids are remembered (so a repeated PrepareRun of a finished run is refused, not rebuilt).</summary>
        public const int ClosedMemory = 256;

        private sealed class Entry
        {
            public RunSpec Spec;
            public RunPreset Preset;
            public long DeadlineMs;
            public RunState State = RunState.Open;
            public bool EverEntered;
            public readonly HashSet<string> Present = new HashSet<string>(StringComparer.Ordinal);
        }

        private readonly int maxRuns;
        private readonly Func<long> monoMs;
        private readonly IRunPresetCatalog catalog;
        private readonly Dictionary<string, Entry> live = new Dictionary<string, Entry>(StringComparer.Ordinal);
        private readonly Queue<string> closedOrder = new Queue<string>();
        private readonly HashSet<string> closed = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<string> sweptByPrepare = new List<string>();

        public RunBook(int maxRuns, Func<long> monoMs, IRunPresetCatalog catalog)
        {
            if (maxRuns < 1 || maxRuns > ClusterLimits.MaxReportRuns)
                throw new ArgumentOutOfRangeException(nameof(maxRuns));
            this.maxRuns = maxRuns;
            this.monoMs = monoMs ?? throw new ArgumentNullException(nameof(monoMs));
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        }

        public int MaxRuns => maxRuns;

        /// <summary>Live runs (prepared, not closed).</summary>
        public int Count => live.Count;

        private static RunPrepare Refuse(RunPrepareRefusal why, string reason) => new RunPrepare { Ok = false, Refusal = why, Reason = reason };

        /// <summary>Books a run. Idempotent: the same run again answers Ok with <see cref="RunPrepare.AlreadyPrepared"/> and changes nothing (the expiry is not extended).</summary>
        public RunPrepare Prepare(RunSpec spec)
        {
            if (spec == null)
                return Refuse(RunPrepareRefusal.Invalid, "no run");
            if (!spec.Validate(out string why))
                return Refuse(RunPrepareRefusal.Invalid, why);
            if (live.TryGetValue(spec.RunId, out Entry existing))
                return spec.SameRunAs(existing.Spec)
                    ? new RunPrepare { Ok = true, AlreadyPrepared = true }
                    : Refuse(RunPrepareRefusal.Conflict, "the run id is already in use with another description");
            if (closed.Contains(spec.RunId))
                return Refuse(RunPrepareRefusal.Closed, "the run was closed");
            RunPreset preset;
            bool found;
            try
            {
                found = catalog.TryGet(spec.Mode, out preset);
            }
            catch (Exception)
            {
                found = false;
                preset = null;
            }
            if (!found || preset == null)
                return Refuse(RunPrepareRefusal.UnknownPreset, "the preset is not in this node's catalog");
            if (spec.MaxPlayers > preset.MaxPlayers)
                return Refuse(RunPrepareRefusal.Invalid, "the preset holds fewer players than the run asks for");
            if (live.Count >= maxRuns)
            {
                // a run that expired unopened holds a slot nobody can use: close it before refusing (the host's next Sweep still reports it)
                var expired = new List<string>();
                if (Sweep(expired) > 0)
                    sweptByPrepare.AddRange(expired);
            }
            if (live.Count >= maxRuns)
                return Refuse(RunPrepareRefusal.NoCapacity, "this node hosts as many runs as it may");
            live[spec.RunId] = new Entry { Spec = spec, Preset = preset, DeadlineMs = monoMs() + spec.ExpiresInMs };
            return new RunPrepare { Ok = true };
        }

        /// <summary>Is this run live (prepared and not closed)? An unopened run past its expiry is closed first.</summary>
        public bool Has(string runId)
        {
            return TryLive(runId, out _);
        }

        private bool TryLive(string runId, out Entry e)
        {
            e = null;
            if (runId == null || !live.TryGetValue(runId, out e))
                return false;
            if (!e.EverEntered && monoMs() >= e.DeadlineMs)
            {
                CloseCore(runId);
                e = null;
                return false;
            }
            return true;
        }

        /// <summary>The preset of a live run (what the host builds).</summary>
        public bool TryGetPreset(string runId, out RunPreset preset)
        {
            preset = null;
            if (!TryLive(runId, out Entry e))
                return false;
            preset = e.Preset;
            return true;
        }

        /// <summary>The members of a live run.</summary>
        public bool TryGetMembers(string runId, out IReadOnlyList<string> members)
        {
            members = null;
            if (!TryLive(runId, out Entry e))
                return false;
            members = e.Spec.Members;
            return true;
        }

        /// <summary>
        /// FALLBACK only (the Redeemed event carries its run id, spec O4): the ONE live run that lists this pseudonym. Two runs listing it (a hub that broke "one run per account") is ambiguous and answers false.
        /// </summary>
        public bool FindByMember(string pseudonym, out string runId)
        {
            runId = "";
            if (pseudonym == null)
                return false;
            string found = null;
            foreach (string id in SortedIds())
            {
                if (!TryLive(id, out Entry e))
                    continue;
                if (Contains(e.Spec.Members, pseudonym))
                {
                    if (found != null)
                        return false;
                    found = id;
                }
            }
            if (found == null)
                return false;
            runId = found;
            return true;
        }

        private static bool Contains(IReadOnlyList<string> members, string pseudonym)
        {
            for (int i = 0; i < members.Count; i++)
                if (string.Equals(members[i], pseudonym, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>Would <see cref="Admit"/> succeed now? Changes nothing (a run past its expiry is closed as a side effect, as in every read).</summary>
        public bool CanAdmit(string runId, string pseudonym, out string why)
        {
            why = "";
            if (!TryLive(runId, out Entry e))
            {
                why = "the run is not available";
                return false;
            }
            if (pseudonym == null || !Contains(e.Spec.Members, pseudonym))
            {
                why = "this player is not a member of the run";
                return false;
            }
            if (!e.Present.Contains(pseudonym) && e.Present.Count >= e.Spec.MaxPlayers)
            {
                why = "the run is full";
                return false;
            }
            return true;
        }

        /// <summary>Lets a member in. Idempotent for a pseudonym that is inside already. The first admit makes the run Active and ends its expiry.</summary>
        public bool Admit(string runId, string pseudonym, out string why)
        {
            if (!CanAdmit(runId, pseudonym, out why))
                return false;
            Entry e = live[runId];
            e.Present.Add(pseudonym);
            e.EverEntered = true;
            e.State = RunState.Active;
            return true;
        }

        /// <summary>A member left the run. Returns the players still inside, or -1 when the run is not known.</summary>
        public int Leave(string runId, string pseudonym)
        {
            if (runId == null || !live.TryGetValue(runId, out Entry e))
                return -1;
            if (pseudonym != null)
                e.Present.Remove(pseudonym);
            return e.Present.Count;
        }

        /// <summary>Ends a run and frees its capacity. False when it is not live (idempotent). The id is remembered as closed.</summary>
        public bool Close(string runId, RunCloseReason reason)
        {
            return runId != null && CloseCore(runId);
        }

        private bool CloseCore(string runId)
        {
            if (!live.Remove(runId))
                return false;
            if (closed.Add(runId))
            {
                closedOrder.Enqueue(runId);
                while (closedOrder.Count > ClosedMemory)
                    closed.Remove(closedOrder.Dequeue());
            }
            return true;
        }

        /// <summary>Closes every run nobody entered whose time ran out; returns how many (and their ids in <paramref name="closedIds"/> when given).</summary>
        public int Sweep(IList<string> closedIds = null)
        {
            long now = monoMs();
            int n = 0;
            if (sweptByPrepare.Count > 0)
            {
                // runs a Prepare had to close to make room: reported here, once
                foreach (string id in sweptByPrepare)
                {
                    closedIds?.Add(id);
                    n++;
                }
                sweptByPrepare.Clear();
            }
            foreach (string id in SortedIds())
            {
                if (!live.TryGetValue(id, out Entry e))
                    continue;
                if (!e.EverEntered && now >= e.DeadlineMs)
                {
                    CloseCore(id);
                    closedIds?.Add(id);
                    n++;
                }
            }
            return n;
        }

        private List<string> SortedIds()
        {
            var ids = new List<string>(live.Keys);
            ids.Sort(StringComparer.Ordinal);
            return ids;
        }

        /// <summary>What a NodeReport carries: the live runs in a fixed order (at most <see cref="ClusterLimits.MaxReportRuns"/>).</summary>
        public IReadOnlyList<RunSummary> Snapshot()
        {
            var list = new List<RunSummary>();
            foreach (string id in SortedIds())
            {
                if (!TryLive(id, out Entry e))
                    continue;
                if (list.Count >= ClusterLimits.MaxReportRuns)
                    break;
                list.Add(new RunSummary { RunId = id, State = e.State, Players = e.Present.Count, Members = e.Spec.Members });
            }
            return list;
        }
    }

    /// <summary>
    /// A dungeon node's answer to <c>PrepareRun</c> in one place: book the run, ask the host to build it, and say whether the node may answer <c>RunReady</c>. A refusal (an unknown preset, no capacity, a host that cannot build it) books nothing.
    /// <para>Threading: main thread only.</para>
    /// </summary>
    public sealed class RunPrepareHandler
    {
        private readonly RunBook book;
        private readonly IRunHost host;

        public RunPrepareHandler(RunBook book, IRunHost host)
        {
            this.book = book ?? throw new ArgumentNullException(nameof(book));
            this.host = host ?? throw new ArgumentNullException(nameof(host));
        }

        /// <summary>True when the node should send <c>RunReady</c>. A repeated message for a prepared run is answered true again without building it twice.</summary>
        public bool OnPrepareRun(LinkPrepareRun message, out string why)
        {
            why = "";
            if (message == null)
            {
                why = "no message";
                return false;
            }
            RunSpec spec = RunSpec.FromLink(message);
            RunPrepare p = book.Prepare(spec);
            if (!p.Ok)
            {
                why = p.Reason;
                return false;
            }
            if (p.AlreadyPrepared)
                return true;
            string whyNot;
            bool built;
            try
            {
                built = host.BuildRun(spec, out whyNot);
            }
            catch (Exception)
            {
                built = false;
                whyNot = "the host could not build the run";
            }
            if (!built)
            {
                book.Close(spec.RunId, RunCloseReason.Operator);
                why = string.IsNullOrEmpty(whyNot) ? "the host could not build the run" : whyNot;
                return false;
            }
            return true;
        }
    }
}
#endif
