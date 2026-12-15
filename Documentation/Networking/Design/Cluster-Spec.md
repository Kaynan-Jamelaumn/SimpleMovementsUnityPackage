> **Status of this document (read first).** The implementation contract between the hub and the nodes (who owns what, authentication, the request protocol, grants and redirects, takeover, timing, run allocation). It was written while Stage 2 was being built and is kept because it explains **why** the code is the way it is.
> **Where it disagrees with the code, the code wins** (and `Cluster-Wire.md` wins over `Cluster-Spec.md` for bytes on the wire). Parts were refined during the build (for example the max-players limit of section O2, the EnterResult of section F, T_dead in section J and the pre-authentication timeout in section C1 of the spec): follow the wire document and the code for those.
> What exists today, and what does not, is on page 17 (`17-Stage2-Status-and-Recommendation.md`). Mentions of `Tools~/Hub/Hub.csproj`, the hub console program, the account front, the run orchestrator and `Networking/Runtime/Cluster` describe things that are **not in this delivery yet**.

---

# CLUSTER_SPEC: the implementation contract for the hub and the nodes (R2 and R3)

Read Stage2-Architecture.md first (sections 0, 1, 3, 4, 8, 9: it is the architecture freeze; it was called DESIGN2 while it was written). This file only adds what that document leaves open, so that several engineers can build the
pieces separately and they fit. Where this file and the CODE disagree about something already built (Security, Accounts, Persistence), the code wins: fix this file.
Where this file and DESIGN2 disagree, DESIGN2 wins unless this file says "CHANGES DESIGN2".

## A. Who owns what (files, namespaces, compile gates)

| Area | Folder | Namespace | Gate |
|---|---|---|---|
| Shared wire + node side | `Networking/Core/Cluster/**` (sub folders `Link`, `Node`) | `GameNet.Cluster` | first line `#if SM_CLUSTER`, last line `#endif` in EVERY file |
| Hub side | `Tools~/Hub/Src/**` | `GameNet.Hub` | none (net8.0 console app, never compiled by Unity because of the `~`) |
| Hub tests | `Tools~/Hub/Tests/**` (NUnit) | `GameNet.Hub.Tests` | none |
| Node/wire tests | `CustomEditor/Networking/Tests/Cluster*Tests.cs` | `GameNet.Tests` | `#if (UNITY_INCLUDE_TESTS || UNITY_EDITOR) && SM_CLUSTER` |
| Unity glue (R3) | `Networking/Runtime/Cluster/**` | `GameNet` | `#if FISHNET && SM_CLUSTER` |

`SM_CLUSTER` is NOT defined in a user's Unity project by default (the package then behaves as Stage 1/Stage 2 single process, byte for byte); it is defined in the container
harness and in `Tools~/Hub/Hub.csproj` (`<DefineConstants>SM_CLUSTER</DefineConstants>`). The hub compiles `Networking/Core/{Diagnostics,Security,Accounts,Persistence/Data,Telemetry,AntiCheat,Cluster}`
(NOT `Persistence/Game`, NOT `Runtime`) by `<Compile Include="..\..\Networking\Core\..." />` globs, plus its own `Src/**`.
Unity compat rules apply to everything under `Networking/Core/**` (netstandard2.1 API surface only, no `Span`-only APIs that Mono lacks, no `System.Threading.Channels`, no `ValueTask`
patterns that need newer runtimes, invariant culture, no `Thread.Abort`); `Tools~/Hub/Src/**` may use .NET 8 APIs.

## B. Vocabulary

- **node**: a game-server process (`city`, `dungeon`; `zone` is DEFERRED). **hub**: the one non-Unity process that owns the database credentials, the account service, the clock, generations, grants, redirects, runs.
- **nodeId**: operator-assigned, stable (`city-1`, `dungeon-3`). **incarnationId**: random 128 bit per process start (hex). **generation**: hub-assigned integer per nodeId, +1 per new process.
- **link**: one authenticated secure TCP connection node -> hub. **nodeSessionId**: hub-assigned per authenticated link (u64, never reused in a hub process). A link flap keeps (nodeId, incarnation, generation) but gets a new nodeSessionId.
- **connKey**: node-monotonic u64 per client connection of that node, never reused in the node's lifetime. A client is identified at the hub by `ClientRef{nodeSessionId, connKey}`.
- **grant**: permission for one client connection to take one character (see section G). **pseudonym**: an opaque per-node id the hub gives a node instead of an account id/name.

## C. Link layer (R2a: "Link")

C1. `SecureTcp` (node side connects, hub side accepts). Frame = `u32 length (big endian) | body`. The body is ONE secure-channel record (hello/reply before the handshake, DATA after).
- The hub's accept loop runs on ONE dedicated thread with a bounded backlog; the CIDR allow-list (from `NodeAllowList`) is checked at accept BEFORE anything is read; <= 16 concurrent UNAUTHENTICATED sockets
  (more are closed at once, counted); per-source-address connect token bucket; private bind by default (refuse 0.0.0.0/:: unless `AllowPublicBind` is set, then log a warning).
- Length caps by state, checked BEFORE allocating: awaiting hello 256 bytes (SecureChannelProtocol.HelloSize is 86; CookieHello 103); awaiting NodeHello (first DATA) 1 KiB;
  authenticated `SecureChannelProtocol.MaxPlaintext + DataFrameOverhead` per frame. A bad length = close. 3 s receive timeout until the node proof verified; afterwards idle timeout = 3 x T_hb.
- Reads use a dedicated reader thread per link (blocking `Receive` with a short poll timeout; cooperative stop; NOT `Close()` to wake a blocked call: Mono does not reliably do that), a bounded send queue
  per link (a slow reader must not grow hub memory: when the queue exceeds its byte cap the link is closed and counted), writes from one writer at a time.
- The node pins the hub's identity PUBLIC key (`smpub1:...`, or several: current + retired; a key the node does not hold is a terminal failure, never "trust on first use"). Prologue = ASCII `SMHUB1|link|` + the node's role.
- Chunking CHANGES nothing in DESIGN2 but is needed: `MaxPlaintext` is 8 KiB while a save can be 512 KiB and a character 2 MiB. A link MESSAGE (<= `MaxMessageBytes`, default 4 MiB) is carried as one record (Single) or as
  chunks (First/Middle/Last) each in its own secure record; a chunk header is `kind u8 | msgId u32 | index u16 | total u16`. Receiver limits: <= 4 concurrent reassemblies per link, total reassembly bytes <= 2 x MaxMessageBytes,
  chunks of one message arrive in order, any violation closes the link. The SENDER interleaves chunks of different messages by priority class (control/renew/heartbeat > accept/transfer > save > login/list > admin), so a 512 KiB save
  never delays a heartbeat by more than one chunk.
C2. Message set = a closed enum of opcodes with a version number (`ProtocolVersion`, `BuildId`): see D. Unknown opcode, wrong state for the opcode, malformed payload, trailing bytes = close the link, count it
  (`sm_hub_link_closed_total{reason}`), never an exception that escapes the reader thread. EVERY decoder uses `FrameReader` with explicit caps (`Count(max)`, `String(maxChars)`, `Bytes(maxLen)`).

## D. Node authentication and registration (R2a)

D1. `NodeAllowList` (hub side data, loaded from a file the operator edits, hot-reloadable): `{nodeId -> role (city|dungeon|zone), serial u32, sourceCidrs[], advertiseHost, advertisePort, secretVersion (kid), revoked}`.
  Plus the cluster secrets by kid (`clusterSecret[kid]`, 32 bytes each, from `SM_CLUSTER_SECRET_FILE`-style files, current + previous).
D2. `nodeSecret = HMAC-SHA256(clusterSecret[kid], "SMHUB1|node|" || LP(nodeId) || LP(role) || u32BE(serial))` (LP = u16 length prefix). The node is given ONLY its nodeSecret (operator verb `mint-node-secret`), never the cluster secret.
  `proof = HMAC-SHA256(nodeSecret, "SMHUB1|auth|" || channelHash || LP(nodeId) || LP(role) || u32BE(serial))` where `channelHash` = `SecureSession.ChannelBinding` of THIS channel. Constant-time compare; a proof is useless on another channel.
D3. `NodeHello{protocolVersion u16, buildId string<=64, nodeId, role, serial, kid, incarnationId (32 hex), claimedGeneration u64, proof 32 bytes}` is the first DATA message. Same protocolVersion AND same buildId required
  (no N-1): mismatch = `Reject{reason=Version}` then close. Unknown nodeId, role mismatch, serial mismatch, revoked, source address outside the entry's CIDRs, bad proof = `Reject{Auth}` (ONE generic reason on the wire; the hub log has the detail) then close; counted.
D4. On success the hub calls `IHubDatabase.RegisterIncarnation(nodeId, incarnationId, claimedGeneration, hubNow)`: claimed 0 -> new generation (old incarnation's leases void); same incarnation + same generation -> Resumed;
  otherwise `Fenced`: send `Shutdown{reason=Fenced}` and close (the node freezes players, kicks, EXITS; it never re-registers in place). A second live link for the same nodeId SUPERSEDES the first: the old link is closed and its
  queued-not-started requests are discarded and tombstoned BEFORE the new link is served (DESIGN2 3.7).
D5. `Welcome{nodeSessionId, generation, resumed bool, timing (T_lease, T_renew, T_hb, T_rpc as DURATIONS in ms), maxMessageBytes, role ACL version, hubInstanceId, ackedUpTo for requests}`. The wire never carries wall-clock timestamps.
  Hub restart: the new hub has no dedupe memory; node sends `NodeReport` right after Welcome (section I) and the hub reconciles.
D6. Opcode ACL by ROLE (DESIGN2 4.4) is enforced by a table in ONE place (`LinkAcl`): `city` may relay client account ops and everything node-side; `dungeon`/`zone` may relay only Redeem, Ping, Logout client ops.
  No DevLogin op and no `isLocalHost` field exist in the node-link protocol. A hub that accepts node links throws at construction if `AccountSettings.AllowDevLoginForHost/All` is set.

## E. Node -> hub RPC (R2a defines the wire, R2b implements both ends)

E1. Envelope: `Request{requestId u64 (per node incarnation, strictly increasing, never reused), deadlineMs u32 (RELATIVE: how long the hub may still start it), op u8, laneKey (characterId or ""), ackedUpTo u64, body}`;
  `Response{requestId, outcome u8 (Executed | NotExecuted | InFlight | Expired | Busy | Refused), dbStatus u8, body}`.
E2. Hub rules: drop a request whose deadline passed before it starts (`Expired`, tombstone); one in-order lane per `laneKey` (a character's requests run in the order of requestId); parallel across lanes through the pooled DB;
  `Dedupe[(incarnation, requestId)] -> result` kept until acked (`ackedUpTo`) or 2 x T_lease; bounded (per node count and bytes; a node over its bound gets `Busy`, not unbounded memory); per-node fair queue + priority classes.
E3. Node rules: a request that gets no answer within T_rpc sends `ResolveRequest(requestId)`; the hub answers Executed(result) | NotExecuted (and tombstones it: it will never run) | InFlight (ask again) | `Unknown` (no memory: a hub that restarted).
  `Unknown` means: do the op's RECONCILE read, never blind-resend a non-idempotent op: Save -> `GetCharacterHeader`, adopt the version when `LastNonce` is one of the session's last 8 nonces; Release -> header shows the lease is not ours any more = done;
  BeginTransfer -> `GetTransfer`-style header read; AcceptTransfer/AcquireLease -> the DB's own repeat semantics (the same host asking again gets the same grant). A Conflict for which the version is NOT explained by our nonces while the lease is still ours
  = two-writer corruption: MarkLost + alarm, never loop.
E4. `DbStatus.Throttled/Denied/Unavailable` are retry-with-backoff statuses on the node (never "lost"); `Fenced` is terminal for that character; `Fenced` from RegisterIncarnation is terminal for the process.
E5. Operations (each maps 1:1 to an `INodeDatabase` method; the hub IGNORES any time a node supplies and uses `HubClock`): AcquireLease(characterId; grant consumed), RenewLease(token), Save(token, expectedVersion, SaveSet),
  Release(token, expectedVersion, finalSet), SaveMany(items), BeginTransfer(token, expectedVersion, finalSet, destNodeId, runId?) -> the hub resolves the destination HostRef from ITS registry (never from the node), makes the
  transfer id + secret itself and returns ONLY `{transferId, ticket expiry (duration), epoch}`; AcceptTransfer(characterId, transferId) (the hub supplies the destination HostRef from the authenticated link and the presented hash from the redeem step),
  AbortTransfer(token, transferId), GetCharacterHeader(characterId) (only for a character the node holds a lease/ticket/grant for; otherwise Refused), Audit/Report(kind, characterId, detail) -> the hub allow-lists kinds, clips detail
  to 256 chars, forces serverId = the authenticated node, caps 20 rows/s/node and aggregates evidence (it is a HINT, never a decision by the node).
E6. `SectionPolicy` (DESIGN2 3.9) is enforced by the hub in the DatabaseService BEFORE the provider (and again inside the providers). A node that trips conservation/delta caps is FROZEN by the hub (circuit breaker: its Save/SaveMany/BeginTransfer are
  refused with `Refused(Frozen)`; renew and release stay allowed) and an alarm is raised.

## F. Hub -> node messages

Control: `Shutdown{reason: Fenced|Drain|Maintenance|Revoked|HubStopping}`, `ReleaseCharacter{characterId, epoch}` (takeover, section H), `TransferResolved{transferId, Accepted|Aborted|Expired}` (source side of the saga),
`PrepareRun{runId, mode, members(pseudonyms), expiresInMs}` / `CloseRun{runId}` (R3), `Policy{maintenance bool, draining bool, banned pseudonyms...}` as needed, `HeartbeatAck{hubSeq}`.
Client plane (the node is a BLIND relay of the client's secure channel; the hub terminates it): `ToClient{connKey, bytes}`, `GatewayEvent{connKey, kind (EnterWorld|LeaveWorld|Redeemed|Kick|Closed), pseudonym, characterId, transferId, grantId, reason}`.
Node -> hub client plane: `ClientOpen{connKey, claimedIp}` (a HINT; no isLocalHost), `ClientFrame{connKey, bytes}`, `ClientClosed{connKey}`, `ClientViolation{connKey, reason, weight}`, `EnterResult{connKey, ok, message}`, `WorldLeft{connKey}`.
The node never receives AccountName or password material; the account-service logic (`AccountSessionHandler`) runs in the HUB behind ONE shared `LocalAccountGateway`-style front whose connection keys are the composite `(nodeSessionId, connKey)`, so per-address
guards see all nodes together; per-node budgets (login attempts per minute, DISTINCT claimed IPs per minute) are the backstop against a lying node.

## G. Grants, enter and redeem

G1. Enter (city): client selects a character -> hub front emits EnterWorld -> `HubEnterCoordinator`: (1) ownership checked by the handler, (2) TAKEOVER if the lease is live on another node (section H), (3) create a grant
`{nodeIncarnation, connSeq(=connKey), characterId, accountId, hub-monotonic expiry in [5 s, ticket TTL)}`, single-use, consumed atomically inside AcquireLease/AcceptTransfer, dies with its connection, revoked on session close or enter failure;
<= 2 outstanding grants per account; (4) send `GatewayEvent{EnterWorld, pseudonym, characterId, grantId}` to the node; (5) the node calls AcquireLease(characterId) (grant presented implicitly by (incarnation, connKey)); (6) the node reports `EnterResult`.
G2. Redirect (city -> dungeon or back): the source node asks the hub (`BeginTransfer` op with destNodeId/runId); the hub checks the destination is alive and accepting, takes the destination HostRef + generation from its registry, generates `transferId` and the SECRET itself,
stores only the hash (`TransferProtection`), and delivers `Redirect{host, port, transferId, secret, ttl}` to the CLIENT over the client's secure channel through the source node's relay (opaque frames). The source player is INERT from Begin to despawn.
The client disconnects and connects to the destination node, which relays the client's new secure channel to the hub; the client sends `Redeem{transferId, secret}`; the hub (`IHubDatabase.RedeemTransfer`, ONE transaction, channel bound) verifies and sends `GatewayEvent{Redeemed}` to the destination node;
the destination calls `AcceptTransfer(characterId, transferId)`, loads the character, spawns and reports `EnterResult`. `SessionManager.Parked`: a source whose client left while a redirect is outstanding does NOT abort; it waits for `TransferResolved` (Accepted -> detach,
Aborted/Expired -> AbortTransfer + Release); on its own it aborts only at ticket expiry + grace. Redirect TTL ~20 s; hub restart in that window loses the hop and the player returns to the source (documented).

## H. Takeover and the "same character logs in twice"

The hub's EnterWorld does a Takeover step when the lease is live and held by another node: `ReleaseCharacter{characterId, epoch}` to the holder, which captures, closes (kicking the old connection) and acks by performing the normal `Release` RPC;
then the hub grants (timeout ~5 s, then the client is told "Held"). At most 2 concurrent sessions per account; a third kicks the oldest. A holder that does not answer in time is NOT assumed dead: the lease simply runs out (T_lease) and the client waits/retries.

## I. Heartbeat, suspect/dead, reconcile, restart

Node -> hub `Heartbeat{seq, ackedUpTo, load{players, runsActive, tickMsP99, queueDepth}}` every T_hb (2 s). Hub states per node: Live -> Suspect (3 x T_hb silent: stop PLACING there; nothing destructive) -> Dead (>= T_dead, >= 50 s and >= T_freeze + 2 x T_rpc + slack:
only then may the hub void the incarnation's leases via a generation bump on the next registration; unproven death never bumps a generation or kills).
`NodeReport{incarnationId, generation, sessions[{connKey, characterId, state, version}], runs[{runId, state, members}], capacity{maxPlayers, maxRuns}}` after every Welcome; the hub reconciles it with the DB (a session the hub does not know = the node is told to close it).
A hub restart <= ~20 s is invisible: nodes keep generation, leases, queued saves; reconnect backoff is capped (full jitter, cap derived from TimingBudget). One hub per database (advisory lock / `ClaimHubEpoch`); no HA this stage.

## J. TimingBudget (one place; everything else DERIVED)

`ClusterTiming.Validate()` enforces and tests: T_lease 45 s; T_renew 15 s (T_lease >= 3 x T_renew); T_freeze = 0.8 x T_lease = 36 s measured on the node's MONOTONIC clock from the moment the request was SENT; T_rpc 5 s; T_hb 2 s; T_suspect = 3 x T_hb;
T_dead >= T_freeze + 2 x T_rpc + slack (>= 50 s); reconnect backoff cap + hub start + auth <= 0.8 x T_lease - T_renew - pump (~ 20 s); redirect TTL + client reconnect budget <= transfer TTL; DB per-op deadline < T_renew.
Violations are errors printed by `doctor` and refused at start. Values are PLACEHOLDERS until measured (say so in the docs); the RELATIONS are what the tests protect.

## K. Time (CHANGES nothing, restates for implementers)

`HubClock` (hub): wall time anchored ONCE + Stopwatch, never steps backwards; `last_seen` persisted every ~10 s via `TouchLastSeen`; refuse to start when the wall clock is behind it beyond a tolerance. The `DatabaseService` ignores any
now/ttl a node could supply: the wire has none. Node side `IMonotonicClock` (Stopwatch) only. Metamorphic test (INV-8): random per-node offsets/rates/steps must not change hub-side outcomes.

## L. Secrets and logs (INV-10)

Passwords, pepper, DB connection string, cluster secrets, node secrets, redirect secrets, client frames: never in logs, metrics, audit rows, exception messages, or any frame to a node that does not need them. Use the existing `LogText`/`LogLimiter`
helpers. `-hubkey` style options accept a FILE path or environment variable name, never the secret in argv (a canary test greps process arguments of children). Test canaries: random marker strings pushed through every path, then grep logs/metrics/DB audit/frames.

## M. Observability names (add to the metric catalog; label values from small fixed sets, never ids)

Hub: `sm_hub_nodes{state}`, `sm_hub_node_rejected_total{reason}`, `sm_hub_link_closed_total{reason}`, `sm_hub_rpc_total{op,result}`, `sm_hub_rpc_seconds{op}` (histogram), `sm_hub_rpc_queue_depth`, `sm_hub_dedupe_entries`, `sm_hub_expired_total`,
`sm_hub_grants_outstanding`, `sm_hub_takeovers_total{result}`, `sm_hub_redirects_total{result}`, `sm_hub_runs{state}`, `sm_hub_db_breaker_open`, `sm_hub_frozen_nodes`. Node: `sm_node_hub_link_up`, `sm_node_rpc_total{op,result}`, `sm_node_rpc_seconds{op}`,
`sm_node_resolve_total{result}`, `sm_node_frozen_players`, `sm_node_fenced_total`. Reuse the existing `sm_db_*`, `sm_auth_*` names where they apply.

## N. Verification levels

V1 = container tested (NUnit, real loopback sockets, real PostgreSQL where the code talks to a database, fuzz, mutation, deterministic simulation). V2 = Unity code type-checked against stand-ins. V3 = design only. Every report states the level per file. Never invent a
measurement: a number you print must come from a run (say "4-core shared container, .NET 8 JIT") or be labelled PLACEHOLDER.

## O. Run allocation, pseudonyms and travel (R3) - decisions that CLOSE the gaps found by the Unity analysis (R3_UNITY_PLAN.md section 8 "Open decisions")

These are binding for R3a (hub orchestrator + pure glue) and R3b (Unity glue). They EXTEND the R2a wire: the engineer who adds a message bumps `ProtocolVersion`, updates the golden-byte tests and CLUSTER_WIRE.md in the same change.

O1. Pseudonyms. The hub derives `pseudonym(nodeId, accountId) = first 16 bytes of HMAC-SHA256(hubPseudonymKey, "SMHUB1|pseud|" || LP(nodeId) || LP(accountId))` (hex). `hubPseudonymKey` is a 32-byte hub secret (file, never logged); stable across hub restarts; a node can neither invert it nor link its pseudonyms to another node\'s. The node only ever sees ITS pseudonyms. Conversion between nodes (a city member -> the same account on a dungeon node) happens ONLY inside the hub.
O2. `AllocateRun` (node -> hub RPC, role city only; idempotent by `(nodeSessionId-independent) shareKey`): `{shareKey (<= 64 chars [A-Za-z0-9-_:.], the portal\'s idempotency/share key), presetKey (<= 64, the run\'s `Mode`: a key into a catalog BOTH processes ship), members[] (<= 16 pseudonyms of THIS node whose clients are connected and logged in), maxPlayers}` -> `{outcome: Ok | NoCapacity | Refused(reason) | Unknown, runId (hub-allocated "run:<guid>"), destNodeId}`. The hub: validates every member belongs to a live client of the calling link; at most 1 concurrent run per ACCOUNT (a member already in a live run is refused unless the shareKey names that run); the same shareKey returns the SAME run (party members and joiners reuse it) until the run closes; picks a Live dungeon node with free capacity (reserved by hub counters at allocation; least-loaded; stable tie-break) or answers NoCapacity (the portal then shows a refusal: NO fallback to a local run); persists `sm_runs(run_id, host_id, host_generation, state, members(account ids), expires, attempts)` BEFORE telling anyone; sends `PrepareRun{runId, mode=presetKey, members = pseudonyms of the DUNGEON node, expiresInMs}` to the host and waits for its `RunPrepared` ack (a host that refuses or times out: the allocation is rolled back, capacity released, NoCapacity/Refused returned, attempts counted).
O3. `BeginTransfer` to a dungeon: `RpcBeginTransfer.destNodeId` + `runId` as built; the hub checks that the run exists, is Prepared/Active, its host == destNodeId, the character\'s ACCOUNT is in the run\'s member list and the run still has room; otherwise `Refused`. A city->city or dungeon->city transfer uses `destNodeId` of the target node (dungeon -> city: the hub picks a Live city node when the node says `destRole=city` with an empty id; `RpcBeginTransfer` gets an optional `destRole` for this). The result also returns the `runId` for a dungeon destination.
O4. `GatewayEvent{Redeemed}` carries `RunId` (empty for a city destination) and the dungeon node\'s `Pseudonym`: the dungeon node never searches runs by membership. The run id is NOT secret but is only ever sent to the node that hosts it.
O5. Run lifecycle reports (dungeon node -> hub): `RunReady{runId}` after PrepareRun accepted (this is the ack of O2), `RunEnded{runId, how Completed|Failed|Left|Empty}` (then the hub closes the run, releases capacity, and deletes/prunes the row later), plus the `runs[]` of every `NodeReport` for reconcile (a run the hub does not know is closed on the node; a run the hub knows but the node does not = the host restarted: members\' transfers are Aborted/Expired, the run is closed, capacity released). Run expiry (expiresInMs from PrepareRun, a DURATION; hub-side sweep) closes runs nobody entered. `CloseRun{runId}` hub -> node on operator action, drain or expiry.
O6. "Dynamic dungeon-host allocation" = O2 assignment + a `DesiredPool` signal: the hub computes how many dungeon hosts it would like (reserved runs / capacity per host + headroom, clamped by the capacity governor and the allow-list) and exposes it as a metric/status line and `sm-hub status`; an external scaler or the dev launcher may act on it. The hub never spawns production processes.
O7. Local hops (city <-> open world in the SAME node) are NOT transfers: the lease realm stays the node\'s role realm (`city`); the node does a forced Save of the captured sections. Only a node-to-node move is a transfer.
O8. Anything a node must not choose stays hub-side: destination host, generation, ticket TTL, secret, hash, run capacity. A dungeon node trusts `PrepareRun` only from the authenticated hub link.
O9. Character data that must travel with the character between processes MUST be in the character record (sections): injuries, runes, grimoire, housing-bound counters. If an owner cannot guarantee that for a system, the system is DISABLED (and documented) in cluster mode rather than silently lost.
