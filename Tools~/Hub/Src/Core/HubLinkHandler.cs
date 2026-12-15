using System;
using System.Globalization;
using System.Threading;
using GameNet.Cluster;
using GameNet.Diagnostics;
using GameNet.Persistence;

namespace GameNet.Hub
{
    /// <summary>Counters of what the handler refused (plain numbers for tests and the status line).</summary>
    public sealed class HandlerStats
    {
        public long Messages { get; internal set; }
        public long Malformed { get; internal set; }
        public long Heartbeats { get; internal set; }
        public long Reports { get; internal set; }
        public long ReportViolations { get; internal set; }
        public long ClientOpens { get; internal set; }
        public long ClientRefusals { get; internal set; }
        public long UnknownConnections { get; internal set; }
        public long RunNoticesRejected { get; internal set; }
        public long SeamFaults { get; internal set; }
        public long Revocations { get; internal set; }
    }

    /// <summary>
    /// The hub's <see cref="ILinkListener"/>: one call per authenticated link event, on the LINK's reader thread (so nothing here may block: requests are queued to the database service, the seams are quick). For every message, in this order: the secure transport already
    /// framed and authenticated it; <see cref="LinkCodec.TryDecodeFromNode"/> decodes it with the ACL of the link's role (an opcode or a request operation the role may not send, an unknown opcode, a malformed body or trailing bytes close the link with the matching reason, counted by
    /// <c>sm_hub_link_closed_total{reason}</c>); a valid message is a proof of life; then it is dispatched.
    /// <list type="bullet">
    /// <item><b>Heartbeat</b>: sequence strictly increasing on a link, the allow-list's revocation checked on every one (<c>Shutdown{Revoked}</c> and close), the node's acknowledgement frees results, the load is a hint, the answer is a HeartbeatAck.</item>
    /// <item><b>NodeReport</b>: accepted ONCE per link, its incarnation and generation must be the authenticated ones; it opens the request gate (every request except a heartbeat waits for it, up to T_rpc after the Welcome) and is handed to the reconciler on a worker.</item>
    /// <item><b>Request / ResolveRequest</b>: the exactly-once database service.</item>
    /// <item><b>RunReady / RunEnded</b>: only for a run the database shows as hosted by THIS node incarnation (checked on a worker before the run service hears of it).</item>
    /// <item><b>The client plane</b>: connection keys strictly increase on a link and are bounded (count, frames and bytes per second); a message about a connection the link did not open is dropped, counted, and closes the link when it piles up.</item>
    /// </list>
    /// </summary>
    public sealed class HubLinkHandler : ILinkListener
    {
        private readonly HubContext hub;
        private long messages, malformed, heartbeats, reports, reportViolations, clientOpens, clientRefusals, unknownConnections, runNoticesRejected, seamFaults, revocations;

        internal HubLinkHandler(HubContext hub)
        {
            this.hub = hub;
        }

        public HandlerStats Stats => new HandlerStats
        {
            Messages = Interlocked.Read(ref messages), Malformed = Interlocked.Read(ref malformed), Heartbeats = Interlocked.Read(ref heartbeats), Reports = Interlocked.Read(ref reports),
            ReportViolations = Interlocked.Read(ref reportViolations), ClientOpens = Interlocked.Read(ref clientOpens), ClientRefusals = Interlocked.Read(ref clientRefusals),
            UnknownConnections = Interlocked.Read(ref unknownConnections), RunNoticesRejected = Interlocked.Read(ref runNoticesRejected), SeamFaults = Interlocked.Read(ref seamFaults),
            Revocations = Interlocked.Read(ref revocations),
        };

        // ====================================================================== ILinkListener
        public void OnLinkOpen(ILink link)
        {
            NodeSession s = hub.Registry.Attach(link);
            if (s == null)
            {
                hub.Note(LogLevel.Error, "attach_failed", "a link was opened that the registry never admitted");
                link.Close(LinkCloseReason.Application);
                return;
            }
            hub.Registry.PushPolicyIfNeeded(s);
            Seam(() => hub.Services.Reconciler.NodeConnected(s));
        }

        public void OnLinkClosed(ILink link, LinkCloseReason reason)
        {
            NodeSession s = hub.Registry.Detach(link);
            if (s == null)
                return;
            hub.Database.OnLinkClosed(s); // queued-not-started requests are discarded and tombstoned BEFORE the next link of this node is served
            hub.Grants.RevokeSession(s.Id);
            Seam(() => hub.Services.Clients.LinkClosed(s));
            Seam(() => hub.Services.Reconciler.NodeDisconnected(s, reason));
        }

        public void OnMessage(ILink link, byte[] message)
        {
            Interlocked.Increment(ref messages);
            NodeSession s = hub.Registry.FindSession(link.LinkId);
            if (s == null)
            {
                link.Close(LinkCloseReason.WrongState);
                return;
            }
            if (!LinkCodec.TryDecodeFromNode(message, s.Role, hub.DecodePolicy, out ClusterMessage m, out LinkDecodeError error))
            {
                Interlocked.Increment(ref malformed);
                hub.Alarm("protocol_violation", s.NodeId, "an authenticated node sent a message the link refuses (" + LinkCodec.Describe(error) + "): the link is closed");
                link.Close(CloseReasonFor(error));
                return;
            }
            hub.Registry.Touch(s);
            switch (m)
            {
                case LinkHeartbeat h: OnHeartbeat(s, h); break;
                case LinkNodeReport r: OnNodeReport(s, r); break;
                case LinkRequest q: hub.Database.Submit(s, q, message.Length); break;
                case LinkResolveRequest q: hub.Database.Resolve(s, q.RequestId); break;
                case LinkRunReady q: OnRunNotice(s, q.RunId, null); break;
                case LinkRunEnded q: OnRunNotice(s, q.RunId, q.How); break;
                case LinkClientOpen q: OnClientOpen(s, q); break;
                case LinkClientFrame q: OnClientFrame(s, q); break;
                case LinkClientClosed q: OnClientClosed(s, q); break;
                case LinkClientViolation q: OnClientViolation(s, q); break;
                case LinkEnterResult q: OnEnterResult(s, q); break;
                case LinkWorldLeft q: OnWorldLeft(s, q); break;
                default:
                    Interlocked.Increment(ref malformed);
                    link.Close(LinkCloseReason.WrongState);
                    break;
            }
        }

        /// <summary>The close reason of a refused message (the transport counts it under that name).</summary>
        public static LinkCloseReason CloseReasonFor(LinkDecodeError error)
        {
            switch (error)
            {
                case LinkDecodeError.UnknownOpcode: return LinkCloseReason.UnknownOpcode;
                case LinkDecodeError.NotAllowed:
                case LinkDecodeError.WrongDirection:
                case LinkDecodeError.WrongPhase:
                    return LinkCloseReason.WrongState;
                default: return LinkCloseReason.MalformedMessage;
            }
        }

        // ====================================================================== heartbeat and report
        private void OnHeartbeat(NodeSession s, LinkHeartbeat h)
        {
            Interlocked.Increment(ref heartbeats);
            if (h.Seq <= s.LastHeartbeatSeq)
            {
                s.Close(LinkCloseReason.WrongState); // a sequence that does not increase is a replay or a broken node
                return;
            }
            s.LastHeartbeatSeq = h.Seq;
            if (!hub.AllowList.IsAuthorized(s.NodeId, s.TransportRole, s.Serial))
            {
                Interlocked.Increment(ref revocations);
                hub.Note(LogLevel.Security, "revoked", "a live node was revoked: it is told to stop", "node", s.NodeId);
                s.Shutdown(ShutdownReason.Revoked, LinkCloseReason.Revoked);
                return;
            }
            hub.Database.Ack(s, h.AckedUpTo);
            s.SetLoad(h.Load); // a hint: it is not used for placement until the report is accepted (Placeable)
            s.Send(new LinkHeartbeatAck(h.Seq, s.NextHubSeq()));
        }

        private void OnNodeReport(NodeSession s, LinkNodeReport r)
        {
            Interlocked.Increment(ref reports);
            if (s.ReportSeen)
            {
                Interlocked.Increment(ref reportViolations);
                hub.Alarm("report_twice", s.NodeId, "a node sent a second NodeReport on one link: the link is closed");
                s.Close(LinkCloseReason.WrongState);
                return;
            }
            s.ReportSeen = true;
            if (!string.Equals(r.IncarnationId, s.Incarnation, StringComparison.Ordinal) || r.Generation != s.Generation)
            {
                Interlocked.Increment(ref reportViolations);
                hub.Alarm("report_identity", s.NodeId, "a NodeReport named another incarnation or generation than the one the node authenticated with: the link is closed");
                s.Close(LinkCloseReason.WrongState);
                return;
            }
            s.AcceptReport(r.Capacity);
            hub.Database.OpenGate(s, false);
            if (!hub.Database.SubmitSystem(s, ss => hub.Services.Reconciler.Reconcile(ss, r)))
                hub.Note(LogLevel.Warn, "reconcile_dropped", "a report could not be queued for reconciliation", "node", s.NodeId);
        }

        // ====================================================================== runs
        private void OnRunNotice(NodeSession s, string runId, RunEndKind? ended)
        {
            bool queued = hub.Database.SubmitSystem(s, ss =>
            {
                RunRecord run = hub.Database.DbFor(ss).GetRun(runId);
                if (run == null || !string.Equals(run.HostId, ss.NodeId, StringComparison.Ordinal) || run.HostGeneration != ss.Generation)
                {
                    Interlocked.Increment(ref runNoticesRejected);
                    hub.Alarm("run_not_owned", ss.NodeId, "a node spoke for a run the database does not show as hosted by it");
                    return;
                }
                if (ended.HasValue)
                    hub.Services.Runs.RunEnded(ss, runId, ended.Value);
                else
                    hub.Services.Runs.RunReady(ss, runId);
            });
            if (!queued)
                hub.Note(LogLevel.Warn, "run_notice_dropped", "a run notice could not be queued", "node", s.NodeId);
        }

        // ====================================================================== the client plane
        private void OnClientOpen(NodeSession s, LinkClientOpen q)
        {
            switch (s.Clients.TryOpen(q.ConnKey))
            {
                case ClientOpenResult.Reused:
                    Interlocked.Increment(ref clientRefusals);
                    hub.Metrics.ClientRefusedCount("reused_key");
                    hub.Alarm("conn_key_reused", s.NodeId, "a node opened a client connection key it had already used: the link is closed");
                    s.Close(LinkCloseReason.WrongState);
                    return;
                case ClientOpenResult.TooMany:
                    Interlocked.Increment(ref clientRefusals);
                    hub.Metrics.ClientRefusedCount("too_many");
                    s.SendGatewayEvent(new LinkGatewayEvent(q.ConnKey, LinkGatewayKind.Kick, "", "", "", "", 0, "The server is full. Try again in a moment.", false));
                    return;
            }
            Interlocked.Increment(ref clientOpens);
            Seam(() => hub.Services.Clients.ClientOpen(s, q.ConnKey, q.ClaimedIp));
        }

        private bool KnownConnection(NodeSession s, long connKey, string what)
        {
            if (s.Clients.IsOpen(connKey))
                return true;
            if (s.Clients.WasEndedByHub(connKey))
                return false; // the hub ended it itself a moment ago: whatever the node still says about it is dropped, no mistake of the node
            Interlocked.Increment(ref unknownConnections);
            hub.Metrics.ClientRefusedCount("unknown_conn");
            if (s.Clients.NoteUnknown())
            {
                hub.Alarm("unknown_connections", s.NodeId, "a node keeps speaking for client connections it never opened: the link is closed");
                s.Close(LinkCloseReason.WrongState);
            }
            return false;
        }

        private void OnClientFrame(NodeSession s, LinkClientFrame q)
        {
            if (!KnownConnection(s, q.ConnKey, "frame"))
                return;
            if (!s.Clients.TryTakeFrame(q.Length))
            {
                Interlocked.Increment(ref clientRefusals);
                hub.Metrics.ClientRefusedCount("rate");
                return; // dropped: a link relays frames only within its budget
            }
            Seam(() => hub.Services.Clients.ClientFrame(s, q.ConnKey, q.Frame));
        }

        private void OnClientClosed(NodeSession s, LinkClientClosed q)
        {
            if (!s.Clients.Close(q.ConnKey))
            {
                if (s.Clients.WasEndedByHub(q.ConnKey))
                    return; // the node's own close of a connection the hub already ended
                Interlocked.Increment(ref unknownConnections);
                hub.Metrics.ClientRefusedCount("unknown_conn");
                if (s.Clients.NoteUnknown())
                    s.Close(LinkCloseReason.WrongState);
                return;
            }
            hub.Grants.RevokeConnection(s.Id, q.ConnKey); // a grant dies with its connection
            Seam(() => hub.Services.Clients.ClientClosed(s, q.ConnKey));
        }

        private void OnClientViolation(NodeSession s, LinkClientViolation q)
        {
            if (!KnownConnection(s, q.ConnKey, "violation"))
                return;
            double weight = s.ChargeViolation(q.WeightMilli / 1000.0);
            if (weight <= 0)
            {
                hub.Metrics.ClientRefusedCount("violation_budget");
                return;
            }
            Seam(() => hub.Services.Clients.ClientViolation(s, q.ConnKey, q.Reason, weight));
        }

        private void OnEnterResult(NodeSession s, LinkEnterResult q)
        {
            if (!KnownConnection(s, q.ConnKey, "enter"))
                return;
            Seam(() => hub.Services.Clients.EnterResult(s, q.ConnKey, q.Reason));
        }

        private void OnWorldLeft(NodeSession s, LinkWorldLeft q)
        {
            if (!KnownConnection(s, q.ConnKey, "leave"))
                return;
            Seam(() => hub.Services.Clients.WorldLeft(s, q.ConnKey));
        }

        // ====================================================================== seams
        private void Seam(Action call)
        {
            try
            {
                call();
            }
            catch (Exception e)
            {
                Interlocked.Increment(ref seamFaults);
                hub.Alarm("seam_fault", null, "a service seam threw (type " + e.GetType().Name + ")");
            }
        }
    }
}
