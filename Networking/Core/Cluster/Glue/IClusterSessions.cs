#if SM_CLUSTER
using System;
using System.Collections.Generic;
using GameNet.Persistence;

namespace GameNet.Cluster
{
    /// <summary>Where a hand-off goes (what the node tells the hub; the hub resolves the host, the generation, the ticket and the secret itself, spec O8).
    /// <para>Threading: plain data built by one saga and read on the main thread.</para></summary>
    public sealed class TransferTarget
    {
        /// <summary>City (the hub picks a live city node) or Dungeon (the node that hosts <see cref="RunId"/>).</summary>
        public NodeRole DestRole;
        /// <summary>The realm the character arrives in (a lease realm: <c>city</c> or <c>dungeon:</c> + run id).</summary>
        public string DestRealm = "";
        /// <summary>The hub's run id for a dungeon destination, else empty.</summary>
        public string RunId = "";
    }

    /// <summary>
    /// The answer of <see cref="IClusterSessions.BeginTransfer"/>. Durations only: the node never sees the hub's clock (the ticket lives <see cref="TicketTtlMs"/> from the node's own send).
    /// <para>Threading: a plain value built by the adapter and read on the main thread.</para>
    /// </summary>
    public sealed class BeginTransferResult
    {
        public DbStatus Status;
        public string Message = "";
        /// <summary>The hub's transfer id (Ok only).</summary>
        public string TransferId = "";
        /// <summary>How long the ticket lives, measured from when the request was sent (0 = unknown: the saga uses its configured value).</summary>
        public long TicketTtlMs;
        /// <summary>The run id of a dungeon destination as the hub confirmed it.</summary>
        public string RunId = "";
        /// <summary>The request got no answer: the hand-off MAY have been committed (the session is doubtful until it is reconciled). The saga then keeps the character frozen and waits for the hub's resolution.</summary>
        public bool OutcomeUnknown;

        public bool IsOk => Status == DbStatus.Ok;

        public static BeginTransferResult Ok(string transferId, long ttlMs = 0, string runId = "") => new BeginTransferResult { Status = DbStatus.Ok, TransferId = transferId ?? "", TicketTtlMs = ttlMs, RunId = runId ?? "" };
        public static BeginTransferResult Fail(DbStatus status, string message = "", bool unknown = false) => new BeginTransferResult { Status = status, Message = message ?? "", OutcomeUnknown = unknown };
    }

    /// <summary>
    /// The narrow view of <c>SessionManager</c> (through the serial executor of R1b) that the node flows use. Every operation that may wait for the hub is CALLBACK shaped: <c>done</c> is invoked exactly once, on the main thread, from inside
    /// the call (a synchronous fake) or later from the pump (the asynchronous adapter). The flows never assume which. The Unity side writes the adapter over <c>SessionManager</c>; the tests use a fake with a manual completion queue and failure injection.
    /// <para>There is deliberately NO <c>Save</c> here and no <c>Park</c>: after a hand-off began the only writes the flows may cause are the manager's own (<c>Close(s, null)</c> on a session whose redirect is out PARKS it, it does not save).</para>
    /// <para>Threading: main thread only (the adapter marshals to the session executor).</para>
    /// </summary>
    public interface IClusterSessions
    {
        /// <summary>Take a character (the grant was made by the hub): <c>SessionManager.Open(pseudonym, characterId, realm)</c>. The pseudonym is the "account id".</summary>
        void Open(string pseudonym, string characterId, string realm, Action<OpenResult> done);

        /// <summary>The destination side of a hand-off: <c>SessionManager.Accept</c>; repeating it is safe.</summary>
        void Accept(string pseudonym, string characterId, string transferId, string realm, Action<OpenResult> done);

        /// <summary>
        /// <c>SessionManager.Settle</c>: finish (or fail) the writes that are in flight (a trade group, a value move) so that a capture taken afterwards is the whole truth. <c>ok</c> false carries a fixed reason.
        /// <para>It is also the RECONCILE the redirect saga relies on for a hand-off whose answer was lost: the manager reads the character and adopts a stored hand-off (the session becomes <c>InTransit</c> and <see cref="LiveCharacter.TransferId"/> names it), or finds nothing stored
        /// (the session stays <c>Active</c>, <c>ok</c> true), or finds the character taken (<c>Lost</c>). The saga reads <c>s.State</c> and <c>s.TransferId</c> after the callback.</para>
        /// </summary>
        void Settle(LiveCharacter s, Action<bool, string> done);

        /// <summary>Commit the final state and hand the character off (the hub chooses everything about the destination). The sections are the capture taken AFTER the character was made inert.</summary>
        void BeginTransfer(LiveCharacter s, TransferTarget target, IDictionary<string, string> sections, Action<BeginTransferResult> done);

        /// <summary>
        /// Take the character back from a hand-off that did not complete. On a parked session (its player is gone) the manager releases it as the hand-off left it.
        /// <para>Status <c>Invalid</c> ("no hand-off is pending") is NOT proof that the character is back: the manager answers it for an <c>Active</c> session (back), but also for a <c>Lost</c> one (the destination owns the character) and a <c>Closed</c> one (the manager already applied
        /// the hub's Accepted, or released it). The saga reads <c>s.State</c> to tell.</para>
        /// </summary>
        void AbortTransfer(LiveCharacter s, Action<TransferOutcome> done);

        /// <summary>The destination took the character: forget the session without touching the database.</summary>
        void Detach(LiveCharacter s);

        /// <summary>
        /// End the session. With <c>finalSections</c> null the character is released as last stored; on a session whose REDIRECT is out the manager parks it instead (no database call) and IGNORES any sections, also when the hand-off was found stored while the session was closing
        /// (an unanswered begin). The flows pass non-null sections only (a) for a session that has no hand-off begun, (b) after a hand-off request was refused for certain, and (c) queued behind a hand-off request whose answer is still out when the player leaves: the capture is then stored
        /// if the request is refused and ignored if a redirect went through (the session layer decides, in its serial order; an adapter must keep that semantics).
        /// </summary>
        void Close(LiveCharacter s, IDictionary<string, string> finalSections, Action<SaveOutcome> done);
    }
}
#endif
